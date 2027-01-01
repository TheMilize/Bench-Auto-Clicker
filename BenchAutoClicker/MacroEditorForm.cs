using System.Drawing;

namespace BenchAutoClicker;

internal sealed class MacroEditorForm : Form
{
    private readonly MacroLibrary _library;
    private readonly ListBox _list;
    private readonly TextBox _editor;
    private readonly Label _nameLabel;
    private readonly Label _status;
    private readonly Label _caret;
    private readonly RoundedButton _recordButton;
    private readonly RoundedButton _saveButton;
    private readonly ToggleSwitch _recordMoves;
    private readonly ToggleSwitch _recordTiming;
    private readonly ContextMenuStrip _insertMenu;
    private readonly System.Windows.Forms.Timer _validateTimer = new() { Interval = 350 };
    private readonly System.Windows.Forms.Timer _recordTimer = new() { Interval = 250 };
    private readonly ToolTip _toolTip = new();
    private readonly ListBox _steps;
    private readonly Control _stepsPanel;
    private readonly Label _stepSource;
    private readonly RoundedButton _viewSteps;
    private readonly RoundedButton _viewText;
    private readonly RoundedButton[] _stepActions;
    private readonly RoundedButton _undoButton;
    private readonly RoundedButton _redoButton;
    /// <summary>Kept for every macro opened in this window: cutting in one and pasting into another can be undone in both.</summary>
    private readonly Dictionary<string, ScriptHistory> _histories = new(StringComparer.OrdinalIgnoreCase);
    private ScriptHistory _history = new(string.Empty);
    private string _savedText = string.Empty;
    private IReadOnlyList<MacroStep> _stepItems = [];
    /// <summary>The list is being changed by code: one update at the end instead of one per row.</summary>
    private bool _updatingSteps;
    private int _hoveredStep = -1;
    /// <summary>The visual step list is the default; the choice is kept while the app runs.</summary>
    private static bool s_showSteps = true;
    private readonly string _baseTitle;
    private MacroHookRecorder? _recorder;
    private CancellationTokenSource? _countdown;
    private const int RecordHotkeyId = 0xB8;
    private bool _recordHotkey;
    private long _recordingEndedTick;
    private bool _startNow;
    private string? _current;
    private bool _dirty;
    private bool _loading;
    private int _errorLine;
    private bool _startRecordingOnShow;

    public MacroEditorForm(MacroLibrary library, string? selected, bool recordMoves, bool recordTiming, bool startRecording)
    {
        _library = library;
        _startRecordingOnShow = startRecording;
        SuspendLayout();
        _baseTitle = AppStrings.T("Макросы — Bench Auto Clicker", "Macros — Bench Auto Clicker");
        Text = _baseTitle;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(900, 620);
        MinimumSize = new Size(924, 500); // Every button of the toolbars stays visible.
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = true;
        MinimizeBox = true;
        MaximizeBox = true;
        Icon = BrandAssets.LoadIcon();
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9F);
        KeyPreview = true;
        DoubleBuffered = true;

        var root = Grid(2, 2, Theme.Window);
        root.Padding = new Padding(14);
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 232));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        Controls.Add(root);

        // Library column.
        var libraryCard = new CardPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 10, 0), Padding = new Padding(10) };
        var libraryLayout = Grid(1, 5);
        libraryLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        libraryLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        libraryLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (var row = 0; row < 3; row++) libraryLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        var libraryTitle = Label(AppStrings.T("Библиотека", "Library"), 10F, FontStyle.Bold, Theme.Text);
        libraryLayout.Controls.Add(libraryTitle, 0, 0);
        _list = new RowListBox(28)
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Card,
            ForeColor = Theme.Text,
            Margin = new Padding(0, 4, 0, 6),
            Font = new Font("Segoe UI", 9.2F)
        };
        _list.DrawItem += DrawListItem;
        _list.SelectedIndexChanged += (_, _) => ListSelectionChanged();
        _list.ContextMenuStrip = BuildLibraryMenu();
        libraryLayout.Controls.Add(_list, 0, 1);
        libraryLayout.Controls.Add(ButtonPair(
            Small(AppStrings.T("Новый", "New"), (_, _) => CreateMacro()),
            Small(AppStrings.T("Копия", "Duplicate"), (_, _) => DuplicateMacro())), 0, 2);
        libraryLayout.Controls.Add(ButtonPair(
            Small(AppStrings.T("Имя…", "Rename…"), (_, _) => RenameMacro()),
            Small(AppStrings.T("Удалить", "Delete"), (_, _) => DeleteMacro())), 0, 3);
        libraryLayout.Controls.Add(ButtonPair(
            Small(AppStrings.T("+ Добавить…", "+ Add…"), (_, _) => ImportMacro(null)),
            Small(AppStrings.T("Поделиться…", "Share…"), (_, _) => ShareMacro())), 0, 4);
        libraryCard.Controls.Add(libraryLayout);
        root.Controls.Add(libraryCard, 0, 0);

        // Script column.
        var scriptLayout = Grid(1, 4, Theme.Window);
        scriptLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        scriptLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        scriptLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        scriptLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        scriptLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        root.Controls.Add(scriptLayout, 1, 0);

        var header = Grid(6, 1, Theme.Window);
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 32));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        _nameLabel = Label(string.Empty, 13F, FontStyle.Bold, Theme.Text);
        _caret = Label(string.Empty, 8F, FontStyle.Regular, Theme.Muted);
        _caret.TextAlign = ContentAlignment.MiddleRight;
        _undoButton = HistoryButton("\uE7A7", AppStrings.T("Отменить (Ctrl+Z)", "Undo (Ctrl+Z)"), Undo);
        _redoButton = HistoryButton("\uE7A6", AppStrings.T("Вернуть (Ctrl+Y)", "Redo (Ctrl+Y)"), Redo);
        _undoButton.Margin = new Padding(0, 2, 2, 2);
        _redoButton.Margin = new Padding(2, 2, 10, 2);
        _viewSteps = Small(AppStrings.T("☰ Шаги", "☰ Steps"), (_, _) => ShowSteps(true));
        _viewText = Small(AppStrings.T("</> Текст", "</> Text"), (_, _) => ShowSteps(false));
        _viewSteps.Margin = new Padding(0, 2, 3, 2);
        _viewText.Margin = new Padding(3, 2, 0, 2);
        _toolTip.SetToolTip(_viewSteps, AppStrings.T("Макрос списком понятных шагов", "The macro as a list of readable steps"));
        _toolTip.SetToolTip(_viewText, AppStrings.T("Макрос текстом — для быстрого ручного редактирования", "The macro as text, for quick manual editing"));
        header.Controls.Add(_nameLabel, 0, 0);
        header.Controls.Add(_undoButton, 1, 0);
        header.Controls.Add(_redoButton, 2, 0);
        header.Controls.Add(_viewSteps, 3, 0);
        header.Controls.Add(_viewText, 4, 0);
        header.Controls.Add(_caret, 5, 0);
        scriptLayout.Controls.Add(header, 0, 0);

        var toolbar = Grid(5, 1, Theme.Window);
        toolbar.Padding = new Padding(0, 4, 0, 6);
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 196));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));
        _recordButton = new RoundedButton
        {
            Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0), Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            FillColor = Theme.Input, HoverColor = Theme.CardHover, ForeColor = Theme.Red,
            Text = AppStrings.T("● Записать  ·  F8", "● Record  ·  F8")
        };
        _recordButton.Click += (_, _) => ToggleRecording();
        _recordMoves = new ToggleSwitch
        {
            Text = AppStrings.T("Траектория", "Mouse path"), Checked = recordMoves,
            Dock = DockStyle.Fill, Margin = new Padding(4, 0, 4, 0), BackColor = Theme.Window, ForeColor = Theme.Text
        };
        _recordTiming = new ToggleSwitch
        {
            Text = AppStrings.T("Паузы", "Timing"), Checked = recordTiming,
            Dock = DockStyle.Fill, Margin = new Padding(4, 0, 4, 0), BackColor = Theme.Window, ForeColor = Theme.Text
        };
        _toolTip.SetToolTip(_recordMoves, AppStrings.T(
            "Записывать траекторию курсора. Клики и перетаскивания сохраняют координаты и без этого.",
            "Record the cursor path. Clicks and drags keep their coordinates even without it."));
        _toolTip.SetToolTip(_recordTiming, AppStrings.T(
            "Сохранять настоящие паузы между действиями. Выключено — 50 мс между шагами.",
            "Keep the real pauses between actions. Off: 50 ms between steps."));
        var insert = Small(AppStrings.T("Вставить ▾", "Insert ▾"), null);
        insert.Margin = new Padding(4, 0, 4, 0);
        _insertMenu = BuildInsertMenu();
        insert.Click += (_, _) => _insertMenu.Show(insert, new Point(0, insert.Height));
        var help = Small(AppStrings.T("Справка", "Help"), (_, _) => ShowHelp());
        help.Margin = new Padding(4, 0, 0, 0);
        toolbar.Controls.Add(_recordButton, 0, 0);
        toolbar.Controls.Add(_recordMoves, 1, 0);
        toolbar.Controls.Add(_recordTiming, 2, 0);
        toolbar.Controls.Add(insert, 3, 0);
        toolbar.Controls.Add(help, 4, 0);
        scriptLayout.Controls.Add(toolbar, 0, 1);

        var editorCard = new CardPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(10, 8, 4, 8), BackColor = Theme.Input };
        _editor = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            AcceptsTab = true,
            AcceptsReturn = true,
            WordWrap = false,
            ScrollBars = ScrollBars.Both,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Input,
            ForeColor = Theme.Text,
            Font = new Font("Consolas", 10.5F),
            MaxLength = 0,
            HideSelection = false
        };
        _editor.TextChanged += (_, _) =>
        {
            if (_loading) return;
            SetDirty(true);
            _validateTimer.Stop();
            _validateTimer.Start();
        };
        _editor.KeyDown += EditorKeyDown;
        _editor.KeyUp += (_, _) => UpdateCaret();
        _editor.MouseUp += (_, _) => UpdateCaret();
        editorCard.Controls.Add(_editor);

        // Visual step list over the same script.
        _steps = new RowListBox(34)
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Input,
            ForeColor = Theme.Text,
            SelectionMode = SelectionMode.MultiExtended,
            Font = new Font("Segoe UI", 9.4F),
            Margin = Padding.Empty
        };
        _steps.DrawItem += DrawStep;
        _steps.SelectedIndexChanged += (_, _) =>
        {
            if (!_updatingSteps) StepSelectionChanged();
        };
        // The native list would look for a row by its first letter, but it does not know the current texts.
        _steps.KeyPress += (_, e) => e.Handled = true;
        _steps.DoubleClick += (_, _) => EditStep();
        _steps.KeyDown += StepsKeyDown;
        _steps.MouseMove += (_, e) =>
        {
            var index = _steps.IndexFromPoint(e.Location);
            if (index == _hoveredStep) return;
            _hoveredStep = index;
            var tip = index >= 0 && index < _stepItems.Count && _stepItems[index].Error is { } error
                ? AppStrings.T("Ошибка: ", "Error: ") + error
                : string.Empty;
            _toolTip.SetToolTip(_steps, tip);
        };
        _stepSource = Label(string.Empty, 8.6F, FontStyle.Regular, Theme.Muted);
        _stepSource.Font = new Font("Consolas", 9F);
        _stepSource.Padding = new Padding(4, 0, 0, 0);
        _stepActions =
        [
            Small(AppStrings.T("✎ Изменить", "✎ Edit"), (_, _) => EditStep()),
            Small("↑", (_, _) => MoveStep(-1)),
            Small("↓", (_, _) => MoveStep(1)),
            Small(AppStrings.T("Копировать", "Copy"), (_, _) => CopySteps()),
            Small(AppStrings.T("Вставить", "Paste"), (_, _) => PasteSteps()),
            Small(AppStrings.T("Удалить", "Delete"), (_, _) => DeleteStep()),
            Small(AppStrings.T("+ Шаг ▾", "+ Step ▾"), null)
        ];
        var addStep = _stepActions[^1];
        addStep.Click += (_, _) => _insertMenu!.Show(addStep, new Point(0, addStep.Height));
        _toolTip.SetToolTip(_stepActions[0], AppStrings.T("Изменить шаг (двойной щелчок, Enter)", "Edit the step (double-click, Enter)"));
        _toolTip.SetToolTip(_stepActions[1], AppStrings.T("Выше (Alt+↑)", "Up (Alt+↑)"));
        _toolTip.SetToolTip(_stepActions[2], AppStrings.T("Ниже (Alt+↓)", "Down (Alt+↓)"));
        _toolTip.SetToolTip(_stepActions[3], AppStrings.T(
            "Копировать выбранные шаги (Ctrl+C). Несколько шагов — Shift/Ctrl+щелчок, все — Ctrl+A.",
            "Copy the selected steps (Ctrl+C). Several steps: Shift/Ctrl+click, all: Ctrl+A."));
        _toolTip.SetToolTip(_stepActions[4], AppStrings.T(
            "Вставить скопированные шаги после выбранного (Ctrl+V) — можно и в другой макрос",
            "Paste copied steps after the selected one (Ctrl+V), also into another macro"));
        _toolTip.SetToolTip(_stepActions[5], AppStrings.T("Удалить шаги или весь блок (Delete)", "Delete the steps or whole block (Delete)"));
        var actionBar = Grid(_stepActions.Length, 1, Theme.Input);
        actionBar.Padding = new Padding(0, 6, 6, 0);
        foreach (var width in new[] { 100, 40, 40, 100, 86, 78, 0 })
            actionBar.ColumnStyles.Add(width == 0 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.Absolute, width));
        for (var index = 0; index < _stepActions.Length; index++)
        {
            _stepActions[index].Margin = new Padding(0, 0, 6, 0);
            actionBar.Controls.Add(_stepActions[index], index, 0);
        }
        _steps.ContextMenuStrip = BuildStepsMenu();
        _steps.MouseDown += (_, e) =>
        {
            // Right-click on an unselected step selects just that step, as in Explorer.
            if (e.Button != MouseButtons.Right) return;
            var index = _steps.IndexFromPoint(e.Location);
            if (index < 0 || _steps.GetSelected(index)) return;
            _steps.ClearSelected();
            _steps.SelectedIndex = index;
        };
        var stepsLayout = Grid(1, 3, Theme.Input);
        stepsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        stepsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        stepsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        stepsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        stepsLayout.Controls.Add(_steps, 0, 0);
        stepsLayout.Controls.Add(_stepSource, 0, 1);
        stepsLayout.Controls.Add(actionBar, 0, 2);
        _stepsPanel = stepsLayout;
        editorCard.Controls.Add(_stepsPanel);
        scriptLayout.Controls.Add(editorCard, 0, 2);

        _status = Label(string.Empty, 8.4F, FontStyle.Regular, Theme.Muted);
        _status.Cursor = Cursors.Hand;
        _status.Click += (_, _) => JumpToError();
        scriptLayout.Controls.Add(_status, 0, 3);

        // Bottom bar.
        var hint = Label(AppStrings.T(
            "Ctrl+S — сохранить · Ctrl+Z — отменить · F8 в любом окне — запись",
            "Ctrl+S saves · Ctrl+Z undoes · F8 in any window records"), 8F, FontStyle.Regular, Theme.Muted);
        hint.Margin = new Padding(0, 10, 0, 0);
        root.Controls.Add(hint, 0, 1);
        var actions = Grid(3, 1, Theme.Window);
        actions.Padding = new Padding(0, 10, 0, 0);
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        var close = new RoundedButton
        {
            Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0), Font = new Font("Segoe UI", 9F),
            FillColor = Theme.Card, HoverColor = Theme.CardHover, Text = AppStrings.T("Закрыть", "Close")
        };
        close.Click += (_, _) => Close();
        _saveButton = new RoundedButton
        {
            Dock = DockStyle.Fill, Margin = Padding.Empty, Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            FillColor = Theme.Accent, HoverColor = Theme.AccentHover, ForeColor = Theme.OnAccent,
            BorderColor = Theme.Accent, Text = AppStrings.T("Сохранить", "Save")
        };
        _saveButton.Click += (_, _) => Save();
        actions.Controls.Add(close, 1, 0);
        actions.Controls.Add(_saveButton, 2, 0);
        root.Controls.Add(actions, 1, 1);
        CancelButton = close;

        _validateTimer.Tick += (_, _) =>
        {
            _validateTimer.Stop();
            RecordChange();
            ValidateScript(showSuccess: true);
            if (s_showSteps) RefreshSteps(SelectedStepLine());
        };
        _recordTimer.Tick += (_, _) => UpdateRecordingTitle();
        _toolTip.SetToolTip(_recordButton, AppStrings.T(
            "Начать запись через 3 секунды. F8 в нужном окне начинает запись сразу.",
            "Start recording in 3 seconds. F8 in the target window starts it right away."));

        AllowDrop = true;
        DragEnter += EditorDragEnter;
        DragDrop += EditorDragDrop;
        _library.SeedIfEmpty();
        ReloadList(selected);
        ShowSteps(s_showSteps);
        ResumeLayout(true);
    }

    public string? SelectedMacro => _current;
    public bool RecordMoves => _recordMoves.Checked;
    public bool RecordTiming => _recordTiming.Checked;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeInterop.ApplyWindowFrame(Handle, Theme.IsDark && !Theme.HighContrast);
        Theme.ApplyScrollBars(_editor, _list, _steps);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (s_showSteps) _steps.Focus();
        else _editor.Focus();
        UpdateRecordHotkey();
        if (_startRecordingOnShow)
        {
            _startRecordingOnShow = false;
            if (_current is null) CreateMacro(AppStrings.T("Запись", "Recording"));
            ToggleRecording();
        }
    }

    /// <summary>
    /// While the editor is open and idle, F8 is a global shortcut: pressed in another window it
    /// starts recording at once; pressed in the editor it starts the usual countdown.
    /// During recording the hook owns F8 (it stops the recording), so the shortcut is released.
    /// </summary>
    private void UpdateRecordHotkey()
    {
        var want = IsHandleCreated && !IsDisposed && _recorder?.IsRecording != true;
        if (want == _recordHotkey) return;
        if (want) _recordHotkey = NativeInterop.RegisterHotKey(Handle, RecordHotkeyId, 0x4000 /* MOD_NOREPEAT */, (uint)Keys.F8);
        else
        {
            NativeInterop.UnregisterHotKey(Handle, RecordHotkeyId);
            _recordHotkey = false;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeInterop.WmHotKey && m.WParam == RecordHotkeyId)
        {
            OnRecordHotkey();
            return;
        }
        base.WndProc(ref m);
    }

    private void OnRecordHotkey()
    {
        // The F8 that stopped a recording can auto-repeat once the hook is gone: ignore it.
        if (Environment.TickCount64 - _recordingEndedTick < 800) return;
        if (_recorder?.IsRecording == true)
        {
            FinishRecording();
            return;
        }
        if (_countdown is not null)
        {
            _startNow = true; // F8 during the countdown: start now.
            return;
        }
        // Not while a dialog of the editor (step form, message box) is open.
        if (!Enabled) return;
        var editorInFront = NativeInterop.GetForegroundWindow() == Handle;
        ToggleRecording(countdown: editorInFront);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (_recordHotkey) NativeInterop.UnregisterHotKey(Handle, RecordHotkeyId);
        _recordHotkey = false;
        base.OnHandleDestroyed(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.S))
        {
            Save();
            return true;
        }
        if (keyData == Keys.F5)
        {
            ValidateScript(showSuccess: true);
            return true;
        }
        if (keyData == (Keys.Control | Keys.Z))
        {
            Undo();
            return true;
        }
        if (keyData is (Keys.Control | Keys.Y) or (Keys.Control | Keys.Shift | Keys.Z))
        {
            Redo();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_recorder?.IsRecording == true || _countdown is not null)
        {
            CancelRecording();
        }
        if (!ConfirmDiscard())
        {
            e.Cancel = true;
            return;
        }
        DialogResult = DialogResult.OK;
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _recorder?.Dispose();
            _countdown?.Dispose();
            _validateTimer.Dispose();
            _recordTimer.Dispose();
            _toolTip.Dispose();
            _insertMenu.Dispose();
        }
        base.Dispose(disposing);
    }

    // ----- Library -----

    private void ReloadList(string? select)
    {
        var names = _library.List();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var name in names) _list.Items.Add(name);
        _list.EndUpdate();
        var index = select is null ? -1 : names.ToList().FindIndex(name => name.Equals(select, StringComparison.OrdinalIgnoreCase));
        if (index < 0 && names.Count > 0) index = 0;
        if (index >= 0)
        {
            _list.SelectedIndex = index;
        }
        else
        {
            LoadMacro(null);
        }
    }

    private void ListSelectionChanged()
    {
        var name = _list.SelectedItem as string;
        if (string.Equals(name, _current, StringComparison.Ordinal)) return;
        if (!ConfirmDiscard())
        {
            _loading = true;
            _list.SelectedItem = _current;
            _loading = false;
            return;
        }
        LoadMacro(name);
    }

    private void LoadMacro(string? name)
    {
        _history.Record(_editor.Text); // The last words typed in the macro that is being left.
        _loading = true;
        try
        {
            _current = name;
            _editor.Text = name is null ? string.Empty : NormalizeNewLines(_library.Load(name) ?? string.Empty);
            _savedText = _editor.Text;
            if (!_histories.TryGetValue(name ?? string.Empty, out var history))
                _histories[name ?? string.Empty] = history = new ScriptHistory(_savedText);
            _history = history;
            _history.Record(_savedText); // Differs after “don't save” and when a call followed a renamed macro.
            _editor.Enabled = name is not null;
            _editor.SelectionStart = 0;
            _nameLabel.Text = name ?? AppStrings.T("Создайте первый макрос", "Create your first macro");
            HistoryChanged();
        }
        finally
        {
            _loading = false;
        }
        ValidateScript(showSuccess: true);
        RefreshSteps(null);
        UpdateCaret();
    }

    private void CreateMacro() => CreateMacro(AppStrings.T("Новый макрос", "New macro"));

    private void CreateMacro(string baseName)
    {
        if (!ConfirmDiscard()) return;
        var name = _library.UniqueName(baseName);
        if (!TrySave(name, string.Empty)) return;
        SetDirty(false);
        ReloadList(name);
    }

    private void DuplicateMacro()
    {
        if (_current is null || !ConfirmDiscard()) return;
        var name = _library.UniqueName(_current + AppStrings.T(" (копия)", " (copy)"));
        if (!TrySave(name, _editor.Text)) return;
        SetDirty(false);
        ReloadList(name);
    }

    private void RenameMacro()
    {
        if (_current is null) return;
        var name = Prompt(AppStrings.T("Новое имя макроса", "New macro name"), _current);
        if (name is null || name == _current) return;
        try
        {
            if (_dirty) _library.Save(_current, _editor.Text);
            var (updated, failed) = _library.Rename(_current, name);
            if (_histories.Remove(_current, out var history)) _histories[name] = history;
            SetDirty(false);
            _current = null;
            ReloadList(name);
            if (updated.Count > 0)
                SetStatus(AppStrings.Format("Переименовано. Вызов обновлён в макросах: {0}", "Renamed. The call was updated in: {0}",
                    string.Join(", ", updated)), Theme.Green);
            if (failed.Count > 0)
                Error(AppStrings.Format(
                    "Макрос переименован, но в этих макросах остался вызов старого имени, потому что файл не удалось сохранить: {0}.\n\nОткройте их и исправьте имя вручную.",
                    "The macro was renamed, but these macros still call the old name because their files could not be saved: {0}.\n\nOpen them and correct the name by hand.",
                    string.Join(", ", failed)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Error(exception.Message);
        }
    }

    private void DeleteMacro()
    {
        if (_current is null) return;
        if (MessageBox.Show(this, AppStrings.T($"Удалить макрос «{_current}»?", $"Delete macro “{_current}”?"),
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        try
        {
            _library.Delete(_current);
            _histories.Remove(_current);
            SetDirty(false);
            _current = null;
            ReloadList(null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Error(exception.Message);
        }
    }

    private void ImportMacro(IReadOnlyList<string>? paths)
    {
        if (!ConfirmDiscard()) return;
        var added = MacroSharing.AddFromFiles(this, _library, paths);
        if (added is null) return;
        SetDirty(false);
        _current = null;
        ReloadList(added);
    }

    private void ShareMacro()
    {
        if (_current is null) return;
        if (_dirty && !TrySave(_current, _editor.Text)) return;
        SetDirty(false);
        MacroSharing.Share(this, _library, _current);
    }

    private void EditorDragEnter(object? sender, DragEventArgs e) =>
        e.Effect = MacroSharing.DroppedMacroFiles(e.Data).Length > 0 && _recorder?.IsRecording != true
            ? DragDropEffects.Copy
            : DragDropEffects.None;

    private void EditorDragDrop(object? sender, DragEventArgs e)
    {
        var files = MacroSharing.DroppedMacroFiles(e.Data);
        if (files.Length > 0) BeginInvoke(() => ImportMacro(files));
    }

    private void Save()
    {
        if (_current is null) return;
        if (TrySave(_current, _editor.Text)) SetDirty(false);
        ValidateScript(showSuccess: true);
    }

    private bool TrySave(string name, string text)
    {
        try
        {
            _library.Save(name, text);
            if (name == _current) _savedText = text;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Error(exception.Message);
            return false;
        }
    }

    private bool ConfirmDiscard()
    {
        if (!_dirty || _current is null) return true;
        var answer = MessageBox.Show(this,
            AppStrings.T($"Сохранить изменения в «{_current}»?", $"Save changes to “{_current}”?"),
            Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return answer == DialogResult.No; // Still marked as changed while it stays open.
        if (!TrySave(_current, _editor.Text)) return false;
        SetDirty(false);
        return true;
    }

    private void SetDirty(bool dirty)
    {
        _dirty = dirty;
        if (_current is not null) _nameLabel.Text = dirty ? _current + " •" : _current;
        _saveButton.Enabled = _current is not null;
    }

    // ----- Undo and redo -----

    /// <summary>
    /// Adds what changed since the last call as one step back. Typing is recorded at its pauses,
    /// every action with steps at once, together with the steps to select again.
    /// </summary>
    private void RecordChange((int First, int Last)? before = null, (int First, int Last)? after = null)
    {
        _history.Record(_editor.Text, before, after);
        HistoryChanged();
    }

    private void HistoryChanged()
    {
        SetDirty(_current is not null && _history.Text != _savedText);
        _undoButton.Enabled = _history.CanUndo;
        _redoButton.Enabled = _history.CanRedo;
    }

    private void Undo()
    {
        RecordChange();
        Replay(_history.Undo());
    }

    private void Redo()
    {
        RecordChange();
        Replay(_history.Redo());
    }

    private void Replay(ScriptEdit? edit)
    {
        if (edit is null) return;
        _loading = true;
        try
        {
            // Only the changed part is replaced, so a long text stays where it was scrolled to.
            _editor.Select(edit.Start, edit.Length);
            _editor.SelectedText = edit.Text;
        }
        finally
        {
            _loading = false;
        }
        HistoryChanged();
        if (s_showSteps)
        {
            ShowScript(edit.FirstLine, edit.LastLine);
            return;
        }
        _validateTimer.Stop();
        ValidateScript(showSuccess: true);
        _editor.Focus();
        _editor.ScrollToCaret();
        UpdateCaret();
    }

    // ----- Editing -----

    private void EditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.Enter || e.Modifiers != Keys.None) return;
        // Keep the current indentation and indent after block openers.
        var lineIndex = _editor.GetLineFromCharIndex(_editor.SelectionStart);
        var lines = _editor.Lines;
        var line = lineIndex < lines.Length ? lines[lineIndex] : string.Empty;
        var indent = new string(line.TakeWhile(char.IsWhiteSpace).ToArray());
        var first = line.TrimStart().Split(' ', 2)[0].ToLowerInvariant();
        if (first is "repeat" or "loop" or "while" or "if" or "else") indent += "    ";
        _editor.SelectedText = "\r\n" + indent;
        e.SuppressKeyPress = true;
        e.Handled = true;
    }

    private void InsertLines(string text) => InsertLines(text, editAfter: false);

    private void InsertLines(string text, bool editAfter)
    {
        if (_current is null)
        {
            CreateMacro();
            if (_current is null) return;
        }
        if (s_showSteps)
        {
            // Template placeholders (empty lines) are dropped; a new block stays selected,
            // and the next inserted step goes inside it.
            var newLines = MacroSteps.SplitLines(NormalizeNewLines(text)).Where(line => line.Trim().Length > 0).ToArray();
            if (newLines.Length == 0) return;
            var updated = MacroSteps.InsertAfter(MacroSteps.SplitLines(_editor.Text), InsertAnchor(), newLines, out var at);
            SetScript(updated, at);
            if (!editAfter || newLines.Length != 1) return;
            var inserted = _history.Text;
            EditStep();
            if (_history.Text != inserted) _history.Join(); // Adding a step and filling it in is one action.
            return;
        }
        RecordChange(); // What was typed before stays a step of its own.
        var start = _editor.SelectionStart;
        var lineStart = _editor.GetFirstCharIndexOfCurrentLine();
        var lineIndex = _editor.GetLineFromCharIndex(start);
        var lines = _editor.Lines;
        var currentLine = lineIndex < lines.Length ? lines[lineIndex] : string.Empty;
        var indent = new string(currentLine.TakeWhile(char.IsWhiteSpace).ToArray());
        var body = NormalizeNewLines(text).TrimEnd('\r', '\n').Replace("\r\n", "\r\n" + indent, StringComparison.Ordinal);
        if (currentLine.Trim().Length > 0)
        {
            // Insert after the current line rather than splitting it.
            _editor.SelectionStart = lineStart + currentLine.Length;
            _editor.SelectionLength = 0;
            _editor.SelectedText = "\r\n" + indent + body;
        }
        else
        {
            _editor.SelectionStart = lineStart;
            _editor.SelectionLength = currentLine.Length;
            _editor.SelectedText = indent + body;
        }
        RecordChange();
        _editor.Focus();
        _editor.ScrollToCaret();
        UpdateCaret();
    }

    private ContextMenuStrip BuildInsertMenu()
    {
        var menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            BackColor = Theme.Card,
            ForeColor = Theme.Text,
            Font = new Font("Segoe UI", 9F),
            Renderer = new DarkMenuRenderer()
        };
        // In step view a single new command opens its editor right away.
        void Add(string caption, string snippet) =>
            menu.Items.Add(new ToolStripMenuItem(caption, null, (_, _) => InsertLines(snippet, editAfter: true)) { ForeColor = Theme.Text });
        Add(AppStrings.T("Сочетание клавиш", "Key shortcut") + "   key Ctrl+C", "key Ctrl+C");
        Add(AppStrings.T("Удержать клавишу", "Hold a key") + "   hold W 2s", "hold W 2s");
        Add(AppStrings.T("Напечатать текст", "Type text") + "   type \"…\"", "type \"Hello\"");
        Add(AppStrings.T("Клик", "Click") + "   click 500 300", "click 500 300");
        Add(AppStrings.T("Двойной клик", "Double-click") + "   dclick", "dclick");
        Add(AppStrings.T("Перетаскивание", "Drag"), "mdown left 400 300\r\nmove 700 300 400\r\nmup left");
        Add(AppStrings.T("Плавное движение", "Smooth move") + "   move 800 400 300", "move 800 400 300");
        Add(AppStrings.T("Колесо мыши", "Mouse wheel") + "   wheel -3", "wheel -3");
        Add(AppStrings.T("Пауза", "Wait") + "   wait 500", "wait 500");
        Add(AppStrings.T("Случайная пауза", "Random wait") + "   wait 300..900", "wait 300..900");
        menu.Items.Add(new ToolStripSeparator());
        Add(AppStrings.T("Цикл N раз", "Repeat N times"), "repeat 10\r\n    \r\nend");
        Add(AppStrings.T("Бесконечный цикл", "Endless loop"), "repeat\r\n    \r\n    wait 1s\r\nend");
        Add(AppStrings.T("Пока окно активно", "While a window is active"), "while window \"Notepad\"\r\n    \r\n    wait 500\r\nend");
        Add(AppStrings.T("Условие по цвету", "If pixel color"), "if pixel 100 200 #FFFFFF 12\r\n    \r\nelse\r\n    \r\nend");
        Add(AppStrings.T("Ждать окно", "Wait for a window"), "waitwindow \"Notepad\" timeout 10s");
        Add(AppStrings.T("Активировать окно", "Activate a window"), "focus \"Notepad\"");
        var macros = new ToolStripMenuItem(AppStrings.T("Другой макрос из библиотеки", "Another macro from the library")) { ForeColor = Theme.Text };
        menu.Items.Add(macros);
        menu.Opening += (_, _) => FillMacroMenu(macros);
        Add(AppStrings.T("Сообщение в статусе", "Status message"), "status \"Step 1\"");
        Add(AppStrings.T("Выйти из цикла / остановить", "Break loop / stop"), "break");
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(AppStrings.T("Клик в позиции курсора (через 3 с)…", "Click at cursor position (in 3 s)…"),
            null, async (_, _) => await CaptureAsync(false)) { ForeColor = Theme.Text });
        menu.Items.Add(new ToolStripMenuItem(AppStrings.T("Ждать цвет под курсором (через 3 с)…", "Wait for color under cursor (in 3 s)…"),
            null, async (_, _) => await CaptureAsync(true)) { ForeColor = Theme.Text });
        return menu;
    }

    private async Task CaptureAsync(bool color)
    {
        if (_countdown is not null || _recorder?.IsRecording == true) return;
        for (var remaining = 3; remaining > 0; remaining--)
        {
            SetStatus(AppStrings.Format("Наведите курсор… {0}", "Point the cursor… {0}", remaining), Theme.Amber);
            await Task.Delay(1000);
            if (IsDisposed) return;
        }
        try
        {
            var point = NativeInterop.GetCursorPosition();
            if (!color)
            {
                InsertLines($"click {point.X} {point.Y}");
            }
            else
            {
                var rgb = NativeMacroInput.Instance.GetPixel(point);
                if (rgb < 0) throw new InvalidOperationException(AppStrings.T("Не удалось прочитать цвет экрана.", "The screen color could not be read."));
                InsertLines($"waitpixel {point.X} {point.Y} #{rgb:X6} 12 timeout 10s");
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Error(exception.Message);
        }
        ValidateScript(showSuccess: true);
    }

    private void UpdateCaret()
    {
        if (s_showSteps)
        {
            _caret.Text = _stepItems.Count == 0
                ? string.Empty
                : AppStrings.Format("Шаг {0} из {1}", "Step {0} of {1}", Math.Max(1, _steps.SelectedIndex + 1), _stepItems.Count);
            return;
        }
        var line = _editor.GetLineFromCharIndex(_editor.SelectionStart) + 1;
        var column = _editor.SelectionStart - _editor.GetFirstCharIndexOfCurrentLine() + 1;
        _caret.Text = AppStrings.Format("Стр. {0}, кол. {1}", "Ln {0}, Col {1}", line, column);
    }

    private void ValidateScript(bool showSuccess)
    {
        _errorLine = 0;
        if (_current is null)
        {
            SetStatus(AppStrings.T("Нажмите «Новый» или «Записать», чтобы начать.", "Click New or Record to begin."), Theme.Muted);
            return;
        }
        var result = MacroParser.Parse(_editor.Text);
        if (!result.Success)
        {
            var first = result.Errors[0];
            _errorLine = first.Line;
            var more = result.Errors.Count > 1 ? AppStrings.Format("  (+{0})", "  (+{0})", result.Errors.Count - 1) : string.Empty;
            SetStatus("✕ " + first + more, Theme.Red);
            return;
        }
        if (!showSuccess) return;
        var program = result.Program!;
        var actions = program.CountActions();
        if (actions == 0)
        {
            SetStatus(AppStrings.T("Пусто. Запишите действия или вставьте команды из меню «Вставить».",
                "Empty. Record actions or add commands from the Insert menu."), Theme.Muted);
            return;
        }
        var estimate = program.EstimateDuration() is { } duration
            ? AppStrings.Format("~{0:0.#} с за проход", "~{0:0.#} s per run", duration.TotalSeconds)
            : AppStrings.T("длительность зависит от циклов и условий", "duration depends on loops and conditions");
        var missing = program.Calls.Where(name => !_library.Exists(name)).ToArray();
        if (missing.Length > 0)
        {
            SetStatus(AppStrings.Format("⚠ Не найден макрос для call: {0}", "⚠ Called macro not found: {0}", string.Join(", ", missing)), Theme.Amber);
            return;
        }
        SetStatus(AppStrings.Format("✓ Команд: {0} · {1}", "✓ {0} commands · {1}", actions, estimate), Theme.Green);
    }

    private void JumpToError()
    {
        if (_errorLine <= 0) return;
        if (s_showSteps)
        {
            RefreshSteps(_errorLine - 1);
            _steps.Focus();
            return;
        }
        var index = _editor.GetFirstCharIndexFromLine(_errorLine - 1);
        if (index < 0) return;
        var lines = _editor.Lines;
        _editor.Focus();
        _editor.SelectionStart = index;
        _editor.SelectionLength = _errorLine - 1 < lines.Length ? lines[_errorLine - 1].Length : 0;
        _editor.ScrollToCaret();
        UpdateCaret();
    }

    private void SetStatus(string text, Color color)
    {
        _status.Text = text;
        _status.ForeColor = color;
    }

    // ----- Steps -----

    private void ShowSteps(bool steps)
    {
        RecordChange();
        var caretLine = _editor.GetLineFromCharIndex(_editor.SelectionStart);
        var selectedLine = SelectedStepLine();
        s_showSteps = steps;
        _stepsPanel.Visible = steps;
        _editor.Visible = !steps;
        _viewSteps.Selected = steps;
        _viewText.Selected = !steps;
        if (steps)
        {
            RefreshSteps(caretLine);
            if (Visible) _steps.Focus();
        }
        else
        {
            if (selectedLine is { } line && _editor.GetFirstCharIndexFromLine(line) is var index and >= 0)
            {
                _editor.SelectionStart = index;
                _editor.SelectionLength = 0;
                _editor.ScrollToCaret();
            }
            if (Visible) _editor.Focus();
        }
        UpdateCaret();
    }

    /// <summary>
    /// A row of the step list. Its text is read when it is needed, so an edit only changes the number of rows:
    /// refilling the native list takes a second for a recorded mouse path of several thousand steps.
    /// </summary>
    private sealed class StepRow(MacroEditorForm editor, int index)
    {
        public override string ToString() => index < editor._stepItems.Count ? editor._stepItems[index].ToString() : string.Empty;
    }

    /// <summary>Shows the steps of the script, keeping the step on <paramref name="line"/> selected.</summary>
    private void RefreshSteps(int? line)
    {
        _stepItems = _current is null ? [] : MacroSteps.Build(_editor.Text);
        UpdateSteps(() =>
        {
            var rows = _steps.Items;
            if (rows.Count > _stepItems.Count * 2) rows.Clear();
            while (rows.Count > _stepItems.Count) rows.RemoveAt(rows.Count - 1);
            if (rows.Count < _stepItems.Count)
                rows.AddRange(Enumerable.Range(rows.Count, _stepItems.Count - rows.Count).Select(index => (object)new StepRow(this, index)).ToArray());

            var selected = 0;
            for (var index = 0; index < _stepItems.Count && _stepItems[index].Line <= (line ?? 0); index++) selected = index;
            if (_stepItems.Count > 0) SelectRows(selected, selected);
        });
        _steps.Enabled = _current is not null;
        StepSelectionChanged();
    }

    private void UpdateSteps(Action change)
    {
        _updatingSteps = true;
        _steps.BeginUpdate();
        try
        {
            change();
        }
        finally
        {
            _steps.EndUpdate();
            _updatingSteps = false;
        }
    }

    /// <summary>Selects only these rows, with one native call: SetSelected walks the whole list for every row.</summary>
    private void SelectRows(int first, int last)
    {
        const int setSelection = 0x0185, selectRange = 0x0183; // LB_SETSEL, LB_SELITEMRANGEEX
        if (_steps.IsHandleCreated)
        {
            _ = SendMessage(_steps.Handle, setSelection, 0, -1);
            if (last > first) _ = SendMessage(_steps.Handle, selectRange, first, last);
        }
        else
        {
            _steps.ClearSelected(); // Before the window exists only the first step is ever selected.
        }
        if (last >= first) _steps.SetSelected(last, true); // Also makes Windows Forms read the selection again.
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    private int? SelectedStepLine() =>
        _steps.SelectedIndex >= 0 && _steps.SelectedIndex < _stepItems.Count ? _stepItems[_steps.SelectedIndex].Line : null;

    /// <summary>The script lines of the first and the last selected step; null when nothing is selected.</summary>
    private (int First, int Last)? SelectedLines()
    {
        var rows = _steps.SelectedIndices; // In ascending order; going through all of them is slow in a long macro.
        return rows.Count == 0 || rows[^1] >= _stepItems.Count ? null : (_stepItems[rows[0]].Line, _stepItems[rows[^1]].Line);
    }

    /// <summary>The selected script lines, widened so blocks stay whole; null when nothing is selected.</summary>
    private (int First, int Last)? SelectedSpan()
    {
        if (SelectedLines() is not var (first, last)) return null;
        var span = MacroSteps.Span(ScriptLines(), first, last);
        return span.Last < span.First ? null : span;
    }

    /// <summary>Where new steps go: after one selected step (inside it, for a block opener) or after a selection.</summary>
    private int InsertAnchor() =>
        _steps.SelectedIndices.Count > 1 && SelectedSpan() is { } span ? span.Last : SelectedStepLine() ?? -1;

    private void SelectLines(int first, int last)
    {
        var firstRow = 0;
        while (firstRow < _stepItems.Count && _stepItems[firstRow].Line < first) firstRow++;
        var lastRow = firstRow - 1;
        while (lastRow + 1 < _stepItems.Count && _stepItems[lastRow + 1].Line <= last) lastRow++;
        if (lastRow < firstRow) return; // Empty lines have no steps.
        UpdateSteps(() =>
        {
            SelectRows(firstRow, lastRow);
            if (firstRow < _steps.TopIndex || firstRow >= _steps.TopIndex + Math.Max(1, _steps.ClientSize.Height / _steps.ItemHeight))
                _steps.TopIndex = Math.Max(0, firstRow - 1);
        });
        StepSelectionChanged();
    }

    private void StepSelectionChanged()
    {
        var count = _steps.SelectedIndices.Count;
        var selected = _steps.SelectedIndex >= 0 && _steps.SelectedIndex < _stepItems.Count ? _stepItems[_steps.SelectedIndex] : null;
        _stepSource.Text = selected is null
            ? (_current is null
                ? string.Empty
                : AppStrings.T("Пусто. Нажмите «● Записать», «+ Шаг» или вставьте шаги (Ctrl+V).",
                    "Empty. Click “● Record”, “+ Step” or paste steps (Ctrl+V)."))
            : count > 1
                ? AppStrings.Format("Выбрано шагов: {0} · Ctrl+C — копировать, Ctrl+X — вырезать, Delete — удалить",
                    "{0} steps selected · Ctrl+C copies, Ctrl+X cuts, Delete removes", count)
                : selected.Error is { } error ? "✕ " + error : selected.Source;
        _stepSource.ForeColor = count <= 1 && selected?.Error is not null ? Theme.Red : Theme.Muted;
        var has = selected is not null && _current is not null;
        _stepActions[0].Enabled = has && count == 1;
        _stepActions[1].Enabled = has;
        _stepActions[2].Enabled = has;
        _stepActions[3].Enabled = has;
        _stepActions[4].Enabled = _current is not null;
        _stepActions[5].Enabled = has;
        _stepActions[^1].Enabled = _current is not null;
        UpdateCaret();
    }

    private void StepsKeyDown(object? sender, KeyEventArgs e)
    {
        var handled = true;
        switch (e.KeyData)
        {
            case Keys.Enter:
            case Keys.F2:
                EditStep();
                break;
            case Keys.Delete:
                DeleteStep();
                break;
            case Keys.Alt | Keys.Up:
                MoveStep(-1);
                break;
            case Keys.Alt | Keys.Down:
                MoveStep(1);
                break;
            case Keys.Control | Keys.D:
                DuplicateStep();
                break;
            case Keys.Control | Keys.C:
            case Keys.Control | Keys.Insert:
                CopySteps();
                break;
            case Keys.Control | Keys.X:
            case Keys.Shift | Keys.Delete:
                CutSteps();
                break;
            case Keys.Control | Keys.V:
            case Keys.Shift | Keys.Insert:
                PasteSteps();
                break;
            case Keys.Control | Keys.A:
                SelectAllSteps();
                break;
            default:
                handled = false;
                break;
        }
        if (!handled) return;
        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    private string[] ScriptLines() => MacroSteps.SplitLines(_editor.Text);

    private void SetScript(IReadOnlyList<string> lines, int? selectLine) => SetScript(lines, selectLine, selectLine);

    private void SetScript(IReadOnlyList<string> lines, int? first, int? last)
    {
        var selected = SelectedLines();
        _editor.Text = string.Join("\r\n", lines);
        RecordChange(selected, first is { } start ? (start, last ?? start) : null);
        ShowScript(first, last);
    }

    private void ShowScript(int? first, int? last)
    {
        RefreshSteps(first);
        if (first is { } from && last is { } to && to > from) SelectLines(from, to);
        // Everything is up to date: the delayed refresh after typing would reduce the selection to one step.
        _validateTimer.Stop();
        ValidateScript(showSuccess: true);
        _steps.Focus();
    }

    private void EditStep()
    {
        if (SelectedStepLine() is not { } line || _current is null) return;
        var lines = ScriptLines();
        // else/end are part of their block: edit the block's first line instead.
        if (!MacroSteps.CanEdit(lines[line])) line = MacroSteps.Unit(lines, line).First;
        var step = _stepItems.FirstOrDefault(item => item.Line == line);
        var heading = AppStrings.Format("Шаг {0}", "Step {0}", _stepItems.ToList().FindIndex(item => item.Line == line) + 1) +
                      (step is null ? string.Empty : " · " + step.Title);
        using var dialog = new MacroStepForm(lines[line], heading);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Result == lines[line].Trim()) return;
        SetScript(MacroSteps.Replace(lines, line, dialog.Result), line);
    }

    private void MoveStep(int direction)
    {
        if (SelectedSpan() is not var (first, last)) return;
        var moved = MacroSteps.MoveRange(ScriptLines(), first, last, direction, out var newFirst);
        if (moved is not null) SetScript(moved, newFirst, newFirst + last - first);
    }

    private void DuplicateStep()
    {
        if (SelectedSpan() is not var (first, last)) return;
        var copy = MacroSteps.DuplicateRange(ScriptLines(), first, last, out var newFirst, out var count);
        SetScript(copy, newFirst, newFirst + count - 1);
    }

    private void DeleteStep()
    {
        if (SelectedSpan() is not var (first, last)) return;
        var count = last - first + 1;
        var lines = ScriptLines();
        if (count > 1 && MessageBox.Show(this,
                AppStrings.Format("Удалить {0} строк?", "Delete {0} lines?", count),
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        RemoveLines(lines, first, last);
        if (_errorLine == 0) SetStatus(AppStrings.T("Удалено. Вернуть — Ctrl+Z.", "Deleted. Ctrl+Z brings it back."), Theme.Green);
    }

    private void RemoveLines(string[] lines, int first, int last)
    {
        var updated = MacroSteps.RemoveRange(lines, first, last, out var removedFirst, out _);
        // Select the step that took the place of the removed ones, or the one above at the end.
        var next = removedFirst < updated.Length && updated.Skip(removedFirst).Any(line => line.Trim().Length > 0)
            ? removedFirst
            : Math.Max(0, removedFirst - 1);
        SetScript(updated, next);
    }

    private void SelectAllSteps()
    {
        if (_stepItems.Count == 0) return;
        SelectLines(0, int.MaxValue);
    }

    /// <summary>Copies the selected steps as plain script text: it pastes into any macro, the text view or a chat.</summary>
    private bool CopySteps()
    {
        if (SelectedSpan() is not var (first, last)) return false;
        var fragment = MacroSteps.Fragment(ScriptLines(), first, last);
        if (!TrySetClipboard(string.Join("\r\n", fragment))) return false;
        var steps = fragment.Count(line => line.Trim().Length > 0);
        SetStatus(AppStrings.Format("Скопировано шагов: {0}. Откройте любой макрос и нажмите «Вставить» (Ctrl+V).",
            "{0} steps copied. Open any macro and click Paste (Ctrl+V).", steps), Theme.Green);
        return true;
    }

    private void CutSteps()
    {
        if (SelectedSpan() is not var (first, last) || !CopySteps()) return;
        RemoveLines(ScriptLines(), first, last);
        SetStatus(AppStrings.T("Шаги вырезаны. Вставьте их в нужное место (Ctrl+V).", "Steps cut. Paste them where needed (Ctrl+V)."), Theme.Green);
    }

    private void PasteSteps()
    {
        string text;
        try
        {
            text = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            text = string.Empty;
        }
        var lines = MacroSteps.Clean(text);
        if (lines.Length == 0)
        {
            SetStatus(AppStrings.T("В буфере обмена нет шагов: сначала скопируйте их (Ctrl+C).",
                "The clipboard has no steps: copy some first (Ctrl+C)."), Theme.Amber);
            return;
        }
        InsertFragment(lines);
    }

    /// <summary>Inserts ready lines (a pasted fragment or another macro) after the selection and selects them.</summary>
    private void InsertFragment(IReadOnlyList<string> lines)
    {
        if (lines.Count == 0) return;
        if (_current is null)
        {
            CreateMacro();
            if (_current is null) return;
        }
        if (!s_showSteps)
        {
            // The text view indents the lines to the current line, keeping their own nesting.
            InsertLines(string.Join("\r\n", lines), editAfter: false);
            return;
        }
        var updated = MacroSteps.InsertAfter(ScriptLines(), InsertAnchor(), lines, out var at);
        SetScript(updated, at, at + lines.Count - 1);
        var error = MacroParser.Parse(string.Join("\n", lines)).Errors.FirstOrDefault();
        if (error is not null)
            SetStatus(AppStrings.Format("Вставлено, но во вставке есть ошибка: {0}", "Pasted, but the pasted steps have an error: {0}", error.Message),
                Theme.Amber);
    }

    private static bool TrySetClipboard(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return false;
        }
    }

    /// <summary>Puts another macro of the library into the current one: as its steps, or as a <c>call</c>.</summary>
    private void InsertMacro(string name, bool asCall)
    {
        if (asCall)
        {
            if (string.Equals(name, _current, StringComparison.OrdinalIgnoreCase)) return;
            InsertFragment(["call " + MacroParser.Quote(name)]);
            return;
        }
        var lines = MacroSteps.Embed(name, _library.Load(name));
        if (lines.Length == 0)
        {
            SetStatus(AppStrings.Format("Макрос «{0}» пуст.", "Macro “{0}” is empty.", name), Theme.Amber);
            return;
        }
        InsertFragment(lines);
        SetStatus(AppStrings.Format("Шаги макроса «{0}» вставлены — теперь их можно менять здесь отдельно от оригинала.",
            "The steps of “{0}” were inserted: they can now be changed here apart from the original.", name), Theme.Green);
    }

    private ContextMenuStrip Menu() => new()
    {
        ShowImageMargin = false,
        BackColor = Theme.Card,
        ForeColor = Theme.Text,
        Font = new Font("Segoe UI", 9F),
        Renderer = new DarkMenuRenderer()
    };

    private static ToolStripMenuItem Item(string text, string keys, Action action) =>
        new(text, null, (_, _) => action()) { ShortcutKeyDisplayString = keys, ForeColor = Theme.Text };

    private ContextMenuStrip BuildStepsMenu()
    {
        var menu = Menu();
        var edit = Item(AppStrings.T("✎ Изменить…", "✎ Edit…"), "Enter", EditStep);
        var copy = Item(AppStrings.T("Копировать", "Copy"), "Ctrl+C", () => CopySteps());
        var cut = Item(AppStrings.T("Вырезать", "Cut"), "Ctrl+X", CutSteps);
        var paste = Item(AppStrings.T("Вставить", "Paste"), "Ctrl+V", PasteSteps);
        var duplicate = Item(AppStrings.T("Дублировать", "Duplicate"), "Ctrl+D", DuplicateStep);
        var delete = Item(AppStrings.T("Удалить", "Delete"), "Del", DeleteStep);
        var undo = Item(AppStrings.T("Отменить", "Undo"), "Ctrl+Z", Undo);
        var redo = Item(AppStrings.T("Вернуть", "Redo"), "Ctrl+Y", Redo);
        var all = Item(AppStrings.T("Выделить все шаги", "Select all steps"), "Ctrl+A", SelectAllSteps);
        var macros = new ToolStripMenuItem(AppStrings.T("Вставить другой макрос", "Insert another macro")) { ForeColor = Theme.Text };
        menu.Items.AddRange([edit, new ToolStripSeparator(), copy, cut, paste, duplicate, delete, new ToolStripSeparator(),
            undo, redo, new ToolStripSeparator(), all, macros]);
        menu.Opening += (_, _) =>
        {
            var has = _current is not null && _steps.SelectedIndices.Count > 0;
            edit.Enabled = has && _steps.SelectedIndices.Count == 1;
            copy.Enabled = cut.Enabled = duplicate.Enabled = delete.Enabled = has;
            paste.Enabled = _current is not null && SafeContainsText();
            undo.Enabled = _history.CanUndo;
            redo.Enabled = _history.CanRedo;
            all.Enabled = _stepItems.Count > 0;
            FillMacroMenu(macros);
        };
        return menu;
    }

    private static bool SafeContainsText()
    {
        try
        {
            return Clipboard.ContainsText();
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return false;
        }
    }

    /// <summary>One entry per other macro, each with “insert its steps” and “call it”.</summary>
    private void FillMacroMenu(ToolStripMenuItem parent)
    {
        parent.DropDownItems.Clear();
        parent.DropDown.BackColor = Theme.Card;
        parent.DropDown.Renderer = new DarkMenuRenderer();
        var names = _library.List().Where(name => !string.Equals(name, _current, StringComparison.OrdinalIgnoreCase)).ToArray();
        parent.Enabled = _current is not null && names.Length > 0;
        foreach (var name in names)
        {
            var entry = new ToolStripMenuItem(name) { ForeColor = Theme.Text };
            entry.DropDown.BackColor = Theme.Card;
            entry.DropDown.Renderer = new DarkMenuRenderer();
            entry.DropDownItems.Add(Item(AppStrings.T("Вставить его шаги (копия)", "Insert its steps (a copy)"), string.Empty, () => InsertMacro(name, asCall: false)));
            entry.DropDownItems.Add(Item(AppStrings.T("Вызвать его (call — изменения в нём будут учитываться)", "Call it (call: later changes to it apply)"),
                string.Empty, () => InsertMacro(name, asCall: true)));
            parent.DropDownItems.Add(entry);
        }
    }

    private ContextMenuStrip BuildLibraryMenu()
    {
        var menu = Menu();
        string? target = null;
        var copy = Item(AppStrings.T("Копировать весь макрос", "Copy the whole macro"), string.Empty, () =>
        {
            if (target is null) return;
            var lines = MacroSteps.Clean(string.Equals(target, _current, StringComparison.OrdinalIgnoreCase) ? _editor.Text : _library.Load(target));
            if (lines.Length > 0 && TrySetClipboard(string.Join("\r\n", lines)))
                SetStatus(AppStrings.Format("Макрос «{0}» скопирован. Выберите место в другом макросе и нажмите «Вставить» (Ctrl+V).",
                    "“{0}” copied. Pick a place in another macro and click Paste (Ctrl+V).", target), Theme.Green);
        });
        var embed = Item(AppStrings.T("Вставить его шаги в открытый макрос", "Insert its steps into the open macro"), string.Empty, () =>
        {
            if (target is not null) InsertMacro(target, asCall: false);
        });
        var call = Item(AppStrings.T("Вставить вызов (call) в открытый макрос", "Insert a call into the open macro"), string.Empty, () =>
        {
            if (target is not null) InsertMacro(target, asCall: true);
        });
        menu.Items.AddRange([copy, new ToolStripSeparator(), embed, call]);
        menu.Opening += (_, e) =>
        {
            var index = _list.IndexFromPoint(_list.PointToClient(Cursor.Position));
            if (index < 0) index = _list.SelectedIndex;
            target = index >= 0 && index < _list.Items.Count ? _list.Items[index]?.ToString() : null;
            if (target is null)
            {
                e.Cancel = true;
                return;
            }
            var other = _current is not null && !string.Equals(target, _current, StringComparison.OrdinalIgnoreCase);
            embed.Enabled = call.Enabled = other;
            embed.Text = AppStrings.Format("Вставить шаги «{0}» в «{1}»", "Insert the steps of “{0}” into “{1}”", target, _current ?? "—");
            call.Text = AppStrings.Format("Вставить вызов «{0}» (call) в «{1}»", "Insert a call to “{0}” into “{1}”", target, _current ?? "—");
        };
        return menu;
    }

    private static Color FlowColor => Theme.IsDark ? Color.FromArgb(170, 140, 255) : Color.FromArgb(120, 80, 220);

    /// <summary>Fixed kind colors: the Windows accent can be too dark to tell the badges apart.</summary>
    private static Color KeyColor => Theme.IsDark ? Color.FromArgb(96, 170, 255) : Color.FromArgb(0, 100, 200);

    private static Color StepColor(MacroStepKind kind) => kind switch
    {
        MacroStepKind.Keyboard => KeyColor,
        MacroStepKind.Text => KeyColor,
        MacroStepKind.Mouse => Theme.Green,
        MacroStepKind.Wait => Theme.Amber,
        MacroStepKind.Flow or MacroStepKind.Condition => FlowColor,
        MacroStepKind.Window => Theme.Green,
        _ => Theme.Muted
    };

    private static string StepGlyph(MacroStep step)
    {
        var command = step.Source.Split(' ', 2)[0].ToLowerInvariant();
        return step.Kind switch
        {
            MacroStepKind.Keyboard => "\uE765",
            MacroStepKind.Text => "\uE8D2",
            MacroStepKind.Mouse => command.Contains("wheel", StringComparison.Ordinal) ? "\uE8CB" : "\uE962",
            MacroStepKind.Wait => "\uE916",
            MacroStepKind.Condition => "\uE9D5",
            MacroStepKind.Window => "\uE737",
            MacroStepKind.Flow => command switch
            {
                "repeat" or "loop" => "\uE8EE",
                "call" or "run" => "\uE768",
                "else" => "\uE8AB",
                _ => "\uE71A"
            },
            _ => "\uE946"
        };
    }

    private void DrawStep(object? sender, DrawItemEventArgs e)
    {
        var graphics = e.Graphics;
        using (var background = new SolidBrush(Theme.Input)) graphics.FillRectangle(background, e.Bounds);
        if (e.Index < 0 || e.Index >= _stepItems.Count) return;
        var step = _stepItems[e.Index];
        var selected = (e.State & DrawItemState.Selected) != 0;
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        if (selected)
        {
            using var path = CardPanel.RoundedRectangle(Rectangle.Inflate(e.Bounds, -2, -1), LogicalToDeviceUnits(7));
            using var fill = new SolidBrush(Theme.AccentSoft);
            graphics.FillPath(fill, path);
        }

        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        var numberWidth = LogicalToDeviceUnits(34);
        var indent = LogicalToDeviceUnits(20);
        using var small = Theme.DrawingFont(_steps, "Segoe UI", 7.6F);
        TextRenderer.DrawText(graphics, (step.Line + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), small,
            new Rectangle(e.Bounds.Left, e.Bounds.Top, numberWidth - LogicalToDeviceUnits(6), e.Bounds.Height),
            step.Error is null ? Theme.Subtle : Theme.Red, flags | TextFormatFlags.Right);

        // Block guides: one vertical line per enclosing block.
        using (var guide = new Pen(Theme.Border, Math.Max(1, LogicalToDeviceUnits(1))))
        {
            for (var depth = 0; depth < step.Depth; depth++)
            {
                var x = e.Bounds.Left + numberWidth + depth * indent + LogicalToDeviceUnits(11);
                graphics.DrawLine(guide, x, e.Bounds.Top, x, e.Bounds.Bottom);
            }
        }

        var left = e.Bounds.Left + numberWidth + step.Depth * indent;
        var color = step.Error is null ? StepColor(step.Kind) : Theme.Red;
        if (step.Error is not null)
        {
            using var bar = new SolidBrush(Theme.Red);
            graphics.FillRectangle(bar, e.Bounds.Left + 2, e.Bounds.Top + 4, LogicalToDeviceUnits(3), e.Bounds.Height - 8);
        }

        var right = e.Bounds.Right - LogicalToDeviceUnits(8);
        if (step.Kind is MacroStepKind.End or MacroStepKind.Comment)
        {
            using var font = Theme.DrawingFont(_steps, "Segoe UI", 8.6F, step.Kind == MacroStepKind.Comment ? FontStyle.Italic : FontStyle.Regular);
            var text = step.Kind == MacroStepKind.Comment ? "# " + step.Title : "└ " + step.Title;
            TextRenderer.DrawText(graphics, text, font, Rectangle.FromLTRB(left + LogicalToDeviceUnits(4), e.Bounds.Top, right, e.Bounds.Bottom),
                Theme.Muted, flags);
            return;
        }

        var badgeSize = LogicalToDeviceUnits(24);
        var badge = new Rectangle(left, e.Bounds.Top + (e.Bounds.Height - badgeSize) / 2, badgeSize, badgeSize);
        using (var path = CardPanel.RoundedRectangle(badge, LogicalToDeviceUnits(6)))
        using (var fill = new SolidBrush(Color.FromArgb(Theme.IsDark ? 48 : 36, color)))
        {
            graphics.FillPath(fill, path);
        }
        using (var glyph = Theme.DrawingFont(_steps, "Segoe MDL2 Assets", 9.5F))
        {
            TextRenderer.DrawText(graphics, StepGlyph(step), glyph, badge, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        var detailWidth = 0;
        if (step.Detail.Length > 0)
        {
            using var detailFont = Theme.DrawingFont(_steps, "Segoe UI", 8.6F);
            detailWidth = Math.Min(LogicalToDeviceUnits(160), TextRenderer.MeasureText(step.Detail, detailFont).Width);
            var detailBounds = Rectangle.FromLTRB(right - detailWidth, e.Bounds.Top, right, e.Bounds.Bottom);
            TextRenderer.DrawText(graphics, step.Detail, detailFont, detailBounds,
                step.Kind == MacroStepKind.Wait ? Theme.Amber : Theme.Muted, flags | TextFormatFlags.Right);
        }
        var titleBounds = Rectangle.FromLTRB(badge.Right + LogicalToDeviceUnits(9), e.Bounds.Top,
            right - detailWidth - LogicalToDeviceUnits(10), e.Bounds.Bottom);
        using var titleFont = Theme.DrawingFont(_steps, "Segoe UI", 9.4F, step.Kind is MacroStepKind.Flow or MacroStepKind.Condition ? FontStyle.Bold : FontStyle.Regular);
        TextRenderer.DrawText(graphics, step.Title, titleFont, titleBounds,
            step.Error is not null ? Theme.Red : Theme.Text, flags);
    }

    // ----- Recording -----

    private void ToggleRecording() => ToggleRecording(countdown: true);

    private async void ToggleRecording(bool countdown)
    {
        if (_countdown is not null)
        {
            CancelRecording();
            return;
        }
        if (_recorder?.IsRecording == true)
        {
            FinishRecording();
            return;
        }
        if (_current is null)
        {
            CreateMacro(AppStrings.T("Запись", "Recording"));
            if (_current is null) return;
        }

        _countdown = new CancellationTokenSource();
        var token = _countdown.Token;
        _recordButton.Text = AppStrings.T("Отменить", "Cancel");
        _startNow = false;
        try
        {
            for (var remaining = countdown ? 3 : 0; remaining > 0 && !_startNow; remaining--)
            {
                SetStatus(AppStrings.Format("Запись начнётся через {0}… Переключитесь в нужное окно (F8 — начать сразу).",
                    "Recording starts in {0}… Switch to your target window (F8 starts now).", remaining), Theme.Amber);
                Text = $"{remaining}… — {_baseTitle}";
                for (var tick = 0; tick < 10 && !_startNow; tick++) await Task.Delay(100, token);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            _countdown?.Dispose();
            _countdown = null;
        }

        try
        {
            _recorder ??= new MacroHookRecorder();
            _recorder.StopRequested -= FinishRecording;
            _recorder.StopRequested += FinishRecording;
            _recorder.Start();
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            ResetRecordingUi();
            Error(AppStrings.T("Не удалось начать запись: ", "Recording could not start: ") + exception.Message);
            return;
        }
        UpdateRecordHotkey();
        _recordButton.Text = AppStrings.T("■ Остановить (F8)", "■ Stop (F8)");
        _recordTimer.Start();
        UpdateRecordingTitle();
    }

    private void FinishRecording()
    {
        if (_recorder is not { IsRecording: true }) return;
        _recorder.Stop();
        _recordingEndedTick = Environment.TickCount64;
        var events = _recorder.Events.ToArray();
        ResetRecordingUi();
        RestoreWindow();
        var script = MacroRecordingCompiler.Compile(events, new RecordingOptions(_recordMoves.Checked, _recordTiming.Checked));
        if (script.Length == 0)
        {
            SetStatus(AppStrings.T("Ничего не записано.", "Nothing was recorded."), Theme.Amber);
            return;
        }
        var header = AppStrings.Format("# Запись {0:g}", "# Recorded {0:g}", DateTime.Now);
        InsertLines(header + "\r\n" + script);
        ValidateScript(showSuccess: true);
    }

    private void CancelRecording()
    {
        _countdown?.Cancel();
        if (_recorder?.IsRecording == true) _recordingEndedTick = Environment.TickCount64;
        _recorder?.Stop();
        ResetRecordingUi();
        RestoreWindow();
        SetStatus(AppStrings.T("Запись отменена.", "Recording cancelled."), Theme.Muted);
    }

    private void ResetRecordingUi()
    {
        _recordTimer.Stop();
        Text = _baseTitle;
        _recordButton.Text = AppStrings.T("● Записать  ·  F8", "● Record  ·  F8");
        UpdateRecordHotkey();
    }

    private void RestoreWindow()
    {
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        NativeInterop.SetForegroundWindow(Handle);
        Activate();
        BringToFront();
    }

    private void UpdateRecordingTitle()
    {
        if (_recorder is not { IsRecording: true }) return;
        var elapsed = _recorder.Elapsed;
        Text = AppStrings.Format("● REC {0:mm\\:ss} · F8 стоп — {1}", "● REC {0:mm\\:ss} · F8 stops — {1}", elapsed, _baseTitle);
        SetStatus(AppStrings.Format("● Идёт запись {0:mm\\:ss} · событий: {1} · F8 в любом окне — остановить",
            "● Recording {0:mm\\:ss} · events: {1} · F8 in any window stops", elapsed, _recorder.EventCount), Theme.Red);
    }

    // ----- Helpers -----

    private void ShowHelp()
    {
        using var help = new Form
        {
            Text = AppStrings.T("Справка по макросам", "Macro reference"),
            ClientSize = new Size(720, 600),
            StartPosition = FormStartPosition.CenterParent,
            BackColor = Theme.Window,
            ForeColor = Theme.Text,
            Icon = BrandAssets.LoadIcon(),
            ShowInTaskbar = false,
            MinimizeBox = false,
            Padding = new Padding(12)
        };
        var text = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Card,
            ForeColor = Theme.Text,
            Font = new Font("Consolas", 10F),
            Text = NormalizeNewLines(MacroHelp.Text)
        };
        help.Controls.Add(text);
        ScaleToScreen(help);
        text.HandleCreated += (_, _) => Theme.ApplyScrollBars(text);
        help.HandleCreated += (_, _) => NativeInterop.ApplyWindowFrame(help.Handle, Theme.IsDark && !Theme.HighContrast);
        help.Shown += (_, _) => text.Select(0, 0);
        help.ShowDialog(this);
    }

    /// <summary>For a window whose sizes are written for 100%. Called with its contents, or only the empty window would grow.</summary>
    private static void ScaleToScreen(Form window)
    {
        window.SuspendLayout();
        window.AutoScaleDimensions = new SizeF(96, 96);
        window.AutoScaleMode = AutoScaleMode.Dpi;
        window.ResumeLayout(true);
    }

    private string? Prompt(string caption, string value)
    {
        using var dialog = new Form
        {
            Text = caption,
            ClientSize = new Size(380, 112),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            BackColor = Theme.Window,
            ForeColor = Theme.Text,
            Font = new Font("Segoe UI", 9F)
        };
        var input = new TextBox
        {
            Text = value, Location = new Point(14, 16), Width = 352, BackColor = Theme.Input, ForeColor = Theme.Text,
            BorderStyle = BorderStyle.FixedSingle, MaxLength = MacroLibrary.MaximumNameLength
        };
        var ok = new RoundedButton
        {
            Text = "OK", Location = new Point(246, 62), Size = new Size(120, 34), DialogResult = DialogResult.OK,
            FillColor = Theme.Accent, HoverColor = Theme.AccentHover, ForeColor = Theme.OnAccent, BorderColor = Theme.Accent,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold)
        };
        var cancel = new RoundedButton
        {
            Text = AppStrings.T("Отмена", "Cancel"), Location = new Point(118, 62), Size = new Size(120, 34),
            DialogResult = DialogResult.Cancel, FillColor = Theme.Card, HoverColor = Theme.CardHover, Font = new Font("Segoe UI", 9F)
        };
        dialog.Controls.AddRange([input, ok, cancel]);
        ScaleToScreen(dialog);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        dialog.HandleCreated += (_, _) => NativeInterop.ApplyWindowFrame(dialog.Handle, Theme.IsDark && !Theme.HighContrast);
        while (dialog.ShowDialog(this) == DialogResult.OK)
        {
            var name = input.Text.Trim();
            if (MacroLibrary.IsValidName(name)) return name;
            Error(AppStrings.T("Имя не может быть пустым, длиннее 60 символов или содержать \\ / : * ? \" < > |.",
                "The name cannot be empty, longer than 60 characters, or contain \\ / : * ? \" < > |."));
        }
        return null;
    }

    private void Error(string message) =>
        MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private void DrawListItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        var selected = (e.State & DrawItemState.Selected) != 0;
        using (var background = new SolidBrush(Theme.Card)) e.Graphics.FillRectangle(background, e.Bounds);
        if (selected)
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var path = CardPanel.RoundedRectangle(Rectangle.Inflate(e.Bounds, -1, -2), LogicalToDeviceUnits(7));
            using var fill = new SolidBrush(Theme.AccentSoft);
            e.Graphics.FillPath(fill, path);
        }
        var text = _list.Items[e.Index]?.ToString() ?? string.Empty;
        var bounds = Rectangle.FromLTRB(e.Bounds.Left + LogicalToDeviceUnits(10), e.Bounds.Top, e.Bounds.Right - 4, e.Bounds.Bottom);
        const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        var enabled = _library.IsEnabled(text);
        if (!enabled)
        {
            var state = AppStrings.T("откл.", "off");
            var width = TextRenderer.MeasureText(e.Graphics, state, _list.Font).Width;
            TextRenderer.DrawText(e.Graphics, state, _list.Font, Rectangle.FromLTRB(bounds.Right - width, bounds.Top, bounds.Right, bounds.Bottom),
                Theme.Muted, flags | TextFormatFlags.Right);
            bounds.Width = Math.Max(1, bounds.Width - width);
        }
        TextRenderer.DrawText(e.Graphics, text, _list.Font, bounds, selected ? Theme.AccentText : enabled ? Theme.Text : Theme.Muted, flags);
    }

    private static string NormalizeNewLines(string text) => text.Replace("\r\n", "\n").Replace("\n", "\r\n");

    private static BufferedTableLayoutPanel Grid(int columns, int rows, Color? background = null) => new()
    {
        Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = Padding.Empty,
        ColumnCount = columns, RowCount = rows, BackColor = background ?? Theme.Card
    };

    private static Control ButtonPair(Control left, Control right)
    {
        var grid = Grid(2, 1);
        grid.Padding = new Padding(0, 3, 0, 3);
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        left.Margin = new Padding(0, 0, 3, 0);
        right.Margin = new Padding(3, 0, 0, 0);
        grid.Controls.Add(left, 0, 0);
        grid.Controls.Add(right, 1, 0);
        return grid;
    }

    private static RoundedButton Small(string text, EventHandler? click)
    {
        var button = new RoundedButton
        {
            Text = text, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 8.6F),
            FillColor = Theme.Input, HoverColor = Theme.CardHover, BorderColor = Theme.Border
        };
        if (click is not null) button.Click += click;
        return button;
    }

    private RoundedButton HistoryButton(string glyph, string caption, Action action)
    {
        var button = Small(glyph, (_, _) => action());
        button.Font = new Font("Segoe MDL2 Assets", 9.5F);
        button.AccessibleName = caption;
        button.Enabled = false;
        _toolTip.SetToolTip(button, caption);
        return button;
    }

    private static Label Label(string text, float size, FontStyle style, Color color) => new()
    {
        Text = text, Font = new Font("Segoe UI", size, style), ForeColor = color, Dock = DockStyle.Fill,
        BackColor = Color.Transparent, AutoEllipsis = true, UseMnemonic = false,
        Margin = Padding.Empty, TextAlign = ContentAlignment.MiddleLeft
    };
}
