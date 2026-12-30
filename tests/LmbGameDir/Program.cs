// SPDX-License-Identifier: GPL-2.0-only
using AmericasLauncher.Services;

// The launcher writes LMB's game_dir after an install. LMB looks for MicrosoftGame.config and the executable in
// that folder only, so writing Americas Launcher's Game Folder when it is the parent of the title folder (a dump
// laid out as "...\Grand Theft Auto VI\game\game_scarlett_master.exe") left Launch Game unable to find the game.
var root = Directory.CreateTempSubdirectory("launcher-lmb-dir-");
try
{
    var dump = root.CreateSubdirectory("Grand Theft Auto VI").FullName;
    var title = Directory.CreateDirectory(Path.Combine(dump, "game")).FullName;
    var exe = Path.Combine(title, "game_scarlett_master.exe");
    File.WriteAllText(exe, "inert");

    void Check(string name, string? folder, string? exePath, string expected)
    {
        var actual = LmbGameDir.Resolve(folder, exePath);
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            throw new Exception($"{name}: expected '{expected}', got '{actual}'");
    }

    Check("parent folder, exe in game", dump, exe, title);
    Check("title folder already", title, exe, title);
    Check("only the folder", dump, null, dump);
    Check("trims spaces", " " + dump + " ", " " + exe + " ", title);
    Check("missing exe folder falls back", dump, Path.Combine(dump, "gone", "game_scarlett_master.exe"), dump);
    Check("relative exe ignored", dump, "game\\game_scarlett_master.exe", dump);
    Check("empty", null, null, "");
}
finally { root.Delete(true); }
Console.WriteLine("LmbGameDir: ok");
