using BenchAutoClicker;
using System.Reflection;
using System.Text.Json;
using System.Runtime.ExceptionServices;

internal static class HotkeyChecks
{
    public static async Task RunAsync(MainForm main, string folder, List<string> report)
    {
        CheckModel();
        CheckRecorder();
        await CheckLifecycleAsync();
        await CheckMacroKeysAsync();

        async Task CheckMacroKeysAsync()
        {
            var library = (MacroLibrary)Field("_macroLibrary");
            var preferences = (UserPreferences)Field("_preferences");
            var engine = (ClickEngine)Field("_engine");
            var delay = (NumberBox)Field("_startDelay");
            var mode = (ClickMode)Field("_selectedMode");
            var oldDelay = delay.Value;
            const string firstKey = "Ctrl+Alt+Shift+F18", secondKey = "Ctrl+Alt+Shift+F19";
            library.Save("Key one", "repeat\nwait 20\nend");
            library.Save("Key two", "wait 1h");
            try
            {
                Call("SuspendHotkeys");
                preferences.MacroBindings = [new MacroBinding("Key one", firstKey), new MacroBinding("Key two", secondKey, 0),
                    new MacroBinding("Missing", "Ctrl+Alt+Shift+F20")];
                Call("ResumeHotkeys");
                delay.Value = 5;
                Check(Press(200, firstKey), "A macro shortcut is dispatched");
                await WaitForAsync(() => engine.IsRunning);
                Check((string?)FieldOrNull("_sessionMacro") == "Key one" && (ClickMode)Field("_selectedMode") == mode,
                    "A macro shortcut starts its macro without a start delay or changing the selected mode");
                Press(201, secondKey);
                await WaitForAsync(() => engine.IsRunning && (string?)FieldOrNull("_sessionMacro") == "Key two");
                Check(((ClickConfiguration)Field("_sessionConfiguration")).Macro!.Repeat == 0,
                    "Another macro's shortcut switches to it and uses its own repeat count");
                Press(201, secondKey);
                await WaitForAsync(() => !engine.IsRunning);
                await Task.Delay(100);
                Check(!engine.IsRunning, "Pressing the running macro's shortcut again stops it");
                Press(200, firstKey);
                await WaitForAsync(() => engine.IsRunning);
                await (Task)Call("ToggleRunningAsync")!;
                Check(!engine.IsRunning, "The start/stop key stops a macro started by its own shortcut");
                Check(!Press(202, "Ctrl+Alt+Shift+F20"), "A shortcut of a missing macro is not registered");

                Check(Reject(new("Key one", firstKey), new("Key two", firstKey)), "Two macros cannot share a shortcut");
                Check(Reject(new MacroBinding("Key one", ((HotkeySettings)Field("_hotkeys")).Toggle)) &&
                    Reject(new MacroBinding("Key one", "F8")) && Reject(new MacroBinding("Key one", "F7")),
                    "Macro shortcuts cannot take the app's own keys");
                using (var occupied = ReservedShortcut.Create("Ctrl+Alt+Shift+F24"))
                    Check(Reject(new MacroBinding("Key one", "Ctrl+Alt+Shift+F24")), "An occupied macro shortcut is rejected");
                Check(Call("CheckHotkeyAvailability", (HotkeySettings)Field("_hotkeys") with { Speed = firstKey }) is string,
                    "App shortcuts cannot take a macro's key");

                Check(HotkeyGesture.TryParse("G", out var plain, true) && plain.IsPlain && plain.ToString() == "G" &&
                    !HotkeyGesture.TryParse("G", out _) && Call("CheckMacroBindings",
                        (IReadOnlyList<MacroBinding>)[new MacroBinding("Key one", "NumPad5"), new MacroBinding("Key two", "Oemtilde")]) is null,
                    "A single ordinary key works for macros but not for the app's own shortcuts");
                using (var box = new HotkeyBox { AllowPlainKeys = true })
                {
                    box.BeginCapture();
                    typeof(HotkeyBox).GetMethod("CaptureGesture", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(box, [Keys.G]);
                    Check(box.Value == "G" && !box.IsCapturing, "A macro shortcut field accepts one letter");
                }
                using (var box = new HotkeyBox { AllowPlainKeys = true })
                using (var appBox = new HotkeyBox { Value = "F6" })
                {
                    var press = typeof(HotkeyBox).GetMethod("OnMouseDown", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    foreach (var target in new[] { box, appBox })
                    {
                        target.BeginCapture();
                        press.Invoke(target, [new MouseEventArgs(MouseButtons.XButton1, 1, 1, 1, 0)]);
                    }
                    Check(box.Value == "Mouse4" && !box.IsCapturing && appBox.Value == "F6" &&
                        HotkeyGesture.TryParse("Mouse5", out var side, true) && side.Key == Keys.XButton2 && side.ToString() == "Mouse5" &&
                        !HotkeyGesture.TryParse("Ctrl+Mouse5", out _, true),
                        "Macro shortcut fields accept side mouse buttons");
                }
                Check(UserMouse.PressedButton(0x40) == 5 && UserMouse.PressedButton(0x100) == 6 &&
                    UserMouse.PressedButton(0x10) == 4 && UserMouse.PressedButton(0x80 | 0x200 | 0x1) == 0,
                    "Side button presses are told apart from releases and the main buttons");
                Call("SuspendHotkeys");
                preferences.MacroBindings = [new MacroBinding("Key two", "Mouse4")];
                Call("ResumeHotkeys");
                Check(FieldOrNull("_mouseButtons") is not null, "Side buttons are watched while one is assigned");
                Call("MouseButtonPressed", 6);
                await Task.Delay(100);
                Check(!engine.IsRunning, "An unassigned side button does nothing");
                Call("MouseButtonPressed", 5);
                await WaitForAsync(() => engine.IsRunning);
                Call("MouseButtonPressed", 5);
                await WaitForAsync(() => !engine.IsRunning);
                Check(true, "A side mouse button starts and stops its macro");
                Call("SuspendHotkeys");
                Check(FieldOrNull("_mouseButtons") is null, "Side buttons are released while a dialog is open");
                Call("ResumeHotkeys");
                library.Save("Key presser", "key G");
                Check(Reject(new("Key presser", "F9"), new("Key two", "G")), "A key pressed by a bound macro is rejected in the window");
                library.Delete("Key presser");
                Call("SuspendHotkeys");
                preferences.MacroBindings = [new MacroBinding("Key one", "Scroll"), new MacroBinding("Key one", "Oemtilde"), new MacroBinding("Key two", secondKey)];
                Call("ResumeHotkeys");
                var registered = (System.Collections.IDictionary)Field("_registeredHotkeys");
                Call("RegisterMacroHotkeys", false);
                Check(registered.Contains(200), "A single-key shortcut is global while another window is active");
                Call("RegisterMacroHotkeys", true);
                Check(!registered.Contains(200) && registered.Contains(201), "The same key stays typable in the app's own window");
                Call("SuspendHotkeys");
                preferences.MacroBindings = [new MacroBinding("Key one", firstKey), new MacroBinding("Key two", secondKey, 0)];
                Call("ResumeHotkeys");

                library.Rename("Key one", "Key renamed");
                library.Delete("Key two");
                Check(preferences.MacroBindings.Any(item => item.Macro == "Key renamed" && item.Hotkey == firstKey) &&
                    preferences.MacroBindings.All(item => item.Macro != "Key two"),
                    "Shortcuts follow a renamed macro and disappear with a deleted one");
                Check(JsonSerializer.Deserialize<UserPreferences>(JsonSerializer.Serialize(preferences))!
                    .MacroBindings!.SequenceEqual(preferences.MacroBindings), "Macro shortcuts survive saving");

                foreach (var language in new[] { "en", "ru" })
                {
                    AppStrings.SetLanguage(language);
                    using var dialog = new MacroKeysForm(["Бронь", "A macro with a rather long name to show", "Loop"],
                        [new("Бронь", "F1"), new("Loop", "Ctrl+Alt+2", 0)],
                        list => (string?)Call("CheckMacroBindings", list));
                    Theme.ApplyTo(dialog);
                    dialog.Show();
                    Application.DoEvents();
                    var boxes = Descendants(dialog).OfType<HotkeyBox>().ToArray();
                    Check(boxes.Length == 3 && boxes.All(box => !box.IsCapturing), $"The shortcut window opens idle in {language}");
                    using var bitmap = new Bitmap(dialog.Width, dialog.Height);
                    dialog.DrawToBitmap(bitmap, new Rectangle(Point.Empty, dialog.Size));
                    bitmap.Save(Path.Combine(folder, $"macro-keys-{language}.png"));
                    typeof(MacroKeysForm).GetMethod("Apply", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(dialog, null);
                    Check(dialog.DialogResult == DialogResult.OK && dialog.Result.Count == 2 && dialog.Result.Any(item => item.Repeat == 0),
                        $"The shortcut window returns only macros with a key in {language}");
                }
            }
            finally
            {
                await (Task)Call("EmergencyStopAsync")!;
                Call("SuspendHotkeys");
                preferences.MacroBindings = [];
                Call("ResumeHotkeys");
                delay.Value = oldDelay;
                foreach (var name in new[] { "Key one", "Key two", "Key renamed" }) library.Delete(name);
                main.SetLanguage(preferences.Language);
            }

            bool Press(int id, string shortcut)
            {
                HotkeyGesture.TryParse(shortcut, out var gesture);
                return (bool)Call("DispatchHotkey", id, new IntPtr(((int)gesture.Key << 16) | (int)gesture.Modifiers))!;
            }
            bool Reject(params MacroBinding[] bindings) => Call("CheckMacroBindings", (IReadOnlyList<MacroBinding>)bindings) is string;
            static IEnumerable<Control> Descendants(Control root) =>
                root.Controls.Cast<Control>().SelectMany(child => Descendants(child).Prepend(child));
        }

        void CheckModel()
        {
            Check(HotkeySettings.Defaults.TryValidate(out var defaults, out _) &&
                defaults == HotkeySettings.Defaults, "Default shortcuts are valid and canonical");

            Check(HotkeyGesture.TryParse(" ctrl + shift + 1 ", out var mode) &&
                mode.Key == Keys.D1 && mode.ToString() == "Ctrl+Shift+1",
                "Shortcut parsing normalizes case, whitespace and number keys");
            Check(mode.Matches(Keys.Control | Keys.Shift | Keys.D1) &&
                !mode.Matches(Keys.Control | Keys.D1) &&
                !mode.Matches(Keys.Control | Keys.Shift | Keys.Alt | Keys.D1) &&
                !mode.Matches(Keys.Control | Keys.Shift | Keys.NumPad1),
                "Shortcut matching requires the exact key and modifier set");

            foreach (var text in new[] { "F6", "Ctrl+Shift+1", "Ctrl+Alt+F13", "Alt+F24" })
            {
                Check(HotkeyGesture.TryParse(text, out var gesture) &&
                    HotkeyGesture.TryParse(gesture.ToString(), out var restored) && restored == gesture,
                    $"Shortcut {text} survives its canonical serialization");
            }
            foreach (var text in new[] { "", "Ctrl+Shift", "Ctrl+F25", "Ctrl+A+B", "Win+F8" })
            {
                Check(!HotkeyGesture.TryParse(text, out _), $"Malformed shortcut '{text}' is rejected");
            }
            Check(!HotkeyGesture.TryFromKeys(Keys.A, out _, out _) &&
                !HotkeyGesture.TryFromKeys(Keys.D1, out _, out _) &&
                !HotkeyGesture.TryFromKeys(Keys.Shift | Keys.A, out _, out _) &&
                !HotkeyGesture.TryFromKeys(Keys.LWin, out _, out _) &&
                !HotkeyGesture.TryFromKeys(Keys.ControlKey, out _, out _) &&
                HotkeyGesture.TryFromKeys(Keys.Control | Keys.Shift | Keys.D1, out _, out _) &&
                HotkeyGesture.TryFromKeys(Keys.F24, out _, out _),
                "Capture accepts function keys or modified keys without binding ordinary typing");

            var duplicate = new HotkeySettings("f6", "F6", "Ctrl+Shift+2", "Ctrl+Shift+3");
            Check(!duplicate.TryValidate(out _, out var duplicateError) && !string.IsNullOrWhiteSpace(duplicateError),
                "Duplicate shortcuts are detected after normalization");
            foreach (var reserved in new[] { "F7", "Ctrl+Shift+F6", "Ctrl+Shift+F12" })
            {
                var invalid = HotkeySettings.Defaults with { Toggle = reserved };
                Check(!invalid.TryValidate(out _, out var error) && !string.IsNullOrWhiteSpace(error),
                    $"Reserved point/emergency shortcut {reserved} cannot be reassigned");
            }
            Check((HotkeySettings.Defaults with { Toggle = "Ctrl+Shift+F7" }).TryValidate(out _, out _),
                "Reserved shortcuts do not incorrectly exclude combinations with different modifiers");
            Check((HotkeySettings.Defaults with { Toggle = "broken" }).Normalize() == HotkeySettings.Defaults,
                "Damaged saved shortcut settings recover to a complete valid default set");
            var serialized = JsonSerializer.Serialize(defaults);
            Check(JsonSerializer.Deserialize<HotkeySettings>(serialized) == defaults,
                "Shortcut settings preserve every binding through JSON");
            var legacy = JsonSerializer.Deserialize<UserPreferences>("{}")!;
            Check(legacy.ToggleHotkey == defaults.Toggle && legacy.SpeedHotkey == defaults.Speed &&
                legacy.RandomHotkey == defaults.Random && legacy.BurstHotkey == defaults.Burst,
                "Settings files from older versions receive all four default shortcuts");
        }

        void CheckRecorder()
        {
            using var box = new HotkeyBox { Value = "F6" };
            var changes = 0;
            box.ValueChanged += (_, _) => changes++;
            box.BeginCapture();
            KeyDown(Keys.Control | Keys.ControlKey);
            Check(box.IsCapturing && box.Value == "F6" && changes == 0,
                "Holding a modifier previews recording without committing a shortcut");
            KeyDown(Keys.A);
            Check(box.IsCapturing && box.Value == "F6" && box.CaptureError.Length > 0 && changes == 0,
                "Invalid typing leaves recording active with an explanatory error");
            var escape = KeyDown(Keys.Escape);
            Check(!box.IsCapturing && box.Value == "F6" && changes == 0 && escape.SuppressKeyPress,
                "Escape cancels shortcut recording without changing the saved value");
            box.BeginCapture();
            var accepted = KeyDown(Keys.Control | Keys.Alt | Keys.F9);
            KeyDown(Keys.Control | Keys.Alt | Keys.F9);
            Check(!box.IsCapturing && box.Value == "Ctrl+Alt+F9" && changes == 1 && accepted.SuppressKeyPress,
                "Recording commits once and repeated keydown cannot change it again");
            box.BeginCapture();
            typeof(HotkeyBox).GetMethod("OnLostFocus", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(box, [EventArgs.Empty]);
            Check(!box.IsCapturing && box.Value == "Ctrl+Alt+F9",
                "Losing focus cancels incomplete shortcut recording");
            box.Enabled = false;
            box.BeginCapture();
            Check(!box.IsCapturing, "A disabled shortcut field cannot start recording");

            KeyEventArgs KeyDown(Keys keys)
            {
                var e = new KeyEventArgs(keys);
                typeof(HotkeyBox).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(box, [e]);
                return e;
            }
        }

        async Task CheckLifecycleAsync()
        {
            var original = (HotkeySettings)Field("_hotkeys");
            var originalMode = (ClickMode)Field("_selectedMode");
            var preferences = (UserPreferences)Field("_preferences");
            var originalLanguage = preferences.Language;
            var originalStartup = preferences.LaunchAtLogin;
            var delay = (NumberBox)Field("_startDelay");
            var limit = (NumberBox)Field("_maxClicks");
            var duration = (NumberBox)Field("_maxDuration");
            var target = (SelectBox)Field("_targetMode");
            var oldDelay = delay.Value;
            var oldLimit = limit.Value;
            var oldDuration = duration.Value;
            var oldTarget = target.SelectedIndex;
            var engine = (ClickEngine)Field("_engine");
            var custom = new HotkeySettings("Ctrl+Alt+Shift+F13", "Ctrl+Alt+Shift+F14",
                "Ctrl+Alt+Shift+F15", "Ctrl+Alt+Shift+F16", "Ctrl+Alt+Shift+F17");
            try
            {
                await (Task)Call("EmergencyStopAsync")!;
                Check(TryApply(custom, out var applyError), "Custom global shortcuts register: " + applyError);
                Check((HotkeySettings)Field("_hotkeys") == custom, "Successful registration commits the complete shortcut set");
                foreach (var (id, mode, text) in new[]
                {
                    (10, ClickMode.Speed, custom.Speed), (11, ClickMode.RandomInterval, custom.Random),
                    (12, ClickMode.Burst, custom.Burst)
                })
                {
                    Check(Dispatch(id, text) && (ClickMode)Field("_selectedMode") == mode,
                        $"Registered shortcut selects {mode} while stopped");
                }
                Check(!Dispatch(10, HotkeySettings.Defaults.Speed) &&
                    (ClickMode)Field("_selectedMode") == ClickMode.Burst,
                    "Queued shortcut messages from an old binding are ignored after reassignment");
                Check(!Dispatch(10, "Ctrl+Alt+F14") && !Dispatch(99, custom.Speed),
                    "Global dispatch rejects incorrect modifiers and unknown IDs");

                Call("SuspendHotkeys");
                Check(!Dispatch(1, custom.Toggle) && !Dispatch(10, custom.Speed) &&
                    !Dispatch(3, "Ctrl+Shift+F6") && !engine.IsRunning,
                    "Settings suspension blocks queued start, mode and emergency shortcut dispatch");
                Check(TryApply(custom, out _) && !Dispatch(1, custom.Toggle) && !engine.IsRunning,
                    "Committing shortcuts inside settings keeps their actions suspended until the dialog closes");
                Call("ResumeHotkeys");
                Check(Dispatch(10, custom.Speed) && (ClickMode)Field("_selectedMode") == ClickMode.Speed,
                    "Closing shortcut settings restores global mode bindings");

                using (var occupied = ReservedShortcut.Create("Ctrl+Alt+Shift+F24"))
                {
                    var conflicting = custom with { Toggle = occupied.Gesture.ToString() };
                    Check(!TryApply(conflicting, out var conflictError) && conflictError.Length > 0,
                        "An occupied global shortcut rejects the proposed set with an explanation");
                    Check((HotkeySettings)Field("_hotkeys") == custom && Dispatch(12, custom.Burst),
                        "Failed registration restores the previous configuration and mode bindings");
                    using var probe = ReservedShortcut.TryCreate(custom.Toggle);
                    Check(probe is null, "Failed registration really restores the previous native toggle binding");
                }
                var preview = custom with { Toggle = "Ctrl+Alt+Shift+F23" };
                Check(Call("CheckHotkeyAvailability", preview) is null && (HotkeySettings)Field("_hotkeys") == custom,
                    "Shortcut availability preview leaves the active configuration unchanged");
                using (var previewReleased = ReservedShortcut.Create(preview.Toggle))
                {
                    Check(true, "Availability preview releases every temporary native registration");
                }

                delay.Value = 0;
                limit.Value = 0;
                duration.Value = 0;
                target.SelectedIndex = (int)TargetMode.Cursor;
                KeyEvent("MainFormKeyDown", custom.Toggle);
                await Task.Delay(30);
                Check(!engine.IsRunning, "Local key handling does not duplicate an already registered global shortcut");

                await (Task)Call("ToggleRunningAsync")!;
                Check(engine.IsRunning, "The lifecycle test starts only the injected fake-input engine");
                var runningMode = (ClickMode)Field("_selectedMode");
                Dispatch(10, custom.Speed);
                Check((ClickMode)Field("_selectedMode") == runningMode &&
                    !(bool)Call("TrySelectMode", ClickMode.RandomInterval)!,
                    "Mode shortcuts and shared mode selection are guarded during an active session");
                await (Task)Call("EmergencyStopAsync")!;

                delay.Value = 1;
                var countdown = (Task)Call("ToggleRunningAsync")!;
                await Task.Delay(30);
                Check(FieldOrNull("_countdownCancellation") is not null, "Countdown begins before the fake-input session");
                Dispatch(10, custom.Speed);
                Check((ClickMode)Field("_selectedMode") == runningMode &&
                    !(bool)Call("TrySelectMode", ClickMode.RandomInterval)!,
                    "Mode shortcuts and shared mode selection are guarded during countdown");
                await (Task)Call("EmergencyStopAsync")!;
                await countdown;
                Check(!engine.IsRunning && FieldOrNull("_countdownCancellation") is null,
                    "Emergency cancellation leaves no delayed session behind");

                delay.Value = 0;
                Call("SuspendHotkeys");
                using (var occupied = ReservedShortcut.Create(custom.Toggle))
                {
                    Call("ResumeHotkeys");
                    Check(!(bool)Field("_toggleHotKeyRegistered") && !Dispatch(1, custom.Toggle),
                        "An unavailable binding is honestly marked local and ignores global messages");
                    Check(Call("CheckHotkeyAvailability", custom) is null,
                        "Unchanged shortcuts allow startup settings even when a shortcut is occupied");
                    main.ApplyAppPreferences(new AppPreferences(preferences.Language, true, false, custom));
                    Check(preferences.LaunchAtLogin && !(bool)Field("_toggleHotKeyRegistered"),
                        "Applying startup settings preserves an unchanged local shortcut fallback");
                    KeyEvent("MainFormKeyUp", custom.Toggle);
                    KeyEvent("MainFormKeyDown", custom.Toggle);
                    await WaitForAsync(() => engine.IsRunning);
                    KeyEvent("MainFormKeyDown", custom.Toggle);
                    await Task.Delay(40);
                    Check(engine.IsRunning, "Local shortcut fallback ignores keyboard autorepeat");
                    KeyEvent("MainFormKeyUp", custom.Toggle);
                    KeyEvent("MainFormKeyDown", custom.Toggle);
                    await WaitForAsync(() => !engine.IsRunning);
                    KeyEvent("MainFormKeyDown", custom.Toggle);
                    await Task.Delay(40);
                    Check(!engine.IsRunning, "A repeated stop key cannot restart the session until released");
                    KeyEvent("MainFormKeyUp", custom.Toggle);
                }
                Call("SuspendHotkeys");
                Call("ResumeHotkeys");
                Check((bool)Field("_toggleHotKeyRegistered"), "A released shortcut can register again after settings close");
                foreach (var language in new[] { "en", "ru" })
                {
                    main.SetLanguage(language);
                    Check(((PrimaryButton)Field("_startButton")).HotKeyHint == custom.Toggle,
                        $"The start button shows the customized shortcut in {language}");
                }
            }
            finally
            {
                await (Task)Call("EmergencyStopAsync")!;
                if ((bool)Field("_hotkeysSuspended")) Call("ResumeHotkeys");
                TryApply(original, out _);
                preferences.LaunchAtLogin = originalStartup;
                delay.Value = oldDelay;
                limit.Value = oldLimit;
                duration.Value = oldDuration;
                target.SelectedIndex = oldTarget;
                Call("TrySelectMode", originalMode);
                main.SetLanguage(originalLanguage);
            }

            bool TryApply(HotkeySettings settings, out string error)
            {
                object?[] args = [settings, string.Empty];
                var applied = (bool)typeof(MainForm).GetMethod("TryApplyHotkeySettings", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(main, args)!;
                error = (string)args[1]!;
                return applied;
            }
            bool Dispatch(int id, string shortcut)
            {
                if (!HotkeyGesture.TryParse(shortcut, out var gesture)) throw new InvalidOperationException(shortcut);
                var lParam = new IntPtr(((int)gesture.Key << 16) | (int)gesture.Modifiers);
                return (bool)Call("DispatchHotkey", id, lParam)!;
            }
            void KeyEvent(string method, string shortcut)
            {
                HotkeyGesture.TryParse(shortcut, out var gesture);
                var data = gesture.Key
                    | ((gesture.Modifiers & HotkeyGesture.Control) != 0 ? Keys.Control : Keys.None)
                    | ((gesture.Modifiers & HotkeyGesture.Alt) != 0 ? Keys.Alt : Keys.None)
                    | ((gesture.Modifiers & HotkeyGesture.Shift) != 0 ? Keys.Shift : Keys.None);
                Call(method, main, new KeyEventArgs(data));
            }
        }

        object Field(string name) => FieldOrNull(name)!;
        object? FieldOrNull(string name) => typeof(MainForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(main);
        object? Call(string name, params object[] args)
        {
            try
            {
                return typeof(MainForm).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, args);
            }
            catch (TargetInvocationException exception) when (exception.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }
        }

        void Check(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
            report.Add("PASS " + message);
        }
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10);
        if (!condition()) throw new InvalidOperationException("Shortcut action did not complete before timeout");
    }

    // Reserve on another thread so Windows reports a real competing owner. No input is generated.
    private sealed class ReservedShortcut : IDisposable
    {
        private readonly ManualResetEventSlim _ready = new();
        private readonly ManualResetEventSlim _release = new();
        private readonly Thread _thread;
        private bool _registered;
        private bool _disposed;
        public HotkeyGesture Gesture { get; }

        private ReservedShortcut(HotkeyGesture gesture)
        {
            Gesture = gesture;
            _thread = new Thread(() =>
            {
                _registered = NativeInterop.RegisterHotKey(IntPtr.Zero, 901, gesture.Modifiers | 0x4000, (uint)gesture.Key);
                _ready.Set();
                _release.Wait();
                if (_registered) NativeInterop.UnregisterHotKey(IntPtr.Zero, 901);
            }) { IsBackground = true, Name = "Hotkey conflict diagnostic" };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            if (!_ready.Wait(TimeSpan.FromSeconds(5)))
            {
                Dispose();
                throw new TimeoutException("Native shortcut reservation timed out");
            }
        }

        public static ReservedShortcut Create(string shortcut) => TryCreate(shortcut)
            ?? throw new InvalidOperationException("Diagnostic shortcut is already occupied: " + shortcut);

        public static ReservedShortcut? TryCreate(string shortcut)
        {
            if (!HotkeyGesture.TryParse(shortcut, out var gesture)) throw new ArgumentException(shortcut);
            var reservation = new ReservedShortcut(gesture);
            if (reservation._registered) return reservation;
            reservation.Dispose();
            return null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _release.Set();
            if (_thread.Join(TimeSpan.FromSeconds(5)))
            {
                _ready.Dispose();
                _release.Dispose();
            }
        }
    }
}
