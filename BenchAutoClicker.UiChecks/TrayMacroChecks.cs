using BenchAutoClicker;
using System.Reflection;
using System.Runtime.InteropServices;

/// <summary>Macros in the tray: the right-click menu and the small window, without the main window.</summary>
internal static class TrayMacroChecks
{
    private const string Shortcut = "Ctrl+Alt+Shift+F21";

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    public static async Task RunAsync(MainForm main, string folder, List<string> report)
    {
        var library = (MacroLibrary)Field(main, "_macroLibrary");
        var engine = (ClickEngine)Field(main, "_engine");
        var preferences = (UserPreferences)Field(main, "_preferences");
        var select = (SelectBox)Field(main, "_macroSelect");
        HotkeyGesture.TryParse(Shortcut, out var gesture);
        foreach (var name in library.List().ToArray()) library.Delete(name);
        // The macros only wait: no input is sent.
        foreach (var name in new[] { "Alpha & co", "Beta", "Gamma" }) library.Save(name, "wait 1h");
        library.SetDisabled(["Gamma"]);
        preferences.MacroBindings = [new MacroBinding("Alpha & co", Shortcut), new MacroBinding("Gamma", Shortcut)];
        ((NumberBox)Field(main, "_startDelay")).Value = 0;
        Invoke(main, "SelectMode", ClickMode.Speed);
        main.ApplyAppPreferences(new AppPreferences("en", false, true));
        var controller = (TrayController)Field(main, "_trayController");
        var menu = (ContextMenuStrip)Field(controller, "_contextMenu");
        try
        {
            CheckPictures();
            await CheckMenuAsync();
            await CheckWindowAsync();
        }
        finally
        {
            menu.Close();
            controller.HideMenu();
            await (Task)Invoke(main, "EmergencyStopAsync")!;
            preferences.MacroBindings = [];
            library.SetDisabled(null);
            foreach (var name in library.List().ToArray()) library.Delete(name);
            Invoke(main, "SelectMode", ClickMode.Speed);
            main.ApplyAppPreferences(new AppPreferences("en", false, false));
        }

        async Task CheckMenuAsync()
        {
            OpenMenu();
            Check(menu.Visible && menu.Items[^1].Text == "Exit" && menu.Items[^1].Bounds.Bottom <= menu.Height && menu.Height == menu.PreferredSize.Height,
                "The first right click on the tray icon opens the whole menu");
            var start = Submenu("Run a macro");
            var switches = Submenu("Enabled macros");
            Check(Items(start) is ["Alpha && co", "Beta"] && ((ToolStripMenuItem)start.DropDownItems[0]).ShortcutKeyDisplayString == Shortcut,
                "The tray menu lists the macros that are on, with their shortcuts: " + string.Join(", ", Items(start)));
            Check(Items(switches) is ["Alpha && co", "Beta", "Gamma"] &&
                string.Join(" ", switches.DropDownItems.Cast<ToolStripMenuItem>().Select(item => item.Checked)) == "True True False",
                "Check marks in the tray menu show which macros are on");

            ClickItem(switches, 1);
            Check(!library.IsEnabled("Beta") && menu.Visible && switches.DropDown.Visible && !((ToolStripMenuItem)switches.DropDownItems[1]).Checked,
                "A click on a check mark turns the macro off and leaves the menu open");
            Check(Items(start) is ["Alpha && co"] && select.Items.Count == 1, "A macro that was turned off leaves the lists of macros to start");
            ClickItem(switches, 1);
            Check(library.IsEnabled("Beta") && Items(start).Length == 2 && menu.Visible, "The next click turns it on again");

            var (boxes, menuOpen) = await WithMessageAsync(() => ClickItem(switches, 2));
            Check(boxes == 1 && !menuOpen && !library.IsEnabled("Gamma"),
                $"A macro whose shortcut is taken stays off, and the message is not under the menu: {boxes}, {menuOpen}");

            OpenMenu();
            ClickItem(Submenu("Run a macro"), 1);
            await WaitForAsync(() => engine.IsRunning);
            Check(!menu.Visible && !main.Visible && Running() == "Beta" && (ClickMode)Field(main, "_selectedMode") == ClickMode.Macro,
                "The tray menu starts a macro without the main window, from any mode");
            OpenMenu();
            start = Submenu("Run a macro");
            Check(!Submenu("Enabled macros").Enabled && Items(start).Length == 2 && start.DropDownItems.Cast<ToolStripItem>().All(item => !item.Enabled) &&
                menu.Items[0].Text == "Stop", "While a macro runs, the tray menu offers only to stop it");
            menu.Close();
            Invoke(main, "StartTrayMacro", "Alpha & co");
            Check(Invoke(main, "SetMacroEnabled", "Beta", false) is false && Running() == "Beta" && library.IsEnabled("Beta"),
                "The running macro is neither replaced nor turned off from the tray");
            await StopAsync();

            await RunByKeyAsync();
            async Task RunByKeyAsync()
            {
                await (Task)Invoke(main, "RunBoundMacroAsync", new MacroBinding("Alpha & co", Shortcut), default(HotkeyGesture))!;
                await WaitForAsync(() => engine.IsRunning);
                Check(Running() == "Alpha & co" && ((TraySnapshot)Invoke(main, "CreateTraySnapshot")!).Macro == "Alpha & co",
                    "The tray shows the macro that was started with its own shortcut, not the selected one");
                await StopAsync();
            }

            library.Save("Broken", "nonsense");
            OpenMenu();
            (boxes, menuOpen) = await WithMessageAsync(() => ClickItem(Submenu("Run a macro"), 2));
            Check(boxes == 1 && !menuOpen && !engine.IsRunning, $"An error in a macro started from the menu is shown after the menu has closed: {boxes}, {menuOpen}");
            library.Delete("Broken");

            library.Delete("Beta");
            library.SetDisabled(["Alpha & co", "Gamma"]);
            OpenMenu(mouse: false);
            Check(menu.Visible && !Submenu("Run a macro").Enabled && Items(Submenu("Enabled macros")).Length == 2,
                "The tray menu follows the library each time it opens, also without the mouse");
            library.SetDisabled(["Gamma"]);
            OpenMenu();
            Check(menu.Visible && Items(Submenu("Run a macro")) is ["Alpha && co"], "A right click while the menu is open shows a new one");
            menu.Close();
            (boxes, _) = await WithMessageAsync(() => Invoke(main, "StartTrayMacro", "Beta"));
            Check(boxes == 1 && !engine.IsRunning, $"A macro that was deleted meanwhile is reported, and no other one starts instead: {boxes}");
            library.Save("Beta", "wait 1h");
            Invoke(main, "RefreshMacroList", "Beta");
        }

        async Task CheckWindowAsync()
        {
            Invoke(main, "SelectMode", ClickMode.Speed);
            await Task.Delay(200); // The tray ignores a click right after its window was dismissed.
            controller.ShowMenu();
            var window = controller.Flyout!;
            var list = (TrayMacroList)Field(window, "_macroList");
            Check(window.Visible && !list.Visible, "Without macro mode the tray window has no list");
            Invoke(main, "SelectMode", ClickMode.Macro);
            controller.Refresh();
            Application.DoEvents();
            Check(list.Visible && list.Items.Count == 3, "Macro mode adds the list of macros to the tray window");
            ClickRow(list, 1, onSwitch: false);
            Check(window.Visible && !engine.IsRunning, "A double click on the mode button does not start the macro that appears under the pointer");
            await Task.Delay(SystemInformation.DoubleClickTime + 50);

            Check(Registered(), "The shortcut of a macro works");
            ClickRow(list, 0, onSwitch: true);
            Check(!library.IsEnabled("Alpha & co") && !Registered() && window.Visible, "The switch in the tray window turns a macro off and frees its shortcut");
            ClickRow(list, 0, onSwitch: false);
            Check(window.Visible && !engine.IsRunning, "A macro that is off does not start from the tray window");
            ClickRow(list, 2, onSwitch: true);
            Check(library.IsEnabled("Gamma") && Registered(), "Another macro can take the free shortcut");

            ClickRow(list, 1, onSwitch: false);
            await WaitForAsync(() => engine.IsRunning);
            Check(!window.Visible && Running() == "Beta", "A click on the name hides the tray window and starts the macro for the window below");
            await Task.Delay(200);
            controller.ShowMenu();
            Application.DoEvents();
            ClickRow(list, 2, onSwitch: false);
            ClickRow(list, 2, onSwitch: true);
            Check(window.Visible && Running() == "Beta" && library.IsEnabled("Gamma"), "While a macro runs, the other rows do nothing");
            ClickRow(list, 1, onSwitch: false);
            await WaitForAsync(() => !engine.IsRunning);
            Check(window.Visible, "A click on the running macro stops it");

            await WaitForAsync(() => !((TraySnapshot)Field(window, "_snapshot")).IsBusy);
            list.SelectedIndex = 2;
            Invoke(list, "OnKeyDown", new KeyEventArgs(Keys.Space));
            Check(!library.IsEnabled("Gamma") && list.SelectedIndex == 2, "Space switches the selected macro and keeps the selection");
            list.SelectedIndex = 1;
            Invoke(list, "OnKeyDown", new KeyEventArgs(Keys.Enter));
            await WaitForAsync(() => engine.IsRunning);
            Check(Running() == "Beta", "Enter starts the selected macro");
            await StopAsync();
        }

        void CheckPictures()
        {
            TrayMacro[] macros = [new("Alpha & co", "Ctrl+Alt+2", true), new("Beta", "", false), .. Enumerable.Range(1, 30).Select(number => new TrayMacro($"Macro {number}", "F" + number, true))];
            foreach (var (language, dark) in new[] { ("en", false), ("ru", true) })
            {
                AppStrings.SetLanguage(language);
                Theme.SetForTesting(dark, dark ? Color.FromArgb(96, 205, 255) : Color.FromArgb(0, 103, 192));
                foreach (var screen in Screen.AllScreens)
                {
                    var shown = macros[..2];
                    using var window = new TrayMenuForm(() => { }, _ => { }, () => { }, () => { }, new TrayMacros(() => shown, _ => { }, (_, _) => true));
                    window.UpdateSnapshot(new TraySnapshot(ClickMode.Macro, false, false, 0, AppStrings.T("Всё готово"), Macro: "Alpha & co"));
                    window.RefreshMacros();
                    window.ShowNear(new Point(screen.WorkingArea.Right - 100, screen.WorkingArea.Bottom + 10));
                    Application.DoEvents();
                    var list = (TrayMacroList)Field(window, "_macroList");
                    var scale = window.DeviceDpi / 96F;
                    Check(Math.Abs(list.ItemHeight - TrayMacroList.LogicalRowHeight * scale) <= 1 && Math.Abs(list.ClientSize.Height - 2 * list.ItemHeight) <= 2 &&
                        Math.Abs(window.Width - 356 * scale) <= 2 && screen.WorkingArea.Contains(window.Bounds),
                        $"The tray window grows by two macros at {window.DeviceDpi} DPI in {language}: {window.Size}, rows {list.ItemHeight}, list {list.ClientSize}");
                    using (var picture = new Bitmap(window.Width, window.Height))
                    {
                        window.DrawToBitmap(picture, new Rectangle(Point.Empty, picture.Size));
                        picture.Save(Path.Combine(folder, $"tray-macros-{language}-{window.DeviceDpi}.png"));
                        Check(Enumerable.Range(0, 2).All(row => HasText(picture, window, list, row)), $"Every row shows its macro at {window.DeviceDpi} DPI");
                    }
                    shown = macros;
                    window.RefreshMacros();
                    Check(Math.Abs(list.ClientSize.Height - 6 * list.ItemHeight) <= 2 && screen.WorkingArea.Contains(window.Bounds),
                        $"A long list scrolls instead of growing further at {window.DeviceDpi} DPI: {list.ClientSize.Height / (float)list.ItemHeight:0.0} rows");
                    shown = [];
                    window.RefreshMacros();
                    Check(!list.Visible && Math.Abs(window.Height - 328 * scale) <= 2, "Without macros the tray window keeps its size");
                }
            }
            Theme.RefreshFromWindows();
            AppStrings.SetLanguage("en");
        }

        // Counts the pixels of the name that differ from the background.
        static bool HasText(Bitmap picture, Form window, ListBox list, int row)
        {
            var area = list.GetItemRectangle(row);
            var corner = window.PointToClient(list.PointToScreen(area.Location));
            var left = corner.X + list.LogicalToDeviceUnits(30);
            var background = list.BackColor.ToArgb();
            var found = 0;
            for (var x = left; x < left + list.LogicalToDeviceUnits(24); x++)
                for (var y = corner.Y + 4; y < corner.Y + area.Height - 4; y++)
                    if (picture.GetPixel(x, y).ToArgb() != background) found++;
            return found > 20;
        }

        // The calls of a right click on the tray icon. The second one also happens alone, for example with the keyboard.
        void OpenMenu(bool mouse = true)
        {
            if (mouse) Icon("WmMouseDown", MouseButtons.Right, 1);
            Icon("ShowContextMenu");
            Application.DoEvents();
        }

        void Icon(string method, params object[] args) =>
            typeof(NotifyIcon).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Field(controller, "_icon"), args);

        ToolStripMenuItem Submenu(string text) => menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == text);

        // The items are made when a submenu opens.
        static string[] Items(ToolStripMenuItem submenu)
        {
            submenu.HideDropDown();
            submenu.ShowDropDown();
            Application.DoEvents();
            return submenu.DropDownItems.Cast<ToolStripItem>().Select(item => item.Text!).ToArray();
        }

        static void ClickItem(ToolStripMenuItem submenu, int index)
        {
            if (!submenu.DropDown.Visible) submenu.ShowDropDown();
            Application.DoEvents();
            var bounds = submenu.DropDownItems[index].Bounds;
            Click(submenu.DropDown, new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2));
        }

        static void ClickRow(ListBox list, int row, bool onSwitch)
        {
            var bounds = list.GetItemRectangle(row);
            Click(list, new Point(onSwitch ? bounds.Right - list.LogicalToDeviceUnits(20) : bounds.Left + list.LogicalToDeviceUnits(50), bounds.Top + bounds.Height / 2));
        }

        static void Click(Control control, Point point)
        {
            const uint move = 0x200, down = 0x201, up = 0x202; // WM_MOUSEMOVE, WM_LBUTTONDOWN, WM_LBUTTONUP
            var place = (IntPtr)(point.Y << 16 | point.X);
            SendMessage(control.Handle, move, 0, place);
            SendMessage(control.Handle, down, 1, place);
            SendMessage(control.Handle, up, 0, place);
            Application.DoEvents();
        }

        // Closes the message that the action shows, and tells whether the menu was still open above it.
        async Task<(int Boxes, bool MenuOpen)> WithMessageAsync(Action action)
        {
            var boxes = new HashSet<IntPtr>();
            var menuOpen = false;
            using var closer = new System.Threading.Timer(_ =>
            {
                var before = menu.Visible;
                HotkeyChecks.CloseMessageBoxes(boxes);
                lock (boxes) menuOpen |= boxes.Count > 0 && before;
            }, null, 200, 100);
            action();
            await Task.Delay(600);
            lock (boxes) return (boxes.Count, menuOpen);
        }

        string? Running() => engine.IsRunning ? (string?)typeof(MainForm).GetField("_sessionMacro", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main) : null;
        bool Registered() => ((Dictionary<int, HotkeyGesture>)Field(main, "_registeredHotkeys")).ContainsValue(gesture);

        async Task StopAsync()
        {
            await (Task)Invoke(main, "EmergencyStopAsync")!;
            await WaitForAsync(() => !engine.IsRunning && !(bool)typeof(MainForm).GetProperty("IsBusy", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!);
        }

        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
            report.Add("PASS " + name);
        }
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10);
        if (!condition()) throw new InvalidOperationException("The tray action did not complete in time");
    }

    private static object Field(object target, string name) =>
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;

    private static object? Invoke(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);
}
