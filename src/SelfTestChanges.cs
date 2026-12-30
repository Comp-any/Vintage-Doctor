using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>The self-test's part for 1.23.0: the search's page, freezes, the next version of the game, what a mod taken out would cost, and changing back what the doctor changed.</summary>
    public static partial class SelfTest
    {
        static readonly string[] AskedForOnly = { "for a bad mod", "switching off half", "next version of the game", "Mod DB can say", "would lose without", "would be lost without", "What the doctor changed", "Change it back", "stood still", "held the server up" };

        // What the check looks at: the game's own names for these.
        sealed class Clock { public long LastUpdateMilliseconds; public int Millisecondinterval; public string Name; }

        static void ChangeTests(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder)
        {
            SearchSimulation.Run((name, ok, detail) => t.Check(name, ok, detail), folder);

            // ---- the healthy server's check-up has none of it
            Evidence ev = doctor.EvidenceNow(false);
            string checkup = doctor.CheckUp(doctor.BuildPage(ev, null, "en", Pages.Overview, ""), ev, null, "en").PlainText(sapi.World);
            var grown = checkup.Split('\n').Where(l => AskedForOnly.Any(l.Contains)).ToList();
            t.Check("the healthy server's check-up has nothing of 1.23.0's", grown.Count == 0, string.Join(" / ", grown));

            // ---- the search's page, for each way it can stand
            var loaded = ev.Mods.UserMods.ToList();
            ModSearch Fresh() => ModSearch.Begin(loaded.Where(m => m.Id != API.DoctorApi.ModId).Select(m => new SearchMod { Id = m.Id, Name = m.Name, Keys = { m.Key } }), DateTime.Now);
            string Search(ModSearch s, bool waits = false, List<ModEntry> with = null) { DoctorContext x = Blank(doctor, sapi); Checks.SearchCards(x, s, with ?? loaded, waits, true); return x.R.PlainText(sapi.World); }
            var none = loaded.Where(m => m.Id == API.DoctorApi.ModId).ToList();
            string offer = Search(null), ask = Search(Fresh(), false, none), wait = Search(Fresh(), true), wrong = Search(Fresh());
            ModSearch held = Fresh(); held.Held = true; held.HeldFor = "nostart";
            ModSearch nocopy = Fresh(); nocopy.Held = true; nocopy.HeldFor = "nocopy: no room";
            string h = Search(held), nc = Search(nocopy);
            ModSearch one = Fresh(); one.Answer(false); while (one.Active) one.Answer(one.On.Contains(loaded.First(m => m.Id != API.DoctorApi.ModId).Id));
            one.Worlds.Add(new SearchWorld { File = "/x/my world.vcdbs", Copy = "copy-1.vcdbs" });
            string found = Search(one);
            t.Check("search page: it offers with its warnings, asks only when the right mods are loaded, waits for the start, and says why it holds", offer.Contains("doctor:search begin") && offer.Contains("loses what is inside") && ask.Contains("doctor:search yes") && ask.Contains("doctor:search end")
                && !wait.Contains("doctor:search yes") && wait.Contains("begins with the next start") && !wrong.Contains("doctor:search yes") && wrong.Contains("doesn't count") && h.Contains("never got as far") && h.Contains("doctor:search yes") && !nc.Contains("doctor:search yes") && nc.Contains("no room"),
                string.Join(" ## ", ask, wait, wrong, h, nc));
            t.Check("search page: the end names the mod, says that all are on again, and where the copy of the world is", found.Contains("It is " + loaded.First(m => m.Id != API.DoctorApi.ModId).Name + ": with it") && found.Contains("are switched on again") && found.Contains("copy-1.vcdbs"), found);
            t.Check("search page: until the start that loads them all again, no new search is offered", Search(one, true).Contains("loaded at the next start") && !Search(one, true).Contains("doctor:search begin") && Search(one).Contains("doctor:search begin"));
            t.Check("search: nothing was begun by looking", doctor.Search() == null && !File.Exists(ModSearch.FileIn(doctor.DataFolder)) && doctor.RunFix(Checks.FixSearch, "yes", null, "en", ev).StartsWith(DoctorReport.WarnMark) && doctor.RunFix(Checks.FixSearch, "end", null, "en", ev).StartsWith(DoctorReport.WarnMark));

            FreezeTests(t, doctor, sapi, folder);

            // ---- the next version of the game
            string Next(string mine, params string[] all) => string.Join("+", NextGame.NextOf(mine, all).DefaultIfEmpty("none"));
            string next = string.Join(" ", Next("1.22.7", "1.22.6", "1.22.7", "1.22.8", "1.23.0-pre.5"), Next("1.22.8", "1.22.7", "1.22.8", "1.23.0-pre.5", "1.23.0-rc.1", "1.23.0-pre.10", "junk"), Next("1.23.0-rc.1", "1.23.0-pre.9", "1.23.0"), Next("1.23.0", "1.23.0-rc.4", "1.22.9"), Next("1.9.9", "1.10.0"));
            t.Check("next version: the newest finished one, and the newest unfinished one behind it, never an older one", next == "1.22.8+1.23.0-pre.5 1.23.0-rc.1 1.23.0 none 1.10.0", next);
            var round = new NextGame.Round { Game = "1.23.0" };
            var answer = new NextGame.Answer { Mine = "1.22.7", At = DateTime.Now, Rounds = { round } };
            // (as the Mod DB answers: one it doesn't know at all gets the same number as one without a release)
            NextGame.Sort(JObject.Parse(@"{""data"":{""carryon"":{""fileName"":""c.zip"",""fileUrl"":""/x"",""recommendedUpgrade"":""2.0.0""},""ConfigLib"":{""errorCode"":4041}}}"), new[] { "carryon", "configlib", "gone" }, round);
            DoctorContext nx = Blank(doctor, sapi);
            Checks.NextGameCards(nx, answer, false, null, new List<ModEntry> { new ModEntry { Id = "carryon", Name = "Carry On", Version = "1" }, new ModEntry { Id = "configlib", Name = "Config lib", Version = "1" }, new ModEntry { Id = "gone", Name = "Mine", Version = "1" } });
            string nt = nx.R.PlainText(sapi.World);
            t.Check("next version: who has a release and who hasn't, and it is said what was sent", round.Ready["carryon"] == "2.0.0" && round.NotYet.SequenceEqual(new[] { "configlib", "gone" }) && nt.Contains("1 of your 3 mods") && nt.Contains("Carry On (2.0.0)") && !nt.Contains("small update") && NextGame.Small("1.22.7", "1.22.8") && nt.Contains("What is sent"), nt);
            t.Check("next version: nothing is asked by opening the page", doctor.Next.Last == null && !doctor.Next.Asking && doctor.BuildPage(ev, null, "en", Checks.TopicNext, "").PlainText(sapi.World).Contains("doctor:ask-moddb") && !doctor.Next.Asking);
            // (asked for real at the end: what came back is in the results as next-game.json)
            string asking = doctor.RunFix(Checks.FixAskNext, "", null, "en", ev);
            t.Check("next version: the button asks, on another thread", doctor.Next.Asking || doctor.Next.Last != null || doctor.Next.Error != null, asking);

            // ---- a mod taken out
            DoctorContext wx = Blank(doctor, sapi), wn = Blank(doctor, sapi);
            Checks.WithoutCards(wx, new Checks.Leaves { Mod = "a", Name = "Alpha", Blocks = 3, Items = 2, Creatures = 1, Alive = 4, WithContents = 7, Carried = 9, Dimensions = { (12, null) }, Saved = { new SaveEntry { Name = "a", Bytes = 2048 } }, NeedIt = { "Beta" } });
            Checks.WithoutCards(wn, new Checks.Leaves { Mod = "a", Name = "Alpha" });
            string all_ = wx.R.PlainText(sapi.World), nothing = wn.R.PlainText(sapi.World);
            t.Check("without a mod: each kind of loss has its line, what is lost for good first said as that, and a mod with nothing of its own says so", new[] { "would lose without Alpha", "3 blocks and 2 items", "7 of its chests", "lost for good", "4 of them are alive", "9 of its things", "Dimension 12", "1 entries", "Beta", "doctor:count-mod a" }.All(all_.Contains)
                && nothing.Contains("nothing of its own") && nothing.Split('\n').Count(l => l.Trim().Length > 0) == 1, all_ + " ## " + nothing);
            t.Check("without a mod: the page for one that isn't there, and for a real one", doctor.BuildPage(ev, null, "en", Checks.TopicWithout, "nosuchmod").PlainText(sapi.World).Length > 10 && doctor.BuildPage(ev, null, "en", Checks.TopicWithout, "doctorexample").PlainText(sapi.World).Contains("Without "));
        }

        static void FreezeTests(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder)
        {
            string Why(double seconds, double clean, double stood, double work, int looks, int saving, params (string mod, string method, int n)[] seen)
            {
                var f = new Freeze();
                FreezeWatch.Judge(f, seconds, clean, stood, work, looks, saving, seen.ToDictionary(s => (s.mod, s.method), s => s.n));
                return f.Why + (f.Mod != null ? ":" + f.Mod : "");
            }
            string why = string.Join(" ", Why(10, 8, 0, 9, 30, 0, ("a", "x", 30)), Why(10, 0, 9, 0, 3, 0), Why(10, 0, 0, 5, 30, 25), Why(10, 0, 0, 9, 30, 0, ("a", "x", 28)), Why(10, 0, 0, 9, 30, 0, ("a", "x", 15), ("b", "y", 15)), Why(10, 0, 0, 9, 30, 0, (null, "x", 30)), Why(10, 0, 0, 9, 2, 0, ("a", "x", 2)));
            t.Check("freezes: only what nearly every look speaks for is said", why == "memory program saving mod:a unknown unknown unknown", why);
            string Turn(params (long last, int every)[] clocks) { var list = clocks.Select((c, i) => c.every < 0 ? null : new Clock { LastUpdateMilliseconds = c.last, Millisecondinterval = c.every, Name = i.ToString() }).ToList(); return (FreezeWatch.TurnOf(list) as Clock)?.Name ?? "-"; }
            string turns = Turn((1000, 100), (900, 5000), (800, 100), (950, 10)) + Turn((1000, 100), (1000, 100)) + Turn((1000, 100), (0, -1), (500, 100)) + Turn((1000, 100), (990, 100)) + Turn();
            t.Check("freezes: whose turn it is, is the first clock that is due behind the last that was done", turns == "2-2--", turns);

            string Cards(bool full, List<Freeze> news, List<Freeze> older = null) { DoctorContext x = Blank(doctor, sapi); Checks.FreezeCards(x, full, news, older ?? new List<Freeze>()); return x.R.PlainText(sapi.World).Trim(); }
            Freeze F(string w, string mod = null) => new Freeze { When = "2026-12-30 10:00:00", Seconds = 8, Why = w, Mod = mod, Method = mod == null ? null : "A.B" };
            var dull = new List<Freeze> { F("unknown"), F("saving"), F("program"), F("mod", API.DoctorApi.ModId) };
            t.Check("freezes: on the check-up only one there is something to do about; the performance page has them all", Cards(false, dull) == "" && Cards(false, new List<Freeze>(), dull) == "" && Cards(false, new List<Freeze> { F("mod", "doctorexample") }).Contains("held the server up")
                && Cards(false, new List<Freeze> { F("memory") }).Contains("memory ran short") && Cards(true, dull).Contains("the world was being saved") && Cards(true, dull).Contains("vintagedoctor".Length > 0 ? "A.B" : ""), Cards(false, dull));

            // ---- one that was going on when the program ended, seen by the next start and not by the one after
            string own = Path.Combine(folder, "freeze"); Directory.CreateDirectory(own);
            File.WriteAllText(Path.Combine(own, "freezes.json"), Newtonsoft.Json.JsonConvert.SerializeObject(new List<Freeze> { F("saving"), new Freeze { When = "x", Seconds = 60, Going = true } }));
            var second = new FreezeWatch(sapi, own, doctor.Snapshot);
            bool told = second.News().Count == 1 && second.News()[0].Never && second.Older().Count == 1 && Cards(false, second.News()).Contains("never came back");
            second.Start();
            second.Stop();
            var third = new FreezeWatch(sapi, own, doctor.Snapshot);
            t.Check("freezes: one the server never came back from is news once", told && third.News().Count == 0 && third.Older().Count == 2 && third.Older()[1].Never, told + " " + third.News().Count);
        }

        /// <summary>Called with a config file of the real server that was just moved aside by its fix.</summary>
        static void UndoTests(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string name, string path, Evidence ev)
        {
            string Press(int nr, string more = "") => doctor.RunFix(Checks.FixUndo, nr + more, null, "en", ev);
            string Page() => doctor.BuildPage(ev, null, "en", Checks.TopicUndo, "").PlainText(sapi.World);
            bool No(string said) => said.StartsWith(DoctorReport.WarnMark);
            Undo.Change c = Undo.List(doctor).LastOrDefault();
            string page = Page();
            t.Check("undo: what a fix moved is listed with a button", c?.Kind == "file" && c.Name == name && page.Contains(name) && page.Contains("doctor:undo " + c.Nr), page);

            // Something newer stands there: asked first, never written over
            File.WriteAllText(path, "{ \"newer\": true }");
            string unasked = Press(c.Nr, " yes"), asked = Press(c.Nr);
            bool untouched = File.ReadAllText(path).Contains("newer");
            bool sure = Page().Contains("doctor:undo " + c.Nr + " yes");
            t.Check("undo: with something newer there it asks, whatever the button says, and touches nothing", No(unasked) && No(asked) && asked.Contains("Something newer") && untouched && sure, unasked + " / " + asked);
            string done = Press(c.Nr, " yes");
            bool aside = Directory.GetFiles(Path.Combine(doctor.DataFolder, "backups"), "*", SearchOption.AllDirectories).Any(f => Path.GetFileName(f).StartsWith("doctor-selftest-broken") && File.ReadAllText(f).Contains("newer"));
            t.Check("undo: once it was said twice the old file is back, the newer one is in the backups, and so is the old one still", !No(done) && File.ReadAllText(path) == "{ \"half\": " && aside && File.Exists(c.Kept), done);
            t.Check("undo: a second time does nothing", !No(Press(c.Nr)) && File.ReadAllText(path) == "{ \"half\": " && Page().Contains("Changed back on"));
            File.Delete(path);

            // A folder, a file replaced by a mended one (which is not something newer), and an old one that is gone
            string temp = Path.Combine(doctor.DataFolder, "selftest", "undo"), was = Path.Combine(temp, "Mods", "a.zip"), dir = Path.Combine(temp, "Mods", "folder");
            Directory.CreateDirectory(Path.Combine(dir, "in")); File.WriteAllText(Path.Combine(dir, "in", "x.txt"), "x"); File.WriteAllText(was, "old");
            string keptFile = FolderScan.MoveAside(was, Path.Combine(temp, "kept")), keptDir = FolderScan.MoveAside(dir, Path.Combine(temp, "kept"));
            File.WriteAllText(was, "mended");
            Undo.Moved(doctor, was, keptFile, was); int a = Undo.List(doctor).Last().Nr;
            Undo.Moved(doctor, dir, keptDir); int b = Undo.List(doctor).Last().Nr;
            Undo.Moved(doctor, was, keptFile + "-gone"); int g = Undo.List(doctor).Last().Nr;
            string sa = Press(a), sb = Press(b), sg = Press(g);
            t.Check("undo: a mended file makes way without asking, a folder comes back whole, and one whose old file is gone changes nothing", !No(sa) && File.ReadAllText(was) == "old" && !No(sb) && File.Exists(Path.Combine(dir, "in", "x.txt")) && No(sg) && File.ReadAllText(was) == "old", sa + " / " + sb + " / " + sg);
            t.Check("undo: made-up numbers do nothing", No(Press(99999)) && No(doctor.RunFix(Checks.FixUndo, "../x", null, "en", ev)));
        }
    }
}
