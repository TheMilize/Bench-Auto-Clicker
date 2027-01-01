using System.Reflection;
using BenchAutoClicker;

internal static class MacroEditorChecks
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);

    private static void SelectRows(ListBox list, int first, int last)
    {
        list.ClearSelected();
        for (var index = first; index <= last && index < list.Items.Count; index++) list.SetSelected(index, true);
    }

    private static async Task PressF8Async()
    {
        keybd_event(0x77, 0, 0, UIntPtr.Zero);
        keybd_event(0x77, 0, 2, UIntPtr.Zero);
        for (var index = 0; index < 10; index++)
        {
            await Task.Delay(30);
            Application.DoEvents();
        }
    }

    public static async Task RunAsync(string folder, List<string> report, Action<Control> checkLayout)
    {
        var directory = Path.Combine(Path.GetTempPath(), "bench-editor-checks-" + Guid.NewGuid().ToString("N"));
        var library = new MacroLibrary(directory);
        var editor = new MacroEditorForm(library, null, recordMoves: false, recordTiming: true, startRecording: false);
        try
        {
            editor.Show();
            Application.DoEvents();
            await Task.Delay(100);
            object Field(string name) => typeof(MacroEditorForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(editor)!;
            void Call(string name, params object[] values) => typeof(MacroEditorForm)
                .GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
                .Single(method => method.Name == name && method.GetParameters().Length == values.Length)
                .Invoke(editor, values);
            void Check(bool condition, string name)
            {
                if (!condition) throw new InvalidOperationException(name);
                report.Add("PASS " + name);
            }

            // Playback lands on the exact pixel everywhere on the desktop (all monitors).
            var original = Cursor.Position;
            try
            {
                var input = new NativeMacroInput();
                var desktop = SystemInformation.VirtualScreen;
                var misses = new List<string>();
                foreach (var point in new[]
                         {
                             new Point(desktop.Left, desktop.Top), new Point(desktop.Right - 1, desktop.Bottom - 1),
                             new Point(desktop.Left + desktop.Width / 2, desktop.Top + desktop.Height / 2),
                             new Point(desktop.Left + 1, desktop.Top + 3), new Point(desktop.Left + 333, desktop.Top + 517),
                             new Point(desktop.Right - 2, desktop.Top + 1)
                         })
                {
                    if (!Screen.AllScreens.Any(screen => screen.Bounds.Contains(point))) continue;
                    input.MoveTo(point);
                    await Task.Delay(30);
                    if (input.GetCursor() != point) misses.Add($"{point} → {input.GetCursor()}");
                }
                Check(misses.Count == 0, "Playback moves the cursor to the exact pixel " + string.Join("; ", misses));
            }
            finally
            {
                Cursor.Position = original;
            }

            var status = (Label)Field("_status");
            var text = (TextBox)Field("_editor");
            var list = (ListBox)Field("_list");
            Check(list.Items.Count == 1 && editor.SelectedMacro is not null && status.Text.StartsWith('✓'),
                "Macro editor seeds a valid example into an empty library");
            checkLayout(editor);
            Check(true, "Macro editor controls fit inside the window");

            var steps = (ListBox)Field("_steps");
            var stepsPanel = (Control)Field("_stepsPanel");
            Check(stepsPanel.Visible && !text.Visible && steps.Items.Count > 0,
                "Macro editor opens in the visual step view");
            using (var bitmap = new Bitmap(editor.Width, editor.Height))
            {
                editor.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                bitmap.Save(Path.Combine(folder, "macro-editor-steps.png"));
            }

            text.Text = "repeat 2\r\n    key A\r\n    wait 100\r\nend\r\nkey B";
            Call("RefreshSteps", 0);
            Check(steps.Items.Count == 5 && steps.SelectedIndex == 0, "Step view lists one row per command");
            steps.ClearSelected();
            steps.SelectedIndex = 2;
            Call("MoveStep", -1);
            Check(text.Text == "repeat 2\r\n    wait 100\r\n    key A\r\nend\r\nkey B" && steps.SelectedIndex == 1,
                "Step up moves the command and keeps it selected");
            steps.ClearSelected();
            steps.SelectedIndex = 4;
            Call("DuplicateStep");
            Check(text.Text.EndsWith("key B\r\nkey B", StringComparison.Ordinal) && steps.SelectedIndex == 5,
                "Step copy duplicates the command below");
            Call("DeleteStep");
            Check(text.Text == "repeat 2\r\n    wait 100\r\n    key A\r\nend\r\nkey B", "Step delete removes the command");
            steps.ClearSelected();
            steps.SelectedIndex = 1;
            Call("InsertLines", "click");
            Check(text.Text == "repeat 2\r\n    wait 100\r\n    click\r\n    key A\r\nend\r\nkey B" && steps.SelectedIndex == 2,
                "Step view inserts after the selected step with the block indent");
            // Copy a selection inside the block and paste it into another macro.
            Call("RefreshSteps", 0);
            steps.ClearSelected();
            steps.SetSelected(1, true);
            steps.SetSelected(3, true);
            Call("CopySteps");
            Check(Clipboard.GetText() == "wait 100\r\nclick\r\nkey A", "Copy puts the selected steps on the clipboard without block indent");
            steps.ClearSelected();
            steps.SetSelected(3, true);
            steps.SetSelected(5, true);
            Call("CopySteps");
            Check(Clipboard.GetText() == "repeat 2\r\n    wait 100\r\n    click\r\n    key A\r\nend\r\nkey B",
                "A selection that leaves a block copies the whole block");
            var source = editor.SelectedMacro!;
            Call("Save");
            Call("CreateMacro");
            var target = editor.SelectedMacro!;
            Call("PasteSteps");
            Check(target != source && text.Text == Clipboard.GetText() && steps.SelectedIndices.Count == 6,
                "Paste inserts copied steps into another macro and selects them");
            steps.ClearSelected();
            steps.SelectedIndex = 0;
            Call("PasteSteps");
            Check(text.Text.StartsWith("repeat 2\r\n    repeat 2\r\n        wait 100", StringComparison.Ordinal),
                "Paste after a block opener goes inside the block with its indent");
            Call("SelectAllSteps");
            Check(steps.SelectedIndices.Count == steps.Items.Count, "Ctrl+A selects every step");
            Call("CutSteps");
            Check(text.Text.Length == 0 && Clipboard.GetText().Contains("repeat 2", StringComparison.Ordinal), "Cut moves the steps to the clipboard");

            Call("InsertMacro", source, false);
            Check(text.Text.StartsWith("#", StringComparison.Ordinal) && text.Text.Contains(source, StringComparison.Ordinal) &&
                  text.Text.EndsWith("key B", StringComparison.Ordinal), "Another macro can be inserted as a copy of its steps");
            steps.ClearSelected();
            steps.SelectedIndex = 0;
            Call("InsertMacro", source, true);
            Check(text.Text.Split("\r\n")[1] == "call \"" + source + "\"", "Another macro can be inserted as a call");
            Call("InsertMacro", target, true);
            Check(!text.Text.Contains("call \"" + target + "\"", StringComparison.Ordinal), "A macro cannot call itself");
            Call("Save");

            using (var bitmap = new Bitmap(editor.Width, editor.Height))
            {
                SelectRows(steps, 2, 4);
                editor.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                bitmap.Save(Path.Combine(folder, "macro-editor-multiselect.png"));
            }

            text.Text = "key A\r\nbogus";
            Call("RefreshSteps", new object?[] { null }!);
            Check(((IReadOnlyList<MacroStep>)Field("_stepItems"))[1].Error is not null, "Step view marks the broken step");

            foreach (var (line, image) in new[] { ("hold W 1.5s", "macro-step-hold.png"), ("click right 10 20 x2", "macro-step-click.png"), ("repeat 3", "macro-step-repeat.png") })
            {
                using var form = new MacroStepForm(line, "Step 1");
                form.Show(editor);
                Application.DoEvents();
                checkLayout(form);
                Check(Math.Abs(form.ClientSize.Width * 96 / form.DeviceDpi - 560) <= 2, $"The step window grows with the screen scale: {form.ClientSize} at {form.DeviceDpi} DPI");
                var preview = (Label)typeof(MacroStepForm).GetField("_preview", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
                Check(preview.Text == line, "Step editor rebuilds the step: " + line);
                using var bitmap = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                bitmap.Save(Path.Combine(folder, image));
                form.Close();
            }

            // F8 starts recording (with a countdown when pressed in the editor; F8 again skips it).
            Check((bool)Field("_recordHotkey"), "Editor registers F8 to start recording");
            editor.Activate();
            await PressF8Async();
            // In the editor F8 starts the countdown; if Windows kept another window in front, it records at once.
            Check(Field("_countdown") is not null ||
                  typeof(MacroEditorForm).GetField("_recorder", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(editor) is MacroHookRecorder { IsRecording: true },
                "F8 starts recording");
            await PressF8Async();
            await Task.Delay(300);
            Application.DoEvents();
            var recorder = typeof(MacroEditorForm).GetField("_recorder", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(editor) as MacroHookRecorder;
            Check(recorder is { IsRecording: true } && editor.WindowState == FormWindowState.Normal && editor.Visible,
                "Second F8 starts recording at once and the editor stays visible");
            Check(!(bool)Field("_recordHotkey") && status.Text.Contains("F8", StringComparison.Ordinal),
                "While recording F8 belongs to the recorder and the status shows a live counter");
            Call("FinishRecording");
            Check(recorder is { IsRecording: false } && (bool)Field("_recordHotkey"), "After recording F8 is ready to start again");

            Call("ShowSteps", false);
            Check(!stepsPanel.Visible && text.Visible, "Text view switches back to the script");

            text.Text = "repeat 2\r\n    key A\r\nend";
            Call("ValidateScript", true);
            Check(status.Text.StartsWith('✓') && status.ForeColor == Theme.Green, "Macro editor reports a valid script");

            text.Text = "key A\r\nbogus";
            Call("ValidateScript", true);
            Check(status.Text.StartsWith('✕') && (int)Field("_errorLine") == 2, "Macro editor points to the failing line");

            text.Text = "key A";
            text.SelectionStart = text.TextLength;
            Call("InsertLines", "wait 100");
            Check(text.Text == "key A\r\nwait 100", "Inserted commands go below the current line");

            Call("Save");
            Check(library.Load(editor.SelectedMacro!) == "key A\r\nwait 100", "Save writes the script to the library");

            using (var bitmap = new Bitmap(editor.Width, editor.Height))
            {
                editor.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                bitmap.Save(Path.Combine(folder, "macro-editor.png"));
            }

            var before = library.List().Count;
            Call("CreateMacro");
            Check(list.Items.Count == before + 1 && library.List().Count == before + 1 && text.Text.Length == 0,
                "New creates and selects an empty macro");

            CheckUndo();
            CheckDialogs();

            // A recorded mouse path easily has thousands of steps: editing them must not freeze the window.
            Call("CreateMacro");
            Call("ShowSteps", true);
            text.Text = string.Join("\r\n", Enumerable.Range(0, 6000).Select(index => $"wait {index + 1}"));
            Call("RefreshSteps", 0);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Call("SelectAllSteps");
            Check(steps.SelectedIndices.Count == 6000, "Ctrl+A selects every step of a long macro");
            Call("SelectLines", 3000, 3002);
            var top = steps.TopIndex;
            Call("MoveStep", 1);
            await Task.Delay(600); // Longer than the delayed validation after a change.
            Check(Selection().SequenceEqual([3001, 3002, 3003]) && Math.Abs(steps.TopIndex - top) <= 1,
                $"A moved group of steps stays selected and in place: {string.Join(", ", Selection())}, top {top} → {steps.TopIndex}");
            Call("MoveStep", 1);
            Check(Selection().SequenceEqual([3002, 3003, 3004]) && text.Lines[3001] == "wait 3005" && text.Lines[3002] == "wait 3001",
                "The same group can be moved again");
            Call("DuplicateStep");
            Check(steps.Items.Count == 6003 && Selection().SequenceEqual([3005, 3006, 3007]), "Copies of a group are selected");
            Call("SelectLines", 10, 10);
            Call("DeleteStep");
            Check(steps.Items.Count == 6002 && Selection().SequenceEqual([10]) && steps.GetItemText(steps.Items[10]) == MacroSteps.Describe("wait 12").Title + ", " + MacroSteps.Describe("wait 12").Detail,
                "Every row tells its own step after a removal");
            Press(Keys.Control | Keys.Z);
            Press(Keys.Control | Keys.Z);
            Check(steps.Items.Count == 6000 && Selection().SequenceEqual([3002, 3003, 3004]) && text.Lines[10] == "wait 11",
                "Undo returns steps to a long macro");
            Check(clock.Elapsed < TimeSpan.FromSeconds(5), $"Editing 6000 steps is quick: {clock.ElapsedMilliseconds} ms");
            text.Text = "key A";
            Call("RefreshSteps", 0);
            Check(steps.Items.Count == 1 && Selection().SequenceEqual([0]), "The list shrinks with the script");
            Call("Save");
            int[] Selection() => steps.SelectedIndices.Cast<int>().ToArray();

            void Press(Keys keys) => typeof(MacroEditorForm).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(editor, [new Message(), keys]);

            // Runs something that opens a window and waits for it; the window is answered here.
            void Answer(Action action, Action<Form> answer)
            {
                using var timer = new System.Windows.Forms.Timer { Interval = 20 };
                timer.Tick += (_, _) =>
                {
                    if (Application.OpenForms.Cast<Form>().LastOrDefault(form => form.Modal) is not { } dialog) return;
                    timer.Stop();
                    answer(dialog);
                };
                timer.Start();
                action();
                Check(!timer.Enabled, "A window was opened and answered");
            }

            void CheckDialogs()
            {
                Call("ShowSteps", true);
                Call("CreateMacro");
                var name = editor.SelectedMacro!;
                Answer(() => Call("InsertLines", "wait 500", true), dialog =>
                {
                    Controls(dialog).OfType<TextBox>().First().Text = "750";
                    typeof(MacroStepForm).GetMethod("Accept", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(dialog, null);
                });
                Check(text.Text == "wait 750", "A new step opens its editor: " + text.Text);
                Press(Keys.Control | Keys.Z);
                Check(text.Text.Length == 0 && !((RoundedButton)Field("_undoButton")).Enabled, "One undo removes a step that was added and filled in");
                Press(Keys.Control | Keys.Y);
                Check(text.Text == "wait 750", "One redo brings it back filled in");
                Call("Save");

                // “No” leaves the file alone, and the changes can still be taken back after a second thought.
                Call("InsertLines", "key Z");
                var boxes = new HashSet<IntPtr>();
                var other = list.Items.Cast<string>().First(item => item != name);
                using (var closer = new System.Threading.Timer(_ => HotkeyChecks.CloseMessageBoxes(boxes, button: 7), null, 100, 100))
                {
                    list.SelectedItem = other;
                }
                Check(boxes.Count == 1 && editor.SelectedMacro == other && library.Load(name) == "wait 750", "Changes that are not saved stay out of the file");
                list.SelectedItem = name;
                Check(text.Text == "wait 750" && !(bool)Field("_dirty"), "The saved version opens again");
                Press(Keys.Control | Keys.Z);
                Check(text.Text == "wait 750\r\nkey Z" && (bool)Field("_dirty"), "Undo returns changes that were not saved");
                Call("Save");

                library.Save("Caller", "key A\r\ncall \"" + name.ToUpperInvariant() + "\" // twice");
                Answer(() => Call("RenameMacro"), dialog =>
                {
                    checkLayout(dialog);
                    Check(Math.Abs(dialog.ClientSize.Width * 96 / dialog.DeviceDpi - 380) <= 2, $"The name window grows with the screen scale: {dialog.ClientSize} at {dialog.DeviceDpi} DPI");
                    Save(dialog, "macro-name.png");
                    Controls(dialog).OfType<TextBox>().Single().Text = "Renamed here";
                    dialog.DialogResult = DialogResult.OK;
                });
                Check(editor.SelectedMacro == "Renamed here" && library.Load("Caller") == "key A\r\ncall \"Renamed here\" // twice" &&
                    status.Text.Contains("Caller", StringComparison.Ordinal), "Renaming a macro updates the calls to it and says where: " + status.Text);
                Press(Keys.Control | Keys.Z);
                Check(text.Text == "wait 750", "A renamed macro keeps its undo history");
                Call("Save");

                Answer(() => Call("ShowHelp"), dialog =>
                {
                    checkLayout(dialog);
                    Check(Math.Abs(dialog.ClientSize.Width * 96 / dialog.DeviceDpi - 720) <= 2, $"Help grows with the screen scale: {dialog.ClientSize} at {dialog.DeviceDpi} DPI");
                    Save(dialog, "macro-help.png");
                    dialog.Close();
                });

                // Windows Forms scales the fonts on another monitor, but neither the rows nor the fonts made while drawing.
                var steps = (ListBox)Field("_steps");
                foreach (var screen in Screen.AllScreens.Append(Screen.AllScreens[0]))
                {
                    editor.Location = screen.WorkingArea.Location + new Size(20, 20);
                    Application.DoEvents();
                    using var drawn = Theme.DrawingFont(steps, "Segoe UI", 9.4F); // The size of the list's own font.
                    Check(Math.Abs(steps.ItemHeight - 34 * steps.DeviceDpi / 96F) <= 1 && Math.Abs(list.ItemHeight - 28 * list.DeviceDpi / 96F) <= 1 &&
                        Math.Abs(drawn.Size - steps.Font.Size) < 0.1F,
                        $"Rows and their text fit a monitor with {editor.DeviceDpi} DPI: {steps.ItemHeight}, {list.ItemHeight}, {drawn.Size:0.0} pt");
                }
            }

            void Save(Form window, string file)
            {
                using var bitmap = new Bitmap(window.Width, window.Height);
                window.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                bitmap.Save(Path.Combine(folder, file));
            }

            static IEnumerable<Control> Controls(Control parent) =>
                parent.Controls.Cast<Control>().SelectMany(child => Controls(child).Prepend(child));

            void CheckUndo()
            {
                var undo = (RoundedButton)Field("_undoButton");
                var redo = (RoundedButton)Field("_redoButton");
                bool Dirty() => (bool)Field("_dirty");
                const string script = "key A\r\nrepeat 2\r\n    wait 100\r\n    wait 150\r\nend\r\nkey B";
                Call("CreateMacro");
                var first = editor.SelectedMacro!;
                Call("ShowSteps", true);
                Check(!undo.Enabled && !redo.Enabled, "A new macro has nothing to undo");
                text.Text = script;
                Call("RecordChange", null!, null!);
                Call("RefreshSteps", 0);
                Call("Save");

                Call("SelectLines", 3, 3);
                Call("DeleteStep");
                const string deleted = "key A\r\nrepeat 2\r\n    wait 100\r\nend\r\nkey B";
                Check(text.Text == deleted && status.Text.Contains("Ctrl+Z", StringComparison.Ordinal) && undo.Enabled && Dirty(),
                    "Deleting a step tells how to bring it back");
                Call("SelectLines", 0, 0);
                Call("MoveStep", 1);
                const string moved = "repeat 2\r\n    key A\r\n    wait 100\r\nend\r\nkey B";
                Check(text.Text == moved, "A step moves down into the block");
                Call("SelectLines", 0, 3);
                Call("CutSteps");
                Check(text.Text == "key B", "Cut removes the block");
                Press(Keys.Control | Keys.Z);
                Check(text.Text == moved && Selection().SequenceEqual([0, 1, 2, 3]),
                    "Ctrl+Z returns the cut block and selects it: " + string.Join(", ", Selection()));
                undo.PerformClick();
                Check(text.Text == deleted && Selection().SequenceEqual([0]), "The undo button moves a step back to its place");
                Press(Keys.Control | Keys.Z);
                Check(text.Text == script && Selection().SequenceEqual([3]) && !Dirty() && redo.Enabled,
                    "Undoing everything since the last save leaves nothing to save");
                Press(Keys.Control | Keys.Y);
                Press(Keys.Control | Keys.Shift | Keys.Z);
                Check(text.Text == moved && Selection().SequenceEqual([1]) && Dirty(), "Redo repeats the undone changes");
                Press(Keys.Control | Keys.Z);
                Call("DuplicateStep");
                Check(!redo.Enabled && text.Text.StartsWith("key A\r\nkey A\r\n", StringComparison.Ordinal), "A new change ends redo");
                using (var bitmap = new Bitmap(editor.Width, editor.Height))
                {
                    Call("DeleteStep");
                    editor.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                    bitmap.Save(Path.Combine(folder, "macro-editor-undo.png"));
                    Press(Keys.Control | Keys.Z);
                }

                // Text that is being typed belongs to the same history.
                Call("ShowSteps", false);
                text.Text = deleted;
                Call("RecordChange", null!, null!);
                text.Select(text.Text.IndexOf("key A", StringComparison.Ordinal) + 5, 0);
                text.SelectedText = "\r\nkey C";
                Call("InsertLines", "wait 5");
                Check(text.Text.StartsWith("key A\r\nkey C\r\nwait 5\r\nrepeat", StringComparison.Ordinal), "Typed text and an inserted command");
                Press(Keys.Control | Keys.Z);
                Check(text.Text.StartsWith("key A\r\nkey C\r\nrepeat", StringComparison.Ordinal), "Undo in the text view removes the inserted command");
                Press(Keys.Control | Keys.Z);
                Check(text.Text == deleted && text.SelectionStart is >= 5 and <= 7 && text.SelectionLength == 0,
                    $"Undo in the text view removes the typed text and leaves the cursor there: {text.SelectionStart}");
                text.Select(5, 0);
                text.SelectedText = "\r\nkey D";
                Call("ShowSteps", true);
                Check(steps.Items.Count == 6, "Typed text shows as steps");
                Press(Keys.Control | Keys.Z);
                Check(text.Text == deleted && steps.Items.Count == 5 && Selection().SequenceEqual([1]), "Text typed in the other view can be undone in the step list");

                // Steps moved from one macro to another return to the first one.
                Call("SelectLines", 4, 4);
                Call("CutSteps");
                Call("Save");
                Call("CreateMacro");
                var second = editor.SelectedMacro!;
                Call("PasteSteps");
                Check(text.Text == "key B", "Steps move to another macro");
                Press(Keys.Control | Keys.Z);
                Check(text.Text.Length == 0 && !Dirty() && !undo.Enabled, "Undo empties the new macro");
                list.SelectedItem = first;
                Check(editor.SelectedMacro == first && undo.Enabled, "The first macro still has its changes");
                Press(Keys.Control | Keys.Z);
                Check(text.Text == deleted && Selection().SequenceEqual([4]), "Undo brings the moved steps back to the first macro");
                Call("Save");
                list.SelectedItem = second;
            }
        }
        finally
        {
            editor.Close();
            editor.Dispose();
            try { Directory.Delete(directory, true); } catch { }
        }
    }
}
