using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace BenchAutoClicker;

/// <param name="Sha256">The checksum GitHub calculated when the file was uploaded, in hexadecimal; empty when it gave none.</param>
internal sealed record UpdateInfo(Version Version, string Tag, string AssetUrl, long AssetSize, string Notes, string PageUrl, string Sha256);

/// <summary>Updates the single-file executable from the project's GitHub releases.</summary>
internal static class AppUpdater
{
    public const string Repository = "TheMilize/Bench-Auto-Clicker";
    public const string AfterUpdateArgument = "--after-update";
    public static string ReleasesPage => $"https://github.com/{Repository}/releases";

    private static readonly string UpdateDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BenchAutoClicker", "Updates");

    public static Version CurrentVersion
    {
        get
        {
            var version = typeof(AppUpdater).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return new Version(version.Major, version.Minor, Math.Max(0, version.Build));
        }
    }

    /// <summary>Returns the newer release, or null when this version is current.</summary>
    public static async Task<UpdateInfo?> CheckAsync(CancellationToken token)
    {
        using var client = CreateClient(TimeSpan.FromSeconds(20));
        using var response = await client.GetAsync(FeedUrl(), token);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new InvalidOperationException(AppStrings.T(
                "На GitHub пока нет опубликованных версий.", "There are no published releases on GitHub yet."));
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new InvalidOperationException(AppStrings.T(
                "GitHub временно ограничил запросы. Попробуйте позже.", "GitHub is rate-limiting requests. Try again later."));
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        var info = ParseRelease(document.RootElement);
        return info is not null && info.Version > CurrentVersion ? info : null;
    }

    /// <summary>
    /// The GitHub "latest release" endpoint. For end-to-end tests a local feed can be set with
    /// BENCHAUTOCLICKER_UPDATE_FEED; only loopback addresses are accepted, so it cannot redirect real updates.
    /// </summary>
    internal static string FeedUrl()
    {
        var overrideUrl = Environment.GetEnvironmentVariable("BENCHAUTOCLICKER_UPDATE_FEED");
        if (Uri.TryCreate(overrideUrl, UriKind.Absolute, out var uri) && uri.IsLoopback && uri.Scheme == Uri.UriSchemeHttp)
            return uri.ToString();
        return $"https://api.github.com/repos/{Repository}/releases/latest";
    }

    internal static UpdateInfo? ParseRelease(JsonElement release)
    {
        var tag = release.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() ?? string.Empty : string.Empty;
        if (!TryParseVersion(tag, out var version)) return null;
        if (release.TryGetProperty("draft", out var draft) && draft.GetBoolean()) return null;
        string? url = null;
        long size = 0;
        var sum = string.Empty;
        if (release.TryGetProperty("assets", out var assets))
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString() ?? string.Empty;
                if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                var preferred = name.Contains("BenchAutoClicker", StringComparison.OrdinalIgnoreCase);
                if (url is not null && !preferred) continue;
                url = asset.GetProperty("browser_download_url").GetString();
                size = asset.GetProperty("size").GetInt64();
                sum = asset.TryGetProperty("digest", out var digest) ? Sha256Of(digest.GetString()) : string.Empty;
                if (preferred) break;
            }
        }
        if (url is null) return null;
        var notes = release.TryGetProperty("body", out var body) ? body.GetString() ?? string.Empty : string.Empty;
        var page = release.TryGetProperty("html_url", out var html) ? html.GetString() ?? ReleasesPage : ReleasesPage;
        return new UpdateInfo(version, tag, url, size, notes, page, sum);
    }

    /// <summary>The checksum from “sha256:…”; empty for anything else.</summary>
    private static string Sha256Of(string? digest)
    {
        const string prefix = "sha256:";
        if (digest is null || !digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return string.Empty;
        var sum = digest[prefix.Length..];
        return sum.Length == SHA256.HashSizeInBytes * 2 && sum.All(char.IsAsciiHexDigit) ? sum : string.Empty;
    }

    internal static bool TryParseVersion(string tag, out Version version)
    {
        var text = tag.Trim().TrimStart('v', 'V');
        var end = text.IndexOfAny(['-', '+', ' ']);
        if (end >= 0) text = text[..end];
        if (Version.TryParse(text, out var parsed))
        {
            version = new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build));
            return true;
        }
        version = new Version(0, 0, 0);
        return false;
    }

    /// <summary>Downloads and verifies the new executable. Returns its local path.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo update, IProgress<double> progress, CancellationToken token)
    {
        if (update.Sha256.Length == 0)
            throw new InvalidOperationException(AppStrings.T(
                "GitHub не сообщил контрольную сумму этого файла, проверить его нельзя. Скачайте новую версию со страницы релизов.",
                "GitHub gave no checksum for this file, so it cannot be verified. Download the new version from the releases page."));
        Directory.CreateDirectory(UpdateDirectory);
        var target = Path.Combine(UpdateDirectory, $"BenchAutoClicker-{update.Version}.exe");
        var partial = target + ".part";
        using (var client = CreateClient(TimeSpan.FromMinutes(10)))
        using (var response = await client.GetAsync(update.AssetUrl, HttpCompletionOption.ResponseHeadersRead, token))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? update.AssetSize;
            await using var input = await response.Content.ReadAsStreamAsync(token);
            await using var output = File.Create(partial);
            var buffer = new byte[81920];
            long received = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, token)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), token);
                received += read;
                if (total > 0) progress.Report(Math.Min(1, received / (double)total));
            }
        }

        try
        {
            await VerifyAsync(partial, update, token);
        }
        catch
        {
            TryDelete(partial);
            throw;
        }
        File.Move(partial, target, overwrite: true);
        return target;
    }

    private static async Task VerifyAsync(string path, UpdateInfo update, CancellationToken token)
    {
        var file = new FileInfo(path);
        if (update.AssetSize > 0 && file.Length != update.AssetSize)
            throw new InvalidOperationException(AppStrings.T("Файл обновления загрузился не полностью.", "The update did not download completely."));
        await using (var stream = file.OpenRead())
        {
            var sum = Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
            if (!sum.Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(AppStrings.T(
                    "Контрольная сумма не совпала: файл повреждён или подменён по дороге. Обновление отменено.",
                    "The checksum does not match: the file was damaged or replaced on its way. The update was cancelled."));
            stream.Position = 0;
            if (stream.ReadByte() != 'M' || stream.ReadByte() != 'Z')
                throw new InvalidOperationException(AppStrings.T("Загруженный файл не является программой.", "The downloaded file is not a program."));
        }
        var details = FileVersionInfo.GetVersionInfo(path);
        if (details.ProductName?.Contains("Bench Auto Clicker", StringComparison.OrdinalIgnoreCase) != true ||
            !TryParseVersion(details.ProductVersion ?? string.Empty, out var version) || version < update.Version)
        {
            throw new InvalidOperationException(AppStrings.T(
                "Загруженный файл не похож на Bench Auto Clicker нужной версии. Обновление отменено.",
                "The downloaded file is not the expected Bench Auto Clicker version. The update was cancelled."));
        }
    }

    /// <summary>Swaps the running executable for the downloaded one and starts it after this process exits.</summary>
    public static void ApplyAndRestart(string downloaded)
    {
        var current = Environment.ProcessPath ?? throw new InvalidOperationException("Process path is unavailable.");
        var backup = current + ".old";
        TryDelete(backup);
        try
        {
            // Windows allows renaming a running executable, which frees its name for the new version.
            File.Move(current, backup);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            throw new InvalidOperationException(AppStrings.Format(
                "Нет прав на изменение папки {0}. Переместите программу в папку пользователя или скачайте новую версию вручную.",
                "Bench Auto Clicker cannot modify {0}. Move it to a folder you own or download the new version manually.",
                Path.GetDirectoryName(current) ?? current), exception);
        }
        try
        {
            File.Copy(downloaded, current, overwrite: false);
        }
        catch
        {
            File.Move(backup, current, overwrite: true);
            throw;
        }
        Process.Start(new ProcessStartInfo(current, $"{AfterUpdateArgument} {Environment.ProcessId}")
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(current) ?? Environment.CurrentDirectory
        });
    }

    /// <summary>Waits for the previous process and removes the files left by an update.</summary>
    public static void FinishUpdate(string[] args)
    {
        var index = Array.FindIndex(args, arg => arg.Equals(AfterUpdateArgument, StringComparison.OrdinalIgnoreCase));
        if (index >= 0 && index + 1 < args.Length && int.TryParse(args[index + 1], out var processId))
        {
            try
            {
                using var previous = Process.GetProcessById(processId);
                previous.WaitForExit(15_000);
            }
            catch (ArgumentException)
            {
                // The previous version has already exited.
            }
        }
        if (Environment.ProcessPath is { } path) TryDelete(path + ".old");
        try
        {
            if (Directory.Exists(UpdateDirectory)) Directory.Delete(UpdateDirectory, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Leftover downloads are retried on the next update.
        }
    }

    public static bool WasUpdated(string[] args) =>
        args.Any(arg => arg.Equals(AfterUpdateArgument, StringComparison.OrdinalIgnoreCase));

    public static void OpenReleasesPage(string? url = null)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url ?? ReleasesPage) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // No browser is registered.
        }
    }

    private static HttpClient CreateClient(TimeSpan timeout)
    {
        var client = new HttpClient { Timeout = timeout };
        // GitHub requires a User-Agent. Keep it generic: no user or machine details.
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BenchAutoClicker-Updater", CurrentVersion.ToString()));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    private static void TryDelete(string path)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(300);
            }
        }
    }
}
