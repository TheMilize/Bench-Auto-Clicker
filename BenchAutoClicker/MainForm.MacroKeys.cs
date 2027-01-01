using System.Runtime.InteropServices;

namespace BenchAutoClicker;

/// <summary>Macros with their own global shortcut: started without selecting them in the window.</summary>
internal sealed partial class MainForm
{
    private const int HotKeyMacroFirst = 200;
    private IReadOnlyList<(int Id, HotkeyGesture Gesture, MacroBinding Binding)> _macroHotkeys = [];
    private string? _sessionMacro;
    private IDisposable? _mouseButtons;

    /// <summary>Clashing entries are left out, so they never break the main shortcuts.</summary>
    private void RefreshMacroHotkeys()
    {
        var used = UserHotkeys(_hotkeys).Select(item => item.Gesture).ToHashSet();
        var result = new List<(int, HotkeyGesture, MacroBinding)>();
        foreach (var (gesture, binding) in UsableBindings(_macroLibrary.Disabled))
        {
            if (used.Add(gesture)) result.Add((HotKeyMacroFirst + result.Count, gesture, binding));
        }
        _macroHotkeys = result;
    }

    /// <summary>Damaged and deleted entries are left out, as are the macros in <paramref name="disabled"/>.</summary>
    private IEnumerable<(HotkeyGesture Gesture, MacroBinding Binding)> UsableBindings(IReadOnlyCollection<string> disabled)
    {
        foreach (var binding in _preferences.MacroBindings ?? [])
        {
            if (binding?.Macro is null || !HotkeyGesture.TryParse(binding.Hotkey, out var gesture, allowPlain: true) || gesture.IsReserved ||
                disabled.Contains(binding.Macro, StringComparer.OrdinalIgnoreCase) || !_macroLibrary.Exists(binding.Macro)) continue;
            yield return (gesture, binding);
        }
    }

    private void MacroNameChanged(string oldName, string? newName)
    {
        var bindings = _preferences.MacroBindings ?? [];
        _preferences.MacroBindings = bindings
            .Where(binding => binding is not null && (newName is not null || !SameMacro(binding.Macro, oldName)))
            .Select(binding => SameMacro(binding.Macro, oldName) ? binding with { Macro = newName! } : binding)
            .ToList();
    }

    private static bool SameMacro(string? first, string? second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private string MacroHotkey(string name) =>
        (_preferences.MacroBindings ?? []).FirstOrDefault(binding => SameMacro(binding?.Macro, name))?.Hotkey ?? string.Empty;

    /// <summary>The macro's key starts it, pressed again stops it; another macro's key switches to that macro.</summary>
    private async Task RunBoundMacroAsync(MacroBinding binding, HotkeyGesture gesture)
    {
        if (_closing || _preferencesOpen || _hotkeysSuspended || _messageOpen) return;
        if (_countdownCancellation is { } countdown)
        {
            countdown.Cancel();
            if (SameMacro(_sessionMacro, binding.Macro)) return;
        }
        await _transition.WaitAsync();
        try
        {
            if (_closing || _preferencesOpen || _hotkeysSuspended) return;
            if (IsBusy)
            {
                var same = SameMacro(_sessionMacro, binding.Macro);
                await StopAllAsync(AppStrings.T("Остановлено пользователем"));
                if (same || _closing) return;
            }
            if (gesture.Modifiers != 0) await WaitForModifiersReleasedAsync();
            if (_closing || _preferencesOpen || _hotkeysSuspended) return;
            await StartAsync(binding);
        }
        finally
        {
            _transition.Release();
        }
    }

    // The fingers are still on Ctrl / Alt when the shortcut fires; the macro's first keys must not combine with them.
    private static async Task WaitForModifiersReleasedAsync()
    {
        for (var waited = 0; waited < 1000; waited += 10)
        {
            if (new[] { Keys.ControlKey, Keys.ShiftKey, Keys.Menu }.All(key => GetAsyncKeyState((int)key) >= 0)) return;
            await Task.Delay(10);
        }
    }

    private async void ShowMacroKeys()
    {
        if (_preferencesOpen || _closing) return;
        _preferencesOpen = true;
        RequestImmediateStop();
        await _transition.WaitAsync();
        try
        {
            if (_closing) return;
            if (IsBusy || _sessionActive) await StopAllAsync(AppStrings.T("Остановлено пользователем"));
            var occupied = _macroHotkeys.Where(item => !item.Gesture.IsPlain && !_registeredHotkeys.ContainsKey(item.Id))
                .Select(item => item.Gesture.ToString()).ToArray();
            SuspendHotkeys();
            using var dialog = new MacroKeysForm(_macroLibrary.List(), _preferences.MacroBindings ?? [], CheckMacroBindings, occupied,
                _macroLibrary.Disabled);
            Theme.ApplyTo(dialog);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            _preferences.MacroBindings = dialog.Result.ToList();
            _macroLibrary.SetDisabled(dialog.Disabled);
            RefreshMacroList(SelectedMacroName);
            SavePreferences();
        }
        finally
        {
            _preferencesOpen = false;
            ResumeHotkeys();
            _transition.Release();
            if (!_closing) RefreshPresets();
        }
    }

    /// <summary>Returns the reason a set of macro shortcuts cannot be used, or null.</summary>
    private string? CheckMacroBindings(IReadOnlyList<MacroBinding> bindings)
    {
        var taken = UserHotkeys(_hotkeys).ToDictionary(item => item.Gesture, _ => (string?)null);
        var known = (_preferences.MacroBindings ?? []).Where(binding => binding is not null)
            .Select(binding => binding.Hotkey).ToHashSet();
        foreach (var binding in bindings)
        {
            if (!HotkeyGesture.TryParseMacroKey(binding.Hotkey, out var gesture, out var error)) return error;
            if (!taken.TryAdd(gesture, binding.Macro))
                return taken[gesture] is { } other
                    ? SharedMacroKey(gesture, other, binding.Macro)
                    : AppStrings.T($"{gesture} уже используется для запуска или выбора режима.",
                        $"{gesture} already starts the app or selects a mode.");
            if (gesture.IsMouse || known.Contains(gesture.ToString()) || !IsHandleCreated) continue;
            const int probe = 199;
            if (!NativeInterop.RegisterHotKey(Handle, probe, gesture.Modifiers | ModNoRepeat, (uint)gesture.Key))
                return UnavailableShortcut(gesture);
            NativeInterop.UnregisterHotKey(Handle, probe);
        }
        // A macro that presses one of these keys would stop or switch itself: say so here, not over the game.
        foreach (var binding in bindings)
        {
            if (FindHotkeyConflict(ProgramsOf(binding.Macro), taken.Keys) is { } pressed)
                return AppStrings.T($"Макрос «{binding.Macro}» сам нажимает {pressed}. Выберите другую клавишу.",
                    $"The macro “{binding.Macro}” presses {pressed} itself. Choose a different key.");
        }
        return null;
    }

    /// <summary>
    /// A macro that is switched back on may find its key taken by another macro or by the app, and a new app shortcut may
    /// be the key of a macro. Only clashes brought in by this change are reported: older ones must not block other settings.
    /// </summary>
    private string? CheckMacroKeys(HotkeySettings settings, IReadOnlyCollection<string> disabled)
    {
        var current = UserHotkeys(_hotkeys).Select(item => item.Gesture).ToHashSet();
        var next = UserHotkeys(settings).Select(item => item.Gesture).ToHashSet();
        var owners = new Dictionary<HotkeyGesture, string>();
        foreach (var (gesture, binding) in UsableBindings(disabled))
        {
            var switchedOn = !_macroLibrary.IsEnabled(binding.Macro);
            if (next.Contains(gesture) && (switchedOn || !current.Contains(gesture)))
                return AppStrings.T($"{gesture} уже запускает макрос «{binding.Macro}».",
                    $"{gesture} already starts the macro “{binding.Macro}”.");
            if (owners.TryAdd(gesture, binding.Macro)) continue;
            if (switchedOn || !_macroLibrary.IsEnabled(owners[gesture])) return SharedMacroKey(gesture, owners[gesture], binding.Macro);
        }
        return null;
    }

    private static string SharedMacroKey(HotkeyGesture gesture, string first, string second) => AppStrings.T(
        $"{gesture} назначено двум макросам: «{first}» и «{second}».",
        $"{gesture} is assigned to two macros: “{first}” and “{second}”.");

    private IEnumerable<MacroProgram> ProgramsOf(string name)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>([name]);
        while (queue.TryDequeue(out var current))
        {
            if (!seen.Add(current) || _macroLibrary.Resolve(current) is not { } program) continue;
            yield return program;
            foreach (var call in program.Calls) queue.Enqueue(call);
        }
    }

    private void RegisterMacroHotkeys(bool windowActive)
    {
        // Letters and digits stay typable in this window, for example in its number fields.
        foreach (var (id, gesture, _) in _macroHotkeys)
        {
            if (gesture.IsMouse) continue;
            if (windowActive && gesture.IsPlain) UnregisterGesture(id);
            else RegisterGesture(id, gesture);
        }
        if (!_macroHotkeys.Any(item => item.Gesture.IsMouse)) StopMouseButtons();
        else if (_mouseButtons is null)
        {
            UserMouse.ButtonPressed += MouseButtonPressed;
            _mouseButtons = UserMouse.Watch();
        }
    }

    private void StopMouseButtons()
    {
        if (_mouseButtons is null) return;
        UserMouse.ButtonPressed -= MouseButtonPressed;
        _mouseButtons.Dispose();
        _mouseButtons = null;
    }

    private void MouseButtonPressed(int button) => PostToUi(() =>
    {
        if (_hotkeysSuspended || _preferencesOpen) return;
        var item = _macroHotkeys.FirstOrDefault(entry => entry.Gesture.Key == (Keys)button);
        if (item.Binding is { } binding) _ = RunBoundMacroAsync(binding, item.Gesture);
    });

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        if (!_hotkeysSuspended && !_closing) RegisterMacroHotkeys(windowActive: true);
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
}
