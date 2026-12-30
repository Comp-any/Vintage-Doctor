using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace VintageDoctor
{
    /// <summary>
    /// What the doctor's own buttons changed (1.23.0), with what it takes to change it back: where a file was and where it went, what was put in its place, a mod that was switched off, a setting's old value.
    /// Changing back never writes over anything: what is in the way goes to the backups folder too, and if that is something newer than what the doctor left there, it asks first.
    /// </summary>
    public static class Undo
    {
        public sealed class Change
        {
            public int Nr;
            public string When;
            /// <summary>"file", "mod" or "setting".</summary>
            public string Kind;
            /// <summary>What it is about, for the list: a file's or a mod's name, a setting.</summary>
            public string Name;
            /// <summary>Where the file was, where it was put, and what stands in its place because of the doctor (null: nothing).</summary>
            public string Was, Kept, Left, LeftIs;
            public string Key, Old, New;
            public string UndoneAt;
        }

        const int Most = 100;
        static readonly object gate = new object();
        static readonly Dictionary<int, long> asked = new Dictionary<int, long>();
        static string FileOf(VintageDoctorSystem d) => Path.Combine(d.DataFolder, "changes.json");

        public static List<Change> List(VintageDoctorSystem d)
        {
            lock (gate)
            {
                try { return File.Exists(FileOf(d)) ? JsonConvert.DeserializeObject<List<Change>>(File.ReadAllText(FileOf(d))) ?? new List<Change>() : new List<Change>(); }
                catch { return new List<Change>(); }
            }
        }

        static void Save(VintageDoctorSystem d, List<Change> all)
        {
            string file = FileOf(d);
            File.WriteAllText(file + ".new", JsonConvert.SerializeObject(all, Formatting.Indented));
            File.Move(file + ".new", file, true);
        }

        /// <summary>A note that can't be kept is no reason for a fix to fail: the files are in the backups folder all the same.</summary>
        static void Note(VintageDoctorSystem d, Change c)
        {
            try
            {
                lock (gate)
                {
                    List<Change> all = List(d);
                    c.Nr = all.Count == 0 ? 1 : all.Max(o => o.Nr) + 1;
                    c.When = DateTime.Now.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
                    all.Add(c);
                    while (all.Count > Most) all.RemoveAt(0);
                    Save(d, all);
                }
            }
            catch { }
        }

        /// <summary>A file or folder went to the backups. left: what the doctor put in its place, or beside it; null: nothing.</summary>
        public static void Moved(VintageDoctorSystem d, string was, string kept, string left = null) =>
            Note(d, new Change { Kind = "file", Name = Path.GetFileName(was.TrimEnd('/', '\\')), Was = was, Kept = kept, Left = left, LeftIs = left == null ? null : Is(left) });
        public static void SwitchedOff(VintageDoctorSystem d, string name, string key) => Note(d, new Change { Kind = "mod", Name = name, Key = key });
        public static void Set(VintageDoctorSystem d, string key, string old, string now) => Note(d, new Change { Kind = "setting", Name = key.Substring(key.IndexOf(':') + 1), Key = key, Old = old, New = now });

        static bool There(string path) => path != null && (File.Exists(path) || Directory.Exists(path));

        /// <summary>What a file holds, as a short number; null for a folder or a file that can't be read, which is then never taken for the one the doctor left.</summary>
        static string Is(string file)
        {
            try { using FileStream s = File.OpenRead(file); using SHA256 sha = SHA256.Create(); return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", ""); }
            catch { return null; }
        }

        public enum State { Can, AskFirst, Gone, Already, Done }

        /// <summary>Whether it can be changed back, and what is in the way (a file's name, or a setting's value now).</summary>
        public static State Look(ICoreAPI api, Change c, out string inTheWay)
        {
            inTheWay = null;
            if (c.UndoneAt != null) return State.Done;
            switch (c.Kind)
            {
                case "file":
                    if (!There(c.Kept)) return State.Gone;
                    foreach (string path in new[] { c.Was, c.Left }.Where(p => p != null).Distinct())
                    {
                        if (!There(path) || path == c.Left && c.LeftIs != null && Is(path) == c.LeftIs) continue;
                        inTheWay = path;
                        return State.AskFirst;
                    }
                    return State.Can;
                case "mod":
                    return ModSwitches.Read(api)?.Contains(c.Key) == true ? State.Can : State.Already;
                case "setting":
                    string now = Value(api, c.Key);
                    if (now == null) return State.Gone;
                    if (now == c.Old) return State.Already;
                    if (now == c.New) return State.Can;
                    inTheWay = now;
                    return State.AskFirst;
                default: return State.Gone;
            }
        }

        /// <summary>A setting's value as text ("int:viewDistance"); null: not on this side.</summary>
        public static string Value(ICoreAPI api, string key)
        {
            if (!(api is ICoreClientAPI capi)) return null;
            string name = key.Substring(key.IndexOf(':') + 1);
            try
            {
                switch (key.Split(':')[0])
                {
                    case "int": return capi.Settings.Int[name].ToString(System.Globalization.CultureInfo.InvariantCulture);
                    case "bool": return capi.Settings.Bool[name] ? "true" : "false";
                    case "float": return capi.Settings.Float[name].ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            catch { }
            return null;
        }

        /// <summary>For five minutes after it asked, a second press means yes.</summary>
        public static bool Asked(int nr) { lock (gate) return asked.TryGetValue(nr, out long until) && Environment.TickCount64 < until; }

        internal static string Run(DoctorFixContext x)
        {
            string[] said = (x.Argument ?? "").Trim().Split(' ');
            if (!int.TryParse(said[0], out int nr)) return x.Failed(x.T("undo-none", x.Argument));
            lock (gate)
            {
                List<Change> all = List(x.Doctor);
                Change c = all.FirstOrDefault(o => o.Nr == nr);
                if (c == null) return x.Failed(x.T("undo-none", nr));
                State state = Look(x.Api, c, out string inTheWay);
                if (state == State.Done || state == State.Already) return x.T("undo-already", c.Name);
                if (state == State.Gone) return x.Failed(x.T("undo-gone", c.Name));
                if (state == State.AskFirst && !(said.Length > 1 && said[1] == "yes" && Asked(nr)))
                {
                    asked[nr] = Environment.TickCount64 + 5 * 60000;
                    return x.Failed(c.Kind == "setting" ? x.T("undo-ask-setting", c.Name, inTheWay, c.New) : x.T("undo-ask-file", Path.GetFileName(inTheWay), Written(inTheWay)));
                }
                asked.Remove(nr);
                string aside = null;
                try
                {
                    switch (c.Kind)
                    {
                        case "file":
                            string backups = BuiltInFixes.Backups(x);
                            foreach (string path in new[] { c.Left, c.Was }.Where(There).Distinct().ToList()) aside = FolderScan.MoveAside(path, backups);
                            if (There(c.Was)) return x.Failed(x.T("undo-inuse", Path.GetFileName(c.Was)));
                            Directory.CreateDirectory(Path.GetDirectoryName(c.Was.TrimEnd('/', '\\')));
                            // (copied, not moved: what is in the backups stays there)
                            if (File.Exists(c.Kept)) File.Copy(c.Kept, c.Was, false); else CopyFolder(c.Kept, c.Was);
                            break;
                        case "mod":
                            List<string> list = ModSwitches.Read(x.Api);
                            list.RemoveAll(k => k == c.Key);
                            if (!ModSwitches.Write(x.Api, list)) return x.Failed(x.T("fix-disable-manual", c.Key));
                            break;
                        case "setting":
                            if (!Put((ICoreClientAPI)x.Api, c.Key, c.Old)) return x.Failed(x.T("fix-setting-bad", c.Key));
                            break;
                    }
                }
                catch (Exception e) { return x.Failed(x.T("undo-failed", c.Name, e.Message)); }
                c.UndoneAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
                try { Save(x.Doctor, all); } catch { }
                return x.T("undo-done", c.Name) + (aside != null ? " " + x.T("undo-done-aside", Anonymise.Short(aside)) : "") + (c.Kind == "setting" ? "" : " " + x.T("undo-done-restart"));
            }
        }

        internal static string Written(string path)
        {
            try { return (Directory.Exists(path) ? Directory.GetLastWriteTime(path) : File.GetLastWriteTime(path)).ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture); }
            catch { return "?"; }
        }

        static bool Put(ICoreClientAPI capi, string key, string value)
        {
            string name = key.Substring(key.IndexOf(':') + 1);
            var c = System.Globalization.CultureInfo.InvariantCulture;
            switch (key.Split(':')[0])
            {
                case "int": capi.Settings.Int[name] = int.Parse(value, c); return true;
                case "bool": capi.Settings.Bool[name] = value == "true"; return true;
                case "float": capi.Settings.Float[name] = float.Parse(value, c); return true;
                default: return false;
            }
        }

        static void CopyFolder(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), false);
            foreach (string d in Directory.GetDirectories(from)) CopyFolder(d, Path.Combine(to, Path.GetFileName(d)));
        }
    }

    public static partial class Checks
    {
        public const string TopicUndo = "undo", FixUndo = "doctor:undo";

        public static void UndoPage(DoctorContext x)
        {
            x.Section(x.T("sec-undo"));
            UndoCards(x, Undo.List(x.Doctor));
        }

        public static void UndoCards(DoctorContext x, List<Undo.Change> all)
        {
            if (all.Count == 0) { x.Info(x.T("undo-nothing")); x.Explain(x.T("undo-what")); return; }
            foreach (Undo.Change c in all.OrderByDescending(c => c.Nr).Take(40))
            {
                Undo.State state = Undo.Look(x.Api, c, out string inTheWay);
                x.Info(c.When + "  " + (c.Kind == "mod" ? x.T("undo-was-mod", c.Name) : c.Kind == "setting" ? x.T("undo-was-setting", c.Name, c.Old, c.New) : c.Left == null ? x.T("undo-was-moved", c.Name) : x.T("undo-was-replaced", c.Name)));
                if (c.Kind == "file") x.Detail(x.T("undo-kept", Anonymise.Short(c.Kept)));
                switch (state)
                {
                    case Undo.State.Done: x.Detail(x.T("undo-state-done", c.UndoneAt)); break;
                    case Undo.State.Already: x.Detail(x.T("undo-state-already")); break;
                    case Undo.State.Gone: x.Detail(x.T("undo-state-gone")); break;
                    default:
                        if (state == Undo.State.AskFirst) x.Detail(c.Kind == "setting" ? x.T("undo-ask-setting", c.Name, inTheWay, c.New) : x.T("undo-ask-file", System.IO.Path.GetFileName(inTheWay), Undo.Written(inTheWay)));
                        x.FixButton(FixUndo, state == Undo.State.AskFirst && Undo.Asked(c.Nr) ? c.Nr + " yes" : c.Nr.ToString(), state == Undo.State.AskFirst && Undo.Asked(c.Nr) ? x.T("btn-undo-sure") : x.T("btn-undo"));
                        break;
                }
            }
            x.Line(x.T("undo-what"));
        }
    }
}
