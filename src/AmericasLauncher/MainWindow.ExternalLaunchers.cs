// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;
using Microsoft.Win32;

namespace AmericasLauncher;

public partial class MainWindow
{
    private static readonly string[] LauncherSuffixes = ["-launcher", "_launcher", "-launch", "_launch"];

    private void RefreshExternalLaunchers()
    {
        var configuring = LauncherConfigurationNavButton.IsChecked == true;
        AddExternalLauncherButton.Visibility = configuring ? Visibility.Visible : Visibility.Collapsed;
        ExternalLauncherRows.Children.Clear();
        if (!configuring && _config.ExternalLaunchers.Count == 0)
        {
            ExternalLauncherRows.Children.Add(ExternalLauncherLabel("Add a custom runner in Configuration."));
            return;
        }

        foreach (var launcher in _config.ExternalLaunchers)
        {
            var row = new StackPanel { Margin = new Thickness(16) };
            row.Children.Add(CardTitle(ExternalLauncherName(launcher)));
            var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            if (configuring)
            {
                row.Children.Add(ExternalLauncherLabel(string.Format(Localizer.T("Launcher: {0}"), launcher.LauncherExe)));
                row.Children.Add(ExternalLauncherLabel(string.Format(Localizer.T("Game EXE: {0}"), launcher.GameExe ?? Localizer.T("Not set"))));
                row.Children.Add(ExternalLauncherLabel(string.Format(Localizer.T("Saves: {0}"), ExternalLauncherSaves(launcher) ?? Localizer.T("Not found"))));
                AddAction("Choose launcher EXE", () => ChooseExternalExecutable(launcher, game: false));
                AddAction("Choose game EXE", () => ChooseExternalExecutable(launcher, game: true));
                AddAction("Choose saves folder", () => ChooseExternalSaves(launcher));
                AddAction("Remove", () =>
                {
                    _config.ExternalLaunchers.Remove(launcher);
                    SaveExternalLaunchers();
                });
            }
            else AddAction("Open launcher", () => OpenExternalLauncher(launcher));

            row.Children.Add(actions);
            ExternalLauncherRows.Children.Add(Card(row, 12));

            void AddAction(string label, Action action)
            {
                var button = new Button
                {
                    Content = Localizer.T(label), Style = (Style)FindResource("SecondaryButton"),
                    Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 4),
                };
                button.Click += (_, _) => action();
                actions.Children.Add(button);
            }
        }
    }

    private static TextBlock ExternalLauncherLabel(string text) => new()
    {
        Text = Localizer.T(text), TextWrapping = TextWrapping.Wrap, Foreground = ThemeBrushes.Get("Text.Body"),
        Margin = new Thickness(0, 4, 0, 0),
    };

    private void AddExternalLauncher_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = Localizer.T("Choose the original launcher folder") };
        if (dialog.ShowDialog(this) != true) return;
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dialog.FolderName));
        if (_config.ExternalLaunchers.Any(entry => SameExternalPath(entry.Folder, folder))) return;
        try
        {
            var exe = FindOriginalLauncher(folder) ?? PickExternalExecutable(folder, game: false);
            if (exe == null) return;
            _config.ExternalLaunchers.Add(new ExternalLauncher(folder, exe, GuessExternalGameExe(exe)));
            SaveExternalLaunchers();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LocBox.Show(ex.Message, "Add Custom Runner", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static bool SameExternalPath(string first, string second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private static string ExternalLauncherName(ExternalLauncher launcher) =>
        Path.GetFileName(launcher.Folder) is { Length: > 0 } name ? name : launcher.Folder;

    private static string ExternalLauncherKey(ExternalLauncher launcher) => "external:" + launcher.Folder;

    private ExternalLauncher? ExternalLauncherFor(string key) =>
        _config.ExternalLaunchers.FirstOrDefault(launcher => SameExternalPath(ExternalLauncherKey(launcher), key));

    private static BackupSource ExternalLauncherSource(ExternalLauncher launcher) =>
        new(ExternalLauncherName(launcher), ExternalLauncherSaves(launcher), launcher.Folder, true);

    private static string? FindOriginalLauncher(string folder)
    {
        foreach (var name in new[] { "Launch.exe", "Launcher.exe" })
        {
            var exact = Path.Combine(folder, name);
            if (File.Exists(exact)) return exact;
        }
        var matches = Directory.EnumerateFiles(folder, "*.exe")
            .Where(file => LauncherSuffixes.Any(suffix =>
                Path.GetFileNameWithoutExtension(file).EndsWith(suffix, StringComparison.OrdinalIgnoreCase)))
            .Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static string? GuessExternalGameExe(string launcherExe)
    {
        var stem = Path.GetFileNameWithoutExtension(launcherExe);
        foreach (var suffix in LauncherSuffixes)
        {
            if (!stem.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
            var game = Path.Combine(Path.GetDirectoryName(launcherExe)!, stem[..^suffix.Length] + ".exe");
            if (File.Exists(game)) return game;
        }
        return null;
    }

    private string? PickExternalExecutable(string folder, bool game)
    {
        var picker = new OpenFileDialog
        {
            Title = Localizer.T(game ? "Choose the game EXE to monitor for backups" : "Choose the original launcher EXE"),
            InitialDirectory = folder, Filter = "Windows executables (*.exe)|*.exe", CheckFileExists = true,
        };
        return picker.ShowDialog(this) == true ? picker.FileName : null;
    }

    private void ChooseExternalExecutable(ExternalLauncher launcher, bool game)
    {
        if (PickExternalExecutable(launcher.Folder, game) is not { } exe) return;
        if (game && SameExternalPath(exe, launcher.LauncherExe))
        {
            LocBox.Show("Choose the game executable that runs while playing.", "Configuration",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var updated = game ? launcher with { GameExe = exe } : launcher with
        {
            LauncherExe = exe,
            GameExe = GuessExternalGameExe(exe) ?? (SameExternalPath(launcher.GameExe ?? "", exe) ? null : launcher.GameExe),
        };
        _config.ExternalLaunchers[_config.ExternalLaunchers.IndexOf(launcher)] = updated;
        SaveExternalLaunchers();
    }

    private void ChooseExternalSaves(ExternalLauncher launcher)
    {
        var picker = new OpenFolderDialog
        {
            Title = Localizer.T("Choose the saves folder or its data folder"), InitialDirectory = launcher.Folder,
        };
        if (picker.ShowDialog(this) != true) return;
        if (ResolveSavesFolder(picker.FolderName) is not { } saves)
        {
            LocBox.Show("No saves folder was found here.", "Configuration",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _config.ExternalLaunchers[_config.ExternalLaunchers.IndexOf(launcher)] = launcher with { SavesFolder = saves };
        SaveExternalLaunchers();
    }

    private static string? ExternalLauncherSaves(ExternalLauncher launcher)
    {
        if (launcher.SavesFolder is { } selected) return Directory.Exists(selected) ? selected : null;
        var folder = Path.GetDirectoryName(launcher.LauncherExe) ?? launcher.Folder;
        try
        {
            var config = Path.Combine(folder, "launcher-config.json");
            if (File.Exists(config))
            {
                using var json = JsonDocument.Parse(File.ReadAllText(config));
                if (json.RootElement.TryGetProperty("paths", out var paths) &&
                    paths.TryGetProperty("dataDir", out var dataDir) &&
                    dataDir.GetString() is { Length: > 0 } data &&
                    FindSavesFolderIn(Path.GetFullPath(data, folder)) is { } configured)
                    return configured;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or ArgumentException or InvalidOperationException) { }
        return FindSavesFolderIn(Path.Combine(folder, "data"))
            ?? FindSavesFolderIn(Path.Combine(folder, "runner", "data"));
    }

    private static void OpenExternalLauncher(ExternalLauncher launcher)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = launcher.LauncherExe, WorkingDirectory = Path.GetDirectoryName(launcher.LauncherExe)!,
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            LocBox.Show(ex.Message, "Open launcher", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SaveExternalLaunchers()
    {
        _configService.Save(_config);
        RefreshExternalLaunchers();
    }
}
