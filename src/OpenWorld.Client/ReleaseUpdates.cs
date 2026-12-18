using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace OpenWorld.Client;

/// <summary>Reads the one authorized private distribution channel. The
/// game never requests, reads, stores, or prints a GitHub credential.</summary>
public static class ReleaseUpdates
{
    public const string Repository = "sadradaraby3233/openworld";
    public const string SetupName = "Miropia-Setup-win-x64.exe";
    private const long MaxInstallerSize = 1024L * 1024 * 1024;
    private const string MarkerName = "kaboomba-installed.txt";
    private const string Marker = "kaboomba-release-installer-v1";

    public sealed record Release(string Tag, long AssetId, long Size, string Sha256);
    public sealed record CheckResult(string Message, PreparedUpdate? Update = null);

    public static string InstalledVersion { get; } =
        (typeof(ReleaseUpdates).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    public static string? InstallBlocker()
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            return "Automatic installation is available for the Windows x64 installer.";
        if (FindInstalledGh() is null)
            return "Install GitHub CLI from its official Windows installer, then run gh auth login and sign in with an account that can read this private repository.";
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

    private static string? FindInstalledGh()
    {
        // Do not execute a gh.exe from the game's working directory, PATH,
        // a downloaded release field, or somewhere a portable game unpacks.
        return new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) }
            .Where(p => p.Length > 0).Select(p => Path.Combine(p, "GitHub CLI", "gh.exe")).FirstOrDefault(File.Exists);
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
        string gh = FindInstalledGh()!;
        string? staging = null;
        try
        {
            using var metadata = new MemoryStream();
            if (!await Fetch(gh, $"repos/{Repository}/releases/latest", "application/vnd.github+json", metadata, 1024 * 1024,
                TimeSpan.FromSeconds(18), cancel).ConfigureAwait(false))
                return new("Couldn't check the private release. Check your internet connection and GitHub CLI sign-in, then try again.");
            metadata.Position = 0;
            using var document = await JsonDocument.ParseAsync(metadata, cancellationToken: cancel).ConfigureAwait(false);
            var release = SelectRelease(document.RootElement, InstalledVersion);
            if (release is null)
                return new("There is no newer verified Windows installer available.");

            staging = Directory.CreateTempSubdirectory("Miropia-update-").FullName;
            string path = Path.Combine(staging, SetupName);
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, useAsync: true))
            {
                string id = release.AssetId.ToString(CultureInfo.InvariantCulture);
                if (!await Fetch(gh, $"repos/{Repository}/releases/assets/{id}", "application/octet-stream", output,
                    release.Size, TimeSpan.FromMinutes(10), cancel).ConfigureAwait(false) || !MatchesInstaller(output, release))
                    return new("The installer download could not be verified. Nothing was installed.");
            }
            var ready = new PreparedUpdate(path, release);
            staging = null;
            return new($"Update {release.Tag} verified. It can install when you exit.", ready);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or OperationCanceledException or System.ComponentModel.Win32Exception or InvalidDataException)
        { return new("The update check could not finish. Your installed game was not changed."); }
        finally { if (staging is not null) DeleteStaging(staging); }
    }

    private static async Task<bool> Fetch(string gh, string endpoint, string mediaType, Stream destination, long limit, TimeSpan timeout, CancellationToken cancel)
    {
        var info = new ProcessStartInfo(gh) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (string arg in new[] { "api", "--hostname", "github.com", endpoint, "-H", "Accept: " + mediaType }) info.ArgumentList.Add(arg);
        foreach (string key in new[] { "GH_TOKEN", "GITHUB_TOKEN", "GH_HOST", "GH_ENTERPRISE_TOKEN", "GITHUB_ENTERPRISE_TOKEN", "GH_CONFIG_DIR", "GH_DEBUG", "GH_FORCE_TTY" }) info.Environment.Remove(key);
        info.Environment["GH_PROMPT_DISABLED"] = "1";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(timeout);
        using var process = Process.Start(info);
        if (process is null) return false;
        // Drain diagnostics without speaking them or putting credentials/URLs in a log.
        var drain = process.StandardError.BaseStream.CopyToAsync(Stream.Null, deadline.Token);
        try
        {
            byte[] buffer = new byte[65536];
            long received = 0;
            Stream wire = process.StandardOutput.BaseStream;
            while (true)
            {
                int count = await wire.ReadAsync(buffer, deadline.Token).ConfigureAwait(false);
                if (count == 0) break;
                received += count;
                if (received > limit) return false;
                await destination.WriteAsync(buffer.AsMemory(0, count), deadline.Token).ConfigureAwait(false);
            }
            await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
            await drain.ConfigureAwait(false);
            return process.ExitCode == 0;
        }
        finally
        {
            deadline.Cancel();
            if (!process.HasExited)
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            try { await drain.ConfigureAwait(false); } catch (OperationCanceledException) { } catch (IOException) { }
        }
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
