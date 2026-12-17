using System.Reflection;
using BenchAutoClicker;

/// <summary>Typing and stepping in number fields, including the "0 = ∞" limit fields.</summary>
internal static class NumberInputChecks
{
    public static void Run(MainForm main, List<string> report)
    {
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
            report.Add("PASS " + name);
        }

        var duration = (NumberBox)Field(main, "_maxDuration");
        var original = duration.Value;
        var editor = (TextBox)typeof(NumberBox).GetField("_editor", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(duration)!;
        try
        {
            duration.Value = 30;
            duration.FocusEditor();
            Application.DoEvents();
            editor.Text = string.Empty;
            duration.Commit();
            Check(duration.Value == 0 && editor.Text == "∞", "Clearing a limit field returns it to ∞");

            duration.Value = 25;
            duration.Step(-1);
            duration.Step(-1);
            duration.Step(-1);
            Check(duration.Value == 0 && editor.Text == "∞", "Stepping a focused limit field down shows ∞, not 0");

            editor.Text = "∞45";
            duration.Commit();
            Check(duration.Value == 45, "Typing next to ∞ keeps the typed number");
            editor.Text = "90 с";
            duration.Commit();
            Check(duration.Value == 90, "A number with its unit is accepted");
            editor.Text = "∞";
            duration.Commit();
            Check(duration.Value == 0, "Typing ∞ sets no limit");
            editor.Text = "abc";
            duration.Commit();
            Check(duration.Value == 0 && editor.Text == "∞", "Invalid text restores the previous value");
        }
        finally
        {
            duration.Value = original;
            main.ActiveControl = null;
        }

        var minimum = (NumberBox)Field(main, "_randomMinimum");
        var maximum = (NumberBox)Field(main, "_randomMaximum");
        var (min0, max0) = (minimum.Value, maximum.Value);
        minimum.Value = 2;
        maximum.Value = 5;
        minimum.Value = 9;
        var raised = maximum.Value == 9;
        maximum.Value = 4;
        var lowered = minimum.Value == 4;
        maximum.Value = Math.Max(max0, 0.1m);
        minimum.Value = min0;
        maximum.Value = max0;
        Check(raised && lowered, "Random minimum and maximum never cross");
    }

    private static object Field(MainForm main, string name) =>
        typeof(MainForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;
}
