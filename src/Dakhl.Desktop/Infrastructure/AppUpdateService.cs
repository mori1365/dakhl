using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace Dakhl.Desktop.Infrastructure;

public sealed record AppUpdateInfo(
    string CurrentVersion,
    string LatestVersion,
    string TagName,
    string? DownloadUrl,
    string? ReleasePageUrl,
    bool IsUpdateAvailable,
    string? Notes);

public static class AppUpdateService
{
    private const string Owner = "mori1365";
    private const string Repo = "dakhl";
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient();
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Dakhl", GetCurrentVersion().ToString()));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        client.Timeout = TimeSpan.FromSeconds(30);
        return client;
    }

    public static Version GetCurrentVersion()
    {
        var asm = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        var v = asm.GetName().Version;
        return v is null ? new Version(0, 0, 0) : new Version(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));
    }

    public static async Task<AppUpdateInfo> CheckAsync(CancellationToken ct = default)
    {
        var current = GetCurrentVersion();
        using var response = await Http.GetAsync($"https://api.github.com/repos/{Owner}/{Repo}/releases/latest", ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = doc.RootElement;

        var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? "" : "";
        var latest = ParseVersion(tag);
        var page = root.TryGetProperty("html_url", out var pageEl) ? pageEl.GetString() : null;
        var notes = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() : null;

        string? download = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? "" : "";
                if (name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) &&
                    name.Contains("win-x64", StringComparison.OrdinalIgnoreCase))
                {
                    download = asset.TryGetProperty("browser_download_url", out var urlEl) ? urlEl.GetString() : null;
                    break;
                }
            }

            if (download is null)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? "" : "";
                    if (name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                    {
                        download = asset.TryGetProperty("browser_download_url", out var urlEl) ? urlEl.GetString() : null;
                        break;
                    }
                }
            }
        }

        return new AppUpdateInfo(
            current.ToString(3),
            latest.ToString(3),
            tag,
            download,
            page,
            latest > current,
            notes);
    }

    public static async Task<string> DownloadInstallerAsync(AppUpdateInfo info, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(info.DownloadUrl))
            throw new InvalidOperationException("فایل نصب برای این نسخه پیدا نشد.");

        var updatesDir = Path.Combine(Path.GetTempPath(), "DakhlUpdate");
        Directory.CreateDirectory(updatesDir);
        var fileName = Path.GetFileName(new Uri(info.DownloadUrl).LocalPath);
        if (string.IsNullOrWhiteSpace(fileName)) fileName = $"Dakhl-{info.LatestVersion}-win-x64.msi";
        var target = Path.Combine(updatesDir, fileName);

        using var response = await Http.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength;

        await using (var source = await response.Content.ReadAsStreamAsync(ct))
        await using (var destination = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var buffer = new byte[81920];
            long readTotal = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, read), ct);
                readTotal += read;
                if (total is > 0)
                    progress?.Report((int)Math.Clamp(readTotal * 100 / total.Value, 0, 100));
            }
        }

        return target;
    }

    public static void LaunchInstallerAndExit(string installerPath)
    {
        var psi = new ProcessStartInfo
        {
            FileName = installerPath,
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(installerPath) ?? ""
        };
        Process.Start(psi);
        System.Windows.Application.Current.Dispatcher.Invoke(() => System.Windows.Application.Current.Shutdown());
    }

    public static void OpenReleasePage(string? url)
    {
        var target = string.IsNullOrWhiteSpace(url)
            ? $"https://github.com/{Owner}/{Repo}/releases/latest"
            : url;
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }

    private static Version ParseVersion(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return new Version(0, 0, 0);
        var s = tag.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s[1..];
        // keep only numeric/dot prefix
        var chars = s.TakeWhile(ch => char.IsDigit(ch) || ch == '.').ToArray();
        s = new string(chars).Trim('.');
        if (Version.TryParse(s, out var v))
            return new Version(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build >= 0 ? v.Build : 0));
        return new Version(0, 0, 0);
    }
}
