using System;
using System.Collections.Generic;
using System.Linq;
using ProtoBuf;
using Vintagestory.API.Common;

namespace VintageDoctor
{
    /// <summary>What one mod (or, with an empty domain, everybody) has in a creative tab: how many, and numbers that stand for which and in which order.</summary>
    [ProtoContract]
    public class TabPart
    {
        [ProtoMember(1)] public int Tab;
        [ProtoMember(2)] public string Domain;
        [ProtoMember(3)] public int Count;
        /// <summary>The codes in order; the codes whatever their order; and the same two with what the stacks hold.</summary>
        [ProtoMember(4)] public ulong Order;
        [ProtoMember(5)] public ulong What;
        [ProtoMember(6)] public ulong FullOrder;
        [ProtoMember(7)] public ulong FullWhat;
    }

    /// <summary>
    /// A fingerprint of the creative inventory's tabs on one side (1.17.0). When a player takes something out of a tab
    /// their game tells the server the tab's number and the place in it, nothing more, and the server hands out what its
    /// own list has there. Two lists that differ hand out the wrong thing.
    /// </summary>
    [ProtoContract]
    public class TabPrint
    {
        [ProtoMember(1)] public string[] Tabs;
        [ProtoMember(2)] public TabPart[] Parts;

        static ulong Hash(string s, ulong h = 14695981039346656037UL)
        {
            foreach (char c in s) { h ^= c; h *= 1099511628211UL; }
            return h;
        }

        static string Code(CollectibleObject c) => (c is Block ? "b" : "i") + c.Code;

        /// <summary>The number that stands for these things in this order.</summary>
        public static ulong OrderOf(IEnumerable<CollectibleObject> things)
        {
            ulong order = 0;
            unchecked { foreach (CollectibleObject c in things) order = order * 31 + Hash(Code(c)); }
            return order;
        }

        /// <summary>
        /// The tabs as the game fills them: the blocks sorted by material, then the items sorted by tool, each into the
        /// tabs it names, then its ready-made stacks. Reads only what no longer changes once the world has started.
        /// </summary>
        /// <remarks>
        /// A player's game gets the ready-made stacks from the server as numbers, and only looks up which thing each is
        /// when it fills the tabs. So they are looked up here too; without that they were left out on the player's side
        /// alone, and tabs that were alike were said to differ (until 1.25.1).
        /// </remarks>
        public static TabPrint Of(IEnumerable<Block> blocks, IEnumerable<Item> items)
        {
            var blockById = new Dictionary<int, CollectibleObject>();
            var itemById = new Dictionary<int, CollectibleObject>();
            foreach (Block b in blocks) if (b?.Code != null) blockById[b.BlockId] = b;
            foreach (Item i in items) if (i?.Code != null) itemById[i.ItemId] = i;
            CollectibleObject Thing(ItemStack stack)
            {
                if (stack == null) return null;
                return (stack.Class == EnumItemClass.Block ? blockById : itemById).TryGetValue(stack.Id, out CollectibleObject c) ? c : stack.Collectible;
            }
            var tabs = new List<string>();
            var parts = new Dictionary<(string tab, string domain), TabPart>();
            void Put(string tab, CollectibleObject c, ItemStack stack)
            {
                int index = tabs.IndexOf(tab);
                if (index < 0) { index = tabs.Count; tabs.Add(tab); }
                ulong plain = Hash(Code(c)), full = plain;
                if (stack?.Attributes != null && stack.Attributes.Count > 0) { try { full = Hash(stack.Attributes.ToJsonToken(), plain); } catch { } }
                foreach (string domain in new[] { "", c.Code.Domain })
                {
                    if (!parts.TryGetValue((tab, domain), out TabPart p)) parts[(tab, domain)] = p = new TabPart { Tab = index, Domain = domain };
                    p.Count++;
                    unchecked { p.Order = p.Order * 31 + plain; p.What += plain; p.FullOrder = p.FullOrder * 31 + full; p.FullWhat += full; }
                }
            }
            IEnumerable<CollectibleObject> all = blocks.OrderBy(b => b?.BlockMaterial).Cast<CollectibleObject>().Concat(items.OrderBy(i => i?.Tool));
            foreach (CollectibleObject c in all)
            {
                if (c?.Code == null) continue;
                if (c.CreativeInventoryTabs != null) foreach (string tab in c.CreativeInventoryTabs) if (tab != null) Put(tab, c, null);
                if (c.CreativeInventoryStacks == null) continue;
                foreach (CreativeTabAndStackList list in c.CreativeInventoryStacks)
                {
                    if (list?.Tabs == null || list.Stacks == null) continue;
                    foreach (string tab in list.Tabs)
                        foreach (JsonItemStack s in list.Stacks)
                        {
                            ItemStack stack = s?.ResolvedItemstack;
                            CollectibleObject thing = Thing(stack);
                            if (thing?.Code != null) Put(tab, thing, stack);
                        }
                }
            }
            return new TabPrint { Tabs = tabs.ToArray(), Parts = parts.Values.ToArray() };
        }

        public sealed class Difference
        {
            public string Tab;
            /// <summary>The mods whose things differ; empty when it is only how the mods' things are mixed, or the tabs themselves.</summary>
            public List<string> Domains = new List<string>();
            public int Player, Server;
            /// <summary>The same things in another order; else there are things only one side has.</summary>
            public bool OnlyOrder;
            /// <summary>It is about the row of tabs, not what is in one: the tabs' numbers don't fit.</summary>
            public bool TabRow;
        }

        /// <summary>
        /// Where the player's tabs and the server's differ. Stacks with the same code whose contents differ aren't told:
        /// the two sides may write the same contents differently.
        /// </summary>
        public static List<Difference> Compare(TabPrint player, TabPrint server)
        {
            var found = new List<Difference>();
            string[] mine = player?.Tabs ?? new string[0], theirs = server?.Tabs ?? new string[0];
            if (!mine.SequenceEqual(theirs))
            {
                bool same = mine.OrderBy(t => t, StringComparer.Ordinal).SequenceEqual(theirs.OrderBy(t => t, StringComparer.Ordinal));
                found.Add(new Difference { TabRow = true, OnlyOrder = same, Player = mine.Length, Server = theirs.Length, Tab = string.Join(", ", same ? mine.Where((t, i) => t != theirs[i]).Take(6) : mine.Except(theirs).Concat(theirs.Except(mine)).Take(6)) });
            }
            Dictionary<(string, string), TabPart> Index(TabPrint p, string[] names) => (p?.Parts ?? new TabPart[0]).Where(k => k.Tab >= 0 && k.Tab < names.Length).GroupBy(k => (names[k.Tab], k.Domain ?? "")).ToDictionary(g => g.Key, g => g.First());
            var here = Index(player, mine);
            var there = Index(server, theirs);
            var none = new TabPart();
            foreach (string tab in mine.Intersect(theirs))
            {
                TabPart a = here.TryGetValue((tab, ""), out TabPart p) ? p : none, b = there.TryGetValue((tab, ""), out p) ? p : none;
                bool what = a.Count != b.Count || a.What != b.What;
                bool order = a.Order != b.Order || (a.FullWhat == b.FullWhat && a.FullOrder != b.FullOrder);
                if (!what && !order) continue;
                var d = new Difference { Tab = tab, Player = a.Count, Server = b.Count, OnlyOrder = !what };
                foreach (string domain in here.Keys.Concat(there.Keys).Where(k => k.Item1 == tab && k.Item2.Length > 0).Select(k => k.Item2).Distinct())
                {
                    TabPart x = here.TryGetValue((tab, domain), out p) ? p : none, y = there.TryGetValue((tab, domain), out p) ? p : none;
                    if (what ? x.Count != y.Count || x.What != y.What : x.Order != y.Order || (x.FullWhat == y.FullWhat && x.FullOrder != y.FullOrder)) d.Domains.Add(domain);
                }
                found.Add(d);
            }
            return found;
        }
    }
}
