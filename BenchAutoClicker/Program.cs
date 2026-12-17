namespace BenchAutoClicker;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        var launchedAtLogin = args.Contains("--startup", StringComparer.OrdinalIgnoreCase);
        var repairStartup = args.Length == 1 && args[0].Equals("--repair-startup", StringComparison.OrdinalIgnoreCase);
        AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) =>
            StartupLog.Write("Unhandled exception: " + eventArgs.ExceptionObject);
        try
        {
            if (repairStartup)
            {
                WindowsStartup.SetEnabled(true);
                StartupLog.Write("Startup task registered and verified");
                return 0;
            }
            // After an update the previous version is still closing; wait so it does not look like a second instance.
            var updated = AppUpdater.WasUpdated(args);
            if (updated) AppUpdater.FinishUpdate(args);
            using var singleInstance = new Mutex(true, @"Local\BenchAutoClicker.SingleInstance", out var isFirstInstance);
            if (!isFirstInstance)
            {
                if (!launchedAtLogin)
                {
                    AppActivation.TryActivate();
                }
                return 0;
            }

            StartupLog.Write($"Starting version {typeof(Program).Assembly.GetName().Version}, startup={launchedAtLogin}");
            ApplicationConfiguration.Initialize();
            Theme.RefreshFromWindows();
            using var mainWindow = new MainForm();
            mainWindow.ConfigureShell(launchedAtLogin);
            using var activation = new AppActivation(mainWindow, mainWindow.ShowMainSettings);
            StartupLog.Write("Application initialized");
            mainWindow.BeginInvoke((Action)(() => StartupLog.Write("Message loop active")));
            if (updated)
            {
                mainWindow.BeginInvoke((Action)mainWindow.ShowUpdatedNotice);
            }
            Application.Run(mainWindow);
            StartupLog.Write("Application exited normally");
            return 0;
        }
        catch (Exception error)
        {
            StartupLog.Write("Startup failed: " + error);
            if (!launchedAtLogin && !repairStartup)
            {
                MessageBox.Show(error.Message, "Bench Auto Clicker", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            return 1;
        }
    }
}
