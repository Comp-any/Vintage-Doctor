using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>
    /// The world beyond its save: which mod keeps which dimension, and whether new land is being made as it should be
    /// (the parts of world generation that failed to start, structures the game can't place or places wrongly, maps
    /// that lead nowhere, story locations that found no room).
    /// </summary>
    public static partial class Checks
    {
        // ---------------------------------------------------------------- dimensions

        /// <summary>Which mod keeps which dimension, and whether two of them, or a mod and the game, share a number.</summary>
        public static void DimensionNumbers(DoctorContext x, bool full, string onlyMod = null)
        {
            if (!(x.Api is ICoreServerAPI sapi)) return;
            DimensionCards(x, full, onlyMod, x.Doctor.DimensionClaims(), DimensionUse.InUse(sapi));
        }

        /// <summary>The cards for these claims and this use (apart from where they come from, so the self-test can make them up).</summary>
        public static void DimensionCards(DoctorContext x, bool full, string onlyMod, List<DimensionClaim> claims, Dictionary<int, DimensionUse.Loaded> use)
        {
            bool Wanted(IEnumerable<string> mods) => onlyMod == null || mods.Any(m => string.Equals(m, onlyMod, StringComparison.OrdinalIgnoreCase));
            int found = NumberCards(x, onlyMod, claims, use);
            var byNumber = claims.GroupBy(c => c.Dimension).OrderBy(g => g.Key).ToList();
            foreach (var g in byNumber)
            {
                var mods = g.Select(c => c.ModId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (!Wanted(mods)) continue;
                var names = mods.Select(x.ModName).ToList();
                bool games = DimensionUse.IsGames(g.Key);
                if (!games && mods.Count < 2) continue;
                found++;
                if (games) x.Problem(x.T("dim-games", NameList(x, names), g.Key, g.Key == Dimensions.MiniDimensions ? x.T("dim-games-mini") : x.T("dim-games-alt")));
                else x.Problem(x.T("dim-clash", NameList(x, names), g.Key));
                x.About(mods.ToArray());
                foreach (DimensionClaim c in g.Where(c => !string.IsNullOrWhiteSpace(c.What))) x.Detail(x.T("dim-what", x.ModName(c.ModId), c.What));
                if (use != null && use.TryGetValue(g.Key, out DimensionUse.Loaded there) && there.Chunks + there.Entities > 0)
                {
                    x.Detail(x.T("dim-loaded", there.Chunks, there.Entities));
                    if (there.Players.Count > 0) x.Detail(x.T("dim-players", string.Join(", ", there.Players)));
                }
                x.Explain(games ? x.T("dim-games-why") : x.T("dim-clash-why"));
                x.Advice(x.T("dim-clash-advice"));
                if (onlyMod == null) foreach (string id in mods.Take(3)) ModButtons(x, id, false);
            }
            if (onlyMod != null)
            {
                // On a mod's own page: the numbers it keeps, when nothing is wrong with them.
                var its = byNumber.Where(g => !DimensionUse.IsGames(g.Key) && g.Select(c => c.ModId).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1
                    && string.Equals(g.First().ModId, onlyMod, StringComparison.OrdinalIgnoreCase)).Select(g => g.Key).ToList();
                if (its.Count > 0) x.Info(x.T("dim-mod", string.Join(", ", its)));
                return;
            }

            // Land or creatures in a dimension no mod has said is theirs: the doctor can't tell who shares it.
            var claimed = new HashSet<int>(claims.Select(c => c.Dimension));
            if (use != null)
                foreach (var kv in use.OrderBy(kv => kv.Key))
                {
                    if (DimensionUse.IsGames(kv.Key) || kv.Key < 0 || kv.Key >= SavedLand.Numbers || claimed.Contains(kv.Key) || kv.Value.Chunks + kv.Value.Entities == 0) continue;
                    found++;
                    x.Info(x.T("dim-unclaimed", kv.Key, kv.Value.Chunks, kv.Value.Entities));
                    if (kv.Value.Players.Count > 0) x.Detail(x.T("dim-players", string.Join(", ", kv.Value.Players)));
                    x.Explain(x.T("dim-unclaimed-why"));
                }
            if (found > 0 || !Listed(x, full)) return;
            if (byNumber.Count == 0) { x.Ok(x.T("dim-none")); return; }
            x.Ok(x.T("dim-ok", byNumber.Count, string.Join(", ", byNumber.Select(g => g.Key + " " + x.ModName(g.First().ModId)))));
            if (!full) return;
            foreach (var g in byNumber)
            {
                DimensionClaim c = g.First();
                DimensionUse.Loaded there = null;
                use?.TryGetValue(g.Key, out there);
                x.Detail(g.Key + ": " + x.ModName(c.ModId) + (string.IsNullOrWhiteSpace(c.What) ? "" : " (" + c.What + ")") + (there != null && there.Chunks + there.Entities > 0 ? ". " + x.T("dim-loaded", there.Chunks, there.Entities) : ""));
            }
        }

        // ---------------------------------------------------------------- making new land

        static readonly object worldGenGate = new object();
        static WorldGenScan worldGenScan;
        static WorldGenSource worldGenSource;

        /// <summary>The mods' world generation files, read once and remembered; the structures themselves are looked into a little more each time until all are done.</summary>
        public static WorldGenScan WorldGenFiles(ICoreAPI api, int budgetMs = 250, System.Func<string, string, string> owner = null)
        {
            lock (worldGenGate)
            {
                if (worldGenScan == null)
                {
                    worldGenSource = WorldGenSource.Of(api);
                    worldGenSource.Owner = owner;
                    worldGenScan = WorldGenScan.Read(worldGenSource);
                }
                if (!worldGenScan.SchematicsDone) worldGenScan.ReadSchematics(worldGenSource, budgetMs);
                return worldGenScan;
            }
        }

        /// <summary>What was remembered about a world's files belongs to that world's mods: dropped when the world closes.</summary>
        public static void ForgetWorld()
        {
            DimensionUse.ForgetSeen();
            MissingDrops.Forget();
            lock (worldGenGate) { worldGenScan = null; worldGenSource = null; }
            lock (patchGate) patchTargets = null;
        }

        /// <summary>What the game itself holds once the world has started, asked without tying the doctor to the game's world generation code.</summary>
        public sealed class WorldGenState
        {
            /// <summary>The game began reading the mods' structures and never finished (null: can't tell, or this world isn't made the standard way).</summary>
            public bool? StructuresUnread;
            /// <summary>Story locations the game tried to add to this world and couldn't.</summary>
            public List<string> MissingStory = new List<string>();
            /// <summary>The game's story locations could be asked for those it couldn't place.</summary>
            public bool StoryAsked;

            public static WorldGenState Of(ICoreServerAPI sapi)
            {
                var state = new WorldGenState();
                const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                try
                {
                    if (string.Equals(sapi.WorldManager.SaveGame?.WorldType, "standard", StringComparison.OrdinalIgnoreCase))
                    {
                        object gen = sapi.ModLoader.GetModSystem("Vintagestory.ServerMods.GenStructures");
                        object scfg = gen?.GetType().GetField("scfg", any)?.GetValue(gen);
                        FieldInfo structures = scfg?.GetType().GetField("Structures", any);
                        if (structures != null) state.StructuresUnread = structures.GetValue(scfg) == null;
                    }
                }
                catch { }
                try
                {
                    object story = sapi.ModLoader.GetModSystem("Vintagestory.GameContent.GenStoryStructures");
                    if (story != null && story.GetType().GetField("Structures", any)?.GetValue(story) != null
                        && story.GetType().GetMethod("GetMissingStructures", Type.EmptyTypes)?.Invoke(story, null) is IEnumerable<string> missing)
                    {
                        state.MissingStory = missing.ToList();
                        state.StoryAsked = true;
                    }
                }
                catch { }
                return state;
            }
        }

        /// <summary>Whether new land is made as it should be: on the world's page, the check-up, and (what is about it) a mod's own page.</summary>
        public static void WorldGen(DoctorContext x, bool full, string onlyMod = null)
        {
            if (!(x.Api is ICoreServerAPI sapi)) return;
            Dictionary<string, string> foreign = ForeignWorldGen(x);
            WorldGenScan scan = WorldGenFiles(sapi, 250, (domain, path) => foreign.TryGetValue(domain + ":" + path, out string id) ? id : null);
            var deadMaps = new List<(string item, string name, string wants)>();
            try
            {
                foreach (Item item in sapi.World.Items)
                {
                    if (item?.Code == null || item.IsMissing || !(item.Attributes?["locatorProps"]?.Token is JObject props)) continue;
                    string wants = props.GetValue("schematiccode", StringComparison.OrdinalIgnoreCase)?.ToString();
                    if (string.IsNullOrEmpty(wants)) continue;
                    string name = null;
                    try { name = item.GetHeldItemName(new ItemStack(item)); } catch { }
                    deadMaps.Add((item.Code.ToString(), name, wants));
                }
            }
            catch { }
            WorldGenSource src;
            lock (worldGenGate) src = worldGenSource;
            WorldGenCards(x, full, onlyMod, scan, x.Ev?.Log, x.Ev?.WorldGenLog, WorldGenState.Of(sapi), deadMaps, src);
            // How long it takes, when that has been measured (on the world's own page: with the button that measures it).
            LandSpeed(x, full, onlyMod);
        }

        /// <summary>
        /// World generation files a mod ships under another name than its own ("game:worldgen/schematics/x.json" for a
        /// file in the mod's assets/game folder), each with the mod it came with.
        /// </summary>
        static Dictionary<string, string> ForeignWorldGen(DoctorContext x)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                foreach (ModFile f in LoadedFiles(x))
                    foreach (string asset in f.ForeignAssets)
                    {
                        int colon = asset.IndexOf(':');
                        if (colon > 0 && string.CompareOrdinal(asset, colon + 1, "worldgen/", 0, 9) == 0) map[asset] = f.ModId;
                    }
            }
            catch { }
            return map;
        }

        /// <summary>A structure the game placed, as it recorded it in the map.</summary>
        public sealed class PlacedStructure
        {
            /// <summary>The structure's file as the game names it ("game:witch-hut1.json"), its group, and the group's kind.</summary>
            public string File, Group, Kind;
            /// <summary>The mod the file came with; null for the game's own.</summary>
            public string Mod;
            /// <summary>A story location rather than one structure (File is its name).</summary>
            public bool Story;
        }

        /// <summary>
        /// The structures a place in the world is inside, from what the game recorded when it placed them (each map
        /// region keeps the list: the file, the group and the room it takes up) and from the story locations.
        /// </summary>
        public static List<PlacedStructure> StructuresAt(ICoreServerAPI sapi, BlockPos pos, Dictionary<string, string> foreign = null)
        {
            var list = new List<PlacedStructure>();
            if (pos == null || pos.dimension != 0) return list;
            try
            {
                int size = sapi.WorldManager.RegionSize;
                int rx = pos.X / size, rz = pos.Z / size;
                // A structure across a region's edge is on one of the two lists: the neighbours are looked through too.
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        IMapRegion region = sapi.World.BlockAccessor.GetMapRegion(rx + dx, rz + dz);
                        if (region?.GeneratedStructures == null) continue;
                        foreach (GeneratedStructure s in region.GeneratedStructures.ToArray())
                        {
                            if (s?.Location == null || s.Code == null || !s.Location.Contains(pos.X, pos.Y, pos.Z)) continue;
                            int slash = s.Code.LastIndexOf('/');
                            string file = slash > 0 ? s.Code.Substring(0, slash) : s.Code, group = slash > 0 ? s.Code.Substring(slash + 1) : "";
                            if (list.Any(p => p.File == file && p.Group == group)) continue;
                            string mod = DomainOf(file);
                            // A file under the game's name that a mod ships: the name it was recorded by has no folders, so the end of the path is what is matched.
                            string name = file.Substring(file.IndexOf(':') + 1);
                            if (foreign != null)
                                foreach (var kv in foreign)
                                    if (DomainOf(kv.Key) == mod && kv.Key.EndsWith("/" + name, StringComparison.Ordinal)) { mod = kv.Value; break; }
                            list.Add(new PlacedStructure { File = file, Group = group, Kind = s.Group, Mod = ModSnapshot.IsGameMod(mod) ? null : mod });
                        }
                    }
            }
            catch { }
            try
            {
                const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                object story = sapi.ModLoader.GetModSystem("Vintagestory.GameContent.GenStoryStructures");
                if (story?.GetType().GetField("Structures", any)?.GetValue(story) is System.Collections.IEnumerable places)
                    foreach (object place in places)
                    {
                        object where = place?.GetType().GetProperty("Value")?.GetValue(place);
                        object its = where?.GetType().GetField("Location", any)?.GetValue(where) ?? where?.GetType().GetProperty("Location", any)?.GetValue(where);
                        if (its is Cuboidi room && room.Contains(pos.X, pos.Y, pos.Z))
                            list.Add(new PlacedStructure { File = place.GetType().GetProperty("Key")?.GetValue(place) as string ?? "?", Story = true });
                    }
            }
            catch { }
            return list;
        }

        /// <summary>On a block's page: the structure it is part of, and the mod that structure came with.</summary>
        public static void StructureHere(DoctorContext x, BlockPos pos)
        {
            if (!(x.Api is ICoreServerAPI sapi)) return;
            foreach (PlacedStructure s in StructuresAt(sapi, pos, ForeignWorldGen(x)).Take(4))
            {
                if (s.Story) { x.Info(x.T("block-structure-story", s.File)); continue; }
                x.Info(x.T("block-structure", s.File, s.Group, s.Mod != null ? x.ModName(s.Mod) : x.T("the-game")));
                if (s.Mod != null) { x.About(s.Mod); ModButtons(x, s.Mod, false); }
            }
        }

        static string SystemName(DoctorContext x, string shortSystem)
        {
            switch (shortSystem)
            {
                case WorldGenScan.StructuresSystem: return x.T("wg-sys-structures");
                case WorldGenScan.StorySystem: return x.T("wg-sys-story");
                default: return shortSystem;
            }
        }

        static string SystemWhy(DoctorContext x, string shortSystem)
        {
            switch (shortSystem)
            {
                case WorldGenScan.StructuresSystem: return x.T("wg-failed-structures-why");
                case WorldGenScan.StorySystem: return x.T("wg-failed-story-why");
                default: return x.T("wg-failed-other-why");
            }
        }

        static string Parts(IEnumerable<string> parts) => string.Join(", ", parts.Select(p => "'" + p + "'"));

        /// <summary>
        /// The cards, from what was read (the mods' files, the log, the land-making log, the game's own state and the
        /// maps there are): apart from where those come from, so the self-test can make them up.
        /// </summary>
        public static void WorldGenCards(DoctorContext x, bool full, string onlyMod, WorldGenScan scan, LogScan log, WorldGenErrors landLog, WorldGenState state,
            List<(string item, string name, string wants)> maps, WorldGenSource src)
        {
            bool Wanted(string mod) => onlyMod == null || string.Equals(mod, onlyMod, StringComparison.OrdinalIgnoreCase);
            int shown = full ? 20 : 4, found = 0;
            scan ??= new WorldGenScan();
            ModSnapshot mods = x.Ev?.Mods;

            // ---- a part of world generation that failed to start, and the file that did it
            var failures = log?.WorldGenFailures ?? new List<WorldGenFailure>();
            var explained = new HashSet<WorldGenScan.BrokenFile>();
            // A story location that can't be set up stops all of them: the game doesn't carry on past it.
            var storyFatal = scan.GroupFaults.Where(f => f.Story && !f.NeverPlaced).ToList();
            bool storyExplained = false;
            var failedBy = new List<string>();   // the mods a part's failure was told to: what follows from it is theirs too
            foreach (WorldGenFailure f in failures)
            {
                string sys = f.ShortSystem;
                var because = scan.BrokenFiles.Where(b => b.System == sys).ToList();
                var locations = sys == WorldGenScan.StorySystem ? storyFatal : new List<WorldGenScan.GroupFault>();
                string owner = null;
                try { owner = mods?.ModOfType(f.System); } catch { }
                if (owner != null && ModSnapshot.IsGameMod(owner)) owner = null;
                var about = because.Select(b => b.Domain).Concat(locations.Select(l => l.Domain)).Concat(owner != null ? new[] { owner } : new string[0]).Distinct().ToList();
                foreach (string id in about) if (!failedBy.Contains(id)) failedBy.Add(id);
                if (onlyMod != null && !about.Any(Wanted)) continue;
                found++;
                x.Problem(x.T("wg-failed", SystemName(x, sys)));
                x.About(about.Count > 0 ? about.ToArray() : new[] { DoctorReport.GameSection });
                x.Detail(f.System + (string.IsNullOrEmpty(f.Error) ? "" : ": " + LogScan.Shorten(f.Error, 300)));
                foreach (WorldGenScan.BrokenFile b in because)
                {
                    explained.Add(b);
                    x.Detail(x.T("wg-failed-because", x.ModName(b.Domain), b.Path, Parts(b.Lacks)));
                }
                foreach (WorldGenScan.GroupFault l in locations.Take(shown)) x.Detail(x.T("wg-story-of", x.ModName(l.Domain), GroupFaultWords(x, l)));
                if (locations.Count > 0) storyExplained = true;
                if (because.Count > 0) x.Explain(x.T("wg-failed-because-why"));
                if (locations.Count > 0) x.Explain(x.T("wg-story-broken-why"));
                if (because.Count == 0 && locations.Count == 0)
                {
                    foreach (string frame in f.Stack.Take(full ? 6 : 3)) x.Detail(LogScan.Shorten(Anonymise.Line(frame), 220), 2);
                    if (owner != null) x.Detail(x.T("wg-failed-mod", x.ModName(owner)));
                    string why = Why(x, f.Error, f.Stack);
                    if (why != null) x.Explain(why);
                }
                x.Explain(SystemWhy(x, sys));
                if (about.Count > 0) x.Advice(x.T("wg-failed-advice-mod", NameList(x, about.Select(x.ModName).ToList())));
                else x.Advice(x.T("wg-failed-advice"));
                if (onlyMod == null) foreach (string id in about.Take(3)) if (mods != null && mods.Has(id)) ModButtons(x, id, true);
            }
            // A file that will do it, where the log doesn't show that it has (another kind of world, or a log too long to read whole).
            foreach (WorldGenScan.BrokenFile b in scan.BrokenFiles)
            {
                if (explained.Contains(b) || !Wanted(b.Domain)) continue;
                found++;
                x.Problem(x.T("wg-file-broken", x.ModName(b.Domain), SystemName(x, b.System), b.Path, Parts(b.Lacks)));
                x.About(b.Domain);
                x.Explain(x.T("wg-failed-because-why"));
                x.Explain(SystemWhy(x, b.System));
                x.Advice(x.T("wg-failed-advice-mod", x.ModName(b.Domain)));
                if (onlyMod == null && mods != null && mods.Has(b.Domain)) ModButtons(x, b.Domain, true);
            }
            // A story location that will do the same, where the log doesn't show that it has.
            if (!storyExplained)
                foreach (var g in storyFatal.GroupBy(f => f.Domain))
                {
                    if (!Wanted(g.Key)) continue;
                    found++;
                    x.Problem(x.T("wg-story-broken", x.ModName(g.Key), g.Select(f => f.Code).Distinct().Count()));
                    x.About(g.Key);
                    foreach (WorldGenScan.GroupFault f in g.Take(shown)) x.Detail(GroupFaultWords(x, f));
                    x.Explain(x.T("wg-story-broken-why"));
                    x.Explain(SystemWhy(x, WorldGenScan.StorySystem));
                    x.Advice(x.T("wg-failed-advice-mod", x.ModName(g.Key)));
                    if (onlyMod == null && mods != null && mods.Has(g.Key)) ModButtons(x, g.Key, true);
                }
            // A story location the game can set up and never place.
            foreach (var g in scan.GroupFaults.Where(f => f.Story && f.NeverPlaced).GroupBy(f => f.Domain))
            {
                if (!Wanted(g.Key)) continue;
                found++;
                x.Warn(x.T("wg-story-lost", x.ModName(g.Key), g.Count()));
                x.About(g.Key);
                foreach (WorldGenScan.GroupFault f in g.Take(shown))
                    x.Detail(f.Kind == "latedepend" ? x.T("wg-story-latedepend", f.Code, f.What) : string.IsNullOrEmpty(f.What) ? x.T("wg-story-nodepend-none", f.Code) : x.T("wg-story-nodepend", f.Code, f.What));
                x.Explain(x.T("wg-story-lost-why"));
                if (onlyMod == null && mods != null && mods.Has(g.Key)) ModButtons(x, g.Key, false);
            }
            bool structuresFailed = failures.Any(f => f.ShortSystem == WorldGenScan.StructuresSystem);
            if (onlyMod == null && state?.StructuresUnread == true && !structuresFailed)
            {
                found++;
                x.Problem(x.T("wg-nostructures"));
                x.About(DoctorReport.GameSection);
                x.Explain(SystemWhy(x, WorldGenScan.StructuresSystem));
                x.Advice(x.T("wg-failed-advice"));
            }

            // ---- land being made with errors (server-worldgen.log)
            if (landLog != null && landLog.Kinds.Count > 0)
            {
                // What follows from a part that failed to start is one thing, however many places in the game's code trip over it.
                bool Follows(WorldGenErrors.Kind k) => k.Mod == null && failures.Any(f => k.Stack.Any(s => s.Contains(f.ShortSystem + ".")));
                foreach (var g in landLog.Kinds.Where(Follows).GroupBy(k => k.Pass))
                {
                    if (onlyMod != null && !failedBy.Any(Wanted)) continue;
                    found++;
                    WorldGenErrors.Kind most = g.OrderByDescending(k => k.Count).First();
                    x.Problem(x.T("wg-chunk-errors", g.Sum(k => k.Count), PassWords(x, g.Key)));
                    x.About(failedBy.Count > 0 ? failedBy.ToArray() : new[] { DoctorReport.GameSection });
                    if (!string.IsNullOrEmpty(most.Error)) x.Detail(LogScan.Shorten(most.Error, 300));
                    foreach (string frame in most.Stack.Take(full ? 4 : 2)) x.Detail(LogScan.Shorten(Anonymise.Line(frame), 220), 2);
                    x.Detail(x.T("wg-chunk-errors-follow"));
                    x.Detail(x.T("wg-chunk-errors-where", g.First().Column));
                    if (landLog.Truncated) x.Detail(x.T("wg-chunk-errors-more"));
                    x.Explain(x.T("wg-chunk-errors-why"));
                }
                foreach (WorldGenErrors.Kind k in landLog.Kinds.Where(k => !Follows(k)).OrderByDescending(k => k.Count).Take(full ? 8 : 2))
                {
                    if (onlyMod != null && !Wanted(k.Mod)) continue;
                    found++;
                    x.Problem(x.T("wg-chunk-errors", k.Count, PassWords(x, k.Pass)));
                    x.About(k.Mod ?? DoctorReport.GameSection);
                    if (!string.IsNullOrEmpty(k.Error)) x.Detail(LogScan.Shorten(k.Error, 300));
                    foreach (string frame in k.Stack.Take(full ? 5 : 2)) x.Detail(LogScan.Shorten(Anonymise.Line(frame), 220), 2);
                    if (k.Mod != null) x.Detail(x.T("wg-chunk-errors-mod", x.ModName(k.Mod)));
                    if (k.Bare) x.Detail(x.T("wg-chunk-errors-bare"));
                    x.Detail(x.T("wg-chunk-errors-where", k.Column));
                    if (landLog.Truncated) x.Detail(x.T("wg-chunk-errors-more"));
                    x.Explain(x.T("wg-chunk-errors-why"));
                    if (onlyMod == null && k.Mod != null && mods != null && mods.Has(k.Mod)) ModButtons(x, k.Mod, true);
                }
            }

            // ---- groups of structures the game can't set up
            var named = new HashSet<string>(StringComparer.Ordinal);
            foreach (var g in scan.GroupFaults.Where(f => !f.Story).GroupBy(f => f.Domain))
            {
                if (!Wanted(g.Key)) continue;
                found++;
                var codes = g.Select(f => f.Code).Distinct().ToList();
                foreach (string c in codes) named.Add(c);
                x.Warn(x.T("wg-groups", x.ModName(g.Key), codes.Count));
                x.About(g.Key);
                bool hint = false;
                foreach (WorldGenScan.GroupFault f in g.Take(shown))
                {
                    x.Detail(GroupFaultWords(x, f));
                    // The same name with "game:" in front would have been found: the commonest slip.
                    string own = g.Key + ":";
                    if ((f.Kind == "nolayer" || f.Kind == "noinside") && f.What.StartsWith(own, StringComparison.Ordinal) && src?.BlockExists != null && src.BlockExists("game:" + f.What.Substring(own.Length)))
                    {
                        hint = true;
                        x.Detail(x.T("wg-group-hint", f.What.Substring(own.Length)), 2);
                    }
                }
                if (g.Count() > shown) x.Detail(x.T("more-lines", g.Count() - shown));
                x.Explain(x.T("wg-groups-why"));
                if (hint) x.Explain(x.T("wg-groups-names"));
                if (onlyMod == null && mods != null && mods.Has(g.Key)) ModButtons(x, g.Key, false);
            }
            // What the game itself gave up on and the files don't explain.
            if (log != null)
                foreach (var (code, error) in log.StructureFailures)
                {
                    if (named.Contains(code)) continue;
                    string owner = scan.GroupDomains.TryGetValue(code, out List<string> who) ? who.FirstOrDefault(d => d != "game") : null;
                    if (onlyMod != null && !Wanted(owner)) continue;
                    found++;
                    x.Warn(owner != null ? x.T("wg-group-log", x.ModName(owner), code) : x.T("wg-group-log-nomod", code));
                    x.About(owner ?? DoctorReport.GameSection);
                    if (!string.IsNullOrEmpty(error)) x.Detail(LogScan.Shorten(error, 300));
                    x.Explain(x.T("wg-groups-why"));
                }

            // ---- structures that name blocks and items that don't exist
            foreach (var g in scan.SchematicFaults.GroupBy(f => f.Domain))
            {
                if (!Wanted(g.Key)) continue;
                found++;
                var files = g.ToList();
                var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (WorldGenScan.SchematicFault f in files) foreach (string code in f.Blocks.Concat(f.Items)) counts[code] = counts.TryGetValue(code, out int n) ? n + 1 : 1;
                x.Warn(x.T("wg-blocks", x.ModName(g.Key), files.Count, counts.Count));
                x.About(g.Key);
                var underName = files.Where(f => f.FileDomain != null && f.FileDomain != f.Domain).ToList();
                foreach (var kv in counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(shown)) x.Detail(x.T("wg-blocks-line", kv.Key, kv.Value));
                if (counts.Count > shown) x.Detail(x.T("more-lines", counts.Count - shown));
                var absent = counts.Keys.Select(DomainOf).Where(d => !ModSnapshot.IsGameMod(d) && d != g.Key && (mods == null || !mods.Has(d))).Distinct().ToList();
                if (absent.Count > 0) x.Detail(x.T("wg-blocks-needs", string.Join(", ", absent.Take(8))));
                if (underName.Count > 0) x.Detail(x.T("wg-blocks-undername", underName.Count, string.Join(", ", underName.Take(4).Select(f => f.FileDomain + ":" + f.Path))));
                x.Explain(x.T("wg-blocks-why"));
                if (onlyMod == null && mods != null && mods.Has(g.Key)) ModButtons(x, g.Key, false);
            }
            if (onlyMod == null && !scan.SchematicsDone && Listed(x, full)) x.Line(x.T("wg-blocks-partial", scan.SchematicsRead, scan.SchematicsTotal), DoctorLineStyle.Note);
            // Structures the game went to build and found pieces missing in, that aren't among those above (the game
            // looks into a structure the first time it is about to place it; a mod can also place its own from anywhere).
            if (log != null && log.SchematicLosses.Count > 0 && onlyMod == null)
            {
                var told = new HashSet<string>(scan.SchematicFaults.Select(f => (f.FileDomain ?? f.Domain) + ":" + f.Path), StringComparer.OrdinalIgnoreCase);
                var others = log.SchematicLosses.Where(l => !told.Contains(l.file)).ToList();
                if (others.Count > 0)
                {
                    found++;
                    x.Warn(x.T("wg-built-holes", others.Select(l => l.file).Distinct().Count()));
                    var about = others.Select(l => DomainOf(l.file)).Where(d => !ModSnapshot.IsGameMod(d) && mods != null && mods.Has(d)).Distinct().ToList();
                    x.About(about.Count > 0 ? about.ToArray() : new[] { DoctorReport.GameSection });
                    foreach (var (file, _, affected) in others.Take(shown)) x.Detail(file + ": " + LogScan.Shorten(affected, 200));
                    if (others.Count > shown) x.Detail(x.T("more-lines", others.Count - shown));
                    x.Explain(x.T("wg-blocks-why"));
                }
            }

            // ---- structures placed at a height someone else gave
            foreach (var g in scan.OffsetClashes.GroupBy(c => c.Domain))
            {
                if (!Wanted(g.Key)) continue;
                found++;
                bool placed = g.Any(c => c.HasFile);
                string title = placed ? x.T("wg-offsets", x.ModName(g.Key), g.Count(c => c.HasFile)) : x.T("wg-offsets-unused", x.ModName(g.Key), g.Count());
                if (placed) x.Warn(title); else x.Info(title);
                x.About(g.Key);
                foreach (WorldGenScan.OffsetClash c in g.Take(shown))
                {
                    string whose = ModSnapshot.IsGameMod(c.From) ? x.T("the-game") : x.ModName(c.From);
                    x.Detail(!c.HasFile ? x.T("wg-offset-notown", c.Key, c.Own ?? 0, whose, c.Used)
                        : c.Own.HasValue ? x.T("wg-offset-ignored", c.Key, c.Own.Value, whose, c.Used)
                        : x.T("wg-offset-borrowed", c.Key, c.Used, whose));
                }
                if (g.Count() > shown) x.Detail(x.T("more-lines", g.Count() - shown));
                x.Explain(x.T("wg-offsets-why"));
                if (placed) x.Advice(x.T("wg-offsets-advice"));
            }

            // ---- structures built from another mod's blocks that the mod doesn't say it needs: for its author too
            if (full || onlyMod != null)
                foreach (var kv in scan.BuiltFrom.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    if (!Wanted(kv.Key)) continue;
                    ModEntry entry = mods?.Get(kv.Key);
                    var unsaid = kv.Value.Keys.Where(d => mods != null && mods.Has(d) && (entry == null || !entry.Deps.Any(dep => string.Equals(dep.id, d, StringComparison.OrdinalIgnoreCase))))
                        .OrderBy(d => d, StringComparer.Ordinal).ToList();
                    if (unsaid.Count == 0) continue;
                    x.Info(x.T("wg-builtfrom", x.ModName(kv.Key), NameList(x, unsaid.Select(x.ModName).ToList())));
                    x.About(kv.Key);
                    foreach (string d in unsaid.Take(shown)) x.Detail(x.T("wg-builtfrom-line", x.ModName(d), kv.Value[d]));
                    x.Explain(x.T("wg-builtfrom-why"));
                }

            // ---- a mod's own "how often", which the game doesn't use: for its author, so not on the check-up
            if (full || onlyMod != null)
                foreach (WorldGenScan.IgnoredChance c in scan.IgnoredChances)
                {
                    if (!Wanted(c.Domain)) continue;
                    string own = c.Own.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                    string what = c.Path.EndsWith("villages.json", StringComparison.Ordinal) ? x.T("wg-chance-villages") : x.T("wg-chance-structures");
                    x.Info(c.Games.HasValue ? x.T("wg-chance", x.ModName(c.Domain), own, c.Path, c.Games.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), what)
                        : x.T("wg-chance-unknown", x.ModName(c.Domain), own, c.Path, what));
                    x.About(c.Domain);
                    x.Explain(x.T("wg-chance-why"));
                }

            // ---- maps that lead nowhere
            if (maps != null && scan.Error == null && (scan.GroupDomains.Count > 0 || scan.StoryCodes.Count > 0))
                foreach (var (item, name, wants) in maps)
                {
                    // A map can also name one structure file ("x.json"): those aren't judged here.
                    if (wants.IndexOf('.') >= 0 || scan.GroupDomains.ContainsKey(wants) || scan.StoryCodes.Contains(wants) || scan.VillageCodes.Contains(wants)) continue;
                    string owner = DomainOf(item);
                    if (!Wanted(owner)) continue;
                    found++;
                    x.Warn(x.T("wg-map-dead", string.IsNullOrEmpty(name) ? item : name + " (" + item + ")", wants));
                    x.About(ModSnapshot.IsGameMod(owner) ? DoctorReport.GameSection : owner);
                    x.Explain(x.T("wg-map-dead-why"));
                    if (onlyMod == null && mods != null && mods.Has(owner)) ModButtons(x, owner, false);
                }

            if (onlyMod != null) return;

            // ---- story locations that found no room
            // (Not those a card above has already said can never be placed, with why.)
            var saidAbove = new HashSet<string>(scan.GroupFaults.Where(f => f.Story).Select(f => f.Code), StringComparer.Ordinal);
            var noRoom = state?.MissingStory.Where(code => !saidAbove.Contains(code)).ToList() ?? new List<string>();
            if (noRoom.Count > 0)
            {
                found++;
                x.Warn(x.T("wg-story-missing", noRoom.Count, string.Join(", ", noRoom)));
                x.About(DoctorReport.GameSection);
                x.Explain(x.T("wg-story-missing-why"));
                x.Advice(x.T("wg-story-missing-advice"));
            }

            // ---- plants, ore, rock and trees the game left out because their blocks don't exist
            if (log != null)
            {
                var skipped = log.Issues.Where(i => IsSkippedWorldGen(i.Message)).ToList();
                if (skipped.Count > 0)
                {
                    found++;
                    x.Warn(x.T("wg-skipped", skipped.Sum(i => i.Count)));
                    var about = skipped.Select(i => i.Mod).Where(m => m != null).Distinct().ToList();
                    x.About(about.Count > 0 ? about.ToArray() : new[] { DoctorReport.GameSection });
                    foreach (LogIssue i in skipped.OrderByDescending(i => i.Count).Take(shown)) x.Detail((i.Count > 1 ? "×" + i.Count + " " : "") + LogScan.Shorten(Anonymise.Line(i.Message), 220));
                    if (skipped.Count > shown) x.Detail(x.T("more-lines", skipped.Count - shown));
                    x.Explain(x.T("wg-skipped-why"));
                }
            }

            // ---- names two mods share
            var shared = scan.GroupDomains.Where(kv => kv.Value.Distinct().Count() >= 2).OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
            if (shared.Count > 0)
            {
                x.Info(x.T("wg-codes", shared.Count));
                x.About(shared.SelectMany(kv => kv.Value).Where(d => d != "game").Distinct().ToArray());
                foreach (var kv in shared.Take(shown)) x.Detail(kv.Key + ": " + string.Join(", ", kv.Value.Distinct().Select(d => d == "game" ? x.T("the-game") : x.ModName(d))));
                if (shared.Count > shown) x.Detail(x.T("more-lines", shared.Count - shown));
                x.Explain(x.T("wg-codes-why"));
            }

            if (found == 0 && Listed(x, full))
            {
                if (scan.Error != null) x.Info(x.T("wg-unread", scan.Error));
                else x.Ok(x.T("wg-ok", scan.Groups, scan.SchematicsTotal));
            }
        }

        // ---------------------------------------------------------------- how long making land takes

        /// <summary>What a measured run of making land found: how long a piece takes, and whose code takes the time.</summary>
        public static void LandSpeed(DoctorContext x, bool full, string onlyMod = null)
        {
            if (!(x.Api is ICoreServerAPI)) return;
            LandWatch land = x.Doctor.Land;
            if (land == null) return;
            LandCards(x, full, onlyMod, land.Last, land.Running, land.Error);
        }

        /// <summary>One of the game's passes in making land, in plain words; null for a name the doctor doesn't know.</summary>
        static string PassPlain(DoctorContext x, string pass)
        {
            switch (pass)
            {
                case "Terrain": return x.T("land-pass-terrain");
                case "TerrainFeatures": return x.T("land-pass-features");
                case "Vegetation": return x.T("land-pass-plants");
                case "NeighbourSunLightFlood": return x.T("land-pass-light");
                case "PreDone": return x.T("land-pass-last");
                default: return null;
            }
        }

        /// <summary>The same with the game's own name after it, as the game's errors have it: "structures and caves (TerrainFeatures)".</summary>
        static string PassWords(DoctorContext x, string pass)
        {
            string plain = PassPlain(x, pass);
            return plain == null ? pass ?? "?" : plain + " (" + pass + ")";
        }

        static string PassName(DoctorContext x, LandWatch.Step s)
        {
            if (s.Kind == "mapchunk") return x.T("land-pass-map");
            if (s.Kind == "region") return x.T("land-pass-region");
            return PassPlain(x, s.Pass) ?? s.Pass ?? "?";
        }

        static string StepLine(DoctorContext x, LandWatch.Step s, bool withMod)
        {
            return N(s.Ms, "0.00") + " ms  " + s.Name + " (" + PassName(x, s) + ")" + (withMod && s.Mod != null ? "  " + x.ModName(s.Mod) : "") + (s.Errors > 0 ? "  " + x.T("land-step-errors", s.Errors) : "");
        }

        /// <summary>The cards for a run's result (apart from the run itself, so the self-test can make one up).</summary>
        public static void LandCards(DoctorContext x, bool full, string onlyMod, LandWatch.Result r, bool running, string error)
        {
            ModSnapshot mods = x.Ev?.Mods;
            if (running)
            {
                if (full && onlyMod == null) x.Info(x.T("land-running"));
                return;
            }
            if (r == null)
            {
                if (!full || onlyMod != null) return;
                x.Info(x.T("land-none"));
                x.Explain(x.T("land-what"));
                if (!string.IsNullOrEmpty(error)) x.Detail(error);
                x.FixButton("doctor:landmeasure", "", x.T("btn-landmeasure"));
                return;
            }
            double all = r.PieceMs;
            var byMod = r.Mods;
            string Share(double ms) => N(all > 0 ? ms * 100 / all : 0, "0");

            if (onlyMod != null)
            {
                string id = byMod.Select(m => m.mod).FirstOrDefault(m => string.Equals(m, onlyMod, StringComparison.OrdinalIgnoreCase));
                if (id == null) return;
                double own = r.ModMs(id);
                if (r.IsSlow(id)) x.Warn(x.T("land-slow", x.ModName(id), N(own), N(all), Share(own)));
                else x.Info(x.T("land-mod", N(own, "0.00"), N(all), Share(own)));
                foreach (LandWatch.Step s in r.PerPiece.Where(s => s.Mod == id).OrderByDescending(s => s.Ms).Take(6)) x.Detail(StepLine(x, s, false));
                if (r.IsSlow(id)) x.Explain(x.T("land-slow-why"));
                return;
            }

            // A mod whose steps take long enough to feel.
            foreach (var (mod, ms) in byMod)
            {
                if (!r.IsSlow(mod)) continue;
                x.Warn(x.T("land-slow", x.ModName(mod), N(ms), N(all), Share(ms)));
                x.About(mod);
                foreach (LandWatch.Step s in r.PerPiece.Where(s => s.Mod == mod).OrderByDescending(s => s.Ms).Take(full ? 8 : 3)) x.Detail(StepLine(x, s, false));
                x.Explain(x.T("land-slow-why"));
                x.Advice(x.T("land-slow-advice"));
                if (mods != null && mods.Has(mod)) ModButtons(x, mod, false);
            }

            if (!r.PerPiece.Any())
            {
                x.Info(x.T("land-nothing"));
                x.About(DoctorReport.GameSection);
                if (full) x.FixButton("doctor:landmeasure", "", x.T("btn-landmeasure-again"));
                return;
            }
            double theirs = byMod.Sum(m => m.ms);
            string title = byMod.Count == 0 ? x.T("land-result-nomods", N(all)) : x.T("land-result", N(all), N(all - theirs), N(theirs));
            if (byMod.Any(m => r.IsSlow(m.mod)) || r.Errors > 0) x.Info(title); else x.Ok(title);
            x.About(DoctorReport.GameSection);
            if (byMod.Count > 0)
            {
                x.Detail(x.T("land-mods"));
                foreach (var (mod, ms) in byMod.Take(full ? 12 : 4)) x.Detail(N(ms, "0.00") + " ms  " + Share(ms) + "%  " + x.ModName(mod), 2);
                if (byMod.Count > (full ? 12 : 4)) x.Detail(x.T("more-lines", byMod.Count - (full ? 12 : 4)), 2);
            }
            x.Detail(x.T("land-steps"));
            foreach (LandWatch.Step s in r.PerPiece.OrderByDescending(s => s.Ms).Take(full ? 12 : 3)) x.Detail(StepLine(x, s, true), 2);
            if (r.RegionMs > 0) x.Detail(x.T("land-region", N(r.RegionMs, "0")));
            if (r.Errors > 0) x.Detail(x.T("land-errors", r.Errors));
            if (r.TimedOut) x.Detail(x.T("land-timedout", r.SpotsDone, r.Spots));
            x.Detail(x.T("land-note", r.At.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), r.Spots, N(r.Seconds)));
            if (full)
            {
                x.Explain(x.T("land-what"));
                x.FixButton("doctor:landmeasure", "", x.T("btn-landmeasure-again"));
            }
        }

        static string GroupFaultWords(DoctorContext x, WorldGenScan.GroupFault f)
        {
            switch (f.Kind)
            {
                case "nofile": return x.T("wg-group-nofile", f.Code, f.What);
                case "nomatch": return string.IsNullOrEmpty(f.What) ? x.T("wg-group-nomatch-none", f.Code) : x.T("wg-group-nomatch", f.Code, f.What);
                case "nolayer": return x.T("wg-group-nolayer", f.Code, f.What);
                case "noinside": return x.T("wg-group-noinside", f.Code, f.What);
                default: return x.T("wg-group-noremap", f.Code, f.What);
            }
        }

        /// <summary>The game's own lines for a plant, an ore, a rock layer or a tree it leaves out of new land because a block it names isn't there.</summary>
        static bool IsSkippedWorldGen(string message)
        {
            if (string.IsNullOrEmpty(message)) return false;
            return (message.StartsWith("Block patch Nr.", StringComparison.Ordinal) && message.Contains("Unable to resolve block with code"))
                || (message.StartsWith("Deposit ", StringComparison.Ordinal) && (message.Contains("No block with code/wildcard") || message.Contains("does not match any block")))
                || message.StartsWith("Rock stratum with block code ", StringComparison.Ordinal)
                || message.StartsWith("treengenproperties.json references tree generator ", StringComparison.Ordinal);
        }
    }
}
