using System.Drawing;

namespace BenchAutoClicker;

/// <summary>Input operations used by macros. The native implementation refuses input aimed at Bench Auto Clicker.</summary>
public interface IMacroInput
{
    /// <summary>Returns false when a key press was blocked. Key releases are never blocked.</summary>
    bool Key(ushort virtualKey, bool down);

    bool TypeText(string text);

    void MoveTo(Point point);

    /// <summary>Relative device motion, as a mouse sends it: what games read when the cursor is locked.</summary>
    void MoveBy(int dx, int dy)
    {
        var cursor = GetCursor();
        MoveTo(new Point(cursor.X + dx, cursor.Y + dy));
    }

    /// <summary>True when an app hid or confined the cursor (typical for a game camera): relative moves are sent as raw motion.</summary>
    bool IsPointerLocked() => false;

    /// <summary>Starts noticing real mouse movement by the person; see <see cref="UserTakeovers"/>.</summary>
    IDisposable? WatchUser() => null;

    /// <summary>Grows each time the person deliberately moves the mouse while watched.</summary>
    int UserTakeovers => 0;

    Point GetCursor();

    /// <summary>Presses or releases a button at the current cursor. Returns false when a press was blocked.</summary>
    bool Button(MacroButton button, bool down);

    bool Wheel(int delta, bool horizontal);

    /// <summary>Screen color as 0xRRGGBB, or -1 when it cannot be read.</summary>
    int GetPixel(Point point);

    string GetForegroundTitle();

    bool Focus(string titleContains);
}

public sealed record MacroRunOptions(
    MacroProgram Program,
    int Repeat = 1,
    double Speed = 1,
    double Humanize = 0,
    Func<string, MacroProgram?>? Resolve = null);

public sealed class MacroRuntimeException(int line, string message)
    : Exception(MacroText.T($"Макрос, строка {line}: {message}", $"Macro line {line}: {message}"))
{
    public int Line { get; } = line;
}

internal sealed class MacroPlayer
{
    public const int RepeatGapMilliseconds = 20;
    /// <summary>How long a "key" press is held during playback.</summary>
    public const int KeyTapMilliseconds = 30;
    /// <summary>How long a click is held: longer than a 60 Hz frame, so games see both press and release.</summary>
    public const int ClickHoldMilliseconds = 20;
    public const int ConditionPollMilliseconds = 50;
    public const int MaximumCallDepth = 8;

    private readonly IMacroInput _input;
    private readonly MacroRunOptions _options;
    private readonly Func<TimeSpan, Task> _delay;
    private readonly Func<int, bool> _reserveClicks;
    private readonly Func<bool> _durationReached;
    private readonly Action<ClickResult> _clicked;
    private readonly Action<int, int, int> _progress;
    private readonly Action<string> _status;
    private readonly TimeProvider _time;
    private readonly CancellationToken _token;
    private readonly HashSet<ushort> _heldKeys = [];
    private readonly HashSet<MacroButton> _heldButtons = [];
    private readonly Random _random;
    private long _waits;
    private int _iteration;
    private int _depth;
    /// <summary>The current move is one of several in a row (a recorded path): linear, on one timeline.</summary>
    private bool _moveChained;
    /// <summary>When the previous move of the chain is due to end (timestamp), so timer slack never adds up.</summary>
    private long? _moveEnd;
    private Point? _moveTarget;
    /// <summary>Set in the closing mouse-only part of the last run: the person moving the mouse ends the macro.</summary>
    private int? _takeoversAtTail;

    public MacroPlayer(
        IMacroInput input,
        MacroRunOptions options,
        TimeProvider time,
        Func<TimeSpan, Task> delay,
        Func<int, bool> reserveClicks,
        Func<bool> durationReached,
        Action<ClickResult> clicked,
        Action<int, int, int> progress,
        Action<string> status,
        CancellationToken token,
        Random? random = null)
    {
        _input = input;
        _options = options;
        _time = time;
        _delay = delay;
        _reserveClicks = reserveClicks;
        _durationReached = durationReached;
        _clicked = clicked;
        _progress = progress;
        _status = status;
        _token = token;
        _random = random ?? Random.Shared;
    }

    /// <summary>Runs every repetition and returns why the session ended.</summary>
    public async Task<SessionEndReason> RunAsync()
    {
        // 1 ms timer resolution while a macro plays: smooth mouse paths and exact short pauses.
        var fineTimer = TimeBeginPeriod(1) == 0;
        try
        {
            for (_iteration = 1; _options.Repeat == 0 || _iteration <= _options.Repeat; _iteration++)
            {
                var waitsBefore = _waits;
                _progress(_iteration, _options.Repeat, 0);
                if (_iteration == _options.Repeat) await RunLastAsync(_options.Program.Nodes).ConfigureAwait(false);
                else await RunNodesAsync(_options.Program.Nodes).ConfigureAwait(false);
                if (_waits == waitsBefore) await PauseAsync(1).ConfigureAwait(false);
            }
            return SessionEndReason.MacroCompleted;
        }
        catch (EndSignal end)
        {
            return end.Reason;
        }
        finally
        {
            ReleaseAll();
            if (fineTimer) TimeEndPeriod(1);
        }
    }

    /// <summary>
    /// A recording usually ends with the hand drifting toward the stop key: seconds of tiny moves after the
    /// last real action. The macro looks finished but still steers the mouse, so as soon as the person
    /// moves the real mouse in that closing part, the macro ends and lets go.
    /// </summary>
    private async Task RunLastAsync(IReadOnlyList<MacroNode> nodes)
    {
        var tail = nodes.Count;
        while (tail > 0 && nodes[tail - 1] is MacroMove or MacroWait or MacroStatus) tail--;
        if (!nodes.Skip(tail).Any(node => node is MacroMove))
        {
            await RunNodesAsync(nodes).ConfigureAwait(false);
            return;
        }
        await RunNodesAsync(nodes, 0, tail).ConfigureAwait(false);
        using var watch = _input.WatchUser();
        _takeoversAtTail = _input.UserTakeovers;
        await RunNodesAsync(nodes, tail, nodes.Count).ConfigureAwait(false);
    }

    private Task RunNodesAsync(IReadOnlyList<MacroNode> nodes) => RunNodesAsync(nodes, 0, nodes.Count);

    private async Task RunNodesAsync(IReadOnlyList<MacroNode> nodes, int first, int end)
    {
        for (var index = first; index < end; index++)
        {
            var node = nodes[index];
            _token.ThrowIfCancellationRequested();
            if (_durationReached()) throw new EndSignal(SessionEndReason.DurationLimit);
            _progress(_iteration, _options.Repeat, node.Line);
            if (node is MacroMove)
            {
                _moveChained = index > 0 && nodes[index - 1] is MacroMove || index + 1 < nodes.Count && nodes[index + 1] is MacroMove;
                if (!_moveChained) _moveEnd = null;
            }
            else
            {
                _moveEnd = null;
                _moveTarget = null;
            }
            await RunNodeAsync(node).ConfigureAwait(false);
        }
    }

    private async Task RunNodeAsync(MacroNode node)
    {
        switch (node)
        {
            case MacroKeyPress press:
                for (var time = 0; time < press.Times; time++)
                {
                    if (time > 0) await PauseAsync(RepeatGapMilliseconds).ConfigureAwait(false);
                    await PressComboAsync(press.Keys).ConfigureAwait(false);
                }
                break;
            case MacroKeyState state:
                if (state.Down) foreach (var key in state.Keys) KeyDown(key);
                else foreach (var key in state.Keys.Reverse()) KeyUp(key);
                break;
            case MacroHold hold:
                foreach (var key in hold.Keys) KeyDown(key);
                await PauseAsync(hold.Duration).ConfigureAwait(false);
                foreach (var key in hold.Keys.Reverse()) KeyUp(key);
                break;
            case MacroType type:
                await TypeAsync(type).ConfigureAwait(false);
                break;
            case MacroClick click:
                for (var time = 0; time < click.Times; time++)
                {
                    if (time > 0) await PauseAsync(RepeatGapMilliseconds).ConfigureAwait(false);
                    await ClickAsync(click).ConfigureAwait(false);
                }
                break;
            case MacroButtonState state:
                if (state.At is { } at) _input.MoveTo(at);
                if (state.Down) ButtonDown(state.Button);
                else ButtonUp(state.Button);
                break;
            case MacroMove move:
                await MoveAsync(move).ConfigureAwait(false);
                break;
            case MacroWheel wheel:
                if (wheel.At is { } wheelAt) _input.MoveTo(wheelAt);
                if (!_input.Wheel(wheel.Notches * 120, wheel.Horizontal))
                    _clicked(ClickResult.Blocked(_input.GetCursor()));
                break;
            case MacroWait wait:
                await PauseAsync(wait.Duration).ConfigureAwait(false);
                break;
            case MacroRepeat repeat:
                for (var pass = 0; repeat.Count is null || pass < repeat.Count; pass++)
                {
                    if (!await RunLoopBodyAsync(repeat.Body).ConfigureAwait(false)) break;
                }
                break;
            case MacroWhile loop:
                while (Evaluate(loop.Condition))
                {
                    if (!await RunLoopBodyAsync(loop.Body).ConfigureAwait(false)) break;
                }
                break;
            case MacroIf branch:
                await RunNodesAsync(Evaluate(branch.Condition) ? branch.Then : branch.Else).ConfigureAwait(false);
                break;
            case MacroWaitUntil wait:
                await WaitUntilAsync(wait).ConfigureAwait(false);
                break;
            case MacroFocus focus:
                if (!_input.Focus(focus.Title))
                    throw new MacroRuntimeException(focus.Line, MacroText.T(
                        $"окно «{focus.Title}» не найдено.", $"no window titled “{focus.Title}” was found."));
                await PauseAsync(100).ConfigureAwait(false);
                break;
            case MacroCall call:
                await CallAsync(call).ConfigureAwait(false);
                break;
            case MacroStatus status:
                _status(status.Text);
                break;
            case MacroBreak:
                throw new BreakSignal();
            case MacroStop:
                throw new EndSignal(SessionEndReason.MacroCompleted);
        }
    }

    /// <summary>Returns false when the loop was left with break.</summary>
    private async Task<bool> RunLoopBodyAsync(IReadOnlyList<MacroNode> body)
    {
        var waitsBefore = _waits;
        try
        {
            await RunNodesAsync(body).ConfigureAwait(false);
        }
        catch (BreakSignal)
        {
            return false;
        }
        // An endless loop without waits must still yield instead of flooding Windows with input.
        if (_waits == waitsBefore) await PauseAsync(1).ConfigureAwait(false);
        return true;
    }

    private async Task CallAsync(MacroCall call)
    {
        var program = _options.Resolve?.Invoke(call.Name)
            ?? throw new MacroRuntimeException(call.Line, MacroText.T(
                $"макрос «{call.Name}» не найден или содержит ошибки.", $"macro “{call.Name}” is missing or has errors."));
        if (_depth >= MaximumCallDepth)
            throw new MacroRuntimeException(call.Line, MacroText.T(
                "слишком глубокая цепочка вызовов (возможна рекурсия).", "calls are nested too deeply (possible recursion)."));
        _depth++;
        try
        {
            await RunNodesAsync(program.Nodes).ConfigureAwait(false);
        }
        catch (BreakSignal)
        {
            // break inside a called macro ends that macro only.
        }
        finally
        {
            _depth--;
        }
    }

    /// <summary>
    /// Presses a key or shortcut for a short, real moment. Games read the keyboard once per frame,
    /// so a press released in the same instant is often missed.
    /// </summary>
    private async Task PressComboAsync(ushort[] keys)
    {
        var pressed = new List<ushort>(keys.Length);
        try
        {
            foreach (var key in keys)
            {
                if (!KeyDown(key)) break;
                pressed.Add(key);
            }
            if (pressed.Count == keys.Length) await Task.Delay(KeyTapMilliseconds, _token).ConfigureAwait(false);
        }
        finally
        {
            for (var index = pressed.Count - 1; index >= 0; index--) KeyUp(pressed[index]);
        }
    }

    private bool KeyDown(ushort key)
    {
        if (!_input.Key(key, true))
        {
            _clicked(ClickResult.Blocked(_input.GetCursor()));
            return false;
        }
        _heldKeys.Add(key);
        return true;
    }

    private void KeyUp(ushort key)
    {
        _input.Key(key, false);
        _heldKeys.Remove(key);
    }

    private async Task ClickAsync(MacroClick click)
    {
        var physical = click.Double ? 2 : 1;
        if (!_reserveClicks(physical)) throw new EndSignal(SessionEndReason.ClickLimit);
        if (click.At is { } at) _input.MoveTo(at);
        for (var index = 0; index < physical; index++)
        {
            if (!_input.Button(click.Button, true))
            {
                _reserveClicks(-physical + index);
                _clicked(ClickResult.Blocked(_input.GetCursor()));
                return;
            }
            _heldButtons.Add(click.Button);
            // Not part of a pause: a cancelled macro releases the button in ReleaseAll.
            await Task.Delay(ClickHoldMilliseconds, _token).ConfigureAwait(false);
            ButtonUp(click.Button);
            if (index + 1 < physical) await Task.Delay(ClickHoldMilliseconds, _token).ConfigureAwait(false);
        }
        _clicked(ClickResult.Sent(_input.GetCursor(), physical));
    }

    private void ButtonDown(MacroButton button)
    {
        if (!_reserveClicks(1)) throw new EndSignal(SessionEndReason.ClickLimit);
        if (!_input.Button(button, true))
        {
            _reserveClicks(-1);
            _clicked(ClickResult.Blocked(_input.GetCursor()));
            return;
        }
        _heldButtons.Add(button);
        _clicked(ClickResult.Sent(_input.GetCursor(), 1));
    }

    private void ButtonUp(MacroButton button)
    {
        _input.Button(button, false);
        _heldButtons.Remove(button);
    }

    private async Task TypeAsync(MacroType type)
    {
        if (type.CharacterDelayMilliseconds <= 0)
        {
            if (!_input.TypeText(type.Text)) _clicked(ClickResult.Blocked(_input.GetCursor()));
            return;
        }
        var first = true;
        foreach (var character in EnumerateTextElements(type.Text))
        {
            if (!first) await PauseAsync(type.CharacterDelayMilliseconds).ConfigureAwait(false);
            first = false;
            if (!_input.TypeText(character))
            {
                _clicked(ClickResult.Blocked(_input.GetCursor()));
                return;
            }
        }
    }

    private static IEnumerable<string> EnumerateTextElements(string text)
    {
        var enumerator = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext()) yield return enumerator.GetTextElement();
    }

    /// <summary>
    /// A single move eases in and out like a hand. Moves in a row (a recorded path) are linear and run on one
    /// timeline: each starts when the previous one was due to end, so the path keeps its recorded speed.
    /// A relative move with the cursor locked by a game is sent as raw mouse motion.
    /// </summary>
    private async Task MoveAsync(MacroMove move)
    {
        var duration = Scale(move.DurationMilliseconds);
        var now = _time.GetTimestamp();
        var start = now;
        if (_moveChained && _moveEnd is { } previousEnd && _time.GetElapsedTime(previousEnd, now).TotalMilliseconds < 250)
            start = previousEnd;
        _moveEnd = start + (long)(duration / 1000 * _time.TimestampFrequency);

        var pointerLocked = _input.IsPointerLocked();
        if (pointerLocked && !move.Relative)
        {
            // Placing a cursor the game holds only jerks its camera: let the time pass, skip the jump.
            _moveTarget = null;
            var wait = _time.GetElapsedTime(now, _moveEnd.Value).TotalMilliseconds;
            if (wait >= 1) await DelayRawAsync(TimeSpan.FromMilliseconds(wait)).ConfigureAwait(false);
            return;
        }
        var locked = move.Relative && pointerLocked;
        var from = _moveChained && _moveTarget is { } last ? last : _input.GetCursor();
        var target = move.Relative ? new Point(from.X + move.Target.X, from.Y + move.Target.Y) : move.Target;
        var sent = Point.Empty;
        while (true)
        {
            var elapsed = _time.GetElapsedTime(start).TotalMilliseconds;
            var progress = duration <= 0 ? 1 : Math.Clamp(elapsed / duration, 0, 1);
            var share = _moveChained ? progress : progress < 0.5 ? 2 * progress * progress : 1 - Math.Pow(-2 * progress + 2, 2) / 2;
            if (locked)
            {
                var wanted = new Point((int)Math.Round(move.Target.X * share), (int)Math.Round(move.Target.Y * share));
                if (wanted != sent) _input.MoveBy(wanted.X - sent.X, wanted.Y - sent.Y);
                sent = wanted;
            }
            else if (progress > 0 || duration <= 0)
            {
                _input.MoveTo(new Point(
                    from.X + (int)Math.Round((target.X - from.X) * share),
                    from.Y + (int)Math.Round((target.Y - from.Y) * share)));
            }
            if (progress >= 1) break;
            var remaining = duration - elapsed;
            await DelayRawAsync(TimeSpan.FromMilliseconds(Math.Clamp(remaining, 1, 8))).ConfigureAwait(false);
        }
        _moveTarget = locked ? null : target;
    }

    private async Task WaitUntilAsync(MacroWaitUntil wait)
    {
        var started = _time.GetTimestamp();
        while (!Evaluate(wait.Condition))
        {
            if (wait.TimeoutMilliseconds > 0 &&
                _time.GetElapsedTime(started).TotalMilliseconds >= wait.TimeoutMilliseconds)
            {
                throw new MacroRuntimeException(wait.Line, MacroText.T(
                    "условие не выполнилось за отведённое время.", "the condition was not met before the timeout."));
            }
            await DelayRawAsync(TimeSpan.FromMilliseconds(ConditionPollMilliseconds)).ConfigureAwait(false);
        }
    }

    private bool Evaluate(MacroCondition condition)
    {
        var result = condition switch
        {
            MacroPixelCondition pixel => ColorMatches(_input.GetPixel(pixel.At), pixel.Rgb, pixel.Tolerance),
            MacroWindowCondition window => _input.GetForegroundTitle()
                .Contains(window.TitleContains, StringComparison.OrdinalIgnoreCase),
            _ => false
        };
        return result != condition.Negate;
    }

    internal static bool ColorMatches(int actual, int expected, int tolerance)
    {
        if (actual < 0) return false;
        return Math.Abs(((actual >> 16) & 0xFF) - ((expected >> 16) & 0xFF)) <= tolerance
            && Math.Abs(((actual >> 8) & 0xFF) - ((expected >> 8) & 0xFF)) <= tolerance
            && Math.Abs((actual & 0xFF) - (expected & 0xFF)) <= tolerance;
    }

    private Task PauseAsync(MacroDuration duration)
    {
        var milliseconds = duration.Minimum == duration.Maximum
            ? duration.Minimum
            : _random.Next(duration.Minimum, duration.Maximum + 1);
        return PauseAsync(milliseconds);
    }

    private async Task PauseAsync(double milliseconds)
    {
        var scaled = Scale(milliseconds);
        if (_options.Humanize > 0 && scaled > 0)
            scaled *= 1 + ((_random.NextDouble() * 2) - 1) * _options.Humanize;
        _waits++;
        await DelayRawAsync(TimeSpan.FromMilliseconds(Math.Max(0, scaled))).ConfigureAwait(false);
    }

    private static readonly TimeSpan TailSlice = TimeSpan.FromMilliseconds(50);

    private async Task DelayRawAsync(TimeSpan delay)
    {
        _waits++;
        // Short slices in the closing part, so a long pause there cannot hold the mouse back either.
        while (_takeoversAtTail is { } before)
        {
            if (_input.UserTakeovers != before) throw new EndSignal(SessionEndReason.MacroCompleted);
            if (delay <= TailSlice) break;
            await _delay(TailSlice).ConfigureAwait(false);
            delay -= TailSlice;
        }
        await _delay(delay).ConfigureAwait(false);
        if (_durationReached()) throw new EndSignal(SessionEndReason.DurationLimit);
    }

    private double Scale(double milliseconds) => milliseconds / Math.Clamp(_options.Speed, 0.1, 10);

    private void ReleaseAll()
    {
        foreach (var button in _heldButtons.ToArray())
        {
            try { _input.Button(button, false); } catch { /* Best effort: never leave a button stuck. */ }
        }
        foreach (var key in _heldKeys.Reverse().ToArray())
        {
            try { _input.Key(key, false); } catch { /* Best effort: never leave a key stuck. */ }
        }
        _heldButtons.Clear();
        _heldKeys.Clear();
    }

    [System.Runtime.InteropServices.DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static extern uint TimeBeginPeriod(uint milliseconds);

    [System.Runtime.InteropServices.DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static extern uint TimeEndPeriod(uint milliseconds);

    private sealed class BreakSignal : Exception;

    private sealed class EndSignal(SessionEndReason reason) : Exception
    {
        public SessionEndReason Reason { get; } = reason;
    }
}
