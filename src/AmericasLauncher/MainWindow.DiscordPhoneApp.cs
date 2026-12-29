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
/// Discord Phone App (CodeChrisB/DiscordPhoneMod): a VISE phone plugin that adds Discord as an app on the in-game phone.
/// </summary>
public partial class MainWindow
{
    private const string DiscordPhonePage = "https://github.com/CodeChrisB/DiscordPhoneMod";
    private const string DiscordPhoneLatestApi = "https://api.github.com/repos/CodeChrisB/DiscordPhoneMod/releases/latest";

    private string? _discordPhoneLatestTag;
    private string? _discordPhoneLatestUrl;
    private bool _discordPhoneBusy;

    private static bool DiscordPhoneIn(string exeDir) =>
        Directory.Exists(Path.Combine(exeDir, "plugins")) &&
        Directory.EnumerateFiles(Path.Combine(exeDir, "plugins"), "*discord*.asi", SearchOption.TopDirectoryOnly).Any();

    private List<(ViseTarget T, string Dir)> DiscordPhoneInstalledRows()
    {
        var rows = new List<(ViseTarget, string)>();
        foreach (var t in ViseTargets())
        {
            if (ViseRunnerDir(t) is not { } dir) continue;
            if (DiscordPhoneIn(dir)) rows.Add((t, dir));
        }
        return rows;
    }

    private void RefreshDiscordPhone()
    {
        var rows = DiscordPhoneInstalledRows();
        if (DiscordPhoneStatusText != null)
            DiscordPhoneStatusText.Text = rows.Count == 0
                ? "Not installed"
                : "Installed in: " + string.Join(", ", rows.Select(r => r.T.Runner.Title));
        if (DiscordPhoneDeleteButton != null)
            DiscordPhoneDeleteButton.IsEnabled = rows.Count > 0 && !_discordPhoneBusy;
        if (DiscordPhoneInstallButton != null)
            DiscordPhoneInstallButton.IsEnabled = !_discordPhoneBusy;
        if (DiscordPhoneCheckButton != null)
            DiscordPhoneCheckButton.IsEnabled = !_discordPhoneBusy;
    }

    private async Task<bool> ResolveDiscordPhoneLatestAsync()
    {
        using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, DiscordPhoneLatestApi);
        req.Headers.UserAgent.ParseAdd("AmericasLauncher");
        using var resp = await VodkaSource.Http.SendAsync(req);
        if (!resp.IsSuccessStatusCode) return false;
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
        string? url = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var n) ? n.GetString() : null;
                if (name != null && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    break;
                }
            }
        }
        if (string.IsNullOrWhiteSpace(url)) return false;
        _discordPhoneLatestTag = tag;
        _discordPhoneLatestUrl = url;
        return true;
    }

    private async void DiscordPhoneCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_discordPhoneBusy) return;
        _discordPhoneBusy = true;
        RefreshDiscordPhone();
        DiscordPhoneLogText.Text = "Checking GitHub for the latest release...";
        try
        {
            if (await ResolveDiscordPhoneLatestAsync())
                DiscordPhoneLogText.Text = $"Latest release: {_discordPhoneLatestTag}";
            else
                DiscordPhoneLogText.Text = "Could not find a release ZIP on GitHub.";
        }
        catch (Exception ex) { DiscordPhoneLogText.Text = "Check failed: " + ex.Message; }
        finally { _discordPhoneBusy = false; RefreshDiscordPhone(); }
    }

    private async void DiscordPhoneInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_discordPhoneBusy) return;
        var installed = ViseTargets()
            .Select(t => (T: t, Dir: ViseRunnerDir(t)))
            .Where(r => r.Dir != null)
            .Select(r => (r.T, Dir: r.Dir!, Vise: ViseInstalledVersion(r.Dir!) != null
                || (r.T.Runner.Id == RunnerIds.Suspect && (ViseInstalledVersion(SuspectPackage.Root) != null || ViseInstalledVersion(SuspectPackage.ModsDir) != null))))
            .ToList();
        if (!installed.Any(r => r.Vise))
        {
            LocBox.Show("Install VISE first on at least one runner.", "Discord Phone App", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var rows = installed.Select(r => (r.T, r.Dir, Box: new CheckBox
        {
            Content = r.Vise ? r.T.Runner.Title : $"{r.T.Runner.Title} (VISE not installed)",
            IsEnabled = r.Vise,
            Margin = new Thickness(0, 4, 0, 0),
        })).ToList();
        var pickedFlag = false;
        var win = NewDialog("Discord Phone App", 420, 360);
        var ok = new Button { Content = "Install", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(18, 6, 18, 6), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(16, 6, 16, 6), IsCancel = true };
        ok.Click += (_, _) =>
        {
            if (rows.All(r => r.Box.IsChecked != true))
            {
                LocBox.Show(win, "Choose at least one runner.", "Discord Phone App", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            pickedFlag = true;
            win.Close();
        };
        var panel = new StackPanel();
        panel.Children.Add(Txt("Install Discord Phone App into:", 14, "Text.Heading"));
        foreach (var r in rows) panel.Children.Add(r.Box);
        win.Content = DialogLayout(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, ok, cancel);
        win.ShowDialog();
        var picked = pickedFlag ? rows.Where(r => r.Box.IsChecked == true).Select(r => (r.T, r.Dir)).ToList() : new List<(ViseTarget T, string Dir)>();
        if (picked.Count == 0) return;

        _discordPhoneBusy = true;
        RefreshDiscordPhone();
        var tmp = Path.Combine(Path.GetTempPath(), $"americas-discord-phone-{Guid.NewGuid():N}");
        try
        {
            if (_discordPhoneLatestUrl == null && !await ResolveDiscordPhoneLatestAsync())
            {
                DiscordPhoneLogText.Text = "Could not find a release ZIP on GitHub.";
                return;
            }
            Directory.CreateDirectory(tmp);
            var zipPath = Path.Combine(tmp, "mod.zip");
            DiscordPhoneLogText.Text = $"Downloading {_discordPhoneLatestTag}...";
            await ReleaseDownload.DownloadAsync(VodkaSource.Http, _discordPhoneLatestUrl!, zipPath, null, CancellationToken.None);
            var extractDir = Path.Combine(tmp, "extracted");
            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);
            foreach (var (_, dir) in picked)
            {
                foreach (var sub in new[] { "plugins", "scripts" })
                {
                    var srcSub = Path.Combine(extractDir, sub);
                    if (!Directory.Exists(srcSub)) continue;
                    var dstSub = Path.Combine(dir, sub);
                    Directory.CreateDirectory(dstSub);
                    foreach (var file in Directory.EnumerateFiles(srcSub, "*", SearchOption.AllDirectories))
                    {
                        var rel = Path.GetRelativePath(srcSub, file);
                        var dst = Path.Combine(dstSub, rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                        File.Copy(file, dst, overwrite: true);
                    }
                }
            }
            DiscordPhoneLogText.Text = $"Installed {_discordPhoneLatestTag} into {picked.Count} runner(s).";
        }
        catch (Exception ex) { DiscordPhoneLogText.Text = "Install failed: " + ex.Message; }
        finally
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); } catch { }
            _discordPhoneBusy = false;
            RefreshDiscordPhone();
        }
    }

    private void DiscordPhoneDelete_Click(object sender, RoutedEventArgs e)
    {
        var rows = DiscordPhoneInstalledRows();
        if (rows.Count == 0) return;
        foreach (var (_, dir) in rows)
        {
            var plugins = Path.Combine(dir, "plugins");
            if (Directory.Exists(plugins))
                foreach (var f in Directory.EnumerateFiles(plugins, "*discord*.asi", SearchOption.TopDirectoryOnly))
                    try { File.Delete(f); } catch { }
        }
        DiscordPhoneLogText.Text = "Removed Discord Phone App from installed runners.";
        RefreshDiscordPhone();
    }

    private void DiscordPhoneGitHub_Click(object sender, RoutedEventArgs e) => ExternalLink.Open(DiscordPhonePage);
}
