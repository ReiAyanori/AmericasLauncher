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

    private ExternalLauncher? SelectedExternalLauncher => _config.ExternalLaunchers.FirstOrDefault(
        launcher => SameExternalPath(launcher.Folder, _selectedExternalFolder ?? ""));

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
            IncludeDiscoveredLauncher(folder);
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
            if (_portableSync.Pending || _portableSync.Read() is { Enabled:true } sync && sync.Members.Any(r=>SameExternalPath(r.Id,ExternalLauncherKey(launcher))) ||
                _sharedSaves.Read()?.Runners.Any(r => SameExternalPath(r.Id, ExternalLauncherKey(launcher))) == true)
                throw new IOException("Turn off shared saves before editing or removing this launcher.");
            return true;
        }
        catch (Exception ex)
        {
            LocBox.Show(ex.Message, "Configuration", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private async Task SyncPortableWhileLeasedAsync(PortableSlotSync.State state)
    {
        await _saveBackupGate.WaitAsync();
        _switchingSaves = _saveBackupBusy = true;
        try
        {
            await Task.Run(() => _portableSync.SyncLocked(() => Dispatcher.Invoke(() => ConfirmPortableMembers(state))));
        }
        finally
        {
            _switchingSaves = _saveBackupBusy = false;
            _saveBackupSeen.Clear();
            _saveBackupGate.Release();
            RefreshSharedSaveFolder();
        }
    }

    private async void OpenExternalLauncher(ExternalLauncher launcher)
    {
        IDisposable? portableLease = null;
        PortableSlotSync.State? activeSync = null;
        try
        {
            if (_switchingSaves || BlockedByRunningGame())
                throw new IOException("Close the running launcher or game and wait for save operations first.");
            ConfirmExternalLaunchersClosed();
            var endpoint = ExternalSharedRunner(launcher)?.Folder;
            if (LegacySharingActive())
                throw new IOException("Turn off the old junction-based shared saves from Save / Folders before opening native launchers.");
            // Lock before launch, not after a delayed game detection. The real save
            // directories stay in place, and the same lock spans both sync operations.
            portableLease = _portableSync.Acquire();
            if (_portableSync.Pending)
                throw new IOException("Finish interrupted portable synchronization from Save / Folders before playing.");
            if (_portableSync.Read() is { Enabled:true } sync)
            {
                var member = sync.Members.FirstOrDefault(r=>SameExternalPath(r.Id,ExternalLauncherKey(launcher)));
                if (member != null)
                {
                    if (!_portableSync.IsMember(sync,member.Id,endpoint))
                        throw new IOException("The native launcher save directory changed. Check the selected portable group.");
                    activeSync = sync;
                    await SyncPortableWhileLeasedAsync(sync);
                }
            }
            ConfirmExternalLaunchersClosed();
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
            if (activeSync != null) await SyncPortableWhileLeasedAsync(activeSync);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException
            or IOException or UnauthorizedAccessException or ArgumentException)
        {
            LocBox.Show(ex.Message, "Open launcher", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            portableLease?.Dispose();
            if (portableLease != null)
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
