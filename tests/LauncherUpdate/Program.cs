// SPDX-License-Identifier: GPL-2.0-only
using AmericasLauncher.Services;

// An old upstream or mirror URL must never install over the customized launcher.
Assert(LauncherUpdateService.IsOwnReleaseDownload("https://github.com/ReiAyanori/AmericasLauncher/releases/download/v4.0.1/AmericasLauncher-v4.0.1-win-x64.zip"), "custom release accepted");
Assert(!LauncherUpdateService.IsOwnReleaseDownload("https://github.com/isaac-btw/AmericasLauncher/releases/download/v4.0.1/update.zip"), "upstream release ignored");
Assert(!LauncherUpdateService.IsOwnReleaseDownload("https://git.gtahub.st/github/isaac-btw--AmericasLauncher/releases/download/v4.0.1/update.zip"), "upstream mirror ignored");

var tempRoot = Path.Combine(Path.GetTempPath(), "AmericasLauncher-UpdateChecks-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(tempRoot);

try
{
    var baseDir = Path.Combine(tempRoot, "AmericasLauncherUpdate");
    Directory.CreateDirectory(baseDir);

    // 1. A locked legacy update.zip in the root does not block a new download staging folder.
    var legacyZip = Path.Combine(baseDir, "update.zip");
    using (var legacyLock = new FileStream(legacyZip, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
    {
        var first = LauncherUpdateService.CreateWorkDir(tempRoot);
        Assert(Directory.Exists(first), "first staging dir created");
        Assert(Path.GetDirectoryName(first) == baseDir, "staging dir is under AmericasLauncherUpdate");

        // 2. A second concurrent caller gets its own distinct folder even while the first holds update.zip open.
        var firstZip = Path.Combine(first, "update.zip");
        using (var firstLock = new FileStream(firstZip, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            var second = LauncherUpdateService.CreateWorkDir(tempRoot);
            Assert(Directory.Exists(second), "second staging dir created");
            Assert(!string.Equals(first, second, StringComparison.OrdinalIgnoreCase), "distinct staging dirs");
            File.WriteAllText(Path.Combine(second, "update.zip"), "ok");
        }
    }

    // 3. Once locks are released, the next CreateWorkDir sweeps stale legacy files and old subfolders.
    var third = LauncherUpdateService.CreateWorkDir(tempRoot);
    Assert(!File.Exists(legacyZip), "legacy update.zip swept");
    var dirs = Directory.GetDirectories(baseDir);
    Assert(dirs.Length == 1 && string.Equals(dirs[0], third, StringComparison.OrdinalIgnoreCase),
        $"only active staging dir remains (found {dirs.Length})");

    Console.WriteLine("Launcher update staging isolation and cleanup checks passed.");
}
finally
{
    try { Directory.Delete(tempRoot, recursive: true); } catch { }
}

static void Assert(bool ok, string message)
{
    if (!ok) throw new Exception("Check failed: " + message);
}
