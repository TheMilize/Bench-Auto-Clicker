using Microsoft.Win32;

namespace BenchAutoClicker;

internal sealed partial class MainForm
{
    private RoundedButton _settingsButton = null!;
    private TrayController? _trayController;
    private bool _shellConfigured;
    private bool _allowMainWindow = true;
    private bool _exitRequested;
    private bool _themeRefreshQueued;

    internal void ConfigureShell(bool launchedAtLogin)
    {
        if (!_shellConfigured)
        {
            _shellConfigured = true;
            _trayController = new TrayController(CreateTraySnapshot,
                () => _ = ToggleRunningAsync(),
                mode => TrySelectMode(mode), ShowMainSettings, ExitApplication,
                new TrayMacros(ListTrayMacros, StartTrayMacro, SetMacroEnabled));
            SystemEvents.UserPreferenceChanged += WindowsUserPreferenceChanged;
        }
        _trayController!.SetVisible(_preferences.TrayMode);
        // Startup only launches the app. It never changes the clicker's stopped state.
        if (_preferences.TrayMode)
        {
            _allowMainWindow = false;
            if (Visible)
            {
                Hide();
            }
        }
        Theme.ApplyTo(this);
    }

    /// <summary>
    /// Shown in the status line after a restart from an update. A message box is not used: started by
    /// the exiting previous version, the new process may not get the foreground and the box can be lost.
    /// </summary>
    internal void ShowUpdatedNotice()
    {
        ShowMainSettings();
        if (_closing || IsDisposed) return;
        _nextEventLabel.Text = AppStrings.Format("Обновлено до версии {0}", "Updated to version {0}", AppUpdater.CurrentVersion);
        StartupLog.Write($"Update to {AppUpdater.CurrentVersion} completed");
    }

    internal void ShowMainSettings()
    {
        if (_closing || IsDisposed)
        {
            return;
        }
        _allowMainWindow = true;
        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }
        Show();
        Activate();
        BringToFront();
    }

    internal void HideToTray()
    {
        if (!_shellConfigured || !_preferences.TrayMode || _closing)
        {
            return;
        }
        _allowMainWindow = false;
        _trayController!.SetVisible(true);
        // A hidden window has no taskbar button. Changing ShowInTaskbar as well would make Windows Forms
        // recreate every control: half a second, and several on a second monitor with another scale.
        Hide();
    }

    protected override void SetVisibleCore(bool value)
    {
        if (value && _shellConfigured && !_allowMainWindow)
        {
            if (!IsHandleCreated)
            {
                CreateHandle();
            }
            base.SetVisibleCore(false);
            return;
        }
        base.SetVisibleCore(value);
    }

    private TraySnapshot CreateTraySnapshot() => new(_selectedMode,
        _statusPill.State == AppRunState.Running,
        _statusPill.State == AppRunState.Countdown,
        _engineStartedForSession ? _engine.TotalClicks : 0,
        _nextEventLabel.Text, _toggleHotKeyRegistered, _emergencyHotKeyText.Replace(" + ", "+"), _hotkeys,
        IsBusy ? _sessionMacro : SelectedMacroName);

    private void RefreshShell()
    {
        _trayController?.Refresh();
        if (_settingsButton is not null && _settingsButton.AccessibleName !=
            AppStrings.T("Настройки приложения", "Application settings"))
        {
            _settingsButton.AccessibleName = AppStrings.T("Настройки приложения", "Application settings");
            _toolTip.SetToolTip(_settingsButton, _settingsButton.AccessibleName);
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        UpdateDisplayTimer();
        if (!_closing && Visible && _statusPill is not null) RefreshSession();
    }

    private async void ShowApplicationPreferences()
    {
        if (_preferencesOpen || _closing) return;
        var requested = PreferencesAction.None;
        _preferencesOpen = true;
        RequestImmediateStop();
        await _transition.WaitAsync();
        try
        {
            if (_closing) return;
            if (IsBusy || _sessionActive)
                await StopAllAsync(AppStrings.T("Остановлено для настройки клавиш", "Stopped to configure shortcuts"));
            SuspendHotkeys();
            var launchAtLogin = _preferences.LaunchAtLogin;
            if (_persistSettings)
            {
                try
                {
                    launchAtLogin = WindowsStartup.ReadEnabled();
                    _preferences.LaunchAtLogin = launchAtLogin;
                }
                catch (InvalidOperationException exception)
                {
                    MessageBox.Show(this, exception.Message, "Bench Auto Clicker",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            var macros = _macroLibrary.List().Select(name => (name, MacroHotkey(name))).ToArray();
            using var dialog = new PreferencesForm(new AppPreferences(_preferences.Language,
                launchAtLogin, _preferences.TrayMode, _hotkeys, _macroLibrary.Disabled), CheckAppPreferences, macros);
            var dialogResult = dialog.ShowDialog(this);
            requested = dialog.RequestedAction;
            if (dialogResult != DialogResult.OK) return;
            try
            {
                ApplyAppPreferences(dialog.Result);
            }
            catch (InvalidOperationException exception)
            {
                MessageBox.Show(this, exception.Message, "Bench Auto Clicker",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        finally
        {
            _preferencesOpen = false;
            ResumeHotkeys();
            _transition.Release();
            // The dialog closes with Cancel for these actions, which returns from the try block above,
            // so they are queued here: code after finally would never run.
            if (requested != PreferencesAction.None && !_closing)
            {
                BeginInvoke(() =>
                {
                    if (requested == PreferencesAction.CheckUpdates) ShowUpdates();
                    else ShowUninstall();
                });
            }
        }
    }

    internal void ShowUpdates()
    {
        var restart = false;
        RunMaintenanceDialog(() =>
        {
            using var updates = new UpdateForm();
            updates.ShowDialog(this);
            restart = updates.RestartRequested;
        });
        if (restart) ExitApplication();
    }

    private void ShowUninstall()
    {
        if (!_persistSettings) return;
        var confirmed = false;
        var deleteData = false;
        RunMaintenanceDialog(() =>
        {
            using var dialog = new UninstallForm(_macroLibrary);
            confirmed = dialog.ShowDialog(this) == DialogResult.OK;
            deleteData = dialog.DeleteData;
        });
        if (!confirmed) return;
        RequestImmediateStop();
        try
        {
            AppUninstaller.Run(deleteData);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(this, exception.Message, "Bench Auto Clicker", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        ExitApplication();
    }

    /// <summary>Shows a dialog with clicking stopped and global shortcuts paused, like the settings window.</summary>
    private void RunMaintenanceDialog(Action show)
    {
        if (_closing || _preferencesOpen) return;
        _preferencesOpen = true;
        RequestImmediateStop();
        SuspendHotkeys();
        try
        {
            show();
        }
        finally
        {
            _preferencesOpen = false;
            ResumeHotkeys();
        }
    }

    internal void ApplyAppPreferences(AppPreferences preferences)
    {
        var previousHotkeys = _hotkeys;
        var requestedHotkeys = preferences.Hotkeys ?? _hotkeys;
        if (!requestedHotkeys.TryValidate(out requestedHotkeys, out var error))
            throw new InvalidOperationException(error);
        var hotkeysChanged = requestedHotkeys != previousHotkeys;
        if (hotkeysChanged && !TryApplyHotkeySettings(requestedHotkeys, out error))
            throw new InvalidOperationException(error);
        // Tests use persistSettings:false and can exercise the complete UI without touching HKCU.
        try
        {
            if (_persistSettings && (preferences.LaunchAtLogin || _preferences.LaunchAtLogin != preferences.LaunchAtLogin))
            {
                WindowsStartup.SetEnabled(preferences.LaunchAtLogin);
            }
        }
        catch (InvalidOperationException exception)
        {
            var rollbackError = string.Empty;
            if (hotkeysChanged) TryApplyHotkeySettings(previousHotkeys, out rollbackError);
            throw new InvalidOperationException(exception.Message + (string.IsNullOrEmpty(rollbackError) ? string.Empty : " " + rollbackError), exception);
        }
        _preferences.Language = AppStrings.NormalizeLanguage(preferences.Language);
        _preferences.LaunchAtLogin = preferences.LaunchAtLogin;
        _preferences.TrayMode = preferences.TrayMode;
        if (preferences.DisabledMacros is { } disabled) _macroLibrary.SetDisabled(disabled);
        SetLanguage(_preferences.Language); // Also rebuilds the list of macros.
        if (!_shellConfigured)
        {
            ConfigureShell(false);
        }
        _trayController!.RefreshAppearance();
        _trayController.SetVisible(_preferences.TrayMode);
        if (_preferences.TrayMode)
        {
            HideToTray();
        }
        else
        {
            ShowMainSettings();
        }
        SavePreferences();
    }

    internal void ExitApplication()
    {
        _exitRequested = true;
        RequestImmediateStop();
        Close();
    }

    private void WindowsUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) =>
        QueueWindowsThemeRefresh();

    private void QueueWindowsThemeRefresh()
    {
        if (!_shellConfigured || _closing || !IsHandleCreated)
        {
            return;
        }
        PostToUi(() =>
        {
            if (_themeRefreshQueued)
            {
                return;
            }
            _themeRefreshQueued = true;
            try
            {
                if (Theme.RefreshFromWindows())
                {
                    foreach (Form window in Application.OpenForms.Cast<Form>().ToArray())
                    {
                        Theme.ApplyTo(window);
                        if (window is PreferencesForm preferences)
                        {
                            preferences.RefreshAppearance();
                        }
                    }
                    foreach (var view in _modeViews)
                    {
                        Theme.ApplyTo(view);
                    }
                    _trayController?.RefreshAppearance();
                }
            }
            finally
            {
                _themeRefreshQueued = false;
            }
        });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_shellConfigured)
            {
                SystemEvents.UserPreferenceChanged -= WindowsUserPreferenceChanged;
                _shellConfigured = false;
            }
            _trayController?.Dispose();
            _trayController = null;
            if (!_closing)
            {
                _closing = true;
                SystemEvents.PowerModeChanged -= SystemPowerModeChanged;
                SystemEvents.SessionSwitch -= SystemSessionSwitch;
                RequestImmediateStop();
                _engine.DisposeAsync().AsTask().GetAwaiter().GetResult();
                _displayTimer.Dispose();
                _saveTimer.Dispose();
                _toolTip.Dispose();
            }
        }
        base.Dispose(disposing);
    }
}
