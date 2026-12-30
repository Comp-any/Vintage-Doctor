using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>Copies of the world, places where much stands together or that hold the server up, and blocks whose mod is gone (1.22.0).</summary>
    public static partial class Checks
    {
        public const string FixCheckBackup = "doctor:check-backup", FixMakeBackup = "doctor:make-backup", FixCountLeft = "doctor:count-left";

        // ---------------------------------------------------------------- the newest copy of the world

        public static void BackupCheck(DoctorContext x, bool full)
        {
            if (!(x.Api is ICoreServerAPI) || x.Doctor.Backups == null) return;
            BackupCard(x, full, x.Doctor.Backups.Last, x.Doctor.Backups.Looking);
        }

        /// <summary>On the check-up only when the newest copy is of no use, or when copies used to be made and stopped. The world's page always says how things stand.</summary>
        public static void BackupCard(DoctorContext x, bool full, BackupLook.Result b, bool looking)
        {
            string Age(TimeSpan t) => t.TotalDays >= 2 ? x.T("age-days", N(t.TotalDays, "0")) : t.TotalHours >= 2 ? x.T("age-hours", N(t.TotalHours, "0")) : x.T("age-minutes", N(Math.Max(1, t.TotalMinutes), "0"));
            void Make() => x.FixButton(FixMakeBackup, "", x.T("btn-make-backup"));
            if (b.State == BackupLook.State.Broken)
            {
                x.Warn(x.T("backup-broken", b.Name));
                x.Detail(WrongWords(x, b.Wrong.Value.key, b.Wrong.Value.with));
                x.Explain(x.T("backup-broken-why"));
                x.Advice(x.T("backup-broken-advice"));
                Make();
                return;
            }
            string Facts() => x.T("backup-facts", b.Name, Size(b.Bytes), Time(b.Made), b.Copies);
            if (b.Late && b.Every is { } every)
            {
                x.Warn(x.T("backup-late", Age(DateTime.Now - b.Made), Age(every)));
                x.Detail(Facts());
                x.Explain(x.T("backup-late-why"));
                x.Advice(x.T("backup-late-advice"));
                Make();
                return;
            }
            if (!full) return;
            if (looking) { x.Info(x.T("backup-looking")); return; }
            switch (b.State)
            {
                case BackupLook.State.NotLooked: x.Info(x.T("backup-notlooked")); break;
                case BackupLook.State.None: x.Info(x.T("backup-none")); x.Explain(x.T("backup-none-why")); Make(); return;
                case BackupLook.State.Whole: x.Ok(x.T("backup-whole", Age(DateTime.Now - b.Made))); x.Detail(Facts()); break;
                default: x.Ok(x.T("backup-opens", Age(DateTime.Now - b.Made))); x.Detail(Facts()); x.Explain(x.T("backup-opens-why")); break;
            }
            x.Buttons(b.State == BackupLook.State.Whole ? null : x.FixToken(FixCheckBackup, "", x.T("btn-check-backup")), x.FixToken(FixMakeBackup, "", x.T("btn-make-backup")));
        }

        static string WrongWords(DoctorContext x, string key, object[] with)
        {
            switch (key)
            {
                case "backup-empty": return x.T("backup-empty");
                case "backup-notaworld": return x.T("backup-notaworld");
                case "backup-cutoff": return x.T("backup-cutoff", with[0], with[1]);
                case "backup-nopart": return x.T("backup-nopart", with[0]);
                case "backup-nogame": return x.T("backup-nogame");
                default: return x.T("backup-damaged", with[0]);
            }
        }

        internal static string CheckBackupRun(DoctorFixContext x)
        {
            BackupLook b = x.Doctor.Backups;
            if (b == null) return x.Failed("server only");
            if (b.Looking) return x.T("backup-looking");
            string asker = x.Player?.PlayerUID;
            b.Start(true, () => x.Doctor.OpenFor(asker, TopicWorld));
            return x.T("fix-check-backup-started");
        }

        /// <summary>The game's own command for it, as if it had been typed.</summary>
        internal static string MakeBackupRun(DoctorFixContext x)
        {
            if (!(x.Api is ICoreServerAPI sapi)) return x.Failed("server only");
            sapi.InjectConsole("/genbackup");
            return x.T("fix-make-backup-started");
        }

        // ---------------------------------------------------------------- places

        /// <summary>Where much stands together: a column of land, by its number, with what is in it.</summary>
        public sealed class Crowd
        {
            public int Dimension, X, Z, Y;
            public int Machines, Creatures, Items, Lights;
            /// <summary>The kind there is most of, and how many.</summary>
            public string Most;
            public int MostCount;
        }

        /// <summary>What stands in each loaded column of land.</summary>
        static List<Crowd> Crowds(ICoreServerAPI sapi)
        {
            var all = new Dictionary<(int, int, int), Crowd>();
            var kinds = new Dictionary<(int, int, int), Dictionary<string, int>>();
            const int size = GlobalConstants.ChunkSize;
            Crowd At(int d, int cx, int cz) { if (!all.TryGetValue((d, cx, cz), out Crowd c)) all[(d, cx, cz)] = c = new Crowd { Dimension = d, X = cx * size + size / 2, Z = cz * size + size / 2, Y = -1 }; return c; }
            void Kind(int d, int cx, int cz, string code) { if (!kinds.TryGetValue((d, cx, cz), out var k)) kinds[(d, cx, cz)] = k = new Dictionary<string, int>(StringComparer.Ordinal); k[code] = k.TryGetValue(code, out int n) ? n + 1 : 1; }
            foreach (var kv in sapi.WorldManager.AllLoadedChunks)
            {
                if (kv.Value == null || kv.Value.Disposed) continue;
                int machines = kv.Value.BlockEntities?.Count ?? 0, lights = kv.Value.LightPositions?.Count ?? 0;
                if (machines + lights == 0) continue;
                BlockPos corner = LeftBlocks.CornerOf(sapi, kv.Key);
                Crowd c = At(corner.dimension, corner.X / size, corner.Z / size);
                c.Machines += machines;
                c.Lights += lights;
                if (machines == 0) continue;
                foreach (BlockEntity be in kv.Value.BlockEntities.Values.ToArray())
                {
                    if (be?.Block?.Code == null) continue;
                    if (c.Y < 0) c.Y = be.Pos.Y;
                    Kind(corner.dimension, corner.X / size, corner.Z / size, be.Block.Code.Domain + ":" + be.Block.FirstCodePart());
                }
            }
            foreach (Entity e in sapi.World.LoadedEntities.Values)
            {
                if (e == null || e is EntityPlayer || e.Code == null) continue;
                int cx = (int)Math.Floor(e.Pos.X / size), cz = (int)Math.Floor(e.Pos.Z / size);
                Crowd c = At(e.Pos.Dimension, cx, cz);
                if (c.Y < 0) c.Y = (int)e.Pos.Y;
                if (e is EntityItem) c.Items++; else c.Creatures++;
                if (!(e is EntityItem)) Kind(e.Pos.Dimension, cx, cz, e.Code.Domain + ":" + e.Code.Path.Split('-')[0]);
            }
            foreach (var kv in kinds)
            {
                var most = kv.Value.OrderByDescending(k => k.Value).First();
                all[kv.Key].Most = most.Key;
                all[kv.Key].MostCount = most.Value;
            }
            return all.Values.ToList();
        }

        /// <summary>By far the most: so many at least, and several times what a place that has any has on average.</summary>
        public static List<Crowd> StandOut(List<Crowd> all, int most = 6)
        {
            bool Far(System.Func<Crowd, int> of, Crowd c, int least)
            {
                int n = of(c);
                if (n < least) return false;
                var others = all.Where(o => !ReferenceEquals(o, c) && of(o) > 0).ToList();
                return others.Count == 0 || n >= 4 * others.Average(of);
            }
            // (each kind beside its own floor, so that a hundred chests and a hundred chickens count alike)
            return all.Where(c => Far(o => o.Machines, c, 100) || Far(o => o.Creatures, c, 30) || Far(o => o.Items, c, 60) || Far(o => o.Lights, c, 150))
                .OrderByDescending(c => c.Machines / 100.0 + c.Creatures / 30.0 + c.Items / 60.0 + c.Lights / 150.0).Take(most).ToList();
        }

        static void CrowdedPlaces(DoctorContext x)
        {
            if (!(x.Api is ICoreServerAPI sapi)) return;
            CrowdCards(x, Crowds(sapi));
        }

        /// <summary>For the performance page: only a list, since many machines in one place needn't be slow. What is slow, the measured run says.</summary>
        public static void CrowdCards(DoctorContext x, List<Crowd> all)
        {
            List<Crowd> crowds = StandOut(all);
            if (crowds.Count == 0) { x.Ok(x.T("crowd-none")); return; }
            x.Info(x.T("crowd-title", crowds.Count));
            foreach (Crowd c in crowds)
                x.Detail(x.T("crowd-line", PlaceText(x, c.X, Math.Max(0, c.Y), c.Z, c.Dimension), c.Machines, c.Creatures, c.Items, c.Lights) + (c.Most != null && c.MostCount >= 10 ? " " + x.T("crowd-most", c.Most, c.MostCount) : ""));
            x.Explain(x.T("crowd-why"));
        }

        /// <summary>A column of land that takes this much of every tick, and this part of the server's work, holds it up.</summary>
        public const double HeavyMs = 4, HeavyShare = 0.25;

        /// <summary>From the measured run: the places that really hold the server up. Nothing when none does.</summary>
        public static int HeavyPlaces(DoctorContext x, int ticks, double work, PlaceWatch p)
        {
            if (p?.Spots == null || ticks <= 0 || p.Clocks < 8) return 0;
            double Ms(long t) => TickProfile.Ms(t) / ticks;
            var heavy = p.Spots.Select(kv => (kv.Key, kv.Value, ms: Ms(kv.Value.Total))).Where(s => s.ms >= HeavyMs && s.ms >= work * HeavyShare).OrderByDescending(s => s.ms).Take(5).ToList();
            foreach (var (at, cost, ms) in heavy)
            {
                const int size = GlobalConstants.ChunkSize;
                x.Warn(x.T("heavy-title", PlaceText(x, at.cx * size + size / 2, cost.Y, at.cz * size + size / 2, at.dim), N(ms, "0.0"), N(work > 0 ? Math.Min(100, ms * 100 / work) : 0, "0")));
                x.Detail(x.T("heavy-parts", N(Ms(cost.Ticks[PlaceWatch.Creatures]), "0.0"), N(Ms(cost.Ticks[PlaceWatch.Machines]), "0.0"), N(Ms(cost.Ticks[PlaceWatch.Blocks]), "0.0")));
                x.Explain(x.T("heavy-why"));
                x.Advice(x.T("heavy-advice"));
            }
            return heavy.Count;
        }

        // ---------------------------------------------------------------- blocks whose mod is gone

        /// <summary>On the world's page, under the card about things from mods that are gone: where their blocks stand, once somebody asks.</summary>
        static void LeftBlockLines(DoctorContext x)
        {
            LeftBlocks left = x.Doctor.LeftBlocks;
            if (left == null) return;
            if (left.Running) { x.Info(x.T("gone-counting", left.Pieces)); return; }
            if (left.Found == null) { x.FixButton(FixCountLeft, "", x.T("btn-count-left")); return; }
            LeftBlockCards(x, left.Found, left.Pieces, left.At);
        }

        public static void LeftBlockCards(DoctorContext x, List<LeftBlocks.Kind> found, int pieces, DateTime at)
        {
            if (found.Count == 0) x.Info(x.T("gone-none", pieces, Time(at)));
            else
            {
                x.Info(x.T("gone-title", found.Sum(k => k.Count), found.Count, pieces, Time(at)));
                foreach (LeftBlocks.Kind k in found.Take(40)) x.Detail(x.T("gone-line", k.Block.Code, k.Count, PlaceText(x, k.Nearest.X + 0.5, k.Nearest.Y, k.Nearest.Z + 0.5, k.Nearest.dimension)));
                if (found.Count > 40) x.Detail(x.T("more-lines", found.Count - 40));
            }
            x.Explain(x.T("gone-why"));
            x.FixButton(FixCountLeft, "", x.T("btn-count-left-again"));
        }

        internal static string CountLeftRun(DoctorFixContext x)
        {
            if (!(x.Api is ICoreServerAPI sapi) || x.Doctor.LeftBlocks == null) return x.Failed("server only");
            if (x.Doctor.LeftBlocks.Running) return x.T("gone-counting", x.Doctor.LeftBlocks.Pieces);
            string asker = x.Player?.PlayerUID;
            BlockPos from = x.Player?.Entity?.Pos.AsBlockPos ?? sapi.World.DefaultSpawnPosition.AsBlockPos;
            x.Doctor.LeftBlocks.Start(from, () => x.Doctor.OpenFor(asker, TopicWorld));
            return x.T("fix-count-left-started");
        }

        // ---------------------------------------------------------------- recipes the grid never gets to

        /// <summary>
        /// Recipes no one can ever make, because another takes the same things and is found first. On the check-up only a mod's recipe that lost to another mod's or to the game's: a mod that takes the
        /// place of one of the game's recipes means to, and one that is in its own way is its author's to know. With <paramref name="about"/>: that thing's page about crafting it.
        /// </summary>
        public static int HiddenRecipes(DoctorContext x, CollectibleObject about, bool full, string onlyMod = null) =>
            HiddenRecipeCards(x, RecipeOrder.Of(x.Api), about, full, onlyMod);

        public static int HiddenRecipeCards(DoctorContext x, List<RecipeOrder.Hidden> all, CollectibleObject about, bool full, string onlyMod = null)
        {
            string ModOf(GridRecipe r) => r.Name == null ? "?" : r.Name.Domain;
            bool Games(string mod) => ModSnapshot.IsGameMod(mod);
            // (two with the very same ingredients are the other card's)
            var list = all.Where(h => !SameIngredients(h.Never, h.Instead) && !(Games(ModOf(h.Never)) && Games(ModOf(h.Instead)))).ToList();
            if (about != null) list = list.Where(h => h.Never.Output.ResolvedItemStack?.Collectible == about).ToList();
            else if (onlyMod != null) list = list.Where(h => string.Equals(ModOf(h.Never), onlyMod, StringComparison.OrdinalIgnoreCase)).ToList();
            else if (!full) list = list.Where(h => !Games(ModOf(h.Never)) && ModOf(h.Never) != ModOf(h.Instead)).ToList();
            if (list.Count == 0) return 0;
            if (about != null)
            {
                x.Warn(x.T("hidden-item"));
                foreach (RecipeOrder.Hidden h in list.Take(8)) x.Detail(x.T("hidden-line", Ingredients(h.Never), OutputOf(h.Instead), OwnerName(x, ModOf(h.Instead)), h.Instead.Name?.Path ?? "?"));
                x.Explain(x.T("hidden-why"));
                return list.Count;
            }
            // One recipe in a file stands for all the woods and metals it is made for.
            var groups = list.GroupBy(h => (h.Never.Name?.ToString() ?? "?", h.Instead.Name?.ToString() ?? "?")).OrderByDescending(g => g.Count()).ToList();
            x.Warn(x.T("hidden-title", groups.Count));
            x.About(list.SelectMany(h => new[] { ModOf(h.Never), ModOf(h.Instead) }).Where(m => !Games(m)).Distinct().ToArray());
            int shown = full ? 30 : 5;
            foreach (var g in groups.Take(shown))
            {
                RecipeOrder.Hidden h = g.First();
                x.Detail(OutputOf(h.Never) + "  (" + OwnerName(x, ModOf(h.Never)) + ", " + (h.Never.Name?.Path ?? "?") + (g.Count() > 1 ? ", " + x.T("hidden-more", g.Count() - 1) : "") + ")");
                x.Detail(x.T("hidden-line", Ingredients(h.Never), OutputOf(h.Instead), OwnerName(x, ModOf(h.Instead)), h.Instead.Name?.Path ?? "?"), 2);
            }
            if (groups.Count > shown) x.Detail(x.T("more-lines", groups.Count - shown));
            x.Explain(x.T("hidden-why"));
            x.Advice(x.T("shadow-advice"));
            return groups.Count;
        }

        static bool SameIngredients(GridRecipe a, GridRecipe b) { try { return RecipeSignature(a) == RecipeSignature(b); } catch { return false; } }
    }
}
