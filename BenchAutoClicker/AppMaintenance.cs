using System.Diagnostics;
using System.Drawing;
using System.Text;

namespace BenchAutoClicker;

/// <summary>Checks GitHub for a newer version, downloads it and asks the app to restart.</summary>
internal sealed class UpdateForm : Form
{
    private readonly Label _title;
    private readonly Label _status;
    private readonly TextBox _notes;
    private readonly ProgressBar _progress;
    private readonly RoundedButton _primary;
    private readonly RoundedButton _secondary;
    private readonly CancellationTokenSource _cancellation = new();
    private UpdateInfo? _update;
    private bool _busy;

    public bool RestartRequested { get; private set; }

    public UpdateForm()
    {
        SuspendLayout(); // Scaled as a whole at the end, not while it is still empty.
        Text = AppStrings.T("Обновление Bench Auto Clicker", "Bench Auto Clicker update");
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(560, 400);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        Icon = BrandAssets.LoadIcon();
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9F);

        var layout = new BufferedTableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 5, BackColor = Theme.Window };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        Controls.Add(layout);

        _title = new Label
        {
            Dock = DockStyle.Fill, Font = new Font("Segoe UI", 13F, FontStyle.Bold), ForeColor = Theme.Text,
            Text = AppStrings.T("Проверяю обновления…", "Checking for updates…"), AutoEllipsis = true
        };
        _status = new Label
        {
            Dock = DockStyle.Fill, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.8F),
            Text = AppStrings.Format("Установлена версия {0}", "Installed version {0}", AppUpdater.CurrentVersion)
        };
        _notes = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.None, BackColor = Theme.Card, ForeColor = Theme.Text, Visible = false
        };
        _notes.HandleCreated += (_, _) => Theme.ApplyScrollBars(_notes);
        _progress = new ProgressBar { Dock = DockStyle.Fill, Visible = false, Margin = new Padding(0, 6, 0, 6) };
        var buttons = new BufferedTableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = Theme.Window, Padding = new Padding(0, 12, 0, 0) };
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
        _secondary = new RoundedButton
        {
            Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0), FillColor = Theme.Card, HoverColor = Theme.CardHover,
            Font = new Font("Segoe UI", 9F), Text = AppStrings.T("Закрыть", "Close")
        };
        _primary = new RoundedButton
        {
            Dock = DockStyle.Fill, Margin = Padding.Empty, FillColor = Theme.Accent, HoverColor = Theme.AccentHover,
            ForeColor = Theme.OnAccent, BorderColor = Theme.Accent, Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Text = AppStrings.T("Обновить", "Update"), Visible = false
        };
        _secondary.Click += (_, _) => Close();
        _primary.Click += async (_, _) => await InstallAsync();
        buttons.Controls.Add(_secondary, 1, 0);
        buttons.Controls.Add(_primary, 2, 0);

        layout.Controls.Add(_title, 0, 0);
        layout.Controls.Add(_status, 0, 1);
        layout.Controls.Add(_notes, 0, 2);
        layout.Controls.Add(_progress, 0, 3);
        layout.Controls.Add(buttons, 0, 4);
        CancelButton = _secondary;
        ResumeLayout(true);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeInterop.ApplyWindowFrame(Handle, Theme.IsDark && !Theme.HighContrast);
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        await CheckAsync();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _cancellation.Cancel();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _cancellation.Dispose();
        base.Dispose(disposing);
    }

    private async Task CheckAsync()
    {
        try
        {
            _update = await AppUpdater.CheckAsync(_cancellation.Token);
            if (IsDisposed) return;
            if (_update is null)
            {
                _title.Text = AppStrings.T("У вас последняя версия", "You have the latest version");
                _status.Text = AppStrings.Format("Bench Auto Clicker {0} — обновлений нет.", "Bench Auto Clicker {0} is up to date.", AppUpdater.CurrentVersion);
                return;
            }
            _title.Text = AppStrings.Format("Доступна версия {0}", "Version {0} is available", _update.Version);
            _status.Text = AppStrings.Format(
                "Сейчас установлена {0}. Настройки, макросы и автозапуск сохранятся. Приложение перезапустится.",
                "You have {0}. Settings, macros and launch at sign-in are kept. The app restarts.", AppUpdater.CurrentVersion);
            _notes.Text = string.IsNullOrWhiteSpace(_update.Notes)
                ? AppStrings.T("Описание изменений не указано.", "No release notes.")
                : _update.Notes.Replace("\r\n", "\n").Replace("\n", "\r\n");
            _notes.Visible = true;
            _primary.Visible = true;
            _secondary.Text = AppStrings.T("Позже", "Later");
            AcceptButton = _primary;
        }
        catch (OperationCanceledException) when (_cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or InvalidOperationException or System.Text.Json.JsonException)
        {
            if (IsDisposed) return;
            _title.Text = AppStrings.T("Не удалось проверить обновления", "Could not check for updates");
            _status.Text = Explain(exception);
            _status.ForeColor = Theme.Amber;
            ShowReleasesButton();
        }
    }

    private async Task InstallAsync()
    {
        if (_update is null || _busy) return;
        _busy = true;
        _primary.Enabled = false;
        _progress.Visible = true;
        _title.Text = AppStrings.Format("Загружаю версию {0}…", "Downloading version {0}…", _update.Version);
        try
        {
            var path = await AppUpdater.DownloadAsync(_update,
                new Progress<double>(value => _progress.Value = (int)Math.Round(value * 100)), _cancellation.Token);
            _title.Text = AppStrings.T("Устанавливаю…", "Installing…");
            AppUpdater.ApplyAndRestart(path);
            RestartRequested = true;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (OperationCanceledException) when (_cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or InvalidOperationException or IOException or
                                              UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            if (IsDisposed) return;
            _busy = false;
            _primary.Enabled = true;
            _progress.Visible = false;
            _title.Text = AppStrings.T("Обновление не установлено", "The update was not installed");
            _status.Text = Explain(exception);
            _status.ForeColor = Theme.Amber;
            ShowReleasesButton();
        }
    }

    /// <summary>A lost connection and an answer that never came (a timeout) have technical messages of their own.</summary>
    private static string Explain(Exception exception) =>
        exception is HttpRequestException or HttpIOException or OperationCanceledException
            ? AppStrings.T("Нет связи с GitHub. Проверьте интернет и попробуйте ещё раз.", "GitHub is unreachable. Check your connection and try again.")
            : exception.Message;

    private void ShowReleasesButton()
    {
        _primary.Visible = true;
        _primary.Enabled = true;
        _primary.Text = AppStrings.T("Открыть страницу", "Open releases");
        _primary.Click -= ReleasesClicked;
        _primary.Click += ReleasesClicked;
        _update = null;
    }

    private void ReleasesClicked(object? sender, EventArgs e) => AppUpdater.OpenReleasesPage();
}

/// <summary>Removes the app from this PC: startup task, data (optionally) and the executable itself.</summary>
internal static class AppUninstaller
{
    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BenchAutoClicker");

    private static readonly string[] ShippedFiles = ["BenchAutoClicker.pdb", "LICENSE.txt", "README.md"];

    /// <summary>Unregisters startup now and schedules file removal for after this process exits.</summary>
    public static void Run(bool deleteData)
    {
        var errors = new List<string>();
        try
        {
            WindowsStartup.SetEnabled(false);
        }
        catch (InvalidOperationException exception)
        {
            errors.Add(exception.Message);
        }

        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Process path is unavailable.");
        var script = BuildScript(Environment.ProcessId, executable, deleteData ? DataDirectory : null);
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -EncodedCommand {encoded}")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath()
        });
        StartupLog.Write(errors.Count == 0 ? "Uninstall scheduled" : "Uninstall scheduled with warnings: " + string.Join("; ", errors));
    }

    /// <summary>PowerShell that waits for <paramref name="processId"/> to exit, then removes the app's files.</summary>
    internal static string BuildScript(int processId, string executable, string? dataDirectory)
    {
        var folder = Path.GetDirectoryName(executable)!;
        var files = new List<string> { executable, executable + ".old" };
        foreach (var name in ShippedFiles)
        {
            var path = Path.Combine(folder, name);
            // Remove companion files only when they are ours, never a same-named file of the user.
            if (name.EndsWith(".pdb", StringComparison.Ordinal) || IsOurs(path)) files.Add(path);
        }

        var script = new StringBuilder();
        script.Append($"Wait-Process -Id {processId} -Timeout 30 -ErrorAction SilentlyContinue;");
        script.Append("Start-Sleep -Milliseconds 500;");
        foreach (var file in files) script.Append($"Remove-Item -LiteralPath {Quote(file)} -Force -ErrorAction SilentlyContinue;");
        // The app folder is removed only when nothing else is left in it.
        script.Append($"if ((Test-Path -LiteralPath {Quote(folder)}) -and -not (Get-ChildItem -LiteralPath {Quote(folder)} -Force)) {{ Remove-Item -LiteralPath {Quote(folder)} -Force -ErrorAction SilentlyContinue }};");
        if (dataDirectory is not null)
            script.Append($"Remove-Item -LiteralPath {Quote(dataDirectory)} -Recurse -Force -ErrorAction SilentlyContinue;");
        return script.ToString();
    }

    private static bool IsOurs(string path)
    {
        try
        {
            return File.Exists(path) && new FileInfo(path).Length < 2_000_000 &&
                   File.ReadAllText(path).Contains("Bench Auto Clicker", StringComparison.Ordinal);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string Quote(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
}

/// <summary>Confirms uninstalling and offers to keep a copy of the macros first.</summary>
internal sealed class UninstallForm : Form
{
    private readonly CheckBox _deleteData;
    private readonly MacroLibrary _library;

    public bool DeleteData => _deleteData.Checked;

    public UninstallForm(MacroLibrary library)
    {
        _library = library;
        SuspendLayout(); // Scaled as a whole at the end, not while it is still empty.
        Text = AppStrings.T("Удаление Bench Auto Clicker", "Uninstall Bench Auto Clicker");
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(540, 330);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        Icon = BrandAssets.LoadIcon();
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9F);

        var macroCount = library.List().Count;
        var layout = new BufferedTableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 6, BackColor = Theme.Window };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        Controls.Add(layout);

        layout.Controls.Add(new Label
        {
            Dock = DockStyle.Fill, Font = new Font("Segoe UI", 12F, FontStyle.Bold), ForeColor = Theme.Text, AutoEllipsis = true,
            Text = AppStrings.T("Удалить приложение с компьютера?", "Remove the app from this PC?")
        }, 0, 0);
        layout.Controls.Add(new Label
        {
            Dock = DockStyle.Fill, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 9F),
            Text = AppStrings.T(
                "Приложение закроется, отключит автозапуск и удалит свой файл. Это действие нельзя отменить.",
                "The app closes, turns off launch at sign-in and deletes its file. This cannot be undone.")
        }, 0, 1);
        var path = Environment.ProcessPath ?? string.Empty;
        var pathLabel = new Label
        {
            Dock = DockStyle.Fill, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.5F), AutoEllipsis = true,
            Text = path, UseMnemonic = false
        };
        new ToolTip().SetToolTip(pathLabel, path);
        layout.Controls.Add(pathLabel, 0, 2);
        _deleteData = new CheckBox
        {
            Dock = DockStyle.Fill, Checked = true, ForeColor = Theme.Text, BackColor = Theme.Window,
            Text = AppStrings.Format("Удалить также настройки и макросы ({0} шт.)", "Also delete settings and macros ({0})", macroCount)
        };
        layout.Controls.Add(_deleteData, 0, 3);
        var export = new RoundedButton
        {
            Dock = DockStyle.Left, Width = 260, FillColor = Theme.Input, HoverColor = Theme.CardHover,
            Font = new Font("Segoe UI", 8.8F), Text = AppStrings.T("Сохранить копию макросов…", "Save a copy of macros…"),
            Enabled = macroCount > 0, Margin = new Padding(0, 4, 0, 4)
        };
        export.Click += (_, _) => ExportMacros();
        layout.Controls.Add(export, 0, 4);

        var buttons = new BufferedTableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = Theme.Window, Padding = new Padding(0, 12, 0, 0) };
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        var cancel = new RoundedButton
        {
            Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0), FillColor = Theme.Card, HoverColor = Theme.CardHover,
            Font = new Font("Segoe UI", 9F), Text = AppStrings.T("Отмена", "Cancel"), DialogResult = DialogResult.Cancel
        };
        var remove = new RoundedButton
        {
            Dock = DockStyle.Fill, Margin = Padding.Empty, FillColor = Theme.Red, HoverColor = Theme.Red,
            BorderColor = Theme.Red, ForeColor = Theme.ContrastText(Theme.Red), Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Text = AppStrings.T("Удалить", "Uninstall"), DialogResult = DialogResult.OK
        };
        buttons.Controls.Add(cancel, 1, 0);
        buttons.Controls.Add(remove, 2, 0);
        layout.Controls.Add(buttons, 0, 5);
        CancelButton = cancel;
        AcceptButton = cancel; // Enter must not uninstall by accident.
        ResumeLayout(true);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeInterop.ApplyWindowFrame(Handle, Theme.IsDark && !Theme.HighContrast);
    }

    private void ExportMacros()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = AppStrings.T("Куда сохранить макросы?", "Where should the macros be saved?"),
            UseDescriptionForTitle = true,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var target = Path.Combine(dialog.SelectedPath, "Bench macros");
        try
        {
            Directory.CreateDirectory(target);
            var count = 0;
            foreach (var name in _library.List())
            {
                if (_library.Load(name) is not { } script) continue;
                File.WriteAllText(Path.Combine(target, name + MacroLibrary.Extension), script, new UTF8Encoding(false));
                count++;
            }
            MessageBox.Show(this, AppStrings.Format("Сохранено макросов: {0}\n{1}", "Saved {0} macro(s) to\n{1}", count, target),
                Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, exception.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
