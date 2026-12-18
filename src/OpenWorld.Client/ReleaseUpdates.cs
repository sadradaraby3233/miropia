using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace OpenWorld.Client;

/// <summary>Checks the public Miropia channel without GitHub credentials.</summary>
public static class ReleaseUpdates
{
    public const string Repository = "sadradaraby3233/miropia";
    public const string SetupName = "Miropia-Setup-win-x64.exe";
    private const long MaxInstallerSize = 1024L * 1024 * 1024;
    private const string MarkerName = "kaboomba-installed.txt";
    private const string Marker = "kaboomba-release-installer-v1";
    private static readonly HttpClient Web = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false })
    { Timeout = Timeout.InfiniteTimeSpan };
    private enum FetchResult { Ok, NotFound, Unavailable }

    public sealed record Release(string Tag, long AssetId, long Size, string Sha256);
    public sealed record CheckResult(string Message, PreparedUpdate? Update = null);

    public static string InstalledVersion { get; } =
        (typeof(ReleaseUpdates).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    public static string? InstallBlocker()
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            return "Automatic installation is available for the Windows x64 installer.";
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, MarkerName);
            if (!File.Exists(path) || new FileInfo(path).Length > 128 || File.ReadAllText(path).Trim() != Marker)
                return "This is a portable copy. Install Miropia with the official Windows setup before enabling updates.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { return "The installed game could not be identified. No changes were made."; }
        return null;
    }

    public static bool IsStableVersion(string s, out Version version)
    {
        version = new Version(0, 0, 0);
        if (s.Length is < 5 or > 32) return false;
        string[] pieces = s.Split('.');
        if (pieces.Length != 3 || pieces.Any(p => p.Length == 0 || p.Length > 1 && p[0] == '0' || p.Any(c => c is < '0' or > '9'))) return false;
        return Version.TryParse(s, out version!);
    }

    public static Release? SelectRelease(JsonElement root, string installed)
    {
        if (!IsStableVersion(installed, out var current) || root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
            !root.TryGetProperty("prerelease", out var preview) || preview.ValueKind != JsonValueKind.False ||
            !root.TryGetProperty("tag_name", out var tagEl) || tagEl.ValueKind != JsonValueKind.String ||
            tagEl.GetString() is not { Length: > 1 } tag || tag[0] != 'v' || !IsStableVersion(tag[1..], out var version) || version <= current ||
            !root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        Release? selected = null;
        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object || Text(asset, "name") != SetupName) continue;
            string digest = Text(asset, "digest");
            if (selected is not null || Text(asset, "state") != "uploaded" || !asset.TryGetProperty("id", out var idEl) ||
                idEl.ValueKind != JsonValueKind.Number || !idEl.TryGetInt64(out long id) || id <= 0 ||
                !asset.TryGetProperty("size", out var sizeEl) || sizeEl.ValueKind != JsonValueKind.Number ||
                !sizeEl.TryGetInt64(out long size) || size is < 1024 or > MaxInstallerSize ||
                !digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.Length != 71 || !digest.AsSpan(7).ToString().All(char.IsAsciiHexDigit)) return null;
            selected = new Release(tag, id, size, digest[7..]);
        }
        return selected;
    }

    private static string Text(JsonElement el, string key) => el.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    public static bool MatchesInstaller(Stream file, Release release)
    {
        if (!file.CanSeek || file.Length != release.Size) return false;
        file.Position = 0;
        return Convert.ToHexString(SHA256.HashData(file)).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<CheckResult> CheckAndStageAsync(CancellationToken cancel)
    {
        string? blocker = InstallBlocker();
        if (blocker is not null) return new(blocker);
        string? staging = null;
        try
        {
            using var metadata = new MemoryStream();
            var status = await Fetch(new Uri($"https://api.github.com/repos/{Repository}/releases/latest"),
                "application/vnd.github+json", metadata, 1024 * 1024, TimeSpan.FromSeconds(18), false, cancel).ConfigureAwait(false);
            if (status == FetchResult.NotFound) return new("There is no newer verified Windows installer available.");
            if (status != FetchResult.Ok) return new("Couldn't check the public release. Try again when GitHub is reachable.");
            metadata.Position = 0;
            using var document = await JsonDocument.ParseAsync(metadata, cancellationToken: cancel).ConfigureAwait(false);
            var release = SelectRelease(document.RootElement, InstalledVersion);
            if (release is null)
                return new("There is no newer verified Windows installer available.");

            staging = Directory.CreateTempSubdirectory("Miropia-update-").FullName;
            string path = Path.Combine(staging, SetupName);
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, useAsync: true))
            {
                var asset = new Uri($"https://github.com/{Repository}/releases/download/{release.Tag}/{SetupName}");
                if (await Fetch(asset, "application/octet-stream", output, release.Size, TimeSpan.FromMinutes(10), true, cancel)
                    .ConfigureAwait(false) != FetchResult.Ok || !MatchesInstaller(output, release))
                    return new("The installer download could not be verified. Nothing was installed.");
            }
            var ready = new PreparedUpdate(path, release);
            staging = null;
            return new($"Update {release.Tag} verified. It can install when you exit.", ready);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or OperationCanceledException or HttpRequestException or InvalidDataException)
        { return new("The update check could not finish. Your installed game was not changed."); }
        finally { if (staging is not null) DeleteStaging(staging); }
    }

    public static bool IsTrustedAssetRedirect(Uri uri) => uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps &&
        uri.IsDefaultPort && uri.UserInfo.Length == 0 && uri.IdnHost is "github.com" or "release-assets.githubusercontent.com" or
        "objects.githubusercontent.com" or "github-releases.githubusercontent.com";

    private static async Task<FetchResult> Fetch(Uri uri, string mediaType, Stream destination, long limit,
        TimeSpan timeout, bool assetRedirects, CancellationToken cancel)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(timeout);
        for (int redirects = 0; redirects <= 4; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("Miropia-Updater/1.0");
            request.Headers.Accept.ParseAdd(mediaType);
            using var response = await Web.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                .ConfigureAwait(false);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                if (!assetRedirects || response.Headers.Location is not { } location ||
                    !Uri.TryCreate(uri, location, out Uri? next) || !IsTrustedAssetRedirect(next)) return FetchResult.Unavailable;
                uri = next;
                continue;
            }
            if (response.StatusCode == HttpStatusCode.NotFound) return FetchResult.NotFound;
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > limit) return FetchResult.Unavailable;
            await using var wire = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            byte[] buffer = new byte[65536];
            long received = 0;
            while (true)
            {
                int count = await wire.ReadAsync(buffer, deadline.Token).ConfigureAwait(false);
                if (count == 0) return FetchResult.Ok;
                received += count;
                if (received > limit) return FetchResult.Unavailable;
                await destination.WriteAsync(buffer.AsMemory(0, count), deadline.Token).ConfigureAwait(false);
            }
        }
        return FetchResult.Unavailable;
    }

    private static void DeleteStaging(string dir)
    {
        try { File.Delete(Path.Combine(dir, SetupName)); Directory.Delete(dir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public sealed class PreparedUpdate(string path, Release release) : IDisposable
    {
        private bool _started;
        public bool StartInstaller()
        {
            if (_started || InstallBlocker() is not null) return false;
            try
            {
                // Check again at handoff; the read handle also denies writes
                // or deletion during the interval between the check and launch.
                using var verified = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (!MatchesInstaller(verified, release)) return false;
                var info = new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
                foreach (var arg in new[] { "/SILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/NOCLOSEAPPLICATIONS", "/DIR=" + Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory) })
                    info.ArgumentList.Add(arg);
                using var process = Process.Start(info);
                return _started = process is not null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return false; }
        }
        public void Dispose() { if (!_started && Path.GetDirectoryName(path) is { } dir) DeleteStaging(dir); }
    }
}
