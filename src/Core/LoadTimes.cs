using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace VintageDoctor
{
    /// <summary>One start of a world: how long each step took, and what each mod took of it (1.26.0).</summary>
    public sealed class LoadRecord
    {
        public sealed class Step { public string Key; public double Seconds; }
        /// <summary>A mod's own code, timed while the game waited for it. <see cref="Part"/> is the piece of it that took longest.</summary>
        public sealed class Own { public string Mod, Part; public bool Server; public double Seconds, PartSeconds; }
        /// <summary>What the game did with a mod's blocks, items, models and textures: its share of those steps, in seconds.</summary>
        public sealed class Content { public string Mod; public double Seconds; }

        public string When, Game;
        /// <summary>From pressing play to being in the world; for a server, until it runs.</summary>
        public double Seconds;
        public int Mods;
        public bool Single;
        public List<Step> Steps = new List<Step>(), ServerSteps = new List<Step>();
        public List<Own> Owns = new List<Own>();
        public List<Content> Contents = new List<Content>();
        /// <summary>Places in the game's code where no clock could be put: what they would have measured is missing.</summary>
        public List<string> Missing = new List<string>();
    }

    /// <summary>
    /// The steps of a start, read from the times the game writes beside its own lines in client-debug.log and server-debug.log, and the last starts, kept in a file.
    /// A step lasts until its line; one whose line isn't there is left out, and its time is part of the next.
    /// </summary>
    public sealed class LoadTimes
    {
        // load-lines-begin (tools/check_known.py looks each text up in the game: one that isn't there would never be found)
        public const string ClientStart = "GuiScreenConnectingToServer constructed", ServerStart = "Entering runphase Initialization";
        public static readonly (string key, string line)[] ClientLines =
        {
            ("server", "Received server assets"),
            ("files", "Resolved blocks and items stacks and drops"),
            ("models", "Done block shape loading"),
            ("textures", "Server assets - done texture atlas frame buffer"),
            ("draw", "Server assets - done block tesselation"),
            ("wait", "Handling ServerReady packet"),
            ("ready", "Received level finalize"),
            ("last", "Done level finalize"),
        };
        public static readonly (string key, string line)[] ServerLines =
        {
            ("s-files", "Patchloader finished"),
            ("s-read", "Parsed and loaded entities"),
            ("s-recipes", "Entering runphase AssetsFinalize"),
            ("s-start", "Entering runphase RunGame"),
        };
        // load-lines-end
        /// <summary>The server's last step has no line of its own: it ends with the first tick.</summary>
        public const string ServerLast = "s-open";
        public const int Keep = 10;

        /// <summary>Oldest first.</summary>
        public List<LoadRecord> All { get; private set; } = new List<LoadRecord>();
        public LoadRecord Last => All.Count == 0 ? null : All[All.Count - 1];
        /// <summary>The newest is of this start, not of one before.</summary>
        public bool Fresh { get; private set; }
        public string Trouble { get; private set; }
        readonly string file;

        public LoadTimes(string file)
        {
            this.file = file;
            try { if (File.Exists(file)) All = JsonConvert.DeserializeObject<List<LoadRecord>>(File.ReadAllText(file)) ?? All; }
            catch (Exception e)
            {
                // (kept aside, never written over)
                Trouble = e.Message;
                try { File.Move(file, file + ".unreadable", true); } catch { this.file = null; }
            }
            All.RemoveAll(r => r == null);
        }

        public void Add(LoadRecord r)
        {
            var all = new List<LoadRecord>(All) { r };
            while (all.Count > Keep) all.RemoveAt(0);
            All = all;
            Fresh = true;
            if (file == null) return;
            File.WriteAllText(file + ".new", JsonConvert.SerializeObject(all, Formatting.Indented));
            File.Move(file + ".new", file, true);
        }

        public static string LogFile(EnumAppSide side) => Path.Combine(GamePaths.Logs, side == EnumAppSide.Client ? "client-debug.log" : "server-debug.log");

        /// <summary>A file the game is still writing to.</summary>
        public static IEnumerable<string> Lines(string path)
        {
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new StreamReader(s);
            for (string line; (line = r.ReadLine()) != null;) yield return line;
        }

        /// <summary>"2.1.2027 23:30:59.509 [VerboseDebug] words" into its time and its words.</summary>
        public static bool Split(string line, out DateTime at, out string words)
        {
            at = default;
            words = null;
            int kind = line.IndexOf(" [", StringComparison.Ordinal), end = kind < 0 ? -1 : line.IndexOf("] ", kind, StringComparison.Ordinal);
            if (end < 0 || kind > 30) return false;
            words = line.Substring(end + 2).TrimEnd();
            return DateTime.TryParseExact(line.Substring(0, kind), new[] { "d.M.yyyy HH:mm:ss.fff", "d.M.yyyy HH:mm:ss" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out at);
        }

        /// <summary>The steps of the last start in a log; null when it has none. <paramref name="until"/>: when the step named by <paramref name="last"/> ended, which has no line.</summary>
        public static List<LoadRecord.Step> Read(IEnumerable<string> log, string start, (string key, string line)[] lines, string last = null, DateTime? until = null)
        {
            DateTime? began = null;
            var seen = new DateTime?[lines.Length];
            foreach (string line in log)
            {
                if (!Split(line, out DateTime at, out string words)) continue;
                if (words == start) { began = at; Array.Clear(seen, 0, seen.Length); continue; }
                if (began == null) continue;
                for (int i = 0; i < lines.Length; i++) if (seen[i] == null && words == lines[i].line) seen[i] = at;
            }
            if (began == null) return null;
            var steps = new List<LoadRecord.Step>();
            DateTime now = began.Value;
            void To(string key, DateTime at) { if (at > now) { steps.Add(new LoadRecord.Step { Key = key, Seconds = Math.Round((at - now).TotalSeconds, 2) }); now = at; } }
            for (int i = 0; i < lines.Length; i++) if (seen[i] != null) To(lines[i].key, seen[i].Value);
            if (last != null && until != null) To(last, until.Value);
            return steps.Count == 0 ? null : steps;
        }

        /// <summary>
        /// Puts a start together from its steps and the clocks. What the game did with each mod's things was done by several threads at once, so a step's seconds are shared out by how much of
        /// that step's work each mod's things were.
        /// </summary>
        public static LoadRecord Make(List<LoadRecord.Step> steps, List<LoadRecord.Step> server, IEnumerable<LoadClocks.Sum> sums, System.Func<LoadClocks.Sum, string> modOf)
        {
            var r = new LoadRecord { Steps = steps ?? new List<LoadRecord.Step>(), ServerSteps = server ?? new List<LoadRecord.Step>() };
            r.Seconds = Math.Round((r.Steps.Count > 0 ? r.Steps : r.ServerSteps).Sum(s => s.Seconds), 1);
            var all = sums.Select(s => (s, mod: modOf(s) ?? "?")).ToList();
            foreach (var g in all.Where(a => a.s.Kind == LoadClocks.Kind.Own).GroupBy(a => (a.mod, a.s.Server)))
            {
                var top = g.GroupBy(a => a.s.Part).Select(p => (p.Key, seconds: p.Sum(a => a.s.Seconds))).OrderByDescending(p => p.seconds).First();
                double seconds = g.Sum(a => a.s.Seconds);
                if (seconds >= 0.05) r.Owns.Add(new LoadRecord.Own { Mod = g.Key.mod, Server = g.Key.Server, Seconds = Math.Round(seconds, 2), Part = top.Key, PartSeconds = Math.Round(top.seconds, 2) });
            }
            r.Owns = r.Owns.OrderByDescending(o => o.Seconds).ToList();
            var content = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var (kind, key) in new[] { (LoadClocks.Kind.Read, "s-read"), (LoadClocks.Kind.Models, "models"), (LoadClocks.Kind.Textures, "textures"), (LoadClocks.Kind.Draw, "draw") })
            {
                double took = r.Steps.Concat(r.ServerSteps).FirstOrDefault(s => s.Key == key)?.Seconds ?? 0;
                var of = all.Where(a => a.s.Kind == kind).ToList();
                double work = of.Sum(a => a.s.Seconds);
                if (took <= 0 || work <= 0) continue;
                foreach (var (s, mod) in of) content[mod] = (content.TryGetValue(mod, out double v) ? v : 0) + took * s.Seconds / work;
            }
            r.Contents = content.Where(c => c.Value >= 0.05).OrderByDescending(c => c.Value).Select(c => new LoadRecord.Content { Mod = c.Key, Seconds = Math.Round(c.Value, 2) }).ToList();
            return r;
        }
    }
}
