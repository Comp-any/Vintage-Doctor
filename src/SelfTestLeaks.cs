using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace VintageDoctor
{
    public static partial class SelfTest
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

            // ---- the healthy server: none of them fires for the game, the doctor or its examples.
            string checkup = doctor.CheckUp(doctor.BuildPage(doctor.EvidenceNow(false), null, "en", Pages.Overview, ""), doctor.EvidenceNow(false), null, "en").PlainText(sapi.World);
            if (!doctor.Snapshot().Has("doctorleaky"))
            {
                string safe = doctor.BuildPage(doctor.EvidenceNow(false), null, "en", Checks.TopicSafety, "").PlainText(sapi.World);
                File.WriteAllText(Path.Combine(folder, "page-safety.txt"), safe);
                t.Check("safety: ordinary mods get no warning, and the page says that this is no proof", safe.Contains("Nothing suspicious in what the ") && safe.Contains("can't prove that a mod is safe") && !safe.Contains(DoctorReport.WarnMark), safe.Replace("\n", " / "));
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
            foreach (var (what, text) in new[] { ("a message run by the server's console", "Doctor Leaky runs commands that other players' games send it"), ("where", "DoctorLeaky.Risky.Obey"),
                ("fetching and loading code", "Doctor Leaky contacts websites and also loads code from outside the mod"), ("the address", "doctorleaky.example.org"),
                ("closing the game because of another mod", "Doctor Leaky can close the game because of other mods"), ("which mod", "betterraids"), ("closing the game after reading other mods' code", "DoctorLeaky.Risky.Inspect"),
                ("closing the game and handling its crash reports", "Doctor Leaky can close the game and also handles the game's crash reports"),
                ("hidden code with something risky", "Doctor Leaky hides its code and also does something risky"), ("how it is hidden", "names can't be read") })
                t.Check("sick safety: " + what, safety.Contains(text) && (text.StartsWith("Doctor Leaky") ? leaky.Contains(text.Substring(13)) : true), First(safety, "Doctor Leaky") + " / " + First(leaky, "commands"));
            t.Check("sick safety: a command written in the mod with a name put in is only listed", safety.Contains("runs commands put together from messages of other players' games: DoctorLeaky.Risky.Careful") && !safety.Contains("Risky.ListenCarefully"), First(safety, "put together"));
            t.Check("sick safety: the other mods, this one included, aren't warned about", !Lines(safety).Any(l => l.StartsWith(DoctorReport.WarnMark) && !l.Contains("Doctor Leaky")), string.Join(" / ", Lines(safety).Where(l => l.StartsWith(DoctorReport.WarnMark))));
            string done = doctor.RunFix(Checks.FixMarks, "lost", null, "en", ev);
            var files = Directory.Exists(Path.Combine(doctor.DataFolder, "backups")) ? Directory.GetFiles(Path.Combine(doctor.DataFolder, "backups"), "map-marks-lost.json", SearchOption.AllDirectories) : new string[0];
            t.Check("sick leaks: the fix writes the marks to the backups folder and takes them off the map", done.StartsWith("Moved 3 mark(s)") && Checks.Marks(sapi).Count == 0 && files.Length == 1 && File.ReadAllText(files[0]).Contains("Leaky camp 2"), done);
            t.Check("sick leaks: pressed again there is nothing to move", doctor.RunFix(Checks.FixMarks, "lost", null, "en", ev).Contains("no such marks"));
        }
    }
}
