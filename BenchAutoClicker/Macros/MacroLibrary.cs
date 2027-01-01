using System.Text;

namespace BenchAutoClicker;

/// <summary>Stores each macro as a UTF-8 text file named &lt;macro&gt;.bmacro.</summary>
internal sealed class MacroLibrary
{
    public const string Extension = ".bmacro";
    public const int MaximumNameLength = 60;
    private readonly HashSet<string> _disabled = new(StringComparer.OrdinalIgnoreCase);

    public MacroLibrary(string? directory = null)
    {
        Directory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BenchAutoClicker", "Macros");
    }

    public string Directory { get; }

    /// <summary>Raised with the old name and the new one, or null when the macro was deleted.</summary>
    public event Action<string, string?>? NameChanged;

    /// <summary>
    /// Macros the user switched off. They stay in the library and other macros can still <c>call</c> them,
    /// but they are not offered for starting and do not hold a shortcut.
    /// </summary>
    public IReadOnlyCollection<string> Disabled => _disabled;

    public bool IsEnabled(string name) => !_disabled.Contains(name);

    public void SetDisabled(IEnumerable<string?>? names)
    {
        var next = (names ?? []).OfType<string>().ToArray(); // The argument may be this very set.
        _disabled.Clear();
        _disabled.UnionWith(next);
    }

    public IReadOnlyList<string> List()
    {
        try
        {
            if (!System.IO.Directory.Exists(Directory)) return [];
            return System.IO.Directory.EnumerateFiles(Directory, "*" + Extension)
                .Select(Path.GetFileNameWithoutExtension)
                .OfType<string>()
                .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
        }
        catch (IOException)
        {
            return [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }

    public bool Exists(string name) => IsValidName(name) && File.Exists(PathOf(name));

    public string? Load(string name)
    {
        try
        {
            return Exists(name) ? File.ReadAllText(PathOf(name), Encoding.UTF8) : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Parses a stored macro; null when it is missing or invalid.</summary>
    public MacroProgram? Resolve(string name) =>
        Load(name) is { } text && MacroParser.Parse(text) is { Success: true } result ? result.Program : null;

    public void Save(string name, string script)
    {
        EnsureValidName(name);
        // A new macro never inherits the switch of a file that was removed outside the app.
        if (!Exists(name)) _disabled.Remove(name);
        System.IO.Directory.CreateDirectory(Directory);
        var temporary = Path.Combine(Directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, script, new UTF8Encoding(false));
            File.Move(temporary, PathOf(name), overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); } catch { /* A stale temporary file is harmless. */ }
        }
    }

    public void Delete(string name)
    {
        if (!Exists(name)) return;
        File.Delete(PathOf(name));
        _disabled.Remove(name);
        NameChanged?.Invoke(name, null);
    }

    /// <summary>Renames a macro and every call to it in the library.</summary>
    /// <returns>The macros whose calls follow the new name, and those that could not be changed.</returns>
    public (IReadOnlyList<string> Updated, IReadOnlyList<string> Failed) Rename(string oldName, string newName)
    {
        EnsureValidName(newName);
        if (string.Equals(oldName, newName, StringComparison.Ordinal)) return ([], []);
        var target = PathOf(newName);
        if (!string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase) && File.Exists(target))
            throw new InvalidOperationException(MacroText.T($"Макрос «{newName}» уже существует.", $"A macro named “{newName}” already exists."));
        File.Move(PathOf(oldName), target, overwrite: true);
        if (_disabled.Remove(oldName)) _disabled.Add(newName);
        NameChanged?.Invoke(oldName, newName);

        var updated = new List<string>();
        var failed = new List<string>();
        var renames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [oldName] = newName };
        foreach (var name in List())
        {
            if (Load(name) is not { } script) continue;
            var rewritten = MacroPackage.RewriteCalls(script, renames);
            if (rewritten == script) continue;
            try
            {
                Save(name, rewritten);
                updated.Add(name);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                failed.Add(name); // The other calls still follow the new name.
            }
        }
        return (updated, failed);
    }

    public string UniqueName(string baseName)
    {
        var name = Clean(baseName);
        return Exists(name) ? NumberedName(name, Exists) : name;
    }

    /// <summary>The first free name of "Name 2", "Name 3"…; a long name is cut so that the number always fits.</summary>
    internal static string NumberedName(string name, Func<string, bool> isTaken)
    {
        for (var number = 2; ; number++)
        {
            var suffix = $" {number}";
            var candidate = Clean(name[..Math.Min(name.Length, MaximumNameLength - suffix.Length)]) + suffix;
            if (!isTaken(candidate)) return candidate;
        }
    }

    /// <summary>Creates a commented example the first time the library is opened.</summary>
    public void SeedIfEmpty()
    {
        try
        {
            if (System.IO.Directory.Exists(Directory)) return;
            Save(MacroText.T("Пример", "Example"), MacroText.T(ExampleRussian, ExampleEnglish));
        }
        catch (IOException)
        {
            // The library still works without the example.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static readonly char[] InvalidCharacters = Path.GetInvalidFileNameChars();

    public static bool IsValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= MaximumNameLength && name == name.Trim() &&
        name.IndexOfAny(InvalidCharacters) < 0 && !name.EndsWith('.');

    public static string Clean(string? name)
    {
        var builder = new StringBuilder();
        foreach (var character in name ?? string.Empty)
            builder.Append(InvalidCharacters.Contains(character) ? '_' : character);
        var cleaned = builder.ToString().Trim();
        if (cleaned.Length > MaximumNameLength) cleaned = cleaned[..MaximumNameLength];
        // Windows drops dots and spaces at the end of a file name.
        while (cleaned.EndsWith('.') || cleaned != cleaned.TrimEnd()) cleaned = cleaned.TrimEnd().TrimEnd('.');
        return cleaned.Length == 0 ? "Macro" : cleaned;
    }

    private static void EnsureValidName(string name)
    {
        if (!IsValidName(name))
            throw new InvalidOperationException(MacroText.T(
                "Имя макроса не может быть пустым, длиннее 60 символов или содержать \\ / : * ? \" < > |.",
                "A macro name cannot be empty, longer than 60 characters, or contain \\ / : * ? \" < > |."));
    }

    private string PathOf(string name) => Path.Combine(Directory, name + Extension);

    private const string ExampleRussian = """
        # Пример макроса Bench Auto Clicker.
        # Строки с # — комментарии. Полный список команд — кнопка «Справка».
        status "Открываю Блокнот"
        key Win+R
        wait 600
        type "notepad"
        key Enter
        waitwindow "Блокнот" timeout 10s
        wait 400
        repeat 3
            type "Привет из Bench Auto Clicker!\n" 15
            wait 200..400
        end
        key Ctrl+A
        status "Готово"
        """;

    private const string ExampleEnglish = """
        # Bench Auto Clicker macro example.
        # Lines starting with # are comments. Open Help for every command.
        status "Opening Notepad"
        key Win+R
        wait 600
        type "notepad"
        key Enter
        waitwindow "Notepad" timeout 10s
        wait 400
        repeat 3
            type "Hello from Bench Auto Clicker!\n" 15
            wait 200..400
        end
        key Ctrl+A
        status "Done"
        """;
}
