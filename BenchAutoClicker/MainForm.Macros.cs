namespace BenchAutoClicker;

internal sealed partial class MainForm
{
    private readonly MacroLibrary _macroLibrary;
    private readonly SelectBox _macroSelect;
    private readonly NumberBox _macroRepeat;
    private readonly NumberBox _macroSpeed;
    private readonly NumberBox _macroHumanize;
    private IReadOnlyList<string> _macroNames = [];
    private int _macroIteration;
    private int _macroTotal;
    private int _macroLine;
    private string? _macroStatus;

    private string? SelectedMacroName => _macroNames.Count == 0
        ? null
        : _macroNames[Math.Clamp(_macroSelect.SelectedIndex, 0, _macroNames.Count - 1)];

    private FieldGrid BuildMacroView()
    {
        return CreateFieldGrid(
            4,
            CreateField(AppStrings.T("Макрос"), _macroSelect),
            CreateField(AppStrings.T("Повторов, 0 = ∞"), _macroRepeat),
            CreateField(AppStrings.T("Скорость, %"), _macroSpeed),
            CreateField(AppStrings.T("Разброс пауз, %"), _macroHumanize));
    }

    private void RefreshMacroList(string? select)
    {
        _macroNames = _macroLibrary.List();
        var items = _macroNames.Count == 0 ? [AppStrings.T("Нет макросов")] : _macroNames.ToArray();
        _macroSelect.ReplaceItems(items);
        var index = select is null
            ? -1
            : _macroNames.ToList().FindIndex(name => name.Equals(select, StringComparison.OrdinalIgnoreCase));
        _macroSelect.SelectedIndex = Math.Max(0, index);
        var tip = _macroNames.Count == 0
            ? AppStrings.T("Откройте «Редактор…» или «● Запись», чтобы создать макрос.",
                "Open Editor… or ● Record to create a macro.")
            : AppStrings.Format("Макросы хранятся в {0}", "Macros are stored in {0}", _macroLibrary.Directory);
        _toolTip.SetToolTip(_macroSelect, tip);
    }

    private void ApplyMacroPreset(int preset)
    {
        switch (preset)
        {
            case 0:
                ShowMacroEditor(false);
                break;
            case 1:
                ShowMacroEditor(true);
                break;
            case 2:
                AddMacrosFromFiles(null);
                break;
            case 4:
                ShowMacroKeys();
                break;
            default:
                ToggleMacroLoop();
                break;
        }
    }

    private decimal _macroRepeatBeforeLoop = 1;

    /// <summary>Switches between "repeat until the start/stop key is pressed again" and the last finite count.</summary>
    private void ToggleMacroLoop()
    {
        if (_macroRepeat.Value == 0)
        {
            _macroRepeat.Value = Math.Max(1, _macroRepeatBeforeLoop);
        }
        else
        {
            _macroRepeatBeforeLoop = _macroRepeat.Value;
            _macroRepeat.Value = 0;
        }
    }

    /// <summary>Adds macro files someone shared: picked in a dialog or dropped onto the window.</summary>
    private void AddMacrosFromFiles(IReadOnlyList<string>? paths)
    {
        if (_closing || _preferencesOpen || IsBusy) return;
        _preferencesOpen = true;
        try
        {
            var added = MacroSharing.AddFromFiles(this, _macroLibrary, paths);
            if (added is null) return;
            RefreshMacroList(added);
            if (_selectedMode != ClickMode.Macro) SelectMode(ClickMode.Macro);
            _nextEventLabel.Text = AppStrings.Format("Добавлен макрос «{0}»", "Added macro “{0}”", added);
            SettingsChanged();
        }
        finally
        {
            _preferencesOpen = false;
        }
    }

    private void MainFormDragEnter(object? sender, DragEventArgs e)
    {
        e.Effect = !IsBusy && !_preferencesOpen && MacroSharing.DroppedMacroFiles(e.Data).Length > 0
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private void MainFormDragDrop(object? sender, DragEventArgs e)
    {
        var files = MacroSharing.DroppedMacroFiles(e.Data);
        if (files.Length == 0) return;
        // Leave the drag operation before showing dialogs so Explorer is not blocked.
        BeginInvoke(() => AddMacrosFromFiles(files));
    }

    private async void ShowMacroEditor(bool startRecording)
    {
        if (_preferencesOpen || _closing) return;
        _preferencesOpen = true;
        RequestImmediateStop();
        await _transition.WaitAsync();
        try
        {
            if (_closing) return;
            if (IsBusy || _sessionActive)
                await StopAllAsync(AppStrings.T("Остановлено для редактирования макросов", "Stopped to edit macros"));
            SuspendHotkeys();
            using var editor = new MacroEditorForm(_macroLibrary, SelectedMacroName,
                _preferences.RecordMouseMoves, _preferences.RecordTiming, startRecording);
            Theme.ApplyTo(editor);
            editor.ShowDialog(this);
            _preferences.RecordMouseMoves = editor.RecordMoves;
            _preferences.RecordTiming = editor.RecordTiming;
            RefreshMacroList(editor.SelectedMacro ?? SelectedMacroName);
            if (_selectedMode != ClickMode.Macro) SelectMode(ClickMode.Macro);
            SettingsChanged();
        }
        finally
        {
            _preferencesOpen = false;
            ResumeHotkeys();
            _transition.Release();
        }
    }

    private MacroRunOptions? CreateMacroOptions(MacroBinding? binding)
    {
        var name = binding?.Macro ?? SelectedMacroName;
        if (name is null)
        {
            ShowValidation(AppStrings.T("Создайте макрос: нажмите «Редактор…» или «● Запись».",
                "Create a macro first: click Editor… or ● Record."));
            return null;
        }

        // Parse the macro and everything it calls now, so errors appear before the countdown.
        var programs = new Dictionary<string, MacroProgram>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();
        queue.Enqueue(name);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (programs.ContainsKey(current)) continue;
            var text = _macroLibrary.Load(current);
            if (text is null)
            {
                ShowValidation(AppStrings.Format("Макрос «{0}» не найден.", "Macro “{0}” was not found.", current));
                return null;
            }
            var result = MacroParser.Parse(text);
            if (!result.Success)
            {
                var errors = string.Join(Environment.NewLine, result.Errors.Take(5));
                ShowValidation(AppStrings.Format("В макросе «{0}» есть ошибки:\n{1}", "Macro “{0}” has errors:\n{1}", current, errors));
                return null;
            }
            programs[current] = result.Program!;
            foreach (var call in result.Program!.Calls) queue.Enqueue(call);
        }

        var program = programs[name];
        if (program.CountActions() == 0)
        {
            ShowValidation(AppStrings.Format("Макрос «{0}» пуст. Запишите действия или добавьте команды в редакторе.",
                "Macro “{0}” is empty. Record actions or add commands in the editor.", name));
            return null;
        }
        if (FindHotkeyConflict(programs.Values, _macroHotkeys.Select(item => item.Gesture)) is { } conflict)
        {
            ShowValidation(AppStrings.Format(
                "Макрос нажимает {0} — это сочетание управляет Bench Auto Clicker и остановит запуск. Измените макрос или горячие клавиши.",
                "The macro presses {0}, which controls Bench Auto Clicker and would stop the run. Change the macro or the shortcuts.",
                conflict));
            return null;
        }

        return new MacroRunOptions(
            program,
            binding is null ? (int)_macroRepeat.Value : Math.Clamp(binding.Repeat, 0, 100000),
            (double)_macroSpeed.Value / 100,
            (double)_macroHumanize.Value / 100,
            callName => programs.GetValueOrDefault(callName));
    }

    private string? FindHotkeyConflict(IEnumerable<MacroProgram> programs, IEnumerable<HotkeyGesture> macroKeys)
    {
        var reserved = new List<HotkeyGesture>
        {
            new(HotkeyGesture.Control | HotkeyGesture.Shift, Keys.F6),
            new(HotkeyGesture.Control | HotkeyGesture.Shift, Keys.F12)
        };
        if (HotkeyGesture.TryParse(_hotkeys.Toggle, out var toggle)) reserved.Add(toggle);
        reserved.AddRange(macroKeys);
        foreach (var program in programs)
        {
            foreach (var keys in CombosOf(program.Nodes))
            {
                uint modifiers = 0;
                var key = Keys.None;
                foreach (var vk in keys)
                {
                    switch (vk)
                    {
                        case MacroKeys.Control or 0xA2 or 0xA3: modifiers |= HotkeyGesture.Control; break;
                        case MacroKeys.Shift or 0xA0 or 0xA1: modifiers |= HotkeyGesture.Shift; break;
                        case MacroKeys.Alt or 0xA4 or 0xA5: modifiers |= HotkeyGesture.Alt; break;
                        default: key = (Keys)vk; break;
                    }
                }
                var gesture = new HotkeyGesture(modifiers, key);
                if (key != Keys.None && reserved.Contains(gesture)) return gesture.ToString();
            }
        }
        return null;
    }

    private static IEnumerable<ushort[]> CombosOf(IEnumerable<MacroNode> nodes)
    {
        foreach (var node in nodes)
        {
            switch (node)
            {
                case MacroKeyPress press: yield return press.Keys; break;
                case MacroHold hold: yield return hold.Keys; break;
                case MacroKeyState { Down: true } state: yield return state.Keys; break;
                case MacroRepeat repeat: foreach (var combo in CombosOf(repeat.Body)) yield return combo; break;
                case MacroWhile loop: foreach (var combo in CombosOf(loop.Body)) yield return combo; break;
                case MacroIf branch:
                    foreach (var combo in CombosOf(branch.Then)) yield return combo;
                    foreach (var combo in CombosOf(branch.Else)) yield return combo;
                    break;
            }
        }
    }

    private void EngineMacroProgress(int iteration, int total, int line)
    {
        Volatile.Write(ref _macroIteration, iteration);
        Volatile.Write(ref _macroTotal, total);
        Volatile.Write(ref _macroLine, line);
    }

    private void EngineMacroStatus(string text) => Volatile.Write(ref _macroStatus, text);

    private void ResetMacroProgress()
    {
        Volatile.Write(ref _macroIteration, 0);
        Volatile.Write(ref _macroTotal, 0);
        Volatile.Write(ref _macroLine, 0);
        Volatile.Write(ref _macroStatus, null);
    }

    private void RefreshMacroProgress()
    {
        if (!_sessionActive || _sessionConfiguration?.Mode != ClickMode.Macro) return;
        var iteration = Volatile.Read(ref _macroIteration);
        if (iteration == 0) return;
        var total = Volatile.Read(ref _macroTotal);
        var line = Volatile.Read(ref _macroLine);
        var lineText = line > 0 ? AppStrings.Format(" · строка {0}", " · line {0}", line) : string.Empty;
        _nextEventLabel.Text = total > 0
            ? AppStrings.Format("Повтор {0} из {1}{2}", "Run {0} of {1}{2}", iteration, total, lineText)
            : AppStrings.Format("Повтор {0} · до {2}{1}", "Run {0} · until {2}{1}", iteration, lineText, _hotkeys.Toggle);
        if (Volatile.Read(ref _macroStatus) is { } status && Interlocked.Read(ref _blockedClicks) == 0)
        {
            _helperLabel.Text = $"{status} · {_hotkeys.Toggle} {AppStrings.T("стоп", "stop")}";
        }
    }

    /// <summary>Pointer options do not apply to macros; disable them so the screen shows what matters.</summary>
    private void UpdateModeSpecificControls()
    {
        if (_mouseAction is null || _captureButton is null) return;
        var pointerOptions = !IsBusy && _selectedMode != ClickMode.Macro;
        _mouseAction.Enabled = pointerOptions;
        _targetMode.Enabled = pointerOptions;
        _jitterRadius.Enabled = pointerOptions;
        _captureButton.Enabled = pointerOptions;
        _resetPointButton.Enabled = pointerOptions && _fixedPoint is not null;
    }
}
