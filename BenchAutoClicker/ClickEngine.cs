namespace BenchAutoClicker;

internal sealed class ClickEngine : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly Func<ClickConfiguration, ClickResult> _click;
    private readonly TimeProvider _timeProvider;
    private readonly IMacroInput _macroInput;
    private CancellationTokenSource? _cancellation;
    private Task? _worker;
    private Session? _session;
    private bool _disposed;

    public ClickEngine(
        Func<ClickConfiguration, ClickResult>? click = null,
        TimeProvider? timeProvider = null,
        IMacroInput? macroInput = null)
    {
        _click = click ?? NativeInterop.TryClick;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _macroInput = macroInput ?? NativeMacroInput.Instance;
    }

    public event Action<ClickResult>? ClickCompleted;
    public event Action<DateTimeOffset, string>? WaitScheduled;
    public event Action<Exception>? Faulted;
    public event Action? Stopped;
    public event Action<SessionEndReason>? SessionCompleted;
    /// <summary>Macro repetition (1-based), total repetitions (0 = endless) and current script line.</summary>
    public event Action<int, int, int>? MacroProgress;
    public event Action<string>? MacroStatus;

    public long TotalClicks
    {
        get
        {
            var session = Volatile.Read(ref _session);
            return session is null ? 0 : Interlocked.Read(ref session.PhysicalClicks);
        }
    }

    public TimeSpan Elapsed
    {
        get
        {
            var session = Volatile.Read(ref _session);
            if (session is null)
            {
                return TimeSpan.Zero;
            }
            var frozenTicks = Interlocked.Read(ref session.ElapsedTicks);
            return frozenTicks >= 0 ? TimeSpan.FromTicks(frozenTicks) : _timeProvider.GetElapsedTime(session.StartedAt);
        }
    }

    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _worker is { IsCompleted: false };
            }
        }
    }

    public bool Start(ClickConfiguration configuration)
    {
        ClickConfigurationValidator.Validate(configuration);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_worker is { IsCompleted: false })
            {
                return false;
            }

            _cancellation?.Dispose();
            _cancellation = new CancellationTokenSource();
            // Capture this run's token, never a mutable CTS field shared with a later run.
            var token = _cancellation.Token;
            var session = new Session(_timeProvider.GetTimestamp());
            Volatile.Write(ref _session, session);
            _worker = Task.Run(() => RunAsync(configuration, session, token));
            return true;
        }
    }

    public async Task StopAsync()
    {
        Task? worker;
        lock (_gate)
        {
            _cancellation?.Cancel();
            worker = _worker;
        }

        if (worker is not null)
        {
            await worker.ConfigureAwait(false);
        }
    }

    public void RequestStop()
    {
        lock (_gate)
        {
            _cancellation?.Cancel();
        }
    }

    private async Task RunAsync(ClickConfiguration configuration, Session session, CancellationToken cancellationToken)
    {
        // Seconds of random waiting do not need exact timers; clicks at a given rate and macros do.
        using var fineTimers = configuration.Mode == ClickMode.RandomInterval ? null : NativeInterop.UseFineTimers();
        try
        {
            var reason = configuration.Mode switch
            {
                ClickMode.RandomInterval => await RunRandomAsync(configuration, session, cancellationToken).ConfigureAwait(false),
                ClickMode.Burst => await RunBurstAsync(configuration, session, cancellationToken).ConfigureAwait(false),
                ClickMode.Macro => await RunMacroAsync(configuration, session, cancellationToken).ConfigureAwait(false),
                _ => await RunSpeedAsync(configuration, session, cancellationToken).ConfigureAwait(false)
            };
            SafeInvoke(SessionCompleted, reason);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // User/system stop interrupts every delay, including a long random or burst pause.
        }
        catch (Exception exception)
        {
            SafeInvoke(Faulted, exception);
        }
        finally
        {
            Interlocked.Exchange(ref session.ElapsedTicks, _timeProvider.GetElapsedTime(session.StartedAt).Ticks);
            SafeInvoke(Stopped);
        }
    }

    private async Task<SessionEndReason> RunSpeedAsync(
        ClickConfiguration configuration, Session session, CancellationToken token)
    {
        var cadence = new Cadence(_timeProvider, ScheduleMath.IntervalFromMilliseconds(configuration.SpeedIntervalMilliseconds));
        while (true)
        {
            cadence.ClickStarts();
            if (PerformClick(configuration, session, token) is { } reason)
            {
                return reason;
            }
            await DelayAsync(cadence.WaitForNext(), configuration, session, token).ConfigureAwait(false);
        }
    }

    private async Task<SessionEndReason> RunRandomAsync(
        ClickConfiguration configuration, Session session, CancellationToken token)
    {
        while (true)
        {
            var wait = ScheduleMath.RandomInterval(
                configuration.RandomMinimumSeconds, configuration.RandomMaximumSeconds, Random.Shared);
            SafeInvoke(WaitScheduled, _timeProvider.GetUtcNow() + wait, "Следующий случайный клик");
            await DelayAsync(wait, configuration, session, token).ConfigureAwait(false);
            if (PerformClick(configuration, session, token) is { } reason)
            {
                return reason;
            }
        }
    }

    private async Task<SessionEndReason> RunBurstAsync(
        ClickConfiguration configuration, Session session, CancellationToken token)
    {
        var interval = ScheduleMath.IntervalFromClicksPerSecond(configuration.BurstClicksPerSecond);
        var pause = TimeSpan.FromSeconds(configuration.BurstPauseSeconds);
        while (true)
        {
            var cadence = new Cadence(_timeProvider, interval);
            for (var click = 0; click < configuration.BurstClickCount; click++)
            {
                cadence.ClickStarts();
                if (PerformClick(configuration, session, token) is { } reason)
                {
                    return reason;
                }
                if (click + 1 < configuration.BurstClickCount)
                {
                    await DelayAsync(cadence.WaitForNext(), configuration, session, token).ConfigureAwait(false);
                }
            }

            SafeInvoke(WaitScheduled, _timeProvider.GetUtcNow() + pause, "Пауза между сериями");
            await DelayAsync(pause, configuration, session, token).ConfigureAwait(false);
        }
    }

    private Task<SessionEndReason> RunMacroAsync(
        ClickConfiguration configuration, Session session, CancellationToken token)
    {
        var player = new MacroPlayer(
            _macroInput,
            configuration.Macro!,
            _timeProvider,
            delay => DelayAsync(delay, configuration, session, token),
            count =>
            {
                if (count > 0 && configuration.MaxClicks > 0 &&
                    Interlocked.Read(ref session.PhysicalClicks) + count > configuration.MaxClicks)
                {
                    return false;
                }
                Interlocked.Add(ref session.PhysicalClicks, count);
                return true;
            },
            () => configuration.MaxDurationSeconds > 0 &&
                  _timeProvider.GetElapsedTime(session.StartedAt).TotalSeconds >= configuration.MaxDurationSeconds,
            result => SafeInvoke(ClickCompleted, result),
            (iteration, total, line) =>
            {
                var progress = MacroProgress;
                if (progress is null) return;
                try { progress(iteration, total, line); } catch { /* Observers must not break playback. */ }
            },
            text => SafeInvoke(MacroStatus, text),
            token);
        return player.RunAsync();
    }

    private SessionEndReason? PerformClick(ClickConfiguration configuration, Session session, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (GetLimitReason(configuration, session) is { } before)
        {
            return before;
        }

        var result = _click(configuration);
        if (result.WasSent)
        {
            Interlocked.Add(ref session.PhysicalClicks, result.PhysicalClickCount);
        }
        SafeInvoke(ClickCompleted, result);
        token.ThrowIfCancellationRequested();
        return GetLimitReason(configuration, session);
    }

    private SessionEndReason? GetLimitReason(ClickConfiguration configuration, Session session)
    {
        var clicksPerAction = configuration.MouseAction == MouseAction.DoubleLeft ? 2 : 1;
        if (configuration.MaxClicks > 0 && session.PhysicalClicks + clicksPerAction > configuration.MaxClicks)
        {
            return SessionEndReason.ClickLimit;
        }
        if (configuration.MaxDurationSeconds > 0 &&
            _timeProvider.GetElapsedTime(session.StartedAt).TotalSeconds >= configuration.MaxDurationSeconds)
        {
            return SessionEndReason.DurationLimit;
        }
        return null;
    }

    private async Task DelayAsync(TimeSpan delay, ClickConfiguration configuration, Session session, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (configuration.MaxDurationSeconds > 0)
        {
            var remaining = TimeSpan.FromSeconds(configuration.MaxDurationSeconds) - _timeProvider.GetElapsedTime(session.StartedAt);
            delay = remaining <= TimeSpan.Zero ? TimeSpan.Zero : TimeSpan.FromTicks(Math.Min(delay.Ticks, remaining.Ticks));
        }
        var startedAt = _timeProvider.GetTimestamp();
        while (delay > TimeSpan.Zero)
        {
            // Timer implementations can truncate fractional milliseconds. Round up and
            // recheck the monotonic deadline so a truncated limit wait cannot emit an
            // early click at the end of a session.
            var remaining = delay - _timeProvider.GetElapsedTime(startedAt);
            if (remaining <= TimeSpan.Zero)
            {
                return;
            }
            var timerDelay = TimeSpan.FromMilliseconds(Math.Max(1, Math.Ceiling(remaining.TotalMilliseconds)));
            await Task.Delay(timerDelay, _timeProvider, token).ConfigureAwait(false);
        }
    }

    private static void SafeInvoke(Action? callback)
    {
        try
        {
            callback?.Invoke();
        }
        catch
        {
            // Observers must not break worker shutdown.
        }
    }

    private static void SafeInvoke<T>(Action<T>? callback, T argument)
    {
        try
        {
            callback?.Invoke(argument);
        }
        catch
        {
            // Observers must not break worker shutdown.
        }
    }

    private static void SafeInvoke<T1, T2>(Action<T1, T2>? callback, T1 first, T2 second)
    {
        try
        {
            callback?.Invoke(first, second);
        }
        catch
        {
            // Observers must not break worker shutdown.
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task? worker;
        lock (_gate)
        {
            if (!_disposed)
            {
                _disposed = true;
                _cancellation?.Cancel();
            }
            worker = _worker;
        }
        if (worker is not null)
        {
            await worker.ConfigureAwait(false);
        }
        lock (_gate)
        {
            _cancellation?.Dispose();
            _cancellation = null;
            _worker = null;
        }
    }

    /// <summary>
    /// Keeps the average rate exact: a click that comes a little late shortens the wait for the next one.
    /// Two clicks are never closer than half an interval, and a stall of a whole interval or more
    /// starts afresh, so there are no back-to-back clicks to catch up.
    /// </summary>
    private sealed class Cadence(TimeProvider time, TimeSpan interval)
    {
        private readonly long _origin = time.GetTimestamp();
        private TimeSpan _due;

        /// <summary>Call right before a click: plans the one after it.</summary>
        public void ClickStarts()
        {
            var now = time.GetElapsedTime(_origin);
            var next = _due + interval;
            var earliest = now + (now - _due < interval ? interval / 2 : interval);
            _due = next > earliest ? next : earliest;
        }

        public TimeSpan WaitForNext()
        {
            var now = time.GetElapsedTime(_origin);
            if (now >= _due) _due = now + interval; // The click itself took longer than the interval.
            return _due - now;
        }
    }

    private sealed class Session(long startedAt)
    {
        public long StartedAt { get; } = startedAt;
        public long PhysicalClicks;
        public long ElapsedTicks = -1;
    }
}
