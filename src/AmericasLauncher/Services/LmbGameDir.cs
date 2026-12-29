// SPDX-License-Identifier: GPL-2.0-only
using System.IO;

namespace AmericasLauncher.Services;

/// <summary>
/// The folder Americas Launcher writes as LMB's game_dir (lmb.toml [meta]). LMB looks for MicrosoftGame.config
/// and the game executable inside that folder and never below it, while Americas Launcher's Game Folder may be
/// a parent of it (a dump with the title in its own "game" folder). The Game Exe is inside the title folder,
/// so its folder is the one to give LMB.
/// </summary>
public static class LmbGameDir
{
    public static string Resolve(string? gameFolder, string? gameExe)
    {
        var folder = (gameFolder ?? "").Trim();
        var exe = (gameExe ?? "").Trim();
        if (exe.Length > 0 && Path.IsPathFullyQualified(exe)
            && Path.GetDirectoryName(exe) is { Length: > 0 } dir && Directory.Exists(dir))
            return dir;
        return folder;
    }
}
