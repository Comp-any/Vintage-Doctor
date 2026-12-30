using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>What a world would lose without one of its mods (1.23.0), on a page of its own that is asked for from the mod's page.</summary>
    public static partial class Checks
    {
        public const string TopicWithout = "without", FixCountMod = "doctor:count-mod";

        /// <summary>What was found of one mod.</summary>
        public sealed class Leaves
        {
            public string Mod, Name;
            public int Blocks, Items, Creatures;
            /// <summary>In the loaded land, once it was counted: null before.</summary>
            public List<LeftBlocks.Kind> Standing;
            public int Pieces;
            public bool Counting;
            public int WithContents, Alive, Carried;
            public List<(int dimension, SavedLand.Amount land)> Dimensions = new List<(int, SavedLand.Amount)>();
            public List<SaveEntry> Saved = new List<SaveEntry>();
            public List<string> NeedIt = new List<string>();
        }

        public static void WithoutPage(DoctorContext x, string id)
        {
            if (!(x.Api is ICoreServerAPI sapi))
            {
                if (!x.Doctor.ServerAnswers) { x.Section(x.T("sec-without", id)); x.Info(x.T("without-server")); }
                return;
            }
            ModEntry m = x.Ev.Mods.Get(id) ?? x.Ev.Mods.Get(x.Ev.Mods.ByLooseName(id));
            x.Section(x.T("sec-without", m?.Name ?? id));
            if (m == null || m.Core) { x.Info(x.T("mod-unknown", id)); return; }
            WithoutCards(x, Gather(x, sapi, m));
        }

        static Leaves Gather(DoctorContext x, ICoreServerAPI sapi, ModEntry m)
        {
            bool Its(CollectibleObject c) => c?.Code != null && c.Code.Domain == m.Id && !c.IsMissing;
            var l = new Leaves
            {
                Mod = m.Id, Name = m.Name, Blocks = sapi.World.Blocks.Count(Its), Items = sapi.World.Items.Count(Its), Creatures = sapi.World.EntityTypes.Count(e => e?.Code != null && e.Code.Domain == m.Id),
                Alive = sapi.World.LoadedEntities.Values.Count(e => e?.Code != null && e.Code.Domain == m.Id), NeedIt = x.Ev.Mods.UserMods.Where(o => o.Deps.Any(d => d.id == m.Id)).Select(o => o.Name).ToList()
            };
            foreach (IPlayer p in sapi.World.AllOnlinePlayers)
                foreach (IInventory inv in p.InventoryManager?.Inventories?.Values.ToList() ?? new List<IInventory>())
                {
                    if (inv == null || inv.ClassName == "creative") continue;
                    foreach (ItemSlot slot in inv) if (Its(slot?.Itemstack?.Collectible)) l.Carried += slot.Itemstack.StackSize;
                }
            foreach (var kv in sapi.WorldManager.AllLoadedChunks)
                if (kv.Value?.BlockEntities is { Count: > 0 } all) l.WithContents += all.Values.ToArray().Count(be => be != null && (x.Ev.Mods.ModOfAssembly(be.GetType().Assembly) == m.Id || be.Block?.Code?.Domain == m.Id));
            foreach (DimensionClaim c in x.Doctor.DimensionClaims().Where(c => string.Equals(c.ModId, m.Id, StringComparison.OrdinalIgnoreCase)))
            {
                SavedLand.Amount land = null;
                x.Doctor.SavedLand?.Counted?.TryGetValue(c.Dimension & SavedLand.Numbers - 1, out land);
                l.Dimensions.Add((c.Dimension, land));
            }
            l.Saved = SaveData.Entries(sapi, x.Ev.Mods)?.Where(e => e.Owner == m.Id).ToList() ?? new List<SaveEntry>();
            LeftBlocks count = x.Doctor.ModBlocks;
            if (count != null && x.Doctor.ModBlocksOf == m.Id) { l.Counting = count.Running; l.Standing = count.Running ? null : count.Found; l.Pieces = count.Pieces; }
            return l;
        }

        public static void WithoutCards(DoctorContext x, Leaves l)
        {
            bool world = l.Blocks + l.Items + l.Creatures + l.Dimensions.Count + l.Saved.Count + l.WithContents > 0;
            if (!world) x.Ok(x.T("without-nothing", l.Name));
            else x.Info(x.T("without-title", l.Name));
            if (l.Blocks + l.Items > 0)
            {
                x.Detail(x.T("without-things", l.Blocks, l.Items));
                x.Explain(x.T("without-things-why"));
            }
            if (l.Blocks > 0)
            {
                if (l.Counting) x.Info(x.T("gone-counting", l.Pieces));
                else if (l.Standing == null) { x.Info(x.T("without-count")); x.FixButton(FixCountMod, l.Mod, x.T("btn-count-left")); }
                else
                {
                    x.Info(x.T("without-standing", l.Standing.Sum(k => k.Count), l.Standing.Count, l.Pieces));
                    foreach (LeftBlocks.Kind k in l.Standing.Take(25)) x.Detail(x.T("gone-line", k.Block.Code, k.Count, PlaceText(x, k.Nearest.X + 0.5, k.Nearest.Y, k.Nearest.Z + 0.5, k.Nearest.dimension)));
                    if (l.Standing.Count > 25) x.Detail(x.T("more-lines", l.Standing.Count - 25));
                    x.Explain(x.T("without-loadedonly"));
                }
            }
            // What doesn't come back with the mod is said by itself.
            if (l.WithContents > 0) { x.Info(x.T("without-contents", l.WithContents)); x.Explain(x.T("without-contents-why")); }
            if (l.Creatures > 0) { x.Info(x.T("without-creatures", l.Creatures, l.Alive)); x.Explain(x.T("without-creatures-why")); }
            if (l.Carried > 0) x.Info(x.T("without-carried", l.Carried));
            if (l.Dimensions.Count > 0)
            {
                x.Info(x.T("without-dimensions", l.Dimensions.Count));
                foreach (var (d, land) in l.Dimensions) x.Detail(land == null ? x.T("without-dimension", d) : x.T("without-dimension-land", d, land.Pieces, Size(land.Bytes)));
                x.Explain(x.T("without-dimensions-why"));
            }
            if (l.Saved.Count > 0) { x.Info(x.T("without-saved", l.Saved.Count, Size(l.Saved.Sum(e => e.Bytes)))); x.Explain(x.T("without-saved-why")); }
            if (l.NeedIt.Count > 0) { x.Info(x.T("without-needed", l.NeedIt.Count)); x.Detail(string.Join(", ", l.NeedIt)); }
            if (world) x.Advice(x.T("without-advice"));
        }

        internal static string CountModRun(DoctorFixContext x)
        {
            if (!(x.Api is ICoreServerAPI sapi) || x.Doctor.ModBlocks == null) return x.Failed("server only");
            ModEntry m = x.Ev?.Mods?.Get(x.Argument) ?? x.Doctor.Snapshot().Get(x.Argument);
            if (m == null) return x.Failed(x.T("fix-nomod", x.Argument));
            if (x.Doctor.ModBlocks.Running) return x.T("gone-counting", x.Doctor.ModBlocks.Pieces);
            string asker = x.Player?.PlayerUID;
            x.Doctor.ModBlocksOf = m.Id;
            x.Doctor.ModBlocks.Start(x.Player?.Entity?.Pos.AsBlockPos ?? sapi.World.DefaultSpawnPosition.AsBlockPos, () => x.Doctor.OpenFor(asker, TopicWithout, m.Id), b => b.Code?.Domain == m.Id && !b.IsMissing);
            return x.T("fix-count-left-started");
        }
    }
}
