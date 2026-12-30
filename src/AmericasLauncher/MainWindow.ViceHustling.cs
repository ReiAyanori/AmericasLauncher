// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// VICEHUSTLING (Sylvester404/VICEHUSTLING): drug-dealing career phone app (TRAP) for VISE.
/// Downloads VICEHUSTLING-*.zip (excluding -source.zip) from GitHub Releases and extracts it into each chosen runner's mods folder.
/// </summary>
public partial class MainWindow
{
    private const string ViceHustlingPage = "https://github.com/Sylvester404/VICEHUSTLING";
    private const string ViceHustlingLatestApi = "https://api.github.com/repos/Sylvester404/VICEHUSTLING/releases/latest";
    private const string ViceHustlingMarker = "vicehustling.version.txt";

    private string? _vhLatestTag;
    private string? _vhLatestUrl;
    private bool _vhBusy;

    private static string ViceHustlingModsDir(string exeDir)
    {
        var trimmed = exeDir.TrimEnd('\\', '/');
        var parent = Path.GetFileName(trimmed).Equals("bin", StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(trimmed) ?? exeDir
            : exeDir;
        return Path.Combine(parent, "mods");
    }

    private static bool ViceHustlingIn(string exeDir) =>
        File.Exists(Path.Combine(ViceHustlingModsDir(exeDir), ViceHustlingMarker))
        || Directory.Exists(Path.Combine(ViceHustlingModsDir(exeDir), "VICEHUSTLING"));

    private List<(ViseTarget T, string Dir)> ViceHustlingInstalledRows()
    {
        var rows = new List<(ViseTarget, string)>();
        foreach (var t in ViseTargets())
        {
            var dir = ViseRunnerDir(t);
            if (dir != null && ViceHustlingIn(dir)) rows.Add((t, dir));
        }
        return rows;
    }

    private void RefreshViceHustlingPanel()
    {
        if (ViceHustlingInstallButton == null) return;
        var installed = ViceHustlingInstalledRows();
        ViceHustlingInstallButton.IsEnabled = !_vhBusy;
        ViceHustlingCheckButton.IsEnabled = !_vhBusy;
        ViceHustlingDeleteButton.IsEnabled = !_vhBusy && installed.Count > 0;
        ViceHustlingStatusText.Text = _vhBusy ? "Working..."
            : installed.Count == 0 ? "Not installed."
            : "Installed for: " + string.Join(", ", installed.Select(r => r.T.Runner.Title))
              + (_vhLatestTag != null ? $"  (Latest: {_vhLatestTag})" : "");
    }

    private async Task<bool> ViceHustlingFetchLatestAsync()
    {
        try
        {
            using var http = ModHttpClient();
            using var resp = await http.GetAsync(ViceHustlingLatestApi);
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var tag = JsonText(doc.RootElement, "tag_name");
            var url = FindAssetUrl(doc.RootElement, n =>
                n.StartsWith("VICEHUSTLING-", StringComparison.OrdinalIgnoreCase)
                && n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                && !n.Contains("source", StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrEmpty(url)) throw new IOException("The latest VICEHUSTLING release has no VICEHUSTLING-*.zip asset.");
            _vhLatestTag = tag;
            _vhLatestUrl = url;
            return true;
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not check VICEHUSTLING: " + ex.Message, "VICEHUSTLING", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private async void ViceHustlingCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_vhBusy) return;
        _vhBusy = true;
        RefreshViceHustlingPanel();
        try { await ViceHustlingFetchLatestAsync(); }
        finally
        {
            _vhBusy = false;
            RefreshViceHustlingPanel();
        }
    }

    private void ViceHustlingGitHub_Click(object sender, RoutedEventArgs e) => ExternalLink.Open(ViceHustlingPage);

    private List<ViseTarget>? ViceHustlingAskRunners()
    {
        var rows = new List<(ViseTarget T, CheckBox Box)>();
        foreach (var t in ViseTargets())
        {
            var installed = ViseRunnerInstalled(t);
            rows.Add((t, new CheckBox
            {
                Content = installed ? $"{t.Runner.Title}   ({Path.GetDirectoryName(t.ExePath!)})" : $"{t.Runner.Title}   (not installed)",
                IsEnabled = installed,
                IsChecked = installed && ViceHustlingIn(Path.GetDirectoryName(t.ExePath!)!),
                Margin = new Thickness(0, 0, 0, 8),
                FontSize = 13,
                Foreground = ThemeBrushes.Get("Text.Primary"),
            }));
        }
        if (!rows.Any(r => r.Box.IsEnabled))
        {
            LocBox.Show("No installed VISE-capable runner was found.", "VICEHUSTLING", MessageBoxButton.OK, MessageBoxImage.Information);
            return null;
        }
        var ok = new Button { Content = "Install", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 8, 18, 8), IsDefault = true };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        var win = NewDialog("VICEHUSTLING", 520, 220 + rows.Count * 32);
        var picked = false;
        ok.Click += (_, _) =>
        {
            if (rows.All(r => r.Box.IsChecked != true))
            {
                LocBox.Show(win, "Choose at least one runner.", "VICEHUSTLING", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            picked = true;
            win.Close();
        };
        var panel = new StackPanel();
        panel.Children.Add(Txt("Install VICEHUSTLING into:", 14, "Text.Heading"));
        foreach (var r in rows) panel.Children.Add(r.Box);
        win.Content = DialogLayout(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, ok, cancel);
        win.ShowDialog();
        return picked ? rows.Where(r => r.Box.IsChecked == true).Select(r => r.T).ToList() : null;
    }

    private async void ViceHustlingInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_vhBusy || ModBusy()) return;
        var chosen = ViceHustlingAskRunners();
        if (chosen == null || chosen.Count == 0) return;

        _vhBusy = true;
        RefreshViceHustlingPanel();
        var zipPath = Path.Combine(Path.GetTempPath(), $"vicehustling-{Guid.NewGuid():N}.zip");
        try
        {
            if (_vhLatestUrl == null && !await ViceHustlingFetchLatestAsync()) return;
            using (var http = ModHttpClient())
            using (var resp = await http.GetAsync(_vhLatestUrl!))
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
                var modsDir = ViceHustlingModsDir(exeDir);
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
                File.WriteAllText(Path.Combine(modsDir, ViceHustlingMarker), _vhLatestTag ?? "installed");
            }
            LocBox.Show($"VICEHUSTLING {_vhLatestTag} installed.", "VICEHUSTLING", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not install VICEHUSTLING: " + ex.Message, "VICEHUSTLING", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
            _vhBusy = false;
            RefreshViceHustlingPanel();
        }
    }

    private void ViceHustlingDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_vhBusy || ModBusy()) return;
        var installed = ViceHustlingInstalledRows();
        if (installed.Count == 0) return;
        foreach (var (_, exeDir) in installed)
        {
            var modsDir = ViceHustlingModsDir(exeDir);
            try { var marker = Path.Combine(modsDir, ViceHustlingMarker); if (File.Exists(marker)) File.Delete(marker); } catch { }
            try { var dir = Path.Combine(modsDir, "VICEHUSTLING"); if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }
        RefreshViceHustlingPanel();
    }
}
