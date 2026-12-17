using System.Drawing;
using System.Globalization;
using System.Text;

namespace BenchAutoClicker;

public enum MacroImportStatus
{
    New,
    Renamed,
    AlreadyPresent
}

public sealed record MacroPackageEntry(string Name, string Script);

public sealed record MacroPackageContent(IReadOnlyList<MacroPackageEntry> Entries, Size? Screen);

public sealed record MacroImportItem(
    string SourceName,
    string TargetName,
    string Script,
    MacroImportStatus Status,
    IReadOnlyList<MacroError> Errors);

/// <summary>
/// A shareable file: one macro plus every macro it calls. Header lines start with "#!",
/// so the file remains readable text and each section is an ordinary script.
/// </summary>
public static class MacroPackage
{
    private const string Header = "#! bench-macro-package 1";
    private const string ScreenPrefix = "#! screen ";
    private const string MacroPrefix = "#! macro ";
    public const int MaximumMacros = 64;

    /// <summary>Builds a package and returns the names of called macros that could not be found.</summary>
    public static string Pack(string mainName, Func<string, string?> load, Size? screen, out IReadOnlyList<string> missing)
    {
        var entries = new List<MacroPackageEntry>();
        var missingNames = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();
        queue.Enqueue(mainName);
        while (queue.Count > 0 && entries.Count < MaximumMacros)
        {
            var name = queue.Dequeue();
            if (!seen.Add(name)) continue;
            var script = load(name);
            if (script is null)
            {
                missingNames.Add(name);
                continue;
            }
            entries.Add(new MacroPackageEntry(name, script));
            if (MacroParser.Parse(script).Program is { } program)
                foreach (var call in program.Calls) queue.Enqueue(call);
        }
        missing = missingNames;

        var builder = new StringBuilder();
        builder.Append(Header).Append("\r\n");
        if (screen is { } size) builder.Append(ScreenPrefix).Append(size.Width).Append('x').Append(size.Height).Append("\r\n");
        foreach (var entry in entries)
        {
            builder.Append(MacroPrefix).Append(MacroParser.Quote(entry.Name)).Append("\r\n");
            builder.Append(NormalizeNewLines(entry.Script).TrimEnd('\r', '\n')).Append("\r\n");
        }
        return builder.ToString();
    }

    /// <summary>Reads a package, or a plain script that becomes one macro named after its file.</summary>
    public static MacroPackageContent Unpack(string text, string fallbackName)
    {
        var lines = NormalizeNewLines(text).Split("\r\n");
        Size? screen = null;
        var entries = new List<MacroPackageEntry>();
        string? currentName = null;
        var current = new StringBuilder();
        var isPackage = lines.Any(line => line.StartsWith(MacroPrefix, StringComparison.Ordinal));
        if (!isPackage)
        {
            return new MacroPackageContent([new MacroPackageEntry(MacroLibrary.Clean(fallbackName), NormalizeNewLines(text))], null);
        }

        void Flush()
        {
            if (currentName is null) return;
            entries.Add(new MacroPackageEntry(currentName, current.ToString().TrimEnd('\r', '\n')));
            current.Clear();
        }

        foreach (var line in lines)
        {
            if (line.StartsWith(ScreenPrefix, StringComparison.Ordinal))
            {
                var parts = line[ScreenPrefix.Length..].Trim().Split('x');
                if (parts.Length == 2 &&
                    int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var width) &&
                    int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var height))
                    screen = new Size(width, height);
                continue;
            }
            if (line.StartsWith(MacroPrefix, StringComparison.Ordinal))
            {
                Flush();
                List<string> tokens;
                try
                {
                    tokens = MacroParser.Tokenize(line[MacroPrefix.Length..]);
                }
                catch (FormatException)
                {
                    tokens = [];
                }
                currentName = MacroLibrary.Clean(tokens.Count > 0 ? tokens[0] : fallbackName);
                continue;
            }
            if (line.StartsWith("#! ", StringComparison.Ordinal) || currentName is null) continue;
            current.Append(line).Append("\r\n");
        }
        Flush();
        return new MacroPackageContent(entries.Take(MaximumMacros).ToArray(), screen);
    }

    /// <summary>
    /// Decides where each macro goes. Identical macros are skipped, conflicting names get a
    /// numbered copy, and calls between the imported macros follow the new names.
    /// </summary>
    public static IReadOnlyList<MacroImportItem> PlanImport(IEnumerable<MacroPackageEntry> entries, Func<string, string?> loadExisting)
    {
        var planned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var renames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<(MacroPackageEntry Entry, string Target, MacroImportStatus Status)>();
        foreach (var entry in entries)
        {
            var name = MacroLibrary.Clean(entry.Name);
            if (planned.Contains(name)) continue;
            var existing = loadExisting(name);
            MacroImportStatus status;
            var target = name;
            if (existing is null)
            {
                status = MacroImportStatus.New;
            }
            else if (Same(existing, entry.Script))
            {
                status = MacroImportStatus.AlreadyPresent;
            }
            else
            {
                status = MacroImportStatus.Renamed;
                for (var suffix = 2; ; suffix++)
                {
                    var candidate = MacroLibrary.Clean($"{name} {suffix}");
                    if (loadExisting(candidate) is null && !planned.Contains(candidate))
                    {
                        target = candidate;
                        break;
                    }
                }
                renames[entry.Name] = target;
                renames[name] = target;
            }
            planned.Add(target);
            items.Add((entry, target, status));
        }

        return items.Select(item =>
        {
            var script = RewriteCalls(NormalizeNewLines(item.Entry.Script), renames);
            return new MacroImportItem(item.Entry.Name, item.Target, script, item.Status, MacroParser.Parse(script).Errors);
        }).ToArray();
    }

    internal static string RewriteCalls(string script, IReadOnlyDictionary<string, string> renames)
    {
        if (renames.Count == 0) return script;
        var lines = script.Split("\r\n");
        for (var index = 0; index < lines.Length; index++)
        {
            List<string> tokens;
            try
            {
                tokens = MacroParser.Tokenize(lines[index]);
            }
            catch (FormatException)
            {
                continue;
            }
            if (tokens.Count != 2 || !(tokens[0].Equals("call", StringComparison.OrdinalIgnoreCase) ||
                                       tokens[0].Equals("run", StringComparison.OrdinalIgnoreCase)))
                continue;
            if (!renames.TryGetValue(tokens[1], out var target)) continue;
            var indent = new string(lines[index].TakeWhile(char.IsWhiteSpace).ToArray());
            lines[index] = $"{indent}{tokens[0]} {MacroParser.Quote(target)}";
        }
        return string.Join("\r\n", lines);
    }

    /// <summary>Commands worth pointing out before running a macro from someone else.</summary>
    public static IReadOnlyList<string> DescribeRisks(IEnumerable<string> scripts)
    {
        var risks = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var script in scripts)
        {
            if (MacroParser.Parse(script).Program is not { } program) continue;
            Walk(program.Nodes);
        }
        return risks.ToArray();

        void Walk(IEnumerable<MacroNode> nodes)
        {
            foreach (var node in nodes)
            {
                switch (node)
                {
                    case MacroKeyPress press when press.Keys.Contains(MacroKeys.Win):
                        risks.Add(MacroText.T(
                            $"нажимает {MacroKeys.ComboName(press.Keys)} (Windows-сочетание: может открыть «Выполнить» и запускать программы)",
                            $"presses {MacroKeys.ComboName(press.Keys)} (a Windows shortcut that can open Run and start programs)"));
                        break;
                    case MacroKeyPress press when press.Keys.Contains(MacroKeys.Alt) && press.Keys.Contains((ushort)0x73):
                        risks.Add(MacroText.T("закрывает окна (Alt+F4)", "closes windows (Alt+F4)"));
                        break;
                    case MacroKeyPress press when press.Keys.Contains(MacroKeys.Control) && press.Keys.Contains(MacroKeys.Shift) && press.Keys.Contains((ushort)0x1B):
                        risks.Add(MacroText.T("открывает диспетчер задач", "opens Task Manager"));
                        break;
                    case MacroKeyState { Down: true } state when state.Keys.Contains(MacroKeys.Win):
                        risks.Add(MacroText.T("зажимает клавишу Win", "holds the Windows key"));
                        break;
                    case MacroType:
                        risks.Add(MacroText.T("печатает текст", "types text"));
                        break;
                    case MacroFocus:
                        risks.Add(MacroText.T("переключает окна", "switches windows"));
                        break;
                    case MacroRepeat { Count: null }:
                        risks.Add(MacroText.T("содержит бесконечный цикл (останавливается F6)", "contains an endless loop (F6 stops it)"));
                        break;
                    case MacroRepeat repeat:
                        Walk(repeat.Body);
                        break;
                }
                switch (node)
                {
                    case MacroRepeat { Count: null } endless: Walk(endless.Body); break;
                    case MacroWhile loop: Walk(loop.Body); break;
                    case MacroIf branch: Walk(branch.Then); Walk(branch.Else); break;
                }
            }
        }
    }

    public static bool UsesScreenCoordinates(string script)
    {
        if (MacroParser.Parse(script).Program is not { } program) return false;
        return Uses(program.Nodes);

        static bool Uses(IEnumerable<MacroNode> nodes) => nodes.Any(node => node switch
        {
            MacroClick { At: not null } => true,
            MacroButtonState { At: not null } => true,
            MacroMove { Relative: false } => true,
            MacroWheel { At: not null } => true,
            MacroRepeat repeat => Uses(repeat.Body),
            MacroWhile loop => loop.Condition is MacroPixelCondition || Uses(loop.Body),
            MacroIf branch => branch.Condition is MacroPixelCondition || Uses(branch.Then) || Uses(branch.Else),
            MacroWaitUntil wait => wait.Condition is MacroPixelCondition,
            _ => false
        });
    }

    private static bool Same(string a, string b) =>
        NormalizeNewLines(a).TrimEnd('\r', '\n') == NormalizeNewLines(b).TrimEnd('\r', '\n');

    private static string NormalizeNewLines(string text) => text.Replace("\r\n", "\n").Replace("\n", "\r\n");
}
