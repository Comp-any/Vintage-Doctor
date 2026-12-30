using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace VintageDoctor
{
    /// <summary>One of the mods a search is about: all of these were on when it began.</summary>
    public sealed class SearchMod
    {
        public string Id, Name;
        /// <summary>"id@version", as the game's list of mods that are off names it; more than one when it was updated in the middle.</summary>
        public List<string> Keys = new List<string>();
        /// <summary>The other mods of the search it can't be loaded without.</summary>
        public List<string> Needs = new List<string>();
    }

    /// <summary>A world that was opened while mods were off.</summary>
    public sealed class SearchWorld
    {
        public string File;
        /// <summary>The copy made before anything of it was loaded; null for one that was made new during the search.</summary>
        public string Copy;
    }

    /// <summary>
    /// Finding the mod that makes trouble by switching off half of them (1.23.0): which are on for each try, what an answer means, and when it is over. Nothing in here touches the game or a world.
    ///
    /// Two sets are kept: Good, with which the trouble was seen to be gone, and Bad, with which it was seen to be there; Good is always part of Bad, and both hold every mod that one of theirs needs. Each
    /// try is a set in between. When nothing fits in between any more, what Bad has more than Good is what makes the difference, whatever else is true. One mod may only do harm next to another, so it is
    /// then tried alone, and if that is well, the other one is looked for the same way, between "it alone" and "all that were on".
    /// </summary>
    public sealed class ModSearch
    {
        public const string AllOff = "alloff", Halves = "halves", Alone = "alone", Partner = "partner", Both = "both", Over = "over";
        public const string OneMod = "one", Pair = "pair", More = "more", NotMods = "notmods", Stopped = "stopped";

        public int Format = 1;
        public string Began;
        /// <summary>Mods are off, or are to be, because of this search.</summary>
        public bool Active;
        public List<SearchMod> Mods = new List<SearchMod>();
        public string Phase = AllOff;
        public List<string> Good = new List<string>(), Bad = new List<string>();
        public List<string> First = new List<string>(), Second = new List<string>();
        /// <summary>The mods of the search that are to be on in this try.</summary>
        public List<string> On = new List<string>();
        public int Try;
        public string Result;
        /// <summary>How often the game was started for this try, and whether it got as far as a world.</summary>
        public int Starts;
        public bool Reached;
        /// <summary>The try never got into a world, or a world couldn't be copied: all mods are on again until it is said how to go on.</summary>
        public bool Held;
        public string HeldFor;
        public List<SearchWorld> Worlds = new List<SearchWorld>();
        /// <summary>Everything as it was before each answer, for taking one back.</summary>
        public List<string> Before = new List<string>();
        /// <summary>Its end was shown.</summary>
        public bool Seen;
        /// <summary>The file couldn't be read: only which mods to put back is known.</summary>
        [JsonIgnore] public bool Broken;

        // ---------------------------------------------------------------- what is tried

        public SearchMod Get(string id) => Mods.FirstOrDefault(m => m.Id == id);
        public IEnumerable<string> All => Mods.Select(m => m.Id);
        public List<string> Off => All.Where(id => !On.Contains(id)).ToList();

        /// <summary>Some mods and all that they need.</summary>
        public HashSet<string> With(IEnumerable<string> ids)
        {
            var all = new HashSet<string>(StringComparer.Ordinal);
            var todo = new Stack<string>(ids);
            while (todo.Count > 0)
            {
                string id = todo.Pop();
                if (!all.Add(id)) continue;
                foreach (string need in Get(id)?.Needs ?? new List<string>()) if (Get(need) != null) todo.Push(need);
            }
            return all;
        }

        List<string> InOrder(IEnumerable<string> ids) { var set = new HashSet<string>(ids, StringComparer.Ordinal); return All.Where(set.Contains).ToList(); }

        /// <summary>A set about half way between two; null: nothing lies between them.</summary>
        public List<string> Between(ICollection<string> good, ICollection<string> bad)
        {
            var rest = All.Where(id => bad.Contains(id) && !good.Contains(id)).ToList();
            var added = new HashSet<string>(StringComparer.Ordinal);
            int half = Math.Max(1, rest.Count / 2);
            List<string> New(string id) => With(new[] { id }).Where(n => !good.Contains(n) && !added.Contains(n)).ToList();
            foreach (string id in rest)
            {
                if (added.Count >= half) break;
                if (added.Contains(id)) continue;
                List<string> more = New(id);
                if (added.Count + more.Count <= half) added.UnionWith(more);
            }
            if (added.Count == 0)
            {
                // (each needs more than half of the others: the one that needs least)
                List<string> least = rest.Select(New).OrderBy(l => l.Count).FirstOrDefault();
                if (least == null || least.Count >= rest.Count) return null;
                added.UnionWith(least);
            }
            return added.Count >= rest.Count ? null : InOrder(good.Concat(added));
        }

        /// <summary>A search among these mods. The first try is without any of them: if the trouble stays, it isn't a mod.</summary>
        public static ModSearch Begin(IEnumerable<SearchMod> mods, DateTime now)
        {
            var s = new ModSearch { Mods = mods.OrderBy(m => m.Id, StringComparer.Ordinal).ToList(), Active = true, Began = now.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture), Try = 1 };
            s.Bad = s.All.ToList();
            return s;
        }

        void Next(string phase, IEnumerable<string> on) { Phase = phase; On = InOrder(on); Try++; Starts = 0; Reached = false; Held = false; HeldFor = null; }
        void End(string result) { Phase = Over; Result = result; On = All.ToList(); Active = false; Held = false; HeldFor = null; Seen = false; }

        /// <summary>What a try showed: whether the trouble was there with the mods of <see cref="On"/>.</summary>
        public void Answer(bool trouble)
        {
            if (!Active || Phase == Over) return;
            List<string> before = Before;
            Before = new List<string>();
            before.Add(JsonConvert.SerializeObject(this));
            Before = before;
            switch (Phase)
            {
                case AllOff:
                    if (trouble) { End(NotMods); return; }
                    Good = new List<string>();
                    break;
                case Alone:
                    if (trouble) { End(OneMod); return; }
                    Good = On.ToList();
                    Phase = Partner;
                    break;
                case Both: End(trouble ? Pair : More); return;
                default: if (trouble) Bad = On.ToList(); else Good = On.ToList(); break;
            }
            string phase = Phase == AllOff ? Halves : Phase;
            if (Between(Good, Bad) is { } half) { Next(phase, half); return; }
            // Nothing in between any more: this is what makes the difference.
            var odd = Bad.Where(id => !Good.Contains(id)).ToList();
            if (phase == Halves)
            {
                First = odd;
                HashSet<string> alone = With(odd);
                if (alone.Count >= Bad.Count) { End(OneMod); return; }
                Next(Alone, alone);
                return;
            }
            Second = odd;
            HashSet<string> both = With(First.Concat(Second));
            if (both.Count >= Bad.Count) { End(Pair); return; }
            Next(Both, both);
        }

        /// <summary>Takes the last answer back. False: there is none.</summary>
        public bool Back()
        {
            if (Before.Count == 0) return false;
            var was = JsonConvert.DeserializeObject<ModSearch>(Before[Before.Count - 1]);
            Phase = was.Phase; Good = was.Good; Bad = was.Bad; First = was.First; Second = was.Second; On = was.On; Try = was.Try; Result = null; Active = true;
            // (the worlds and the keys are what really happened: they stay)
            Starts = 0; Reached = false; Held = false; HeldFor = null; Seen = false;
            Before.RemoveAt(Before.Count - 1);
            return true;
        }

        public void Stop() { End(Stopped); Seen = true; }

        /// <summary>How many tries there may be yet at most, this one counted.</summary>
        public int MostLeft
        {
            get
            {
                int Halvings(int n) { int k = 0; while (n > 1) { n = (n + 1) / 2; k++; } return k; }
                int between = Bad.Count - Good.Count, all = Halvings(Math.Max(1, Mods.Count));
                switch (Phase)
                {
                    case AllOff: return 1 + all + 1 + all + 1;
                    case Halves: return Halvings(between) + 1 + all + 1;
                    case Alone: return 1 + all + 1;
                    case Partner: return Halvings(between) + 1;
                    case Both: return 1;
                    default: return 0;
                }
            }
        }

        // ---------------------------------------------------------------- the game's list of mods that are off

        /// <summary>
        /// The list with everything this search switched off taken out again. Nothing else in it is touched: what was off before the search is in no search, because only mods that were on are, and what the
        /// player switched off besides stays off. It goes by every name a mod of the search ever had, so it doesn't matter how far the search came or which try was the last to be written down.
        /// </summary>
        public List<string> PutBack(IEnumerable<string> list)
        {
            var ours = new HashSet<string>(Mods.SelectMany(m => m.Keys), StringComparer.Ordinal);
            return (list ?? new string[0]).Where(k => !ours.Contains(k)).ToList();
        }

        /// <summary>The list for this try.</summary>
        public List<string> ForTry(IEnumerable<string> list)
        {
            List<string> all = PutBack(list);
            if (Active && !Held) foreach (string id in Off) foreach (string key in Get(id).Keys) all.Add(key);
            return all;
        }

        // ---------------------------------------------------------------- kept between starts

        public static string FileIn(string folder) => Path.Combine(folder, "mod-search.json");
        /// <summary>The same in plain words, for somebody who has to do it without the doctor.</summary>
        public static string NoteIn(string folder) => Path.Combine(folder, "mods-switched-off-for-a-search.txt");
        static readonly object gate = new object();

        /// <summary>The search that is kept, or null. A file that can't be read is no reason to leave mods off: the note beside it says which to put back.</summary>
        public static ModSearch Load(string folder)
        {
            lock (gate)
            {
                bool there = false;
                foreach (string file in new[] { FileIn(folder), FileIn(folder) + ".bak" })
                {
                    if (!File.Exists(file)) continue;
                    there = true;
                    try
                    {
                        var s = JsonConvert.DeserializeObject<ModSearch>(File.ReadAllText(file));
                        if (s?.Mods == null || s.Mods.Count == 0 || s.Mods.Any(m => m?.Id == null || m.Keys == null) || s.On == null) continue;
                        // (the one before the last: how far the search came isn't known then, only which mods it is about)
                        if (file != FileIn(folder)) { if (!s.Active && !File.Exists(NoteIn(folder))) return s; s.Broken = s.Active = s.Held = true; s.HeldFor = "broken"; }
                        return s;
                    }
                    catch { }
                }
                string note = NoteIn(folder);
                if (!there && !File.Exists(note) || !File.Exists(note)) return null;
                try
                {
                    var keys = File.ReadAllLines(note).Where(l => l.StartsWith("  ", StringComparison.Ordinal) && l.IndexOf('@') > 0).Select(l => l.Trim()).ToList();
                    if (keys.Count == 0) return null;
                    return new ModSearch { Broken = true, Active = true, Held = true, HeldFor = "broken", Mods = keys.Select(k => new SearchMod { Id = k.Split('@')[0], Name = k.Split('@')[0], Keys = { k } }).ToList() };
                }
                catch { return null; }
            }
        }

        /// <summary>Written whole or not at all; the one before is kept beside it. It throws when it can't be written: then nothing may be switched.</summary>
        public void Save(string folder)
        {
            lock (gate)
            {
                Directory.CreateDirectory(folder);
                string file = FileIn(folder), fresh = file + ".new";
                using (var stream = new FileStream(fresh, FileMode.Create, FileAccess.Write))
                using (var writer = new StreamWriter(stream))
                {
                    writer.Write(JsonConvert.SerializeObject(this, Formatting.Indented));
                    writer.Flush();
                    stream.Flush(true);
                }
                // The note first: from here on it is true, whatever becomes of the rest.
                string note = NoteIn(folder);
                if (Active) File.WriteAllText(note, Note());
                if (File.Exists(file)) File.Replace(fresh, file, file + ".bak"); else File.Move(fresh, file);
                if (!Active) File.Delete(note);
            }
        }

        string Note() => "Vintage Doctor is looking for a mod that makes trouble, and has switched some of your mods off for that.\n"
            + "These were all on when the search began (" + Began + "). To end it: /doctor search in the game, then \"End the search\".\n\n"
            + "Without the doctor: on your own computer switch them on in the game's Mod Manager; on a server take them out of DisabledMods\n"
            + "in serverconfig.json while the server is stopped.\n\n"
            + string.Join("\n", Mods.SelectMany(m => m.Keys).Select(k => "  " + k)) + "\n";
    }
}
