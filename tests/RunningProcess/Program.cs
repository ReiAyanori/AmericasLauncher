// SPDX-License-Identifier: GPL-2.0-only
using System.Diagnostics;
using AmericasLauncher.Services;

var failures = 0;
void Check(bool ok, string what)
{
    if (ok) return;
    failures++;
    Console.Error.WriteLine("FAILED: " + what);
}

using (var self = RunningProcess.Open(Environment.ProcessId))
{
    Check(self != null, "this process can be opened");
    Check(string.Equals(self?.Path, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase), "its path is read");
    Check(self?.HasExited == false, "it has not exited");
}

// A child of our own to end: it waits on the network stack for half a minute and draws nothing.
using var child = Process.Start(new ProcessStartInfo("ping.exe", "-n 30 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
using (var running = RunningProcess.Open(child.Id))
{
    Check(running != null, "a child can be opened");
    Check(running?.HasExited == false, "the child is running");
    Check(running?.Terminate() == true, "the child can be ended");
    Check(child.WaitForExit(5000), "the child ends");
    Check(running?.HasExited == true, "its end is seen through the held handle");
}

Check(RunningProcess.Open(int.MaxValue - 3) == null, "a process that does not exist is null");

// VIctory - Bogdy since V3.2 DELUXE (issue #1301): the package's exe starts the game from its native folder, under the
// same name, and exits. Its start script waits for the game, but ending the script's process tree misses the game.
var temp = Directory.CreateTempSubdirectory("al-running-process-");
var started = new List<Process>();
try
{
    var ping = Path.Combine(Environment.SystemDirectory, "ping.exe");
    var native = temp.CreateSubdirectory("Bogdy (test)").CreateSubdirectory("native").FullName;
    string Copy(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        File.Copy(ping, path);
        return path;
    }
    Process Start(string file, string arguments)
    {
        var process = Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        started.Add(process);
        return process;
    }
    HashSet<int> Found(string folder)
    {
        var ids = new HashSet<int>();
        foreach (var process in RunningProcess.StartedFrom(folder))
            using (process) ids.Add(process.Id);
        return ids;
    }

    Check(Found(native).Count == 0 && Found(Path.Combine(native, "missing")).Count == 0, "nothing runs from the folder yet");

    // Same name elsewhere, and a folder that only begins with the same text: both belong to someone else.
    var elsewhere = Start(Copy(Path.Combine(temp.FullName, "other"), "victory-amd.exe"), "-n 60 127.0.0.1");
    var similar = Start(Copy(native + "-2", "victory-amd.exe"), "-n 60 127.0.0.1");

    // The script stays (a long ping stands in for its wait); the cmd it runs starts the game and is gone at once.
    var game = Copy(native, "victory-amd.exe");
    var script = Path.Combine(temp.FullName, "play.cmd");
    File.WriteAllText(script, $"@echo off\r\ncmd /d /c start \"\" /b \"{game}\" -n 60 127.0.0.1 >nul 2>nul <nul\r\nping -n 60 127.0.0.1 >nul\r\n");
    var wrapper = Start("cmd.exe", $"/d /c \"\"{script}\"\"");
    var waited = Stopwatch.StartNew();
    while (Found(native).Count == 0 && waited.Elapsed < TimeSpan.FromSeconds(15)) Thread.Sleep(100);
    Check(Found(native).Count == 1, "the game started by the exited program is found by its folder");
    Thread.Sleep(1000);   // the program in between is gone by now

    wrapper.Kill(entireProcessTree: true);
    Check(wrapper.WaitForExit(5000), "the script ends");
    Check(Found(native).Count == 1, "ending the script's tree does not reach the game");

    var renamed = Start(Copy(native, "another-name.exe"), "-n 60 127.0.0.1");
    var targets = RunningProcess.StartedFrom(native);
    Check(targets.Count == 2 && targets.Any(p => p.Id == renamed.Id), "a renamed exe in the folder is found as well");
    foreach (var process in targets)
        using (process)
        {
            process.Kill(entireProcessTree: true);
            Check(process.WaitForExit(5000), "a process of the folder ends");
        }
    Check(Found(native).Count == 0, "nothing of the folder is left");
    Check(!elsewhere.HasExited, "the same exe name in another folder is not touched");
    Check(!similar.HasExited, "a folder whose name only begins the same is not touched");

    // An install moved to another drive and linked back: Windows reports the target's path.
    var link = Path.Combine(temp.FullName, "link");
    using (var made = Start("cmd.exe", $"/d /c mklink /J \"{link}\" \"{Path.Combine(temp.FullName, "other")}\"")) made.WaitForExit();
    Check(Directory.Exists(link) && Found(link).SetEquals([elsewhere.Id]), "a linked folder finds the process in its target");
    if (Directory.Exists(link)) Directory.Delete(link);
}
finally
{
    foreach (var process in started)
        try { process.Kill(entireProcessTree: true); process.WaitForExit(5000); }
        catch (InvalidOperationException) { /* it has ended, or its handle is closed */ }
    foreach (var process in RunningProcess.StartedFrom(temp.FullName))
        using (process) { process.Kill(); process.WaitForExit(5000); }
    temp.Delete(recursive: true);
}

if (failures > 0) return 1;
Console.WriteLine("RunningProcess: all checks passed");
return 0;
