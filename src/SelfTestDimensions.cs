using System;
using System.Collections;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>The self-test's part for dimensions looked after, and for drops and trades that aren't there (1.21.0).</summary>
    public static partial class SelfTest
    {
        static DoctorContext Blank(VintageDoctorSystem doctor, ICoreServerAPI sapi, bool all = true) =>
            new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Topic = Checks.TopicWorld, Ev = doctor.EvidenceNow(false), ListAll = all };

        static void DimensionCareTests(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder)
        {
            // ---- numbers, from made-up claims
            string Numbers(string onlyMod, Dictionary<int, DimensionUse.Loaded> use, params (int dim, string mod)[] claims)
            {
                DoctorContext x = Blank(doctor, sapi);
                Checks.DimensionCards(x, false, onlyMod, claims.Select(c => new DimensionClaim { Dimension = c.dim, ModId = c.mod }).ToList(), use ?? new Dictionary<int, DimensionUse.Loaded>());
                return x.R.PlainText(sapi.World);
            }
            string over = Numbers(null, null, (1024, "alpha"), (1500, "beta"), (476, "gamma"), (4096 + 2, "delta"), (2030, "zeta"), (-1, "eta"));
            t.Check("dimension numbers: one a world has no room for is a problem, with the mod, the number and whose land it lands on", over.Contains(DoctorReport.ProblemMark + " alpha uses the dimension number 1024, which a world has no room for")
                && over.Contains("Its land would be written over the normal world's.") && over.Contains(DoctorReport.ProblemMark + " beta uses the dimension number 1500") && over.Contains("Its land would be written over dimension 476's, which gamma uses.")
                && over.Contains("over dimension 2's, which the game uses itself") && over.Contains("kept as dimension 1006's, which nobody has said is theirs") && over.Contains("eta uses the dimension number -1") && over.Contains("Nothing is loaded there now.")
                && !over.Contains("no number used twice"), over.Replace("\n", " / "));
            string right = Numbers(null, null, (10, "alpha"), (255, "beta"), (0, "gamma"));
            t.Check("dimension numbers: ordinary ones, and a mod that has given up its number, aren't spoken of", !right.Contains("room for") && !right.Contains("high number") && !right.Contains("want for itself"), right.Replace("\n", " / "));
            string notes = Numbers(null, null, (4, "alpha"), (256, "beta"), (1023, "gamma"));
            t.Check("dimension numbers: 3 to 9 and those above 255 are notes, not faults", notes.Contains(DoctorReport.InfoMark + " alpha uses a dimension number the game may want for itself: 4") && notes.Contains(DoctorReport.InfoMark + " beta keeps a dimension under a high number: 256")
                && notes.Contains("up to half a block") && notes.Contains("up to a whole block") && !notes.Contains(DoctorReport.ProblemMark) && !notes.Contains(DoctorReport.WarnMark) && notes.Contains("no number used twice"), notes.Replace("\n", " / "));
            string loaded = Numbers(null, new Dictionary<int, DimensionUse.Loaded> { [1030] = new DimensionUse.Loaded { Chunks = 8 } });
            string own = Numbers("beta", null, (1500, "beta"), (1024, "alpha"));
            t.Check("dimension numbers: land loaded under one that nobody claims is a problem too, and a mod's own page has only its own", loaded.Contains(DoctorReport.ProblemMark + " Something is loaded in dimension 1030") && loaded.Contains("Loaded there now: 8 chunk(s)")
                && !loaded.Contains("Dimension 1030 is in use") && own.Contains("1500") && !own.Contains("1024, which"), loaded.Replace("\n", " / ") + " // " + own.Replace("\n", " / "));

            // ---- where a piece is, both ways, against the game's own reckoning
            Type place = null;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()) place ??= a.GetType("Vintagestory.Common.Database.ChunkPos", false);
            var spots = new[] { (0, 0, 0, 0), (16000, 5, 15999, 0), (16000, 5, 15999, 57), (31, 7, 4194303, 1023), (4194303, 255, 1, 32), (5, 1, 5, 476) };
            var wrong = spots.Where(s =>
            {
                long p = SavedLand.PositionOf(s.Item1, s.Item2, s.Item3, s.Item4);
                object game = Activator.CreateInstance(place, s.Item1, s.Item2, s.Item3, s.Item4);
                return SavedLand.DimensionOf(p) != s.Item4 || (long)(ulong)place.GetMethod("ToChunkIndex", Type.EmptyTypes).Invoke(game, null) != p;
            }).ToList();
            t.Check("saved land: a piece's number in the save is read as the game makes it", place != null && wrong.Count == 0, string.Join(" ", wrong));

            // ---- counting, in a small store of the test's own
            string temp = Path.Combine(Path.GetTempPath(), "doctor-land-" + Guid.NewGuid().ToString("N") + ".db");
            try
            {
                using (DbConnection store = NewStore(sapi, temp))
                {
                    void Do(string what) { using DbCommand c = store.CreateCommand(); c.CommandText = what; c.ExecuteNonQuery(); }
                    Do("CREATE TABLE chunk (position integer PRIMARY KEY, data BLOB)");
                    var rows = new List<string>();
                    for (int i = 0; i < 250; i++) rows.Add("(" + SavedLand.PositionOf(i, i % 8, 7, i < 100 ? 0 : i < 240 ? 57 : 1023) + ", zeroblob(" + (i < 100 ? 10 : 100) + "))");
                    Do("INSERT INTO chunk VALUES " + string.Join(",", rows));
                    var places = new List<long>();
                    int rounds = 0;
                    var found = SavedLand.Count(store, _ => { rounds++; return true; }, 40, places, 57);
                    bool stopped = false;
                    try { SavedLand.Count(store, _ => false, 40); } catch (OperationCanceledException) { stopped = true; }
                    t.Check("saved land: pieces and bytes are counted by dimension, a few at a time, and it can be stopped", found.Count == 3 && found[0].Pieces == 100 && found[0].Bytes == 1000 && found[57].Pieces == 140 && found[57].Bytes == 14000 && found[1023].Pieces == 10
                        && places.Count == 140 && places.All(p => SavedLand.DimensionOf(p) == 57) && rounds == 6 && stopped, string.Join(", ", found.Select(kv => kv.Key + ": " + kv.Value.Pieces + "/" + kv.Value.Bytes)) + "; " + rounds + " rounds, " + places.Count + " places");
                }
            }
            finally { try { File.Delete(temp); } catch { } }

            // ---- the cards about land nobody claims, from made-up counts
            var none = new List<DimensionClaim>();
            var mine = new List<DimensionClaim> { new DimensionClaim { Dimension = 41, ModId = "alpha" }, new DimensionClaim { Dimension = 1024 + 43, ModId = "beta" } };
            var counted = new Dictionary<int, SavedLand.Amount>
            {
                [0] = new SavedLand.Amount { Pieces = 1000, Bytes = 90 * 1024 * 1024 }, [2] = new SavedLand.Amount { Pieces = 5, Bytes = 1024 }, [41] = new SavedLand.Amount { Pieces = 20, Bytes = 1024 * 1024 },
                [42] = new SavedLand.Amount { Pieces = 80, Bytes = 10 * 1024 * 1024 }, [43] = new SavedLand.Amount { Pieces = 3, Bytes = 1024 }
            };
            var quiet = new List<string>();
            var land = new SavedLand(sapi, () => mine, () => quiet);
            string Left(bool full, List<DimensionClaim> claims, Dictionary<int, SavedLand.Amount> c) { DoctorContext x = Blank(doctor, sapi); Checks.LeftoverCards(x, full, land, c, claims); return x.R.PlainText(sapi.World); }
            string left = Left(true, mine, counted), clean = Left(true, mine, counted.Where(kv => kv.Key != 42).ToDictionary(kv => kv.Key, kv => kv.Value)), before = Left(true, none, null);
            t.Check("leftover land: only what no loaded mod claims, with how much, a warning that a mod may only be switched off, and a button", left.Contains(DoctorReport.InfoMark + " Dimension 42 has 80 pieces of land in the world's save (10 MB")
                && left.Contains("only switched off for now counts as gone here too") && left.Contains("doctor:clear-land 42") && !left.Contains("Dimension 41 has") && !left.Contains("Dimension 43 has") && !left.Contains("Dimension 2 has") && !left.Contains("Dimension 0 has"),
                left.Replace("\n", " / "));
            t.Check("leftover land: with none left over it says so and lists whose the rest is; before the first count it offers to count", clean.Contains(DoctorReport.OkMark + " All land in the save belongs") && clean.Contains("Dimension 41 (alpha): 20 pieces")
                && before.Contains("hasn't been counted yet") && before.Contains("doctor:count-land"), clean.Replace("\n", " / ") + " // " + before.Replace("\n", " / "));
            string Refused(int d) => land.Refusal(d)?.key ?? "none";
            string code = land.Ask(42);
            t.Check("leftover land: the game's own dimensions, claimed ones and numbers there aren't are never cleared, and nothing is without the second yes", Refused(0) == "fix-clearland-games" && Refused(1) == "fix-clearland-games" && Refused(2) == "fix-clearland-games"
                && Refused(-1) == "fix-clearland-games" && Refused(1024) == "fix-clearland-games" && Refused(41) == "fix-clearland-claimed" && Refused(43) == "fix-clearland-claimed" && Refused(42) == "none"
                && land.Clear(42, null)?.key == "fix-clearland-askagain" && land.Clear(42, "0")?.key == "fix-clearland-askagain" && land.Clear(41, land.Ask(41))?.key == "fix-clearland-claimed" && land.Now == SavedLand.Stage.Idle && code.Length == 4,
                string.Join(", ", new[] { 0, 1, 2, -1, 1024, 41, 43, 42 }.Select(d => d + " " + Refused(d))) + "; " + land.Now);
            // A loaded mod that keeps dimensions and doesn't say which: no button, and no clearing, however often it is asked for
            quiet.Add("gamma");
            string hushed = Left(true, mine, counted);
            t.Check("leftover land: while a loaded mod keeps dimensions without saying which, nothing can be cleared", hushed.Contains("It may belong to gamma") && !hushed.Contains("doctor:clear-land") && Refused(42) == "fix-clearland-silent"
                && land.Clear(42, land.AskedFor(42))?.key == "fix-clearland-silent" && Refused(41) == "fix-clearland-claimed", hushed.Replace("\n", " / ") + "; " + Refused(42));
            quiet.Clear();
            byte[] doctors = System.IO.File.ReadAllBytes(typeof(SavedLand).Assembly.Location), others = System.IO.File.ReadAllBytes(typeof(Newtonsoft.Json.JsonConvert).Assembly.Location);
            t.Check("leftover land: code that can ask the game for a dimension's land is recognised, and other code isn't", DimensionUse.AsksForLand(doctors) && !DimensionUse.AsksForLand(others) && !DimensionUse.AsksForLand(new byte[0]),
                DimensionUse.AsksForLand(doctors) + " " + DimensionUse.AsksForLand(others));
            string sure = Left(true, mine, counted);
            t.Check("leftover land: after the first press the card asks again, with what is lost", sure.Contains(DoctorReport.WarnMark + " Dimension 42 has") && sure.Contains("Are you sure?") && sure.Contains("doctor:clear-land 42 " + code) && sure.Contains("Yes, clear dimension 42 for good"), sure.Replace("\n", " / "));

            // ---- what a measured run says by dimension, from made-up times
            string Slow(PlaceWatch.Cost there, double work)
            {
                DoctorContext x = Blank(doctor, sapi);
                var w = new PlaceWatch();
                void Put(string name, object value) => typeof(PlaceWatch).GetProperty(name).SetValue(w, value);
                var home = new PlaceWatch.Cost();
                home.Ticks[PlaceWatch.Creatures] = System.Diagnostics.Stopwatch.Frequency / 10;
                Put("Result", there == null ? new Dictionary<int, PlaceWatch.Cost> { [0] = home } : new Dictionary<int, PlaceWatch.Cost> { [0] = home, [41] = there });
                Put("LandAfter", there == null ? new Dictionary<int, int> { [0] = 900 } : new Dictionary<int, int> { [0] = 900, [41] = 64 });
                Put("LandNew", there == null ? new Dictionary<int, int>() : new Dictionary<int, int> { [41] = 8 });
                Put("Clocks", 12);
                Checks.SlowPlaces(x, 100, work, w, mine);
                return x.R.PlainText(sapi.World);
            }
            var heavy = new PlaceWatch.Cost();
            heavy.Ticks[PlaceWatch.Machines] = System.Diagnostics.Stopwatch.Frequency;   // one second in a hundred ticks: 10 ms a tick
            var light = new PlaceWatch.Cost();
            light.Ticks[PlaceWatch.Blocks] = System.Diagnostics.Stopwatch.Frequency / 1000;
            string hot = Slow(heavy, 20), cool = Slow(light, 20), alone = Slow(null, 20);
            t.Check("slow places: a dimension that costs much is a warning with its mod and its share, and the page says what isn't in it", hot.Contains(DoctorReport.WarnMark + " Dimension 41 (alpha) costs the server the most: 10.0 ms of every tick (50%)")
                && hot.Contains("creatures 0.00, machines 10.00, growing and flowing 0.00); 64 pieces of land loaded, 8 of them new") && hot.Contains("The normal world: 1.00 ms a tick") && hot.Contains("Not in it") && cool.Contains(DoctorReport.InfoMark + " The measured time by dimension")
                && alone.Trim().Length == 0, hot.Replace("\n", " / ") + " // " + cool.Replace("\n", " / "));

            // ---- drops and trades
            var list = JsonObject.FromJson("[ { type: 'item', code: 'coin' }, { type: 'Block', codes: ['mymod:a', 'b'] }, { codes: ['c-{rocktype}', 'd-*'] }, 'odd', { code: 5 } ]");
            string named = string.Join(" ", MissingDrops.Entries(list, "code", "mymod").Concat(MissingDrops.Entries(list, "codes", "game")).Select(e => (e.block ? "block " : "item ") + e.code));
            t.Check("drops: a list of the game's kind is read, places to be filled in left out", named == "item mymod:coin block mymod:a block game:b", named);
            var missing = new List<MissingDrops.One>
            {
                new MissingDrops.One { Kind = "block", Owner = "alpha", Thing = "alpha:ore", Count = 3, Code = "alpha:nugget" }, new MissingDrops.One { Kind = "sell", Owner = "alpha", Thing = "alpha:trader", Count = 1, Code = "gone:thing" },
                new MissingDrops.One { Kind = "vessel", Owner = "beta", Thing = "beta:pot", Count = 1, Code = "gone:coin" }
            };
            string Drops(string onlyMod, List<MissingDrops.One> all) { DoctorContext x = Blank(doctor, sapi); Checks.MissingDropCards(x, false, onlyMod, all, 100, id => id == "alpha" || id == "beta" || id == "game"); return x.R.PlainText(sapi.World); }
            string drops = Drops(null, missing), fine = Drops(null, new List<MissingDrops.One>()), onlyBeta = Drops("beta", missing);
            t.Check("drops: each mod's are on a card, a warning only where the thing is of something that is installed", drops.Contains(DoctorReport.WarnMark + " alpha names 2 thing(s) in drops") && drops.Contains("Block alpha:ore should drop alpha:nugget (and 2 more like it)")
                && drops.Contains("Trader alpha:trader should sell gone:thing (of a mod that isn't installed)") && drops.Contains(DoctorReport.InfoMark + " beta names 1 thing(s)") && fine.Contains("the 100 things named are all in the game") && !onlyBeta.Contains("alpha"), drops.Replace("\n", " / "));
            LogScan log = LogScan.FromText("21.11.2026 10:00:00 [Warning] Failed resolving a blocks item drop or smeltedstack with code alpha:hide in Entity alpha:cow-female\n21.11.2026 10:00:00 [Warning] Failed resolving a blocks item drop or smeltedstack with code alpha:hide in Block alpha:rug\n", null);
            t.Check("drops: a creature's are read from the game's line about it, a block's line isn't taken for one", log.CreatureDrops.Count == 1 && log.CreatureDrops[0] == ("alpha:cow-female", "alpha:hide") && log.Unresolved.TryGetValue("alpha", out int u) && u == 2,
                string.Join(", ", log.CreatureDrops));
            var vanilla = MissingDrops.Of(sapi, doctor.EvidenceNow(false).Log?.CreatureDrops);
            t.Check("drops real: every list on this server is looked through, and none of the example mods' names something that isn't there", MissingDrops.LookedAt > 1000 && !vanilla.Any(o => o.Owner.StartsWith("doctorexample")), MissingDrops.LookedAt + " looked at; " + string.Join(" | ", vanilla.Take(8).Select(o => o.Owner + " " + o.Kind + " " + o.Thing + " " + o.Code)));
        }

        /// <summary>A new, empty store of the kind the game keeps its world in.</summary>
        static DbConnection NewStore(ICoreServerAPI sapi, string file)
        {
            object game = TickListeners.Get(TickListeners.Get(Store(sapi), "conn"), "sqliteConn");
            var made = (DbConnection)Activator.CreateInstance(game.GetType());
            made.ConnectionString = new DbConnectionStringBuilder { { "Data Source", file }, { "Pooling", "false" } }.ToString();
            made.Open();
            return made;
        }

        static object Store(ICoreServerAPI sapi) => TickListeners.Get(TickListeners.Get(sapi.World, "chunkThread"), "gameDatabase");

        // ---------------------------------------------------------------- the sick server

        static void SickNumbersAndDrops(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, Evidence ev, string folder, string checkup, string world, string sickMod)
        {
            string numbers = Under(world, "Dimensions that mods keep"), leaky = Under(checkup, "Doctor Leaky");
            t.Check("sick numbers: a mod that says it uses dimension 1500 is told that a world has no room for it, and whose land it would be written over", numbers.Contains(DoctorReport.ProblemMark + " Doctor Leaky uses the dimension number 1500")
                && numbers.Contains("kept as dimension 476's") && numbers.Contains("Nothing is loaded there now.") && leaky.Contains("uses the dimension number 1500"), First(numbers, "1500") + " / " + First(numbers, "476") + " / check-up: " + First(leaky, "1500"));
            t.Check("sick numbers: its number 4 and its number 700 are notes", numbers.Contains(DoctorReport.InfoMark + " Doctor Leaky uses a dimension number the game may want for itself: 4") && numbers.Contains(DoctorReport.InfoMark + " Doctor Leaky keeps a dimension under a high number: 700"),
                First(numbers, "may want") + " / " + First(numbers, "high number"));
            string sick = Under(checkup, "Doctor Sick");
            t.Check("sick drops: a block's, a vessel's, a trader's both ways, a trader's list that isn't there, and a creature's, each named", world.Contains("Block doctorsick:wrongdrop should drop doctorsick:nosuchpebble") && world.Contains("doctorsick:wrongdrop should drop nosuchmod:coin (of a mod that isn't installed)")
                && world.Contains("Loot vessel doctorsick:wrongvessel should hold doctorsick:nosuchrelic") && world.Contains("Trader doctorsick:wrongtrader should sell doctorsick:nosuchware") && world.Contains("Trader doctorsick:wrongtrader should buy doctorsick:nosuchwish")
                && world.Contains("doctorsick:config/tradelists/nosuchlist.json") && world.Contains("Creature doctorsick:wronghide should drop doctorsick:nosuchhide") && !world.Contains("should drop game:flint"), First(world, "in drops, trades") + " / " + First(world, "nosuchhide") + " / " + First(world, "nosuchlist") + " / " + First(world, "nosuchrelic"));
            t.Check("sick drops: the card is under the mod on the check-up and on its own page", sick.Contains("in drops, trades or loot that aren't in the game") && sickMod.Contains("in drops, trades or loot that aren't in the game"), First(sick, "in drops") + " / " + First(sickMod, "in drops"));
        }

        /// <summary>
        /// For real, on a world made for it: land put into the save for three dimensions, one of them a loaded mod's, counted, and one of them cleared the way an owner would, copy and all. And a
        /// measured run, in which the busy thing in dimension 700 has to be found.
        /// </summary>
        static void SickDimensionCare(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder, Action then)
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
                    bool so = false;
                    try { so = isSo(); } catch { }
                    if (!so && Environment.TickCount64 < until) return;
                    sapi.Event.UnregisterGameTickListener(id);
                    if (!so) { t.Check(name, false, "it didn't happen within " + seconds + " seconds; " + doctor.SavedLand.Now + " " + doctor.SavedLand.CountError + " " + doctor.SavedLand.Why?.key + " " + string.Join(" ", doctor.SavedLand.Why?.with ?? new object[0])); Over(); return; }
                    Step(name, next);
                }, 200);
            }
            SavedLand land = doctor.SavedLand;
            string Page(string topic) => doctor.BuildPage(doctor.EvidenceNow(false), null, "en", topic, "").PlainText(sapi.World);

            Step("sick places: the measured run starts", () =>
            {
                if (!doctor.Profile.Start(sapi.World, 5)) throw new InvalidOperationException(doctor.Profile.Error);
                When("sick places: the measured run", () => doctor.Profile.HasResult, 40, () =>
                {
                    string perf = Page(Checks.TopicPerf);
                    File.WriteAllText(Path.Combine(folder, "sick-perf-places.txt"), perf);
                    doctor.Places.Result.TryGetValue(700, out PlaceWatch.Cost busy);
                    t.Check("sick places: what is busy in dimension 700 is found there, with whose dimension it is", busy != null && busy.Calls[PlaceWatch.Machines] >= 20 && TickProfile.Ms(busy.Ticks[PlaceWatch.Machines]) / busy.Calls[PlaceWatch.Machines] is > 4 and < 30
                        && perf.Contains("Dimension 700 (Doctor Leaky)") && doctor.Places.Result.TryGetValue(0, out PlaceWatch.Cost home) && home.Calls[PlaceWatch.Creatures] > 100, doctor.Places.Clocks + " clocks " + doctor.Places.Error + "; " + First(perf, "Dimension 700") + " / " + First(perf, "The normal world:"));
                    Fill();
                });
            });

            void Fill()
            {
                // Pieces under 57, 58 and 700, each a copy of one of the world's own. Nothing of them is ever loaded.
                object store = Store(sapi);
                MethodInfo put = store.GetType().GetMethods().First(m => m.Name == "SetChunks"), get = store.GetType().GetMethod("GetChunk", new[] { typeof(int), typeof(int), typeof(int), typeof(int) });
                Type piece = put.GetParameters()[0].ParameterType.GetGenericArguments()[0];
                FieldInfo position = piece.GetField("Position"), data = piece.GetField("Data");
                var some = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(piece));
                sapi.WorldManager.CreateChunkColumnForDimension(sapi.World.DefaultSpawnPosition.AsBlockPos.X / 32, sapi.World.DefaultSpawnPosition.AsBlockPos.Z / 32, 59);
                foreach (var (dim, count) in new[] { (57, 450), (58, 3), (700, 2), (59, 1) })
                    for (int i = 0; i < count; i++)
                    {
                        object one = Activator.CreateInstance(piece);
                        position.SetValue(one, Activator.CreateInstance(position.FieldType, 100 + i, i % 8, 200, dim));
                        data.SetValue(one, new byte[2000 + i]);
                        some.Add(one);
                    }
                sapi.Server.PauseThread("chunkdbthread");
                try { put.Invoke(store, new object[] { some }); }
                finally { sapi.Server.ResumeThread("chunkdbthread"); }
                sapi.InjectConsole("/autosavenow");
                sapi.Event.RegisterCallback(_ => Step("sick leftover land: counting", () =>
                {
                    land.StartCount();
                    When("sick leftover land: counting", () => !land.Counting && land.Counted != null, 60, Look);
                }), 6000);
            }

            Dictionary<int, SavedLand.Amount> before = null;
            void Look()
            {
                before = land.Counted;
                string page = Page(Checks.TopicWorld);
                File.WriteAllText(Path.Combine(folder, "sick-leftover-land.txt"), page);
                t.Check("sick leftover land: what is in the save for dimensions nobody claims is found, with how much, and a loaded mod's isn't called left over", before.TryGetValue(0, out SavedLand.Amount world) && world.Pieces > 100 && before[57].Pieces == 450 && before[58].Pieces == 3 && before[700].Pieces == 2
                    && page.Contains("Dimension 57 has 450 pieces of land in the world's save") && page.Contains("Dimension 58 has 3 pieces") && !page.Contains("Dimension 700 has") && page.Contains("Something has loaded land there since the server started"),
                    string.Join(", ", before.Select(kv => kv.Key + ": " + kv.Value.Pieces)) + " / " + First(page, "Dimension 57"));
                string first = null, no700 = null, no59 = null, no0 = null, soon = null;
                Evidence ev = doctor.EvidenceNow(false);
                doctor.RunFixThen(Checks.FixClearLand, "700", null, "en", ev, null, o => no700 = o);
                doctor.RunFixThen(Checks.FixClearLand, "59", null, "en", ev, null, o => no59 = o);
                doctor.RunFixThen(Checks.FixClearLand, "0", null, "en", ev, null, o => no0 = o);
                doctor.RunFixThen(Checks.FixClearLand, "57 1", null, "en", ev, null, o => soon = o);
                doctor.RunFixThen(Checks.FixClearLand, "57", null, "en", ev, null, o => first = o);
                t.Check("sick leftover land: a loaded mod's dimension, one with land loaded and the world itself are refused, and the first press only asks again", no700?.Contains("is used by doctorleaky") == true && no59?.Contains("since the server started") == true && no0?.Contains("never cleared") == true
                    && soon?.Contains("Press the first button again") == true && first?.Contains("If you are sure") == true && land.Now == SavedLand.Stage.Idle, no700 + " | " + no59 + " | " + no0 + " | " + soon + " | " + first);
                string begun = null;
                doctor.RunFixThen(Checks.FixClearLand, "57 " + land.AskedFor(57), null, "en", ev, null, o => begun = o);
                t.Check("sick leftover land: the second begins, with a copy", begun?.Contains("First a copy of the save is made") == true && land.Now == SavedLand.Stage.CopyingSave, begun + " " + land.Now);
                When("sick leftover land: clearing", () => (land.Now == SavedLand.Stage.Done || land.Now == SavedLand.Stage.Failed) && !land.Counting && !ReferenceEquals(land.Counted, before), 90, Cleared);
            }

            void Cleared()
            {
                string page = Page(Checks.TopicWorld), copy = Path.Combine(GamePaths.Backups, land.Copy ?? "?");
                var now = land.Counted;
                Dictionary<int, SavedLand.Amount> inCopy = null;
                using (DbConnection made = NewStore(sapi, copy)) inCopy = SavedLand.Count(made);
                t.Check("sick leftover land: dimension 57 is gone from the save, and nothing else is", land.Now == SavedLand.Stage.Done && land.Cleared == 450 && !now.ContainsKey(57) && now[58].Pieces == 3 && now[58].Bytes == before[58].Bytes && now[700].Pieces == 2 && now[0].Pieces >= before[0].Pieces
                    && page.Contains("Dimension 57 was cleared: 450 pieces"), land.Now + " " + land.Why?.key + ": " + string.Join(", ", now.Select(kv => kv.Key + ": " + kv.Value.Pieces)) + " / " + First(page, "was cleared"));
                t.Check("sick leftover land: the copy has everything, dimension 57 too", inCopy.TryGetValue(57, out SavedLand.Amount a) && a.Pieces == 450 && a.Bytes == before[57].Bytes && inCopy[0].Pieces >= before[0].Pieces && inCopy[58].Pieces == 3, string.Join(", ", inCopy.Select(kv => kv.Key + ": " + kv.Value.Pieces)));
                bool busy = (bool)TickListeners.Get(TickListeners.Get(sapi.World, "chunkThread"), "BackupInProgress");
                t.Check("sick leftover land: the server can save and copy its world again", !busy);
                try { File.Delete(copy); } catch { }
                Over();
            }
        }
    }
}
