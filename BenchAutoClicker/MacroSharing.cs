using System.Drawing;

namespace BenchAutoClicker;

/// <summary>Sharing macros between people: one file per macro, including the macros it calls.</summary>
internal static class MacroSharing
{
    public const long MaximumFileBytes = 16 * 1024 * 1024;

    public static string FileFilter => AppStrings.T(
        "Макросы Bench (*.bmacro;*.txt)|*.bmacro;*.txt|Все файлы (*.*)|*.*",
        "Bench macros (*.bmacro;*.txt)|*.bmacro;*.txt|All files (*.*)|*.*");

    public static bool IsMacroFile(string path) =>
        path.EndsWith(MacroLibrary.Extension, StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase);

    /// <summary>Lets the user pick files (or uses dropped ones), previews them and adds them to the library.</summary>
    /// <returns>The name of the first added macro, or null when nothing was added.</returns>
    public static string? AddFromFiles(IWin32Window owner, MacroLibrary library, IReadOnlyList<string>? paths = null)
    {
        if (paths is null)
        {
            using var dialog = new OpenFileDialog
            {
                Title = AppStrings.T("Добавить макрос", "Add a macro"),
                Filter = FileFilter,
                Multiselect = true
            };
            if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
            paths = dialog.FileNames;
        }

        var entries = new List<MacroPackageEntry>();
        Size? screen = null;
        var problems = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                if (new FileInfo(path).Length > MaximumFileBytes)
                    throw new IOException(AppStrings.T("файл больше 16 МБ.", "the file is larger than 16 MB."));
                var content = MacroPackage.Unpack(File.ReadAllText(path), Path.GetFileNameWithoutExtension(path));
                entries.AddRange(content.Entries);
                screen ??= content.Screen;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                problems.Add($"{Path.GetFileName(path)}: {exception.Message}");
            }
        }
        if (problems.Count > 0)
        {
            MessageBox.Show(owner, string.Join(Environment.NewLine, problems), AppStrings.T("Добавить макрос", "Add a macro"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        if (entries.Count == 0) return null;

        var plan = MacroPackage.PlanImport(entries, library.Load);
        using (var preview = new MacroImportForm(plan, screen))
        {
            if (preview.ShowDialog(owner) != DialogResult.OK) return null;
        }

        string? first = null;
        foreach (var item in plan)
        {
            try
            {
                if (item.Status != MacroImportStatus.AlreadyPresent) library.Save(item.TargetName, item.Script);
                first ??= item.TargetName;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                MessageBox.Show(owner, $"{item.TargetName}: {exception.Message}", AppStrings.T("Добавить макрос", "Add a macro"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        return first;
    }

    /// <summary>Saves a shareable file and copies it to the clipboard so it can be pasted into a chat.</summary>
    public static void Share(IWin32Window owner, MacroLibrary library, string name)
    {
        var package = MacroPackage.Pack(name, library.Load, Screen.PrimaryScreen?.Bounds.Size, out var missing);
        using var dialog = new SaveFileDialog
        {
            Title = AppStrings.T("Поделиться макросом", "Share a macro"),
            Filter = AppStrings.T("Макрос Bench (*.bmacro)|*.bmacro", "Bench macro (*.bmacro)|*.bmacro"),
            FileName = MacroLibrary.Clean(name) + MacroLibrary.Extension,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        };
        if (dialog.ShowDialog(owner) != DialogResult.OK) return;
        try
        {
            File.WriteAllText(dialog.FileName, package, new System.Text.UTF8Encoding(false));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(owner, exception.Message, AppStrings.T("Поделиться макросом", "Share a macro"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var copied = false;
        try
        {
            Clipboard.SetFileDropList([dialog.FileName]);
            copied = true;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // Another app may hold the clipboard; the file is still saved.
        }

        var count = MacroPackage.Unpack(package, name).Entries.Count;
        var message = AppStrings.Format(
            "Файл сохранён: {0}\n\nМакросов в файле: {1} (вместе с теми, что вызываются через call).",
            "Saved: {0}\n\nMacros in the file: {1} (including those it calls).", dialog.FileName, count);
        if (copied)
            message += AppStrings.T("\n\nФайл скопирован — вставьте его в чат через Ctrl+V. Другу останется нажать «+ Добавить…» в режиме «Макросы» или перетащить файл в окно Bench Auto Clicker.",
                "\n\nThe file is on the clipboard: paste it into a chat with Ctrl+V. Your friend clicks “+ Add…” in Macro mode or drops the file onto Bench Auto Clicker.");
        if (missing.Count > 0)
            message += AppStrings.Format("\n\nНе найдены вызываемые макросы: {0}", "\n\nCalled macros not found: {0}", string.Join(", ", missing));
        message += AppStrings.T("\n\nПоказать файл в папке?", "\n\nShow the file in its folder?");
        if (MessageBox.Show(owner, message, AppStrings.T("Поделиться макросом", "Share a macro"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
        {
            try
            {
                System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{dialog.FileName}\"");
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Explorer is optional here.
            }
        }
    }

    public static string[] DroppedMacroFiles(IDataObject? data) =>
        data?.GetData(DataFormats.FileDrop) is string[] files ? files.Where(IsMacroFile).ToArray() : [];
}

/// <summary>Shows what will be added before a macro from another person enters the library.</summary>
internal sealed class MacroImportForm : Form
{
    private readonly IReadOnlyList<MacroImportItem> _items;
    private readonly ListBox _list;
    private readonly TextBox _preview;

    public MacroImportForm(IReadOnlyList<MacroImportItem> items, Size? screen)
    {
        _items = items;
        Text = AppStrings.T("Добавить макрос", "Add a macro");
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(760, 540);
        MinimumSize = new Size(560, 420);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        Icon = BrandAssets.LoadIcon();
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9F);

        var layout = new BufferedTableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 2, RowCount = 4, BackColor = Theme.Window
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 260));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        Controls.Add(layout);

        var title = new Label
        {
            Text = AppStrings.Format("Проверьте макрос перед добавлением · {0} шт.", "Review before adding · {0} macro(s)", items.Count),
            Font = new Font("Segoe UI", 12F, FontStyle.Bold), Dock = DockStyle.Fill, ForeColor = Theme.Text,
            TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true
        };
        layout.Controls.Add(title, 0, 0);
        layout.SetColumnSpan(title, 2);

        _list = new ListBox
        {
            Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Theme.Card, ForeColor = Theme.Text,
            IntegralHeight = false, Margin = new Padding(0, 0, 10, 0), Font = new Font("Segoe UI", 9.2F),
            DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 44
        };
        foreach (var item in items) _list.Items.Add(item.TargetName);
        _list.DrawItem += DrawItem;
        _list.SelectedIndexChanged += (_, _) => ShowSelected();
        layout.Controls.Add(_list, 0, 1);

        _preview = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, WordWrap = false, ScrollBars = ScrollBars.Both,
            BorderStyle = BorderStyle.None, BackColor = Theme.Input, ForeColor = Theme.Text, Font = new Font("Consolas", 10F)
        };
        layout.Controls.Add(_preview, 1, 1);

        var warnings = BuildWarnings(items, screen);
        var notes = new Label
        {
            Text = warnings.Count == 0
                ? AppStrings.T("Особых действий не найдено. Макрос всё равно управляет клавиатурой и мышью — запускайте его, только если доверяете автору.",
                    "Nothing unusual found. A macro still controls your keyboard and mouse: run it only if you trust its author.")
                : AppStrings.T("Обратите внимание:\n", "Please note:\n") + string.Join("\n", warnings.Select(warning => "• " + warning)),
            ForeColor = warnings.Count == 0 ? Theme.Muted : Theme.Amber, Dock = DockStyle.Fill, AutoSize = true,
            MaximumSize = new Size(720, 0), Margin = new Padding(0, 10, 0, 0), Font = new Font("Segoe UI", 8.6F)
        };
        layout.Controls.Add(notes, 0, 2);
        layout.SetColumnSpan(notes, 2);

        var buttons = new BufferedTableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = Theme.Window, Padding = new Padding(0, 10, 0, 0) };
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
        var cancel = new RoundedButton
        {
            Text = AppStrings.T("Отмена", "Cancel"), Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0),
            FillColor = Theme.Card, HoverColor = Theme.CardHover, Font = new Font("Segoe UI", 9F), DialogResult = DialogResult.Cancel
        };
        var addable = items.Count(item => item.Status != MacroImportStatus.AlreadyPresent);
        var add = new RoundedButton
        {
            Text = addable == 0 ? AppStrings.T("Готово", "Done") : AppStrings.Format("Добавить ({0})", "Add ({0})", addable),
            Dock = DockStyle.Fill, Margin = Padding.Empty, FillColor = Theme.Accent, HoverColor = Theme.AccentHover,
            ForeColor = Theme.OnAccent, BorderColor = Theme.Accent, Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            DialogResult = DialogResult.OK
        };
        buttons.Controls.Add(cancel, 1, 0);
        buttons.Controls.Add(add, 2, 0);
        layout.Controls.Add(buttons, 0, 3);
        layout.SetColumnSpan(buttons, 2);
        AcceptButton = add;
        CancelButton = cancel;
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeInterop.ApplyWindowFrame(Handle, Theme.IsDark && !Theme.HighContrast);
        _list.ItemHeight = Math.Min(255, LogicalToDeviceUnits(44));
        if (Theme.IsDark && !Theme.HighContrast)
        {
            _ = SetWindowTheme(_preview.Handle, "DarkMode_Explorer", null);
            _ = SetWindowTheme(_list.Handle, "DarkMode_Explorer", null);
        }
    }

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr window, string? subApplication, string? idList);

    private void DrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _items.Count) return;
        var item = _items[e.Index];
        var selected = (e.State & DrawItemState.Selected) != 0;
        using (var back = new SolidBrush(selected ? Theme.AccentSoft : Theme.Card)) e.Graphics.FillRectangle(back, e.Bounds);
        var pad = LogicalToDeviceUnits(10);
        var half = e.Bounds.Height / 2;
        var nameBounds = new Rectangle(e.Bounds.X + pad, e.Bounds.Y + LogicalToDeviceUnits(3), e.Bounds.Width - pad * 2, half);
        var statusBounds = new Rectangle(nameBounds.X, e.Bounds.Y + half - LogicalToDeviceUnits(1), nameBounds.Width, half);
        const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        using var bold = new Font(_list.Font, FontStyle.Bold);
        TextRenderer.DrawText(e.Graphics, item.TargetName, bold, nameBounds, Theme.Text, flags);
        var (status, color) = item.Status switch
        {
            MacroImportStatus.AlreadyPresent => (AppStrings.T("уже есть — пропустим", "already added — skipped"), Theme.Muted),
            MacroImportStatus.Renamed => (AppStrings.Format("новый · было «{0}»", "new · was “{0}”", item.SourceName), Theme.Amber),
            _ when item.Errors.Count > 0 => (AppStrings.T("новый · есть ошибки", "new · has errors"), Theme.Red),
            _ => (AppStrings.T("новый", "new"), Theme.Green)
        };
        using var small = new Font(_list.Font.FontFamily, 8F);
        TextRenderer.DrawText(e.Graphics, status, small, statusBounds, color, flags);
    }

    private void ShowSelected()
    {
        if (_list.SelectedIndex < 0) return;
        var item = _items[_list.SelectedIndex];
        var header = item.Errors.Count > 0
            ? "# " + AppStrings.T("ОШИБКИ — макрос не запустится, пока их не исправить:", "ERRORS: the macro will not run until they are fixed:") +
              "\r\n" + string.Join("\r\n", item.Errors.Take(5).Select(error => "#   " + error)) + "\r\n\r\n"
            : string.Empty;
        _preview.Text = header + item.Script;
    }

    private static List<string> BuildWarnings(IReadOnlyList<MacroImportItem> items, Size? screen)
    {
        var warnings = MacroPackage.DescribeRisks(items.Select(item => item.Script)).ToList();
        if (items.Any(item => item.Errors.Count > 0))
            warnings.Add(AppStrings.T("в части макросов есть ошибки — их можно исправить в редакторе", "some macros contain errors you can fix in the editor"));
        if (items.Any(item => item.Status == MacroImportStatus.Renamed))
            warnings.Add(AppStrings.T("макросы с такими же именами уже есть — новые будут добавлены копией, ваши не изменятся",
                "macros with the same names already exist; the new ones are added as copies and yours stay unchanged"));
        var current = Screen.PrimaryScreen?.Bounds.Size;
        if (screen is { } source && current is { } target && source != target &&
            items.Any(item => MacroPackage.UsesScreenCoordinates(item.Script)))
        {
            warnings.Add(AppStrings.Format(
                "макрос записан на экране {0}×{1}, а у вас {2}×{3} — координаты кликов и пикселей могут не совпасть",
                "the macro was recorded on a {0}×{1} screen and yours is {2}×{3}: click and pixel positions may not match",
                source.Width, source.Height, target.Width, target.Height));
        }
        return warnings;
    }
}
