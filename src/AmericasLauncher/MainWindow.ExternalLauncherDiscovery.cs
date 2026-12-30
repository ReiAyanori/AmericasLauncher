// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Text.Json;
using System.Windows;
using AmericasLauncher.Models;
using AmericasLauncher.Services;
using Microsoft.Win32;

namespace AmericasLauncher;

public partial class MainWindow
{
    private bool _externalDiscoveryBusy;
    private bool _externalDiscoveryInitialized;
    private DateTime _lastExternalDiscoveryUtc;

    private sealed record LauncherDiscoveryResult(List<ExternalLauncher> Launchers, int Ambiguous);

    // A root selected by the user is a boundary, not permission to recursively scan a drive.
    // At most two levels and 512 folders; never follow directory links or descend into a recognized launcher.
    private static LauncherDiscoveryResult DiscoverExternalLaunchers(string root)
    {
        FolderTransfer.CheckPath(root);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException(root);
        var queue = new Queue<(string Folder, int Depth)>();
        queue.Enqueue((root, 0));
        var results = new List<ExternalLauncher>();
        var ambiguous = 0;
        var visited = 0;
        while (queue.TryDequeue(out var current) && visited++ < 512)
        {
            try
            {
                if ((File.GetAttributes(current.Folder) & FileAttributes.ReparsePoint) != 0) continue;
                var exes = Directory.EnumerateFiles(current.Folder, "*.exe", SearchOption.TopDirectoryOnly)
                    .Where(p => (File.GetAttributes(p) & FileAttributes.ReparsePoint) == 0).ToArray();
                var launchers = exes.Where(IsDiscoveryLauncher).ToArray();
                if (launchers.Length > 1) { ambiguous++; continue; }
                if (launchers.Length == 1)
                {
                    var launcher = launchers[0];
                    var game = GuessDiscoveryGame(launcher, exes);
                    if (game != null)
                    {
                        results.Add(new ExternalLauncher(current.Folder, launcher, game));
                        continue;
                    }
                    // Never register an ambiguous generic launcher and never silently choose an unrelated exe.
                    ambiguous++;
                    continue;
                }
                if (current.Depth >= 2) continue;
                foreach (var child in Directory.EnumerateDirectories(current.Folder).Take(512))
                {
                    var name = Path.GetFileName(child);
                    if (new[] { "data", "cache", "logs", "mods", "assets", "storage", "native", "webview",
                        "shared-saves", "save-backups", "saves", "benchmarks" }.Contains(name, StringComparer.OrdinalIgnoreCase)
                        || name.StartsWith(".", StringComparison.Ordinal)) continue;
                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                        queue.Enqueue((child, current.Depth + 1));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return new(results, ambiguous);
    }

    private static bool IsDiscoveryLauncher(string exe)
    {
        var stem = Path.GetFileNameWithoutExtension(exe);
        // Our own launcher and helpers are not platforms to register.
        if (stem.Equals("AmericasLauncher", StringComparison.OrdinalIgnoreCase) ||
            stem.Equals("ReiAyanoriLauncher", StringComparison.OrdinalIgnoreCase)) return false;
        return stem.Equals("launch", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("launcher", StringComparison.OrdinalIgnoreCase)
            || stem.EndsWith("launcher", StringComparison.OrdinalIgnoreCase)
            || stem.EndsWith("-launch", StringComparison.OrdinalIgnoreCase)
            || stem.EndsWith("_launch", StringComparison.OrdinalIgnoreCase);
    }

    private static string? GuessDiscoveryGame(string launcher, string[] exes)
    {
        var stem = Path.GetFileNameWithoutExtension(launcher);
        var folder = Path.GetDirectoryName(launcher)!;
        foreach (var suffix in new[] { "-launcher", "_launcher", " launcher", "-launch", "_launch", "launcher" })
        {
            if (!stem.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) || stem.Length <= suffix.Length) continue;
            var sibling = Path.Combine(folder, stem[..^suffix.Length] + ".exe");
            if (exes.Contains(sibling, StringComparer.OrdinalIgnoreCase) && !IsDiscoveryLauncher(sibling)) return sibling;
        }

        // A generic Launch.exe is only a candidate if there is credible GTA VI
        // data/config evidence and a single non-helper engine executable.
        var data = Path.Combine(folder, "data");
        var config = Path.Combine(folder, "launcher-config.json");
        if (File.Exists(config) && (File.GetAttributes(config) & FileAttributes.ReparsePoint) == 0)
        {
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllText(config));
                if (json.RootElement.TryGetProperty("paths", out var paths)
                    && paths.TryGetProperty("dataDir", out var value) && value.GetString() is { Length: > 0 } configured)
                    data = Path.GetFullPath(configured, folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException) { }
        }
        if (!Directory.Exists(Path.Combine(data, "7952987A")) &&
            !Directory.Exists(Path.Combine(folder, "runner", "data", "7952987A"))) return null;
        var engines = exes.Where(p => !IsDiscoveryLauncher(p) &&
            !new[] { "update", "install", "uninstall", "setup", "crash", "helper", "tool", "redist", "benchmark" }
                .Any(x => Path.GetFileNameWithoutExtension(p).Contains(x, StringComparison.OrdinalIgnoreCase))).ToArray();
        return engines.Length == 1 ? engines[0] : null;
    }

    private async void InitializeExternalLauncherDiscovery(object sender, RoutedEventArgs e)
    {
        if (_externalDiscoveryInitialized) return;
        _externalDiscoveryInitialized = true;
        // Infer the common parent of already registered sibling launchers, without
        // hard-coding the user's drive letter or modifying any actual runner files.
        if (string.IsNullOrWhiteSpace(_config.ExternalLauncherRoot))
        {
            var parents = _config.ExternalLaunchers
                .Where(x => Directory.Exists(x.Folder))
                .Select(x => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(x.Folder)))
                .Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (parents.Count == 1 && parents[0] != null && Directory.GetParent(parents[0]!) != null)
            {
                _config.ExternalLauncherRoot = parents[0]!;
                _configService.Save(_config);
            }
        }
        ExternalLauncherRootBox.Text = _config.ExternalLauncherRoot;
        await DiscoverExternalLaunchersAsync(showResult: false, force: true);
    }

    private async void ChooseExternalLauncherRoot_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = Localizer.T("Choose the folder containing your launchers") };
        if (Directory.Exists(_config.ExternalLauncherRoot)) dlg.InitialDirectory = _config.ExternalLauncherRoot;
        if (dlg.ShowDialog(this) != true) return;
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dlg.FolderName));
        try { FolderTransfer.CheckPath(root); }
        catch (Exception ex) { LocBox.Show(ex.Message, "Launcher path", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        _config.ExternalLauncherRoot = root;
        ExternalLauncherRootBox.Text = root;
        _configService.Save(_config);
        await DiscoverExternalLaunchersAsync(showResult: true, force: true);
    }

    private async void ScanExternalLaunchers_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_config.ExternalLauncherRoot))
        {
            ChooseExternalLauncherRoot_Click(sender, e);
            return;
        }
        await DiscoverExternalLaunchersAsync(showResult: true, force: true);
    }

    private void RescanExternalLaunchersOnOpen()
    {
        if (_externalDiscoveryInitialized) _ = DiscoverExternalLaunchersAsync(showResult: false, force: false);
    }

    private async Task DiscoverExternalLaunchersAsync(bool showResult, bool force)
    {
        if (_externalDiscoveryBusy || string.IsNullOrWhiteSpace(_config.ExternalLauncherRoot)) return;
        if (!force && DateTime.UtcNow - _lastExternalDiscoveryUtc < TimeSpan.FromSeconds(20)) return;
        var root = _config.ExternalLauncherRoot;
        _externalDiscoveryBusy = true;
        _lastExternalDiscoveryUtc = DateTime.UtcNow;
        try
        {
            var result = await Task.Run(() => DiscoverExternalLaunchers(root));
            if (!SameExternalPath(root, _config.ExternalLauncherRoot)) return;
            var added = 0;
            var updated = 0;
            foreach (var proposed in result.Launchers)
            {
                if (_config.ExternalLauncherIgnoredFolders.Any(f => SameExternalPath(f, proposed.Folder))) continue;
                var existing = _config.ExternalLaunchers.FirstOrDefault(x => SameExternalPath(x.Folder, proposed.Folder));
                if (existing == null)
                {
                    _config.ExternalLaunchers.Add(proposed);
                    added++;
                }
                else if (string.IsNullOrEmpty(existing.GameExe) && SameExternalPath(existing.LauncherExe, proposed.LauncherExe))
                {
                    // Fill only a missing game executable. Never override a manually chosen path.
                    var i = _config.ExternalLaunchers.IndexOf(existing);
                    _config.ExternalLaunchers[i] = existing with { GameExe = proposed.GameExe };
                    updated++;
                }
            }
            if (added + updated > 0)
            {
                _configService.Save(_config);
                if (LaunchGameNavButton.IsChecked == true) RefreshExternalLaunchers();
            }
            if (showResult)
                LocBox.Show(string.Format(Localizer.T("Found {0} launchers. Added {1}; completed {2} missing game paths. {3} ambiguous folders require manual selection."), result.Launchers.Count, added, updated, result.Ambiguous),
                    "Launcher path", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            if (showResult) LocBox.Show(ex.Message, "Launcher path", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { _externalDiscoveryBusy = false; }
    }

    private void ExcludeDiscoveredLauncher(string folder)
    {
        if (!_config.ExternalLauncherIgnoredFolders.Any(x => SameExternalPath(x, folder)))
            _config.ExternalLauncherIgnoredFolders.Add(folder);
        // Caller saves the launcher list and exclusions together.
    }

    private void IncludeDiscoveredLauncher(string folder) =>
        _config.ExternalLauncherIgnoredFolders.RemoveAll(x => SameExternalPath(x, folder));
}
