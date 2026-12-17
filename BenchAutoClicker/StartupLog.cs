using System.Security;

namespace BenchAutoClicker;

internal static class StartupLog
{
    internal static void Write(string message)
    {
        try
        {
            var directory = Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData), "BenchAutoClicker");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "startup.log");
            if (File.Exists(path) && new FileInfo(path).Length > 64 * 1024)
            {
                File.Move(path, path + ".previous", overwrite: true);
            }
            File.AppendAllText(path, $"{DateTimeOffset.UtcNow:O} [{Environment.ProcessId}] {message}{Environment.NewLine}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
        {
            // Diagnostics must not prevent the clicker from starting or stopping.
        }
    }
}
