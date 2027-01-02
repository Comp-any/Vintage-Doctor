using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ModScanning;

namespace VintageDoctor
{
    /// <summary>
    /// What each mod's code is able to do (1.19.0), read from the mods' files by <see cref="ModScan"/> without running
    /// anything. Read once for each file, off the main thread.
    /// </summary>
    internal static class ModScans
    {
        static readonly ConcurrentDictionary<string, Lazy<ModScan>> known = new ConcurrentDictionary<string, Lazy<ModScan>>(StringComparer.Ordinal);

        static string Key(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (Directory.Exists(path)) return path;
            var f = new FileInfo(path);
            return f.Exists ? path + "|" + f.Length + "|" + f.LastWriteTimeUtc.Ticks : null;
        }

        /// <summary>
        /// Every mod that could be read by now. What isn't known yet is read in the background; this waits for it no
        /// longer than <paramref name="waitMs"/>, and <paramref name="toCome"/> says how many are left.
        /// </summary>
        public static List<(ModEntry mod, ModScan scan)> Of(IEnumerable<ModEntry> mods, int waitMs, out int toCome) => Of(mods, m => m.SourcePath, waitMs, out toCome);

        /// <summary>The same for files in the Mods folder, whether the game loaded them or not (1.25.0).</summary>
        public static List<(ModFile file, ModScan scan)> Of(IEnumerable<ModFile> files, int waitMs, out int toCome) => Of(files, f => f.Path, waitMs, out toCome);

        static List<(T, ModScan)> Of<T>(IEnumerable<T> things, System.Func<T, string> where, int waitMs, out int toCome)
        {
            var asked = new List<(T thing, Lazy<ModScan> scan)>();
            foreach (T t in things)
            {
                string path = where(t), key;
                try { key = Key(path); } catch (Exception) { key = null; }
                if (key != null) asked.Add((t, known.GetOrAdd(key, _ => new Lazy<ModScan>(() => ModScan.Of(path)))));
            }
            var open = asked.Where(a => !a.scan.IsValueCreated).ToList();
            if (open.Count > 0) Task.Run(() => { foreach (var a in open) { ModScan _ = a.scan.Value; } }).Wait(Math.Max(0, waitMs));
            toCome = asked.Count(a => !a.scan.IsValueCreated);
            return asked.Where(a => a.scan.IsValueCreated).Select(a => (a.thing, a.scan.Value)).ToList();
        }
    }
}
