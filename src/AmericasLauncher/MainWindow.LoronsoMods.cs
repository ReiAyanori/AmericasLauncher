// SPDX-License-Identifier: GPL-2.0-only
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Four separate VISE plugin mods from LoronsoDev/gta6-vise-mods:
/// Auto Indicators, Immersive Lights, Radio Volume, and Realistic Damage.
/// Each downloads its own zip from GitHub Releases and extracts into the chosen runner's VISE folder.
/// </summary>
public partial class MainWindow
{
    private const string LoronsoPage = "https://github.com/LoronsoDev/gta6-vise-mods";
    private const string LoronsoLatestApi = "https://api.github.com/repos/LoronsoDev/gta6-vise-mods/releases/latest";

    private sealed class LoronsoMod(string caption, string assetPrefix, string asiFile, string? extraScript = null)
    {
        public string Caption { get; } = caption;
        public string AssetPrefix { get; } = assetPrefix;
        public string AsiFile { get; } = asiFile;
        public string? ExtraScript { get; } = extraScript;
        public string? LatestTag { get; set; }
        public string? LatestUrl { get; set; }
        public bool Busy { get; set; }
    }

    private readonly LoronsoMod _modAutoIndicators = new("Auto Indicators", "LoronsoDev-AutoIndicators-", "AutoIndicators.asi");
    private readonly LoronsoMod _modImmersiveLights = new("Immersive Lights", "LoronsoDev-ImmersiveLights-", "ImmersiveLights.asi");
    private readonly LoronsoMod _modRadioVolume = new("Radio Volume", "LoronsoDev-RadioVolume-", "RadioVolume.asi", "radio_volume_ui.luau");
    private readonly LoronsoMod _modRealisticDamage = new("Realistic Damage", "LoronsoDev-RealisticDamage-", "RealisticDamage.asi");

    private static bool LoronsoIn(LoronsoMod mod, string exeDir) =>
        File.Exists(Path.Combine(exeDir, "plugins", mod.AsiFile));

    private List<(ViseTarget T, string Dir)> LoronsoInstalledRows(LoronsoMod mod)
    {
        var rows = new List<(ViseTarget, string)>();
        foreach (var t in ViseTargets())
        {
            var dir = ViseRunnerDir(t);
            if (dir != null && LoronsoIn(mod, dir)) rows.Add((t, dir));
        }
        return rows;
    }

    private void RefreshLoronsoPanel(LoronsoMod mod, Button? installBtn, Button? checkBtn, Button? deleteBtn, TextBlock? statusText)
    {
        if (installBtn == null || checkBtn == null || deleteBtn == null || statusText == null) return;
        var installed = LoronsoInstalledRows(mod);
        installBtn.IsEnabled = !mod.Busy;
        checkBtn.IsEnabled = !mod.Busy;
        deleteBtn.IsEnabled = !mod.Busy && installed.Count > 0;
        statusText.Text = mod.Busy ? "Working..."
            : installed.Count == 0 ? "Not installed."
            : "Installed for: " + string.Join(", ", installed.Select(r => r.T.Runner.Title))
              + (mod.LatestTag != null ? $"  (Latest: {mod.LatestTag})" : "");
    }

    private async Task<bool> LoronsoFetchLatestAsync(LoronsoMod mod)
    {
        try
        {
            using var http = ModHttpClient();
            using var resp = await http.GetAsync(LoronsoLatestApi);
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var tag = JsonText(doc.RootElement, "tag_name");
            var url = FindAssetUrl(doc.RootElement, n =>
                n.StartsWith(mod.AssetPrefix, StringComparison.OrdinalIgnoreCase)
                && n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrEmpty(url)) throw new IOException($"The latest release has no {mod.AssetPrefix}*.zip asset.");
            mod.LatestTag = tag;
            mod.LatestUrl = url;
            return true;
        }
        catch (Exception ex)
        {
            LocBox.Show($"Could not check {mod.Caption}: " + ex.Message, mod.Caption, MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private List<ViseTarget>? LoronsoAskRunners(LoronsoMod mod)
    {
        var rows = new List<(ViseTarget T, CheckBox Box)>();
        foreach (var t in ViseTargets())
        {
            var installed = ViseRunnerInstalled(t);
            var dir = installed ? Path.GetDirectoryName(t.ExePath!)! : null;
            var hasVise = dir != null && (ViseInstalledVersion(dir) != null
                || (t.Runner.Id == RunnerIds.Suspect && (ViseInstalledVersion(SuspectPackage.Root) != null || ViseInstalledVersion(SuspectPackage.ModsDir) != null)));
            rows.Add((t, new CheckBox
            {
                Content = !installed ? $"{t.Runner.Title}   (not installed)"
                    : hasVise ? $"{t.Runner.Title}   ({dir})"
                    : $"{t.Runner.Title}   (VISE not installed)",
                IsEnabled = installed && hasVise,
                IsChecked = installed && hasVise && LoronsoIn(mod, dir!),
                Margin = new Thickness(0, 0, 0, 8),
                FontSize = 13,
                Foreground = ThemeBrushes.Get("Text.Primary"),
            }));
        }
        if (!rows.Any(r => r.Box.IsEnabled))
        {
            LocBox.Show($"{mod.Caption} is a VISE plugin. Install Vise Mod in a runner first.", mod.Caption, MessageBoxButton.OK, MessageBoxImage.Information);
            return null;
        }
        var ok = new Button { Content = "Install", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 8, 18, 8), IsDefault = true };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(18, 8, 18, 8), IsCancel = true };
        var win = NewDialog(mod.Caption, 520, 220 + rows.Count * 32);
        var picked = false;
        ok.Click += (_, _) =>
        {
            if (rows.All(r => r.Box.IsChecked != true))
            {
                LocBox.Show(win, "Choose at least one runner.", mod.Caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            picked = true;
            win.Close();
        };
        var panel = new StackPanel();
        panel.Children.Add(Txt($"Install {mod.Caption} into:", 14, "Text.Heading"));
        foreach (var r in rows) panel.Children.Add(r.Box);
        win.Content = DialogLayout(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, ok, cancel);
        win.ShowDialog();
        return picked ? rows.Where(r => r.Box.IsChecked == true).Select(r => r.T).ToList() : null;
    }

    private async Task LoronsoInstallAsync(LoronsoMod mod, Action refresh)
    {
        if (mod.Busy || ModBusy()) return;
        var chosen = LoronsoAskRunners(mod);
        if (chosen == null || chosen.Count == 0) return;

        mod.Busy = true;
        refresh();
        var zipPath = Path.Combine(Path.GetTempPath(), $"loronso-{Guid.NewGuid():N}.zip");
        try
        {
            if (mod.LatestUrl == null && !await LoronsoFetchLatestAsync(mod)) return;
            using (var http = ModHttpClient())
            using (var resp = await http.GetAsync(mod.LatestUrl!))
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
            LocBox.Show($"{mod.Caption} {mod.LatestTag} installed.", mod.Caption, MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            LocBox.Show($"Could not install {mod.Caption}: " + ex.Message, mod.Caption, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
            mod.Busy = false;
            refresh();
        }
    }

    private async Task LoronsoCheckAsync(LoronsoMod mod, Action refresh)
    {
        if (mod.Busy) return;
        mod.Busy = true;
        refresh();
        try { await LoronsoFetchLatestAsync(mod); }
        finally
        {
            mod.Busy = false;
            refresh();
        }
    }

    private void LoronsoDelete(LoronsoMod mod, Action refresh)
    {
        if (mod.Busy || ModBusy()) return;
        foreach (var (_, exeDir) in LoronsoInstalledRows(mod))
        {
            try { var asi = Path.Combine(exeDir, "plugins", mod.AsiFile); if (File.Exists(asi)) File.Delete(asi); } catch { }
            if (mod.ExtraScript != null)
            {
                try { var sc = Path.Combine(exeDir, "scripts", mod.ExtraScript); if (File.Exists(sc)) File.Delete(sc); } catch { }
            }
        }
        refresh();
    }

    private void LoronsoGitHub_Click(object sender, RoutedEventArgs e) => ExternalLink.Open(LoronsoPage);

    private void RefreshAutoIndicators() => RefreshLoronsoPanel(_modAutoIndicators, AutoIndicatorsInstallButton, AutoIndicatorsCheckButton, AutoIndicatorsDeleteButton, AutoIndicatorsStatusText);
    private void RefreshImmersiveLights() => RefreshLoronsoPanel(_modImmersiveLights, ImmersiveLightsInstallButton, ImmersiveLightsCheckButton, ImmersiveLightsDeleteButton, ImmersiveLightsStatusText);
    private void RefreshRadioVolume() => RefreshLoronsoPanel(_modRadioVolume, RadioVolumeInstallButton, RadioVolumeCheckButton, RadioVolumeDeleteButton, RadioVolumeStatusText);
    private void RefreshRealisticDamage() => RefreshLoronsoPanel(_modRealisticDamage, RealisticDamageInstallButton, RealisticDamageCheckButton, RealisticDamageDeleteButton, RealisticDamageStatusText);

    private async void AutoIndicatorsInstall_Click(object sender, RoutedEventArgs e) => await LoronsoInstallAsync(_modAutoIndicators, RefreshAutoIndicators);
    private async void AutoIndicatorsCheck_Click(object sender, RoutedEventArgs e) => await LoronsoCheckAsync(_modAutoIndicators, RefreshAutoIndicators);
    private void AutoIndicatorsDelete_Click(object sender, RoutedEventArgs e) => LoronsoDelete(_modAutoIndicators, RefreshAutoIndicators);

    private async void ImmersiveLightsInstall_Click(object sender, RoutedEventArgs e) => await LoronsoInstallAsync(_modImmersiveLights, RefreshImmersiveLights);
    private async void ImmersiveLightsCheck_Click(object sender, RoutedEventArgs e) => await LoronsoCheckAsync(_modImmersiveLights, RefreshImmersiveLights);
    private void ImmersiveLightsDelete_Click(object sender, RoutedEventArgs e) => LoronsoDelete(_modImmersiveLights, RefreshImmersiveLights);

    private async void RadioVolumeInstall_Click(object sender, RoutedEventArgs e) => await LoronsoInstallAsync(_modRadioVolume, RefreshRadioVolume);
    private async void RadioVolumeCheck_Click(object sender, RoutedEventArgs e) => await LoronsoCheckAsync(_modRadioVolume, RefreshRadioVolume);
    private void RadioVolumeDelete_Click(object sender, RoutedEventArgs e) => LoronsoDelete(_modRadioVolume, RefreshRadioVolume);

    private async void RealisticDamageInstall_Click(object sender, RoutedEventArgs e) => await LoronsoInstallAsync(_modRealisticDamage, RefreshRealisticDamage);
    private async void RealisticDamageCheck_Click(object sender, RoutedEventArgs e) => await LoronsoCheckAsync(_modRealisticDamage, RefreshRealisticDamage);
    private void RealisticDamageDelete_Click(object sender, RoutedEventArgs e) => LoronsoDelete(_modRealisticDamage, RefreshRealisticDamage);
}
