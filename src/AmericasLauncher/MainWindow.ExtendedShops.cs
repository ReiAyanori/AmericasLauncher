// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// ExtendedShops (iMex6K/ExtendedShops): adds NPC styles and clothes to GTA VI's own shops, plus Play as 200+ story characters.
/// Downloads ExtendedShops-*.zip from GitHub Releases and extracts it into each chosen runner's mods folder.
/// Uses the shared ViseTargets() list so every VISE-capable runner is supported.
/// </summary>
public partial class MainWindow
{
    private const string ExtendedShopsPage = "https://github.com/iMex6K/ExtendedShops";
    private const string ExtendedShopsLatestApi = "https://api.github.com/repos/iMex6K/ExtendedShops/releases/latest";
    private const string ExtendedShopsMarker = "extendedshops.version.txt";

    private string? _extShopsLatestTag;
    private string? _extShopsLatestUrl;
    private bool _extShopsBusy;

    private static string ExtendedShopsModsDir(string exeDir)
    {
        var trimmed = exeDir.TrimEnd('\\', '/');
        var parent = Path.GetFileName(trimmed).Equals("bin", StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(trimmed) ?? exeDir
            : exeDir;
        return Path.Combine(parent, "mods");
    }

    private static bool ExtendedShopsIn(string exeDir) =>
        File.Exists(Path.Combine(ExtendedShopsModsDir(exeDir), ExtendedShopsMarker))
        || Directory.Exists(Path.Combine(ExtendedShopsModsDir(exeDir), "ExtendedShops"));

    private List<(ViseTarget T, string Dir)> ExtendedShopsInstalledRows()
    {
        var rows = new List<(ViseTarget, string)>();
        foreach (var t in ViseTargets())
        {
            var dir = ViseRunnerDir(t);
            if (dir != null && ExtendedShopsIn(dir)) rows.Add((t, dir));
        }
        return rows;
    }

    private void RefreshExtendedShopsPanel()
    {
        if (ExtendedShopsInstallButton == null) return;
        var installed = ExtendedShopsInstalledRows();
        ExtendedShopsInstallButton.IsEnabled = !_extShopsBusy;
        ExtendedShopsCheckButton.IsEnabled = !_extShopsBusy;
        ExtendedShopsDeleteButton.IsEnabled = !_extShopsBusy && installed.Count > 0;
        ExtendedShopsStatusText.Text = _extShopsBusy ? "Working..."
            : installed.Count == 0 ? "Not installed."
            : "Installed for: " + string.Join(", ", installed.Select(r => r.T.Runner.Title))
              + (_extShopsLatestTag != null ? $"  (Latest: {_extShopsLatestTag})" : "");
    }

    private async Task<bool> ExtendedShopsFetchLatestAsync()
    {
        try
        {
            using var http = ModHttpClient();
            using var resp = await http.GetAsync(ExtendedShopsLatestApi);
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var tag = JsonText(doc.RootElement, "tag_name");
            var url = FindAssetUrl(doc.RootElement, n => n.StartsWith("ExtendedShops-", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrEmpty(url)) throw new IOException("The latest ExtendedShops release has no ExtendedShops-*.zip asset.");
            _extShopsLatestTag = tag;
            _extShopsLatestUrl = url;
            return true;
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not check ExtendedShops: " + ex.Message, "ExtendedShops", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private async void ExtendedShopsCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_extShopsBusy) return;
        _extShopsBusy = true;
        RefreshExtendedShopsPanel();
        try { await ExtendedShopsFetchLatestAsync(); }
        finally
        {
            _extShopsBusy = false;
            RefreshExtendedShopsPanel();
        }
    }

    private void ExtendedShopsGitHub_Click(object sender, RoutedEventArgs e) => ExternalLink.Open(ExtendedShopsPage);

    private List<ViseTarget>? ExtendedShopsAskRunners()
    {
        var rows = new List<(ViseTarget T, CheckBox Box)>();
        foreach (var t in ViseTargets())
        {
            var installed = ViseRunnerInstalled(t);
            rows.Add((t, new CheckBox
            {
                Content = installed ? $"{t.Runner.Title}   ({Path.GetDirectoryName(t.ExePath!)})" : $"{t.Runner.Title}   (not installed)",
                IsEnabled = installed,
                IsChecked = installed && ExtendedShopsIn(Path.GetDirectoryName(t.ExePath!)!),
                Margin = new Thickness(0, 0, 0, 8),
                FontSize = 13,
                Foreground = ThemeBrushes.Get("Text.Primary"),
            }));
        }
        if (!rows.Any(r => r.Box.IsEnabled))
        {
            LocBox.Show("No installed VISE-capable runner was found.", "ExtendedShops", MessageBoxButton.OK, MessageBoxImage.Information);
            return null;
        }
        var ok = new Button { Content = "Install", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 8, 18, 8), IsDefault = true };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        var win = NewDialog("ExtendedShops", 520, 220 + rows.Count * 32);
        var picked = false;
        ok.Click += (_, _) =>
        {
            if (rows.All(r => r.Box.IsChecked != true))
            {
                LocBox.Show(win, "Choose at least one runner.", "ExtendedShops", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            picked = true;
            win.Close();
        };
        var panel = new StackPanel();
        panel.Children.Add(Txt("Install ExtendedShops into:", 14, "Text.Heading"));
        foreach (var r in rows) panel.Children.Add(r.Box);
        win.Content = DialogLayout(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, ok, cancel);
        win.ShowDialog();
        return picked ? rows.Where(r => r.Box.IsChecked == true).Select(r => r.T).ToList() : null;
    }

    private async void ExtendedShopsInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_extShopsBusy || ModBusy()) return;
        var chosen = ExtendedShopsAskRunners();
        if (chosen == null || chosen.Count == 0) return;

        _extShopsBusy = true;
        RefreshExtendedShopsPanel();
        var zipPath = Path.Combine(Path.GetTempPath(), $"extendedshops-{Guid.NewGuid():N}.zip");
        try
        {
            if (_extShopsLatestUrl == null && !await ExtendedShopsFetchLatestAsync()) return;
            using (var http = ModHttpClient())
            using (var resp = await http.GetAsync(_extShopsLatestUrl!))
            {
                resp.EnsureSuccessStatusCode();
                await using var input = await resp.Content.ReadAsStreamAsync();
                await using var output = File.Create(zipPath);
                await input.CopyToAsync(output);
            }

            foreach (var t in chosen)
            {
                var exeDir = ViseRunnerDir(t);
                if (exeDir == null) continue;
                var modsDir = ExtendedShopsModsDir(exeDir);
                Directory.CreateDirectory(modsDir);
                using var archive = ZipFile.OpenRead(zipPath);
                var fullRoot = Path.GetFullPath(modsDir) + Path.DirectorySeparatorChar;
                foreach (var entry in archive.Entries)
                {
                    var dest = Path.GetFullPath(Path.Combine(modsDir, entry.FullName));
                    if (!dest.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)) continue;
                    if (string.IsNullOrEmpty(entry.Name)) { Directory.CreateDirectory(dest); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, overwrite: true);
                }
                File.WriteAllText(Path.Combine(modsDir, ExtendedShopsMarker), _extShopsLatestTag ?? "installed");
            }
            LocBox.Show($"ExtendedShops {_extShopsLatestTag} installed.", "ExtendedShops", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not install ExtendedShops: " + ex.Message, "ExtendedShops", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
            _extShopsBusy = false;
            RefreshExtendedShopsPanel();
        }
    }

    private void ExtendedShopsDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_extShopsBusy || ModBusy()) return;
        var installed = ExtendedShopsInstalledRows();
        if (installed.Count == 0) return;
        foreach (var (_, exeDir) in installed)
        {
            var modsDir = ExtendedShopsModsDir(exeDir);
            try { var marker = Path.Combine(modsDir, ExtendedShopsMarker); if (File.Exists(marker)) File.Delete(marker); } catch { }
            try { var dir = Path.Combine(modsDir, "ExtendedShops"); if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }
        RefreshExtendedShopsPanel();
    }
}
