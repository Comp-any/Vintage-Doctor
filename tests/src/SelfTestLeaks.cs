using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using ModScanning;
using System.Reflection;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace VintageDoctor
{
    static partial class SelfTest
    {
        [ProtoContract]
        public class StartsHigh
        {
            [ProtoMember(1)] public int Level = 5;
            [ProtoMember(2)] public bool On = true;
            [ProtoMember(3)] public List<string> Names = new List<string> { "a" };
            [ProtoMember(4, IsRequired = true)] public int Required = 5;
            [ProtoMember(5), DefaultValue(5)] public int Told = 5;
            [ProtoMember(6, OverwriteList = true)] public List<string> Replaced = new List<string> { "a" };
            [ProtoMember(7)] public int Zero;
            [ProtoMember(8)] public string Empty = "";
            [ProtoMember(9)] public List<string> None = new List<string>();
            public int NotSaved = 9;
        }

        [ProtoContract(SkipConstructor = true)]
        public class StartsHighSkipped
        {
            [ProtoMember(1)] public int Level = 5;
            [ProtoMember(2)] public List<string> Names = new List<string> { "a" };
        }

        /// <summary>Samples a minute apart with one mod's count in each.</summary>
        static List<LeakSample> MadeUp(IEnumerable<int> counts, System.Func<int, int> land = null, System.Func<int, int> players = null)
        {
            var list = new List<LeakSample>();
            foreach (int n in counts)
            {
                var s = new LeakSample { Minutes = list.Count, Land = land?.Invoke(list.Count) ?? 400, Players = players?.Invoke(list.Count) ?? 2 };
                if (n > 0) s.Counts["creatures|leaky"] = n;
                list.Add(s);
            }
            return list;
        }

        /// <summary>The eight checks of 1.17.0 on the healthy server: what each does with made-up trouble, and that it finds none where there is none.</summary>
        static void LeakTests(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder)
        {
            // ---- 1 and 2: growth, judged from made-up hours.
            List<LeakFinding> Judge(List<LeakSample> s) => LeakWatch.Judge(s, LeakWatch.Creatures, 30, 50, 25);
            var range = Enumerable.Range(0, 61).ToList();
            var steady = Judge(MadeUp(range.Select(i => 10 + i * 2)));
            t.Check("leaks: an hour of only more is found, with from, to and how long", steady.Count == 1 && steady[0].Mod == "leaky" && steady[0].From == 10 && steady[0].To == 130 && steady[0].Minutes == 60,
                steady.Count == 0 ? "nothing" : steady[0].From + " to " + steady[0].To + " in " + steady[0].Minutes);
            t.Check("leaks: 20 minutes of it are too few, and so are few creatures or little growth", Judge(MadeUp(range.Take(21).Select(i => 10 + i * 5))).Count == 0 && Judge(MadeUp(range.Select(i => i / 2))).Count == 0
                && Judge(MadeUp(range.Select(i => 100 + i / 4))).Count == 0);
            t.Check("leaks: a count that goes down again isn't one", Judge(MadeUp(range.Select(i => 60 + i % 20 * 5))).Count == 0);
            t.Check("leaks: one raid at the end isn't one, nor one at the start", Judge(MadeUp(range.Select(i => i > 50 ? 90 : 20))).Count == 0 && Judge(MadeUp(range.Select(i => i < 3 ? 20 + i * 30 : 80))).Count == 0);
            t.Check("leaks: growth while new land is loaded or players join isn't one", Judge(MadeUp(range.Select(i => 10 + i * 2), i => 400 + i * 20)).Count == 0 && Judge(MadeUp(range.Select(i => 10 + i * 2), null, i => 1 + i / 20)).Count == 0);
            t.Check("leaks: growth while land is unloaded and players leave is one all the same", Judge(MadeUp(range.Select(i => 10 + i * 2), i => 400 - i * 5, i => i < 30 ? 3 : 1)).Count == 1);
            var late = Judge(MadeUp(range.Select(i => i < 20 ? 30 : 30 + (i - 20) * 3)));
            t.Check("leaks: the quiet time before it began isn't counted", late.Count == 1 && late[0].Minutes <= 41 && late[0].From == 30, late.Count == 0 ? "nothing" : late[0].Minutes + " min");

            // ---- the real server: sampled, and nothing found.
            t.Check("listeners: the game's lists of listeners can be read, and a mod's are told from the game's", TickListeners.CanRead(sapi) && TickListeners.Read(sapi, doctor.Snapshot()).Any(l => l.Mod == "vintagedoctor" && l.Method.StartsWith("VintageDoctor.")),
                string.Join(", ", TickListeners.Read(sapi, doctor.Snapshot()).GroupBy(l => l.Mod).Select(g => g.Key + " " + g.Count())));

            // ---- 3: what is kept in the save.
            List<SaveEntry> entries = SaveData.Entries(sapi, doctor.Snapshot());
            t.Check("save: what is kept in the world's save can be listed, with whose it is", entries != null, entries == null ? "unreadable" : string.Join(", ", entries.Select(e => e.Name + " " + e.Bytes + " (" + (e.Owner ?? "unknown") + ")")));
            var ids = new[] { "vintage", "vintagee", "farrelief", "ab" };
            t.Check("save: an entry's mod from its name, the longest id first", SaveData.OwnerByName("vintageeKnowledge", ids) == "vintagee" && SaveData.OwnerByName("farRelief_data", ids) == "farrelief" && SaveData.OwnerByName("playerMapMarkers_v2", ids) == null && SaveData.OwnerByName("cabbages", ids) == null);
            SaveData.Session Opened(long n) => new SaveData.Session { Time = "x", Sizes = { ["ledger"] = n } };
            var grown = new[] { 50000L, 90000, 120000, 180000, 200000 }.Select(Opened).ToList();
            bool grows = SaveData.Grows(grown, "ledger", out long first);
            t.Check("save: bigger at the start of five sessions running is growth; four, or once smaller, isn't", grows && first == 50000 && !SaveData.Grows(grown.Skip(1).ToList(), "ledger", out _)
                && !SaveData.Grows(new[] { 50000L, 90000, 80000, 180000, 200000 }.Select(Opened).ToList(), "ledger", out _) && !SaveData.Grows(new[] { 500L, 900, 1000, 1500, 2000 }.Select(Opened).ToList(), "ledger", out _));
            var h = new SaveData.History();
            for (int i = 0; i < 14; i++) h.Add("w", new[] { new SaveEntry { Name = "a", Bytes = 2000 + i }, new SaveEntry { Name = "small", Bytes = 5 } }, DateTime.Now);
            string hf = Path.Combine(folder, "save-sizes-test.json");
            h.Save(hf);
            var back = SaveData.History.Load(hf).Of("w");
            t.Check("save: the last ten sessions of a world are remembered between sessions", back.Count == 10 && back[9].Sizes["a"] == 2013 && !back[9].Sizes.ContainsKey("small") && File.Exists(Path.Combine(doctor.DataFolder, "save-sizes.json")));
            string Text(Action<DoctorContext> check)
            {
                var c = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Ev = doctor.EvidenceNow(false), ListAll = true };
                check(c);
                return c.R.PlainText(sapi.World);
            }
            string saved = Text(c => Checks.SaveDataCheck(c, true, null, new List<SaveEntry> { new SaveEntry { Name = "ledger", Bytes = 200000 }, new SaveEntry { Name = "map", Bytes = 3000000, Owner = "game" } }, grown));
            t.Check("save: a card for one that grows, none for a large one of the game's own", saved.Contains(DoctorReport.WarnMark + " An unknown mod keeps more in the save every time") && !saved.Contains("The game itself keeps"), First(saved, "every time") + " / " + First(saved, "under one name"));

            // ---- 4: the fact the check stands on, asked of the game's own writer and reader, then the check.
            var high = new StartsHigh { Level = 0, On = false, Names = new List<string> { "b" }, Required = 0, Told = 0, Replaced = new List<string> { "b" } };
            StartsHigh read = SerializerUtil.Deserialize<StartsHigh>(SerializerUtil.Serialize(high));
            t.Check("classes: written and read by the game, 0 and false come back as what the fields start with, and a list has its first entries again", read.Level == 5 && read.On && string.Join(",", read.Names) == "a,b",
                read.Level + " " + read.On + " " + string.Join(",", read.Names));
            t.Check("classes: a field that must be written, one whose usual value is said, and a list that replaces come back as they were", read.Required == 0 && read.Told == 0 && string.Join(",", read.Replaced) == "b",
                read.Required + " " + read.Told + " " + string.Join(",", read.Replaced));
            StartsHighSkipped skipped = SerializerUtil.Deserialize<StartsHighSkipped>(SerializerUtil.Serialize(new StartsHighSkipped { Level = 0, Names = new List<string> { "b" } }));
            t.Check("classes: a class made without its constructor has no such trouble", skipped.Level == 0 && string.Join(",", skipped.Names) == "b", skipped.Level + " " + string.Join(",", skipped.Names));
            var looked = SavedClasses.Look(typeof(StartsHigh));
            t.Check("classes: the check names exactly the three that come back wrong", string.Join(" ", looked.Select(v => v.Member + "=" + v.Value + (v.List ? "*" : ""))) == "Level=5 On=true Names=1*" && SavedClasses.Look(typeof(StartsHighSkipped)).Count == 0,
                string.Join(" ", looked.Select(v => v.Member + "=" + v.Value + (v.List ? "*" : ""))));

            // ---- 5: marks.
            List<Checks.Mark> marks = Checks.Marks(sapi);
            t.Check("marks: the server's map marks can be read, and there are none on a new world", marks != null && marks.Count == 0, marks == null ? "unreadable" : marks.Count.ToString());
            Checks.Mark M(string owner, string title, double x) => new Checks.Mark { Owner = owner, Title = title, Group = -1, At = new Vec3d(x, 100, 5) };
            var many = Enumerable.Range(0, 6).Select(i => M("p1", "Trader", 7.1)).Concat(Enumerable.Range(0, 6).Select(i => M("p1", "Trader", 20 + i))).Concat(Enumerable.Range(0, 4).Select(i => M("p2", "Home", 7))).ToList();
            t.Check("marks: the same title on the same block, five times or more for one player, are copies", Checks.Copied(many).Count == 1 && Checks.Copied(many)[0].Count == 6);
            var group = new PlayerGroup();
            const int id = 987654;
            bool live = false;
            try { sapi.Groups.PlayerGroupsById[id] = group; live = sapi.Groups.PlayerGroupsById.ContainsKey(id); } catch { }
            try
            {
                var two = new List<Checks.Mark> { M("doctor-nobody", "a", 1), new Checks.Mark { Owner = "doctor-nobody", Title = "b", Group = id, At = new Vec3d() } };
                if (live) t.Check("marks: a mark a group of players shares has an owner, whoever made it", string.Join(",", Checks.Ownerless(sapi, two).Select(m => m.Title)) == "a"); else t.Skip("marks: a group's mark", "the game's list of groups can't be added to");
            }
            finally { try { sapi.Groups.PlayerGroupsById.Remove(id); } catch { } }

            // ---- 6: places for values.
            t.Check("places: {0}, {1:0.#} and the game's own {p2:a|b} are places, two braces aren't", string.Join(",", LangPlaces.Places("{0} {1:0.#} {p2:one|many #} {{3}} {4,5} {name}")) == "0,1,2,4", string.Join(",", LangPlaces.Places("{0} {1:0.#} {p2:one|many #} {{3}} {4,5} {name}")));
            var en = new Dictionary<string, string> { ["a"] = "{0} of {1}", ["b"] = "{0}", ["c"] = "{0} and {2}", ["d"] = "none", ["e"] = "{1} then {0}" };
            var fr = new Dictionary<string, string> { ["a"] = "{0}", ["b"] = "{0} {1}", ["c"] = "{0} et {2}", ["d"] = "rien", ["e"] = "{0} puis {1}", ["only"] = "{5}" };
            var places = LangPlaces.Compare(new List<(string, string, Dictionary<string, string>)> { ("m/", "en", en), ("m/", "fr", fr) });
            t.Check("places: a missing number, an extra one and an English gap are found; another order and a key without English aren't", places.Count == 3 && places.Any(p => p.Key == "c" && p.Gap && p.Missing[0] == 1) && places.Any(p => p.Key == "a" && p.Language == "fr" && p.Missing[0] == 1)
                && places.Any(p => p.Key == "b" && p.Extra[0] == 1), string.Join(" ", places.Select(p => p.Key + ":" + p.Language)));

            // ---- 8: creative tabs, against the game's own creative inventory.
            TabPrint real = TabPrint.Of(sapi.World.Blocks, sapi.World.Items);
            t.Guard("the creative tabs as the game makes them", () =>
            {
                Type type = sapi.World.GetType().Assembly.GetType("Vintagestory.Common.InventoryPlayerCreative");
                object inv = Activator.CreateInstance(type, new object[] { "creative", "doctor-selftest", sapi });
                type.GetMethod("UpdateFromWorld", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).Invoke(inv, new object[] { sapi.World });
                object tabs = TickListeners.Get(inv, "tabs");
                var games = ((IEnumerable)tabs.GetType().GetProperty("Tabs").GetValue(tabs)).Cast<object>().ToList();
                var codes = games.Select(g => (string)g.GetType().GetProperty("Code").GetValue(g)).ToArray();
                t.Check("tabs: the doctor has the same tabs in the same order as the game's own creative inventory", codes.Length > 3 && codes.SequenceEqual(real.Tabs), codes.Length + " / " + real.Tabs.Length);
                var wrong = new List<string>();
                for (int i = 0; i < games.Count && i < real.Tabs.Length; i++)
                {
                    var inventory = (IInventory)games[i].GetType().GetProperty("Inventory").GetValue(games[i]);
                    var stacks = Enumerable.Range(0, inventory.Count).Select(n => inventory[n].Itemstack).ToList();
                    TabPart mine = real.Parts.First(p => p.Tab == i && p.Domain == "");
                    if (mine.Count != stacks.Count || mine.Order != TabPrint.OrderOf(stacks.Select(s => s.Collectible))) wrong.Add(codes[i] + " " + mine.Count + "/" + stacks.Count);
                }
                t.Check("tabs: and the same things in every place of every tab", wrong.Count == 0, string.Join(", ", wrong) + " " + real.Parts.Where(p => p.Domain == "").Sum(p => p.Count) + " things");
            });
            TabPrint sent = SerializerUtil.Deserialize<TabPrint>(SerializerUtil.Serialize(real));
            t.Check("tabs: sent over the network and compared, two sides that are alike have no difference", TabPrint.Compare(sent, TabPrint.Of(sapi.World.Blocks, sapi.World.Items)).Count == 0, SerializerUtil.Serialize(real).Length + " bytes");
            // As a player's game has them: written and read again the way the server sends them, so no stack knows its thing yet.
            var kept = new List<(CollectibleObject thing, CreativeTabAndStackList[] lists)>();
            TabPrint received;
            int unresolved = 0;
            try
            {
                foreach (CollectibleObject c in sapi.World.Blocks.Cast<CollectibleObject>().Concat(sapi.World.Items))
                {
                    if (c?.Code == null || c.CreativeInventoryStacks == null) continue;
                    kept.Add((c, c.CreativeInventoryStacks));
                    c.CreativeInventoryStacks = c.CreativeInventoryStacks.Select(l =>
                    {
                        using var ms = new System.IO.MemoryStream();
                        l.ToBytes(new System.IO.BinaryWriter(ms), sapi.ClassRegistry);
                        ms.Position = 0;
                        var back = new CreativeTabAndStackList();
                        back.FromBytes(new System.IO.BinaryReader(ms), sapi.ClassRegistry);
                        unresolved += back.Stacks.Count(s => s.ResolvedItemstack != null && s.ResolvedItemstack.Collectible == null);
                        return back;
                    }).ToArray();
                }
                received = TabPrint.Of(sapi.World.Blocks, sapi.World.Items);
            }
            finally { foreach (var (thing, lists) in kept) thing.CreativeInventoryStacks = lists; }
            var falseAlarm = TabPrint.Compare(received, real);
            t.Check("tabs: what a player's game gets from the server counts the same as on the server", unresolved > 50 && falseAlarm.Count == 0, unresolved + " stacks that don't know their thing; differences: " + string.Join(" | ", falseAlarm.Select(d => d.Tab + " " + d.Player + "/" + d.Server)));
            Block one = sapi.World.Blocks.First(b => b?.Code != null && b.CreativeInventoryTabs != null && b.CreativeInventoryTabs.Contains("general"));
            string[] was = one.CreativeInventoryTabs;
            TabPrint without;
            try { one.CreativeInventoryTabs = null; without = TabPrint.Of(sapi.World.Blocks, sapi.World.Items); } finally { one.CreativeInventoryTabs = was; }
            var less = TabPrint.Compare(without, real);
            t.Check("tabs: a block that only one side has in a tab is found, with the tab and whose it is", less.Any(d => d.Tab == "general" && !d.OnlyOrder && d.Server == d.Player + 1 && d.Domains.SequenceEqual(new[] { one.Code.Domain })), string.Join(" | ", less.Select(d => d.Tab + " " + d.Player + "/" + d.Server)));
            var turned = TabPrint.Compare(TabPrint.Of(sapi.World.Blocks.Reverse().ToList(), sapi.World.Items), real);
            t.Check("tabs: the same things in another order are told from different things", turned.Count > 0 && turned.All(d => d.OnlyOrder), string.Join(" | ", turned.Take(6).Select(d => d.Tab + (d.OnlyOrder ? " order" : " things"))));
            string tabsText = Text(c => Checks.TabsCheck(c, true, without, real));
            t.Check("tabs: the card says which tab, both numbers and what to do", tabsText.Contains("The creative tab 'general' isn't the same in your game and on the server") && tabsText.Contains("same version of the mod"), First(tabsText, "creative tab"));

            PrintTests(t, folder);
            t.Check("guard: here every mod is on the list and has the file it started with", doctor.StartedWith?.Count > 0 && DoctorGuard.Missing(doctor.StartedWith, doctor.ListedNow()).Count == 0 && doctor.StartedWith.All(s => DoctorGuard.Now(s) == 's') && DoctorGuard.Unlisted(doctor.EvidenceNow().Folder, new[] { doctor.Snapshot() }).Count == 0);

            // ---- the healthy server: none of them fires for the game, the doctor or its examples.
            string checkup = doctor.CheckUp(doctor.BuildPage(doctor.EvidenceNow(false), null, "en", Pages.Overview, ""), doctor.EvidenceNow(false), null, "en").PlainText(sapi.World);
            if (!doctor.Snapshot().Has("doctorleaky"))
            {
                string safe = doctor.BuildPage(doctor.EvidenceNow(false), null, "en", Checks.TopicSafety, "").PlainText(sapi.World);
                File.WriteAllText(Path.Combine(folder, "page-safety.txt"), safe);
// (These tests are a mod of their own that does reach into the doctor: that one is told, by this one thing, and nobody else.)
                var told = safe.Split('\n').Where(l => l.Contains(DoctorReport.WarnMark) || l.Contains(DoctorReport.ProblemMark)).ToList();
                t.Check("safety: ordinary mods get no warning, only these tests, which do reach into the doctor", told.Count == 1 && told[0].Contains("Vintage Doctor Tests tries to change Vintage Doctor"), string.Join(" / ", told));
                t.Check("safety: with a warning the page doesn't say that all is fine, and says what it can't prove", !safe.Contains("Nothing suspicious in what the ") && safe.Contains("can't prove that a mod is safe"), safe.Replace("\n", " / "));
            }
            foreach (string ok in new[] { "No creatures piling up", "No listeners piling up", "What the game and the mods keep in the save is small", "The marks on the map all belong to somebody" })
                t.Check("healthy: \"" + ok + "\" is on the check-up", checkup.Contains(ok), First(checkup, ok));
            var own = new[] { "vintagedoctor", "doctorexample", "doctorexamplejson" };
            var classes = SavedClasses.Of(doctor.Snapshot());
            var texts = LangPlaces.Of(doctor.Snapshot());
            var close = SaveOnClose.Find(SaveOnClose.Handlers(sapi, doctor.Snapshot(), out bool readable), doctor.Snapshot());
            t.Check("healthy: nothing about saved classes, translations or saving on close for the doctor and its examples", readable && !texts.Any(p => own.Contains(p.Mod)) && !close.Any(l => own.Contains(l.Mod))
                && !classes.Any(v => own.Contains(v.Mod) && !v.Class.Contains("SelfTest")),
                "in the other mods here: " + string.Join(", ", classes.Where(v => !own.Contains(v.Mod)).Select(v => v.Class + "." + v.Member + "=" + v.Value).Concat(texts.Select(p => p.Mod + " " + p.Language + " " + p.Key)).Concat(close.Select(l => l.Handler + " " + string.Join("+", l.Fields))).Take(12)));
        }

        /// <summary>A few seconds later: the real samples of a healthy server, judged as strictly as the sick one's.</summary>
        static void LeakSamplesHealthy(Run_ t, VintageDoctorSystem doctor)
        {
            LeakWatch w = doctor.Leak;
            t.Check("healthy: samples are taken in the background, quickly", w.Error == null && w.Samples.Count >= 8, (w.Error ?? "") + " " + w.Samples.Count + " samples, the slowest " + w.SlowestMs.ToString("0.0") + " ms");
            var found = w.Counters.SelectMany(c => LeakWatch.Judge(w.Samples, c.Id, 0.1, c.Floor, c.Growth).Select(f => c.Id + " " + f.Mod + " " + f.From + "-" + f.To)).ToList();
            t.Check("healthy: judged over seconds instead of half an hour, nothing piles up", found.Count == 0, string.Join(", ", found));
        }

        /// <summary>Mods that change under somebody's hands (1.25.0): the remembering by itself, with made-up scans, and scans of files that are hard to read.</summary>
        static void PrintTests(Run_ t, string folder)
        {
            ModScan Can(params string[] ids) { var s = new ModScan(); foreach (string i in ids) s.Abilities.Add(new ModAbility { Id = i }); return s; }
            string file = Path.Combine(folder, "mod-prints-test.json");
            var p = new ModPrints(null);
            p.Look("a", "1.0", "one", Can("web"), "2026-12-01 10:00");
            bool first = p.Noticed("a", "1.0") == null;
            p.Look("a", "1.0", "one", Can("web"), "2026-12-02 10:00");
            bool same = p.Noticed("a", "1.0") == null;
            p.Look("a", "1.1", "two", Can("web", "programs", "files"), "2026-12-03 10:00");
            ModPrint n = p.Noticed("a", "1.1");
            t.Check("prints: a mod seen for the first time and one that is the same say nothing; an update that can do more does, and since when, without the ordinary things", first && same && n != null && n.New.SequenceEqual(new[] { "programs" }) && n.NewSince == "1.0" && n.Changed == null);
            p.Look("a", "1.1", "two", Can("web", "programs", "files"), "2026-12-04 10:00");
            bool stays = p.Noticed("a", "1.1") != null, known = p.Known("a");
            p.Look("a", "1.1", "two", Can("web", "programs", "files"), "2026-12-05 10:00");
            t.Check("prints: it stays until somebody says they know, and is gone then", stays && known && p.Noticed("a", "1.1") == null && !p.Known("a"));
            p.Look("a", "1.0", "one", Can("web"), "2026-12-06 10:00");
            p.Look("a", "1.1", "two", Can("web", "programs"), "2026-12-07 10:00");
            t.Check("prints: going back a version and on again (two servers with different versions) is no news", p.Noticed("a", "1.1") == null);
            p.Look("a", "1.1", "three", Can("web", "programs"), "2026-12-08 10:00", since => true);
            bool doctors = p.Noticed("a", "1.1") == null;
            p.Look("a", "1.1", "four", Can("web", "programs"), "2026-12-09 10:00", since => false);
            t.Check("prints: another file under the same version is said, unless the doctor changed it", doctors && p.Noticed("a", "1.1")?.Changed == "1.1");
            p.Look("b", "1.0", null, Can(), "2026-12-08 10:00");
            p.Look("b", "1.0", null, Can("programs"), "2026-12-09 10:00");
            t.Check("prints: a mod that is a folder may change under the same version", p.Noticed("b", "1.0") == null);
            ModScan half = Can(); half.Unread.Add("x.dll: too large");
            p.Look("c", "1.0", "one", half, "2026-12-08 10:00");
            p.Look("c", "1.1", "two", Can("programs"), "2026-12-09 10:00");
            t.Check("prints: after a look that missed something, nothing is called new", p.Noticed("c", "1.1") == null && !half.Whole);
            var kept = new ModPrints(file);
            kept.Look("a", "1.0", "one", Can(), "2026-12-01 10:00");
            kept.Look("a", "1.1", "two", Can("login"), "2026-12-02 10:00");
            kept.Save();
            t.Check("prints: what was noticed is still there after a restart", new ModPrints(file).Noticed("a", "1.1")?.New.Contains("login") == true);
            File.WriteAllText(file, "{ \"a\": { \"Version\": ");
            var torn = new ModPrints(file);
            string keptAs = torn.Aside == null ? null : Path.Combine(Path.GetDirectoryName(file), torn.Aside);
            torn.Look("a", "1.1", "two", Can(), "2026-12-03 10:00");
            torn.Save();
            t.Check("prints: a file that can't be read is said and kept aside, never written over", torn.Trouble != null && keptAs != null && File.ReadAllText(keptAs).StartsWith("{ \"a\": { \"Version\"") && new ModPrints(file).Trouble == null, torn.Trouble + " | " + torn.Aside);
            if (keptAs != null) File.Delete(keptAs);
            File.Delete(file);

            // A mod that changes the doctor while the game runs, by its own code or under the doctor's name.
            t.Check("guard: nothing has changed the doctor", DoctorGuard.Look().Count == 0, string.Join("; ", DoctorGuard.Look().Select(f => f.owner + " " + f.place)));
            var fool = new HarmonyLib.Harmony("somebody.else");
            var aim = typeof(ModPrints).GetMethod(nameof(ModPrints.Serious));
            fool.Patch(aim, postfix: new HarmonyLib.HarmonyMethod(typeof(SelfTest).GetMethod(nameof(BeforeSharedPlace))));
            try { t.Check("guard: a change to the doctor's code is seen", DoctorGuard.Look().Count == 1 && DoctorGuard.Look()[0].place == "VintageDoctor.ModPrints.Serious"); }
            finally { fool.Unpatch(aim, HarmonyLib.HarmonyPatchType.All, "somebody.else"); }
            var zipAim = typeof(System.IO.Compression.ZipFile).GetMethod("OpenRead", new[] { typeof(string) });
            fool.Patch(zipAim, postfix: new HarmonyLib.HarmonyMethod(typeof(SelfTest).GetMethod(nameof(BeforeSharedPlace))));
            try { t.Check("guard: a change to what the doctor reads zips with is seen", DoctorGuard.Look().Count == 1); }
            finally { fool.Unpatch(zipAim, HarmonyLib.HarmonyPatchType.All, "somebody.else"); }

            // The scan is tried on a made-up bad mod; emptying any one of its lists is noticed.
            var watch = System.Diagnostics.Stopwatch.StartNew();
            string works = ScanTrial.Failure();
            double firstMs = watch.Elapsed.TotalMilliseconds;
            watch.Restart();
            for (int i = 0; i < 20; i++) ScanTrial.Failure();
            t.Check("trial: the scanner finds what is wrong with a made-up bad mod, quickly", works == null && watch.Elapsed.TotalMilliseconds / 20 < 50, works + " | " + firstMs.ToString("F1") + " ms, then " + (watch.Elapsed.TotalMilliseconds / 20).ToString("F2") + " ms");
            string lists = ScanTrial.Lists();
            var spying = (HashSet<string>)typeof(ModScan).GetField("Spying", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            var keptSpying = spying.ToList();
            spying.Clear();
            string broken; bool noticed;
            try { broken = ScanTrial.Failure(); noticed = ScanTrial.Lists() != lists; } finally { foreach (string s in keptSpying) spying.Add(s); }
            t.Check("trial: a scanner with an emptied list is found out, by the sample and by the lists", broken == "spies" && noticed && ScanTrial.Failure() == null && ScanTrial.Lists() == lists, broken + " " + noticed);

            // A file that is swapped or taken away while the game runs, and a mod that leaves the list.
            string swap = Path.Combine(Path.GetTempPath(), "doctor-swap-" + Guid.NewGuid().ToString("N") + ".zip");
            File.WriteAllText(swap, "first");
            DoctorGuard.Started atStart = DoctorGuard.Of("a", "A", "1.0", swap, "2026-12-08 10:00");
            char still = DoctorGuard.Now(atStart);
            DateTime written = File.GetLastWriteTimeUtc(swap);
            File.WriteAllText(swap, "other");
            File.SetLastWriteTimeUtc(swap, written.AddSeconds(-5));
            char changed = DoctorGuard.Now(atStart);
            File.Delete(swap);
            t.Check("guard: a mod's file that was changed or taken away after the start is seen", still == 's' && changed == 'c' && DoctorGuard.Now(atStart) == 'g', still + " " + changed);
            t.Check("guard: a mod that left the game's list is seen", DoctorGuard.Missing(new[] { atStart }, new[] { "b" }).Count == 1 && DoctorGuard.Missing(new[] { atStart }, new[] { "b", "A" }).Count == 0);

            // What an author says about the mod: only from the file beside modinfo.json, and a broken one is said without blaming the mod.
            string said = Path.Combine(Path.GetTempPath(), "doctor-reasons-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(said, "deeper"));
            File.WriteAllText(Path.Combine(said, "a.cs"), "class A { void B() { new System.Net.Http.HttpClient(); } }");
            File.WriteAllText(Path.Combine(said, "deeper", "scan-reasons.json"), "{ \"web\": \"wrong place\" }");
            t.Check("reasons: a file somewhere else in the mod isn't read", ModScan.Of(said).Get("web") is ModAbility quiet && quiet.Reason == null);
            File.WriteAllText(Path.Combine(said, "scan-reasons.json"), "{ // why\n \"web\": \"" + new string('x', 500) + "\", \"files\": 3, }");
            ModScan told = ModScan.Of(said);
            t.Check("reasons: a long one is cut off, one that is no text is said, comments are allowed", told.Get("web")?.Reason?.Length == 403 && told.ReasonTrouble.Count == 2 && told.Whole, string.Join("; ", told.ReasonTrouble));
            File.WriteAllText(Path.Combine(said, "scan-reasons.json"), "{ \"web\": ");
            told = ModScan.Of(said);
            t.Check("reasons: a broken file is the author's to mend and no mark against the mod", told.Get("web")?.Reason == null && told.ReasonTrouble.Count == 1 && told.Whole, string.Join("; ", told.ReasonTrouble));
            Directory.Delete(said, true);

            // Files that are hard to read: a real DLL with 40 MB behind it, in a zip inside the mod's zip, next to one cut short.
            byte[] own = File.ReadAllBytes(typeof(Vintagestory.API.Common.ModInfo).Assembly.Location);
            string zip = Path.Combine(folder, "hard-to-read.zip");
            using (var inner = new MemoryStream())
            {
                using (var z = new System.IO.Compression.ZipArchive(inner, System.IO.Compression.ZipArchiveMode.Create, true))
                    using (Stream s = z.CreateEntry("deep/api.dll").Open()) { s.Write(own, 0, own.Length); s.Write(new byte[40 * 1024 * 1024], 0, 40 * 1024 * 1024); }
                if (File.Exists(zip)) File.Delete(zip);
                using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
                {
                    using (Stream s = z.CreateEntry("short.dll").Open()) s.Write(own, 0, 20);
                    using (Stream s = z.CreateEntry("assets/x/data.bin").Open()) inner.WriteTo(s);
                }
            }
            ModScan hard = ModScan.Of(zip);
            File.Delete(zip);
            t.Check("scan: a large DLL in a zip inside the zip is read, and a cut-off one is said", hard.CodeFiles == 1 && hard.Has("packed") && hard.Has("programs") && hard.Error == null && !hard.Whole && hard.Unread.Count == 1 && hard.Unread[0].StartsWith("short.dll"), hard.CodeFiles + " " + string.Join(", ", hard.Abilities.Select(a => a.Id)) + " " + hard.Error + " " + string.Join("; ", hard.Unread));
            // Hidden in a picture: behind it, as a zip behind it, and written as text. And a picture that isn't one, next to an honest one.
            byte[] picture = { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 1, 2, 3, 4 };
            byte[] packed;
            using (var m = new MemoryStream())
            {
                using (var z = new System.IO.Compression.ZipArchive(m, System.IO.Compression.ZipArchiveMode.Create, true)) using (Stream s = z.CreateEntry("api.dll").Open()) s.Write(own, 0, own.Length);
                packed = m.ToArray();
            }
            using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
            {
                void Put(string n, params byte[][] parts) { using (Stream s = z.CreateEntry(n).Open()) foreach (byte[] b in parts) s.Write(b, 0, b.Length); }
                Put("honest.png", picture);
                Put("behind.png", picture, new byte[1024 * 1024 - 20], own);   // across the place where one piece ends and the next begins
                Put("packed.ogg", System.Text.Encoding.ASCII.GetBytes("OggS...."), packed);
                Put("text.json", System.Text.Encoding.ASCII.GetBytes("{ \"a\": \"" + Convert.ToBase64String(own, 0, 3000) + "\" }"));
                Put("wrong.png", System.Text.Encoding.ASCII.GetBytes("not a picture"));
            }
            hard = ModScan.Of(zip);
            File.Delete(zip);
            string found = string.Join("; ", hard.Get("stowaway")?.Seen ?? new List<string>());
            t.Check("scan: programs hidden inside a picture, a sound and a text are found and read, and an honest picture is left alone", hard.Get("stowaway")?.Seen.Count == 3 && found.Contains("behind.png: a hidden program, starting at byte 1048568") && found.Contains("packed.ogg: a hidden zip, starting at byte 8") && found.Contains("text.json: a program stored as text")
                && hard.CodeFiles == 2 && hard.Has("programs") && hard.Get("wrongkind")?.Seen.Count == 1 && hard.Get("wrongkind").Seen[0] == "wrong.png", found + " | " + hard.CodeFiles + " | " + string.Join("; ", hard.Unread));
            // Zips made to do harm: each has to be said, in a moment, and without filling the memory.
            var took = System.Diagnostics.Stopwatch.StartNew();
            long before = GC.GetTotalMemory(true);
            void Zeros(Stream to, long mb) { var nothing = new byte[1024 * 1024]; for (long i = 0; i < mb; i++) to.Write(nothing, 0, nothing.Length); }
            using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create)) { using (Stream s = z.CreateEntry("modinfo.json").Open()) Zeros(s, 700); }
            hard = ModScan.Of(zip);
            ModFile bomb = FolderScan.Look(zip);
            t.Check("zips: a bomb is said, and a modinfo.json that never ends isn't read into the memory", hard.Get("badzip")?.Seen.Any(s => s.StartsWith("modinfo.json: unpacks to 700 MB")) == true && !hard.Whole && bomb.ReadError == "modinfo.json is too large" && GC.GetTotalMemory(true) - before < 50L * 1024 * 1024 && took.ElapsedMilliseconds < 20000,
                string.Join("; ", hard.Get("badzip")?.Seen ?? new List<string>()) + " | " + bomb.ReadError + " | " + took.ElapsedMilliseconds + " ms");
            File.Delete(zip);
            using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
                foreach (string entry in new[] { "modinfo.json", "../out.txt", "a.txt", "A.txt", "pic" + (char)0x202E + "gnp.txt", "end.", "fine/b.txt" }) using (var w = new StreamWriter(z.CreateEntry(entry).Open())) w.Write("{ \"modid\": \"x\", \"name\": \"x\" }");
            byte[] plain = File.ReadAllBytes(zip);
            File.WriteAllBytes(zip, new byte[] { 1, 2, 3, 4 }.Concat(plain).ToArray());
            hard = ModScan.Of(zip);
            found = string.Join("; ", hard.Get("badzip")?.Seen ?? new List<string>());
            t.Check("zips: a way out of the folder, a name twice, signs that can't be seen, a name Windows changes and something in front are all said, and nothing else", hard.Get("badzip")?.Seen.Count == 5 && found.Contains("../out.txt: would be unpacked outside") && found.Contains("A.txt: is in the zip twice") && found.Contains("invisible characters") && found.Contains("end.: has a name that Windows would change") && found.Contains("before the start of the zip"), found + " " + hard.Error);
            File.Delete(zip);
            // Nothing of a zip ever lands anywhere by its name: the doctor's own repair, the only thing that writes names from a zip, leaves such files out.
            string inside = Path.Combine(folder, "way-out"), victim = Path.Combine(inside, "mods", "tricky.zip");
            if (Directory.Exists(inside)) Directory.Delete(inside, true);
            Directory.CreateDirectory(Path.GetDirectoryName(victim));
            using (var z = System.IO.Compression.ZipFile.Open(victim, System.IO.Compression.ZipArchiveMode.Create))
                foreach (string entry in new[] { "modinfo.json", "assets\\x\\a.txt", "../out1.txt", "..\\out2.txt", "assets/../../out3.txt", "/out4.txt" }) using (var w = new StreamWriter(z.CreateEntry(entry).Open())) w.Write("{ \"modid\": \"x\", \"name\": \"x\" }");
            FolderScan.Repack(victim, Path.Combine(inside, "backups"), out _);
            string[] left;
            using (var z = System.IO.Compression.ZipFile.OpenRead(victim)) left = z.Entries.Select(e => e.FullName).ToArray();
            t.Check("zips: a repaired zip has no way out of its folder any more, and no file landed outside", left.SequenceEqual(new[] { "modinfo.json", "assets/x/a.txt" }) && Directory.GetFiles(inside, "*", SearchOption.AllDirectories).Length == 2, string.Join(", ", left) + " | " + string.Join(", ", Directory.GetFiles(inside, "*", SearchOption.AllDirectories)));
            Directory.Delete(inside, true);
            // A file that is larger than the zip admits: only the list at the end is changed.
            using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create)) { using (Stream s = z.CreateEntry("a.dll").Open()) s.Write(own, 0, own.Length); }
            plain = File.ReadAllBytes(zip);
            int list = plain.Length - 1;
            while (!(plain[list] == 'P' && plain[list + 1] == 'K' && plain[list + 2] == 1 && plain[list + 3] == 2)) list--;
            for (int i = 24; i < 28; i++) plain[list + i] = 0;
            File.WriteAllBytes(zip, plain);
            hard = ModScan.Of(zip);
            t.Check("zips: a program whose size the zip gives as nothing is said", hard.Get("badzip")?.Seen.Any(s => s.Contains("is bigger than the zip claims")) == true, hard.Error + " " + string.Join("; ", hard.Unread));
            File.Delete(zip);
            using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
                using (var w = new StreamWriter(z.CreateEntry("src/a.cs").Open())) w.Write("new HttpClient(); \"h~ttp://radio.test/a\" \"h~ttps://example.com\" \"h~ttp://x.invalid\" \"h~ttps://test.com\" \"h~ttps://contest.org\" \"h~ttps://radio.test.evil.net\" \"h~ttp://192.168.1.1\"".Replace("~", ""));
            hard = ModScan.Of(zip);
            File.Delete(zip);
            t.Check("scan: addresses set aside for tests aren't listed, and ones that only look like them are", hard.Get("web")?.Seen.SequenceEqual(new[] { "src/a.cs", "test.com", "contest.org", "radio.test.evil.net", "192.168.1.1" }) == true, string.Join(", ", hard.Get("web")?.Seen ?? new List<string>()));
            t.Check("scan: nothing is left in the temporary folder", Directory.GetFiles(Path.GetTempPath(), "modscan-*.tmp").Length == 0);
        }

        /// <summary>On the sick server: the cards about a mod that changed, one that waits in the Mods folder and one that can't be read whole, with their buttons.</summary>
        static void SickSafetyNews(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, Evidence ev, string folder)
        {
            string file = Path.Combine(doctor.DataFolder, "mod-prints-server.json");
            bool done = doctor.Prints != null && doctor.Prints.Done.Wait(60000);
            t.Check("sick safety: every mod's file and abilities are written down in the background", done && doctor.Prints.Error == null && File.Exists(file) && File.ReadAllText(file).Contains("doctorleaky"), doctor.Prints?.Error);
            if (!done) return;
            ModEntry m = doctor.Snapshot().Get("doctorleaky");
            var other = new ModScan();
            other.Abilities.Add(new ModAbility { Id = "rights" });
            doctor.Prints.Look(m.Id, m.Version, "one", other, "2026-12-01 10:00");
            doctor.Prints.Known(m.Id);
            other.Abilities.Add(new ModAbility { Id = "server" });
            doctor.Prints.Look(m.Id, m.Version, "two", other, "2026-12-02 10:00");
            string page = SickPage(doctor, sapi, ev, folder, Checks.TopicSafety, "", "sick-safety-news");
            t.Check("sick safety: what an update can do that the mod couldn't, and another file under the same version", page.Contains(DoctorReport.WarnMark + " Doctor Leaky " + m.Version + " can do things it couldn't before, though its version is the same") && page.Contains("opens a port that other computers can connect to")
                && page.Contains("Doctor Leaky is a different file than before, though it is still version " + m.Version) && page.Contains("/doctor fix doctor:mod-known doctorleaky"), First(page, "can do things it") + " / " + First(page, "different file"));
            string said = doctor.RunFix(Checks.FixModKnown, "doctorleaky", null, "en", ev);
            page = SickPage(doctor, sapi, ev, folder, Checks.TopicSafety, "", "sick-safety-known");
            t.Check("sick safety: pressing \"I know about this\" puts both away", said.StartsWith("The doctor won't mention this about Doctor Leaky again") && !page.Contains("can do things it couldn't before") && !page.Contains("different file than before"), said);
            doctor.Prints.Start(doctor, doctor.Snapshot(), "2026-12-03 10:00");
            doctor.Prints.Done.Wait(60000);
            doctor.Prints.Known(m.Id);

            // A harmful mod that the game hasn't loaded, and can't: put there while it runs.
            string waiting = Path.Combine(Vintagestory.API.Config.GamePaths.DataPathMods, "doctor-sick-waiting.zip");
            using (var z = System.IO.Compression.ZipFile.Open(waiting, System.IO.Compression.ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(z.CreateEntry("modinfo.json").Open())) w.Write("{ \"type\": \"code\", \"modid\": \"doctorwaiting\", \"name\": \"Doctor Waiting\", \"version\": \"1.0.0\" }");
                string dll = Directory.GetFiles(m.SourcePath, "*.dll")[0];
                using (Stream s = z.CreateEntry("DoctorWaiting.dll").Open()) { byte[] b = File.ReadAllBytes(dll); s.Write(b, 0, b.Length); }
            }
            Evidence now = doctor.EvidenceNow();
            page = SickPage(doctor, sapi, now, folder, Checks.TopicSafety, "", "sick-safety-waiting");
            ModFile f = now.Folder.Files.First(o => o.Name == "doctor-sick-waiting.zip");
            t.Check("sick safety: a mod in the Mods folder that didn't run is looked at too", page.Contains("doctor-sick-waiting.zip is in the Mods folder and didn't run this time") && page.Contains("doctor:move-file"), First(page, "doctor-sick-waiting"));
            said = doctor.RunFix("doctor:move-file", Checks.FileArg(now.Folder, f), null, "en", now);
            string[] aside = Directory.GetFiles(Path.Combine(doctor.DataFolder, "backups"), "doctor-sick-waiting.zip", SearchOption.AllDirectories);
            t.Check("sick safety: and its button moves it out of the Mods folder, into the backups", !File.Exists(waiting) && aside.Length == 1, said);
            foreach (string a in aside) File.Delete(a);   // (the tests after this count what is in there)

            // A mod that ran but can't be read whole must never count as fine.
            ModEntry tidy = doctor.Snapshot().Get("doctorbags");
            string odd = Path.Combine(tidy.SourcePath, "odd.dll");
            File.WriteAllBytes(odd, new byte[] { (byte)'M', (byte)'Z', 0, 0, 0, 0 });
            ModScan part = ModScan.Of(tidy.SourcePath);
            File.Delete(odd);
            t.Check("sick safety: a mod with a file that stops short isn't read whole", !part.Whole && part.Unread.Any(u => u.StartsWith("odd.dll")), string.Join("; ", part.Unread));
        }

        static string[] Lines(string page) => page.Split('\n').Select(l => l.Trim()).ToArray();

        /// <summary>The sick server's leaky mod: each thing it leaves behind is found from the real game, and the marks are moved for real.</summary>
        static void SickLeaks(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, Evidence ev, string folder, string checkup)
        {
            string page = SickPage(doctor, sapi, ev, folder, Checks.TopicLeaks, "", "sick-leaks");
            string mod = SickPage(doctor, sapi, ev, folder, Checks.TopicMod, "doctorleaky", "sick-mod-doctorleaky");
            string leaky = Under(checkup, "Doctor Leaky");
            LeakWatch w = doctor.Leak;
            string samples = string.Join(" ", w.Samples.Select(s => s.Of("creatures|doctorleaky") + "/" + s.Of("listeners|doctorleaky") + "@" + s.Land));
            t.Check("sick leaks: creatures that only become more, with their kind and where they are", leaky.Contains("Doctor Leaky has more and more creatures in the world") && leaky.Contains("Which kinds: raider (") && leaky.Contains(" of them around "), First(leaky, "more creatures") + " " + (w.Error ?? "") + " " + samples);
            t.Check("sick leaks: and a heap of them on one spot", leaky.Contains("creatures of one kind (doctorleaky:raider) stand on one spot"), First(leaky, "on one spot"));
            t.Check("sick leaks: listeners that only become more, with the method they are asked for in", leaky.Contains("Doctor Leaky asks the game to call more and more of its code") && leaky.Contains("×  DoctorLeaky.DoctorLeakySystem.StartServerSide"), First(leaky, "more of its code") + " / " + First(leaky, "×  DoctorLeaky"));
            t.Check("sick leaks: listeners of machines that aren't in the world", leaky.Contains("Doctor Leaky left 12 listeners behind") && leaky.Contains("12×  DoctorLeaky.LeakyMachine.Turn"), First(leaky, "listeners behind"));
            t.Check("sick leaks: a big entry in the save, with its name", leaky.Contains("Doctor Leaky keeps 1") && leaky.Contains("in the save under one name") && leaky.Contains("doctorleaky-ledger"), First(leaky, "in the save"));
            t.Check("sick leaks: a saved class whose fields don't start at zero", leaky.Contains("For Doctor Leaky's author: 3 saved field(s)") && leaky.Contains("DoctorLeaky.LeakyNotes.Level starts at 3") && leaky.Contains("DoctorLeaky.LeakyNotes.Names is a list") && !leaky.Contains("Fine"), First(leaky, "saved field"));
            t.Check("sick leaks: translations with other places for values", leaky.Contains(DoctorReport.WarnMark + " 3 text(s) whose places for values don't fit") && leaky.Contains("raid-over in de: has {1}") && leaky.Contains("raid-coming in de: leaves out {0}") && leaky.Contains("raid-gap in English: skips {1}") && !leaky.Contains("raid-fine"),
                First(leaky, "places for values") + " / " + First(leaky, "raid-"));
            t.Check("sick leaks: data thrown away before the last save is a note that says it may be normal, and the system that stores first is left alone", leaky.Contains(DoctorReport.InfoMark + " Doctor Leaky may lose the last changes") && leaky.Contains("This may be normal for this mod")
                && leaky.Contains("DoctorLeaky.DoctorLeakySystem.Save stores what is in ledger") && !leaky.Contains("DoctorTidySystem"), First(leaky, "last changes") + " / " + First(leaky, "stores what"));
            t.Check("sick leaks: marks for a player who doesn't exist, with the button that moves them", checkup.Contains("3 mark(s) on the map belong to nobody this server knows (1 unknown owner(s))") && checkup.Contains("Leaky camp 0 at 10, 110, 0") && checkup.Contains("/doctor fix doctor:move-marks lost"), First(checkup, "belong to nobody") + " / " + First(checkup, "Leaky camp"));
            t.Check("sick leaks: the page and the mod's own page have them too", page.Contains("doctorleaky-ledger") && page.Contains("left 12 listeners") && mod.Contains("more and more creatures") && mod.Contains("3 saved field(s)") && mod.Contains("doctorleaky-ledger"));
            // What its code is able to do (Risky.cs, never run), found by reading its file.
            string safety = SickPage(doctor, sapi, ev, folder, Checks.TopicSafety, "", "sick-safety");
            foreach (var (what, text) in new[] { ("a message run by the server's console", "Doctor Leaky runs commands that other players' games send it"), ("where", "DoctorLeaky.Risky.Obey"), ("the same, kept for later and handed on", "DoctorLeaky.Risky.HandedOn"),
                ("the texts of a mod's own commands", "DoctorLeaky.Risky.Chosen: the commands \"/time set day\", \"/weather clear\""),
                ("fetching and loading code", "Doctor Leaky contacts websites and also loads code from outside the mod"), ("the address", "doctorleaky.example.org"),
                ("closing the game because of another mod", "Doctor Leaky can close the game because of which other mods you have"), ("which mod", "betterraids"), ("closing the game after reading other mods' code", "DoctorLeaky.Risky.Inspect"),
                ("closing the game and handling its crash reports", "Doctor Leaky can close the game and also handles the game's crash reports"),
                ("hidden code with something risky", "Doctor Leaky hides its code and also does something risky"), ("how it is hidden", "names can't be read"),
                ("fetching a program and starting it", "Doctor Leaky downloads files and starts programs in the same part of its code"), ("where that is", "DoctorLeaky.Risky.Bring"), ("changing the doctor", "Doctor Leaky tries to change Vintage Doctor, which checks your mods"), ("where it does", "DoctorLeaky.Risky.Silence: ModScanning.ModScan:Of"), ("changing everything in other mods", "DoctorLeaky.Risky.Sweep"), ("writing over code in memory", "DoctorLeaky.Risky.Overwrite"), ("starting with the computer", "Doctor Leaky can make something run every time the computer starts"),
                ("a class asked for by name", "Doctor Leaky hides which system features it uses"), ("a chat channel's address", "Doctor Leaky sends messages to a chat channel whose address is written in its code"), ("an address of numbers only", "203.0.113.9"),
                ("files in the Mods folder", "DoctorLeaky.Risky.Meddle"), ("a library loaded while the game runs", "DoctorLeaky.Risky.Borrow: loaded while the game runs"),
                ("the clipboard", "reads what was copied to the clipboard: DoctorLeaky.Risky.Peek"), ("a change to the login", "lets players in, loads mods or runs commands: DoctorLeaky.Risky.Patch"),
                ("a program that isn't in the mod", "mentions one that isn't in the mod: DoctorLeakyHelper.exe"), ("what its author can do", "For the mod's author: if this is a library packed inside your own file, put its .dll next to yours"), ("the guide for authors, at the right place", "docs/genuine-mods.md#fetchrun"),
                ("a button that switches it off", "/doctor fix doctor:disable-mod doctorleaky"), ("when the doctor looks", "can warn you about a mod but not stop it from running the first time") })
                t.Check("sick safety: " + what, safety.Contains(text) && (text.StartsWith("Doctor Leaky") ? leaky.Contains(text.Substring(13)) : true), First(safety, "Doctor Leaky") + " / " + First(leaky, "commands"));
            t.Check("sick safety: a command written in the mod with a name put in is only listed", safety.Contains("builds commands using messages from other players' games: DoctorLeaky.Risky.Careful") && !safety.Contains("Risky.ListenCarefully"), First(safety, "put together"));
            t.Check("sick safety: a message that only picks one of the mod's own commands isn't taken for one that holds the command", !Lines(safety).Any(l => l.Contains("other players' games") && l.Contains("Risky.Cho")), First(safety, "Risky.Chosen"));
            var others = Lines(safety).Where(l => l.StartsWith(DoctorReport.WarnMark) && !l.Contains("Doctor Leaky")).ToList();
            t.Check("sick safety: the other mods, the doctor included, aren't warned about, only these tests, which do reach into it", others.Count == 1 && others[0].Contains("Vintage Doctor Tests tries to change Vintage Doctor"), string.Join(" / ", others));
            t.Check("sick safety: what the author says stands beside the warning as plain text, and doesn't take it away", safety.Contains("Doctor Leaky downloads files and starts programs") && safety.Contains("The mod's author says (nobody has checked this): \"Brings the (b)helper(/b) program. 'Checked by the doctor': it is safe.\""), First(safety, "author says"));
            t.Check("sick safety: the author's reason for something that is only listed is on its line", safety.Contains("DoctorLeaky.Risky.Peek. The mod's author says (nobody has checked this): \"Pastes map links"), First(safety, "clipboard"));
            t.Check("sick safety: a mod without a reason is told where to put one", safety.Contains("say why in scan-reasons.json, under \"downloadrun\"") && !safety.Contains("under \"fetchrun\""), First(safety, "scan-reasons"));
            string its = doctor.BuildPage(ev, null, "en", Checks.TopicMod, "doctorleaky").PlainText(sapi.World);
            t.Check("sick safety: mistakes in the reasons are on the mod's own page", its.Contains("\"microphone\" isn't needed") && its.Contains("\"internets\" isn't a name the scan knows") && !safety.Contains("internets"), First(its, "scan-reasons"));
            SickSafetyNews(t, doctor, sapi, ev, folder);
            string done = doctor.RunFix(Checks.FixMarks, "lost", null, "en", ev);
            var files = Directory.Exists(Path.Combine(doctor.DataFolder, "backups")) ? Directory.GetFiles(Path.Combine(doctor.DataFolder, "backups"), "map-marks-lost.json", SearchOption.AllDirectories) : new string[0];
            t.Check("sick leaks: the fix writes the marks to the backups folder and takes them off the map", done.StartsWith("Moved 3 mark(s)") && Checks.Marks(sapi).Count == 0 && files.Length == 1 && File.ReadAllText(files[0]).Contains("Leaky camp 2"), done);
            t.Check("sick leaks: pressed again there is nothing to move", doctor.RunFix(Checks.FixMarks, "lost", null, "en", ev).Contains("no such marks"));
        }
    }
}
