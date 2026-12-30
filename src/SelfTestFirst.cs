using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>The self-test's part for the first sentence, copies of the world, places, blocks left behind and recipes never reached (1.22.0).</summary>
    public static partial class SelfTest
    {
        static readonly string[] NewCards = { "copy of this world", "stands together", "holds the server up", "can never be made: another", "such blocks of", "Where do they stand" };

        static void FirstThingsTests(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder)
        {
            // ---- the sentence, from made-up cards
            string First_(bool whole, params string[] lines)
            {
                DoctorContext x = Blank(doctor, sapi);
                var page = new List<DoctorLine>();
                foreach (string l in lines)
                    page.Add(l.StartsWith("== ") ? new DoctorLine { Style = DoctorLineStyle.Heading, Text = l.Substring(3) } : l.StartsWith("  ") ? new DoctorLine { Style = DoctorLineStyle.Text, Indent = 1, Text = l.Trim() } : new DoctorLine { Style = DoctorLineStyle.Check, Text = l });
                return Pages.FirstThing(x, page, whole).Text;
            }
            string red = DoctorReport.ProblemMark + " ", yellow = DoctorReport.WarnMark + " ", ok = DoctorReport.OkMark + " ", note = DoctorReport.InfoMark + " ", advice = "  " + DoctorReport.AdviceMark + " ";
            string fix = "  {{fix|s:doctor:move-file|x|Move it}}", look = "  {{fix|s:doctor:profile|20|Measure}}";
            string fine = First_(true, "== The game", ok + "Good.", note + "By the way."), half = First_(false, "== The game", ok + "Good."), empty = First_(true);
            string worst = First_(true, "== The game", yellow + "Meh.", fix, "== Alpha 1", red + "Broken one.", look, "== Beta 2", red + "Broken two.", advice + "Take it out.");
            string only = First_(true, "== Alpha 1", red + "Broken one.", look), could = First_(true, "== The game", yellow + "Meh.", advice + "Think.", "== Beta 2", yellow + "Fixable.", fix), see = First_(true, "== The game", yellow + "Meh.", yellow + "Meh.", yellow + "Hm.");
            t.Check("first sentence: fine only without a red or yellow card, and never for more than was looked at", fine.StartsWith("All is well") && empty.StartsWith("All is well") && half.Contains("your own game") && !half.Contains("All is well")
                && new[] { worst, only, could, see }.All(s => !s.Contains("All is well")), string.Join(" / ", fine, half, worst, only, could, see));
            t.Check("first sentence: a red card before a yellow one, and among red ones the first that can be dealt with; a button that only measures doesn't count", worst == "Do this first: Broken two. How is on its card, under Beta 2." && only == "The worst just now: Broken one. Its card is under Alpha 1.",
                worst + " / " + only);
            t.Check("first sentence: with nothing broken, what a button mends comes before advice, and it says that nothing is broken", could == "Nothing is broken. Most worth doing: Fixable. Its card is under Beta 2." && see.StartsWith("Nothing is broken. 2 thing(s)"), could + " / " + see);

            // ---- on this server, which is well
            DoctorReport part = doctor.BuildPage(doctor.EvidenceNow(false), null, "en", Pages.Overview, "");
            DoctorReport page_ = doctor.CheckUp(part, doctor.EvidenceNow(false), null, "en");
            string[] starts = { "All is well", "Nothing is broken", "Do this first", "The worst just now" };
            int sentences = page_.Lines.Count(l => l.Style != DoctorLineStyle.Check && l.Indent == 0 && starts.Any(s => (l.Text ?? "").StartsWith(s, StringComparison.Ordinal)));
            string top = page_.Lines[0].Text;
            t.Check("first sentence: it is the check-up's first line, once, and agrees with the colours below it", sentences == 1 && starts.Any(s => top.StartsWith(s, StringComparison.Ordinal)) && top.StartsWith("All is well") == (page_.Problems + page_.Warnings == 0)
                && (top.StartsWith("Do this first") || top.StartsWith("The worst")) == (page_.Problems > 0), sentences + "x: " + top + " (" + page_.Problems + " red, " + page_.Warnings + " yellow)");
            var grown = part.Lines.Where(l => NewCards.Any(n => (l.Text ?? "").Contains(n))).Select(l => l.Text).ToList();
            t.Check("the healthy server's check-up has nothing of 1.22.0's but the first sentence", grown.Count == 0 && !page_.PlainText(sapi.World).Contains("sec-"), string.Join(" / ", grown));

            BackupTests(t, doctor, sapi);
            PlacesTests(t, doctor, sapi);

            // ---- recipes: on this server's own list of thousands
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var hidden = RecipeOrder.Find(sapi.World.GridRecipes.ToList(), sapi.World.FastSearchRecipesByIngredient.Select(kv => (kv.Key, (IList<IRecipeBase>)kv.Value)).ToList());
            long ms = watch.ElapsedMilliseconds;
            File.WriteAllLines(Path.Combine(folder, "recipes-never-reached.txt"), hidden.Select(h => h.Never.Name + " (" + h.Never.Output.Code + ") <- " + h.Instead.Name + " (" + h.Instead.Output.Code + ")"));
            t.Check("recipes never reached: the whole list is gone through in little time, and nothing of it fails", RecipeOrder.Error == null && sapi.World.GridRecipes.Count > 1000 && ms < 15000, sapi.World.GridRecipes.Count + " recipes in " + ms + " ms, " + hidden.Count + " never reached (the game's own among them) " + RecipeOrder.Error);
            // Every one of them is asked again the slow way: is there really another recipe that takes all of it?
            var doubtful = hidden.Where(h => ReferenceEquals(h.Never, h.Instead) || h.Never.Output.Code.Equals(h.Instead.Output.Code) || h.Never.ResolvedIngredients.Where((ing, i) => ing != null && h.Instead.ResolvedIngredients[i]?.SatisfiesAsIngredient(ing.ResolvedItemStack) != true).Any()).ToList();
            t.Check("recipes never reached: the one that is made instead does take everything the other asks for", doubtful.Count == 0, string.Join(", ", doubtful.Take(5).Select(h => h.Never.Name + " <- " + h.Instead.Name)));
        }

        static void BackupTests(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi)
        {
            string temp = Path.Combine(Path.GetTempPath(), "doctor-copies-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                Type with = SavedLand.ConnectionType(sapi);
                string good = Path.Combine(temp, "my world-2026-12-01_10-00-00.vcdbs"), save = Path.Combine(temp, "elsewhere", "my world.vcdbs");
                using (DbConnection made = NewStore(sapi, good))
                    foreach (string what in new[] { "PRAGMA journal_mode=DELETE", "CREATE TABLE gamedata (savegameid integer PRIMARY KEY, data BLOB)", "CREATE TABLE chunk (position integer PRIMARY KEY, data BLOB)", "CREATE TABLE mapchunk (position integer PRIMARY KEY, data BLOB)",
                        "INSERT INTO gamedata VALUES (1, zeroblob(100))", "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i+1 FROM n WHERE i<400) INSERT INTO chunk SELECT i, randomblob(900) FROM n" })
                    { using DbCommand c = made.CreateCommand(); c.CommandText = what; c.ExecuteNonQuery(); }
                byte[] whole = File.ReadAllBytes(good);
                string Wrong(string name, byte[] bytes, bool all = true) { string f = Path.Combine(temp, name); File.WriteAllBytes(f, bytes); var w = BackupLook.WhatIsWrong(f, with, all); File.Delete(f); return w == null ? "good" : w.Value.key; }
                byte[] torn = (byte[])whole.Clone();
                // (the inside of a page of the tree that lists the pieces)
                for (int i = whole.Length / 2; i < whole.Length / 2 + 9000; i++) torn[i] = 0xA5;
                byte[] header = (byte[])whole.Clone();
                for (int i = 0; i < 16; i++) header[i] = 0;
                string all = string.Join(" ", Wrong("a", whole), Wrong("b", new byte[0]), Wrong("c", whole.Take(whole.Length / 2).ToArray()), Wrong("d", header), Wrong("e", torn), Wrong("f", new byte[50]));
                t.Check("copies of the world: a whole one is good; an empty, cut off, foreign or damaged one is told for what it is", all == "good backup-empty backup-cutoff backup-notaworld backup-damaged backup-notaworld", all);
                string none = Path.Combine(temp, "x");
                using (DbConnection made = NewStore(sapi, none)) { using DbCommand c = made.CreateCommand(); c.CommandText = "CREATE TABLE gamedata (a integer)"; c.ExecuteNonQuery(); }
                t.Check("copies of the world: one that lacks a table every world has", BackupLook.WhatIsWrong(none, with, true)?.key == "backup-nopart", BackupLook.WhatIsWrong(none, with, true)?.key);
                File.Delete(none);

                DateTime now = DateTime.UtcNow;
                File.SetLastWriteTimeUtc(good, now.AddDays(-1));
                foreach (var (name, age) in new[] { ("my world 2-2026-12-02_10-00-00.vcdbs", 0.1), ("my world-bkp-2026-11-30_10-00-00.vcdbs", 2.0), ("my world-2026-11-29_10-00-00.vcdbs", 3.1), ("my world-2026-11-28_10-00-00.vcdbs", 4.0), ("my worldly.vcdbs", 0.2) })
                { string f = Path.Combine(temp, name); File.Copy(good, f); File.SetLastWriteTimeUtc(f, now.AddDays(-age)); }
                string being = Path.Combine(temp, "my world-2026-12-02_12-00-00.vcdbs");
                File.WriteAllBytes(being, new byte[10]);
                string before = string.Join(" ", Directory.GetFiles(temp).OrderBy(f => f, StringComparer.Ordinal));
                BackupLook.Result r = BackupLook.Look(save, new[] { temp, Path.Combine(temp, "nothere") }, with, false, now, TimeSpan.FromDays(3));
                string after = string.Join(" ", Directory.GetFiles(temp).OrderBy(f => f, StringComparer.Ordinal));
                t.Check("copies of the world: the newest of this world's is looked at, not another world's nor one that is still being made, and nothing is left beside it", r.State == BackupLook.State.Whole && r.Name == Path.GetFileName(good) && r.Copies == 4 && before == after && !r.Late
                    && r.Every is { } every && every.TotalHours is > 22 and < 28, r.State + " " + r.Name + " " + r.Copies + " " + r.Every + " " + r.Wrong?.key + (before == after ? "" : " " + after));
                File.Delete(being);
                List<DateTime> Days(params double[] ago) => ago.Select(d => now.AddDays(-d)).ToList();
                TimeSpan day = TimeSpan.FromDays(1);
                string habits = string.Join(" ", BackupLook.Habit(Days(9, 10, 11)) == null, BackupLook.Habit(Days(9, 10, 11, 12)) == day, BackupLook.Habit(Days(1, 9, 9.5, 40, 41, 90)) == null,
                    BackupLook.IsLate(day * 5, day, day * 3), BackupLook.IsLate(day * 5, day, day), BackupLook.IsLate(day * 3, day, day * 3), BackupLook.IsLate(day * 50, null, day * 30));
                t.Check("copies of the world: overdue is one that comes regularly, and only when this server ran long enough to have made one", habits == "True True True True False False False", habits);

                string Card(bool full, BackupLook.Result b) { DoctorContext x = Blank(doctor, sapi); Checks.BackupCard(x, full, b, false); return x.R.PlainText(sapi.World); }
                var broken = new BackupLook.Result { State = BackupLook.State.Broken, Name = "w-1.vcdbs", Made = DateTime.Now.AddDays(-1), Wrong = ("backup-cutoff", new object[] { "1 MB", "3 MB" }) };
                var late = new BackupLook.Result { State = BackupLook.State.Whole, Name = "w-1.vcdbs", Made = DateTime.Now.AddDays(-9), Copies = 7, Every = day, Late = true };
                string quiet = Card(false, r) + Card(false, new BackupLook.Result()) + Card(false, new BackupLook.Result { State = BackupLook.State.None });
                t.Check("copies of the world: on the check-up only a broken or an overdue one, each with a button that makes a new one", quiet == "" && Card(false, broken).Contains(DoctorReport.WarnMark + " The newest copy of this world can't be used: w-1.vcdbs") && Card(false, broken).Contains("1 MB are there")
                    && Card(false, late).Contains("is 9 days old; until then one was made about every 24 hours") && Card(false, late).Contains("doctor:make-backup") && Card(true, r).Contains("is whole (24 hours old)") && Card(true, new BackupLook.Result { State = BackupLook.State.None }).Contains("can't be seen from here"),
                    quiet + " // " + Card(false, late).Replace("\n", " / ") + " // " + Card(true, r).Replace("\n", " / "));
            }
            finally { try { Directory.Delete(temp, true); } catch { } }
        }

        static void PlacesTests(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi)
        {
            var places = new[] { (0, 0, 0, 0), (16000, 5, 15999, 0), (100, 7, 31, 57), (15000, 1, 15001, 1023) };
            var wrong = places.Where(p => { BlockPos c = LeftBlocks.CornerOf(sapi, sapi.WorldManager.ChunkIndex3D(p.Item1, p.Item2 + p.Item4 * GlobalConstants.DimensionSizeInChunks, p.Item3)); return c.X != p.Item1 * 32 || c.Y != p.Item2 * 32 || c.Z != p.Item3 * 32 || c.dimension != p.Item4; }).ToList();
            t.Check("places: where a piece of land lies is read off its number", wrong.Count == 0, string.Join(" ", wrong));

            // ---- where much stands together
            var all = Enumerable.Range(0, 40).Select(i => new Checks.Crowd { X = i * 32, Z = 0, Y = 70, Machines = 5, Creatures = 2, Lights = 10 }).ToList();
            var farm = new Checks.Crowd { X = 5000, Z = 0, Y = 71, Machines = 12, Creatures = 90, Most = "game:chicken", MostCount = 88 };
            var hall = new Checks.Crowd { Dimension = 41, X = 6000, Z = 0, Y = 72, Machines = 400, Creatures = 1 };
            string Crowds(List<Checks.Crowd> list) { DoctorContext x = Blank(doctor, sapi); Checks.CrowdCards(x, list); return x.R.PlainText(sapi.World); }
            string calm = Crowds(all), busy = Crowds(all.Concat(new[] { farm, hall }).ToList());
            t.Check("places: only what stands out by far is listed, with where it is and what there is most of", Checks.StandOut(all).Count == 0 && calm.Contains("No place has far more") && Checks.StandOut(all.Concat(new[] { farm, hall }).ToList()).SequenceEqual(new[] { hall, farm })
                && busy.Contains("90 creatures") && busy.Contains("(most of all game:chicken: 88)") && busy.Contains("400 machines") && busy.Contains(DoctorReport.InfoMark) && !busy.Contains(DoctorReport.WarnMark), busy.Replace("\n", " / "));

            // ---- what holds the server up, from made-up times
            long second = System.Diagnostics.Stopwatch.Frequency;
            string Heavy(double msATick, double work)
            {
                var spot = new PlaceWatch.Cost { Y = 64 };
                spot.Ticks[PlaceWatch.Machines] = (long)(msATick * second / 10);   // over a hundred ticks
                var w = new PlaceWatch();
                typeof(PlaceWatch).GetProperty("Spots").SetValue(w, new Dictionary<(int, int, int), PlaceWatch.Cost> { [(0, 10, 10)] = spot, [(0, 11, 10)] = new PlaceWatch.Cost() });
                typeof(PlaceWatch).GetProperty("Clocks").SetValue(w, 12);
                DoctorContext x = Blank(doctor, sapi);
                Checks.HeavyPlaces(x, 100, work, w);
                return x.R.PlainText(sapi.World);
            }
            t.Check("places: one that takes much of every tick is a warning with where and how much; little time, or a small part of much, is none", Heavy(10, 20).Contains(DoctorReport.WarnMark + " The place round ") && Heavy(10, 20).Contains("10.0 ms of every tick (50%)") && Heavy(10, 20).Contains("machines 10.0 ms")
                && Heavy(3, 6) == "" && Heavy(5, 60) == "", Heavy(10, 20).Replace("\n", " / "));

            // ---- blocks whose mod is gone, from a made-up count
            DoctorContext y = Blank(doctor, sapi);
            Block stone = sapi.World.GetBlock(new AssetLocation("game:rock-granite"));
            Checks.LeftBlockCards(y, new List<LeftBlocks.Kind> { new LeftBlocks.Kind { Block = stone, Count = 12, Nearest = sapi.World.DefaultSpawnPosition.AsBlockPos.AddCopy(3, 0, -4) } }, 900, DateTime.Now);
            Checks.LeftBlockCards(y, new List<LeftBlocks.Kind>(), 900, DateTime.Now);
            string left = y.R.PlainText(sapi.World);
            t.Check("blocks left behind: how many of each and where the nearest is", left.Contains("12 such blocks of 1 kinds stand in the 900 pieces") && left.Contains("rock-granite: 12, the nearest at 3, ") && left.Contains("None of those blocks"), left.Replace("\n", " / "));
        }

        /// <summary>The same on the sick server: a broken copy of its world, blocks of a mod that is gone, the busy place, and two recipes in each other's way.</summary>
        static void SickFirstThings(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder, Action then)
        {
            bool over = false;
            void Over() { if (over) return; over = true; then(); }
            void Step(string name, Action body)
            {
                try { body(); }
                catch (Exception e) { t.Check(name, false, "threw " + e.GetType().Name + ": " + e.Message + " @ " + (e.StackTrace ?? "").Split('\n').FirstOrDefault()?.Trim()); Over(); }
            }
            void When(string name, System.Func<bool> isSo, int seconds, Action next)
            {
                long until = Environment.TickCount64 + seconds * 1000L, id = 0;
                id = sapi.Event.RegisterGameTickListener(_ =>
                {
                    if (!isSo() && Environment.TickCount64 < until) return;
                    sapi.Event.UnregisterGameTickListener(id);
                    if (!isSo()) { t.Check(name, false, "it didn't happen within " + seconds + " seconds"); Over(); return; }
                    Step(name, next);
                }, 200);
            }
            string Page(string topic, string arg = "") { DoctorReport r = doctor.BuildPage(doctor.EvidenceNow(false), null, "en", topic, arg); return (topic == Pages.Overview ? doctor.CheckUp(r, doctor.EvidenceNow(false), null, "en") : r).PlainText(sapi.World); }

            Step("sick places: what holds the server up", () =>
            {
                string perf = Page(Checks.TopicPerf);
                File.WriteAllText(Path.Combine(folder, "sick-perf-heavy.txt"), perf);
                string at = (int)Math.Floor(1008 - sapi.World.DefaultSpawnPosition.X) + ", 100, " + (int)Math.Floor(1008 - sapi.World.DefaultSpawnPosition.Z);
                t.Check("sick places: the measured run names the place that holds the server up, in its dimension, and says it once", perf.Contains(DoctorReport.WarnMark + " The place round " + at) && perf.Contains("700") && !perf.Contains("costs the server the most"), at + ": " + First(perf, "The place round"));

                string clashes = Page(Checks.TopicClashes), checkup = Page(Pages.Overview);
                File.WriteAllText(Path.Combine(folder, "sick-clashes-hidden.txt"), clashes);
                var pair = RecipeOrder.Of(sapi).Where(h => h.Never.Name?.Domain is "doctorsick" or "doctorleaky" && h.Never.Name.Path.Contains("hidden")).ToList();
                t.Check("sick recipes: of two mods' recipes for the same things, one for any and one for a particular one, the one that is never reached is found", pair.Count == 1 && pair[0].Never.Name.Path.Contains("hidden-one") && pair[0].Instead.Name.Path.Contains("hidden-any")
                    && pair[0].Never.Name.Domain != pair[0].Instead.Name.Domain && clashes.Contains("1 recipe(s) can never be made") && checkup.Contains("can never be made: another"), string.Join(", ", pair.Select(h => h.Never.Name + " <- " + h.Instead.Name)) + "; " + First(clashes, "never be made"));
                string craft = Page(Checks.TopicCraft, "game:" + (pair.FirstOrDefault()?.Never.Output.Code.Path ?? "stick"));
                t.Check("sick recipes: the page about that thing says what the grid makes instead", craft.Contains("the grid makes something else") && craft.Contains(" instead ("), First(craft, "instead ("));

                // A copy of this world that was cut off
                string save = doctor.SavedLand.SaveFile, name = Path.GetFileNameWithoutExtension(save) + "-2026-12-01_10-00-00.vcdbs", file = Path.Combine(GamePaths.Backups, name);
                Directory.CreateDirectory(GamePaths.Backups);
                byte[] bytes = new byte[60000];
                using (var from = new FileStream(save, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) from.Read(bytes, 0, bytes.Length);
                // (as the game leaves a finished copy: its first lines say how long it is)
                for (int i = 0; i < 4; i++) bytes[92 + i] = bytes[24 + i];
                File.WriteAllBytes(file, bytes);
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-3));
                doctor.Backups.Start(false);
                When("sick copies: looking at one", () => !doctor.Backups.Looking && doctor.Backups.Last.State != BackupLook.State.NotLooked, 30, () =>
                {
                    string now = Page(Pages.Overview);
                    File.WriteAllText(Path.Combine(folder, "sick-checkup-backup.txt"), now);
                    t.Check("sick copies: a cut-off copy of the world is on the check-up, with a button that makes a new one", now.Contains("The newest copy of this world can't be used: " + name) && now.Contains("It was cut off") && now.Contains("doctor:make-backup"), doctor.Backups.Last.State + " " + doctor.Backups.Last.Wrong?.key);
                    t.Check("sick first sentence: the first line says what to do first, and it is one of the red cards", now.StartsWith("Do this first: ") && now.Split('\n').Any(l => l.StartsWith(DoctorReport.ProblemMark) && l.Contains(now.Split('\n')[0].Substring(15).Split(new[] { ". How is on" }, StringSplitOptions.None)[0])),
                        now.Split('\n')[0]);
                    File.Delete(file);
                    string said = null;
                    doctor.RunFixThen(Checks.FixMakeBackup, "", null, "en", doctor.EvidenceNow(false), null, o => said = o);
                    var threads = TickListeners.Get(sapi.World, "chunkThread");
                    // (a small world's is made in less time than there is between two looks)
                    When("sick copies: making one", () => BackupLook.CopiesOf(save, new[] { GamePaths.Backups }).Count > 0 && !(bool)TickListeners.Get(threads, "BackupInProgress"), 60, () =>
                    {
                        BackupLook.Result made = BackupLook.Look(save, new[] { GamePaths.Backups }, SavedLand.ConnectionType(sapi), true, DateTime.UtcNow.AddMinutes(5), TimeSpan.Zero);
                        t.Check("sick copies: the button has the game make one, which is found and whole", said?.Contains("/genbackup") == true && made.State == BackupLook.State.Whole && made.Bytes > 100000, said + "; " + made.State + " " + made.Name + " " + made.Wrong?.key + " " + string.Join(" ", made.Wrong?.with ?? new object[0]));
                        Blocks();
                    });
                });
            });

            void Blocks()
            {
                // As after a mod is taken out: the game marks what it doesn't know any more
                Block gone = sapi.World.GetBlock(new AssetLocation("doctorsick:wrongdrop"));
                BlockPos at = sapi.World.DefaultSpawnPosition.AsBlockPos.AddCopy(3, 20, 3);
                IBlockAccessor ba = sapi.World.BlockAccessor;
                for (int i = 0; i < 5; i++) ba.SetBlock(gone.Id, at.AddCopy(i, i % 2, 0));
                gone.IsMissing = true;
                doctor.LeftBlocks.Start(at.AddCopy(-2, 0, 0), null);
                When("sick blocks left behind: counting", () => !doctor.LeftBlocks.Running && doctor.LeftBlocks.Found != null, 60, () =>
                {
                    LeftBlocks.Kind k = doctor.LeftBlocks.Found.FirstOrDefault(f => f.Block == gone);
                    string world = Page(Checks.TopicWorld);
                    gone.IsMissing = false;
                    t.Check("sick blocks left behind: all five are counted, with the nearest, and the world's page shows them", k != null && k.Count == 5 && k.Nearest.Equals(at) && world.Contains("doctorsick:wrongdrop: 5, the nearest at"), k?.Count + " at " + k?.Nearest + " of " + doctor.LeftBlocks.Pieces + " pieces; " + First(world, "the nearest at"));
                    string said = doctor.RunFix(Checks.FixCountMod, "doctorsick", null, "en", doctor.EvidenceNow(false));
                    When("sick without a mod: counting its blocks", () => !doctor.ModBlocks.Running && doctor.ModBlocks.Found != null, 60, () =>
                    {
                        string without = Page(Checks.TopicWithout, "doctorsick");
                        File.WriteAllText(Path.Combine(folder, "sick-without.txt"), without);
                        for (int i = 0; i < 5; i++) ba.SetBlock(0, at.AddCopy(i, i % 2, 0));
                        t.Check("sick without a mod: its page says how many of its blocks stand where, and its button is on the mod's own page", without.Contains("What this world would lose without Doctor Sick") && without.Contains("doctorsick:wrongdrop: 5, the nearest at")
                            && Page(Checks.TopicMod, "doctorsick").Contains("What would be lost without"), said + " / " + First(without, "stand in"));
                        Over();
                    });
                });
            }
        }
    }
}
