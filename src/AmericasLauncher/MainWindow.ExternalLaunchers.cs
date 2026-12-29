// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AmericasLauncher.Controls;
using AmericasLauncher.Models;
using AmericasLauncher.Services;
using Microsoft.Win32;

namespace AmericasLauncher;

public partial class MainWindow
{
    private static readonly string[] LauncherSuffixes = ["-launcher", "_launcher", "-launch", "_launch"];
    private string? _selectedExternalFolder;
    private bool _loadingExternalConfiguration;

    private ExternalLauncher? SelectedExternalLauncher => _config.ExternalLaunchers.FirstOrDefault(
        launcher => SameExternalPath(launcher.Folder, _selectedExternalFolder ?? ""));

    private void RefreshExternalLaunchers()
    {
        LaunchGameCardList.Children.Clear();
        var favorites = new HashSet<string>(_config.FavoriteRunnerIds, StringComparer.OrdinalIgnoreCase);
        var launchers = _config.ExternalLaunchers.OrderByDescending(launcher => favorites.Contains(ExternalLauncherKey(launcher)));
        _selectedExternalFolder = (SelectedExternalLauncher ?? launchers.FirstOrDefault())?.Folder;
        foreach (var launcher in launchers)
        {
            var key = ExternalLauncherKey(launcher);
            var favorite = favorites.Contains(key);
            var card = new LaunchGameCard(ExternalLauncherName(launcher), Path.GetFileName(launcher.LauncherExe),
                ReadLauncherIcon(launcher.LauncherExe), launcher.Folder == _selectedExternalFolder, favorite)
            {
                DataContext = launcher,
                ToolTip = launcher.LauncherExe,
            };
            card.Click += (_, _) =>
            {
                _selectedExternalFolder = launcher.Folder;
                foreach (LaunchGameCard row in LaunchGameCardList.Children)
                    row.SetSelected(row == card);
                ShowExternalLauncherDetails();
            };
            card.FavoriteClicked += () =>
            {
                SetRunnerFavorite(key, !favorite);
                RefreshExternalLaunchers();
                LaunchGameCardList.Children.OfType<LaunchGameCard>()
                    .FirstOrDefault(row => row.DataContext == launcher)?.Focus();
            };
            LaunchGameCardList.Children.Add(card);
        }
        ShowExternalLauncherDetails();
    }

    private void ShowExternalLauncherDetails()
    {
        ExternalLauncherDetailContent.Children.Clear();
        if (SelectedExternalLauncher is not { } launcher)
        {
            return;
        }

        var content = new StackPanel { Margin = new Thickness(20) };
        var heading = new DockPanel();
        if (ReadLauncherIcon(launcher.LauncherExe) is { } icon)
        {
            var image = new Image { Source = icon, Width = 48, Height = 48, Margin = new Thickness(0, 0, 12, 0) };
            DockPanel.SetDock(image, Dock.Left);
            heading.Children.Add(image);
        }
        var title = CardTitle(ExternalLauncherName(launcher));
        title.FontSize = 26;
        heading.Children.Add(title);
        content.Children.Add(heading);
        content.Children.Add(ExternalLauncherLabel(launcher.LauncherExe));
        var open = ExternalAction("Open launcher", () => OpenExternalLauncher(launcher), "CompactPrimaryButton");
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.Margin = new Thickness(0, 14, 0, 0);
        content.Children.Add(open);
        ExternalLauncherDetailContent.Children.Add(Card(content, 12));

        var paths = new StackPanel { Margin = new Thickness(20, 12, 20, 16) };
        paths.Children.Add(ExternalLauncherLabel(string.Format(Localizer.T("Game EXE: {0}"), launcher.GameExe ?? Localizer.T("Not set"))));
        paths.Children.Add(ExternalLauncherLabel(string.Format(Localizer.T("Saves: {0}"), ExternalLauncherSaves(launcher) ?? Localizer.T("Not found"))));
        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        actions.Children.Add(ExternalAction("Choose launcher EXE", () => ChooseExternalExecutable(launcher, game: false)));
        actions.Children.Add(ExternalAction("Choose game EXE", () => ChooseExternalExecutable(launcher, game: true)));
        actions.Children.Add(ExternalAction("Choose saves folder", () => ChooseExternalSaves(launcher)));
        actions.Children.Add(ExternalAction("Remove", () =>
        {
            _config.ExternalLaunchers.Remove(launcher);
            SetRunnerFavorite(ExternalLauncherKey(launcher), false);
            RefreshExternalLaunchers();
        }));
        paths.Children.Add(actions);
        ExternalLauncherDetailContent.Children.Add(Card(new Expander
        {
            Header = Localizer.T("Launcher files"), Style = (Style)FindResource("CardExpanderStyle"),
            Margin = new Thickness(12), Content = paths,
        }, 0));
    }

    private Button ExternalAction(string label, Action action, string style = "CompactSecondaryButton")
    {
        var button = new Button
        {
            Content = Localizer.T(label), Style = (Style)FindResource(style), Margin = new Thickness(0, 0, 8, 4),
        };
        button.Click += (_, _) => action();
        return button;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint ExtractIconExW(string file, int index, out IntPtr large, IntPtr small, uint count);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);

    private static ImageSource? ReadLauncherIcon(string exe)
    {
        if (!File.Exists(exe)) return null;
        ExtractIconExW(exe, 0, out var handle, IntPtr.Zero, 1);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is ArgumentException or System.ComponentModel.Win32Exception) { return null; }
        finally { DestroyIcon(handle); }
    }

    private void RefreshExternalConfiguration()
    {
        _loadingExternalConfiguration = true;
        ExternalConfigurationRunnerBox.Items.Clear();
        var selected = SelectedExternalLauncher ?? _config.ExternalLaunchers.FirstOrDefault();
        ComboBoxItem? selectedItem = null;
        foreach (var launcher in _config.ExternalLaunchers)
        {
            var item = new ComboBoxItem
            {
                Content = ExternalLauncherName(launcher), Tag = launcher.Folder,
            };
            ExternalConfigurationRunnerBox.Items.Add(item);
            if (launcher == selected) selectedItem = item;
        }
        ExternalConfigurationRunnerBox.SelectedItem = selectedItem;
        _loadingExternalConfiguration = false;
        ExternalConfigurationEmpty.Visibility = selected == null ? Visibility.Visible : Visibility.Collapsed;
        ExternalConfigurationEditor.Visibility = selected != null ? Visibility.Visible : Visibility.Collapsed;
        if (selected != null) ShowExternalEnvironment(selected);
    }

    private void ExternalConfigurationRunner_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingExternalConfiguration || ExternalConfigurationRunnerBox.SelectedItem is not ComboBoxItem { Tag: string folder }) return;
        _selectedExternalFolder = folder;
        if (SelectedExternalLauncher is { } launcher) ShowExternalEnvironment(launcher);
    }

    private void ShowExternalEnvironment(ExternalLauncher launcher)
    {
        _selectedExternalFolder = launcher.Folder;
        ExternalEnvironmentBox.Text = launcher.Environment == null ? "" : string.Join(
            Environment.NewLine, launcher.Environment.Select(pair => $"{pair.Key}={pair.Value}"));
        ExternalEnvironmentStatus.Text = "";
    }

    private void SaveExternalEnvironment_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedExternalLauncher is not { } launcher) return;
        var environment = LaunchOptionsService.ParseEnv(ExternalEnvironmentBox.Text, out var problems);
        if (problems.Count > 0)
        {
            ExternalEnvironmentStatus.Text = problems[0];
            return;
        }
        _config.ExternalLaunchers[_config.ExternalLaunchers.IndexOf(launcher)] = launcher with { Environment = environment };
        _configService.Save(_config);
        ExternalEnvironmentStatus.Text = Localizer.T("Environment saved.");
    }

    private void OpenConfiguredExternalLauncher_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedExternalLauncher is { } launcher) OpenExternalLauncher(launcher);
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
            _selectedExternalFolder = folder;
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
            var options = new ProcessStartInfo
            {
                FileName = launcher.LauncherExe, WorkingDirectory = Path.GetDirectoryName(launcher.LauncherExe)!,
                UseShellExecute = launcher.Environment is not { Count: > 0 },
            };
            if (launcher.Environment is { Count: > 0 } environment)
                foreach (var (name, value) in environment)
                    if (LaunchOptionsService.IsValidName(name) && LaunchOptionsService.CheckValue(value) == null)
                        options.Environment[name] = value;
            using var process = Process.Start(options);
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
