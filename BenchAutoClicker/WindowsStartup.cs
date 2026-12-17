using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Xml;
using System.Xml.Linq;

namespace BenchAutoClicker;

internal static class WindowsStartup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "BenchAutoClicker";
    private const int InteractiveToken = 3;
    private const int CreateOrUpdate = 6;
    private const int LeastPrivilege = 0;
    private const int LogonTrigger = 9;
    private const int ExecuteAction = 0;
    private const int IgnoreNewInstance = 2;
    private const string TaskNamespace = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    private sealed record LegacyRegistration(object? Value, RegistryValueKind Kind);
    private sealed record RegistrationSnapshot(string? TaskXml, bool TaskEnabled, LegacyRegistration Legacy);

    internal static string GetTaskName() => "BenchAutoClicker-" + GetCurrentUserSid();
    public static bool ReadEnabled() => ReadEnabled(Application.ExecutablePath, GetTaskName(), RunKey);

    internal static bool ReadEnabled(string executablePath, string taskName, string runKeyPath)
    {
        var objects = new List<object>();
        try
        {
            dynamic service = Connect(objects);
            dynamic folder = Keep(objects, service.GetFolder("\\"));
            dynamic? task = FindTask(folder, taskName, objects);
            if (task is not null)
            {
                return File.Exists(executablePath) &&
                    MatchesTask((string)task.Xml, (bool)task.Enabled, executablePath, GetCurrentUserSid());
            }
            var legacy = ReadLegacy(runKeyPath);
            return File.Exists(executablePath) && legacy.Value is string command &&
                string.Equals(command.Trim(), BuildCommand(executablePath), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (IsRegistrationError(error))
        {
            throw new InvalidOperationException(AppStrings.T("Не удалось прочитать настройку автозапуска Windows. ",
                "The Windows startup setting could not be read. ") + error.Message, error);
        }
        finally { ReleaseAll(objects); }
    }

    public static void SetEnabled(bool enabled) => SetEnabled(enabled, Application.ExecutablePath, GetTaskName(), RunKey);

    internal static void SetEnabled(bool enabled, string executablePath, string taskName, string runKeyPath)
    {
        var objects = new List<object>();
        RegistrationSnapshot? snapshot = null;
        object? taskFolder = null;
        var changingRegistration = false;
        try
        {
            BuildCommand(executablePath);
            if (enabled && !File.Exists(executablePath))
                throw new FileNotFoundException("BenchAutoClicker.exe was not found.", executablePath);
            var sid = GetCurrentUserSid();
            dynamic service = Connect(objects);
            dynamic folder = Keep(objects, service.GetFolder("\\"));
            taskFolder = folder;
            dynamic? previousTask = FindTask(folder, taskName, objects);
            snapshot = new RegistrationSnapshot(previousTask is null ? null : (string)previousTask.Xml,
                previousTask is not null && (bool)previousTask.Enabled, ReadLegacy(runKeyPath));
            if (enabled)
            {
                dynamic definition = CreateTaskDefinition(service, executablePath, sid, objects);
                changingRegistration = true;
                Keep(objects, folder.RegisterTaskDefinition(taskName, definition, CreateOrUpdate,
                    sid, null, InteractiveToken, null));
                dynamic? registered = FindTask(folder, taskName, objects);
                if (registered is null || !MatchesTask((string)registered.Xml, (bool)registered.Enabled, executablePath, sid))
                    throw new IOException("Task Scheduler did not confirm the saved logon task.");
            }
            else
            {
                changingRegistration = true;
                if (previousTask is not null) folder.DeleteTask(taskName, 0);
                if (FindTask(folder, taskName, objects) is not null)
                    throw new IOException("Task Scheduler did not confirm removal of the logon task.");
            }
            // Migrate only our own Run value, after verifying its replacement.
            RemoveLegacy(runKeyPath);
        }
        catch (Exception error) when (IsRegistrationError(error))
        {
            var message = AppStrings.T("Не удалось изменить автозапуск Windows. ",
                "The Windows startup setting could not be changed. ") + error.Message;
            if (changingRegistration && snapshot is not null && taskFolder is not null)
            {
                try { RestoreRegistration(taskFolder, taskName, runKeyPath, snapshot, objects); }
                catch (Exception rollbackError) when (IsRegistrationError(rollbackError))
                {
                    message += AppStrings.T(" Не удалось полностью восстановить прежнюю регистрацию. ",
                        " The previous registration could not be fully restored. ") + rollbackError.Message;
                }
            }
            throw new InvalidOperationException(message, error);
        }
        finally { ReleaseAll(objects); }
    }

    // Build a definition without registering it so checks exercise the production configuration.
    internal static object CreateTaskDefinition(object serviceObject, string executablePath, string sid, List<object> objects)
    {
        BuildCommand(executablePath);
        dynamic service = serviceObject;
        dynamic definition = Keep(objects, service.NewTask(0));
        dynamic info = Keep(objects, definition.RegistrationInfo);
        info.Author = sid;
        info.Description = "Launch Bench Auto Clicker after the current user signs in.";
        dynamic principal = Keep(objects, definition.Principal);
        principal.UserId = sid;
        principal.LogonType = InteractiveToken;
        principal.RunLevel = LeastPrivilege;
        dynamic settings = Keep(objects, definition.Settings);
        settings.Enabled = true;
        settings.AllowDemandStart = true;
        settings.StartWhenAvailable = true;
        settings.DisallowStartIfOnBatteries = false;
        settings.StopIfGoingOnBatteries = false;
        settings.RunOnlyIfIdle = false;
        settings.RunOnlyIfNetworkAvailable = false;
        settings.ExecutionTimeLimit = "PT0S";
        settings.RestartInterval = "PT1M";
        settings.RestartCount = 3;
        settings.MultipleInstances = IgnoreNewInstance;
        dynamic triggers = Keep(objects, definition.Triggers);
        dynamic trigger = Keep(objects, triggers.Create(LogonTrigger));
        trigger.Id = "CurrentUserLogon";
        trigger.UserId = sid;
        trigger.Enabled = true;
        trigger.Delay = "PT15S";
        dynamic actions = Keep(objects, definition.Actions);
        dynamic action = Keep(objects, actions.Create(ExecuteAction));
        action.Path = Path.GetFullPath(executablePath);
        action.Arguments = "--startup";
        action.WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(executablePath));
        return definition;
    }

    internal static bool MatchesTask(string xml, bool enabled, string executablePath, string sid)
    {
        if (!enabled) return false;
        try
        {
            using var input = new StringReader(xml);
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null
            });
            XNamespace ns = TaskNamespace;
            var task = XDocument.Load(reader).Element(ns + "Task");
            var principals = task?.Element(ns + "Principals")?.Elements().ToArray() ?? [];
            var triggers = task?.Element(ns + "Triggers")?.Elements().ToArray() ?? [];
            var actions = task?.Element(ns + "Actions")?.Elements().ToArray() ?? [];
            if (principals.Length != 1 || triggers.Length != 1 || actions.Length != 1 ||
                principals[0].Name != ns + "Principal" || triggers[0].Name != ns + "LogonTrigger" ||
                actions[0].Name != ns + "Exec") return false;
            var principal = principals[0];
            var trigger = triggers[0];
            var action = actions[0];
            var settings = task!.Element(ns + "Settings");
            var restart = settings?.Element(ns + "RestartOnFailure");
            return SamePath(Value(action, "Command"), executablePath) && Value(action, "Arguments") == "--startup" &&
                SamePath(Value(action, "WorkingDirectory"), Path.GetDirectoryName(executablePath)) &&
                SameUser(Value(principal, "UserId"), sid) && Value(principal, "LogonType") == "InteractiveToken" &&
                Value(principal, "RunLevel") is "" or "LeastPrivilege" &&
                SameUser(Value(trigger, "UserId"), sid) && Value(trigger, "Delay") == "PT15S" &&
                Flag(trigger, "Enabled", true) && trigger.Element(ns + "EndBoundary") is null &&
                trigger.Element(ns + "Repetition") is null && Flag(settings, "Enabled", true) &&
                Value(settings, "MultipleInstancesPolicy") == "IgnoreNew" && Flag(settings, "StartWhenAvailable", false) &&
                Flag(settings, "AllowStartOnDemand", true) && !Flag(settings, "DisallowStartIfOnBatteries", true) &&
                !Flag(settings, "StopIfGoingOnBatteries", true) && !Flag(settings, "RunOnlyIfIdle", false) &&
                !Flag(settings, "RunOnlyIfNetworkAvailable", false) && Value(settings, "ExecutionTimeLimit") == "PT0S" &&
                Value(restart, "Interval") == "PT1M" && Value(restart, "Count") == "3";
        }
        catch (Exception error) when (error is XmlException or ArgumentException or FormatException or InvalidOperationException)
        {
            return false;
        }
    }

    internal static string BuildCommand(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || !Path.IsPathFullyQualified(executablePath) ||
            executablePath.IndexOfAny(['"', '\r', '\n']) >= 0 ||
            !string.Equals(Path.GetExtension(executablePath), ".exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetFileName(executablePath), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(AppStrings.T(
                "Для автозапуска используйте готовый BenchAutoClicker.exe, а не запуск через dotnet.",
                "Use the published BenchAutoClicker.exe for startup instead of running it through dotnet."));
        }
        var command = $"\"{Path.GetFullPath(executablePath)}\" --startup";
        if (command.Length > 260)
        {
            throw new InvalidOperationException(AppStrings.T(
                "Путь к приложению слишком длинный для автозапуска Windows. Переместите приложение в папку с более коротким путём.",
                "The application path is too long for Windows startup. Move it to a folder with a shorter path."));
        }
        return command;
    }

    private static object Connect(List<object> objects)
    {
        var type = Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!;
        dynamic service = Keep(objects, Activator.CreateInstance(type)!);
        service.Connect(null, null, null, null);
        return service;
    }

    private static object? FindTask(dynamic folder, string name, List<object> objects)
    {
        try { return Keep(objects, folder.GetTask(name)); }
        catch (Exception error) when (error is COMException or FileNotFoundException &&
            error.HResult == unchecked((int)0x80070002)) { return null; }
    }

    private static LegacyRegistration ReadLegacy(string runKeyPath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(runKeyPath, writable: false);
        var value = key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return new LegacyRegistration(value, value is null ? RegistryValueKind.String : key!.GetValueKind(ValueName));
    }

    private static void RemoveLegacy(string runKeyPath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(runKeyPath, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
        if (key?.GetValue(ValueName) is not null) throw new IOException("The legacy startup entry could not be removed.");
    }

    private static void RestoreRegistration(dynamic folder, string taskName, string runKeyPath,
        RegistrationSnapshot snapshot, List<object> objects)
    {
        Exception? taskError = null;
        try
        {
            if (snapshot.TaskXml is null)
            {
                if (FindTask(folder, taskName, objects) is not null) folder.DeleteTask(taskName, 0);
            }
            else
            {
                dynamic restored = Keep(objects, folder.RegisterTask(taskName, snapshot.TaskXml,
                    CreateOrUpdate, GetCurrentUserSid(), null, InteractiveToken, null));
                restored.Enabled = snapshot.TaskEnabled;
            }
        }
        catch (Exception error) when (IsRegistrationError(error)) { taskError = error; }
        if (snapshot.Legacy.Value is null)
        {
            RemoveLegacy(runKeyPath);
        }
        else
        {
            using var key = Registry.CurrentUser.CreateSubKey(runKeyPath, writable: true)
                ?? throw new IOException("The previous startup registry entry could not be restored.");
            key.SetValue(ValueName, snapshot.Legacy.Value, snapshot.Legacy.Kind);
        }
        if (taskError is not null) throw new InvalidOperationException(taskError.Message, taskError);
    }

    private static string GetCurrentUserSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? throw new InvalidOperationException("Windows did not provide the current user SID.");
    }

    private static bool SameUser(string actual, string expected)
    {
        if (string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) return true;
        if (string.IsNullOrWhiteSpace(actual) || actual.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            var resolved = (SecurityIdentifier)new NTAccount(actual).Translate(typeof(SecurityIdentifier));
            return string.Equals(resolved.Value, expected, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is IdentityNotMappedException or ArgumentException or SecurityException) { return false; }
    }

    private static bool SamePath(string actual, string? expected)
    {
        if (string.IsNullOrWhiteSpace(expected) || !Path.IsPathFullyQualified(actual) || !Path.IsPathFullyQualified(expected)) return false;
        try
        {
            return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(actual)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(expected)), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    private static string Value(XElement? element, string name) => element?.Element(XName.Get(name, TaskNamespace))?.Value ?? string.Empty;
    private static bool Flag(XElement? element, string name, bool defaultValue)
    {
        var value = element?.Element(XName.Get(name, TaskNamespace));
        return value is null ? defaultValue : XmlConvert.ToBoolean(value.Value);
    }

    private static object Keep(List<object> objects, object value)
    {
        objects.Add(value);
        return value;
    }

    private static void ReleaseAll(List<object> objects)
    {
        for (var index = objects.Count - 1; index >= 0; index--)
        {
            try { if (Marshal.IsComObject(objects[index])) Marshal.ReleaseComObject(objects[index]); }
            catch (InvalidComObjectException) { }
        }
    }

    private static bool IsRegistrationError(Exception error) => error is IOException or UnauthorizedAccessException or
        SecurityException or ArgumentException or InvalidOperationException or NotSupportedException or COMException or
        XmlException or TypeLoadException or MissingMemberException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException;
}
