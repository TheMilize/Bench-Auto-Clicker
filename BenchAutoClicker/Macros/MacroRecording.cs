using System.Drawing;
using System.Globalization;
using System.Text;

namespace BenchAutoClicker;

public enum RecordedKind
{
    KeyDown,
    KeyUp,
    ButtonDown,
    ButtonUp,
    Move,
    Wheel
}

/// <summary>One raw input event captured by the recorder, with a millisecond timestamp.</summary>
public readonly record struct RecordedEvent(
    long Time,
    RecordedKind Kind,
    ushort Key = 0,
    MacroButton Button = MacroButton.Left,
    Point Position = default,
    int Delta = 0,
    bool Horizontal = false);

public sealed record RecordingOptions(bool IncludeMoves = false, bool KeepTiming = true, int MinimumWaitMilliseconds = 15);

/// <summary>Turns a raw event stream into a compact, readable macro script.</summary>
public static class MacroRecordingCompiler
{
    public const int TapMilliseconds = 500;
    public const int ClickMilliseconds = 600;
    public const int ClickSlop = 6;
    public const int DoubleClickMilliseconds = 500;
    public const int CompactWaitMilliseconds = 50;
    private const int MoveSampleMilliseconds = 40;
    private const int MoveSampleDistance = 4;

    public static string Compile(IReadOnlyList<RecordedEvent> rawEvents, RecordingOptions? options = null)
    {
        options ??= new RecordingOptions();
        var events = Normalize(rawEvents, options);
        var output = new Emitter(options);
        var pending = new List<(ushort Key, long Time, bool Used)>();
        var heldModifiers = new List<ushort>();
        var heldKeys = new HashSet<ushort>();
        var heldButtons = new Dictionary<MacroButton, RecordedEvent>();

        for (var index = 0; index < events.Count; index++)
        {
            var current = events[index];
            switch (current.Kind)
            {
                case RecordedKind.KeyDown when MacroKeys.IsModifier(current.Key):
                    pending.Add((current.Key, current.Time, false));
                    break;
                case RecordedKind.KeyUp when MacroKeys.IsModifier(current.Key):
                {
                    var pendingIndex = pending.FindIndex(item => item.Key == current.Key);
                    if (pendingIndex >= 0)
                    {
                        // A modifier tapped on its own (Alt, Win) is a real key press.
                        if (!pending[pendingIndex].Used)
                            output.Line(pending[pendingIndex].Time, current.Time, $"key {MacroKeys.Name(current.Key)}");
                        pending.RemoveAt(pendingIndex);
                    }
                    else if (heldModifiers.Remove(current.Key))
                    {
                        output.Line(current.Time, current.Time, $"up {MacroKeys.Name(current.Key)}");
                    }
                    break;
                }
                case RecordedKind.KeyDown:
                {
                    var combo = pending.Select(item => item.Key).Append(current.Key).ToArray();
                    var next = index + 1 < events.Count ? events[index + 1] : (RecordedEvent?)null;
                    if (next is { Kind: RecordedKind.KeyUp } up && up.Key == current.Key)
                    {
                        var held = up.Time - current.Time;
                        output.Line(current.Time, up.Time, held < TapMilliseconds
                            ? $"key {MacroKeys.ComboName(combo)}"
                            : $"hold {MacroKeys.ComboName(combo)} {FormatDuration(held)}");
                        for (var item = 0; item < pending.Count; item++) pending[item] = pending[item] with { Used = true };
                        index++;
                        break;
                    }
                    FlushModifiers(current.Time, pending, heldModifiers, output);
                    heldKeys.Add(current.Key);
                    output.Line(current.Time, current.Time, $"down {MacroKeys.Name(current.Key)}");
                    break;
                }
                case RecordedKind.KeyUp:
                    if (heldKeys.Remove(current.Key))
                        output.Line(current.Time, current.Time, $"up {MacroKeys.Name(current.Key)}");
                    break;
                case RecordedKind.ButtonDown:
                {
                    FlushModifiers(current.Time, pending, heldModifiers, output);
                    var upIndex = FindButtonUp(events, index, current.Button);
                    if (upIndex >= 0 && IsClick(events, index, upIndex))
                    {
                        var up = events[upIndex];
                        output.Click(current, up.Time);
                        index = upIndex;
                        break;
                    }
                    heldButtons[current.Button] = current;
                    output.Line(current.Time, current.Time,
                        $"mdown {ButtonName(current.Button)} {current.Position.X} {current.Position.Y}");
                    break;
                }
                case RecordedKind.ButtonUp:
                {
                    if (!heldButtons.Remove(current.Button, out var down)) break;
                    if (!options.IncludeMoves && current.Position != down.Position)
                    {
                        var duration = Math.Clamp(current.Time - down.Time, 50, 5000);
                        output.Line(current.Time, current.Time,
                            $"move {current.Position.X} {current.Position.Y} {duration}");
                    }
                    output.Line(current.Time, current.Time,
                        $"mup {ButtonName(current.Button)} {current.Position.X} {current.Position.Y}");
                    break;
                }
                case RecordedKind.Move:
                    output.Line(current.Time, current.Time, $"move {current.Position.X} {current.Position.Y}");
                    break;
                case RecordedKind.Wheel:
                {
                    var notches = current.Delta / 120;
                    if (notches == 0) notches = Math.Sign(current.Delta);
                    output.Line(current.Time, current.Time,
                        $"{(current.Horizontal ? "hwheel" : "wheel")} {notches} {current.Position.X} {current.Position.Y}");
                    break;
                }
            }
        }

        // Never end a recording with keys or buttons logically held down.
        var end = events.Count > 0 ? events[^1].Time : 0;
        foreach (var button in heldButtons.Keys) output.Line(end, end, $"mup {ButtonName(button)}");
        foreach (var key in heldKeys) output.Line(end, end, $"up {MacroKeys.Name(key)}");
        foreach (var key in Enumerable.Reverse(heldModifiers)) output.Line(end, end, $"up {MacroKeys.Name(key)}");
        return output.ToString();
    }

    private static void FlushModifiers(long time, List<(ushort Key, long Time, bool Used)> pending, List<ushort> held, Emitter output)
    {
        foreach (var (key, downTime, used) in pending)
        {
            held.Add(key);
            // A modifier already used for a shortcut is pressed again now; otherwise keep its real press time.
            var at = used ? time : downTime;
            output.Line(at, at, $"down {MacroKeys.Name(key)}");
        }
        pending.Clear();
    }

    private static int FindButtonUp(List<RecordedEvent> events, int downIndex, MacroButton button)
    {
        for (var index = downIndex + 1; index < events.Count; index++)
        {
            var candidate = events[index];
            if (candidate.Kind == RecordedKind.ButtonUp && candidate.Button == button) return index;
            if (candidate.Kind != RecordedKind.Move) return -1;
        }
        return -1;
    }

    private static bool IsClick(List<RecordedEvent> events, int downIndex, int upIndex)
    {
        var down = events[downIndex];
        var up = events[upIndex];
        return up.Time - down.Time < ClickMilliseconds && Distance(down.Position, up.Position) <= ClickSlop;
    }

    private static List<RecordedEvent> Normalize(IReadOnlyList<RecordedEvent> rawEvents, RecordingOptions options)
    {
        var result = new List<RecordedEvent>(rawEvents.Count);
        var keysDown = new HashSet<ushort>();
        var buttonsDown = new HashSet<MacroButton>();
        RecordedEvent? lastMove = null;
        foreach (var raw in rawEvents.OrderBy(item => item.Time))
        {
            var item = raw.Kind is RecordedKind.KeyDown or RecordedKind.KeyUp
                ? raw with { Key = MacroKeys.Normalize(raw.Key) }
                : raw;
            switch (item.Kind)
            {
                case RecordedKind.KeyDown:
                    if (!keysDown.Add(item.Key)) continue; // auto-repeat
                    break;
                case RecordedKind.KeyUp:
                    if (!keysDown.Remove(item.Key)) continue; // released a key held before recording
                    break;
                case RecordedKind.ButtonDown:
                    buttonsDown.Add(item.Button);
                    break;
                case RecordedKind.ButtonUp:
                    if (!buttonsDown.Remove(item.Button)) continue;
                    break;
                case RecordedKind.Move:
                    if (!options.IncludeMoves) continue;
                    if (lastMove is { } previous &&
                        (item.Time - previous.Time < MoveSampleMilliseconds || Distance(previous.Position, item.Position) < MoveSampleDistance))
                        continue;
                    lastMove = item;
                    break;
                case RecordedKind.Wheel:
                    if (item.Delta == 0) continue;
                    if (result.Count > 0 && result[^1] is { Kind: RecordedKind.Wheel } wheel &&
                        wheel.Horizontal == item.Horizontal && Math.Sign(wheel.Delta) == Math.Sign(item.Delta) &&
                        item.Time - wheel.Time < 200)
                    {
                        result[^1] = wheel with { Delta = wheel.Delta + item.Delta, Time = wheel.Time };
                        continue;
                    }
                    break;
            }
            result.Add(item);
        }
        return result;
    }

    private static double Distance(Point a, Point b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    internal static string ButtonName(MacroButton button) => button switch
    {
        MacroButton.Right => "right",
        MacroButton.Middle => "middle",
        MacroButton.X1 => "x1",
        MacroButton.X2 => "x2",
        _ => "left"
    };

    internal static string FormatDuration(long milliseconds)
    {
        var rounded = Math.Max(10, (milliseconds + 5) / 10 * 10);
        return rounded >= 1000 && rounded % 100 == 0
            ? (rounded / 1000d).ToString("0.#", CultureInfo.InvariantCulture) + "s"
            : rounded.ToString(CultureInfo.InvariantCulture);
    }

    private sealed class Emitter(RecordingOptions options)
    {
        private readonly List<string> _lines = [];
        private long? _lastEnd;
        private int _lastClickIndex = -1;
        private RecordedEvent _lastClick;

        public void Line(long start, long end, string text)
        {
            AppendWait(start);
            _lines.Add(text);
            _lastEnd = Math.Max(_lastEnd ?? end, end);
            _lastClickIndex = -1;
        }

        public void Click(RecordedEvent down, long upTime)
        {
            // A second quick click on the same spot becomes one double-click.
            if (_lastClickIndex == _lines.Count - 1 && _lastClickIndex >= 0 &&
                down.Button == MacroButton.Left && _lastClick.Button == MacroButton.Left &&
                down.Time - _lastClick.Time < DoubleClickMilliseconds &&
                Distance(down.Position, _lastClick.Position) <= ClickSlop &&
                _lines[_lastClickIndex].StartsWith("click ", StringComparison.Ordinal))
            {
                _lines[_lastClickIndex] = $"dclick {_lastClick.Position.X} {_lastClick.Position.Y}";
                _lastEnd = upTime;
                _lastClickIndex = -1;
                return;
            }
            var text = down.Button == MacroButton.Left
                ? $"click {down.Position.X} {down.Position.Y}"
                : $"click {ButtonName(down.Button)} {down.Position.X} {down.Position.Y}";
            AppendWait(down.Time);
            _lines.Add(text);
            _lastEnd = upTime;
            _lastClickIndex = _lines.Count - 1;
            _lastClick = down;
        }

        private void AppendWait(long start)
        {
            if (_lastEnd is not { } lastEnd) return;
            var gap = start - lastEnd;
            if (!options.KeepTiming)
            {
                _lines.Add($"wait {CompactWaitMilliseconds}");
                return;
            }
            if (gap >= options.MinimumWaitMilliseconds) _lines.Add($"wait {FormatDuration(gap)}");
        }

        public override string ToString()
        {
            var builder = new StringBuilder();
            foreach (var line in _lines) builder.Append(line).Append("\r\n");
            return builder.ToString();
        }
    }
}
