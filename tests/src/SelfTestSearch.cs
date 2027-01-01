using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VintageDoctor
{
    /// <summary>The self-test's part for the search for a bad mod (1.23.0): whole searches among made-up mods, answered by what is really wrong with them. Needs nothing of the game.</summary>
    internal static class SearchSimulation
    {
        sealed class Outcome { public string Wrong; public int Tries, Predicted; public ModSearch End; }

        /// <summary>Mods with needs at random (never in a ring, unless asked for), some switched off by the player before.</summary>
        static List<SearchMod> Mods(Random r, int n, bool ring)
        {
            var all = Enumerable.Range(0, n).Select(i => new SearchMod { Id = "m" + i.ToString("000"), Name = "Mod " + i, Keys = { "m" + i.ToString("000") + "@1." + i } }).ToList();
            for (int i = 1; i < n; i++) if (r.Next(3) == 0) for (int k = r.Next(1, 4); k > 0; k--) { string need = all[r.Next(Math.Max(1, i))].Id; if (!all[i].Needs.Contains(need)) all[i].Needs.Add(need); }
            if (ring && n > 2) { all[0].Needs.Add(all[n - 1].Id); if (!all[n - 1].Needs.Contains(all[0].Id)) all[n - 1].Needs.Add(all[0].Id); }
            return all.OrderBy(_ => r.Next()).ToList();
        }

        static Outcome Search(Random r, List<SearchMod> mods, List<HashSet<string>> bad, string folder, List<string> before)
        {
            var o = new Outcome();
            ModSearch s = ModSearch.Begin(mods, new DateTime(2026, 12, 30));
            o.Predicted = s.MostLeft;
            bool Trouble(ICollection<string> on) => bad.Any(b => b.All(on.Contains));
            List<string> list = s.ForTry(before);
            while (s.Active && o.Tries < 1000)
            {
                o.Tries++;
                if (folder != null) { s.Save(folder); s = ModSearch.Load(folder); }
                if (s.On.Any(id => !s.With(new[] { id }).All(s.On.Contains))) o.Wrong = "a mod is on without one it needs";
                if (!s.PutBack(list).SequenceEqual(before)) o.Wrong = "putting back gives another list than there was";
                if (s.Off.Any(id => !list.Contains(s.Get(id).Keys[0])) || s.On.Any(id => list.Contains(s.Get(id).Keys[0]))) o.Wrong = "the list isn't what the try says";
                int left = s.MostLeft;
                bool now = Trouble(s.On);
                if (r.Next(6) == 0)
                {
                    // A wrong answer, taken back.
                    string was = string.Join(",", s.On) + s.Phase + s.Try;
                    s.Answer(!now);
                    if (!s.Back() || string.Join(",", s.On) + s.Phase + s.Try != was || !s.Active) o.Wrong = "an answer taken back leaves another try";
                }
                s.Answer(now);
                // (mods that need others make the halves uneven: a try may bring it no nearer by this count, but never further away)
                if (s.Active && s.MostLeft > left) o.Wrong = "the end doesn't come nearer: " + left + " then " + s.MostLeft + " in " + s.Phase;
                list = s.ForTry(list);
            }
            if (s.Active) o.Wrong = "never ends";
            if (!list.SequenceEqual(before)) o.Wrong = "at the end the list isn't what it was";
            if (o.Tries > o.Predicted) o.Wrong = o.Tries + " tries, " + o.Predicted + " said";
            HashSet<string> first = s.With(s.First), both = s.With(s.First.Concat(s.Second));
            switch (s.Result)
            {
                case ModSearch.OneMod: if (!Trouble(first)) o.Wrong = "one mod named that makes no trouble"; break;
                case ModSearch.Pair: if (!Trouble(both) || Trouble(first)) o.Wrong = "a pair named that isn't one"; break;
                case ModSearch.More: if (Trouble(both)) o.Wrong = "more said where two are enough"; break;
                case ModSearch.NotMods: if (!Trouble(new List<string>())) o.Wrong = "said to be no mod"; break;
                default: o.Wrong = "ended with " + s.Result; break;
            }
            o.End = s;
            return o;
        }

        public static void Run(Action<string, bool, string> check, string temp)
        {
            var r = new Random(1230);
            string folder = Path.Combine(temp, "search-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var before = new List<string> { "oldmod@1.0.0", "another", "m000@0.9" };
                string wrong = null;
                int most = 0, searches = 0;
                void Go(string what, List<SearchMod> mods, List<HashSet<string>> bad, Func<Outcome, bool> right, bool disk = false)
                {
                    Outcome o = Search(r, mods, bad, disk ? folder : null, before);
                    searches++;
                    most = Math.Max(most, o.Tries);
                    if (o.Wrong == null && !right(o)) o.Wrong = "found " + o.End.Result + " " + string.Join(",", o.End.First) + " / " + string.Join(",", o.End.Second);
                    if (o.Wrong != null) wrong ??= what + " among " + mods.Count + " (" + string.Join(" | ", bad.Select(b => string.Join("+", b))) + "): " + o.Wrong;
                }
                HashSet<string> Some(List<SearchMod> mods, int n) => new HashSet<string>(mods.OrderBy(_ => r.Next()).Take(n).Select(m => m.Id));
                for (int i = 0; i < 3000; i++)
                {
                    var mods = Mods(r, r.Next(2, 130), i % 10 == 0);
                    bool ring = i % 10 == 0;
                    var one = Some(mods, 1);
                    Go("one", mods, new List<HashSet<string>> { one }, o => o.End.Result == ModSearch.OneMod && o.End.First.Contains(one.First()) && (ring || o.End.First.Count == 1), i % 50 == 0);
                }
                check("search by halves: one bad mod is always found, among 2 to 129 with needs of their own", wrong == null, wrong ?? searches + " searches, at most " + most + " tries");
                wrong = null; most = 0;
                for (int i = 0; i < 3000; i++)
                {
                    var mods = Mods(r, r.Next(2, 130), false);
                    var two = Some(mods, 2);
                    var s = new ModSearch { Mods = mods };
                    bool apart = two.All(a => two.All(b => a == b || !s.With(new[] { a }).Contains(b)));
                    Go("two", mods, new List<HashSet<string>> { two }, o => apart ? o.End.Result == ModSearch.Pair && two.SetEquals(o.End.First.Concat(o.End.Second)) : o.End.Result == ModSearch.OneMod && two.Contains(o.End.First.Single()), i % 50 == 0);
                }
                check("search by halves: two that only make trouble together are found, and one that brings the other along is named alone", wrong == null, wrong ?? "at most " + most + " tries");
                wrong = null; most = 0;
                for (int i = 0; i < 3000; i++)
                {
                    var mods = Mods(r, r.Next(3, 130), i % 7 == 0);
                    var bad = Enumerable.Range(0, r.Next(1, 4)).Select(_ => Some(mods, r.Next(1, 4))).ToList();
                    Go("many", mods, bad, o => true);
                }
                Go("none", Mods(r, 40, false), new List<HashSet<string>> { new HashSet<string>() }, o => o.End.Result == ModSearch.NotMods && o.Tries == 1);
                check("search by halves: several things wrong at once, three that need each other, or no mod at all: what is said is always true", wrong == null, wrong ?? "at most " + most + " tries");

                // ---- broken off anywhere, and files that were hurt
                var few = Mods(r, 12, false);
                ModSearch b = ModSearch.Begin(few, DateTime.Now);
                bool exact = true;
                List<string> now = b.ForTry(before);
                for (int i = 0; i < 4 && b.Active; i++)
                {
                    exact &= now.Except(before).Count() == b.Off.Count;
                    var stop = ModSearch.Load(Written(b, folder));
                    // Mods the player switched off by hand in the middle stay off.
                    var by = now.Concat(new[] { "handmade@2" }).ToList();
                    stop.Stop();
                    exact &= stop.ForTry(by).SequenceEqual(before.Concat(new[] { "handmade@2" })) && !stop.Active && stop.Seen;
                    b.Answer(i % 2 == 0 ? false : true);
                    now = b.ForTry(now);
                }
                check("search by halves: broken off at any try, exactly the mods that were on come back, and nothing else is touched", exact, string.Join(" ", now));
                b = ModSearch.Begin(few, DateTime.Now);
                b.Save(folder);
                b.Answer(false);
                b.Save(folder);
                now = b.ForTry(before);
                b.Held = true;
                exact = b.ForTry(now).SequenceEqual(before);
                b.Held = false;
                string file = ModSearch.FileIn(folder);
                File.WriteAllText(file, File.ReadAllText(file).Substring(0, 200));
                ModSearch bak = ModSearch.Load(folder);
                exact &= bak != null && bak.Broken && bak.Active && bak.PutBack(now).SequenceEqual(before);
                File.WriteAllText(file + ".bak", "");
                ModSearch note = ModSearch.Load(folder);
                exact &= note != null && note.Broken && note.Active && note.Mods.Count == 12 && note.PutBack(now).SequenceEqual(before);
                File.Delete(file); File.Delete(file + ".bak");
                exact &= ModSearch.Load(folder)?.Broken == true;
                note.Stop();
                note.Save(folder);
                ModSearch over = ModSearch.Load(folder);
                exact &= over != null && !over.Active && !over.Broken && !File.Exists(ModSearch.NoteIn(folder));
                check("search by halves: with its file cut off, its spare empty or both gone, the list of what to put back is still known", exact, bak?.Mods.Count + " / " + note?.Mods.Count);
                // A mod that was updated in the middle is in the list under both its versions.
                b = ModSearch.Begin(few, DateTime.Now);
                b.Mods[0].Keys.Add(b.Mods[0].Id + "@9.9");
                check("search by halves: a mod that was updated in the middle comes back too", b.ForTry(before).Contains(b.Mods[0].Id + "@9.9") && b.PutBack(b.ForTry(before)).SequenceEqual(before), null);
            }
            finally { try { Directory.Delete(folder, true); } catch { } }
        }

        static string Written(ModSearch s, string folder) { s.Save(folder); return folder; }
    }
}
