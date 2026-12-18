using System.Reflection;
using System.Text.Json;
using BenchAutoClicker;

internal static class MaintenanceChecks
{
    public static void Run(string folder, List<string> report, Action<Control> checkLayout)
    {
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
            report.Add("PASS " + name);
        }

        Check(AppUpdater.TryParseVersion("v2.4.1", out var version) && version == new Version(2, 4, 1) &&
              AppUpdater.TryParseVersion("2.3.0-macros+abc", out version) && version == new Version(2, 3, 0) &&
              !AppUpdater.TryParseVersion("latest", out _), "Release tags parse into versions");

        using var release = JsonDocument.Parse("""
            {"tag_name":"v9.1.0","draft":false,"body":"Notes","html_url":"https://example.invalid/r",
             "assets":[{"name":"source.zip","browser_download_url":"https://example.invalid/s.zip","size":5},
                       {"name":"other.exe","browser_download_url":"https://example.invalid/o.exe","size":6},
                       {"name":"BenchAutoClicker.exe","browser_download_url":"https://example.invalid/b.exe","size":7}]}
            """);
        var info = AppUpdater.ParseRelease(release.RootElement);
        Check(info is { AssetUrl: "https://example.invalid/b.exe", AssetSize: 7, Notes: "Notes" } && info.Version == new Version(9, 1, 0),
            "Update picks the Bench Auto Clicker executable from a release");

        using var draft = JsonDocument.Parse("""{"tag_name":"v9.0.0","draft":true,"assets":[{"name":"BenchAutoClicker.exe","browser_download_url":"x","size":1}]}""");
        using var noExe = JsonDocument.Parse("""{"tag_name":"v9.0.0","assets":[{"name":"a.zip","browser_download_url":"x","size":1}]}""");
        Check(AppUpdater.ParseRelease(draft.RootElement) is null && AppUpdater.ParseRelease(noExe.RootElement) is null,
            "Drafts and releases without an executable are not offered");
        Check(AppUpdater.CurrentVersion == new Version(2, 5, 0), $"Current version is {AppUpdater.CurrentVersion}");

        using var preferences = new PreferencesForm(new AppPreferences("system", false, false));
        preferences.Show();
        Application.DoEvents();
        checkLayout(preferences);
        using (var bitmap = new Bitmap(preferences.Width, preferences.Height))
        {
            preferences.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
            bitmap.Save(Path.Combine(folder, "preferences.png"));
        }
        preferences.Close();
        Check(true, "Settings show version, update and uninstall actions inside the window");

        UninstallScript(Check);

        var plan = MacroPackage.PlanImport([
            new MacroPackageEntry("Фарм ресурсов", "repeat forever\r\n    key Win+R\r\n    click 640 360\r\n    call \"Помощник\"\r\nend"),
            new MacroPackageEntry("Помощник", "type \"hello\"\r\nwait 200")
        ], name => name == "Помощник" ? "key B" : null);
        Shot(new MacroImportForm(plan, new Size(1, 1)), "macro-import.png");
        var temp = Path.Combine(Path.GetTempPath(), "bench-uninstall-check");
        Shot(new UninstallForm(new MacroLibrary(temp)), "uninstall.png");
        Check(true, "Import preview and uninstall dialogs lay out");

        void Shot(Form form, string file)
        {
            using (form)
            {
                form.Show();
                Application.DoEvents();
                checkLayout(form);
                using var bitmap = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                bitmap.Save(Path.Combine(folder, file));
                form.Close();
            }
        }
    }

    private static void UninstallScript(Action<bool, string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "bench-uninstall-" + Guid.NewGuid().ToString("N"));
        var app = Path.Combine(root, "App's folder");
        var keep = Path.Combine(root, "Shared");
        var data = Path.Combine(root, "Data");
        try
        {
            Directory.CreateDirectory(app);
            Directory.CreateDirectory(keep);
            Directory.CreateDirectory(Path.Combine(data, "Macros"));
            var exe = Path.Combine(app, "BenchAutoClicker.exe");
            File.WriteAllText(exe, "x");
            File.WriteAllText(exe + ".old", "x");
            File.WriteAllText(Path.Combine(app, "README.md"), "# Bench Auto Clicker");
            File.WriteAllText(Path.Combine(app, "LICENSE.txt"), "MIT");
            File.WriteAllText(Path.Combine(data, "Macros", "a.bmacro"), "key A");
            var sharedExe = Path.Combine(keep, "BenchAutoClicker.exe");
            File.WriteAllText(sharedExe, "x");
            File.WriteAllText(Path.Combine(keep, "notes.txt"), "user file");

            Run(AppUninstaller.BuildScript(999_999, exe, data));
            Run(AppUninstaller.BuildScript(999_999, sharedExe, null));
            check(File.Exists(Path.Combine(app, "LICENSE.txt")) && !File.Exists(exe) && !File.Exists(exe + ".old") &&
                  !File.Exists(Path.Combine(app, "README.md")) && !Directory.Exists(data),
                "Uninstall removes the app and its data but keeps unrelated files");
            File.Delete(Path.Combine(app, "LICENSE.txt"));
            Run(AppUninstaller.BuildScript(999_999, exe, null));
            check(!Directory.Exists(app) && !File.Exists(sharedExe) && File.Exists(Path.Combine(keep, "notes.txt")),
                "Uninstall removes an emptied folder and leaves a folder with user files");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        static void Run(string script)
        {
            var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe",
                $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}") { UseShellExecute = false, CreateNoWindow = true })!;
            if (!process.WaitForExit(30_000)) throw new TimeoutException("Uninstall script hung.");
        }
    }

    /// <summary>The settings buttons must lead to the update and uninstall windows (closing settings first).</summary>
    public static async Task RunFlowAsync(MainForm main, List<string> report)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var persist = typeof(MainForm).GetField("_persistSettings", flags)!;
        var originalPersist = persist.GetValue(main);
        var originalFeed = Environment.GetEnvironmentVariable("BENCHAUTOCLICKER_UPDATE_FEED");
        // A closed loopback port: the check fails fast and never reaches GitHub.
        Environment.SetEnvironmentVariable("BENCHAUTOCLICKER_UPDATE_FEED", "http://127.0.0.1:9/latest.json");
        try
        {
            persist.SetValue(main, true); // Uninstall is offered only for a real, persisted installation.
            foreach (var (action, expected) in new[] { ("CheckUpdates", typeof(UpdateForm)), ("Uninstall", typeof(UninstallForm)) })
            {
                Form? seen = null;
                // Queued: the settings dialog is modal, so a direct call would not return until it closes.
                main.BeginInvoke(() => typeof(MainForm).GetMethod("ShowApplicationPreferences", flags)!.Invoke(main, null));
                var deadline = DateTime.UtcNow.AddSeconds(10);
                var requested = false;
                while (DateTime.UtcNow < deadline && seen is null)
                {
                    await Task.Delay(50);
                    var preferences = Application.OpenForms.OfType<PreferencesForm>().FirstOrDefault();
                    if (preferences is not null && !requested)
                    {
                        var value = Enum.Parse(typeof(PreferencesAction), action);
                        typeof(PreferencesForm).GetMethod("RequestAction", flags)!.Invoke(preferences, [value]);
                        requested = true;
                    }
                    seen = Application.OpenForms.Cast<Form>().FirstOrDefault(form => form.GetType() == expected);
                }
                if (seen is null) throw new InvalidOperationException($"Settings → {action} did not open {expected.Name}");
                var hotkeysPaused = (bool)typeof(MainForm).GetField("_preferencesOpen", flags)!.GetValue(main)!;
                seen.DialogResult = DialogResult.Cancel;
                seen.Close();
                await Task.Delay(200);
                if (!hotkeysPaused) throw new InvalidOperationException($"{expected.Name} must pause clicking shortcuts while open");
                if (Application.OpenForms.Cast<Form>().Any(form => form.GetType() == expected))
                    throw new InvalidOperationException($"{expected.Name} did not close");
                report.Add($"PASS Settings → {action} opens {expected.Name} with shortcuts paused");
            }
            if ((bool)typeof(MainForm).GetField("_preferencesOpen", flags)!.GetValue(main)!)
                throw new InvalidOperationException("Shortcuts stayed paused after the maintenance dialogs closed");
        }
        finally
        {
            persist.SetValue(main, originalPersist);
            Environment.SetEnvironmentVariable("BENCHAUTOCLICKER_UPDATE_FEED", originalFeed);
        }
    }
}
