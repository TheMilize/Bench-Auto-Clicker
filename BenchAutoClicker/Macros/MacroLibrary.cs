using System.Text;

namespace BenchAutoClicker;

/// <summary>Stores each macro as a UTF-8 text file named &lt;macro&gt;.bmacro.</summary>
internal sealed class MacroLibrary
{
    public const string Extension = ".bmacro";
    public const int MaximumNameLength = 60;

    public MacroLibrary(string? directory = null)
    {
        Directory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BenchAutoClicker", "Macros");
    }

    public string Directory { get; }

    /// <summary>Raised with the old name and the new one, or null when the macro was deleted.</summary>
    public event Action<string, string?>? NameChanged;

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
        NameChanged?.Invoke(name, null);
    }

    public void Rename(string oldName, string newName)
    {
        EnsureValidName(newName);
        if (string.Equals(oldName, newName, StringComparison.Ordinal)) return;
        var target = PathOf(newName);
        if (!string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase) && File.Exists(target))
            throw new InvalidOperationException(MacroText.T($"Макрос «{newName}» уже существует.", $"A macro named “{newName}” already exists."));
        File.Move(PathOf(oldName), target, overwrite: true);
        NameChanged?.Invoke(oldName, newName);
    }

    public string UniqueName(string baseName)
    {
        var name = Clean(baseName);
        if (!Exists(name)) return name;
        for (var suffix = 2; ; suffix++)
        {
            var candidate = $"{name} {suffix}";
            if (!Exists(candidate)) return candidate;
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

    public static bool IsValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= MaximumNameLength && name == name.Trim() &&
        name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.EndsWith('.');

    public static string Clean(string? name)
    {
        var builder = new StringBuilder();
        foreach (var character in name ?? string.Empty)
            builder.Append(Path.GetInvalidFileNameChars().Contains(character) ? '_' : character);
        var cleaned = builder.ToString().Trim().TrimEnd('.');
        if (cleaned.Length > MaximumNameLength) cleaned = cleaned[..MaximumNameLength].Trim();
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
