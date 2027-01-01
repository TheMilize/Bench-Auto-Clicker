using System.Drawing;
using System.Globalization;

namespace BenchAutoClicker;

public enum MacroStepKind
{
    Keyboard,
    Mouse,
    Wait,
    Text,
    Flow,
    Condition,
    Window,
    Other,
    Comment,
    End
}

/// <summary>One visible line of a macro: what it does in words, how long it takes, and where it sits.</summary>
public sealed record MacroStep(int Line, int Depth, MacroStepKind Kind, string Title, string Detail, string Source, string? Error)
{
    public bool IsBlockEnd => Kind == MacroStepKind.End;

    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => Detail.Length == 0 ? Title : $"{Title}, {Detail}";
}

public enum MacroFieldKind
{
    Keys,
    Duration,
    Number,
    Point,
    Text,
    Button,
    Raw
}

/// <summary>An editable part of a command, e.g. the keys of "hold" or the point of "click".</summary>
public sealed class MacroField(MacroFieldKind kind, string label, string value, bool optional = false, int minimum = 0, int maximum = 0)
{
    public MacroFieldKind Kind { get; } = kind;
    public string Label { get; } = label;
    public string Value { get; set; } = value;
    public bool Optional { get; } = optional;
    public int Minimum { get; } = minimum;
    public int Maximum { get; } = maximum;
}

/// <summary>A command split into fields, and the way back to a script line.</summary>
public sealed class MacroStepTemplate(string command, IReadOnlyList<MacroField> fields)
{
    public string Command { get; } = command;
    public IReadOnlyList<MacroField> Fields { get; } = fields;
    public bool IsRaw => Fields.Count == 1 && Fields[0].Kind == MacroFieldKind.Raw;

    public string Compose()
    {
        if (IsRaw) return Fields[0].Value.Trim();
        var parts = new List<string> { Command };
        foreach (var field in Fields)
        {
            // Spaces are part of a text: "type" with a single space presses the space bar.
            var value = field.Kind == MacroFieldKind.Text ? field.Value : field.Value.Trim();
            if (value.Length == 0)
            {
                if (field.Optional) continue;
                parts.Add(field.Kind == MacroFieldKind.Text ? "\"\"" : value);
                continue;
            }
            switch (field.Kind)
            {
                case MacroFieldKind.Text:
                    parts.Add(MacroParser.Quote(field.Value));
                    break;
                case MacroFieldKind.Number when field.Label == MacroSteps.TimesLabel:
                    if (value != "1") parts.Add("x" + value);
                    break;
                case MacroFieldKind.Duration when field.Label == MacroSteps.TimeoutLabel:
                    parts.Add("timeout " + value);
                    break;
                case MacroFieldKind.Button when Command == "click" && value == "left":
                    break; // "click" presses the left button by default
                default:
                    parts.Add(value);
                    break;
            }
        }
        return string.Join(' ', parts);
    }
}

/// <summary>Reads macro scripts as steps and edits them line by line, keeping blocks and indentation intact.</summary>
public static class MacroSteps
{
    public const string Indent = "    ";

    internal static string TimesLabel => MacroText.T("Сколько раз", "Times");
    internal static string TimeoutLabel => MacroText.T("Ждать не дольше", "Time limit");

    private static readonly HashSet<string> Openers = new(StringComparer.OrdinalIgnoreCase) { "repeat", "loop", "while", "if" };

    // ----- Reading -----

    public static IReadOnlyList<MacroStep> Build(string? script)
    {
        var lines = SplitLines(script);
        var errors = MacroParser.Parse(string.Join('\n', lines)).Errors
            .GroupBy(error => error.Line)
            .ToDictionary(group => group.Key - 1, group => group.First().Message);
        var depths = Depths(lines);
        var steps = new List<MacroStep>();
        for (var index = 0; index < lines.Length; index++)
        {
            var source = lines[index].Trim();
            if (source.Length == 0) continue;
            var (kind, title, detail) = Describe(source);
            steps.Add(new MacroStep(index, depths[index], kind, title, detail, source, errors.GetValueOrDefault(index)));
        }
        return steps;
    }

    public static (MacroStepKind Kind, string Title, string Detail) Describe(string line)
    {
        List<string> tokens;
        try
        {
            tokens = MacroParser.Tokenize(line);
        }
        catch (FormatException)
        {
            return (MacroStepKind.Other, line.Trim(), string.Empty);
        }
        if (tokens.Count == 0)
        {
            var comment = line.Trim().TrimStart('#', '/').Trim();
            return (MacroStepKind.Comment, comment, string.Empty);
        }
        switch (tokens[0].ToLowerInvariant())
        {
            case "else": return (MacroStepKind.Flow, MacroText.T("Иначе", "Otherwise"), string.Empty);
            case "end": return (MacroStepKind.End, MacroText.T("Конец блока", "End of block"), string.Empty);
            case "break": return (MacroStepKind.Flow, MacroText.T("Выйти из цикла", "Leave the loop"), string.Empty);
            case "stop":
            case "exit": return (MacroStepKind.Flow, MacroText.T("Остановить макрос", "Stop the macro"), string.Empty);
        }
        var opener = Openers.Contains(tokens[0]);
        var result = MacroParser.Parse(opener ? line + "\nend" : line);
        if (!result.Success || result.Program!.Nodes.Count != 1)
            return (MacroStepKind.Other, line.Trim(), string.Empty);
        return Describe(result.Program.Nodes[0]);
    }

    private static (MacroStepKind, string, string) Describe(MacroNode node) => node switch
    {
        MacroKeyPress press => (MacroStepKind.Keyboard, MacroText.T("Нажать ", "Press ") + MacroKeys.ComboName(press.Keys),
            press.Times > 1 ? "×" + press.Times : string.Empty),
        MacroKeyState { Down: true } state => (MacroStepKind.Keyboard, MacroText.T("Зажать ", "Hold down ") + MacroKeys.ComboName(state.Keys),
            MacroText.T("до отпускания", "until released")),
        MacroKeyState state => (MacroStepKind.Keyboard, MacroText.T("Отпустить ", "Release ") + MacroKeys.ComboName(state.Keys), string.Empty),
        MacroHold hold => (MacroStepKind.Keyboard, MacroText.T("Удерживать ", "Hold ") + MacroKeys.ComboName(hold.Keys), Duration(hold.Duration)),
        MacroType type => (MacroStepKind.Text, MacroText.T("Напечатать ", "Type ") + Quoted(type.Text),
            type.CharacterDelayMilliseconds > 0 ? MacroText.T($"{type.CharacterDelayMilliseconds} мс/символ", $"{type.CharacterDelayMilliseconds} ms/char") : string.Empty),
        MacroClick click => (MacroStepKind.Mouse,
            (click.Double ? MacroText.T("Двойной клик ", "Double-click ") : MacroText.T("Клик ", "Click ")) + ButtonWord(click.Button),
            Where(click.At) + (click.Times > 1 ? " ×" + click.Times : string.Empty)),
        MacroButtonState { Down: true } state => (MacroStepKind.Mouse, MacroText.T("Зажать ", "Press and hold ") + ButtonName(state.Button), Where(state.At)),
        MacroButtonState state => (MacroStepKind.Mouse, MacroText.T("Отпустить ", "Release ") + ButtonName(state.Button), Where(state.At)),
        MacroMove { Relative: true } move => (MacroStepKind.Mouse,
            MacroText.T($"Сдвинуть курсор на {Signed(move.Target.X)}, {Signed(move.Target.Y)}", $"Move the cursor by {Signed(move.Target.X)}, {Signed(move.Target.Y)}"),
            move.DurationMilliseconds > 0 ? Milliseconds(move.DurationMilliseconds) : string.Empty),
        MacroMove move => (MacroStepKind.Mouse, MacroText.T($"Курсор → {move.Target.X}, {move.Target.Y}", $"Cursor → {move.Target.X}, {move.Target.Y}"),
            move.DurationMilliseconds > 0 ? Milliseconds(move.DurationMilliseconds) : string.Empty),
        MacroWheel wheel => (MacroStepKind.Mouse, WheelText(wheel), Where(wheel.At)),
        MacroWait wait => (MacroStepKind.Wait, MacroText.T("Пауза", "Wait"), Duration(wait.Duration)),
        MacroRepeat { Count: null } => (MacroStepKind.Flow, MacroText.T("Повторять без конца", "Repeat forever"), string.Empty),
        MacroRepeat repeat => (MacroStepKind.Flow, MacroText.T($"Повторить {repeat.Count} раз", $"Repeat {repeat.Count} times"), string.Empty),
        MacroWhile loop => (MacroStepKind.Condition, MacroText.T("Пока ", "While ") + Condition(loop.Condition), string.Empty),
        MacroIf branch => (MacroStepKind.Condition, MacroText.T("Если ", "If ") + Condition(branch.Condition), string.Empty),
        MacroWaitUntil until => (MacroStepKind.Condition, MacroText.T("Ждать, пока ", "Wait until ") + Condition(until.Condition),
            until.TimeoutMilliseconds > 0 ? MacroText.T("до ", "up to ") + Milliseconds(until.TimeoutMilliseconds) : MacroText.T("без лимита", "no limit")),
        MacroFocus focus => (MacroStepKind.Window, MacroText.T("Активировать окно ", "Activate window ") + Quoted(focus.Title), string.Empty),
        MacroCall call => (MacroStepKind.Flow, MacroText.T("Запустить макрос ", "Run macro ") + Quoted(call.Name), string.Empty),
        MacroStatus status => (MacroStepKind.Other, MacroText.T("Статус: ", "Status: ") + Quoted(status.Text), string.Empty),
        _ => (MacroStepKind.Other, node.GetType().Name, string.Empty)
    };

    private static string Condition(MacroCondition condition) => condition switch
    {
        MacroPixelCondition pixel => MacroText.T(
            $"цвет в {pixel.At.X}, {pixel.At.Y} {(pixel.Negate ? "≠" : "=")} #{pixel.Rgb:X6}",
            $"the color at {pixel.At.X}, {pixel.At.Y} {(pixel.Negate ? "≠" : "=")} #{pixel.Rgb:X6}") +
            (pixel.Tolerance > 0 ? " ±" + pixel.Tolerance : string.Empty),
        MacroWindowCondition window => window.Negate
            ? MacroText.T("не активно окно ", "the window is not ") + Quoted(window.TitleContains)
            : MacroText.T("активно окно ", "the window is ") + Quoted(window.TitleContains),
        _ => string.Empty
    };

    private static string WheelText(MacroWheel wheel)
    {
        var direction = wheel.Horizontal
            ? (wheel.Notches > 0 ? MacroText.T("вправо", "right") : MacroText.T("влево", "left"))
            : (wheel.Notches > 0 ? MacroText.T("вверх", "up") : MacroText.T("вниз", "down"));
        return MacroText.T($"Колесо {direction} ×{Math.Abs(wheel.Notches)}", $"Scroll {direction} ×{Math.Abs(wheel.Notches)}");
    }

    private static string ButtonWord(MacroButton button) => button switch
    {
        MacroButton.Right => MacroText.T("правой", "right"),
        MacroButton.Middle => MacroText.T("средней", "middle"),
        MacroButton.X1 => "X1",
        MacroButton.X2 => "X2",
        _ => MacroText.T("левой", "left")
    };

    private static string ButtonName(MacroButton button) => button switch
    {
        MacroButton.Right => MacroText.T("правую кнопку", "the right button"),
        MacroButton.Middle => MacroText.T("среднюю кнопку", "the middle button"),
        MacroButton.X1 => MacroText.T("кнопку X1", "button X1"),
        MacroButton.X2 => MacroText.T("кнопку X2", "button X2"),
        _ => MacroText.T("левую кнопку", "the left button")
    };

    private static string Where(Point? at) => at is { } point
        ? $"{point.X}, {point.Y}"
        : MacroText.T("под курсором", "at the cursor");

    private static string Signed(int value) => value.ToString("+0;-0;0", CultureInfo.InvariantCulture);

    private static string Quoted(string text)
    {
        var single = text.Replace("\r", string.Empty, StringComparison.Ordinal).Replace('\n', '⏎');
        if (single.Length > 40) single = single[..39] + "…";
        return "«" + single + "»";
    }

    public static string Duration(MacroDuration duration) => duration.Minimum == duration.Maximum
        ? Milliseconds(duration.Minimum)
        : Milliseconds(duration.Minimum) + " – " + Milliseconds(duration.Maximum);

    public static string Milliseconds(int milliseconds)
    {
        var culture = CultureInfo.CurrentCulture;
        if (milliseconds < 1000) return MacroText.T($"{milliseconds} мс", $"{milliseconds} ms");
        if (milliseconds < 60_000) return MacroText.T($"{(milliseconds / 1000d).ToString("0.##", culture)} с", $"{(milliseconds / 1000d).ToString("0.##", culture)} s");
        var minutes = milliseconds / 60_000;
        var seconds = milliseconds % 60_000 / 1000d;
        return seconds == 0
            ? MacroText.T($"{minutes} мин", $"{minutes} min")
            : MacroText.T($"{minutes} мин {seconds.ToString("0.#", culture)} с", $"{minutes} min {seconds.ToString("0.#", culture)} s");
    }

    // ----- Structure -----

    public static string[] SplitLines(string? script) =>
        (script ?? string.Empty).Replace("\r\n", "\n").Split('\n');

    private static string Command(string line)
    {
        try
        {
            var tokens = MacroParser.Tokenize(line);
            return tokens.Count == 0 ? string.Empty : tokens[0].ToLowerInvariant();
        }
        catch (FormatException)
        {
            return string.Empty;
        }
    }

    public static bool IsOpener(string line) => Openers.Contains(Command(line));

    /// <summary>The block depth of every line; else/end sit at the depth of their opener.</summary>
    public static int[] Depths(IReadOnlyList<string> lines)
    {
        var depths = new int[lines.Count];
        var depth = 0;
        for (var index = 0; index < lines.Count; index++)
        {
            var command = Command(lines[index]);
            if (command is "end" or "else") depth = Math.Max(0, depth - 1);
            depths[index] = depth;
            if (Openers.Contains(command) || command == "else") depth++;
        }
        return depths;
    }

    /// <summary>The lines that move or disappear together: a whole block for its opener, else or end.</summary>
    public static (int First, int Last) Unit(IReadOnlyList<string> lines, int index)
    {
        var command = Command(lines[index]);
        if (command is "end" or "else")
        {
            var nesting = 0;
            for (var line = index - 1; line >= 0; line--)
            {
                var other = Command(lines[line]);
                if (other == "end") nesting++;
                else if (Openers.Contains(other))
                {
                    if (nesting == 0) return Unit(lines, line);
                    nesting--;
                }
            }
            return (index, index);
        }
        if (!Openers.Contains(command)) return (index, index);
        var depth = 0;
        for (var line = index + 1; line < lines.Count; line++)
        {
            var other = Command(lines[line]);
            if (Openers.Contains(other)) depth++;
            else if (other == "end")
            {
                if (depth == 0) return (index, line);
                depth--;
            }
        }
        return (index, lines.Count - 1);
    }

    /// <summary>Indents every line by its block depth.</summary>
    public static string[] Reindent(IReadOnlyList<string> lines)
    {
        var depths = Depths(lines);
        var result = new string[lines.Count];
        for (var index = 0; index < lines.Count; index++)
        {
            var text = lines[index].Trim();
            result[index] = text.Length == 0 ? string.Empty : string.Concat(Enumerable.Repeat(Indent, depths[index])) + text;
        }
        return result;
    }

    /// <summary>
    /// Widens a selection of lines so it never cuts a block in half: every block it touches
    /// partly (an opener, else or end inside the range) is taken whole.
    /// </summary>
    public static (int First, int Last) Span(IReadOnlyList<string> lines, int firstIndex, int lastIndex)
    {
        if (lines.Count == 0) return (0, -1);
        var first = Math.Clamp(Math.Min(firstIndex, lastIndex), 0, lines.Count - 1);
        var last = Math.Clamp(Math.Max(firstIndex, lastIndex), 0, lines.Count - 1);
        bool changed;
        do
        {
            changed = false;
            for (var index = first; index <= last; index++)
            {
                var (unitFirst, unitLast) = Unit(lines, index);
                if (unitFirst < first) { first = unitFirst; changed = true; }
                if (unitLast > last) { last = unitLast; changed = true; }
            }
        } while (changed);
        return (first, last);
    }

    /// <summary>The lines of a span as a stand-alone script (indented from depth 0), for the clipboard.</summary>
    public static string[] Fragment(IReadOnlyList<string> lines, int firstIndex, int lastIndex)
    {
        var (first, last) = Span(lines, firstIndex, lastIndex);
        if (last < first) return [];
        return Reindent(lines.Skip(first).Take(last - first + 1).ToList());
    }

    /// <summary>
    /// Turns clipboard text or another macro into lines to insert: line breaks normalized,
    /// leading and trailing blank lines dropped. Returns an empty array when there is nothing to insert.
    /// </summary>
    public static string[] Clean(string? text)
    {
        var list = SplitLines(text).Select(line => line.TrimEnd()).ToList();
        while (list.Count > 0 && list[0].Trim().Length == 0) list.RemoveAt(0);
        while (list.Count > 0 && list[^1].Trim().Length == 0) list.RemoveAt(list.Count - 1);
        return list.ToArray();
    }

    /// <summary>Another macro's steps for embedding, introduced by a comment naming it.</summary>
    public static string[] Embed(string name, string? script)
    {
        var body = Clean(script);
        if (body.Length == 0) return [];
        return [MacroText.T("# — из макроса «", "# — from macro “") + name + MacroText.T("» —", "” —"), .. body];
    }

    public static string[] RemoveRange(IReadOnlyList<string> lines, int firstIndex, int lastIndex, out int first, out int removed)
    {
        var list = lines.ToList();
        (first, var last) = Span(list, firstIndex, lastIndex);
        removed = last - first + 1;
        list.RemoveRange(first, removed);
        return Reindent(list);
    }

    public static string[] DuplicateRange(IReadOnlyList<string> lines, int firstIndex, int lastIndex, out int newFirst, out int count)
    {
        var list = lines.ToList();
        var (first, last) = Span(list, firstIndex, lastIndex);
        count = last - first + 1;
        list.InsertRange(last + 1, list.GetRange(first, count));
        newFirst = last + 1;
        return Reindent(list);
    }

    /// <summary>
    /// Moves a span one line up or down (past blank lines): the neighbouring line goes to the other side,
    /// so a span walks into and out of blocks one step at a time. Returns null at the edges.
    /// </summary>
    public static string[]? MoveRange(IReadOnlyList<string> lines, int firstIndex, int lastIndex, int direction, out int newFirst)
    {
        var list = lines.ToList();
        var (first, last) = Span(list, firstIndex, lastIndex);
        newFirst = first;
        var neighbour = direction < 0 ? first - 1 : last + 1;
        while (neighbour >= 0 && neighbour < list.Count && list[neighbour].Trim().Length == 0)
            neighbour += direction < 0 ? -1 : 1;
        if (neighbour < 0 || neighbour >= list.Count) return null;
        var moved = list[neighbour];
        list.RemoveAt(neighbour);
        if (direction < 0)
        {
            // The span shifted up by one after the removal above it; the line goes right below it.
            list.Insert(last, moved);
            newFirst = first - 1;
        }
        else
        {
            list.Insert(first, moved);
            newFirst = first + 1;
        }
        return Reindent(list);
    }

    /// <summary>Moves a step (with its block) one line up or down, past blank lines. Returns null if it cannot move.</summary>
    public static string[]? Move(IReadOnlyList<string> lines, int index, int direction, out int newIndex) =>
        MoveRange(lines, index, index, direction, out newIndex);

    public static string[] Remove(IReadOnlyList<string> lines, int index, out int removed)
    {
        var list = lines.ToList();
        var (first, last) = Unit(list, index);
        removed = last - first + 1;
        list.RemoveRange(first, removed);
        return Reindent(list);
    }

    public static string[] Duplicate(IReadOnlyList<string> lines, int index, out int newIndex)
    {
        var list = lines.ToList();
        var (first, last) = Unit(list, index);
        list.InsertRange(last + 1, list.GetRange(first, last - first + 1));
        newIndex = last + 1;
        return Reindent(list);
    }

    public static string[] Replace(IReadOnlyList<string> lines, int index, string line)
    {
        var list = lines.ToList();
        list[index] = line;
        return Reindent(list);
    }

    /// <summary>Inserts lines after a step (after its whole block); returns the index of the first new line.</summary>
    public static string[] InsertAfter(IReadOnlyList<string> lines, int index, IReadOnlyList<string> newLines, out int newIndex)
    {
        var list = lines.ToList();
        if (list.Count == 1 && list[0].Trim().Length == 0) list.Clear();
        var at = index < 0 || list.Count == 0 ? list.Count : Unit(list, index).Last + 1;
        // Inserting after an opener puts the new lines inside its block.
        if (index >= 0 && index < list.Count && IsOpener(list[index])) at = index + 1;
        list.InsertRange(at, newLines);
        newIndex = at;
        return Reindent(list);
    }

    // ----- Editing one step -----

    /// <summary>Splits a line into the fields a person can change, or one raw field when there is no form for it.</summary>
    public static MacroStepTemplate Template(string line)
    {
        List<string> tokens;
        try
        {
            tokens = MacroParser.Tokenize(line);
        }
        catch (FormatException)
        {
            return Raw(line);
        }
        if (tokens.Count == 0) return Raw(line);
        var command = tokens[0].ToLowerInvariant();
        var args = tokens.Skip(1).ToList();
        string Arg(int index) => index < args.Count ? args[index] : string.Empty;
        MacroField Keys(string value) => new(MacroFieldKind.Keys, MacroText.T("Клавиши", "Keys"), value);
        MacroField Point(string x, string y, bool optional) =>
            new(MacroFieldKind.Point, MacroText.T("Координаты", "Position"), x.Length > 0 ? $"{x} {y}" : string.Empty, optional);
        try
        {
            switch (command)
            {
                case "key":
                case "press":
                    return new(command, [Keys(Arg(0)),
                        new(MacroFieldKind.Number, TimesLabel, args.Count > 1 ? Arg(1).TrimStart('x', 'X') : "1", true, 1, 10_000)]);
                case "hold":
                    return new(command, [Keys(Arg(0)), new(MacroFieldKind.Duration, MacroText.T("Сколько держать", "How long"), Arg(1))]);
                case "down":
                case "up":
                    return new(command, [Keys(Arg(0))]);
                case "type":
                case "text":
                    return new(command, [new(MacroFieldKind.Text, MacroText.T("Текст", "Text"), Arg(0)),
                        new(MacroFieldKind.Number, MacroText.T("Пауза между символами, мс", "Delay between characters, ms"), Arg(1), true, 0, 5000)]);
                case "click":
                case "dclick":
                case "rclick":
                case "mclick":
                {
                    var rest = args.ToList();
                    var fields = new List<MacroField>();
                    if (command == "click")
                    {
                        var button = rest.Count > 0 && IsButton(rest[0]) ? rest[0].ToLowerInvariant() : "left";
                        if (rest.Count > 0 && IsButton(rest[0])) rest.RemoveAt(0);
                        fields.Add(new(MacroFieldKind.Button, MacroText.T("Кнопка", "Button"), ButtonToken(button)));
                    }
                    var times = "1";
                    if (rest.Count > 0 && rest[^1].Length > 1 && rest[^1][0] is 'x' or 'X' && int.TryParse(rest[^1][1..], out _))
                    {
                        times = rest[^1][1..];
                        rest.RemoveAt(rest.Count - 1);
                    }
                    if (rest.Count is not (0 or 2)) return Raw(line);
                    fields.Add(Point(rest.ElementAtOrDefault(0) ?? string.Empty, rest.ElementAtOrDefault(1) ?? string.Empty, true));
                    fields.Add(new(MacroFieldKind.Number, TimesLabel, times, true, 1, 10_000));
                    return new(command, fields);
                }
                case "mdown":
                case "mup":
                {
                    var rest = args.ToList();
                    var button = rest.Count > 0 && IsButton(rest[0]) ? rest[0] : "left";
                    if (rest.Count > 0 && IsButton(rest[0])) rest.RemoveAt(0);
                    if (rest.Count is not (0 or 2)) return Raw(line);
                    return new(command, [new(MacroFieldKind.Button, MacroText.T("Кнопка", "Button"), ButtonToken(button)),
                        Point(rest.ElementAtOrDefault(0) ?? string.Empty, rest.ElementAtOrDefault(1) ?? string.Empty, true)]);
                }
                case "move":
                case "moverel":
                    if (args.Count is not (2 or 3)) return Raw(line);
                    return new(command, [
                        new(MacroFieldKind.Point, command == "move" ? MacroText.T("Куда", "Target") : MacroText.T("Сдвиг", "Offset"), $"{Arg(0)} {Arg(1)}"),
                        new(MacroFieldKind.Number, MacroText.T("Длительность движения, мс", "Move duration, ms"), Arg(2), true, 0, 60_000)]);
                case "wheel":
                case "hwheel":
                    if (args.Count is not (1 or 3)) return Raw(line);
                    return new(command, [
                        new(MacroFieldKind.Number, command == "wheel"
                            ? MacroText.T("Деления (+ вверх, − вниз)", "Notches (+ up, − down)")
                            : MacroText.T("Деления (+ вправо, − влево)", "Notches (+ right, − left)"), Arg(0), false, -100, 100),
                        Point(Arg(1), Arg(2), true)]);
                case "wait":
                case "sleep":
                case "delay":
                    return new(command, [new(MacroFieldKind.Duration, MacroText.T("Длительность", "Duration"), Arg(0))]);
                case "repeat":
                case "loop":
                    return new(command, [new(MacroFieldKind.Number, MacroText.T("Повторов (пусто — без конца)", "Repeats (empty: forever)"), Arg(0), true, 1, 1_000_000)]);
                case "focus":
                case "activate":
                    return new(command, [new(MacroFieldKind.Text, MacroText.T("Часть заголовка окна", "Part of the window title"), Arg(0))]);
                case "call":
                case "run":
                    return new(command, [new(MacroFieldKind.Text, MacroText.T("Имя макроса", "Macro name"), Arg(0))]);
                case "status":
                case "say":
                    return new(command, [new(MacroFieldKind.Text, MacroText.T("Сообщение", "Message"), Arg(0))]);
                case "waitwindow":
                {
                    var timeout = args.FindIndex(arg => arg.Equals("timeout", StringComparison.OrdinalIgnoreCase));
                    var title = timeout == 0 ? string.Empty : Arg(0);
                    return new(command, [new(MacroFieldKind.Text, MacroText.T("Часть заголовка окна", "Part of the window title"), title),
                        new(MacroFieldKind.Duration, TimeoutLabel, timeout >= 0 ? Arg(timeout + 1) : string.Empty, true)]);
                }
                default:
                    return Raw(line);
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            return Raw(line);
        }
    }

    private static MacroStepTemplate Raw(string line) =>
        new(string.Empty, [new(MacroFieldKind.Raw, MacroText.T("Команда", "Command"), line.Trim())]);

    public static bool CanEdit(string line) => Command(line) is not ("else" or "end");

    /// <summary>Checks one line on its own; block openers are checked with a closing end.</summary>
    public static string? Validate(string line)
    {
        if (line.Trim().Length == 0) return MacroText.T("Пустая команда.", "The command is empty.");
        var command = Command(line);
        if (command is "break" or "stop" or "exit") return null;
        var result = MacroParser.Parse(IsOpener(line) ? line + "\nend" : line);
        return result.Success ? null : result.Errors[0].Message;
    }

    private static bool IsButton(string token) => token.ToLowerInvariant() is
        "left" or "l" or "right" or "r" or "middle" or "m" or "x1" or "back" or "x2" or "forward";

    private static string ButtonToken(string token) => token.ToLowerInvariant() switch
    {
        "r" or "right" => "right",
        "m" or "middle" => "middle",
        "x1" or "back" => "x1",
        "x2" or "forward" => "x2",
        _ => "left"
    };
}
