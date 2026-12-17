using BenchAutoClicker;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Xml;

internal static class StartupTaskChecks
{
    private const string TaskNamespace = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    public static void Run(string folder, List<string> report)
    {
        var testId = Guid.NewGuid().ToString("N");
        var taskName = "BenchAutoClicker-Checks-" + testId;
        var runKeyPath = @"Software\BenchAutoClicker.StartupChecks-" + testId;
        var directory = Path.GetFullPath(Path.Combine(folder, "startup task " + testId));
        Directory.CreateDirectory(directory);
        var executable = Path.Combine(directory, "Bench Auto Clicker.exe");
        var missingExecutable = Path.Combine(directory, "Missing.exe");
        // Registration checks never run the action or produce mouse input.
        File.WriteAllBytes(executable, [0x4D, 0x5A]);
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value ?? throw new InvalidOperationException("The test user has no SID.");
        var objects = new List<object>();
        object? taskFolder = null;
        try
        {
            var serviceType = Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!;
            dynamic service = Activator.CreateInstance(serviceType)!;
            objects.Add(service);
            service.Connect(null, null, null, null);
            taskFolder = service.GetFolder("\\");
            objects.Add(taskFolder);
            dynamic definition = WindowsStartup.CreateTaskDefinition(service, executable, sid, objects);
            var xml = (string)definition.XmlText;
            var document = Load(xml);

            Check(Text(document, "/Task/Triggers/LogonTrigger/Delay") == "PT15S",
                "Startup waits 15 seconds after user sign-in");
            Check(Text(document, "/Task/Principals/Principal/LogonType") == "InteractiveToken" &&
                Text(document, "/Task/Principals/Principal/RunLevel") is "" or "LeastPrivilege",
                "Startup uses the signed-in user's ordinary interactive token");
            Check(Text(document, "/Task/Actions/Exec/Command") == executable &&
                Text(document, "/Task/Actions/Exec/Arguments") == "--startup" &&
                Text(document, "/Task/Actions/Exec/WorkingDirectory") == directory,
                "The startup action retains a spaced executable path, arguments and working directory");
            Check(Text(document, "/Task/Settings/MultipleInstancesPolicy") == "IgnoreNew" &&
                IsBoolean(document, "/Task/Settings/StartWhenAvailable", true, false) &&
                IsBoolean(document, "/Task/Settings/AllowStartOnDemand", true, true),
                "Startup permits delayed and demand starts while ignoring duplicate instances");
            Check(IsBoolean(document, "/Task/Settings/DisallowStartIfOnBatteries", false, false) &&
                IsBoolean(document, "/Task/Settings/StopIfGoingOnBatteries", false, false) &&
                IsBoolean(document, "/Task/Settings/RunOnlyIfIdle", false, true) &&
                IsBoolean(document, "/Task/Settings/RunOnlyIfNetworkAvailable", false, true),
                "Startup has no battery, idle or network prerequisite");
            Check(Text(document, "/Task/Settings/ExecutionTimeLimit") == "PT0S" &&
                Text(document, "/Task/Settings/RestartOnFailure/Interval") == "PT1M" &&
                Text(document, "/Task/Settings/RestartOnFailure/Count") == "3" &&
                Count(document, "/Task/Triggers/LogonTrigger/Repetition") == 0,
                "Startup retries failures three times with no runtime limit or perpetual relaunch trigger");
            Check(Count(document, "/Task/Triggers/*") == 1 && Count(document, "/Task/Actions/*") == 1,
                "The task contains one logon trigger and one executable action");

            Check(WindowsStartup.MatchesTask(xml, true, executable, sid),
                "The generated task passes readback verification");
            Check(!WindowsStartup.MatchesTask(xml, false, executable, sid),
                "An externally disabled task is reported as disabled");
            Check(!WindowsStartup.MatchesTask(xml, true, missingExecutable, sid),
                "Readback verification rejects a different executable path");
            Check(!WindowsStartup.MatchesTask(xml, true, executable, "S-1-5-21-1-2-3-9999"),
                "Readback verification rejects another user");
            var changedArguments = Load(xml);
            Select(changedArguments, "/Task/Actions/Exec/Arguments")!.InnerText = "--other";
            Check(!WindowsStartup.MatchesTask(changedArguments.OuterXml, true, executable, sid),
                "Readback verification rejects altered startup arguments");
            var disabledTrigger = Load(xml);
            Select(disabledTrigger, "/Task/Triggers/LogonTrigger/Enabled")!.InnerText = "false";
            Check(!WindowsStartup.MatchesTask(disabledTrigger.OuterXml, true, executable, sid),
                "An enabled task with a disabled logon trigger cannot appear enabled");
            var changedDirectory = Load(xml);
            Select(changedDirectory, "/Task/Actions/Exec/WorkingDirectory")!.InnerText = Path.GetTempPath();
            Check(!WindowsStartup.MatchesTask(changedDirectory.OuterXml, true, executable, sid),
                "Readback verification rejects an incorrect working directory");
            Check(!WindowsStartup.MatchesTask("<Task", true, executable, sid),
                "Malformed task XML cannot appear enabled");

            using var legacy = Registry.CurrentUser.CreateSubKey(runKeyPath, writable: true)
                ?? throw new InvalidOperationException("Could not create the isolated startup test key.");
            legacy.SetValue("UnrelatedApplication", "preserved");
            Check(!WindowsStartup.ReadEnabled(executable, taskName, runKeyPath),
                "A fresh isolated startup registration is disabled");
            var legacyCommand = WindowsStartup.BuildCommand(executable);
            legacy.SetValue("BenchAutoClicker", legacyCommand, RegistryValueKind.String);
            Check(WindowsStartup.ReadEnabled(executable, taskName, runKeyPath),
                "The previous valid Run registration remains detectable for migration");

            WindowsStartup.SetEnabled(true, executable, taskName, runKeyPath);
            Check(WindowsStartup.ReadEnabled(executable, taskName, runKeyPath) &&
                legacy.GetValue("BenchAutoClicker") is null,
                "Enabling startup verifies a real task before removing its legacy Run value");
            Check((string?)legacy.GetValue("UnrelatedApplication") == "preserved",
                "Startup migration preserves unrelated registry values");
            dynamic task = ((dynamic)taskFolder).GetTask(taskName);
            objects.Add(task);
            Check(WindowsStartup.MatchesTask((string)task.Xml, (bool)task.Enabled, executable, sid),
                "Windows-normalized task XML still passes identity and action verification");

            WindowsStartup.SetEnabled(true, executable, taskName, runKeyPath);
            Check(WindowsStartup.ReadEnabled(executable, taskName, runKeyPath),
                "Repeated enable updates the same isolated task");
            task.Enabled = false;
            legacy.SetValue("BenchAutoClicker", legacyCommand, RegistryValueKind.String);
            Check(!WindowsStartup.ReadEnabled(executable, taskName, runKeyPath),
                "A disabled task takes precedence over a leftover legacy registration");
            WindowsStartup.SetEnabled(true, executable, taskName, runKeyPath);
            Check(WindowsStartup.ReadEnabled(executable, taskName, runKeyPath),
                "An explicit enable restores an externally disabled task");

            Reject(() => WindowsStartup.SetEnabled(true, missingExecutable, taskName, runKeyPath));
            Check(WindowsStartup.ReadEnabled(executable, taskName, runKeyPath),
                "A missing replacement executable preserves the previous valid task");
            legacy.SetValue("BenchAutoClicker", legacyCommand, RegistryValueKind.String);
            WindowsStartup.SetEnabled(false, executable, taskName, runKeyPath);
            Check(!WindowsStartup.ReadEnabled(executable, taskName, runKeyPath) &&
                legacy.GetValue("BenchAutoClicker") is null,
                "Disabling startup removes the owned task and legacy registration");
            Check((string?)legacy.GetValue("UnrelatedApplication") == "preserved",
                "Disabling startup preserves unrelated registry values");
            WindowsStartup.SetEnabled(false, executable, taskName, runKeyPath);
            Check(!WindowsStartup.ReadEnabled(executable, taskName, runKeyPath),
                "Repeated disable remains harmless");
        }
        finally
        {
            try
            {
                if (taskFolder is not null)
                {
                    try { ((dynamic)taskFolder).DeleteTask(taskName, 0); }
                    catch (Exception error) when (error is COMException or FileNotFoundException &&
                        error.HResult == unchecked((int)0x80070002)) { }
                }
                // This unique test key is separate from the real Windows Run key.
                Registry.CurrentUser.DeleteSubKeyTree(runKeyPath, throwOnMissingSubKey: false);
            }
            finally
            {
                for (var index = objects.Count - 1; index >= 0; index--)
                {
                    if (Marshal.IsComObject(objects[index])) Marshal.ReleaseComObject(objects[index]);
                }
            }
        }

        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
            report.Add("PASS " + message);
        }
    }

    private static XmlDocument Load(string xml)
    {
        var document = new XmlDocument { XmlResolver = null };
        using var input = new StringReader(xml);
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit
        });
        document.Load(reader);
        return document;
    }

    private static XmlNode? Select(XmlDocument document, string path)
    {
        var names = new XmlNamespaceManager(document.NameTable);
        names.AddNamespace("t", TaskNamespace);
        var qualifiedPath = string.Join('/', path.Split('/').Select(part => part is "" or "*" ? part : "t:" + part));
        return document.SelectSingleNode(qualifiedPath, names);
    }

    private static string Text(XmlDocument document, string path) => Select(document, path)?.InnerText ?? string.Empty;

    private static int Count(XmlDocument document, string path)
    {
        var names = new XmlNamespaceManager(document.NameTable);
        names.AddNamespace("t", TaskNamespace);
        var qualifiedPath = string.Join('/', path.Split('/').Select(part => part is "" or "*" ? part : "t:" + part));
        return document.SelectNodes(qualifiedPath, names)!.Count;
    }

    private static bool IsBoolean(XmlDocument document, string path, bool expected, bool defaultValue)
    {
        var text = Text(document, path);
        return text.Length == 0 ? defaultValue == expected : XmlConvert.ToBoolean(text) == expected;
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException("An invalid startup change unexpectedly succeeded.");
    }
}
