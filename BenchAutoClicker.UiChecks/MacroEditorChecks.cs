using System.Reflection;
using BenchAutoClicker;

internal static class MacroEditorChecks
{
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
            void Call(string name, params object[] values) => typeof(MacroEditorForm).GetMethod(name,
                BindingFlags.Instance | BindingFlags.NonPublic, values.Select(value => value.GetType()).ToArray())!.Invoke(editor, values);
            void Check(bool condition, string name)
            {
                if (!condition) throw new InvalidOperationException(name);
                report.Add("PASS " + name);
            }

            var status = (Label)Field("_status");
            var text = (TextBox)Field("_editor");
            var list = (ListBox)Field("_list");
            Check(list.Items.Count == 1 && editor.SelectedMacro is not null && status.Text.StartsWith('✓'),
                "Macro editor seeds a valid example into an empty library");
            checkLayout(editor);
            Check(true, "Macro editor controls fit inside the window");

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

            Call("CreateMacro");
            Check(list.Items.Count == 2 && library.List().Count == 2 && text.Text.Length == 0,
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
