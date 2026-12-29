// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;

namespace AmericasLauncher;

/// <summary>
/// Modern Game Settings dialog for Suspect (Classic &amp; Native): edits the important keys in data\7952987A\settings.ini
/// while preserving all comments and untouched lines.
/// </summary>
public partial class MainWindow
{
    private const string SuspectUltimateId = "9PN4LLBR8RCH";
    private const string SuspectViceCityId = "9PLVSSH8849X";

    private void SuspectGameSettings_Click(object sender, RoutedEventArgs e) => ShowSuspectGameSettings();

    private static string SuspectSettingsPath(bool native)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var alt = Path.Combine(local, native ? "suspect-native" : "suspect-classic", "data", "7952987A", "settings.ini");
        if (File.Exists(alt)) return alt;
        var primary = Path.Combine(SuspectPackage.DirFor(native), "data", "7952987A", "settings.ini");
        if (File.Exists(primary)) return primary;
        return alt;
    }

    private static string? SuspectIniKey(string line)
    {
        var t = line.Trim();
        if (t.Length == 0 || t[0] is ';' or '#' or '[') return null;
        var eq = t.IndexOf('=');
        return eq <= 0 ? null : t[..eq].Trim();
    }

    private static Dictionary<string, string> LoadSuspectSettings(string path)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) return map;
        foreach (var line in File.ReadAllLines(path))
        {
            if (SuspectIniKey(line) is not { } key) continue;
            var value = line[(line.IndexOf('=') + 1)..].Split(';', '#')[0].Trim();
            map[key] = value;
        }
        return map;
    }

    private static void SaveSuspectSettings(string path, IReadOnlyDictionary<string, string> changes)
    {
        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string> { "[picture]" };
        var updated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < lines.Count; i++)
        {
            if (SuspectIniKey(lines[i]) is not { } key) continue;
            if (changes.TryGetValue(key, out var val))
            {
                lines[i] = $"{key} = {val}";
                updated.Add(key);
            }
        }
        foreach (var (key, val) in changes)
            if (!updated.Contains(key))
                lines.Add($"{key} = {val}");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join("\r\n", lines) + "\r\n");
    }

    private (bool Ultimate, bool ViceCity) ReadSuspectDlc()
    {
        var env = _launchStore.Get(RunnerIds.Suspect)?.Env;
        var raw = env != null && env.TryGetValue("SUSPECT_NATIVE_OWNED", out var n) ? n
            : env != null && env.TryGetValue("SUSPECT_OWNED", out var c) ? c
            : "";
        return (raw.Contains(SuspectUltimateId, StringComparison.OrdinalIgnoreCase),
                raw.Contains(SuspectViceCityId, StringComparison.OrdinalIgnoreCase));
    }

    private string? SaveSuspectDlc(bool ultimate, bool viceCity)
    {
        var options = _launchStore.Get(RunnerIds.Suspect);
        var env = new Dictionary<string, string>(options?.Env ?? new(), StringComparer.OrdinalIgnoreCase);
        var ids = new List<string>();
        if (ultimate) ids.Add(SuspectUltimateId);
        if (viceCity) ids.Add(SuspectViceCityId);
        if (ids.Count > 0)
        {
            var joined = string.Join(",", ids);
            env["SUSPECT_OWNED"] = joined;
            env["SUSPECT_NATIVE_OWNED"] = joined;
        }
        else
        {
            env.Remove("SUSPECT_OWNED");
            env.Remove("SUSPECT_NATIVE_OWNED");
        }
        _launchStore.Set(RunnerIds.Suspect, new RunnerLaunchOptions { Env = env, ExtraArgs = options?.ExtraArgs ?? "" });
        return _launchStore.Save();
    }

    private void ShowSuspectGameSettings()
    {
        var native = SuspectIsNative;
        var path = SuspectSettingsPath(native);
        var values = LoadSuspectSettings(path);
        var edition = native ? "Native" : "Classic";
        var (hasUltimate, hasViceCity) = ReadSuspectDlc();

        static string Nice(string v) => v switch
        {
            "default" => "Default",
            "dlss" => "DLSS", "fsr" => "FSR", "dittosr" => "DittoSR", "mvfg" => "MVFG", "ditto" => "DittoSR",
            "unlimited" => "Unlimited",
            "boost" => "Boost",
            "on" => "On", "off" => "Off",
            _ => v.Length > 0 && char.IsLetter(v[0]) ? char.ToUpperInvariant(v[0]) + v[1..] : v,
        };

        ComboBox Combo(string[] choices, string current)
        {
            var box = new ComboBox
            {
                Style = (Style)FindResource("ModernComboBox"),
                MinWidth = 195,
                Padding = new Thickness(10, 4, 10, 4),
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            foreach (var c in choices) box.Items.Add(new ComboBoxItem { Content = Nice(c), Tag = c });
            var idx = Array.FindIndex(choices, c => string.Equals(c, current, StringComparison.OrdinalIgnoreCase));
            box.SelectedIndex = Math.Max(0, idx);
            return box;
        }
        static string Chosen(ComboBox box) => (string)((ComboBoxItem)box.SelectedItem).Tag;

        UIElement Row(string label, FrameworkElement control)
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = ThemeBrushes.Get("Text.Body"),
                Margin = new Thickness(0, 0, 10, 0),
            });
            Grid.SetColumn(control, 1);
            row.Children.Add(control);
            return row;
        }

        Border Section(string title, string subtitle, UIElement content)
        {
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeBrushes.Get("Text.Heading"),
            });
            stack.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 11,
                Foreground = ThemeBrushes.Get("Text.Muted"),
                Margin = new Thickness(0, 1, 0, 6),
            });
            stack.Children.Add(content);
            return new Border
            {
                Background = ThemeBrushes.Get("Surface.Field"),
                BorderBrush = ThemeBrushes.Get("Border.Card"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 0, 0, 10),
                Child = stack,
            };
        }

        CheckBox Toggle(string key, string label, bool? forceChecked = null)
        {
            var isChecked = forceChecked ?? values.GetValueOrDefault(key, "default").Equals("on", StringComparison.OrdinalIgnoreCase);
            return new CheckBox
            {
                Content = label,
                IsChecked = isChecked,
                Tag = key,
                FontSize = 12.5,
                Foreground = ThemeBrushes.Get("Text.Body"),
                Margin = new Thickness(0, 3, 18, 3),
            };
        }

        string Get(string key) => values.GetValueOrDefault(key, "default");

        var comboSpecs = new (string Key, string Label, string[] Choices)[]
        {
            ("language", "Language", new[] { "default", "en", "de", "fr", "pl", "tr", "zh-CN", "zh-TW", "es", "pt-BR", "ru", "it", "cs" }),
            ("resolution", "Resolution", new[] { "default", "3840x2160", "5120x1440", "3440x1440", "2560x1440", "1920x1080", "1664x936", "1280x720" }),
            ("frame_rate", "Frame-rate cap", new[] { "default", "30", "40", "60", "120", "144", "240", "unlimited" }),
            ("upscaler", "Upscaler", new[] { "default", "off", "dlss", "fsr", "dittosr" }),
            ("upscaler_mode", "Upscaler mode", new[] { "default", "native", "ultra quality", "quality", "balanced", "performance", "ultra performance" }),
            ("upscaler_sharpening", "Sharpening", new[] { "default", "off", "0.1", "0.2", "0.3", "0.4", "0.5", "0.6", "0.7", "0.8", "0.9", "1" }),
            ("frame_generation", "Frame generation", new[] { "default", "off", "2x", "3x", "4x", "5x", "6x" }),
            ("frame_generator", "Frame generator", new[] { "default", "dlss", "fsr", "mvfg", "ditto" }),
            ("reflex", "NVIDIA Reflex", new[] { "default", "off", "on", "boost" }),
            ("frame_warp", "NVIDIA Frame Warp", new[] { "default", "off", "on" }),
            ("texture_detail", "Texture detail", new[] { "default", "full", "1 level down", "2 levels down" }),
            ("crowd_density", "Crowd density", new[] { "default", "0%", "10%", "25%", "40%", "50%", "65%", "75%", "85%", "100%", "125%", "150%" }),
            ("traffic_density", "Traffic density", new[] { "default", "0%", "10%", "25%", "40%", "50%", "65%", "75%", "85%", "100%", "125%", "150%" }),
            ("draw_distance", "Draw distance", new[] { "default", "20%", "30%", "40%", "50%", "60%", "70%", "80%", "90%", "100%", "125%", "150%" }),
        };

        var combos = new Dictionary<string, ComboBox>();
        var displayStack = new StackPanel();
        var perfStack = new StackPanel();
        for (var i = 0; i < comboSpecs.Length; i++)
        {
            var (key, label, choices) = comboSpecs[i];
            var box = Combo(choices, Get(key));
            combos[key] = box;
            (i < 8 ? displayStack : perfStack).Children.Add(Row(label, box));
        }

        var dlcUltimate = Toggle("_dlc_ultimate", "DLC: Ultimate Edition", hasUltimate);
        var dlcViceCity = Toggle("_dlc_vicecity", "DLC: Vice City Pack", hasViceCity);

        var toggles = new[]
        {
            Toggle("nvapi_cvv", "NVAPI CPU-Visible VRAM (CVV)"),
            Toggle("first_person", "First-person view (F7)"),
            Toggle("motion_blur", "Motion blur"),
            Toggle("vignette", "Vignette"),
            Toggle("aim_vignette", "Aim vignette"),
            Toggle("depth_of_field", "Depth of field"),
            Toggle("lens_flare", "Lens flare"),
            Toggle("heat_haze", "Heat haze"),
            Toggle("dark_edges", "Dark edges"),
            Toggle("screen_overlay", "Screen overlay"),
            dlcUltimate,
            dlcViceCity,
        };
        var toggleWrap = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        foreach (var t in toggles) toggleWrap.Children.Add(t);

        var cols = new Grid();
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var leftCard = Section("Display & Upscaling", "Resolution, frame pacing, upscaler and frame generation.", displayStack);
        var rightCard = Section("Latency & World", "Reflex, Frame Warp, texture detail and draw distances.", perfStack);
        Grid.SetColumn(rightCard, 2);
        cols.Children.Add(leftCard);
        cols.Children.Add(rightCard);

        var effectsCard = Section("Features, Post-Processing & DLC", "Menu style is changed in-game (F10). DLC toggles update SUSPECT_OWNED / SUSPECT_NATIVE_OWNED.", toggleWrap);

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        header.Children.Add(new TextBlock
        {
            Text = $"Suspect {edition} — Game Settings",
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeBrushes.Get("Text.Heading"),
        });
        header.Children.Add(new TextBlock
        {
            Text = path,
            FontSize = 11,
            Foreground = ThemeBrushes.Get("Text.Muted"),
            Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var status = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11.5,
            Foreground = ThemeBrushes.Get("Text.Muted"),
            Text = "Changes apply to settings.ini. Resolution and CVV apply on next start.",
        };

        var root = new StackPanel { Margin = new Thickness(18, 12, 18, 6) };
        root.Children.Add(header);
        root.Children.Add(cols);
        root.Children.Add(effectsCard);
        root.Children.Add(status);

        var heapBtn = new Button { Content = "Nvidia Shader Heap", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0) };
        if (!_config.SeenNewTags.Contains("suspect:nvheap"))
        {
            heapBtn.SetResourceReference(Control.BackgroundProperty, "Badge.AttentionSurface");
            heapBtn.SetResourceReference(Control.ForegroundProperty, "Status.AttentionStrong");
            heapBtn.SetResourceReference(Control.BorderBrushProperty, "Accent.Gold");
        }
        var openBtn = new Button { Content = "Open settings.ini", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0) };
        var saveBtn = new Button { Content = "Save", Style = (Style)FindResource("PatriotBlueButton"), Padding = new Thickness(20, 7, 20, 7), Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var closeBtn = new Button { Content = "Close", Style = (Style)FindResource("SecondaryButton"), Padding = new Thickness(16, 7, 16, 7), IsCancel = true };

        var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(heapBtn, Dock.Left);
        footer.Children.Add(heapBtn);
        DockPanel.SetDock(closeBtn, Dock.Right);
        DockPanel.SetDock(saveBtn, Dock.Right);
        DockPanel.SetDock(openBtn, Dock.Right);
        footer.Children.Add(closeBtn);
        footer.Children.Add(saveBtn);
        footer.Children.Add(openBtn);

        var window = NewDialog($"Suspect {edition} — Game Settings", 960, 630);
        window.SizeToContent = SizeToContent.Height;
        var outer = new DockPanel { Margin = new Thickness(18, 0, 18, 14) };
        DockPanel.SetDock(footer, Dock.Bottom);
        outer.Children.Add(footer);
        outer.Children.Add(root);
        window.Content = outer;

        heapBtn.Click += async (_, _) =>
        {
            Opened("suspect:nvheap");
            heapBtn.ClearValue(Control.BackgroundProperty);
            heapBtn.ClearValue(Control.ForegroundProperty);
            heapBtn.ClearValue(Control.BorderBrushProperty);
            if (_runnerRegistry.FindProfile(RunnerIds.Suspect) is not { } sp) return;
            heapBtn.IsEnabled = false;
            try
            {
                status.Text = await ApplyVodkaProfileAsync(window, sp);
            }
            catch (Exception ex) { status.Text = "Nvidia Shader Heap failed: " + ex.Message; }
            finally { heapBtn.IsEnabled = true; }
        };

        openBtn.Click += (_, _) =>
        {
            try
            {
                if (!File.Exists(path))
                {
                    status.Text = "settings.ini does not exist yet. Start Suspect once or click Save to create it.";
                    return;
                }
                Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
            }
            catch (Exception ex) { status.Text = "Could not open file: " + ex.Message; }
        };

        saveBtn.Click += (_, _) =>
        {
            try
            {
                var changes = new Dictionary<string, string>();
                foreach (var (key, box) in combos)
                    changes[key] = Chosen(box);
                foreach (var t in toggles)
                {
                    var key = (string)t.Tag;
                    if (!key.StartsWith("_dlc_", StringComparison.Ordinal))
                        changes[key] = t.IsChecked == true ? "on" : "off";
                }
                SaveSuspectSettings(path, changes);
                var dlcError = SaveSuspectDlc(dlcUltimate.IsChecked == true, dlcViceCity.IsChecked == true);
                status.Text = dlcError == null
                    ? $"Saved settings and DLC options to {path}."
                    : $"Saved settings.ini, but DLC options could not be saved: {dlcError}";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                status.Text = "Could not save: " + ex.Message;
            }
        };

        closeBtn.Click += (_, _) => window.Close();
        window.ShowDialog();
    }
}
