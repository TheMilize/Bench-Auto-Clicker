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
    Wheel,
    /// <summary>Relative mouse motion from Raw Input (Position holds dx, dy): what games see when the cursor is locked.</summary>
    RawMove
}

/// <summary>One raw input event captured by the recorder, with a millisecond timestamp.</summary>
public readonly record struct RecordedEvent(
    long Time,
    RecordedKind Kind,
    ushort Key = 0,
    MacroButton Button = MacroButton.Left,
    Point Position = default,
    int Delta = 0,
    bool Horizontal = false,
    /// <summary>The cursor was hidden or held in place by the foreground app (a game camera) at this moment.</summary>
    bool Locked = false);

public sealed record RecordingOptions(bool IncludeMoves = false, bool KeepTiming = true, int MinimumWaitMilliseconds = 15);

/// <summary>Turns a raw event stream into a compact, readable macro script.</summary>
public static class MacroRecordingCompiler
{
    /// <summary>A key held at least this long is recorded as "hold" with its real duration.</summary>
    public const int TapMilliseconds = 150;
    /// <summary>A button held longer than this (or dragged) is recorded as press, pause and release.</summary>
    public const int ClickMilliseconds = 250;
    public const int ClickSlop = 6;
    public const int DoubleClickMilliseconds = 500;
    public const int CompactWaitMilliseconds = 50;
    private const int MoveSampleMilliseconds = 4;
    /// <summary>Paths longer than this are simplified piece by piece, keeping long recordings fast.</summary>
    private const int SimplifyChunk = 2000;
    private const int MoveSampleDistance = 1;
    /// <summary>The cursor resting longer than this splits a path; the rest becomes a pause.</summary>
    private const int MoveIdleMilliseconds = 100;
    /// <summary>How far (px) the simplified mouse path may deviate from the recorded one at the same moment.</summary>
    private const double MovePathTolerance = 3;
    /// <summary>
    /// Raw motion is replayed as relative moves when the cursor itself barely moved (a game locked it):
    /// at least this much raw motion, with the cursor covering less than this share of it.
    /// </summary>
    private const double LockedMinimumMotion = 30;
    private const double LockedCursorShare = 0.25;
    /// <summary>
    /// A cursor step this long, far beyond the mouse's own motion, was made by the app (a game centring
    /// the cursor after a menu closes): it is set instantly instead of being played as a sweep.
    /// </summary>
    private const double JumpMinimumDistance = 60;
    private const double JumpMotionFactor = 4;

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
                        output.Line(current.Time, current.Time, $"up {MacroKeys.Name(current.Key)}", exact: true);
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
                    // The pause before a release is the hold time: keep it even with compact pauses.
                    if (heldKeys.Remove(current.Key))
                        output.Line(current.Time, current.Time, $"up {MacroKeys.Name(current.Key)}", exact: true);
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
                    output.Line(current.Time, current.Time, $"mdown {ButtonName(current.Button)}{output.At(current)}");
                    break;
                }
                case RecordedKind.ButtonUp:
                {
                    if (!heldButtons.Remove(current.Button, out var down)) break;
                    if (!options.IncludeMoves && !output.Relative && !current.Locked && current.Position != down.Position)
                    {
                        // The move itself fills the time since the last line; a pause before it would double the drag.
                        var start = Math.Max(down.Time, output.End);
                        var duration = Math.Clamp(current.Time - start, 50, 60_000);
                        output.Line(start, current.Time, $"move {current.Position.X} {current.Position.Y} {duration}");
                    }
                    output.Line(current.Time, current.Time, $"mup {ButtonName(current.Button)}{output.At(current)}", exact: true);
                    break;
                }
                case RecordedKind.Move:
                case RecordedKind.RawMove:
                {
                    var last = index;
                    while (last + 1 < events.Count && events[last + 1].Kind is RecordedKind.Move or RecordedKind.RawMove) last++;
                    EmitPath(events, index, last, output);
                    index = last;
                    break;
                }
                case RecordedKind.Wheel:
                {
                    var notches = current.Delta / 120;
                    if (notches == 0) notches = Math.Sign(current.Delta);
                    output.Line(current.Time, current.Time,
                        $"{(current.Horizontal ? "hwheel" : "wheel")} {notches}{output.At(current)}");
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

    /// <summary>
    /// Writes recorded mouse motion as a few moves instead of one line per mouse event. Each piece keeps
    /// the time the real movement took; resting splits the path so rests stay pauses. When the cursor was
    /// locked (a game turning the camera), the raw device motion is written as relative moves instead.
    /// </summary>
    private static void EmitPath(List<RecordedEvent> events, int first, int last, Emitter output)
    {
        var start = first;
        for (var index = first + 1; index <= last + 1; index++)
        {
            if (index <= last && events[index].Time - events[index - 1].Time <= MoveIdleMilliseconds) continue;
            // Menu (free cursor) and camera (locked cursor) parts of one motion are written separately.
            var run = events.GetRange(start, index - start);
            var from = 0;
            for (var split = 1; split <= run.Count; split++)
            {
                if (split < run.Count && run[split].Locked == run[from].Locked) continue;
                EmitSegment(run.GetRange(from, split - from), output);
                from = split;
            }
            start = index;
        }
    }

    private static void EmitSegment(List<RecordedEvent> segment, Emitter output)
    {
        var cursor = segment.Where(item => item.Kind == RecordedKind.Move).ToList();
        var raw = segment.Where(item => item.Kind == RecordedKind.RawMove).ToList();
        var rawLength = raw.Sum(item => Length(item.Position));
        var cursorLength = 0d;
        for (var point = 1; point < cursor.Count; point++) cursorLength += Distance(cursor[point - 1].Position, cursor[point].Position);
        var locked = segment[0].Locked ||
                     rawLength >= LockedMinimumMotion && cursorLength < rawLength * LockedCursorShare;
        if (locked)
        {
            // Only the mouse's own motion turns the camera; where the game keeps the cursor does not matter.
            output.Relative = true;
            if (raw.Count > 0) EmitRelative(raw, output);
            return;
        }
        output.Relative = false;
        if (cursor.Count == 0) return;
        // Split at jumps the app made itself: each piece starts by setting the cursor, without a sweep.
        var piece = 0;
        for (var index = 1; index <= cursor.Count; index++)
        {
            if (index < cursor.Count && !IsJump(segment, cursor[index - 1], cursor[index])) continue;
            EmitAbsolute(cursor.GetRange(piece, index - piece), output);
            piece = index;
        }
    }

    /// <summary>The cursor moved much farther than the mouse did between two positions.</summary>
    private static bool IsJump(List<RecordedEvent> segment, RecordedEvent before, RecordedEvent after)
    {
        var distance = Distance(before.Position, after.Position);
        if (distance < JumpMinimumDistance) return false;
        var raw = segment.Where(item => item.Kind == RecordedKind.RawMove && item.Time > before.Time - 2 && item.Time <= after.Time + 2).ToList();
        // Without Raw Input, a far step within a few milliseconds is just as impossible for a hand.
        if (raw.Count == 0) return after.Time - before.Time <= 8 && distance >= JumpMinimumDistance * 3;
        return distance > JumpMotionFactor * raw.Sum(item => Length(item.Position)) + 10;
    }

    private static double Length(Point delta) => Math.Sqrt((double)delta.X * delta.X + (double)delta.Y * delta.Y);

    private static void EmitAbsolute(List<RecordedEvent> run, Emitter output)
    {
        var kept = Simplify(run.Select(item => (item.Position.X, item.Position.Y, item.Time)).ToList());
        var previous = kept[0];
        output.Line(previous.Time, previous.Time, $"move {previous.X} {previous.Y}");
        foreach (var point in kept.Skip(1))
        {
            var duration = (int)Math.Clamp(point.Time - previous.Time, 1, 60_000);
            output.Line(previous.Time, point.Time, $"move {point.X} {point.Y} {duration}");
            previous = point;
        }
    }

    /// <summary>Raw deltas become a virtual path (their running sum), simplified, then written as relative steps.</summary>
    private static void EmitRelative(List<RecordedEvent> raw, Emitter output)
    {
        var path = new List<(int X, int Y, long Time)>(raw.Count + 1) { (0, 0, raw[0].Time) };
        int x = 0, y = 0;
        foreach (var item in raw)
        {
            x += item.Position.X;
            y += item.Position.Y;
            path.Add((x, y, item.Time));
        }
        var kept = Simplify(path);
        var previous = kept[0];
        foreach (var point in kept.Skip(1))
        {
            if (point.X == previous.X && point.Y == previous.Y) continue;
            var duration = (int)Math.Clamp(point.Time - previous.Time, 1, 60_000);
            output.Line(previous.Time, point.Time, $"moverel {point.X - previous.X} {point.Y - previous.Y} {duration}");
            previous = point;
        }
    }

    /// <summary>
    /// Ramer–Douglas–Peucker with the synchronized distance: a point is dropped only if, at its moment,
    /// the straight constant-speed move between the kept points would be within the tolerance of it.
    /// So both the shape and the speed of the movement survive.
    /// </summary>
    private static List<(int X, int Y, long Time)> Simplify(List<(int X, int Y, long Time)> points)
    {
        if (points.Count > SimplifyChunk)
        {
            var result = new List<(int X, int Y, long Time)>();
            for (var from = 0; from < points.Count - 1; from += SimplifyChunk)
            {
                var piece = SimplifyPiece(points.GetRange(from, Math.Min(SimplifyChunk + 1, points.Count - from)));
                result.AddRange(result.Count == 0 ? piece : piece.Skip(1));
            }
            return result;
        }
        return SimplifyPiece(points);
    }

    private static List<(int X, int Y, long Time)> SimplifyPiece(List<(int X, int Y, long Time)> points)
    {
        if (points.Count <= 2) return points;
        var keep = new bool[points.Count];
        keep[0] = keep[^1] = true;
        var stack = new Stack<(int First, int Last)>();
        stack.Push((0, points.Count - 1));
        while (stack.Count > 0)
        {
            var (from, to) = stack.Pop();
            var farthest = -1;
            var distance = MovePathTolerance;
            var a = points[from];
            var b = points[to];
            for (var index = from + 1; index < to; index++)
            {
                var p = points[index];
                var span = b.Time - a.Time;
                var t = span <= 0 ? 0 : Math.Clamp((p.Time - a.Time) / (double)span, 0, 1);
                var candidate = Math.Sqrt(Math.Pow(p.X - (a.X + t * (b.X - a.X)), 2) + Math.Pow(p.Y - (a.Y + t * (b.Y - a.Y)), 2));
                // Points recorded at the same millisecond still have to stay on the path.
                if (span <= 0) candidate = Math.Max(candidate, SegmentDistance(new Point(p.X, p.Y), new Point(a.X, a.Y), new Point(b.X, b.Y)));
                if (candidate > distance)
                {
                    distance = candidate;
                    farthest = index;
                }
            }
            if (farthest < 0) continue;
            keep[farthest] = true;
            stack.Push((from, farthest));
            stack.Push((farthest, to));
        }
        return points.Where((_, index) => keep[index]).ToList();
    }

    private static double SegmentDistance(Point point, Point a, Point b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        var lengthSquared = dx * dx + dy * dy;
        if (lengthSquared == 0) return Distance(point, a);
        var t = Math.Clamp(((point.X - a.X) * dx + (point.Y - a.Y) * dy) / lengthSquared, 0, 1);
        return Math.Sqrt(Math.Pow(point.X - (a.X + t * dx), 2) + Math.Pow(point.Y - (a.Y + t * dy), 2));
    }

    private static int FindButtonUp(List<RecordedEvent> events, int downIndex, MacroButton button)
    {
        for (var index = downIndex + 1; index < events.Count; index++)
        {
            var candidate = events[index];
            if (candidate.Kind == RecordedKind.ButtonUp && candidate.Button == button) return index;
            if (candidate.Kind is not (RecordedKind.Move or RecordedKind.RawMove)) return -1;
        }
        return -1;
    }

    private static bool IsClick(List<RecordedEvent> events, int downIndex, int upIndex)
    {
        var down = events[downIndex];
        var up = events[upIndex];
        if (up.Time - down.Time >= ClickMilliseconds || Distance(down.Position, up.Position) > ClickSlop) return false;
        // In a game the cursor stands still while the camera turns: that motion must not be folded into a click.
        double x = 0, y = 0;
        for (var index = downIndex + 1; index < upIndex; index++)
        {
            if (events[index].Kind != RecordedKind.RawMove) continue;
            x += events[index].Position.X;
            y += events[index].Position.Y;
        }
        return Math.Sqrt(x * x + y * y) < LockedMinimumMotion;
    }

    private static List<RecordedEvent> Normalize(IReadOnlyList<RecordedEvent> rawEvents, RecordingOptions options)
    {
        var result = new List<RecordedEvent>(rawEvents.Count);
        var keysDown = new HashSet<ushort>();
        var buttonsDown = new HashSet<MacroButton>();
        RecordedEvent? lastMove = null;
        RecordedEvent? skippedMove = null;
        foreach (var raw in rawEvents.OrderBy(item => item.Time))
        {
            // A thinned-out cursor position is restored when the motion ends: the path must end where the cursor stopped.
            if (skippedMove is { } skipped && (raw.Kind is not (RecordedKind.Move or RecordedKind.RawMove) ||
                                              raw.Time - skipped.Time > MoveIdleMilliseconds))
            {
                result.Add(skipped);
                lastMove = skipped;
                skippedMove = null;
            }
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
                    // The same spot as the latest position (kept or not): nothing new.
                    if ((skippedMove ?? lastMove) is { } previous && Distance(previous.Position, item.Position) < MoveSampleDistance)
                        continue;
                    if (lastMove is { } recent && item.Time - recent.Time < MoveSampleMilliseconds)
                    {
                        skippedMove = item;
                        continue;
                    }
                    lastMove = item;
                    skippedMove = null;
                    break;
                case RecordedKind.RawMove:
                    if (!options.IncludeMoves || item.Position.IsEmpty) continue;
                    // Sum high-rate device motion into short buckets: nothing is lost, far fewer points.
                    var bucket = result.FindLastIndex(other => other.Kind == RecordedKind.RawMove);
                    if (bucket >= 0 && item.Time - result[bucket].Time < MoveSampleMilliseconds &&
                        result.Skip(bucket + 1).All(other => other.Kind == RecordedKind.Move))
                    {
                        var merged = result[bucket];
                        result[bucket] = merged with { Position = new Point(merged.Position.X + item.Position.X, merged.Position.Y + item.Position.Y) };
                        continue;
                    }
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
        if (skippedMove is { } tail) result.Add(tail);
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

        /// <summary>When the last written line ended.</summary>
        public long End => _lastEnd ?? 0;

        /// <summary>The cursor is locked (relative moves): buttons and wheel act where it is, without coordinates.</summary>
        public bool Relative { get; set; }

        /// <summary>The position of a button or wheel event, unless the cursor was locked then (it acts where it is).</summary>
        public string At(RecordedEvent item) => Relative || item.Locked ? string.Empty : $" {item.Position.X} {item.Position.Y}";

        /// <param name="exact">Keep the real pause before this line even in compact mode (hold times).</param>
        public void Line(long start, long end, string text, bool exact = false)
        {
            AppendWait(start, exact);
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
                (_lines[_lastClickIndex] == "click" || _lines[_lastClickIndex].StartsWith("click ", StringComparison.Ordinal)))
            {
                _lines[_lastClickIndex] = $"dclick{At(_lastClick)}".TrimEnd();
                _lastEnd = upTime;
                _lastClickIndex = -1;
                return;
            }
            var text = down.Button == MacroButton.Left
                ? $"click{At(down)}"
                : $"click {ButtonName(down.Button)}{At(down)}";
            AppendWait(down.Time);
            _lines.Add(text);
            _lastEnd = upTime;
            _lastClickIndex = _lines.Count - 1;
            _lastClick = down;
        }

        private void AppendWait(long start, bool exact = false)
        {
            if (_lastEnd is not { } lastEnd) return;
            var gap = start - lastEnd;
            if (gap < options.MinimumWaitMilliseconds) return; // continuous motion and quick sequences: no pause
            if (!options.KeepTiming && !exact)
            {
                _lines.Add($"wait {Math.Min(gap, CompactWaitMilliseconds)}");
                return;
            }
            _lines.Add($"wait {FormatDuration(gap)}");
        }

        public override string ToString()
        {
            var builder = new StringBuilder();
            foreach (var line in _lines) builder.Append(line).Append("\r\n");
            return builder.ToString();
        }
    }
}
