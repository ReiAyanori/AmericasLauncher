// SPDX-License-Identifier: GPL-2.0-only
using AmericasLauncher.Services;

// The LMB shader heap button reads the value with `larp.exe nv-profile` first. A card the user never raised reports
// "shader heap not set (the driver's 512 MiB)": a known value, not output the launcher cannot read. Parsing only
// "shader heap N MiB" made the Runtime dialog say the heap could not be read and kept the button from setting it.
var leaves = new[] { "larp.exe" };

void Check(string name, string output, int? expected, string[]? engines = null)
{
    var actual = NvHeapService.Parse(output, engines ?? leaves);
    if (actual != expected)
        throw new Exception($"{name}: expected {expected?.ToString() ?? "null"}, got {actual?.ToString() ?? "null"}");
}

Check("not set", "larp.exe: shader heap not set (the driver's 512 MiB)\n", 512);
Check("set", "larp.exe: profile \"Larp (shader heap)\", shader heap 2048 MiB (0x80000000)\n", 2048);
Check("lowest of two engines",
    "larp.exe: shader heap not set (the driver's 512 MiB)\n" +
    "larp-znver5.exe: profile \"Larp (shader heap)\", shader heap 2048 MiB (0x80000000)\n",
    512, new[] { "larp.exe", "larp-znver5.exe" });
Check("missing", "some other output\n", null);
Check("garbage", "larp.exe: shader heap lots\n", null);
Console.WriteLine("NvHeapProfile: ok");
