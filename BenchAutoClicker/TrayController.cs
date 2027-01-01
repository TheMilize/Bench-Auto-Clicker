namespace BenchAutoClicker;

/// <param name="Macro">The macro that runs, or the one that start would run.</param>
internal sealed record TraySnapshot(ClickMode Mode, bool IsRunning, bool IsCountingDown, long Clicks, string StatusText,
    bool GlobalToggleAvailable = true, string EmergencyHotKey = "Ctrl+Shift+F6", HotkeySettings? Hotkeys = null, string? Macro = null)
{
    public bool IsBusy => IsRunning || IsCountingDown;
    public HotkeySettings Shortcuts => Hotkeys ?? HotkeySettings.Defaults;
}

internal sealed class TrayController : IDisposable
{
    private readonly Func<TraySnapshot> _snapshot;
    private readonly Action _toggle;
    private readonly Action<ClickMode> _selectMode;
    private readonly Action _settings;
    private readonly Action _exit;
    private readonly TrayMacros _macros;
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _contextMenu;
    private ToolStripMenuItem? _macroSwitches;
    private bool _menuReady;
    private TrayMenuForm? _flyout;
    private Icon? _trayIcon;
    private bool _disposed;
    private long _lastDismissedAt;

    public bool Visible => _icon.Visible;
    public bool IsVisible => _icon.Visible;
    internal TrayMenuForm? Flyout => _flyout;

    public TrayController(Func<TraySnapshot> snapshot, Action toggle, Action<ClickMode> selectMode,
        Action settings, Action exit, TrayMacros? macros = null)
    {
        _snapshot = snapshot;
        _toggle = toggle;
        _selectMode = selectMode;
        _settings = settings;
        _exit = exit;
        _macros = macros ?? TrayMacros.None;
        _contextMenu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            Font = new Font("Segoe UI", 9F),
            Renderer = new DarkMenuRenderer(),
            Padding = new Padding(4)
        };
        _contextMenu.Opening += (_, args) =>
        {
            if (!_menuReady) BuildContextMenu();
            _menuReady = false;
            args.Cancel = false; // Windows Forms decided by the items of the previous menu.
        };
        _contextMenu.Closing += KeepOpenForSwitches;
        _icon = new NotifyIcon
        {
            Text = "Bench Auto Clicker",
            ContextMenuStrip = _contextMenu,
            Visible = false
        };
        // The menu is placed above the icon by the size it has before it opens.
        _icon.MouseDown += (_, args) =>
        {
            if (args.Button != MouseButtons.Right) return;
            BuildContextMenu();
            _menuReady = true;
        };
        _icon.MouseClick += (_, args) =>
        {
            if (args.Button == MouseButtons.Left)
            {
                ShowMenu();
            }
        };
        _icon.MouseDoubleClick += (_, args) =>
        {
            if (args.Button == MouseButtons.Left)
            {
                HideMenu();
                _settings();
            }
        };
        RefreshAppearance();
        BuildContextMenu();
    }

    public void SetVisible(bool visible)
    {
        if (_disposed)
        {
            return;
        }
        _icon.Visible = visible;
        if (!visible)
        {
            HideMenu();
        }
        Refresh();
    }

    public void Refresh()
    {
        if (_disposed)
        {
            return;
        }
        var snapshot = _snapshot();
        var title = $"Bench Auto Clicker · {snapshot.StatusText}";
        _icon.Text = title.Length <= 63 ? title : title[..63];
        if (_flyout is { IsDisposed: false, Visible: true })
        {
            _flyout.UpdateSnapshot(snapshot);
        }
    }

    public void RefreshAppearance()
    {
        if (_disposed)
        {
            return;
        }
        var oldIcon = _trayIcon;
        _trayIcon = BrandAssets.LoadTrayIcon(Theme.IsTaskbarDark);
        _icon.Icon = _trayIcon;
        oldIcon?.Dispose();
        _contextMenu.BackColor = Theme.Card;
        _contextMenu.ForeColor = Theme.Text;
        if (_flyout is { IsDisposed: false })
        {
            _flyout.RefreshAppearance();
        }
        Refresh();
    }

    public void ShowMenu()
    {
        if (_disposed || !_icon.Visible || Environment.TickCount64 - _lastDismissedAt < 180)
        {
            return;
        }
        if (_flyout is { IsDisposed: false, Visible: true })
        {
            HideMenu();
            return;
        }
        if (_flyout is null || _flyout.IsDisposed)
        {
            _flyout = new TrayMenuForm(_toggle, _selectMode,
                () => { HideMenu(); _settings(); },
                () => { HideMenu(); _exit(); }, _macros);
            _flyout.Deactivate += (_, _) => _lastDismissedAt = Environment.TickCount64;
        }
        _flyout.RefreshAppearance();
        _flyout.UpdateSnapshot(_snapshot());
        _flyout.RefreshMacros();
        _flyout.ShowNear(Control.MousePosition);
    }

    public void HideMenu()
    {
        if (_flyout is { IsDisposed: false })
        {
            _flyout.Hide();
        }
    }

    private void BuildContextMenu()
    {
        while (_contextMenu.Items.Count > 0)
        {
            var oldItem = _contextMenu.Items[0];
            _contextMenu.Items.RemoveAt(0);
            oldItem.Dispose();
        }
        var snapshot = _snapshot();
        var toggle = new ToolStripMenuItem(snapshot.IsBusy
            ? AppStrings.T("Остановить", "Stop") : AppStrings.T("Запустить", "Start"))
        { ShortcutKeyDisplayString = snapshot.Shortcuts.Toggle };
        toggle.Click += (_, _) => _toggle();
        _contextMenu.Items.Add(toggle);
        var modes = new ToolStripMenuItem(AppStrings.T("Режим", "Mode"));
        foreach (var mode in Enum.GetValues<ClickMode>())
        {
            var item = new ToolStripMenuItem(ModeCaption(mode))
            {
                Checked = mode == snapshot.Mode,
                Enabled = !snapshot.IsBusy,
                ShortcutKeyDisplayString = mode switch
                {
                    ClickMode.RandomInterval => snapshot.Shortcuts.Random,
                    ClickMode.Burst => snapshot.Shortcuts.Burst,
                    ClickMode.Macro => snapshot.Shortcuts.Macro,
                    _ => snapshot.Shortcuts.Speed
                }
            };
            item.Click += (_, _) => _selectMode(mode);
            modes.DropDownItems.Add(item);
        }
        _contextMenu.Items.Add(modes);
        AddMacroItems(snapshot.IsBusy);
        _contextMenu.Items.Add(new ToolStripSeparator());
        var open = new ToolStripMenuItem(AppStrings.T("Открыть настройки", "Open settings"));
        open.Click += (_, _) => { HideMenu(); _settings(); };
        _contextMenu.Items.Add(open);
        var exit = new ToolStripMenuItem(AppStrings.T("Выход", "Exit"));
        exit.Click += (_, _) => { HideMenu(); _exit(); };
        _contextMenu.Items.Add(exit);
    }

    /// <summary>One submenu starts a macro, the other one turns macros on and off with check marks.</summary>
    private void AddMacroItems(bool busy)
    {
        _macroSwitches = null;
        var macros = _macros.List();
        if (macros.Count == 0) return;
        var start = Submenu(AppStrings.T("Запустить макрос", "Run a macro"), () => _macros.List().Where(macro => macro.Enabled).Select(macro =>
        {
            var item = new ToolStripMenuItem(Caption(macro.Name)) { Enabled = !busy, ShortcutKeyDisplayString = macro.Hotkey };
            item.Click += (_, _) => _macros.Start(macro.Name);
            return item;
        }));
        start.Enabled = macros.Any(macro => macro.Enabled);
        _macroSwitches = Submenu(AppStrings.T("Включённые макросы", "Enabled macros"), () => _macros.List().Select(macro =>
        {
            var item = new ToolStripMenuItem(Caption(macro.Name)) { Checked = macro.Enabled };
            item.Click += (_, _) =>
            {
                if (!_macros.SetEnabled(macro.Name, !item.Checked))
                {
                    _contextMenu.Close(); // The reason is shown in a message.
                    return;
                }
                item.Checked = !item.Checked;
                start.Enabled = _macros.List().Any(other => other.Enabled);
            };
            return item;
        }));
        _macroSwitches.Enabled = !busy;
        _macroSwitches.DropDown.Closing += KeepOpenForSwitches;
        _contextMenu.Items.AddRange([start, _macroSwitches]);

        // A single ampersand would underline the next letter instead of being shown.
        static string Caption(string name) => name.Replace("&", "&&", StringComparison.Ordinal);
    }

    /// <summary>The items are made when the submenu opens: many of them would delay the whole menu.</summary>
    private static ToolStripMenuItem Submenu(string text, Func<IEnumerable<ToolStripItem>> items)
    {
        var submenu = new ToolStripMenuItem(text);
        submenu.DropDownItems.Add(string.Empty); // Only for the arrow.
        submenu.DropDownOpening += (_, _) =>
        {
            submenu.DropDownItems.Clear();
            submenu.DropDownItems.AddRange(items().ToArray());
        };
        return submenu;
    }

    /// <summary>Several macros can be switched one after another: a click on a check mark leaves the menu open.</summary>
    private void KeepOpenForSwitches(object? sender, ToolStripDropDownClosingEventArgs args)
    {
        if (args.CloseReason == ToolStripDropDownCloseReason.ItemClicked && _macroSwitches is { } switches &&
            switches.DropDownItems.Cast<ToolStripItem>().Any(item => item.Pressed)) args.Cancel = true;
    }

    internal static string ModeCaption(ClickMode mode) => mode switch
    {
        ClickMode.RandomInterval => AppStrings.T("Случайно", "Random"),
        ClickMode.Burst => AppStrings.T("Серии", "Burst"),
        ClickMode.Macro => AppStrings.T("Макросы", "Macros"),
        _ => AppStrings.T("Скорость", "Speed")
    };

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _icon.Visible = false;
        _icon.Dispose();
        _contextMenu.Dispose();
        _flyout?.Dispose();
        _trayIcon?.Dispose();
    }
}
