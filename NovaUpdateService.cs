using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace NovaVpn;

public sealed record NovaUpdateInfo(
    Version Version,
    string TagName,
    string ReleasePageUrl,
    string InstallerUrl,
    string ReleaseNotes,
    string? InstallerSha256);

public static class NovaUpdateService
{
    private const string ReleaseRepository = "sokolovalex025-cmd/NovaVpn-Releases";
    private const string InstallerName = "NOVA-VPN-Setup-x64.exe";
    private static readonly Uri LatestReleaseApi =
        new($"https://api.github.com/repos/{ReleaseRepository}/releases/latest");
    private static readonly HttpClient Http = CreateClient();

    public static Version CurrentVersion =>
        typeof(App).Assembly.GetName().Version ?? new Version(0, 0, 0);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NOVA-VPN-Updater/2.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2026-03-10");
        return client;
    }

    public static async Task<NovaUpdateInfo?> CheckAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await Http.GetAsync(LatestReleaseApi, cancellationToken);
        if (!response.IsSuccessStatusCode)
            return null;

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(
            stream, cancellationToken: cancellationToken);

        var root = doc.RootElement;
        var tag = root.TryGetProperty("tag_name", out var tagElement)
            ? tagElement.GetString() ?? ""
            : "";

        var versionText = tag.Trim().TrimStart('v', 'V');
        if (!Version.TryParse(versionText, out var latestVersion))
            return null;

        string? installerUrl = null;
        string? installerSha256 = null;

        if (root.TryGetProperty("assets", out var assets))
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                if (!string.Equals(name, InstallerName, StringComparison.OrdinalIgnoreCase))
                    continue;

                installerUrl = asset.TryGetProperty("browser_download_url", out var u)
                    ? u.GetString()
                    : null;
                installerSha256 = asset.TryGetProperty("digest", out var d)
                    ? d.GetString()
                    : null;
                break;
            }
        }

        installerUrl ??=
            $"https://github.com/{ReleaseRepository}/releases/latest/download/{InstallerName}";

        var releasePage = root.TryGetProperty("html_url", out var h)
            ? h.GetString() ?? $"https://github.com/{ReleaseRepository}/releases/latest"
            : $"https://github.com/{ReleaseRepository}/releases/latest";

        var notes = root.TryGetProperty("body", out var b)
            ? b.GetString() ?? ""
            : "";

        return new NovaUpdateInfo(
            latestVersion,
            tag,
            releasePage,
            installerUrl,
            notes,
            NormalizeSha256(installerSha256));
    }

    public static bool IsNewer(NovaUpdateInfo update) =>
        update.Version > CurrentVersion;

    public static async Task<string> DownloadInstallerAsync(
        NovaUpdateInfo update,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var directory = Path.Combine(Path.GetTempPath(), "NOVA VPN", "updates");
        Directory.CreateDirectory(directory);

        var path = Path.Combine(directory, InstallerName);
        var tempPath = path + ".download";

        try
        {
            using var response = await Http.GetAsync(
                update.InstallerUrl,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            response.EnsureSuccessStatusCode();

            var total = response.Content.Headers.ContentLength;
            await using var input =
                await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var output = new FileStream(
                tempPath, FileMode.Create, FileAccess.Write, FileShare.None);

            using var sha256 = SHA256.Create();
            var buffer = new byte[128 * 1024];
            long readTotal = 0;
            int read;

            while ((read = await input.ReadAsync(
                buffer.AsMemory(0, buffer.Length), cancellationToken)) > 0)
            {
                await output.WriteAsync(
                    buffer.AsMemory(0, read), cancellationToken);
                sha256.TransformBlock(buffer, 0, read, null, 0);
                readTotal += read;

                if (total is > 0)
                    progress?.Report((double)readTotal / total.Value * 100d);
            }

            sha256.TransformFinalBlock(Array.Empty<byte>(), 0, 0);

            var actualSha256 = Convert.ToHexString(
                sha256.Hash ?? Array.Empty<byte>()).ToLowerInvariant();

            if (!string.IsNullOrWhiteSpace(update.InstallerSha256) &&
                !string.Equals(
                    actualSha256,
                    update.InstallerSha256,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    "Проверка целостности обновления не пройдена.");
            }

            output.Flush(true);
            File.Move(tempPath, path, true);
            progress?.Report(100d);
            return path;
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch
            {
            }

            throw;
        }
    }

    public static void LaunchInstaller(string installerPath)
    {
        System.Diagnostics.Process.Start(
            new System.Diagnostics.ProcessStartInfo
            {
                FileName = installerPath,
                UseShellExecute = true,
                Verb = "runas"
            });
    }

    private static string? NormalizeSha256(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest))
            return null;

        const string prefix = "sha256:";
        return digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? digest[prefix.Length..]
            : digest;
    }
}
