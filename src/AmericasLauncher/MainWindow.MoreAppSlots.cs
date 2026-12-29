// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// VISE More Tiles (grosskeks/More-App-slots): raises the phone app registry from 32 to 64 custom tiles
/// and removes stock-screen clone collisions. Installs vise-more-tiles.asi into each chosen runner's plugins\ folder.
/// </summary>
public partial class MainWindow
{
    private const string MoreAppSlotsPage = "https://github.com/grosskeks/More-App-slots";
    private const string MoreAppSlotsLatestApi = "https://api.github.com/repos/grosskeks/More-App-slots/releases/latest";
    private const string MoreAppSlotsFile = "vise-more-tiles.asi";

    private string? _masLatestTag;
    private string? _masLatestUrl;
    private bool _masBusy;

    private static string MoreAppSlotsPluginsDir(string exeDir) => Path.Combine(exeDir, "plugins");

    private static bool MoreAppSlotsIn(string exeDir) =>
        File.Exists(Path.Combine(MoreAppSlotsPluginsDir(exeDir), MoreAppSlotsFile));

    private List<(ViseTarget T, string Dir)> MoreAppSlotsInstalledRows()
    {
        var rows = new List<(ViseTarget, string)>();
        foreach (var t in ViseTargets())
        {
            var dir = ViseRunnerDir(t);
            if (dir != null && MoreAppSlotsIn(dir)) rows.Add((t, dir));
        }
        return rows;
    }

    private void RefreshMoreAppSlotsPanel()
    {
        if (MoreAppSlotsInstallButton == null) return;
        var installed = MoreAppSlotsInstalledRows();
        MoreAppSlotsInstallButton.IsEnabled = !_masBusy;
        MoreAppSlotsCheckButton.IsEnabled = !_masBusy;
        MoreAppSlotsDeleteButton.IsEnabled = !_masBusy && installed.Count > 0;
        MoreAppSlotsStatusText.Text = _masBusy ? "Working..."
            : installed.Count == 0 ? "Not installed."
            : "Installed for: " + string.Join(", ", installed.Select(r => r.T.Runner.Title))
              + (_masLatestTag != null ? $"  (Latest: {_masLatestTag})" : "");
    }

    private async Task<bool> MoreAppSlotsFetchLatestAsync()
    {
        try
        {
            using var http = ModHttpClient();
            using var resp = await http.GetAsync(MoreAppSlotsLatestApi);
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var tag = JsonText(doc.RootElement, "tag_name");
            var url = FindAssetUrl(doc.RootElement, n => n.Equals(MoreAppSlotsFile, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrEmpty(url)) throw new IOException($"The latest More-App-slots release has no {MoreAppSlotsFile} asset.");
            _masLatestTag = tag;
            _masLatestUrl = url;
            return true;
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not check VISE More Tiles: " + ex.Message, "VISE More Tiles", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private async void MoreAppSlotsCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_masBusy) return;
        _masBusy = true;
        RefreshMoreAppSlotsPanel();
        try { await MoreAppSlotsFetchLatestAsync(); }
        finally
        {
            _masBusy = false;
            RefreshMoreAppSlotsPanel();
        }
    }

    private void MoreAppSlotsGitHub_Click(object sender, RoutedEventArgs e) => ExternalLink.Open(MoreAppSlotsPage);

    private List<ViseTarget>? MoreAppSlotsAskRunners()
    {
        var rows = new List<(ViseTarget T, CheckBox Box)>();
        foreach (var t in ViseTargets())
        {
            var installed = ViseRunnerInstalled(t);
            rows.Add((t, new CheckBox
            {
                Content = installed ? $"{t.Runner.Title}   ({Path.GetDirectoryName(t.ExePath!)})" : $"{t.Runner.Title}   (not installed)",
                IsEnabled = installed,
                IsChecked = installed && MoreAppSlotsIn(Path.GetDirectoryName(t.ExePath!)!),
                Margin = new Thickness(0, 0, 0, 8),
                FontSize = 13,
                Foreground = ThemeBrushes.Get("Text.Primary"),
            }));
        }
        if (!rows.Any(r => r.Box.IsEnabled))
        {
            LocBox.Show("No installed VISE-capable runner was found.", "VISE More Tiles", MessageBoxButton.OK, MessageBoxImage.Information);
            return null;
        }
        var ok = new Button { Content = "Install", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 8, 18, 8), IsDefault = true };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        var win = NewDialog("VISE More Tiles", 520, 220 + rows.Count * 32);
        var picked = false;
        ok.Click += (_, _) =>
        {
            if (rows.All(r => r.Box.IsChecked != true))
            {
                LocBox.Show(win, "Choose at least one runner.", "VISE More Tiles", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            picked = true;
            win.Close();
        };
        var panel = new StackPanel();
        panel.Children.Add(Txt("Install VISE More Tiles into:", 14, "Text.Heading"));
        foreach (var r in rows) panel.Children.Add(r.Box);
        win.Content = DialogLayout(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, ok, cancel);
        win.ShowDialog();
        return picked ? rows.Where(r => r.Box.IsChecked == true).Select(r => r.T).ToList() : null;
    }

    private async void MoreAppSlotsInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_masBusy || ModBusy()) return;
        var chosen = MoreAppSlotsAskRunners();
        if (chosen == null || chosen.Count == 0) return;

        _masBusy = true;
        RefreshMoreAppSlotsPanel();
        var tempFile = Path.Combine(Path.GetTempPath(), $"more-app-slots-{Guid.NewGuid():N}.asi");
        try
        {
            if (_masLatestUrl == null && !await MoreAppSlotsFetchLatestAsync()) return;
            using (var http = ModHttpClient())
            using (var resp = await http.GetAsync(_masLatestUrl!))
            {
                resp.EnsureSuccessStatusCode();
                await using var input = await resp.Content.ReadAsStreamAsync();
                await using var output = File.Create(tempFile);
                await input.CopyToAsync(output);
            }

            foreach (var t in chosen)
            {
                var exeDir = ViseRunnerDir(t);
                if (exeDir == null) continue;
                var pluginsDir = MoreAppSlotsPluginsDir(exeDir);
                Directory.CreateDirectory(pluginsDir);
                File.Copy(tempFile, Path.Combine(pluginsDir, MoreAppSlotsFile), overwrite: true);
            }
            LocBox.Show($"VISE More Tiles {_masLatestTag} installed.", "VISE More Tiles", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not install VISE More Tiles: " + ex.Message, "VISE More Tiles", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
            _masBusy = false;
            RefreshMoreAppSlotsPanel();
        }
    }

    private void MoreAppSlotsDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_masBusy || ModBusy()) return;
        var installed = MoreAppSlotsInstalledRows();
        if (installed.Count == 0) return;
        foreach (var (_, exeDir) in installed)
        {
            try
            {
                var file = Path.Combine(MoreAppSlotsPluginsDir(exeDir), MoreAppSlotsFile);
                if (File.Exists(file)) File.Delete(file);
            }
            catch { }
        }
        RefreshMoreAppSlotsPanel();
    }
}
