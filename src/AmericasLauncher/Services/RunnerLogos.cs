// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using AmericasLauncher.Models;

namespace AmericasLauncher.Services;

/// <summary>
/// The picture portwatch-vi.xyz shows for a build: the icon its developer chose, else the avatar of the repository's
/// owner. Icons on Imgur are left out, see IsUsableIcon. Each picture is kept on disk and downloaded again after a day,
/// so the cards look the same offline.
/// </summary>
internal static class RunnerLogos
{
    // PortWatch lists these two under another name. Every other runner is found by its repository or its title.
    private static readonly Dictionary<string, string> PortwatchNames = new(StringComparer.OrdinalIgnoreCase)
    {
        [RunnerIds.CnfCommunity] = "cnf",
        [RunnerIds.CnfGimzzy] = "gimmzy"
    };

    // A larger picture fails like a lost connection does.
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(15),
        MaxResponseContentBufferSize = 5 * 1024 * 1024,
        DefaultRequestHeaders = { { "User-Agent", "AmericasLauncher" } }
    };

    /// <summary>Shows the saved pictures, then downloads the ones that are missing or older than a day.</summary>
    internal static async Task LoadAsync(IEnumerable<RunnerCard> cards)
    {
        // Launchers 3.6.4 to 3.6.7 kept their pictures here, and Imgur's "not available in your region" may be among them.
        try { Directory.Delete(Path.Combine(Paths.Root, "logos"), recursive: true); }
        catch (Exception) { /* already gone, or in use: nothing reads it any more */ }

        var files = cards.Select(card => (Card: card, File: FileFor(card))).ToList();
        var needDownload = new List<(RunnerCard Card, string File)>();
        foreach (var (card, file) in files)
        {
            if (ReadBundled(card.RunnerId) is { } bundled)
            {
                card.Logo = bundled;
                continue;
            }
            Show(card, file, await Task.Run(() => ReadSaved(file)));
            if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-1))
                needDownload.Add((card, file));
        }

        // A missing file has a write time in 1601.
        var stale = needDownload;
        if (stale.Count == 0) return;
        try
        {
            using var doc = JsonDocument.Parse(await PortStatusService.DownloadAsync());
            var builds = doc.RootElement.GetProperty("builds");
            await Task.WhenAll(stale.Select(f =>
                RefreshAsync(f.Card, f.File, UrlFor(builds, f.Card.RunnerId, f.Card.Title, f.Card.Profile?.GitUrl))));
        }
        catch (Exception) { /* PortWatch cannot be reached or read: the cards stay as they are until the next start */ }
    }

    private static async Task RefreshAsync(RunnerCard card, string file, string? url)
    {
        try
        {
            var bytes = url == null ? [] : await Http.GetByteArrayAsync(url);
            Show(card, file, await Task.Run(() => Decode(bytes)));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllBytesAsync(file, bytes);   // empty: PortWatch has no picture, ask again after a day
        }
        catch (Exception) { /* no connection, or not a picture: the card keeps what it shows */ }
    }

    // The player can give a custom runner another repository while its picture is read or downloaded.
    private static void Show(RunnerCard card, string file, BitmapImage? logo)
    {
        if (FileFor(card) == file) card.Logo = logo;
    }

    /// <summary>The address of the picture, or null when PortWatch does not list the runner or has no picture for it.</summary>
    internal static string? UrlFor(JsonElement builds, string id, string title, string? gitUrl)
    {
        // The repository goes first: PortWatch has a retired and a current "tequila". Hosts are ignored, since many
        // builds are mirrored.
        var repo = RepoName(gitUrl);
        var name = Plain(PortwatchNames.GetValueOrDefault(id, title));
        var build = builds.EnumerateObject()
            .Select(b => (b.Value, SameRepo: repo != null && RepoName(Text(b.Value, "repo")) == repo,
                SameName: Plain(b.Name) == name || Plain(Text(b.Value, "name") ?? b.Name) == name))
            .Where(b => b.SameRepo || b.SameName)
            .OrderByDescending(b => b.SameRepo).ThenByDescending(b => Text(b.Value, "status") == "testing")
            .FirstOrDefault().Value;

        if (Text(build, "iconUrl") is { } icon && IsUsableIcon(icon)) return icon;
        // "owner/name" is on GitHub, "host/owner/name" on a Forgejo host. Both have the owner's avatar at /owner.png.
        var match = Regex.Match(Text(build, "repo") ?? "", @"^(?:([a-zA-Z0-9-]+(?:\.[a-zA-Z0-9-]+)+)/)?([a-zA-Z0-9_.-]+)/[a-zA-Z0-9_.-]+$");
        if (!match.Success) return null;
        var owner = match.Groups[2].Value;
        return match.Groups[1].Success ? $"https://{match.Groups[1].Value}/{owner}.png" : $"https://github.com/{owner}.png?size=132";
    }

    // In countries Imgur left (the UK, for one) it answers with a picture that says so, and documents no way to tell it
    // from the icon. So nobody gets icons from there, and every player sees the same card.
    private static bool IsUsableIcon(string icon) =>
        Uri.TryCreate(icon, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps
        && !$".{address.IdnHost.TrimEnd('.')}".EndsWith(".imgur.com", StringComparison.OrdinalIgnoreCase);

    // "https://host/Owner/Name.git" and "Owner/Name" are both "owner/name".
    private static string? RepoName(string? url) =>
        Regex.Match(url ?? "", @"([a-zA-Z0-9_.-]+/[a-zA-Z0-9_.-]+?)(?:\.git)?/?$") is { Success: true } match
            ? match.Groups[1].Value.ToLowerInvariant() : null;

    private static string Plain(string name) => string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    private static string? Text(JsonElement build, string field) =>
        build.ValueKind == JsonValueKind.Object && build.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    // The repository is part of the name, so a custom runner never shows the picture of its previous one.
    private static string FileFor(RunnerCard card) => Path.Combine(Paths.Root, "runner-logos", Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes($"{card.RunnerId}\n{card.Profile?.GitUrl}")))[..24]);

    private static BitmapImage? ReadBundled(string runnerId)
    {
        using var stream = typeof(RunnerLogos).Assembly.GetManifestResourceStream($"logos/{runnerId}.png");
        if (stream == null) return null;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return Decode(ms.ToArray());
    }

    private static BitmapImage? ReadSaved(string file)
    {
        try { return File.Exists(file) ? Decode(File.ReadAllBytes(file)) : null; }
        catch (Exception) { return null; }   // unreadable: shown again after the next download
    }

    private static BitmapImage? Decode(byte[] bytes)
    {
        if (bytes.Length == 0) return null;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        // Twice the 44 px tile at 300% scaling. Set for the longer side: a very wide picture took over 1 GB otherwise.
        var size = BitmapFrame.Create(new MemoryStream(bytes),
            BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
        if (size.PixelWidth > size.PixelHeight) image.DecodePixelWidth = 264;
        else image.DecodePixelHeight = 264;
        image.StreamSource = new MemoryStream(bytes);
        image.EndInit();
        image.Freeze();
        return image;
    }
}
