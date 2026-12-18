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
        }
        finally
        {
            editor.Close();
            editor.Dispose();
            try { Directory.Delete(directory, true); } catch { }
        }
    }
}
