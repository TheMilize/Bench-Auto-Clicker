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
    private readonly string _baseTitle;
    private MacroHookRecorder? _recorder;
    private CancellationTokenSource? _countdown;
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
        MinimumSize = new Size(720, 500);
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
        _list = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Card,
            ForeColor = Theme.Text,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 28,
            IntegralHeight = false,
            Margin = new Padding(0, 4, 0, 6),
            Font = new Font("Segoe UI", 9.2F)
        };
        _list.DrawItem += DrawListItem;
        _list.SelectedIndexChanged += (_, _) => ListSelectionChanged();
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

        var header = Grid(2, 1, Theme.Window);
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        _nameLabel = Label(string.Empty, 13F, FontStyle.Bold, Theme.Text);
        _caret = Label(string.Empty, 8F, FontStyle.Regular, Theme.Muted);
        _caret.TextAlign = ContentAlignment.MiddleRight;
        header.Controls.Add(_nameLabel, 0, 0);
        header.Controls.Add(_caret, 1, 0);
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
            Text = AppStrings.T("● Записать  ·  F8 стоп", "● Record  ·  F8 stops")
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
        scriptLayout.Controls.Add(editorCard, 0, 2);

        _status = Label(string.Empty, 8.4F, FontStyle.Regular, Theme.Muted);
        _status.Cursor = Cursors.Hand;
        _status.Click += (_, _) => JumpToError();
        scriptLayout.Controls.Add(_status, 0, 3);

        // Bottom bar.
        var hint = Label(AppStrings.T(
            "Ctrl+S — сохранить · F8 — стоп записи · клики по окнам Bench не записываются",
            "Ctrl+S saves · F8 stops recording · clicks on Bench windows are not recorded"), 8F, FontStyle.Regular, Theme.Muted);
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
            ValidateScript(showSuccess: true);
        };
        _recordTimer.Tick += (_, _) => UpdateRecordingTitle();

        AllowDrop = true;
        DragEnter += EditorDragEnter;
        DragDrop += EditorDragDrop;
        _library.SeedIfEmpty();
        ReloadList(selected);
        ResumeLayout(true);
    }

    public string? SelectedMacro => _current;
    public bool RecordMoves => _recordMoves.Checked;
    public bool RecordTiming => _recordTiming.Checked;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeInterop.ApplyWindowFrame(Handle, Theme.IsDark && !Theme.HighContrast);
        // Owner-drawn item height is in device pixels and is not scaled automatically.
        _list.ItemHeight = Math.Min(255, LogicalToDeviceUnits(28));
        if (Theme.IsDark && !Theme.HighContrast)
        {
            // Dark native scroll bars for the script and the list.
            _ = SetWindowTheme(_editor.Handle, "DarkMode_Explorer", null);
            _ = SetWindowTheme(_list.Handle, "DarkMode_Explorer", null);
        }
    }

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr window, string? subApplication, string? idList);

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _editor.Focus();
        if (_startRecordingOnShow)
        {
            _startRecordingOnShow = false;
            if (_current is null) CreateMacro(AppStrings.T("Запись", "Recording"));
            ToggleRecording();
        }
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
        _loading = true;
        try
        {
            _current = name;
            _editor.Text = name is null ? string.Empty : NormalizeNewLines(_library.Load(name) ?? string.Empty);
            _editor.Enabled = name is not null;
            _editor.SelectionStart = 0;
            _nameLabel.Text = name ?? AppStrings.T("Создайте первый макрос", "Create your first macro");
            SetDirty(false);
        }
        finally
        {
            _loading = false;
        }
        ValidateScript(showSuccess: true);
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
        if (TrySave(name, _editor.Text)) ReloadList(name);
    }

    private void RenameMacro()
    {
        if (_current is null) return;
        var name = Prompt(AppStrings.T("Новое имя макроса", "New macro name"), _current);
        if (name is null || name == _current) return;
        try
        {
            if (_dirty) _library.Save(_current, _editor.Text);
            _library.Rename(_current, name);
            SetDirty(false);
            _current = null;
            ReloadList(name);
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
        if (answer == DialogResult.Cancel) return false;
        if (answer == DialogResult.Yes && !TrySave(_current, _editor.Text)) return false;
        SetDirty(false);
        return true;
    }

    private void SetDirty(bool dirty)
    {
        _dirty = dirty;
        if (_current is not null) _nameLabel.Text = dirty ? _current + " •" : _current;
        _saveButton.Enabled = _current is not null;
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

    private void InsertLines(string text)
    {
        if (_current is null)
        {
            CreateMacro();
            if (_current is null) return;
        }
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
        void Add(string caption, string snippet) =>
            menu.Items.Add(new ToolStripMenuItem(caption, null, (_, _) => InsertLines(snippet)) { ForeColor = Theme.Text });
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
        Add(AppStrings.T("Вызвать другой макрос", "Call another macro"), "call \"Macro name\"");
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

    // ----- Recording -----

    private async void ToggleRecording()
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
        try
        {
            for (var remaining = 3; remaining > 0; remaining--)
            {
                SetStatus(AppStrings.Format("Запись начнётся через {0}… Переключитесь в нужное окно.",
                    "Recording starts in {0}… Switch to your target window.", remaining), Theme.Amber);
                Text = $"{remaining}… — {_baseTitle}";
                await Task.Delay(1000, token);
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
        _recordButton.Text = AppStrings.T("■ Остановить (F8)", "■ Stop (F8)");
        SetStatus(AppStrings.T("● Идёт запись. F8 — остановить. Окно свернётся, чтобы не мешать.",
            "● Recording. Press F8 to stop. This window minimizes out of the way."), Theme.Red);
        _recordTimer.Start();
        UpdateRecordingTitle();
        WindowState = FormWindowState.Minimized;
    }

    private void FinishRecording()
    {
        if (_recorder is not { IsRecording: true }) return;
        _recorder.Stop();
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
        _recorder?.Stop();
        ResetRecordingUi();
        RestoreWindow();
        SetStatus(AppStrings.T("Запись отменена.", "Recording cancelled."), Theme.Muted);
    }

    private void ResetRecordingUi()
    {
        _recordTimer.Stop();
        Text = _baseTitle;
        _recordButton.Text = AppStrings.T("● Записать  ·  F8 стоп", "● Record  ·  F8 stops");
    }

    private void RestoreWindow()
    {
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    private void UpdateRecordingTitle()
    {
        if (_recorder is not { IsRecording: true }) return;
        var elapsed = _recorder.Elapsed;
        Text = AppStrings.Format("● REC {0:mm\\:ss} · F8 стоп — {1}", "● REC {0:mm\\:ss} · F8 stops — {1}", elapsed, _baseTitle);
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
            AutoScaleDimensions = new SizeF(96, 96),
            AutoScaleMode = AutoScaleMode.Dpi,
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
        help.HandleCreated += (_, _) => NativeInterop.ApplyWindowFrame(help.Handle, Theme.IsDark && !Theme.HighContrast);
        help.Shown += (_, _) => text.Select(0, 0);
        help.ShowDialog(this);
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
            AutoScaleDimensions = new SizeF(96, 96),
            AutoScaleMode = AutoScaleMode.Dpi,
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
        TextRenderer.DrawText(e.Graphics, text, _list.Font, bounds, selected ? Theme.AccentText : Theme.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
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

    private static Label Label(string text, float size, FontStyle style, Color color) => new()
    {
        Text = text, Font = new Font("Segoe UI", size, style), ForeColor = color, Dock = DockStyle.Fill,
        BackColor = Color.Transparent, AutoEllipsis = true, UseMnemonic = false,
        Margin = Padding.Empty, TextAlign = ContentAlignment.MiddleLeft
    };
}
