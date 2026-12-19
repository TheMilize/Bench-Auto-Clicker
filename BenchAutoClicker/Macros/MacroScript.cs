using System.Drawing;
using System.Globalization;
using System.Text;

namespace BenchAutoClicker;

public enum MacroButton
{
    Left,
    Right,
    Middle,
    X1,
    X2
}

public abstract record MacroNode(int Line);

public sealed record MacroKeyPress(int Line, ushort[] Keys, int Times) : MacroNode(Line);
public sealed record MacroKeyState(int Line, ushort[] Keys, bool Down) : MacroNode(Line);
public sealed record MacroHold(int Line, ushort[] Keys, MacroDuration Duration) : MacroNode(Line);
public sealed record MacroType(int Line, string Text, int CharacterDelayMilliseconds) : MacroNode(Line);
public sealed record MacroClick(int Line, MacroButton Button, Point? At, bool Double, int Times) : MacroNode(Line);
public sealed record MacroButtonState(int Line, MacroButton Button, bool Down, Point? At) : MacroNode(Line);
public sealed record MacroMove(int Line, Point Target, bool Relative, int DurationMilliseconds) : MacroNode(Line);
public sealed record MacroWheel(int Line, int Notches, bool Horizontal, Point? At) : MacroNode(Line);
public sealed record MacroWait(int Line, MacroDuration Duration) : MacroNode(Line);
public sealed record MacroRepeat(int Line, int? Count, IReadOnlyList<MacroNode> Body) : MacroNode(Line);
public sealed record MacroWhile(int Line, MacroCondition Condition, IReadOnlyList<MacroNode> Body) : MacroNode(Line);
public sealed record MacroIf(int Line, MacroCondition Condition, IReadOnlyList<MacroNode> Then, IReadOnlyList<MacroNode> Else) : MacroNode(Line);
public sealed record MacroWaitUntil(int Line, MacroCondition Condition, int TimeoutMilliseconds) : MacroNode(Line);
public sealed record MacroFocus(int Line, string Title) : MacroNode(Line);
public sealed record MacroCall(int Line, string Name) : MacroNode(Line);
public sealed record MacroStatus(int Line, string Text) : MacroNode(Line);
public sealed record MacroBreak(int Line) : MacroNode(Line);
public sealed record MacroStop(int Line) : MacroNode(Line);

public abstract record MacroCondition(bool Negate);
public sealed record MacroPixelCondition(Point At, int Rgb, int Tolerance, bool Negate) : MacroCondition(Negate);
public sealed record MacroWindowCondition(string TitleContains, bool Negate) : MacroCondition(Negate);

/// <summary>A fixed wait or an inclusive random range, in milliseconds.</summary>
public readonly record struct MacroDuration(int Minimum, int Maximum)
{
    public double Average => (Minimum + Maximum) / 2d;
    public override string ToString() => Minimum == Maximum ? Format(Minimum) : $"{Format(Minimum)}..{Format(Maximum)}";

    private static string Format(int milliseconds) => milliseconds >= 1000 && milliseconds % 100 == 0
        ? (milliseconds / 1000d).ToString("0.#", CultureInfo.InvariantCulture) + "s"
        : milliseconds.ToString(CultureInfo.InvariantCulture);
}

public sealed record MacroError(int Line, string Message)
{
    public override string ToString() => MacroText.T($"Строка {Line}: {Message}", $"Line {Line}: {Message}");
}

public sealed class MacroProgram
{
    public MacroProgram(IReadOnlyList<MacroNode> nodes, IReadOnlyList<string> calls)
    {
        Nodes = nodes;
        Calls = calls;
    }

    public IReadOnlyList<MacroNode> Nodes { get; }

    /// <summary>Names of macros this program calls, in order of appearance.</summary>
    public IReadOnlyList<string> Calls { get; }

    public static MacroProgram Empty { get; } = new([], []);

    public int CountActions() => Count(Nodes);

    private static int Count(IEnumerable<MacroNode> nodes) => nodes.Sum(node => node switch
    {
        MacroRepeat repeat => 1 + Count(repeat.Body),
        MacroWhile loop => 1 + Count(loop.Body),
        MacroIf branch => 1 + Count(branch.Then) + Count(branch.Else),
        _ => 1
    });

    /// <summary>Average duration of one pass, or null when it contains an endless or conditional loop.</summary>
    public TimeSpan? EstimateDuration() => Estimate(Nodes) is { } milliseconds
        ? TimeSpan.FromMilliseconds(milliseconds)
        : null;

    private static double? Estimate(IEnumerable<MacroNode> nodes)
    {
        double total = 0;
        foreach (var node in nodes)
        {
            double? part = node switch
            {
                MacroWait wait => wait.Duration.Average,
                MacroHold hold => hold.Duration.Average,
                MacroMove move => move.DurationMilliseconds,
                MacroType type => type.Text.Length * (double)type.CharacterDelayMilliseconds,
                MacroKeyPress press => press.Times * (double)MacroPlayer.KeyTapMilliseconds +
                                       (press.Times - 1) * (double)MacroPlayer.RepeatGapMilliseconds,
                MacroClick click => click.Times * (double)MacroPlayer.ClickHoldMilliseconds * (click.Double ? 3 : 1) +
                                    (click.Times - 1) * (double)MacroPlayer.RepeatGapMilliseconds,
                MacroRepeat { Count: { } count } repeat => Estimate(repeat.Body) * count,
                MacroRepeat => null,
                MacroWhile => null,
                MacroWaitUntil => null,
                MacroIf branch => Estimate(branch.Then) is { } a && Estimate(branch.Else) is { } b ? Math.Max(a, b) : null,
                _ => 0
            };
            if (part is null) return null;
            total += part.Value;
        }
        return total;
    }
}

public sealed record MacroParseResult(MacroProgram? Program, IReadOnlyList<MacroError> Errors)
{
    public bool Success => Program is not null && Errors.Count == 0;
}

internal static class MacroText
{
    public static string T(string russian, string english) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? russian : english;
}

public static class MacroParser
{
    public const int MaximumWaitMilliseconds = 86_400_000;
    public const int MaximumNesting = 32;

    private enum BlockKind { Root, Repeat, While, If }

    private sealed class Block(BlockKind kind, int line)
    {
        public BlockKind Kind { get; } = kind;
        public int Line { get; } = line;
        public List<MacroNode> Nodes { get; } = [];
        public List<MacroNode>? ElseNodes { get; set; }
        public int? Count { get; init; }
        public MacroCondition? Condition { get; init; }
        public List<MacroNode> Target => ElseNodes ?? Nodes;
    }

    public static MacroParseResult Parse(string? script)
    {
        var errors = new List<MacroError>();
        var calls = new List<string>();
        var stack = new Stack<Block>();
        stack.Push(new Block(BlockKind.Root, 0));
        var lines = (script ?? string.Empty).Replace("\r\n", "\n").Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var lineNumber = index + 1;
            List<string> tokens;
            try
            {
                tokens = Tokenize(lines[index]);
            }
            catch (FormatException exception)
            {
                errors.Add(new MacroError(lineNumber, exception.Message));
                continue;
            }
            if (tokens.Count == 0) continue;
            try
            {
                ParseLine(lineNumber, tokens, stack, calls);
            }
            catch (FormatException exception)
            {
                errors.Add(new MacroError(lineNumber, exception.Message));
            }
        }

        while (stack.Count > 1)
        {
            var open = stack.Pop();
            errors.Add(new MacroError(open.Line, MacroText.T("блок не закрыт командой end.", "block is missing its end.")));
        }
        return errors.Count == 0
            ? new MacroParseResult(new MacroProgram(stack.Peek().Nodes, calls.Distinct(StringComparer.OrdinalIgnoreCase).ToArray()), errors)
            : new MacroParseResult(null, errors);
    }

    private static void ParseLine(int line, List<string> tokens, Stack<Block> stack, List<string> calls)
    {
        var command = tokens[0].ToLowerInvariant();
        var args = tokens.Skip(1).ToList();
        var target = stack.Peek().Target;
        switch (command)
        {
            case "key":
            case "press":
            {
                Usage(args.Count is 1 or 2, "key <Ctrl+Shift+S> [x3]");
                var keys = Combo(args[0]);
                var times = args.Count == 2 ? Times(args[1]) : 1;
                target.Add(new MacroKeyPress(line, keys, times));
                break;
            }
            case "down":
            case "up":
                Usage(args.Count == 1, $"{command} <Shift>");
                target.Add(new MacroKeyState(line, Combo(args[0]), command == "down"));
                break;
            case "hold":
                Usage(args.Count == 2, "hold <W> <1.5s>");
                target.Add(new MacroHold(line, Combo(args[0]), Duration(args[1])));
                break;
            case "type":
            case "text":
            {
                Usage(args.Count is 1 or 2, "type \"text\" [30]");
                var delay = args.Count == 2 ? Duration(args[1]) : new MacroDuration(0, 0);
                Require(delay.Minimum == delay.Maximum && delay.Minimum <= 5000,
                    MacroText.T("задержка между символами — одно число до 5 с.", "the per-character delay must be one value up to 5 s."));
                Require(args[0].Length <= 100_000, MacroText.T("текст слишком длинный.", "the text is too long."));
                target.Add(new MacroType(line, args[0], delay.Minimum));
                break;
            }
            case "click":
            case "dclick":
            case "rclick":
            case "mclick":
                target.Add(ParseClick(line, command, args));
                break;
            case "mdown":
            case "mup":
            {
                var button = MacroButton.Left;
                var rest = args;
                if (rest.Count > 0 && TryButton(rest[0], out var parsed))
                {
                    button = parsed;
                    rest = rest.Skip(1).ToList();
                }
                Usage(rest.Count is 0 or 2, $"{command} [left|right|middle|x1|x2] [x y]");
                target.Add(new MacroButtonState(line, button, command == "mdown", rest.Count == 2 ? PointArg(rest[0], rest[1]) : null));
                break;
            }
            case "move":
            case "moverel":
            {
                Usage(args.Count is 2 or 3, $"{command} <x> <y> [300ms]");
                var duration = args.Count == 3 ? Duration(args[2]) : new MacroDuration(0, 0);
                Require(duration.Minimum == duration.Maximum && duration.Minimum <= 60_000,
                    MacroText.T("длительность движения — одно число до 60 с.", "the move duration must be one value up to 60 s."));
                target.Add(new MacroMove(line, PointArg(args[0], args[1]), command == "moverel", duration.Minimum));
                break;
            }
            case "wheel":
            case "hwheel":
            {
                Usage(args.Count is 1 or 3, $"{command} <±notches> [x y]");
                var notches = Integer(args[0], -100, 100);
                Require(notches != 0, MacroText.T("укажите ненулевое число делений.", "use a non-zero number of notches."));
                target.Add(new MacroWheel(line, notches, command == "hwheel", args.Count == 3 ? PointArg(args[1], args[2]) : null));
                break;
            }
            case "wait":
            case "sleep":
            case "delay":
                Usage(args.Count == 1, "wait <500 | 1.5s | 200..800>");
                target.Add(new MacroWait(line, Duration(args[0])));
                break;
            case "repeat":
            case "loop":
            {
                Usage(args.Count <= 1, "repeat [count]");
                Nesting(stack);
                int? count = args.Count == 1 && !args[0].Equals("forever", StringComparison.OrdinalIgnoreCase)
                    ? Integer(args[0], 1, 1_000_000)
                    : null;
                stack.Push(new Block(BlockKind.Repeat, line) { Count = count });
                break;
            }
            case "while":
                Nesting(stack);
                stack.Push(new Block(BlockKind.While, line) { Condition = Condition(args) });
                break;
            case "if":
                Nesting(stack);
                stack.Push(new Block(BlockKind.If, line) { Condition = Condition(args) });
                break;
            case "else":
            {
                Usage(args.Count == 0, "else");
                var block = stack.Peek();
                Require(block.Kind == BlockKind.If && block.ElseNodes is null,
                    MacroText.T("else без соответствующего if.", "else without a matching if."));
                block.ElseNodes = [];
                break;
            }
            case "end":
            {
                Usage(args.Count == 0, "end");
                Require(stack.Count > 1, MacroText.T("лишний end.", "unexpected end."));
                var block = stack.Pop();
                MacroNode node = block.Kind switch
                {
                    BlockKind.Repeat => new MacroRepeat(block.Line, block.Count, block.Nodes),
                    BlockKind.While => new MacroWhile(block.Line, block.Condition!, block.Nodes),
                    _ => new MacroIf(block.Line, block.Condition!, block.Nodes, block.ElseNodes ?? [])
                };
                stack.Peek().Target.Add(node);
                break;
            }
            case "waituntil":
            case "waitpixel":
            case "waitwindow":
            {
                var conditionTokens = new List<string>(args);
                var timeout = 0;
                var timeoutIndex = conditionTokens.FindIndex(token => token.Equals("timeout", StringComparison.OrdinalIgnoreCase));
                if (timeoutIndex >= 0)
                {
                    Usage(timeoutIndex == conditionTokens.Count - 2, "… timeout <10s>");
                    var duration = Duration(conditionTokens[^1]);
                    Require(duration.Minimum == duration.Maximum, MacroText.T("тайм-аут — одно значение.", "the timeout must be one value."));
                    timeout = duration.Minimum;
                    conditionTokens.RemoveRange(timeoutIndex, 2);
                }
                if (command == "waitpixel") conditionTokens.Insert(0, "pixel");
                if (command == "waitwindow") conditionTokens.Insert(0, "window");
                target.Add(new MacroWaitUntil(line, Condition(conditionTokens), timeout));
                break;
            }
            case "focus":
            case "activate":
                Usage(args.Count == 1 && args[0].Length > 0, "focus \"window title\"");
                target.Add(new MacroFocus(line, args[0]));
                break;
            case "call":
            case "run":
                Usage(args.Count == 1 && args[0].Length > 0, "call \"macro name\"");
                calls.Add(args[0]);
                target.Add(new MacroCall(line, args[0]));
                break;
            case "status":
            case "say":
                Usage(args.Count == 1, "status \"text\"");
                target.Add(new MacroStatus(line, args[0]));
                break;
            case "break":
                Usage(args.Count == 0, "break");
                Require(stack.Any(block => block.Kind is BlockKind.Repeat or BlockKind.While),
                    MacroText.T("break можно использовать только внутри repeat или while.", "break works only inside repeat or while."));
                target.Add(new MacroBreak(line));
                break;
            case "stop":
            case "exit":
                Usage(args.Count == 0, "stop");
                target.Add(new MacroStop(line));
                break;
            default:
                throw new FormatException(MacroText.T($"неизвестная команда «{tokens[0]}».", $"unknown command “{tokens[0]}”."));
        }
    }

    private static MacroNode ParseClick(int line, string command, List<string> args)
    {
        var button = command switch
        {
            "rclick" => MacroButton.Right,
            "mclick" => MacroButton.Middle,
            _ => MacroButton.Left
        };
        var rest = args.ToList();
        if (command == "click" && rest.Count > 0 && TryButton(rest[0], out var parsed))
        {
            button = parsed;
            rest.RemoveAt(0);
        }
        var times = 1;
        if (rest.Count > 0 && rest[^1].StartsWith('x') && rest[^1].Length > 1)
        {
            times = Times(rest[^1]);
            rest.RemoveAt(rest.Count - 1);
        }
        Usage(rest.Count is 0 or 2, $"{command} [left|right|middle|x1|x2] [x y] [x2]");
        return new MacroClick(line, button, rest.Count == 2 ? PointArg(rest[0], rest[1]) : null, command == "dclick", times);
    }

    private static MacroCondition Condition(List<string> args)
    {
        var negate = false;
        var rest = args.ToList();
        if (rest.Count > 0 && rest[0].Equals("not", StringComparison.OrdinalIgnoreCase))
        {
            negate = true;
            rest.RemoveAt(0);
        }
        Usage(rest.Count > 0, "pixel <x> <y> <#RRGGBB> [tolerance] | window \"title\"");
        switch (rest[0].ToLowerInvariant())
        {
            case "pixel":
            case "color":
            {
                Usage(rest.Count is 4 or 5, "pixel <x> <y> <#RRGGBB> [tolerance 0-255]");
                var tolerance = rest.Count == 5 ? Integer(rest[4], 0, 255) : 10;
                return new MacroPixelCondition(PointArg(rest[1], rest[2]), Color(rest[3]), tolerance, negate);
            }
            case "window":
                Usage(rest.Count == 2 && rest[1].Length > 0, "window \"title\"");
                return new MacroWindowCondition(rest[1], negate);
            default:
                throw new FormatException(MacroText.T(
                    "условие должно начинаться с pixel или window.", "a condition must start with pixel or window."));
        }
    }

    private static void Nesting(Stack<Block> stack) => Require(stack.Count <= MaximumNesting,
        MacroText.T("слишком глубокая вложенность блоков.", "blocks are nested too deeply."));

    private static ushort[] Combo(string text) => MacroKeys.TryParseCombo(text, out var keys)
        ? keys
        : throw new FormatException(MacroText.T($"неизвестная клавиша или сочетание «{text}».", $"unknown key or shortcut “{text}”."));

    private static int Times(string text)
    {
        var value = text.StartsWith('x') || text.StartsWith('X') ? text[1..] : text;
        return Integer(value, 1, 10_000);
    }

    private static bool TryButton(string text, out MacroButton button)
    {
        switch (text.ToLowerInvariant())
        {
            case "left": case "l": button = MacroButton.Left; return true;
            case "right": case "r": button = MacroButton.Right; return true;
            case "middle": case "m": button = MacroButton.Middle; return true;
            case "x1": case "back": button = MacroButton.X1; return true;
            case "x2": case "forward": button = MacroButton.X2; return true;
            default: button = MacroButton.Left; return false;
        }
    }

    private static Point PointArg(string x, string y) =>
        new(Integer(x, -100_000, 100_000), Integer(y, -100_000, 100_000));

    private static int Integer(string text, int minimum, int maximum)
    {
        if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
            throw new FormatException(MacroText.T($"ожидалось целое число вместо «{text}».", $"expected a whole number instead of “{text}”."));
        if (value < minimum || value > maximum)
            throw new FormatException(MacroText.T($"{value} вне диапазона {minimum}…{maximum}.", $"{value} is outside {minimum}…{maximum}."));
        return value;
    }

    private static int Color(string text)
    {
        var hex = text.TrimStart('#');
        if (hex.Length == 6 && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)) return rgb;
        throw new FormatException(MacroText.T($"цвет записывается как #RRGGBB, а не «{text}».", $"write colors as #RRGGBB, not “{text}”."));
    }

    internal static MacroDuration Duration(string text)
    {
        var separator = text.IndexOf("..", StringComparison.Ordinal);
        if (separator >= 0)
        {
            var minimum = Milliseconds(text[..separator]);
            var maximum = Milliseconds(text[(separator + 2)..]);
            Require(minimum <= maximum, MacroText.T("начало диапазона больше конца.", "the range start is greater than its end."));
            return new MacroDuration(minimum, maximum);
        }
        var value = Milliseconds(text);
        return new MacroDuration(value, value);
    }

    private static int Milliseconds(string text)
    {
        var value = text.Trim().ToLowerInvariant();
        double multiplier = 1;
        if (value.EndsWith("ms", StringComparison.Ordinal)) value = value[..^2];
        else if (value.EndsWith('s')) { value = value[..^1]; multiplier = 1000; }
        else if (value.EndsWith('m')) { value = value[..^1]; multiplier = 60_000; }
        else if (value.EndsWith('h')) { value = value[..^1]; multiplier = 3_600_000; }
        if (!double.TryParse(value.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
            || !double.IsFinite(number))
            throw new FormatException(MacroText.T($"неверная длительность «{text}». Пример: 500, 1.5s, 2m.", $"invalid duration “{text}”. Examples: 500, 1.5s, 2m."));
        var milliseconds = number * multiplier;
        if (milliseconds > MaximumWaitMilliseconds)
            throw new FormatException(MacroText.T("длительность больше 24 часов.", "the duration exceeds 24 hours."));
        return (int)Math.Round(milliseconds);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new FormatException(message);
    }

    private static void Usage(bool condition, string usage)
    {
        if (!condition) throw new FormatException(MacroText.T($"ожидается: {usage}", $"expected: {usage}"));
    }

    internal static List<string> Tokenize(string line)
    {
        var tokens = new List<string>();
        var index = 0;
        while (index < line.Length)
        {
            var character = line[index];
            if (char.IsWhiteSpace(character))
            {
                index++;
                continue;
            }
            if (character == '#' && tokens.Count == 0) break;
            if (character == '/' && index + 1 < line.Length && line[index + 1] == '/') break;
            if (character == '"')
            {
                var builder = new StringBuilder();
                index++;
                var closed = false;
                while (index < line.Length)
                {
                    var current = line[index++];
                    if (current == '"')
                    {
                        closed = true;
                        break;
                    }
                    if (current == '\\' && index < line.Length)
                    {
                        var escaped = line[index++];
                        builder.Append(escaped switch { 'n' => '\n', 't' => '\t', _ => escaped });
                        continue;
                    }
                    builder.Append(current);
                }
                if (!closed) throw new FormatException(MacroText.T("не закрыта кавычка.", "a quote is not closed."));
                tokens.Add(builder.ToString());
                continue;
            }
            var start = index;
            while (index < line.Length && !char.IsWhiteSpace(line[index])) index++;
            tokens.Add(line[start..index]);
        }
        return tokens;
    }

    /// <summary>Quotes text for a script line, escaping quotes, backslashes and line breaks.</summary>
    public static string Quote(string text) => "\"" + text
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal)
        .Replace("\r\n", "\\n", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal)
        .Replace("\t", "\\t", StringComparison.Ordinal) + "\"";
}
