using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace NovaVpn;

public sealed record NovaUpdateInfo(Version Version, string TagName, string ReleasePageUrl, string InstallerUrl, string ReleaseNotes);

public static class NovaUpdateService
{
    private const string Repository = "sokolovalex025-cmd/NovaVpn";
    private const string InstallerName = "NOVA-VPN-Setup-x64.exe";
    private static readonly Uri LatestReleaseApi = new($"https://api.github.com/repos/{Repository}/releases/latest");
    private static readonly HttpClient Http = CreateClient();

    public static Version CurrentVersion => typeof(App).Assembly.GetName().Version ?? new Version(0, 0, 0);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NOVA-VPN-Updater/2.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static async Task<NovaUpdateInfo?> CheckAsync(CancellationToken cancellationToken = default)
    {
        using var response = await Http.GetAsync(LatestReleaseApi, cancellationToken);
        if (!response.IsSuccessStatusCode) return null;

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = doc.RootElement;

        var tag = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() ?? "" : "";
        var versionText = tag.Trim().TrimStart('v', 'V');
        if (!Version.TryParse(versionText, out var latestVersion)) return null;

        string? installerUrl = null;
        if (root.TryGetProperty("assets", out var assets))
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                if (!string.Equals(name, InstallerName, StringComparison.OrdinalIgnoreCase)) continue;
                installerUrl = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                break;
            }
        }

        installerUrl ??= $"https://github.com/{Repository}/releases/latest/download/{InstallerName}";
        var releasePage = root.TryGetProperty("html_url", out var h)
            ? h.GetString() ?? $"https://github.com/{Repository}/releases/latest"
            : $"https://github.com/{Repository}/releases/latest";
        var notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";

        return new NovaUpdateInfo(latestVersion, tag, releasePage, installerUrl, notes);
    }

    public static bool IsNewer(NovaUpdateInfo update) => update.Version > CurrentVersion;

    public static async Task<string> DownloadInstallerAsync(NovaUpdateInfo update, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        var directory = Path.Combine(Path.GetTempPath(), "NOVA VPN", "updates");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, InstallerName);

        using var response = await Http.GetAsync(update.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength;
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        var buffer = new byte[128 * 1024];
        long readTotal = 0;
        int read;

        while ((read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            readTotal += read;
            if (total is > 0) progress?.Report((double)readTotal / total.Value * 100d);
        }

        return path;
    }

    public static void LaunchInstaller(string installerPath)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = installerPath,
            UseShellExecute = true,
            Verb = "runas"
        });
    }
}
