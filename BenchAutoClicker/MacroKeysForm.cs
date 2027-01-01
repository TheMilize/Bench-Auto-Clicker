namespace BenchAutoClicker;

/// <summary>One row per macro: on or off, its own shortcut and how many times that shortcut repeats it.</summary>
internal sealed class MacroKeysForm : BufferedForm
{
    private const int RowHeight = 46;
    private readonly List<(string Macro, ToggleSwitch Enabled, HotkeyBox Key, NumberBox Repeat)> _rows = [];
    private readonly Func<IReadOnlyList<MacroBinding>, string?> _validate;
    private readonly Label _error;
    private readonly ToolTip _toolTip = new();

    public IReadOnlyList<MacroBinding> Result { get; private set; } = [];

    /// <summary>Macros switched off here; their shortcuts are still part of <see cref="Result"/>.</summary>
    public IReadOnlyList<string> Disabled { get; private set; } = [];

    public MacroKeysForm(IReadOnlyList<string> macros, IReadOnlyList<MacroBinding> bindings,
        Func<IReadOnlyList<MacroBinding>, string?> validate, IReadOnlyList<string>? occupied = null,
        IReadOnlyCollection<string>? disabled = null)
    {
        _validate = validate;
        SuspendLayout();
        Text = AppStrings.T("Клавиши макросов", "Macro shortcuts");
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(600, 258 + RowHeight * Math.Clamp(macros.Count, 2, 8));
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        Icon = BrandAssets.LoadIcon();
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9F);

        var layout = Grid(1, 5);
        layout.Padding = new Padding(16, 12, 16, 12);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var height in new[] { 108F, 24F }) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        Controls.Add(layout);

        layout.Controls.Add(Caption(AppStrings.T(
            "Клавиша запускает свой макрос сразу, в любом окне. Повторное нажатие останавливает его, клавиша другого макроса переключает на него. Подходит клавиша, сочетание или боковая кнопка мыши (нажмите её над полем); буква или цифра не будет печататься в других окнах, пока программа открыта. Переключатель слева временно отключает макрос: клавиша освобождается, но остаётся за ним.",
            "A key starts its macro at once, in any window. Pressing it again stops the macro; another macro's key switches to that one. Use a key, a combination or a side mouse button (press it over the field); a letter or digit will not type in other windows while the app is open. The switch on the left turns a macro off for a while: its key is freed but stays with it."),
            Theme.Muted), 0, 0);

        var header = Row();
        header.Controls.Add(Caption(AppStrings.T("Макрос", "Macro"), Theme.Muted), 0, 0);
        header.Controls.Add(Caption(AppStrings.T("Клавиша", "Shortcut"), Theme.Muted), 1, 0);
        header.Controls.Add(Caption(AppStrings.T("Повторов, 0 = ∞", "Repeats, 0 = ∞"), Theme.Muted), 2, 0);
        layout.Controls.Add(header, 0, 1);

        var scroll = new BufferedPanel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Window, Margin = Padding.Empty };
        scroll.HandleCreated += (_, _) => Theme.ApplyScrollBars(scroll);
        layout.Controls.Add(scroll, 0, 2);
        if (macros.Count == 0)
            scroll.Controls.Add(Caption(AppStrings.T("Макросов пока нет: запишите или добавьте первый.",
                "No macros yet: record or add the first one."), Theme.Text));

        foreach (var macro in macros)
        {
            var binding = bindings.FirstOrDefault(item => item is not null &&
                string.Equals(item.Macro, macro, StringComparison.OrdinalIgnoreCase));
            var enabled = new ToggleSwitch
            {
                Text = macro, Checked = disabled?.Contains(macro, StringComparer.OrdinalIgnoreCase) != true,
                Font = Font, BackColor = Theme.Window, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0)
            };
            _toolTip.SetToolTip(enabled, macro);
            var key = new HotkeyBox
            {
                AllowPlainKeys = true, Value = binding?.Hotkey ?? string.Empty, Placeholder = AppStrings.T("Не задана", "Not set"),
                Dock = DockStyle.Fill, Margin = new Padding(0, 4, 8, 4),
                AccessibleName = AppStrings.T($"Клавиша макроса «{macro}»", $"Shortcut for “{macro}”")
            };
            var repeat = new NumberBox
            {
                Minimum = 0, Maximum = 100000, Value = Math.Clamp(binding?.Repeat ?? 1, 0, 100000), ZeroText = "∞",
                Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 4),
                AccessibleName = AppStrings.T($"Повторов макроса «{macro}»", $"Repeats for “{macro}”")
            };
            var clear = new RoundedButton
            {
                Text = "✕", Dock = DockStyle.Fill, Margin = new Padding(8, 4, 0, 4), FillColor = Theme.Input,
                HoverColor = Theme.CardHover, AccessibleName = AppStrings.T($"Убрать клавишу «{macro}»", $"Clear the shortcut for “{macro}”")
            };
            clear.Click += (_, _) => { key.CancelCapture(); key.Value = string.Empty; };
            enabled.CheckedChanged += (_, _) =>
            {
                enabled.ForeColor = enabled.Checked ? Theme.Text : Theme.Muted;
                Validate(out _);
            };
            if (!enabled.Checked) enabled.ForeColor = Theme.Muted;
            key.ValueChanged += (_, _) => Validate(out _);
            key.CaptureStateChanged += (_, _) =>
            {
                if (key.CaptureError.Length > 0) _error!.Text = key.CaptureError;
                else Validate(out _);
            };
            var row = Row();
            row.Dock = DockStyle.Top;
            row.Height = RowHeight;
            row.Controls.Add(enabled, 0, 0);
            row.Controls.Add(key, 1, 0);
            row.Controls.Add(repeat, 2, 0);
            row.Controls.Add(clear, 3, 0);
            _rows.Add((macro, enabled, key, repeat));
            scroll.Controls.Add(row);
            row.BringToFront(); // Docked rows stack in creation order.
        }

        _error = Caption(occupied is { Count: > 0 }
            ? AppStrings.T($"Сейчас не работает — занято другой программой: {string.Join(", ", occupied)}",
                $"Not working now — in use by another app: {string.Join(", ", occupied)}")
            : string.Empty, Theme.Red);
        layout.Controls.Add(_error, 0, 3);

        var actions = Grid(2, 1);
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var cancel = new RoundedButton
        {
            Text = AppStrings.T("Отмена", "Cancel"), DialogResult = DialogResult.Cancel, Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 8, 0), FillColor = Theme.Card, HoverColor = Theme.CardHover
        };
        var save = new RoundedButton
        {
            Text = AppStrings.T("Сохранить", "Save"), Dock = DockStyle.Fill, Margin = Padding.Empty,
            FillColor = Theme.Accent, HoverColor = Theme.AccentHover, ForeColor = Theme.OnAccent, BorderColor = Theme.Accent
        };
        save.Click += (_, _) => Apply();
        actions.Controls.Add(cancel, 0, 0);
        actions.Controls.Add(save, 1, 0);
        layout.Controls.Add(actions, 0, 4);
        CancelButton = cancel;
        // A focused shortcut field starts listening at once, so the dialog must not open on one.
        ActiveControl = cancel;
        ResumeLayout(true);
    }

    private bool Validate(out IReadOnlyList<MacroBinding> bindings)
    {
        var assigned = _rows.Where(row => row.Key.Value.Length > 0)
            .Select(row => (row.Enabled.Checked, Binding: new MacroBinding(row.Macro, row.Key.Value, (int)row.Repeat.Value))).ToArray();
        bindings = assigned.Select(item => item.Binding).ToArray();
        // A macro that is off only needs a possible key: it may share one with a macro that is on.
        _error.Text = _validate(assigned.Where(item => item.Checked).Select(item => item.Binding).ToArray()) ??
            bindings.Select(binding => HotkeyGesture.TryParseMacroKey(binding.Hotkey, out _, out var error) ? string.Empty : error)
                .FirstOrDefault(error => error.Length > 0) ?? string.Empty;
        return _error.Text.Length == 0;
    }

    private void Apply()
    {
        foreach (var row in _rows) row.Repeat.Commit();
        if (!Validate(out var bindings)) return;
        Result = bindings;
        Disabled = _rows.Where(row => !row.Enabled.Checked).Select(row => row.Macro).ToArray();
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeInterop.ApplyWindowFrame(Handle, Theme.IsDark && !Theme.HighContrast);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _toolTip.Dispose();
        base.Dispose(disposing);
    }

    private static BufferedTableLayoutPanel Row()
    {
        var row = Grid(4, 1);
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 44));
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        return row;
    }

    private static BufferedTableLayoutPanel Grid(int columns, int rows) => new()
    {
        Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = Padding.Empty,
        ColumnCount = columns, RowCount = rows, BackColor = Theme.Window
    };

    private static Label Caption(string text, Color color) => new()
    {
        Text = text, ForeColor = color, BackColor = Color.Transparent, Dock = DockStyle.Fill, AutoEllipsis = true,
        UseMnemonic = false, Margin = Padding.Empty, TextAlign = ContentAlignment.MiddleLeft
    };
}
