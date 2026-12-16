using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;

// For Vintage Doctor's "sick server" test: a backpack as the save keeps it after a mod that gave players six bag slots
// (Vintage WoW's WowBags) was taken away. The game's own backpack class reads it from the tree the game itself writes,
// the way it loads a player who joins, and the server has six bag slots where the player's game would know of four.
// No player can join a test run, so the backpack is handed to the doctor through the game's object cache
// ("vintagedoctor-backpacks"), with where its fix should give things back to.
namespace DoctorBags
{
    public class DoctorBagsSystem : ModSystem
    {
        public const string Player = "sickplayer";
        public static readonly List<ItemStack> GivenBack = new List<ItemStack>();

        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () =>
            {
                try
                {
                    InventoryBase inv = SixSlots(api, "doctorbags-" + Player);
                    var cache = new Dictionary<string, Tuple<InventoryBase, Action<ItemStack>>>();
                    cache[Player] = Tuple.Create(inv, (Action<ItemStack>)(s => GivenBack.Add(s)));
                    api.ObjectCache["vintagedoctor-backpacks"] = cache;
                    api.ObjectCache["doctorbags-given"] = GivenBack;
                    api.Logger.Notification("[doctorbags] A backpack with {0} slots in all, {1} for the player's game", inv.Count, inv.CountForNetworkPacket);
                }
                catch (Exception e) { api.Logger.Error("[doctorbags] Could not make the test backpack: {0}", e); }
            });
        }

        static ItemStack Stack(IWorldAccessor world, string code, int size)
        {
            var loc = new AssetLocation(code);
            Item item = world.GetItem(loc);
            if (item != null) return new ItemStack(item, size);
            Block block = world.GetBlock(loc);
            if (block != null) return new ItemStack(block, size);
            throw new Exception("no " + code + " in this game");
        }

        /// <summary>A bag with things in it, saved the way the game's bags save them (CollectibleBehaviorHeldBag.Store).</summary>
        static ItemStack Sack(IWorldAccessor world, params ItemStack[] inside)
        {
            ItemStack sack = Stack(world, "game:linensack", 1);
            var slots = new TreeAttribute();
            for (int i = 0; i < inside.Length; i++) slots["slot-" + i] = new ItemstackAttribute(inside[i]);
            var backpack = new TreeAttribute();
            backpack["slots"] = slots;
            sack.Attributes["backpack"] = backpack;
            return sack;
        }

        /// <summary>
        /// The game's own backpack, loaded from what the game writes for one with six bag slots: two extra linen sacks,
        /// one marked as Vintage WoW marks its own, the other a plain one, both with things in them.
        /// </summary>
        public static InventoryBase SixSlots(ICoreServerAPI api, string uid)
        {
            Type type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Vintagestory.Common.InventoryPlayerBackpacks", false)).FirstOrDefault(t => t != null)
                ?? throw new Exception("the game has no Vintagestory.Common.InventoryPlayerBackpacks");
            IWorldAccessor world = api.World;
            var writer = (InventoryBase)Activator.CreateInstance(type, "backpack", uid, api);
            FieldInfo field = type.GetField("bagSlots");
            var six = new ItemSlot[6];
            for (int i = 0; i < 6; i++) six[i] = new ItemSlotBackpack(writer);
            ItemStack wow = Sack(world, Stack(world, "game:flint", 5), Stack(world, "game:stick", 3));
            wow.Attributes.SetBool("vwowBackpack", true);
            six[4].Itemstack = wow;
            six[5].Itemstack = Sack(world, Stack(world, "game:rot", 7), Stack(world, "game:flint", 2));
            field.SetValue(writer, six);
            var tree = new TreeAttribute();
            writer.ToTreeAttributes(tree);

            var inv = (InventoryBase)Activator.CreateInstance(type, "backpack", uid, api);
            inv.FromTreeAttributes(tree);
            inv.AfterBlocksLoaded(world);
            return inv;
        }
    }
}
