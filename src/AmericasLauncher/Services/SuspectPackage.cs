// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AmericasLauncher.Services;

/// <summary>
/// Suspect (github.com/DKSus17/Suspect): single-card runner with two engines installed side by side.
///   - Classic (3.x only): %LOCALAPPDATA%\Suspect\classic\ (unpacked from Suspect-Classic-*.zip)
///   - Native:             %LOCALAPPDATA%\Suspect\native\  (downloaded as Suspect-Native-*.exe)
/// Both share %LOCALAPPDATA%\Suspect\mods.
/// </summary>
public static class SuspectPackage
{
    public const string Repo = "DKSus17/Suspect";
    public const string ReleasesApi = "https://api.github.com/repos/DKSus17/Suspect/releases?per_page=50";
    public const string ReleasesPage = "https://github.com/DKSus17/Suspect/releases";
    public const string GitUrl = "https://github.com/DKSus17/Suspect";

    private static readonly HttpClient Http = new(new GitHubRateLimitHandler()) { Timeout = TimeSpan.FromMinutes(20) };

    private static readonly Regex ClassicZipRegex = new(@"^Suspect-Classic-3\..+\.zip$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex NativeExeRegex = new(@"^Suspect-Native-.+\.exe$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string Root =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Suspect");

    public static string ClassicDir => Path.Combine(Root, "classic");
    public static string NativeDir => Path.Combine(Root, "native");
    public static string ModsDir => Path.Combine(Root, "mods");
    private static string StatePath => Path.Combine(Root, "suspect.json");

    public static string DirFor(bool native) => native ? NativeDir : ClassicDir;

    public static string? ExePathFor(bool native)
    {
        var dir = DirFor(native);
        if (!Directory.Exists(dir)) return null;
        if (native)
        {
            var exact = Directory.EnumerateFiles(dir, "Suspect-Native-*.exe", SearchOption.TopDirectoryOnly).FirstOrDefault();
            return exact;
        }
        var classic = Path.Combine(dir, "suspect-classic.exe");
        if (File.Exists(classic)) return classic;
        return Directory.EnumerateFiles(dir, "*.exe", SearchOption.AllDirectories)
            .FirstOrDefault(p => Path.GetFileName(p).Contains("suspect", StringComparison.OrdinalIgnoreCase)
                && !Path.GetFileName(p).Contains("launcher", StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsInstalled(bool native) => ExePathFor(native) is { } exe && File.Exists(exe);

    public sealed record Release(string Tag, bool PreRelease, bool Native, string AssetName, string AssetUrl, string? AssetDigest);

    public sealed class State
    {
        /// <summary>Which engine is currently selected on the Suspect card.</summary>
        public bool Native { get; set; }
        public string? ClassicTag { get; set; }
        public string? NativeTag { get; set; }
        public string ClassicChannel { get; set; } = "stable";
        public string NativeChannel { get; set; } = "stable";
    }

    public static State LoadState()
    {
        try
        {
            if (File.Exists(StatePath))
                return JsonSerializer.Deserialize<State>(File.ReadAllText(StatePath)) ?? new State();
        }
        catch (JsonException) { }
        catch (IOException) { }
        return new State();
    }

    public static void SaveState(State state)
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(StatePath, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static string? InstalledTagFor(bool native)
    {
        var state = LoadState();
        return native ? state.NativeTag : state.ClassicTag;
    }

    /// <summary>Lists releases matching the chosen engine (Classic 3.x zip or Native exe).</summary>
    public static async Task<List<Release>> GetReleasesAsync(bool native, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesApi);
        request.Headers.UserAgent.ParseAdd("AmericasLauncher");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await Http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var pattern = native ? NativeExeRegex : ClassicZipRegex;
        var list = new List<Release>();
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.TryGetProperty("draft", out var draft) && draft.GetBoolean()) continue;
            var tag = r.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            var pre = r.TryGetProperty("prerelease", out var p) && p.GetBoolean();
            if (!r.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) continue;
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (!pattern.IsMatch(name)) continue;
                var url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() : null;
                if (!string.IsNullOrEmpty(tag) && !string.IsNullOrEmpty(url))
                {
                    list.Add(new Release(tag, pre, native, name, url, digest));
                    break;
                }
            }
        }
        return list;
    }

    public static Release? LatestStable(List<Release> releases) =>
        releases.FirstOrDefault(r => !r.PreRelease);

    public static Release? FindUpdate(List<Release> releases, string installedTag, string channel)
    {
        var candidate = channel == "select" ? releases.FirstOrDefault() : LatestStable(releases);
        if (candidate == null) return null;
        if (string.IsNullOrWhiteSpace(installedTag)) return candidate;
        return string.Equals(candidate.Tag, installedTag, StringComparison.OrdinalIgnoreCase) ? null : candidate;
    }

    public static async Task InstallAsync(Release release, Action<string> status, CancellationToken ct = default)
    {
        Directory.CreateDirectory(ModsDir);
        var targetDir = DirFor(release.Native);
        Directory.CreateDirectory(targetDir);

        var tempFile = Path.Combine(Path.GetTempPath(), $"suspect-{Guid.NewGuid():N}" + (release.Native ? ".exe" : ".zip"));
        try
        {
            status($"Downloading {release.AssetName} ({release.Tag})...");
            using (var response = await Http.GetAsync(release.AssetUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? -1;
                await using var input = await response.Content.ReadAsStreamAsync(ct);
                await using var output = File.Create(tempFile);
                var buffer = new byte[1024 * 64];
                long readTotal = 0;
                int lastPercent = -1;
                int read;
                while ((read = await input.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    readTotal += read;
                    if (total > 0)
                    {
                        var percent = (int)(readTotal * 100 / total);
                        if (percent >= lastPercent + 10 || percent == 100)
                        {
                            lastPercent = percent;
                            status($"Downloading {release.AssetName}... {percent}%");
                        }
                    }
                }
            }

            if (!string.IsNullOrEmpty(release.AssetDigest) && release.AssetDigest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                status("Verifying SHA-256...");
                var expected = release.AssetDigest["sha256:".Length..];
                await using var fs = File.OpenRead(tempFile);
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
                if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("SHA-256 verification failed for " + release.AssetName);
            }

            if (release.Native)
            {
                foreach (var old in Directory.EnumerateFiles(targetDir, "Suspect-Native-*.exe"))
                {
                    try { File.Delete(old); } catch { }
                }
                var dest = Path.Combine(targetDir, release.AssetName);
                File.Move(tempFile, dest, overwrite: true);
            }
            else
            {
                status($"Extracting {release.AssetName}...");
                var staging = Path.Combine(Path.GetTempPath(), $"suspect-extract-{Guid.NewGuid():N}");
                try
                {
                    Directory.CreateDirectory(staging);
                    using (var archive = ZipFile.OpenRead(tempFile))
                    {
                        var fullStaging = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
                        foreach (var entry in archive.Entries)
                        {
                            var dest = Path.GetFullPath(Path.Combine(staging, entry.FullName));
                            if (!dest.StartsWith(fullStaging, StringComparison.OrdinalIgnoreCase))
                                throw new IOException("Suspect archive contains an unsafe path: " + entry.FullName);
                            if (string.IsNullOrEmpty(entry.Name))
                            {
                                Directory.CreateDirectory(dest);
                                continue;
                            }
                            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                            entry.ExtractToFile(dest, overwrite: true);
                        }
                    }
                    CopyDirectory(staging, targetDir);
                }
                finally
                {
                    try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
                }
            }

            var state = LoadState();
            if (release.Native) state.NativeTag = release.Tag;
            else state.ClassicTag = release.Tag;
            SaveState(state);
        }
        finally
        {
            try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
        }
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        foreach (var sub in Directory.GetDirectories(source))
            CopyDirectory(sub, Path.Combine(target, Path.GetFileName(sub)));
    }
}
