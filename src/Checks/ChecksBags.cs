using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    public static partial class Checks
    {
        public const string FixBagSlots = "doctor:fix-bag-slots";

        /// <summary>The backpacks to look at: every online player's, and those other mods (or the tests) put in the game's object cache.</summary>
        public static List<(string who, string arg, IInventory inv, IPlayer player)> Backpacks(ICoreServerAPI sapi)
        {
            var list = new List<(string, string, IInventory, IPlayer)>();
            foreach (IPlayer p in sapi.World.AllOnlinePlayers ?? new IPlayer[0])
            {
                IInventory inv = null;
                try { inv = p?.InventoryManager?.GetOwnInventory(GlobalConstants.backpackInvClassName); } catch { }
                if (inv != null) list.Add((p.PlayerName, p.PlayerUID, inv, p));
            }
            foreach (var (name, inv, _) in BagSlots.Others(sapi)) list.Add((name, "cache:" + name, inv, null));
            return list;
        }

        /// <summary>
        /// Bag slots a player's backpack has on the server that their game doesn't know of (1.14.0, <see cref="BagSlots"/>):
        /// left by a mod that gave players more bag slots and is no longer installed. The player's game crashes the first
        /// time the server puts something in one of those bags.
        /// </summary>
        public static void BagSlotsCheck(DoctorContext x, bool full)
        {
            var sapi = x.Api as ICoreServerAPI;
            if (sapi == null) return;
            var packs = Backpacks(sapi);
            int affected = 0;
            foreach (var (who, arg, inv, _) in packs)
            {
                BagSlots.Finding f = BagSlots.Read(inv, sapi.World);
                if (f.Error != null)
                {
                    x.Warn(x.T("bags-unreadable", who));
                    x.Detail(f.Error);
                    x.Explain(x.T("bags-unreadable-why"));
                    continue;
                }
                if (!f.Affected) continue;
                affected++;
                x.Problem(x.T("bags-title", who, f.Slots, f.Known));
                foreach (BagSlots.Extra b in f.Bags)
                {
                    string inside = b.Items == 0 ? x.T("bags-bag-empty") : x.T("bags-bag-items", b.Items, b.Stacks);
                    x.Detail(b.Marks.Count > 0 ? x.T("bags-bag-marked", b.Slot + 1, b.Code, string.Join(", ", b.Marks), inside) : x.T("bags-bag", b.Slot + 1, b.Code, inside));
                }
                int empty = f.Slots - f.Known - f.Bags.Count;
                if (empty > 0) x.Detail(x.T("bags-empty-slots", empty));
                string mod = f.Mod;
                ModEntry loaded = mod == null ? null : x.Ev?.Mods?.Get(mod);
                if (mod == null) x.Detail(x.T("bags-from-unknown"));
                else if (loaded != null) x.Detail(x.T("bags-from-loaded", loaded.Name));
                else x.Detail(x.T("bags-from-gone", KnownModName(mod)));
                if (mod != null) x.About(mod);
                x.Explain(x.T("bags-why", f.Known, f.Slots));
                x.Advice(x.T("bags-advice", f.Known, who));
                x.FixButton(FixBagSlots, arg, x.T("btn-fix-bag-slots", who));
            }
            if (affected == 0 && Listed(x, full))
            {
                int players = packs.Count(p => p.player != null);
                x.Ok(players == 0 ? x.T("bags-ok-nobody") : x.T("bags-ok", players));
            }
        }

        /// <summary>The names of the mods the doctor knows make extra bags, for when they aren't installed.</summary>
        static string KnownModName(string id) => id == "vintagewow" ? "Vintage WoW" : id;

        /// <summary>A line of a crash or the log that is the player's game crashing on a bag slot it doesn't have.</summary>
        public static bool IsBagSlotCrash(string text) => (text ?? "").IndexOf("Client received server InventoryUpdate for " + GlobalConstants.backpackInvClassName + "-", StringComparison.Ordinal) >= 0;

        /// <summary>Under a card about such a crash: the server's fix for the player who asks, when the server has the doctor.</summary>
        static void BagSlotCrashButton(DoctorContext x, string text)
        {
            if (!IsBagSlotCrash(text) || x.Compact) return;
            x.Advice(x.T("bags-crash-advice"));
            bool serverHasIt = x.Side == EnumAppSide.Server || x.Doctor.ServerAnswers;
            if (serverHasIt) x.Line(DoctorReport.Fix('s', FixBagSlots, "", x.T("btn-fix-bag-slots-mine")), DoctorLineStyle.Text, 1);
            else x.Detail(x.T("bags-crash-noserver"));
        }

        /// <summary>
        /// The fix: the backpack back to the bag slots the player's game knows of, with the extra bags and what they
        /// held given back to the player (dropped at their feet where it doesn't fit). The argument is a player's
        /// id or name, "all", "cache:[name]" for a backpack in the object cache, or nothing for whoever pressed it.
        /// </summary>
        public static string FixBagSlotsRun(DoctorFixContext x)
        {
            var sapi = x.Api as ICoreServerAPI;
            if (sapi == null) return x.Failed("server only");
            string arg = (x.Argument ?? "").Trim();
            var packs = Backpacks(sapi);
            var chosen = arg.Length == 0 ? packs.Where(p => p.player != null && p.player.PlayerUID == x.Player?.PlayerUID).ToList()
                : arg == "all" ? packs
                : packs.Where(p => p.arg == arg || (p.player != null && string.Equals(p.player.PlayerName, arg, StringComparison.OrdinalIgnoreCase))).ToList();
            if (chosen.Count == 0) return x.Failed(x.T("fix-bags-nobody", arg.Length == 0 ? "?" : arg));
            var said = new List<string>();
            bool failed = false;
            // With the mod that makes them installed, its sacks are real bags: they go back too.
            bool wowHere = (x.Ev?.Mods ?? x.Doctor.Snapshot())?.Has("vintagewow") == true;
            foreach (var (who, parg, inv, player) in chosen)
            {
                if (!(inv is InventoryBase basic)) { said.Add(x.T("fix-bags-unreachable", who, inv?.GetType().FullName ?? "?")); failed = true; continue; }
                System.Func<ItemStack, ItemStack> give;
                Action<ItemStack> drop;
                if (player != null)
                {
                    give = s => BagSlots.GiveTo(player, s, sapi.World);
                    drop = s => sapi.World.SpawnItemEntity(s, player.Entity.Pos.XYZ);
                }
                else
                {
                    Action<ItemStack> to = BagSlots.Others(sapi).FirstOrDefault(o => "cache:" + o.name == parg).give;
                    give = s => { if (to == null) return s; to(s); return null; };
                    drop = s => sapi.World.SpawnItemEntity(s, sapi.World.DefaultSpawnPosition.XYZ);
                }
                BagSlots.Trimmed t = BagSlots.Trim(basic, sapi.World, give, drop, wowHere);
                if (t.Error != null) { said.Add(x.T("fix-bags-unreachable", who, t.Error)); failed = true; continue; }
                if (t.AlreadyTrimmed) { if (chosen.Count == 1 || arg != "all") said.Add(x.T("fix-bags-none", who, t.Before)); continue; }
                try { (player as IServerPlayer)?.BroadcastPlayerData(); } catch { }
                string line = x.T("fix-bags-done", who, t.Before, t.After, t.Taken, t.Given);
                if (t.Dropped > 0) line += " " + x.T("fix-bags-dropped", t.Dropped);
                if (t.SacksLeft > 0) line += " " + x.T("fix-bags-sacks", t.SacksLeft);
                said.Add(line);
                sapi.Logger.Notification("[vintagedoctor] Bag slots of {0}: {1} -> {2}; {3} item(s) taken out, {4} given back, {5} dropped, {6} throwaway sack(s) not given back", who, t.Before, t.After, t.Taken, t.Given, t.Dropped, t.SacksLeft);
            }
            if (said.Count == 0) said.Add(x.T("fix-bags-none-all"));
            string text = string.Join(" ", said);
            return failed ? x.Failed(text) : text;
        }
    }
}
