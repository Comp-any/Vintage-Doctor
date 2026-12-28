using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    public static partial class Checks
    {
        /// <summary>What mods leave behind and what they keep (1.17.0): one page for all of it.</summary>
        public const string TopicLeaks = "leaks";
        public const string FixMarks = "doctor:move-marks";

        /// <summary>The page: everything below, each with its whole list.</summary>
        public static void Leaks(DoctorContext x)
        {
            bool server = x.Side == EnumAppSide.Server;
            x.Section(x.T("sec-leaks"));
            if (server) Guarded(x, "creatures left behind", () => CreaturesCheck(x, true));
            Guarded(x, "tick listeners", () => ListenersCheck(x, true));
            if (server)
            {
                x.Section(x.T("sec-savedata"));
                Guarded(x, "what mods keep in the save", () => SaveDataCheck(x, true));
                Guarded(x, "map marks", () => MarksCheck(x, true));
                Guarded(x, "saving when the world closes", () => SaveOnCloseCheck(x, true));
            }
            Guarded(x, "saved classes", () => SavedClassesCheck(x, true));
            Guarded(x, "what piles up", () => Piles(x, true));
        }

        /// <summary>The mods whose code and files this side has to look at: the player's game leaves those the server has to the server.</summary>
        static bool Mine(DoctorContext x, string mod)
        {
            if (x.Side == EnumAppSide.Server || !x.Doctor.ServerAnswers) return true;
            return !(x.Doctor.ServerMods ?? new string[0]).Any(s => s != null && s.StartsWith(mod + "@", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>A place as the game's own coordinates show it: counted from the middle of the world, the height from the bottom.</summary>
        static string PlaceText(DoctorContext x, double px, double py, double pz, int dimension)
        {
            EntityPos spawn = null;
            try { spawn = x.Api.World.DefaultSpawnPosition; } catch { }
            string at = (int)Math.Floor(px - (spawn?.X ?? 0)) + ", " + (int)Math.Floor(py) + ", " + (int)Math.Floor(pz - (spawn?.Z ?? 0));
            return dimension == 0 ? at : x.T("place-dimension", at, dimension);
        }

        // ---------------------------------------------------------------- 1. creatures

        /// <summary>This many of one kind within four blocks is a heap, not a herd.</summary>
        public const int Heap = 40;

        /// <summary>Kinds standing in heaps: the kind, how many, and one of them.</summary>
        public static List<(string code, int count, Entity one)> Heaps(IEnumerable<Entity> creatures)
        {
            return creatures.GroupBy(e => (e.Code.ToString(), (int)Math.Floor(e.Pos.X / 4), (int)Math.Floor(e.Pos.Y / 4), (int)Math.Floor(e.Pos.Z / 4), e.Pos.Dimension))
                .Where(g => g.Count() >= Heap).Select(g => (g.Key.Item1, g.Count(), g.First())).OrderByDescending(h => h.Item2).ToList();
        }

        /// <summary>Creatures of a mod's that only ever become more, and heaps of one kind on one spot.</summary>
        public static void CreaturesCheck(DoctorContext x, bool full, string onlyMod = null)
        {
            LeakWatch w = x.Doctor.Leak;
            if (w == null) return;
            List<Entity> all = LeakWatch.LoadedCreatures(x.Api).ToList();
            int said = 0;
            foreach (LeakFinding f in w.Judge(LeakWatch.Creatures))
            {
                bool game = ModSnapshot.IsGameMod(f.Mod);
                if (onlyMod != null && f.Mod != onlyMod) continue;
                said++;
                x.Warn(game ? x.T("creatures-grow-game", f.From, f.To, N(f.Minutes, "0")) : x.T("creatures-grow", x.ModName(f.Mod), f.From, f.To, N(f.Minutes, "0")));
                if (!game) x.About(f.Mod);
                var mine = all.Where(e => e.Code.Domain == f.Mod).ToList();
                CreatureDetails(x, mine);
                x.Explain(x.T("creatures-grow-why"));
                x.Advice(game ? x.T("creatures-grow-advice-game") : x.T("creatures-grow-advice", x.ModName(f.Mod)));
            }
            foreach (var (code, count, one) in Heaps(all).Take(8))
            {
                string domain = one.Code.Domain;
                if (onlyMod != null && domain != onlyMod) continue;
                said++;
                x.Warn(x.T("creatures-heap", count, code, PlaceText(x, one.Pos.X, one.Pos.Y, one.Pos.Z, one.Pos.Dimension)));
                if (!ModSnapshot.IsGameMod(domain)) x.About(domain);
                x.Explain(x.T("creatures-heap-why"));
                x.Advice(x.T("creatures-heap-advice"));
            }
            if (said == 0 && onlyMod == null && Listed(x, full))
            {
                x.Ok(x.T("creatures-ok", all.Count));
                double minutes = w.Samples.Count == 0 ? 0 : w.Samples[w.Samples.Count - 1].Minutes;
                if (minutes < w.WindowMinutes) x.Detail(x.T("leaks-early", N(minutes, "0"), N(w.WindowMinutes, "0")));
            }
            if (full && all.Count > 0 && said > 0) x.Info(x.T("creatures-list", all.Count));
            if (full && all.Count > 0)
                foreach (var g in all.GroupBy(e => e.Code.Domain).OrderByDescending(g => g.Count()).Take(20))
                    x.Detail(x.T("creatures-count", ModSnapshot.IsGameMod(g.Key) ? x.T("the-game") : x.ModName(g.Key), g.Count()));
        }

        static void CreatureDetails(DoctorContext x, List<Entity> mine)
        {
            x.Detail(x.T("creatures-kinds", string.Join(", ", mine.GroupBy(e => e.Code.Path).OrderByDescending(g => g.Count()).Take(6).Select(g => g.Key + " (" + g.Count() + ")"))));
            foreach (var g in mine.GroupBy(e => ((int)Math.Floor(e.Pos.X / 32), (int)Math.Floor(e.Pos.Z / 32), e.Pos.Dimension)).OrderByDescending(g => g.Count()).Take(3))
            {
                Entity one = g.First();
                x.Detail(x.T("creatures-where", g.Count(), PlaceText(x, one.Pos.X, one.Pos.Y, one.Pos.Z, one.Pos.Dimension)));
            }
        }

        // ---------------------------------------------------------------- 2. tick listeners

        /// <summary>From this many listeners of things that are gone it is a card.</summary>
        public const int OrphanFloor = 10;

        public static void ListenersCheck(DoctorContext x, bool full, string onlyMod = null)
        {
            LeakWatch w = x.Doctor.Leak;
            if (w == null) return;
            if (!TickListeners.CanRead(x.Api)) { if (full) x.Info(x.T("listeners-unreadable")); return; }
            List<TickListeners.One> all = TickListeners.Read(x.Api, x.Ev?.Mods ?? x.Doctor.Snapshot()).ToList();
            int said = 0;
            foreach (LeakFinding f in w.Judge(LeakWatch.Listeners))
            {
                if (onlyMod != null && f.Mod != onlyMod) continue;
                said++;
                x.Warn(x.T("listeners-grow", x.ModName(f.Mod), f.From, f.To, N(f.Minutes, "0")));
                x.About(f.Mod);
                foreach (string line in Methods(all.Where(l => l.Mod == f.Mod && l.Owner == null && !l.AtBlock))) x.Detail(line);
                x.Explain(x.T("listeners-grow-why"));
                x.Advice(x.T("listeners-advice", x.ModName(f.Mod)));
            }
            // What block entities and creatures asked for, and never took back when they went.
            foreach (var g in all.Where(l => l.Owner != null && (onlyMod == null || l.Mod == onlyMod)).Where(l => TickListeners.Orphan(x.Api, l)).GroupBy(l => l.Mod).Where(g => g.Count() >= OrphanFloor).OrderByDescending(g => g.Count()))
            {
                said++;
                x.Warn(x.T("listeners-orphans", x.ModName(g.Key), g.Count()));
                x.About(g.Key);
                foreach (string line in Methods(g)) x.Detail(line);
                x.Explain(x.T("listeners-orphans-why"));
                x.Advice(x.T("listeners-advice", x.ModName(g.Key)));
            }
            if (said == 0 && onlyMod == null && Listed(x, full))
            {
                x.Ok(x.T("listeners-ok", all.Count));
                double minutes = w.Samples.Count == 0 ? 0 : w.Samples[w.Samples.Count - 1].Minutes;
                if (minutes < w.WindowMinutes) x.Detail(x.T("leaks-early", N(minutes, "0"), N(w.WindowMinutes, "0")));
            }
            if (full && all.Count > 0 && said > 0) x.Info(x.T("listeners-list", all.Count));
            if (full)
                foreach (var g in all.GroupBy(l => l.Mod).OrderByDescending(g => g.Count()).Take(20))
                    x.Detail(x.T("listeners-count", x.ModName(g.Key), g.Count(), g.Count(l => l.Owner != null || l.AtBlock)));
        }

        static IEnumerable<string> Methods(IEnumerable<TickListeners.One> listeners) =>
            listeners.GroupBy(l => l.Method).OrderByDescending(g => g.Count()).Take(6).Select(g => g.Count() + "×  " + g.Key);

        // ---------------------------------------------------------------- 3. what mods keep in the save

        public static void SaveDataCheck(DoctorContext x, bool full, string onlyMod = null)
        {
            if (!(x.Api is ICoreServerAPI sapi)) return;
            List<SaveEntry> entries = SaveData.Entries(sapi, x.Ev?.Mods ?? x.Doctor.Snapshot());
            if (entries == null) { if (full) x.Info(x.T("savedata-unreadable")); return; }
            SaveDataCheck(x, full, onlyMod, entries, x.Doctor.SaveSessions);
        }

        internal static void SaveDataCheck(DoctorContext x, bool full, string onlyMod, List<SaveEntry> entries, IList<SaveData.Session> sessions)
        {
            string Owner(SaveEntry e) => e.Owner == null ? x.T("savedata-unknown") : e.Owner == SaveData.Game ? x.T("the-game") : x.ModName(e.Owner);
            int said = 0;
            foreach (SaveEntry e in entries)
            {
                if (onlyMod != null && e.Owner != onlyMod) continue;
                bool grows = SaveData.Grows(sessions, e.Name, out long first);
                // The game's own (its lists of block and item numbers) are as big as the mods make them: only growth is worth a word.
                if ((e.Bytes < SaveData.Large || e.Owner == SaveData.Game) && !grows) continue;
                said++;
                string title = grows ? x.T("savedata-grows", Owner(e), Size(e.Bytes), Size(first), SaveData.GrowSessions) : x.T("savedata-large", Owner(e), Size(e.Bytes));
                if (e.Owner == SaveData.Game && title.Length > 0) title = char.ToUpperInvariant(title[0]) + title.Substring(1);
                // The game's own marks and maps grow with the world: worth knowing, nobody's mistake.
                if (e.Owner == SaveData.Game) x.Info(title); else x.Warn(title);
                if (e.Owner != null && e.Owner != SaveData.Game) x.About(e.Owner);
                x.Detail(x.T("savedata-name", e.Name));
                if (grows) x.Detail(x.T("savedata-sizes", string.Join(", ", sessions.Skip(Math.Max(0, sessions.Count - 10)).Select(s => Size(s.Sizes.TryGetValue(e.Name, out long n) ? n : 0)))));
                x.Explain(x.T("savedata-why"));
                if (e.Owner == null) x.Advice(x.T("savedata-advice-unknown"));
                else if (e.Owner != SaveData.Game) x.Advice(x.T("savedata-advice", x.ModName(e.Owner)));
            }
            if (onlyMod != null)
            {
                var mine = entries.Where(e => e.Owner == onlyMod).ToList();
                if (said == 0 && mine.Count > 0) x.Ok(x.T("savedata-mod", mine.Count, Size(mine.Sum(e => e.Bytes))));
                return;
            }
            if (said == 0 && Listed(x, full)) x.Ok(x.T("savedata-ok", entries.Count, Size(entries.Sum(e => e.Bytes))));
            if (full && said > 0) x.Info(x.T("savedata-list", entries.Count, Size(entries.Sum(e => e.Bytes))));
            if (full) foreach (SaveEntry e in entries.Take(60)) x.Detail(x.T("savedata-entry", Size(e.Bytes), DoctorReport.Safe(e.Name), Owner(e)));
        }

        // ---------------------------------------------------------------- 4. saved classes that don't start at zero

        public static void SavedClassesCheck(DoctorContext x, bool full, string onlyMod = null)
        {
            ModSnapshot mods = x.Ev?.Mods ?? x.Doctor.Snapshot();
            var all = SavedClasses.Of(mods).Where(v => (onlyMod == null || v.Mod == onlyMod) && Mine(x, v.Mod)).ToList();
            foreach (var g in all.GroupBy(v => v.Mod))
            {
                x.Info(x.T("classes-title", x.ModName(g.Key), g.Count()));
                x.About(g.Key);
                foreach (StartingValue v in g.Take(full || onlyMod != null ? 60 : 12)) x.Detail(v.List ? x.T("classes-list", v.Class, v.Member, v.Value) : x.T("classes-field", v.Class, v.Member, v.Value));
                if (g.Count() > (full || onlyMod != null ? 60 : 12)) x.Detail(x.T("leaks-more", g.Count() - (full || onlyMod != null ? 60 : 12)));
                x.Explain(x.T("classes-why"));
                x.Advice(x.T("classes-advice"));
            }
            if (all.Count == 0 && onlyMod == null && Listed(x, full)) x.Ok(x.T("classes-ok"));
        }

        // ---------------------------------------------------------------- 5. map marks

        /// <summary>One mark of the server's map, read by name from the game's own class.</summary>
        public sealed class Mark
        {
            public object Self;
            public string Owner, Title, Icon;
            public int Group;
            public Vec3d At;
        }

        /// <summary>The map layer that holds everybody's marks; null when the game has no map (or keeps it elsewhere).</summary>
        static object MarkLayer(ICoreServerAPI sapi, out IList marks)
        {
            marks = null;
            object map = null;
            try { map = sapi.ModLoader.GetModSystem("Vintagestory.GameContent.WorldMapManager"); } catch { }
            if (!(TickListeners.Get(map, "MapLayers") is IEnumerable layers)) return null;
            foreach (object layer in layers)
                if (layer != null && layer.GetType().Name == "WaypointMapLayer") { marks = TickListeners.Get(layer, "Waypoints") as IList; return marks == null ? null : layer; }
            return null;
        }

        public static List<Mark> Marks(ICoreServerAPI sapi)
        {
            if (MarkLayer(sapi, out IList list) == null) return null;
            var marks = new List<Mark>();
            foreach (object w in list)
                if (w != null) marks.Add(new Mark { Self = w, Owner = TickListeners.Get(w, "OwningPlayerUid") as string, Title = TickListeners.Get(w, "Title") as string ?? "", Icon = TickListeners.Get(w, "Icon") as string ?? "",
                    Group = TickListeners.Get(w, "OwningPlayerGroupId") is int g ? g : -1, At = TickListeners.Get(w, "Position") as Vec3d ?? new Vec3d() });
            return marks;
        }

        /// <summary>Marks nobody can see: their player isn't one this server knows, and no group of players that exists shares them.</summary>
        public static List<Mark> Ownerless(ICoreServerAPI sapi, IEnumerable<Mark> marks)
        {
            bool Known(string uid)
            {
                if (string.IsNullOrEmpty(uid)) return false;
                try { if (sapi.PlayerData.GetPlayerDataByUid(uid) != null) return true; } catch { }
                try { return sapi.World.AllPlayers.Any(p => p?.PlayerUID == uid); } catch { return true; }
            }
            bool Shared(int group)
            {
                try { return sapi.Groups.PlayerGroupsById.ContainsKey(group); } catch { return true; }
            }
            var known = new Dictionary<string, bool>(StringComparer.Ordinal);
            return marks.Where(m =>
            {
                string uid = m.Owner ?? "";
                if (!known.TryGetValue(uid, out bool yes)) known[uid] = yes = Known(uid);
                return !yes && !Shared(m.Group);
            }).ToList();
        }

        /// <summary>This many marks of one player with the same title on the same spot were made by code, not by hand.</summary>
        public const int Copies = 5;

        /// <summary>Marks there are many of: each list is one player's marks with the same title on the same block, the first of them the one to keep.</summary>
        public static List<List<Mark>> Copied(IEnumerable<Mark> marks) =>
            marks.GroupBy(m => (m.Owner ?? "", m.Group, m.Title, (int)Math.Floor(m.At.X), (int)Math.Floor(m.At.Y), (int)Math.Floor(m.At.Z))).Where(g => g.Count() >= Copies).Select(g => g.ToList()).ToList();

        public static void MarksCheck(DoctorContext x, bool full)
        {
            if (!(x.Api is ICoreServerAPI sapi)) return;
            List<Mark> marks = Marks(sapi);
            if (marks == null) { if (full) x.Info(x.T("marks-none")); return; }
            string MarkText(Mark m) => x.T("marks-one", string.IsNullOrWhiteSpace(m.Title) ? "-" : DoctorReport.Safe(m.Title), PlaceText(x, m.At.X, m.At.Y, m.At.Z, 0));
            List<Mark> lost = Ownerless(sapi, marks);
            if (lost.Count > 0)
            {
                x.Warn(x.T("marks-lost", lost.Count, lost.Select(m => m.Owner ?? "").Distinct().Count()));
                foreach (Mark m in lost.Take(8)) x.Detail(MarkText(m));
                if (lost.Count > 8) x.Detail(x.T("leaks-more", lost.Count - 8));
                x.Explain(x.T("marks-lost-why"));
                x.Advice(x.T("marks-lost-advice"));
                x.FixButton(FixMarks, "lost", x.T("btn-move-marks", lost.Count));
            }
            var copied = Copied(marks.Except(lost));
            if (copied.Count > 0)
            {
                int extra = copied.Sum(c => c.Count - 1);
                x.Warn(x.T("marks-copies", copied.Sum(c => c.Count), copied.Count));
                foreach (var c in copied.OrderByDescending(c => c.Count).Take(8)) x.Detail(c.Count + "×  " + MarkText(c[0]));
                x.Explain(x.T("marks-copies-why"));
                x.Advice(x.T("marks-copies-advice"));
                x.FixButton(FixMarks, "copies", x.T("btn-move-copies", extra));
            }
            if (lost.Count == 0 && copied.Count == 0 && Listed(x, full)) x.Ok(x.T("marks-ok", marks.Count));
        }

        /// <summary>The fix: the marks written to the backups folder, taken off the server's map, and everybody's map sent again.</summary>
        public static string MoveMarks(DoctorFixContext x)
        {
            if (!(x.Api is ICoreServerAPI sapi)) return x.Failed("server only");
            object layer = MarkLayer(sapi, out IList list);
            if (layer == null) return x.Failed(x.T("marks-none"));
            List<Mark> marks = Marks(sapi), lost = Ownerless(sapi, marks);
            string which = (x.Argument ?? "").Trim();
            var move = which == "lost" ? lost : which == "copies" ? Copied(marks.Except(lost)).SelectMany(c => c.Skip(1)).ToList() : null;
            if (move == null || move.Count == 0) return x.Failed(x.T("fix-marks-nothing"));
            var kept = new JArray(move.Select(m => new JObject
            {
                ["title"] = m.Title, ["x"] = m.At.X, ["y"] = m.At.Y, ["z"] = m.At.Z, ["icon"] = m.Icon, ["owner"] = m.Owner, ["group"] = m.Group,
                ["text"] = TickListeners.Get(m.Self, "Text") as string, ["color"] = TickListeners.Get(m.Self, "Color") is int c ? c : 0, ["pinned"] = TickListeners.Get(m.Self, "Pinned") is bool p && p
            }).Cast<object>().ToArray());
            // The file first: nothing leaves the map before it is written.
            string folder = BuiltInFixes.Backups(x);
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "map-marks-" + which + ".json");
            File.WriteAllText(file, kept.ToString(Formatting.Indented));
            var gone = new HashSet<object>(move.Select(m => m.Self), ReferenceEqualityComparer.Instance);
            for (int i = list.Count - 1; i >= 0; i--) if (list[i] != null && gone.Contains(list[i])) list.RemoveAt(i);
            int sent = 0;
            var send = layer.GetType().GetMethod("ResendWaypoints", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            foreach (IPlayer p in sapi.World.AllOnlinePlayers) { try { if (send != null && p is IServerPlayer) { send.Invoke(layer, new object[] { p }); sent++; } } catch { } }
            return x.T("fix-marks-done", move.Count, Anonymise.Short(file), list.Count);
        }

        // ---------------------------------------------------------------- 6. translations with other places for values

        public static void PlacesCheck(DoctorContext x, bool full, string onlyMod = null)
        {
            var all = LangPlaces.Of(x.Ev?.Mods ?? x.Doctor.Snapshot()).Where(p => (onlyMod == null || p.Mod == onlyMod) && Mine(x, p.Mod)).ToList();
            foreach (var g in all.GroupBy(p => p.Mod))
            {
                // A value that is only missing is a slip; one the game has no value for is an error each time it is shown.
                string title = x.T("places-title", x.ModName(g.Key), g.Count());
                if (g.Any(p => p.Extra.Count > 0)) x.Warn(title); else x.Info(title);
                x.About(g.Key);
                string Numbers(List<int> n) => string.Join(" ", n.Select(i => "{" + i + "}"));
                int most = full || onlyMod != null ? 60 : 10;
                foreach (PlaceProblem p in g.OrderByDescending(p => p.Extra.Count).ThenBy(p => p.Gap ? 1 : 0).ThenBy(p => p.Language, StringComparer.Ordinal).Take(most))
                    x.Detail(p.Gap ? x.T("places-gap", p.Key, Numbers(p.Missing)) : p.Extra.Count > 0 && p.Missing.Count > 0 ? x.T("places-both", p.Key, p.Language, Numbers(p.Extra), Numbers(p.Missing))
                        : p.Extra.Count > 0 ? x.T("places-extra", p.Key, p.Language, Numbers(p.Extra)) : x.T("places-missing", p.Key, p.Language, Numbers(p.Missing)));
                if (g.Count() > most) x.Detail(x.T("leaks-more", g.Count() - most));
                x.Explain(x.T("places-why", "{0}", "{1}"));
                x.Advice(x.T("places-advice"));
            }
            if (all.Count == 0 && onlyMod == null && Listed(x, full)) x.Ok(x.T("places-ok"));
        }

        // ---------------------------------------------------------------- 7. saving when the world closes

        public static void SaveOnCloseCheck(DoctorContext x, bool full, string onlyMod = null)
        {
            ModSnapshot mods = x.Ev?.Mods ?? x.Doctor.Snapshot();
            List<Delegate> handlers = SaveOnClose.Handlers(x.Api, mods, out bool readable);
            if (!readable) return;
            var found = SaveOnClose.Find(handlers, mods).Where(l => onlyMod == null || l.Mod == onlyMod).ToList();
            foreach (var g in found.GroupBy(l => l.Mod))
            {
                x.Info(x.T("close-title", x.ModName(g.Key)));
                x.About(g.Key);
                foreach (CloseLoss l in g.Take(6)) x.Detail(l.Fields.Count > 0 ? x.T("close-fields", l.Handler, l.Dispose, string.Join(", ", l.Fields.Take(8))) : x.T("close-stops", l.Handler, l.Dispose));
                x.Explain(x.T("close-why"));
                x.Explain(x.T("close-normal"));
                x.Advice(x.T("close-advice", x.ModName(g.Key)));
            }
            if (found.Count == 0 && onlyMod == null && Listed(x, full)) x.Ok(x.T("close-ok", handlers.Count));
        }

        // ---------------------------------------------------------------- 8. creative tabs on both sides

        public static void TabsCheck(DoctorContext x, bool full)
        {
            if (x.Side != EnumAppSide.Server) return;
            TabPrint player = x.Doctor.TabsOf(x.Player);
            if (player == null) { if (full) x.Info(x.T("tabs-nobody")); return; }
            TabsCheck(x, full, player, x.Doctor.TabsHere());
        }

        internal static void TabsCheck(DoctorContext x, bool full, TabPrint player, TabPrint server)
        {
            var found = TabPrint.Compare(player, server);
            foreach (TabPrint.Difference d in found.Take(8))
            {
                if (d.TabRow) { x.Problem(d.OnlyOrder ? x.T("tabs-row-order", d.Tab) : x.T("tabs-row", d.Tab)); }
                else
                {
                    x.Problem(d.OnlyOrder ? x.T("tabs-order", d.Tab) : x.T("tabs-things", d.Tab, d.Player, d.Server));
                    var mods = d.Domains.Where(m => !ModSnapshot.IsGameMod(m)).ToList();
                    if (d.Domains.Count > 0) x.Detail(x.T("tabs-whose", string.Join(", ", d.Domains.Select(m => ModSnapshot.IsGameMod(m) ? x.T("the-game") : x.ModName(m)).Take(8))));
                    if (mods.Count > 0 && mods.Count <= 4) x.About(mods.ToArray());
                }
                x.Explain(x.T("tabs-why"));
                x.Advice(x.T("tabs-advice"));
            }
            if (found.Count == 0 && Listed(x, full)) x.Ok(x.T("tabs-ok", server?.Tabs?.Length ?? 0));
        }
    }
}
