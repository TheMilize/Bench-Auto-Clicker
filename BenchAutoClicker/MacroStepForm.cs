namespace BenchAutoClicker;

/// <summary>
/// Edits one macro step through fields instead of script text: keys can be pressed, a position
/// taken from the cursor, and the resulting command is checked live before it is accepted.
/// </summary>
internal sealed class MacroStepForm : Form
{
    private static readonly string[] ButtonTokens = ["left", "right", "middle", "x1", "x2"];

    private readonly MacroStepTemplate _template;
    private readonly List<Action> _readers = [];
    private readonly Label _preview;
    private readonly Label _meaning;
    private readonly RoundedButton _ok;
    private TextBox? _capturing;
    private RoundedButton? _captureButton;
    private CancellationTokenSource? _cursorCountdown;

    public string Result { get; private set; } = string.Empty;

    public MacroStepForm(string line, string heading)
    {
        _template = MacroSteps.Template(line);
        SuspendLayout(); // Scaled as a whole at the end, not while it is still empty.
        Text = AppStrings.T("Шаг макроса", "Macro step");
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        Icon = BrandAssets.LoadIcon();
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9F);
        KeyPreview = true;

        var layout = new BufferedTableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(16, 12, 16, 14), ColumnCount = 1, BackColor = Theme.Window
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(layout);

        var height = 16 + 14;
        void Row(Control control, int rowHeight)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, rowHeight));
            control.Dock = DockStyle.Fill;
            layout.Controls.Add(control, 0, layout.RowStyles.Count - 1);
            height += rowHeight;
        }

        Row(Caption(heading, 12F, FontStyle.Bold, Theme.Text), 34);
        foreach (var field in _template.Fields)
        {
            var caption = Caption(field.Label, 8.2F, FontStyle.Regular, Theme.Muted);
            caption.TextAlign = ContentAlignment.BottomLeft;
            caption.Padding = new Padding(0, 0, 0, 3);
            Row(caption, 28);
            Row(BuildField(field), 40);
            var hint = Hint(field);
            if (hint is not null) Row(Caption(hint, 7.8F, FontStyle.Regular, Theme.Muted), 20);
        }

        var previewCard = new CardPanel { Padding = new Padding(12, 6, 12, 6), Margin = new Padding(0, 10, 0, 0) };
        var previewLayout = new BufferedTableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Theme.Card };
        previewLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        previewLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        previewLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        _meaning = Caption(string.Empty, 9F, FontStyle.Bold, Theme.Text);
        _preview = Caption(string.Empty, 9F, FontStyle.Regular, Theme.Muted);
        _preview.Font = new Font("Consolas", 9.5F);
        _meaning.Dock = DockStyle.Fill;
        _preview.Dock = DockStyle.Fill;
        previewLayout.Controls.Add(_meaning, 0, 0);
        previewLayout.Controls.Add(_preview, 0, 1);
        previewCard.Controls.Add(previewLayout);
        Row(previewCard, 70);

        var buttons = new BufferedTableLayoutPanel { ColumnCount = 3, RowCount = 1, BackColor = Theme.Window, Padding = new Padding(0, 12, 0, 0) };
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
        buttons.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var cancel = new RoundedButton
        {
            Text = AppStrings.T("Отмена", "Cancel"), Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0),
            FillColor = Theme.Card, HoverColor = Theme.CardHover, Font = new Font("Segoe UI", 9F), DialogResult = DialogResult.Cancel
        };
        _ok = new RoundedButton
        {
            Text = AppStrings.T("Готово", "Done"), Dock = DockStyle.Fill, Margin = Padding.Empty,
            FillColor = Theme.Accent, HoverColor = Theme.AccentHover, ForeColor = Theme.OnAccent, BorderColor = Theme.Accent,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold)
        };
        _ok.Click += (_, _) => Accept();
        buttons.Controls.Add(cancel, 1, 0);
        buttons.Controls.Add(_ok, 2, 0);
        Row(buttons, 56);
        CancelButton = cancel;

        ClientSize = new Size(560, height);
        ResumeLayout(true);
        UpdatePreview(null, EventArgs.Empty);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeInterop.ApplyWindowFrame(Handle, Theme.IsDark && !Theme.HighContrast);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _cursorCountdown?.Cancel();
        base.OnFormClosed(e);
    }

    /// <summary>While capturing, the next key (with Ctrl/Shift/Alt/Win held) becomes the field's value.</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_capturing is { } target)
        {
            var key = keyData & Keys.KeyCode;
            if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LControlKey or Keys.RControlKey
                or Keys.LShiftKey or Keys.RShiftKey or Keys.LMenu or Keys.RMenu)
                return true; // wait for the main key
            var codes = new List<ushort>();
            if ((Control.ModifierKeys & Keys.Control) != 0) codes.Add(MacroKeys.Control);
            if ((Control.ModifierKeys & Keys.Shift) != 0) codes.Add(MacroKeys.Shift);
            if ((Control.ModifierKeys & Keys.Alt) != 0) codes.Add(MacroKeys.Alt);
            if (IsWinDown() && key is not (Keys.LWin or Keys.RWin)) codes.Add(MacroKeys.Win);
            codes.Add((ushort)key);
            target.Text = MacroKeys.ComboName(codes);
            StopCapture();
            return true;
        }
        if (keyData == Keys.Enter && ActiveControl is not RoundedButton)
        {
            Accept();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private Control BuildField(MacroField field)
    {
        switch (field.Kind)
        {
            case MacroFieldKind.Keys:
            {
                var box = Input(field.Value, monospace: true);
                var capture = Action(AppStrings.T("⌨ Нажать клавиши", "⌨ Press keys"));
                capture.Click += (_, _) =>
                {
                    if (_capturing is not null) StopCapture();
                    else StartCapture(box, capture);
                };
                _readers.Add(() => field.Value = box.Text.Trim());
                return WithButton(new InputSurface(box), capture, 170);
            }
            case MacroFieldKind.Point:
            {
                var parts = field.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var x = Input(parts.ElementAtOrDefault(0) ?? string.Empty, monospace: true);
                var y = Input(parts.ElementAtOrDefault(1) ?? string.Empty, monospace: true);
                var take = Action(AppStrings.T("◎ Взять курсор (3 с)", "◎ Take cursor (3 s)"));
                take.Click += async (_, _) => await TakeCursorAsync(x, y, take);
                _readers.Add(() =>
                {
                    var (left, top) = (x.Text.Trim(), y.Text.Trim());
                    field.Value = left.Length == 0 && top.Length == 0 ? string.Empty : $"{left} {top}";
                });
                var pair = new BufferedTableLayoutPanel { ColumnCount = 3, RowCount = 1, BackColor = Theme.Window, Margin = Padding.Empty };
                pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                pair.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 178));
                pair.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                var xSurface = Labeled(new InputSurface(x), "X");
                var ySurface = Labeled(new InputSurface(y), "Y");
                xSurface.Margin = new Padding(0, 0, 6, 0);
                ySurface.Margin = new Padding(0, 0, 8, 0);
                take.Dock = DockStyle.Fill;
                pair.Controls.Add(xSurface, 0, 0);
                pair.Controls.Add(ySurface, 1, 0);
                pair.Controls.Add(take, 2, 0);
                return pair;
            }
            case MacroFieldKind.Button:
            {
                var names = new[]
                {
                    AppStrings.T("Левая", "Left"), AppStrings.T("Правая", "Right"), AppStrings.T("Средняя", "Middle"), "X1", "X2"
                };
                var select = new SelectBox(names) { SelectedIndex = Math.Max(0, Array.IndexOf(ButtonTokens, field.Value)) };
                select.SelectedIndexChanged += UpdatePreview;
                _readers.Add(() => field.Value = ButtonTokens[Math.Clamp(select.SelectedIndex, 0, ButtonTokens.Length - 1)]);
                return new InputSurface(select);
            }
            default:
            {
                var box = Input(field.Value, monospace: field.Kind is MacroFieldKind.Raw or MacroFieldKind.Duration or MacroFieldKind.Number);
                _readers.Add(() => field.Value = field.Kind == MacroFieldKind.Text ? box.Text : box.Text.Trim());
                return new InputSurface(box);
            }
        }
    }

    private static string? Hint(MacroField field) => field.Kind switch
    {
        MacroFieldKind.Keys => AppStrings.T("Например: W, Space, Ctrl+C — или кнопка справа и само сочетание.",
            "For example: W, Space, Ctrl+C, or the button and the keys themselves."),
        MacroFieldKind.Duration => AppStrings.T("500 = мс · 1.5s · 2m · случайно: 200..400",
            "500 = ms · 1.5s · 2m · random: 200..400"),
        MacroFieldKind.Point when field.Optional => AppStrings.T("Пусто — там, где сейчас курсор.", "Empty: wherever the cursor is."),
        MacroFieldKind.Raw => AppStrings.T("Команда целиком, как в тексте макроса. Справка — в редакторе.",
            "The whole command as in the macro text. See Help in the editor."),
        _ => null
    };

    private void StartCapture(TextBox box, RoundedButton button)
    {
        _capturing = box;
        _captureButton = button;
        button.Text = AppStrings.T("Нажмите клавиши…", "Press the keys…");
        button.ForeColor = Theme.Amber;
        box.Focus();
    }

    private void StopCapture()
    {
        if (_captureButton is { } button)
        {
            button.Text = AppStrings.T("⌨ Нажать клавиши", "⌨ Press keys");
            button.ForeColor = Theme.Text;
        }
        _capturing = null;
        _captureButton = null;
        UpdatePreview(null, EventArgs.Empty);
    }

    private async Task TakeCursorAsync(TextBox x, TextBox y, RoundedButton button)
    {
        _cursorCountdown?.Cancel();
        var countdown = _cursorCountdown = new CancellationTokenSource();
        var caption = button.Text;
        try
        {
            for (var remaining = 3; remaining > 0; remaining--)
            {
                button.Text = AppStrings.Format("Наведите… {0}", "Point… {0}", remaining);
                await Task.Delay(1000, countdown.Token);
            }
            var point = NativeInterop.GetCursorPosition();
            x.Text = point.X.ToString(System.Globalization.CultureInfo.InvariantCulture);
            y.Text = point.Y.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            if (!button.IsDisposed) button.Text = caption;
        }
    }

    private void UpdatePreview(object? sender, EventArgs e)
    {
        foreach (var read in _readers) read();
        var line = _template.Compose();
        var error = MacroSteps.Validate(line);
        _preview.Text = line;
        if (error is null)
        {
            _meaning.Text = MacroSteps.Describe(line).Title + Detail(line);
            _meaning.ForeColor = Theme.Text;
        }
        else
        {
            _meaning.Text = "✕ " + error;
            _meaning.ForeColor = Theme.Red;
        }
        _ok.Enabled = error is null;
    }

    private static string Detail(string line)
    {
        var detail = MacroSteps.Describe(line).Detail;
        return detail.Length == 0 ? string.Empty : " · " + detail;
    }

    private void Accept()
    {
        UpdatePreview(null, EventArgs.Empty);
        if (!_ok.Enabled) return;
        Result = _template.Compose();
        DialogResult = DialogResult.OK;
        Close();
    }

    private TextBox Input(string text, bool monospace)
    {
        var box = new TextBox
        {
            Text = text, BorderStyle = BorderStyle.None, BackColor = Theme.Input, ForeColor = Theme.Text,
            Font = monospace ? new Font("Consolas", 10F) : new Font("Segoe UI", 9.5F)
        };
        box.TextChanged += UpdatePreview;
        return box;
    }

    private static RoundedButton Action(string text) => new()
    {
        Text = text, Dock = DockStyle.Fill, Margin = Padding.Empty, Font = new Font("Segoe UI", 8.6F),
        FillColor = Theme.Input, HoverColor = Theme.CardHover, BorderColor = Theme.Border
    };

    private static Control WithButton(Control input, Control button, int buttonWidth)
    {
        var grid = new BufferedTableLayoutPanel { ColumnCount = 2, RowCount = 1, BackColor = Theme.Window, Margin = Padding.Empty };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, buttonWidth));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        input.Dock = DockStyle.Fill;
        input.Margin = new Padding(0, 0, 8, 0);
        grid.Controls.Add(input, 0, 0);
        grid.Controls.Add(button, 1, 0);
        return grid;
    }

    private static Control Labeled(Control input, string label)
    {
        var grid = new BufferedTableLayoutPanel { ColumnCount = 2, RowCount = 1, BackColor = Theme.Window, Dock = DockStyle.Fill };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 20));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var caption = Caption(label, 9F, FontStyle.Bold, Theme.Muted);
        caption.Dock = DockStyle.Fill;
        input.Dock = DockStyle.Fill;
        grid.Controls.Add(caption, 0, 0);
        grid.Controls.Add(input, 1, 0);
        return grid;
    }

    private static Label Caption(string text, float size, FontStyle style, Color color) => new()
    {
        Text = text, Font = new Font("Segoe UI", size, style), ForeColor = color, BackColor = Color.Transparent,
        AutoEllipsis = true, UseMnemonic = false, Margin = Padding.Empty, TextAlign = ContentAlignment.MiddleLeft
    };

    private static bool IsWinDown() => (GetKeyState(0x5B) & 0x8000) != 0 || (GetKeyState(0x5C) & 0x8000) != 0;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetKeyState(int key);
}
