// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// VI Emotes (skicarver522/VI-Emotes): 157 Fortnite-style emotes, wheel, group emotes, Conga Line and Party Mode
/// powered by a native C++20 pose engine (vi-emotes-pose.asi) for VISE.
/// Extracts the full VI-Emotes-*.zip (skipping hotfix/update zips) into each chosen runner's VISE root folder.
/// </summary>
public partial class MainWindow
{
    private const string ViEmotesPage = "https://github.com/skicarver522/VI-Emotes";
    private const string ViEmotesLatestApi = "https://api.github.com/repos/skicarver522/VI-Emotes/releases/latest";
    private const string ViEmotesMarker = "vi-emotes-pose.asi";

    private string? _viEmotesLatestTag;
    private string? _viEmotesLatestUrl;
    private bool _viEmotesBusy;

    private static bool ViEmotesIn(string exeDir) =>
        File.Exists(Path.Combine(exeDir, "plugins", ViEmotesMarker));

    private List<(ViseTarget T, string Dir)> ViEmotesInstalledRows()
    {
        var rows = new List<(ViseTarget, string)>();
        foreach (var t in ViseTargets())
        {
            var dir = ViseRunnerDir(t);
            if (dir != null && ViEmotesIn(dir)) rows.Add((t, dir));
        }
        return rows;
    }

    private void RefreshViEmotesPanel()
    {
        if (ViEmotesInstallButton == null) return;
        var installed = ViEmotesInstalledRows();
        ViEmotesInstallButton.IsEnabled = !_viEmotesBusy;
        ViEmotesCheckButton.IsEnabled = !_viEmotesBusy;
        ViEmotesDeleteButton.IsEnabled = !_viEmotesBusy && installed.Count > 0;
        ViEmotesStatusText.Text = _viEmotesBusy ? "Working..."
            : installed.Count == 0 ? "Not installed."
            : "Installed for: " + string.Join(", ", installed.Select(r => r.T.Runner.Title))
              + (_viEmotesLatestTag != null ? $"  (Latest: {_viEmotesLatestTag})" : "");
    }

    private async Task<bool> ViEmotesFetchLatestAsync()
    {
        try
        {
            using var http = ModHttpClient();
            using var resp = await http.GetAsync(ViEmotesLatestApi);
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var tag = JsonText(doc.RootElement, "tag_name");
            var url = FindAssetUrl(doc.RootElement, n =>
                n.StartsWith("VI-Emotes-", StringComparison.OrdinalIgnoreCase)
                && n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                && !n.Contains("hotfix", StringComparison.OrdinalIgnoreCase)
                && !n.Contains("update", StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrEmpty(url)) throw new IOException("The latest VI Emotes release has no full VI-Emotes-*.zip asset.");
            _viEmotesLatestTag = tag;
            _viEmotesLatestUrl = url;
            return true;
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not check VI Emotes: " + ex.Message, "VI Emotes", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private async void ViEmotesCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_viEmotesBusy) return;
        _viEmotesBusy = true;
        RefreshViEmotesPanel();
        try { await ViEmotesFetchLatestAsync(); }
        finally
        {
            _viEmotesBusy = false;
            RefreshViEmotesPanel();
        }
    }

    private void ViEmotesGitHub_Click(object sender, RoutedEventArgs e) => ExternalLink.Open(ViEmotesPage);

    private List<ViseTarget>? ViEmotesAskRunners()
    {
        var rows = new List<(ViseTarget T, CheckBox Box)>();
        foreach (var t in ViseTargets())
        {
            var installed = ViseRunnerInstalled(t);
            rows.Add((t, new CheckBox
            {
                Content = installed ? $"{t.Runner.Title}   ({Path.GetDirectoryName(t.ExePath!)})" : $"{t.Runner.Title}   (not installed)",
                IsEnabled = installed,
                IsChecked = installed && ViEmotesIn(Path.GetDirectoryName(t.ExePath!)!),
                Margin = new Thickness(0, 0, 0, 8),
                FontSize = 13,
                Foreground = ThemeBrushes.Get("Text.Primary"),
            }));
        }
        if (!rows.Any(r => r.Box.IsEnabled))
        {
            LocBox.Show("No installed VISE-capable runner was found.", "VI Emotes", MessageBoxButton.OK, MessageBoxImage.Information);
            return null;
        }
        var ok = new Button { Content = "Install", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 8, 18, 8), IsDefault = true };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        var win = NewDialog("VI Emotes", 520, 220 + rows.Count * 32);
        var picked = false;
        ok.Click += (_, _) =>
        {
            if (rows.All(r => r.Box.IsChecked != true))
            {
                LocBox.Show(win, "Choose at least one runner.", "VI Emotes", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            picked = true;
            win.Close();
        };
        var panel = new StackPanel();
        panel.Children.Add(Txt("Install VI Emotes into:", 14, "Text.Heading"));
        foreach (var r in rows) panel.Children.Add(r.Box);
        win.Content = DialogLayout(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, ok, cancel);
        win.ShowDialog();
        return picked ? rows.Where(r => r.Box.IsChecked == true).Select(r => r.T).ToList() : null;
    }

    private async void ViEmotesInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_viEmotesBusy || ModBusy()) return;
        var chosen = ViEmotesAskRunners();
        if (chosen == null || chosen.Count == 0) return;

        _viEmotesBusy = true;
        RefreshViEmotesPanel();
        var zipPath = Path.Combine(Path.GetTempPath(), $"vi-emotes-{Guid.NewGuid():N}.zip");
        try
        {
            if (_viEmotesLatestUrl == null && !await ViEmotesFetchLatestAsync()) return;
            using (var http = ModHttpClient())
            using (var resp = await http.GetAsync(_viEmotesLatestUrl!))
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
                using var archive = ZipFile.OpenRead(zipPath);
                var fullRoot = Path.GetFullPath(exeDir) + Path.DirectorySeparatorChar;
                foreach (var entry in archive.Entries)
                {
                    var dest = Path.GetFullPath(Path.Combine(exeDir, entry.FullName));
                    if (!dest.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)) continue;
                    if (string.IsNullOrEmpty(entry.Name)) { Directory.CreateDirectory(dest); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, overwrite: true);
                }
            }
            LocBox.Show($"VI Emotes {_viEmotesLatestTag} installed.", "VI Emotes", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            LocBox.Show("Could not install VI Emotes: " + ex.Message, "VI Emotes", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
            _viEmotesBusy = false;
            RefreshViEmotesPanel();
        }
    }

    private void ViEmotesDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_viEmotesBusy || ModBusy()) return;
        var installed = ViEmotesInstalledRows();
        if (installed.Count == 0) return;
        foreach (var (_, exeDir) in installed)
        {
            try { var asi = Path.Combine(exeDir, "plugins", ViEmotesMarker); if (File.Exists(asi)) File.Delete(asi); } catch { }
            try { var ini = Path.Combine(exeDir, "plugins", "vi-emotes-pose.ini"); if (File.Exists(ini)) File.Delete(ini); } catch { }
        }
        RefreshViEmotesPanel();
    }
}
