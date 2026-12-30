// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// ViceNET (trevaun23/ViceNET): AI NPCs plugin for VISE.
/// Downloads ViceNet-*-vise.zip from GitHub Releases and extracts it into each chosen runner's mods/plugins folder.
/// Uses the shared ViseTargets() list so every VISE-capable runner is supported.
/// </summary>
public partial class MainWindow
{
    private const string ViceNetPage = "https://github.com/trevaun23/ViceNET";
    private const string ViceNetLatestApi = "https://api.github.com/repos/trevaun23/ViceNET/releases/latest";
    private const string ViceNetMarker = "vicenet.version.txt";

    private string? _viceNetLatestTag;
    private string? _viceNetLatestUrl;
    private bool _viceNetBusy;

    private static string ViceNetModsDir(string exeDir)
    {
        var trimmed = exeDir.TrimEnd('\\', '/');
        var parent = Path.GetFileName(trimmed).Equals("bin", StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(trimmed) ?? exeDir
            : exeDir;
        return Path.Combine(parent, "mods");
    }

    private static bool ViceNetIn(string exeDir) =>
        File.Exists(Path.Combine(ViceNetModsDir(exeDir), ViceNetMarker))
        || Directory.Exists(Path.Combine(ViceNetModsDir(exeDir), "ViceNet"));

    private List<(ViseTarget T, string Dir)> ViceNetInstalledRows()
    {
        var rows = new List<(ViseTarget, string)>();
        foreach (var t in ViseTargets())
        {
            var dir = ViseRunnerDir(t);
            if (dir != null && ViceNetIn(dir)) rows.Add((t, dir));
        }
        return rows;
    }

    private void RefreshViceNetPanel()
    {
        if (ViceNetInstallButton == null) return;
        var installed = ViceNetInstalledRows();
        ViceNetInstallButton.IsEnabled = !_viceNetBusy;
        ViceNetCheckButton.IsEnabled = !_viceNetBusy;
        ViceNetDeleteButton.IsEnabled = !_viceNetBusy && installed.Count > 0;
        ViceNetStatusText.Text = _viceNetBusy ? "Working..."
            : installed.Count == 0 ? "Not installed."
            : "Installed for: " + string.Join(", ", installed.Select(r => r.T.Runner.Title))
              + (_viceNetLatestTag != null ? $"  (Latest: {_viceNetLatestTag})" : "");
    }

    private async Task<bool> ViceNetFetchLatestAsync()
    {
        try
        {
            using var http = ModHttpClient();
            using var resp = await http.GetAsync(ViceNetLatestApi);
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var tag = JsonText(doc.RootElement, "tag_name");
            var url = FindAssetUrl(doc.RootElement, n => n.StartsWith("ViceNet-", StringComparison.OrdinalIgnoreCase) && n.EndsWith("-vise.zip", StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrEmpty(url)) throw new IOException("The latest ViceNET release has no ViceNet-*-vise.zip asset.");
            _viceNetLatestTag = tag;
            _viceNetLatestUrl = url;
            return true;
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not check ViceNET: " + ex.Message, "ViceNET", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private async void ViceNetCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_viceNetBusy) return;
        _viceNetBusy = true;
        RefreshViceNetPanel();
        try { await ViceNetFetchLatestAsync(); }
        finally
        {
            _viceNetBusy = false;
            RefreshViceNetPanel();
        }
    }

    private void ViceNetGitHub_Click(object sender, RoutedEventArgs e) => ExternalLink.Open(ViceNetPage);

    private List<ViseTarget>? ViceNetAskRunners()
    {
        var rows = new List<(ViseTarget T, CheckBox Box)>();
        foreach (var t in ViseTargets())
        {
            var installed = ViseRunnerInstalled(t);
            rows.Add((t, new CheckBox
            {
                Content = installed ? $"{t.Runner.Title}   ({Path.GetDirectoryName(t.ExePath!)})" : $"{t.Runner.Title}   (not installed)",
                IsEnabled = installed,
                IsChecked = installed && ViceNetIn(Path.GetDirectoryName(t.ExePath!)!),
                Margin = new Thickness(0, 0, 0, 8),
                FontSize = 13,
                Foreground = ThemeBrushes.Get("Text.Primary"),
            }));
        }
        if (!rows.Any(r => r.Box.IsEnabled))
        {
            LocBox.Show("No installed VISE-capable runner was found.", "ViceNET", MessageBoxButton.OK, MessageBoxImage.Information);
            return null;
        }
        var ok = new Button { Content = "Install", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 8, 18, 8), IsDefault = true };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        var win = NewDialog("ViceNET", 520, 220 + rows.Count * 32);
        var picked = false;
        ok.Click += (_, _) =>
        {
            if (rows.All(r => r.Box.IsChecked != true))
            {
                LocBox.Show(win, "Choose at least one runner.", "ViceNET", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            picked = true;
            win.Close();
        };
        var panel = new StackPanel();
        panel.Children.Add(Txt("Install ViceNET into:", 14, "Text.Heading"));
        foreach (var r in rows) panel.Children.Add(r.Box);
        win.Content = DialogLayout(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, ok, cancel);
        win.ShowDialog();
        return picked ? rows.Where(r => r.Box.IsChecked == true).Select(r => r.T).ToList() : null;
    }

    private async void ViceNetInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_viceNetBusy || ModBusy()) return;
        var chosen = ViceNetAskRunners();
        if (chosen == null || chosen.Count == 0) return;

        _viceNetBusy = true;
        RefreshViceNetPanel();
        var zipPath = Path.Combine(Path.GetTempPath(), $"vicenet-{Guid.NewGuid():N}.zip");
        try
        {
            if (_viceNetLatestUrl == null && !await ViceNetFetchLatestAsync()) return;
            using (var http = ModHttpClient())
            using (var resp = await http.GetAsync(_viceNetLatestUrl!))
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
                var modsDir = ViceNetModsDir(exeDir);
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
                File.WriteAllText(Path.Combine(modsDir, ViceNetMarker), _viceNetLatestTag ?? "installed");
            }
            LocBox.Show($"ViceNET {_viceNetLatestTag} installed.", "ViceNET", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not install ViceNET: " + ex.Message, "ViceNET", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
            _viceNetBusy = false;
            RefreshViceNetPanel();
        }
    }

    private void ViceNetDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_viceNetBusy || ModBusy()) return;
        var installed = ViceNetInstalledRows();
        if (installed.Count == 0) return;
        foreach (var (_, exeDir) in installed)
        {
            var modsDir = ViceNetModsDir(exeDir);
            try { var marker = Path.Combine(modsDir, ViceNetMarker); if (File.Exists(marker)) File.Delete(marker); } catch { }
            try { var dir = Path.Combine(modsDir, "ViceNet"); if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }
        RefreshViceNetPanel();
    }
}
