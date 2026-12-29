using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using ModScanning;

// ScanMods <folder of mods>: what each can do, then how often each thing was found.
static class Program
{
    static int Main(string[] args)
    {
        var counts = new Dictionary<string, int>();
        var warned = new List<string>();
        int mods = 0, withCode = 0;
        foreach (string path in Directory.GetFiles(args[0]).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var watch = Stopwatch.StartNew();
            ModScan scan = ModScan.Of(path);
            mods++;
            if (scan.CodeFiles > 0) withCode++;
            Console.WriteLine("== " + Path.GetFileName(path) + "  (" + scan.CodeFiles + " code files, " + watch.ElapsedMilliseconds + " ms)" + (scan.Error != null ? "  ERROR " + scan.Error : ""));
            foreach (ModAbility a in scan.Abilities)
            {
                Console.WriteLine("  " + (a.Warn ? "WARN " : "     ") + a.Id + ": " + string.Join(" | ", a.Seen));
                counts.TryGetValue(a.Id, out int n);
                counts[a.Id] = n + 1;
            }
            foreach (string u in scan.Unread) Console.WriteLine("       unread: " + u);
            if (scan.Warnings.Any()) warned.Add(Path.GetFileName(path) + ": " + string.Join(", ", scan.Warnings.Select(a => a.Id)));
        }
        Console.WriteLine();
        Console.WriteLine("TOTAL " + mods + " mods, " + withCode + " with code, " + warned.Count + " with a warning");
        foreach (var kv in counts.OrderByDescending(k => k.Value)) Console.WriteLine("  " + kv.Value + "  " + kv.Key);
        foreach (string w in warned) Console.WriteLine("  warned: " + w);
        return 0;
    }
}
