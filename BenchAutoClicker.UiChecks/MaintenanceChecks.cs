using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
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
                       {"name":"other.exe","browser_download_url":"https://example.invalid/o.exe","size":6,"digest":"sha256:00"},
                       {"name":"BenchAutoClicker.exe","browser_download_url":"https://example.invalid/b.exe","size":7,
                        "digest":"sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789ABCDEF"}]}
            """);
        var info = AppUpdater.ParseRelease(release.RootElement);
        Check(info is { AssetUrl: "https://example.invalid/b.exe", AssetSize: 7, Notes: "Notes" } && info.Version == new Version(9, 1, 0),
            "Update picks the Bench Auto Clicker executable from a release");
        Check(info!.Sha256 == "0123456789abcdef0123456789abcdef0123456789abcdef0123456789ABCDEF", "Update reads the checksum of that file");
        foreach (var digest in new[] { "", ",\"digest\":null", ",\"digest\":\"\"", ",\"digest\":\"sha256:12\"", ",\"digest\":\"md5:" + new string('0', 64) + "\"", ",\"digest\":\"sha256:" + new string('g', 64) + "\"" })
        {
            using var other = JsonDocument.Parse("{\"tag_name\":\"v9.1.0\",\"assets\":[{\"name\":\"BenchAutoClicker.exe\",\"browser_download_url\":\"x\",\"size\":1" + digest + "}]}");
            Check(AppUpdater.ParseRelease(other.RootElement) is { Sha256: "" }, "Anything but a SHA-256 checksum counts as none: " + digest);
        }

        using var draft = JsonDocument.Parse("""{"tag_name":"v9.0.0","draft":true,"assets":[{"name":"BenchAutoClicker.exe","browser_download_url":"x","size":1}]}""");
        using var noExe = JsonDocument.Parse("""{"tag_name":"v9.0.0","assets":[{"name":"a.zip","browser_download_url":"x","size":1}]}""");
        Check(AppUpdater.ParseRelease(draft.RootElement) is null && AppUpdater.ParseRelease(noExe.RootElement) is null,
            "Drafts and releases without an executable are not offered");
        Check(AppUpdater.CurrentVersion == new Version(2, 7, 0), $"Current version is {AppUpdater.CurrentVersion}");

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

        var library = Enumerable.Range(1, 20).Select(index => ($"Macro {index}", index % 3 == 0 ? $"Ctrl+Alt+{index % 10}" : string.Empty))
            .Append(("A macro with a rather long name to show", "Ctrl+Alt+Shift+F18")).ToArray();
        foreach (var count in new[] { 3, library.Length })
        {
            using var withMacros = new PreferencesForm(new AppPreferences("system", false, false, null, ["Macro 2"]), null, library[^count..]);
            withMacros.Show();
            foreach (var screen in Screen.AllScreens)
            {
                withMacros.Location = screen.WorkingArea.Location;
                Application.DoEvents();
                withMacros.Location = screen.WorkingArea.Location; // The first move may change the DPI and the size.
                Application.DoEvents();
                // The list scrolls when it is long; everything around it must stay inside the window.
                var rows = Descendants(withMacros).OfType<Panel>().Single(panel => panel.AutoScroll);
                Check(rows.VerticalScroll.Visible == (count > 12) && !rows.HorizontalScroll.Visible && screen.WorkingArea.Contains(withMacros.Bounds),
                    $"Settings with {count} macros fit a monitor at {withMacros.DeviceDpi} DPI: {withMacros.Bounds} inside {screen.WorkingArea}");
                Check(withMacros.Height * 96 / withMacros.DeviceDpi <= 672, $"Settings fit a 1080p screen at 150%: {withMacros.Size} at {withMacros.DeviceDpi} DPI");
                if (count <= 12) checkLayout(withMacros);
                Check(rows.Controls.Cast<Control>().All(row => row.Controls.OfType<Label>().Single() is var key &&
                    TextRenderer.MeasureText(key.Text, key.Font).Width <= key.Width + 1),
                    $"Every macro shortcut is shown in full at {withMacros.DeviceDpi} DPI");
                using var bitmap = new Bitmap(withMacros.Width, withMacros.Height);
                withMacros.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                bitmap.Save(Path.Combine(folder, $"preferences-macros-{count}-dpi{withMacros.DeviceDpi}.png"));
            }
            withMacros.Close();
        }

        var longName = string.Join(' ', Enumerable.Repeat("long", 12)); // Names have up to 60 characters.
        foreach (var language in new[] { "en", "ru" })
        {
            AppStrings.SetLanguage(language);
            var problem = (string)typeof(MainForm).GetMethod("SharedMacroKey", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, [new HotkeyGesture(HotkeyGesture.Control | HotkeyGesture.Alt | HotkeyGesture.Shift, Keys.F18), longName, longName])!;
            using var refused = new PreferencesForm(new AppPreferences(language, false, false), _ => problem, library[..3]);
            refused.Show();
            typeof(PreferencesForm).GetMethod("Apply", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(refused, null);
            Application.DoEvents();
            var error = Descendants(refused).OfType<Label>().Single(label => label.Text == problem);
            var needed = TextRenderer.MeasureText(problem, error.Font, new Size(error.Width, 0), TextFormatFlags.WordBreak);
            Check(refused.DialogResult == DialogResult.None && error.Visible && needed.Height <= error.Height,
                $"The longest error fits its line in {language}: {needed} in {error.Size}");
            checkLayout(refused);
            using var bitmap = new Bitmap(refused.Width, refused.Height);
            refused.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
            bitmap.Save(Path.Combine(folder, $"preferences-error-{language}.png"));
            refused.Close();
        }
        AppStrings.SetLanguage("system");

        UninstallScript(Check);

        var plan = MacroPackage.PlanImport([
            new MacroPackageEntry("Фарм ресурсов", "repeat forever\r\n    key Win+R\r\n    click 640 360\r\n    call \"Помощник\"\r\nend"),
            new MacroPackageEntry("Помощник", "type \"hello\"\r\nwait 200")
        ], name => name == "Помощник" ? "key B" : null);
        Shot(new MacroImportForm(plan, new Size(1, 1)), "macro-import.png", 760);
        var temp = Path.Combine(Path.GetTempPath(), "bench-uninstall-check");
        Shot(new UninstallForm(new MacroLibrary(temp)), "uninstall.png", 540);
        Check(true, "Import preview and uninstall dialogs lay out");

        void Shot(Form form, string file, int width)
        {
            using (form)
            {
                form.Show();
                Application.DoEvents();
                checkLayout(form);
                Check(Math.Abs(form.ClientSize.Width * 96 / form.DeviceDpi - width) <= 2, $"{form.Text} grows with the screen scale: {form.ClientSize} at {form.DeviceDpi} DPI");
                using var bitmap = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                bitmap.Save(Path.Combine(folder, file));
                form.Close();
            }
        }
    }

    private static IEnumerable<Control> Descendants(Control root) =>
        root.Controls.Cast<Control>().SelectMany(child => Descendants(child).Prepend(child));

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
    /// <summary>Downloads from a small server on this computer; nothing goes to the internet.</summary>
    public static async Task RunUpdateAsync(string folder, List<string> report)
    {
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
            report.Add("PASS " + name);
        }

        var files = new Dictionary<string, byte[]>();
        var requests = 0;
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var address = $"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/";
        _ = Task.Run(async () =>
        {
            while (true)
            {
                using var client = await server.AcceptTcpClientAsync(); // Ends with an exception when the server is disposed.
                Interlocked.Increment(ref requests);
                await using var stream = client.GetStream();
                using var reader = new StreamReader(stream);
                var file = files[(await reader.ReadLineAsync())!.Split(' ')[1].TrimStart('/')];
                while (await reader.ReadLineAsync() is { Length: > 0 }) { }
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {file.Length}\r\nConnection: close\r\n\r\n"));
                await stream.WriteAsync(file);
            }
        });

        var originalFeed = Environment.GetEnvironmentVariable("BENCHAUTOCLICKER_UPDATE_FEED");
        var version = new Version(0, 0, 1); // Older than any real one: a download of the user can never have this name.
        var updates = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BenchAutoClicker", "Updates");
        var target = Path.Combine(updates, $"BenchAutoClicker-{version}.exe");
        try
        {
            AppStrings.SetLanguage("en");
            var program = await File.ReadAllBytesAsync(typeof(MainForm).Assembly.Location); // A real product name and version.
            files["app.exe"] = program;
            UpdateInfo Update(string sum) => new(version, "v0.0.1", address + "app.exe", files["app.exe"].Length, string.Empty, string.Empty, sum);
            static string Sum(byte[] file) => Convert.ToHexString(SHA256.HashData(file));
            async Task<string> RefusalAsync(UpdateInfo update)
            {
                try
                {
                    await AppUpdater.DownloadAsync(update, new Progress<double>(), CancellationToken.None);
                    return string.Empty;
                }
                catch (InvalidOperationException exception)
                {
                    return exception.Message;
                }
            }

            var path = await AppUpdater.DownloadAsync(Update(Sum(program).ToLowerInvariant()), new Progress<double>(), CancellationToken.None);
            Check(path == target && (await File.ReadAllBytesAsync(path)).SequenceEqual(program), "An update with the right checksum is accepted");
            File.Delete(path);

            files["app.exe"] = [.. program[..^1], (byte)(program[^1] ^ 1)];
            Check((await RefusalAsync(Update(Sum(program)))).Contains("checksum", StringComparison.Ordinal),
                "A file of the same size, name and version with one different bit is refused");
            files["app.exe"] = Encoding.ASCII.GetBytes("not a program");
            Check((await RefusalAsync(Update(Sum(files["app.exe"])))).Contains("not a program", StringComparison.Ordinal), "The other checks still apply");
            Check(!File.Exists(target) && !File.Exists(target + ".part"), "Nothing of a refused update stays on the disk");
            var before = requests;
            Check((await RefusalAsync(Update(string.Empty))).Contains("checksum", StringComparison.Ordinal) && requests == before,
                "Without a checksum the file is not even downloaded");

            Environment.SetEnvironmentVariable("BENCHAUTOCLICKER_UPDATE_FEED", address + "latest");
            foreach (var language in new[] { "en", "ru" })
            {
                AppStrings.SetLanguage(language);
                foreach (var digest in new[] { "", ",\"digest\":\"sha256:" + new string('0', 64) + "\"" })
                {
                    files["latest"] = Encoding.UTF8.GetBytes("{\"tag_name\":\"v99.0.0\",\"body\":\"Notes\",\"assets\":[{\"name\":\"BenchAutoClicker.exe\",\"browser_download_url\":\"" +
                        address + "app.exe\",\"size\":" + files["app.exe"].Length + digest + "}]}");
                    using var form = new UpdateForm();
                    object Field(string name) => typeof(UpdateForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
                    var primary = (RoundedButton)Field("_primary");
                    var status = (Label)Field("_status");
                    form.Show();
                    for (var wait = 0; wait < 250 && !primary.Visible; wait++) await Task.Delay(20);
                    Check(primary.Visible && ((Label)Field("_title")).Text.Contains("99.0.0", StringComparison.Ordinal), "The window offers the new version");
                    await (Task)typeof(UpdateForm).GetMethod("InstallAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, null)!;
                    Application.DoEvents();
                    using var bitmap = new Bitmap(form.Width, form.Height);
                    form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                    bitmap.Save(Path.Combine(folder, $"update-refused-{(digest.Length == 0 ? "no" : "wrong")}-sum-{language}.png"));
                    using var graphics = status.CreateGraphics();
                    var needed = TextRenderer.MeasureText(graphics, status.Text, status.Font, new Size(status.Width, 0), TextFormatFlags.WordBreak);
                    Check(Math.Abs(form.ClientSize.Width * 96 / form.DeviceDpi - 560) <= 2, $"The update window grows with the screen scale: {form.ClientSize} at {form.DeviceDpi} DPI");
                    Check(!form.RestartRequested && status.Text.Contains(AppStrings.T("онтрольн", "checksum"), StringComparison.Ordinal) && needed.Height <= status.Height,
                        $"The window explains why the update was not installed: {status.Text} ({needed} in {status.Size} at {form.DeviceDpi} DPI, font {status.Font.Height})");
                    form.Close();
                }
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("BENCHAUTOCLICKER_UPDATE_FEED", originalFeed);
            AppStrings.SetLanguage("system");
            if (File.Exists(target)) File.Delete(target);
            if (Directory.Exists(updates) && !Directory.EnumerateFileSystemEntries(updates).Any()) Directory.Delete(updates);
        }
    }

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
