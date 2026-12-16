using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;

namespace VintageDoctor
{
    /// <summary>
    /// Bag slots in a player's backpack that the player's game doesn't know of (1.14.0). A mod can give players more
    /// than the game's four bag slots (Vintage WoW's WowBags: six) by growing <c>InventoryPlayerBackpacks.bagSlots</c>
    /// and patching <c>CountForNetworkPacket</c>, which is how many the player's game is told of. The save keeps them
    /// ("qslots" 6). Without that mod the server still reads six (SlotsFromTreeAttributes), and the bags' own slots
    /// are numbered after all six, while the player's game has four: the first item the server puts into a bag's slot
    /// (a shift-click from the creative inventory, /clearinv) is a slot the game has never heard of, and it crashes
    /// ("Client received server InventoryUpdate for backpack-..., slot 6 but max is 3").
    /// The game's own code (1.22.7, ci-decompile-paperdoll): InventoryPlayerBackpacks has the public fields
    /// <c>bagSlots</c> and <c>bagInv</c> and <c>CountForNetworkPacket =&gt; 4</c>; it is in VintagestoryLib, which the
    /// doctor doesn't compile against, so they are reached by reflection.
    /// </summary>
    public static class BagSlots
    {
        /// <summary>Other mods' (and the tests') backpacks to look at besides the online players': name → (inventory, where what is given back goes).</summary>
        public const string CacheKey = "vintagedoctor-backpacks";

        /// <summary>Attributes that say which mod made a bag; the bags with them are that mod's throwaway sacks, which aren't given back.</summary>
        public static readonly (string attribute, string mod)[] KnownMarks = { ("vwowBackpack", "vintagewow"), ("vwowKeyring", "vintagewow") };

        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        public sealed class Extra
        {
            public int Slot;
            public string Code;
            /// <summary>The attributes that name the bag's maker (vwowBackpack...), as "name=value".</summary>
            public List<string> Marks = new List<string>();
            public int Items, Stacks;
            /// <summary>The mod the bag is most likely from, or null.</summary>
            public string Mod;
            public bool Throwaway;
        }

        public sealed class Finding
        {
            public int Slots, Known;
            public List<Extra> Bags = new List<Extra>();
            /// <summary>Set when the backpack's fields couldn't be reached: the check can't tell.</summary>
            public string Error;
            public bool Affected => Error == null && Slots > Known;
            public string Mod => Bags.Select(b => b.Mod).FirstOrDefault(m => m != null);
            public int Items => Bags.Sum(b => b.Items);
        }

        public sealed class Trimmed
        {
            public string Error;
            public bool AlreadyTrimmed;
            public int Before, After;
            /// <summary>Items (counted one by one) taken out of the extra slots, given back, and dropped where they didn't fit.</summary>
            public int Taken, Given, Dropped;
            /// <summary>Bags of the extra slots given back, and the throwaway sacks that weren't.</summary>
            public int BagsBack, SacksLeft;
            public List<ItemStack> Stacks = new List<ItemStack>();
        }

        /// <summary>Whether an inventory is a player's backpack (the game's "backpack" class).</summary>
        public static bool IsBackpack(IInventory inv) => inv != null && string.Equals(inv.ClassName, GlobalConstants.backpackInvClassName, StringComparison.Ordinal);

        static FieldInfo FieldOf(Type t, string name)
        {
            for (; t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(name, Any | BindingFlags.DeclaredOnly);
                if (f != null) return f;
            }
            return null;
        }

        /// <summary>The backpack's bag slots and the bags' contents; false with <paramref name="error"/> when the game's code isn't as the doctor knows it.</summary>
        public static bool Reach(IInventory inv, out FieldInfo slotsField, out ItemSlot[] slots, out BagInventory bags, out string error)
        {
            slots = null; bags = null; error = null;
            slotsField = inv == null ? null : FieldOf(inv.GetType(), "bagSlots");
            FieldInfo bagsField = inv == null ? null : FieldOf(inv.GetType(), "bagInv");
            if (slotsField == null || bagsField == null || !typeof(ItemSlot[]).IsAssignableFrom(slotsField.FieldType))
            {
                error = (inv?.GetType().FullName ?? "?") + " has no " + (slotsField == null ? "bagSlots" : bagsField == null ? "bagInv" : "bagSlots of the kind ItemSlot[]");
                return false;
            }
            slots = slotsField.GetValue(inv) as ItemSlot[];
            bags = bagsField.GetValue(inv) as BagInventory;
            if (slots == null || bags == null) { error = (inv.GetType().FullName) + ": " + (slots == null ? "bagSlots" : "bagInv") + " is empty"; return false; }
            return true;
        }

        static IHeldBag BagOf(ItemStack stack)
        {
            try { return stack?.Collectible?.GetCollectibleInterface<IHeldBag>(); } catch { return null; }
        }

        /// <summary>What a bag holds, from its own saved slots; null entries left out.</summary>
        static List<ItemStack> Contents(ItemStack bag, IWorldAccessor world)
        {
            var list = new List<ItemStack>();
            ItemStack[] held = null;
            try { held = BagOf(bag)?.GetContents(bag, world); } catch { }
            foreach (ItemStack s in held ?? new ItemStack[0]) if (s != null && s.StackSize > 0) list.Add(s);
            return list;
        }

        static string MarkValue(ItemStack stack, string name)
        {
            try
            {
                IAttribute a = stack.Attributes?[name];
                if (a == null) return null;
                object v = a.GetValue();
                return v == null ? "" : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
            }
            catch { return null; }
        }

        /// <summary>Looks at one backpack: how many bag slots the server has, how many the player's game is told of, and what is in the rest.</summary>
        public static Finding Read(IInventory inv, IWorldAccessor world)
        {
            var f = new Finding();
            if (!Reach(inv, out _, out ItemSlot[] slots, out _, out string error)) { f.Error = error; return f; }
            if (!(inv is InventoryBase basic)) { f.Error = inv.GetType().FullName + " is no InventoryBase"; return f; }
            f.Slots = slots.Length;
            f.Known = basic.CountForNetworkPacket;
            for (int i = f.Known; i < slots.Length; i++)
            {
                ItemStack stack = slots[i]?.Itemstack;
                if (stack == null) continue;
                var e = new Extra { Slot = i, Code = stack.Collectible?.Code?.ToString() ?? "?" };
                foreach (var (attribute, mod) in KnownMarks)
                {
                    string v = MarkValue(stack, attribute);
                    if (v == null) continue;
                    e.Marks.Add(v.Length == 0 ? attribute : attribute + "=" + v);
                    e.Mod ??= mod;
                    e.Throwaway = true;
                }
                // A bag of a mod's own (not the game's) is that mod's.
                string domain = stack.Collectible?.Code?.Domain;
                if (e.Mod == null && domain != null && !ModSnapshot.IsGameMod(domain)) e.Mod = domain;
                foreach (ItemStack s in Contents(stack, world)) { e.Stacks++; e.Items += s.StackSize; }
                f.Bags.Add(e);
            }
            return f;
        }

        /// <summary>
        /// Takes the backpack back to the bag slots the player's game knows of. The bags in the other slots and what
        /// they hold are taken out first, the slots emptied without telling anyone (a slot the player's game doesn't
        /// have must never be sent to it), the slots cut off and the bags' slots made again, and only then is
        /// everything handed to <paramref name="give"/>, which returns what didn't fit (or null), for
        /// <paramref name="drop"/>. A throwaway sack of a known mod isn't given back; what was in it is.
        /// Nothing happens to a backpack that already has no more slots than the player's game knows of (Vintage WoW
        /// Gen trims them too, and with Vintage WoW installed the player's game is told of all of them).
        /// <paramref name="keepMarked"/>: the mod that made the sacks is installed, so they are real bags and go back too.
        /// </summary>
        public static Trimmed Trim(InventoryBase inv, IWorldAccessor world, System.Func<ItemStack, ItemStack> give, Action<ItemStack> drop, bool keepMarked = false)
        {
            var r = new Trimmed();
            if (!Reach(inv, out FieldInfo slotsField, out ItemSlot[] slots, out BagInventory bags, out string error)) { r.Error = error; return r; }
            int keep = inv.CountForNetworkPacket;
            r.Before = slots.Length;
            r.After = slots.Length;
            if (keep < 0 || slots.Length <= keep) { r.AlreadyTrimmed = true; return r; }

            var back = new List<ItemStack>();
            for (int i = keep; i < slots.Length; i++)
            {
                ItemSlot slot = slots[i];
                ItemStack bag = slot?.Itemstack;
                if (bag == null) continue;
                foreach (ItemStack s in Contents(bag, world)) back.Add(s.Clone());
                bool throwaway = !keepMarked && KnownMarks.Any(m => MarkValue(bag, m.attribute) != null);
                if (throwaway) r.SacksLeft++;
                else
                {
                    // The bag goes back empty: what it held is given back on its own. Without its saved slots the
                    // game makes them again, empty, the next time it is worn.
                    ItemStack empty = bag.Clone();
                    empty.Attributes?.RemoveAttribute("backpack");
                    back.Add(empty);
                    r.BagsBack++;
                }
                // Straight into the slot: MarkDirty would send the player's game a slot it doesn't have.
                slot.Itemstack = null;
            }
            ItemSlot[] kept = slots.Take(keep).ToArray();
            slotsField.SetValue(inv, kept);
            bags.ReloadBagInventory(inv, kept);
            r.After = kept.Length;

            foreach (ItemStack s in back)
            {
                int size = s.StackSize;
                r.Taken += size;
                ItemStack left = null;
                try { left = give?.Invoke(s); }
                catch { left = s; }
                int leftover = left == null ? 0 : Math.Max(0, Math.Min(size, left.StackSize));
                r.Given += size - leftover;
                if (leftover > 0)
                {
                    ItemStack rest = left.Clone();
                    rest.StackSize = leftover;
                    r.Dropped += leftover;
                    try { drop?.Invoke(rest); } catch { }
                    r.Stacks.Add(rest);
                }
            }
            return r;
        }

        /// <summary>How many of a kind of item a player has, in all of their inventories but the creative one (which has everything).</summary>
        public static int CountOf(IPlayer player, ItemStack like, IWorldAccessor world)
        {
            int n = 0;
            var inventories = player?.InventoryManager?.Inventories;
            if (inventories == null) return 0;
            foreach (IInventory inv in inventories.Values)
            {
                if (inv == null || inv.ClassName == GlobalConstants.creativeInvClassName) continue;
                foreach (ItemSlot slot in inv)
                {
                    ItemStack s = slot?.Itemstack;
                    if (s != null && s.Equals(world, like, GlobalConstants.IgnoredStackAttributes)) n += s.StackSize;
                }
            }
            return n;
        }

        /// <summary>
        /// Gives a stack to a player with the game's TryGiveItemstack and returns what didn't fit. How much went in is
        /// counted in the player's inventories: when a whole stack goes into an empty slot the game moves the stack
        /// itself there, so the stack handed over can't say.
        /// </summary>
        public static ItemStack GiveTo(IPlayer player, ItemStack stack, IWorldAccessor world)
        {
            if (player?.InventoryManager == null) return stack;
            int size = stack.StackSize;
            int before = CountOf(player, stack, world);
            try { player.InventoryManager.TryGiveItemstack(stack.Clone(), true); } catch { }
            int given = Math.Max(0, Math.Min(size, CountOf(player, stack, world) - before));
            if (given >= size) return null;
            ItemStack left = stack.Clone();
            left.StackSize = size - given;
            return left;
        }

        /// <summary>The backpacks other mods (and the tests) asked the doctor to look at too, from the game's object cache.</summary>
        public static List<(string name, InventoryBase inv, Action<ItemStack> give)> Others(ICoreAPI api)
        {
            var list = new List<(string, InventoryBase, Action<ItemStack>)>();
            try
            {
                if (api?.ObjectCache == null || !api.ObjectCache.TryGetValue(CacheKey, out object o) || !(o is IDictionary d)) return list;
                foreach (DictionaryEntry e in d)
                {
                    // (Only with somewhere for what is given back to go: the fix must never lose a thing.)
                    if (e.Value is Tuple<InventoryBase, Action<ItemStack>> t && t.Item1 != null && t.Item2 != null) list.Add((e.Key as string ?? "?", t.Item1, t.Item2));
                }
            }
            catch { }
            return list;
        }
    }
}
