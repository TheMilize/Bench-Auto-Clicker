using BenchAutoClicker;
using System.Reflection;

internal static class PerformanceChecks
{
    public static async Task RunAsync(MainForm main, List<string> report)
    {
        var timer = (System.Windows.Forms.Timer)Field("_displayTimer");
        var engine = (ClickEngine)Field("_engine");
        var delay = (NumberBox)Field("_startDelay");
        var limit = (NumberBox)Field("_maxClicks");
        var duration = (NumberBox)Field("_maxDuration");
        var interval = (NumberBox)Field("_speedIntervalMs");
        var target = (SelectBox)Field("_targetMode");
        var originalMode = (ClickMode)Field("_selectedMode");
        var originalDelay = delay.Value;
        var originalLimit = limit.Value;
        var originalDuration = duration.Value;
        var originalInterval = interval.Value;
        var originalTarget = target.SelectedIndex;
        var originalLanguage = AppStrings.Language;
        try
        {
            Check(!timer.Enabled, "The stopped clicker has no periodic display timer");
            Call("SelectMode", ClickMode.Speed);
            interval.Value = 200;
            interval.FocusEditor();
            var editor = interval.Controls.OfType<TextBox>().Single();
            editor.Text = "1";
            var saveTimer = (System.Windows.Forms.Timer)Field("_saveTimer");
            typeof(System.Windows.Forms.Timer).GetMethod("OnTick", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(saveTimer, [EventArgs.Empty]);
            Check(editor.Text == "1" && interval.Value == 200,
                "Debounced autosave preserves an unfinished numeric edit");
            Call("SavePreferences", true);
            Check(interval.Value == 20 && editor.Text == "20",
                "An explicit save still commits and validates numeric input");

            delay.Value = 0;
            limit.Value = 0;
            duration.Value = 0;
            target.SelectedIndex = (int)TargetMode.Cursor;
            await TaskCall("ToggleRunningAsync");
            Check(engine.IsRunning && timer.Enabled && timer.Interval == 100,
                "A visible fake-input session updates its display every 100 ms");
            main.Hide();
            Check(timer.Enabled && timer.Interval == 500,
                "A hidden active session reduces display updates to every 500 ms");
            main.ShowMainSettings();
            Check(timer.Enabled && timer.Interval == 100,
                "Restoring the main window restores its normal display frequency");
            await TaskCall("ToggleRunningAsync");
            Check(!timer.Enabled && !engine.IsRunning,
                "Stopping a session stops its display timer");
            Check(Snapshot().StatusText == ((Label)Field("_nextEventLabel")).Text && !Snapshot().IsBusy,
                "The tray snapshot immediately contains the final stopped status");

            delay.Value = 1;
            var starting = TaskCall("ToggleRunningAsync");
            try
            {
                Check(Snapshot().IsCountingDown && !timer.Enabled &&
                    Snapshot().StatusText == ((Label)Field("_nextEventLabel")).Text,
                    "Countdown updates the tray after its label without a polling timer");
            }
            finally
            {
                await TaskCall("ToggleRunningAsync");
                await starting;
            }
            Check(!timer.Enabled && !Snapshot().IsBusy &&
                Snapshot().StatusText == ((Label)Field("_nextEventLabel")).Text,
                "Countdown cancellation immediately publishes its final tray status");

            using var popup = new TrayMenuForm(() => { }, _ => { }, () => { }, () => { });
            popup.Show(main);
            Application.DoEvents();
            var modeButtons = (RoundedButton[])typeof(TrayMenuForm)
                .GetField("_modes", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(popup)!;
            var invalidations = 0;
            foreach (var button in modeButtons) button.Invalidated += (_, _) => invalidations++;
            var statusPill = (StatusPill)typeof(TrayMenuForm)
                .GetField("_statusPill", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(popup)!;
            statusPill.Invalidated += (_, _) => invalidations++;
            var snapshot = new TraySnapshot(ClickMode.Burst, false, false, 0, "Snapshot check");
            popup.UpdateSnapshot(snapshot);
            Check(invalidations > 0, "A changed tray snapshot updates its controls");
            invalidations = 0;
            popup.UpdateSnapshot(snapshot with { });
            Check(invalidations == 0, "An identical tray snapshot skips repeated control invalidations");
            popup.RefreshAppearance();
            Check(invalidations > 0, "A theme refresh repaints even an unchanged tray snapshot");
            invalidations = 0;
            AppStrings.SetLanguage(AppStrings.IsRussian ? "en" : "ru");
            popup.UpdateSnapshot(snapshot);
            Check(invalidations > 0, "Changing language updates an unchanged tray snapshot");
        }
        finally
        {
            await TaskCall("EmergencyStopAsync");
            delay.Value = originalDelay;
            limit.Value = originalLimit;
            duration.Value = originalDuration;
            target.SelectedIndex = originalTarget;
            interval.Value = originalInterval;
            Call("SelectMode", originalMode);
            main.SetLanguage(originalLanguage);
            main.ShowMainSettings();
        }

        object Field(string name) => typeof(MainForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(main)!;
        object? Call(string name, params object[] args) => typeof(MainForm)
            .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, args);
        Task TaskCall(string name) => (Task)Call(name)!;
        TraySnapshot Snapshot() => (TraySnapshot)Call("CreateTraySnapshot")!;
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
            report.Add("PASS " + message);
        }
    }
}
