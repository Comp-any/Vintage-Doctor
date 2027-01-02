using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using ModScanning;
using Newtonsoft.Json;

namespace VintageDoctor
{
    /// <summary>What the doctor remembers of one mod between sessions, and what it noticed that nobody has said yes to.</summary>
    public sealed class ModPrint
    {
        /// <summary>The version last seen, and when ("yyyy-MM-dd HH:mm").</summary>
        public string Version, Seen;
        /// <summary>Each version's file as a fingerprint (SHA-256).</summary>
        public Dictionary<string, string> Files = new Dictionary<string, string>();
        /// <summary>Everything any version seen here was able to do, by the scan numbered <see cref="Scan"/>.</summary>
        public List<string> Abilities = new List<string>();
        public int Scan;
        /// <summary>The last look read the whole mod: only then is something not seen before something new.</summary>
        public bool Whole;
        /// <summary>What it can do that it couldn't before, and the version that couldn't.</summary>
        public List<string> New = new List<string>();
        public string NewSince;
        /// <summary>The version whose file isn't the one it was.</summary>
        public string Changed;
    }

    /// <summary>
    /// Notices when a mod that was trusted becomes another (1.25.0): an update that can do things the mod couldn't do before, or a
    /// file that is different though its version is the same. What was noticed stays until somebody presses "I know about this".
    /// </summary>
    internal sealed class ModPrints
    {
        /// <summary>Worth a word when new, but ordinary.</summary>
        static readonly HashSet<string> Mild = new HashSet<string>(StringComparer.Ordinal) { "web", "closes", "readscode", "crashlogs", "latecalls", "userfolders", "unpatchesall", "unsafedata", "scriptengine", "stops", "openslink", "clipboard", "loadapart" };
        /// <summary>Not worth a word.</summary>
        static readonly HashSet<string> Nothing = new HashSet<string>(StringComparer.Ordinal) { "files", "packed", "hidetool" };
        const int MostVersions = 20;

        readonly string file;
        readonly object gate = new object();
        Dictionary<string, ModPrint> all;
        /// <summary>Why what was remembered couldn't be read, and the name it was put aside under (null: it is still where it was).</summary>
        public readonly string Trouble, Aside;

        public ModPrints(string file)
        {
            this.file = file;
            if (file != null && File.Exists(file))
                try { all = JsonConvert.DeserializeObject<Dictionary<string, ModPrint>>(File.ReadAllText(file)) ?? throw new JsonException("it is empty"); }
                catch (Exception e) when (e is JsonException || e is IOException || e is UnauthorizedAccessException)
                {
                    // Never written over: it is put aside first. Where that fails too, nothing is saved.
                    Trouble = e.Message;
                    try { string aside = file + ".unreadable-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture); File.Move(file, aside); Aside = Path.GetFileName(aside); }
                    catch (Exception no) when (no is IOException || no is UnauthorizedAccessException) { Trouble += "; " + no.Message; }
                }
            all = all ?? new Dictionary<string, ModPrint>();
        }

        public static bool Serious(IEnumerable<string> ids) => ids.Any(i => !Mild.Contains(i));

        /// <summary>What was noticed about a mod as it is now; null: nothing.</summary>
        public ModPrint Noticed(string id, string version)
        {
            lock (gate)
            {
                if (!all.TryGetValue(id, out ModPrint p) || p.Version != version) return null;
                return p.New.Count > 0 || p.Changed == version ? new ModPrint { Version = p.Version, New = p.New.ToList(), NewSince = p.NewSince, Changed = p.Changed == version ? version : null } : null;
            }
        }

        /// <summary>Somebody knows about it. False: there was nothing.</summary>
        public bool Known(string id)
        {
            lock (gate)
            {
                if (!all.TryGetValue(id, out ModPrint p) || p.New.Count == 0 && p.Changed == null) return false;
                p.New.Clear();
                p.NewSince = p.Changed = null;
                Save();
                return true;
            }
        }

        /// <summary>Takes note of one mod as it is now. <paramref name="print"/>: its file's fingerprint, null for a folder. <paramref name="own"/>: the doctor changed the file itself since the time it is given.</summary>
        public void Look(string id, string version, string print, ModScan scan, string now, System.Func<string, bool> own = null)
        {
            lock (gate)
            {
                var can = scan.Abilities.Select(a => a.Id).ToList();
                if (!all.TryGetValue(id, out ModPrint p)) all[id] = p = new ModPrint { Scan = ModScan.Version, Whole = scan.Whole, Abilities = can };
                else
                {
                    bool other = print != null && p.Files.TryGetValue(version, out string before) && before != print;
                    if (other && own != null && own(p.Seen)) other = false;
                    if (other) p.Changed = version;
                    else if (p.Changed != version) p.Changed = null;
                    if (p.Scan != ModScan.Version) { p.Scan = ModScan.Version; p.Abilities = can; }   // the scan finds other things than it did: no news about the mod
                    else
                    {
                        // (A folder is somebody's own work in progress: there only another version counts.)
                        if (p.Whole && (p.Version != version || other))
                            foreach (string a in can.Where(a => !p.Abilities.Contains(a) && !Nothing.Contains(a) && !p.New.Contains(a)))
                            {
                                p.New.Add(a);
                                p.NewSince = p.NewSince ?? p.Version;
                            }
                        p.Abilities = p.Abilities.Union(can).ToList();
                    }
                    p.New.RemoveAll(a => !can.Contains(a));   // gone again, or the version before is back
                    if (p.New.Count == 0) p.NewSince = null;
                    p.Whole = scan.Whole;
                }
                if (print != null)
                {
                    p.Files.Remove(version);
                    while (p.Files.Count >= MostVersions) p.Files.Remove(p.Files.Keys.First());
                    p.Files[version] = print;
                }
                p.Version = version;
                p.Seen = now;
            }
        }

        public void Save()
        {
            if (file == null || Trouble != null && Aside == null) return;
            lock (gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file + ".new", JsonConvert.SerializeObject(all, Formatting.Indented));
                File.Move(file + ".new", file, true);
            }
        }

        /// <summary>A file's fingerprint; null for a folder, or a file that can't be read.</summary>
        public static string Of(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using (FileStream s = File.OpenRead(path)) return Convert.ToHexString(SHA256.HashData(s));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }   // the scan says of the same file that it couldn't be read
        }

        /// <summary>Looks at all mods in the background; the answer is there when <see cref="Done"/> is.</summary>
        public void Start(VintageDoctorSystem doctor, ModSnapshot mods, string now)
        {
            Done = Task.Run(() =>
            {
                // The first time takes longest: out of the way here. What it says is asked again for each page.
                try { ScanTrial.Failure(); } catch (Exception) { }   // the page tries again, and says it
                try
                {
                    var changes = Undo.List(doctor).Where(c => c.Kind == "file").ToList();
                    foreach (var (mod, scan) in ModScans.Of(mods.UserMods, 600000, out _))
                    {
                        string path = mod.SourcePath;
                        // A zip the doctor repacked, or put back: the same minute counts, since that is all it writes down.
                        bool Own(string since) => changes.Any(c => (c.Was == path || c.Left == path) && (string.CompareOrdinal(c.When, since) >= 0 || c.UndoneAt != null && string.CompareOrdinal(c.UndoneAt, since) >= 0));
                        Look(mod.Id, mod.Version, Of(path), scan, now, Own);
                    }
                    Save();
                }
                catch (Exception e) { Error = e.Message; }
            });
        }
        public Task Done = Task.CompletedTask;
        public string Error;
    }
}
