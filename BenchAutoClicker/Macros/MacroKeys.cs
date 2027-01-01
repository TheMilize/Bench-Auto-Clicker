using System.Globalization;

namespace BenchAutoClicker;

/// <summary>Virtual-key names used by macro scripts. Independent of Windows Forms so logic checks can run anywhere.</summary>
public static class MacroKeys
{
    public const ushort Shift = 0x10;
    public const ushort Control = 0x11;
    public const ushort Alt = 0x12;
    public const ushort Win = 0x5B;

    private static readonly Dictionary<string, ushort> ByName = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<ushort, string> Canonical = [];

    // Keys that Windows marks with KEYEVENTF_EXTENDEDKEY when sent by scan code.
    private static readonly HashSet<ushort> Extended =
    [
        0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2C, 0x2D, 0x2E, 0x5B, 0x5C, 0x5D,
        0x6F, 0x90, 0xA3, 0xA5,
        0xAD, 0xAE, 0xAF, 0xB0, 0xB1, 0xB2, 0xB3
    ];

    static MacroKeys()
    {
        Add(0x11, "Ctrl", "Control", "LCtrl", "LControl");
        Add(0x10, "Shift", "LShift");
        Add(0x12, "Alt", "Menu", "LAlt");
        Add(0x5B, "Win", "LWin", "Windows");
        Add(0x5C, "RWin");
        Add(0xA3, "RCtrl", "RControl");
        Add(0xA1, "RShift");
        Add(0xA5, "RAlt", "AltGr");
        Add(0x0D, "Enter", "Return");
        Add(0x1B, "Esc", "Escape");
        Add(0x09, "Tab");
        Add(0x20, "Space");
        Add(0x08, "Backspace", "Back", "BS");
        Add(0x2E, "Delete", "Del");
        Add(0x2D, "Insert", "Ins");
        Add(0x24, "Home");
        Add(0x23, "End");
        Add(0x21, "PageUp", "PgUp");
        Add(0x22, "PageDown", "PgDn");
        Add(0x25, "Left");
        Add(0x26, "Up");
        Add(0x27, "Right");
        Add(0x28, "Down");
        Add(0x14, "CapsLock", "Caps");
        Add(0x90, "NumLock");
        Add(0x91, "ScrollLock");
        Add(0x2C, "PrintScreen", "PrtSc", "Snapshot");
        Add(0x13, "Pause", "Break");
        Add(0x5D, "Apps", "ContextMenu");
        Add(0x6A, "NumMultiply");
        Add(0x6B, "NumAdd");
        Add(0x6D, "NumSubtract");
        Add(0x6E, "NumDecimal");
        Add(0x6F, "NumDivide");
        Add(0xBD, "Minus", "-");
        Add(0xBB, "Equals", "Plus", "=");
        Add(0xBC, "Comma", ",");
        Add(0xBE, "Period", "Dot", ".");
        Add(0xBF, "Slash", "/");
        Add(0xBA, "Semicolon", ";");
        Add(0xDE, "Quote", "'");
        Add(0xDB, "LBracket", "[");
        Add(0xDD, "RBracket", "]");
        Add(0xDC, "Backslash", "\\");
        Add(0xC0, "Tilde", "Backtick", "`");
        Add(0xAF, "VolumeUp");
        Add(0xAE, "VolumeDown");
        Add(0xAD, "VolumeMute", "Mute");
        Add(0xB0, "MediaNext");
        Add(0xB1, "MediaPrev");
        Add(0xB2, "MediaStop");
        Add(0xB3, "MediaPlay", "PlayPause");
        for (var letter = 'A'; letter <= 'Z'; letter++) Add(letter, letter.ToString());
        for (var digit = 0; digit <= 9; digit++)
        {
            Add((ushort)('0' + digit), digit.ToString(CultureInfo.InvariantCulture));
            Add((ushort)(0x60 + digit), $"Num{digit}");
        }
        for (var function = 1; function <= 24; function++) Add((ushort)(0x6F + function), $"F{function}");

        // Low-level hooks report side-specific left modifiers; scripts use the generic names.
        ByName.TryAdd("LCtrl", 0x11);
        Canonical[0xA2] = "Ctrl";
        Canonical[0xA0] = "Shift";
        Canonical[0xA4] = "Alt";
    }

    private static void Add(ushort code, params string[] names)
    {
        foreach (var name in names) ByName[name] = code;
        Canonical.TryAdd(code, names[0]);
    }

    public static bool IsModifier(ushort vk) => vk is Shift or Control or Alt or Win
        or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;

    public static bool IsExtended(ushort vk) => Extended.Contains(vk);

    /// <summary>Maps side-specific left modifiers to the generic key used in scripts.</summary>
    public static ushort Normalize(ushort vk) => vk switch
    {
        0xA0 => Shift,
        0xA2 => Control,
        0xA4 => Alt,
        _ => vk
    };

    /// <summary>A modifier without its side: shortcuts react to the left and the right one alike.</summary>
    public static ushort AnySide(ushort vk) => vk switch
    {
        0xA0 or 0xA1 => Shift,
        0xA2 or 0xA3 => Control,
        0xA4 or 0xA5 => Alt,
        0x5C => Win,
        _ => vk
    };

    public static bool TryParse(string? name, out ushort vk)
    {
        vk = 0;
        if (string.IsNullOrWhiteSpace(name)) return false;
        name = name.Trim();
        if (ByName.TryGetValue(name, out vk)) return true;
        if (name.StartsWith("vk", StringComparison.OrdinalIgnoreCase))
        {
            var number = name[2..];
            var parsed = number.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? int.TryParse(number[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) ? hex : -1
                : int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var dec) ? dec : -1;
            if (parsed is >= 1 and <= 254)
            {
                vk = (ushort)parsed;
                return true;
            }
        }
        return false;
    }

    /// <summary>Parses "Ctrl+Shift+S"; a lone "+" or a trailing "++" means the plus/equals key.</summary>
    public static bool TryParseCombo(string? text, out ushort[] keys)
    {
        keys = [];
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = new List<string>();
        var current = string.Empty;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (character == '+' && current.Length > 0)
            {
                parts.Add(current);
                current = string.Empty;
                continue;
            }
            current += character;
        }
        if (current.Length > 0) parts.Add(current);
        var result = new List<ushort>(parts.Count);
        foreach (var part in parts)
        {
            if (!TryParse(part, out var vk) || result.Contains(vk)) return false;
            result.Add(vk);
        }
        if (result.Count == 0) return false;
        keys = result.ToArray();
        return true;
    }

    public static string Name(ushort vk) => Canonical.TryGetValue(vk, out var name)
        ? name
        : $"vk0x{vk:X2}";

    public static string ComboName(IEnumerable<ushort> keys) => string.Join('+', keys.Select(Name));
}
