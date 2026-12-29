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
            if (!CanEditExternalLauncher(launcher)) return;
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
        if (!CanEditExternalLauncher(launcher)) return;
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
        if (!CanEditExternalLauncher(launcher)) return;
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
        if (!CanEditExternalLauncher(launcher)) return;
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

    // A manually picked folder is only a backup source. Sharing requires the native
    // launcher's configured data root and exactly one existing title/saves endpoint.
    private static SharedSaves.Runner? ExternalSharedRunner(ExternalLauncher launcher)
    {
        try
        {
            if (!File.Exists(launcher.LauncherExe) || launcher.GameExe == null || !File.Exists(launcher.GameExe))
                return null;
            var folder = Path.GetDirectoryName(launcher.LauncherExe)!;
            var config = Path.Combine(folder, "launcher-config.json");
            if (!File.Exists(config)) return null;
            using var json = JsonDocument.Parse(File.ReadAllText(config));
            if (!json.RootElement.TryGetProperty("paths", out var paths)
                || !paths.TryGetProperty("dataDir", out var dataDir)
                || dataDir.GetString() is not { Length: > 0 } data) return null;
            var fullData = Path.TrimEndingDirectorySeparator(Path.GetFullPath(data, folder));
            // Conflicting environment and config make the effective endpoint ambiguous.
            foreach (var name in new[] { "LARP_DATA_DIR", "KOVAK_DATA_DIR", "TEQUILA_DATA_DIR", "VODKA_DATA_DIR" })
            {
                var env = launcher.Environment?.FirstOrDefault(x =>
                    string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase)).Value
                    ?? Environment.GetEnvironmentVariable(name);
                if (!string.IsNullOrWhiteSpace(env) &&
                    !SameExternalPath(Path.TrimEndingDirectorySeparator(Path.GetFullPath(env, folder)), fullData))
                    return null;
            }
            if (!Directory.Exists(fullData) || fullData.StartsWith(@"\\", StringComparison.Ordinal)) return null;
            var candidates = Directory.EnumerateDirectories(fullData)
                .Where(title => Path.GetFileName(title) is { Length: 8 } id && id.All(Uri.IsHexDigit))
                .Select(title => Path.Combine(title, "saves")).Where(Directory.Exists).Take(2).ToList();
            if (candidates.Count != 1) return null;
            var endpoint = Path.GetFullPath(candidates[0]);
            if (launcher.SavesFolder != null && !SameExternalPath(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(launcher.SavesFolder)), endpoint)) return null;
            return new SharedSaves.Runner(ExternalLauncherKey(launcher), ExternalLauncherName(launcher), endpoint);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or ArgumentException or InvalidOperationException or NotSupportedException) { return null; }
    }

    private static bool ExternalLauncherRunning(ExternalLauncher launcher)
    {
        // The engine may remain alive after its native launcher window closes.
        var processes = RunningProcess.StartedFrom(launcher.Folder);
        try { if (processes.Count > 0) return true; }
        finally { foreach (var process in processes) process.Dispose(); }
        foreach (var exe in new[] { launcher.LauncherExe, launcher.GameExe })
        {
            if (string.IsNullOrWhiteSpace(exe)) continue;
            var named = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe));
            try
            {
                foreach (var process in named)
                {
                    using var running = RunningProcess.Open(process.Id);
                    if (!process.HasExited && (running == null || SameExternalPath(running.Path, exe))) return true;
                }
            }
            finally { foreach (var process in named) process.Dispose(); }
        }
        return false;
    }

    private void ConfirmExternalLaunchersClosed()
    {
        foreach (var launcher in _config.ExternalLaunchers)
            if (ExternalLauncherRunning(launcher))
                throw new IOException("Close the native launcher and game first: " + ExternalLauncherName(launcher));
    }

    private bool CanEditExternalLauncher(ExternalLauncher launcher)
    {
        try
        {
            if (_switchingSaves || ExternalLauncherRunning(launcher))
                throw new IOException("Close the native launcher and game, and wait for save operations first.");
            if (_sharedSaves.Read()?.Runners.Any(r => SameExternalPath(r.Id, ExternalLauncherKey(launcher))) == true)
                throw new IOException("Turn off shared saves before editing or removing this launcher.");
            return true;
        }
        catch (Exception ex)
        {
            LocBox.Show(ex.Message, "Configuration", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private async void OpenExternalLauncher(ExternalLauncher launcher)
    {
        IDisposable? lease = null;
        try
        {
            if (_switchingSaves || BlockedByRunningGame())
                throw new IOException("Close the running launcher or game and wait for save operations first.");
            ConfirmExternalLaunchersClosed();
            var endpoint = ExternalSharedRunner(launcher)?.Folder;
            if (endpoint == null && _sharedSaves.Read() is { Enabled: true })
                throw new IOException("The native launcher save path is not verified. Check its data directory and environment settings before playing with shared saves.");
            // Acquire before spawning, not when detection sees the game several seconds
            // later. Keep the lock until the launcher and engine both exit.
            lease = _sharedSaves.BeginVerifiedPlay(ExternalLauncherKey(launcher),
                ExternalLauncherName(launcher), endpoint);
            if (endpoint != null && !SameExternalPath(endpoint, ExternalSharedRunner(launcher)?.Folder ?? ""))
                throw new IOException("The native launcher save directory changed. Refresh and try again.");
            var options = new ProcessStartInfo
            {
                FileName = launcher.LauncherExe, WorkingDirectory = Path.GetDirectoryName(launcher.LauncherExe)!,
                UseShellExecute = launcher.Environment is not { Count: > 0 },
            };
            if (launcher.Environment is { Count: > 0 } environment)
                foreach (var (name, value) in environment)
                    if (LaunchOptionsService.IsValidName(name) && LaunchOptionsService.CheckValue(value) == null)
                        options.Environment[name] = value;
            using var process = Process.Start(options) ?? throw new IOException("Could not start the native launcher.");
            await process.WaitForExitAsync();
            // Allow a short child-process handoff before releasing the lock.
            var quiet = 0;
            while (quiet < 3)
            {
                await Task.Delay(1000);
                quiet = await Task.Run(() => ExternalLauncherRunning(launcher)) ? 0 : quiet + 1;
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException
            or IOException or UnauthorizedAccessException or ArgumentException)
        {
            LocBox.Show(ex.Message, "Open launcher", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            try { lease?.Dispose(); }
            catch (Exception ex) { LocBox.Show(ex.Message, "Shared saves", MessageBoxButton.OK, MessageBoxImage.Warning); }
            if (lease != null)
            {
                _saveBackupSeen.Clear();
                if (SaveFoldersPanel.IsVisible || SharedSavesToggle.IsVisible) RefreshSharedSaveFolder();
            }
        }
    }

    private void SaveExternalLaunchers()
    {
        _configService.Save(_config);
        RefreshExternalLaunchers();
    }
}
