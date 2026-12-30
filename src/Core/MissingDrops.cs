using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>
    /// What blocks and creatures drop, traders deal in, loot vessels hold and pans find, where the thing named isn't in the game
    /// (1.21.0). The log has a line for some of it (blocks' and creatures' drops, at start); a trader's list is only looked through when
    /// a trader is met, a vessel's when one is broken, and neither line says whose list it was. So the lists themselves are
    /// read, once, when the game has everything loaded. Creatures' drops are the exception: the game takes what it can't find out of
    /// their list, and only its line in the log is left (<see cref="LogScan.CreatureDrops"/>).
    /// </summary>
    public static class MissingDrops
    {
        public sealed class One
        {
            /// <summary>"block", "creature", "sell", "buy", "vessel", "pan", or "tradefile" (a list of trades that isn't there).</summary>
            public string Kind;
            /// <summary>The mod whose the thing with the list is; the game's own things, changed by a mod's patch, count to the mod whose thing is named.</summary>
            public string Owner;
            /// <summary>The thing with the list (one of them) and how many name this.</summary>
            public string Thing;
            public int Count;
            /// <summary>What is named and isn't there.</summary>
            public string Code;
        }

        static List<One> found;
        static readonly object gate = new object();
        public static int LookedAt { get; private set; }

        public static void Forget() { lock (gate) found = null; }

        /// <summary>Whether the thing a list names is there. A thing that the save remembers from a mod that is gone isn't.</summary>
        static bool There(IWorldAccessor world, bool block, AssetLocation code)
        {
            CollectibleObject c = block ? (CollectibleObject)world.GetBlock(code) : world.GetItem(code);
            return c != null && !c.IsMissing;
        }

        /// <summary>Everything but creatures' drops, which the log says (<paramref name="creatures"/>: which creature, what it was to drop).</summary>
        public static List<One> Of(ICoreServerAPI sapi, IEnumerable<(string creature, string code)> creatures)
        {
            lock (gate)
            {
                if (found == null)
                {
                    int looked = 0;
                    found = Read(sapi, ref looked);
                    LookedAt = looked;
                }
                var all = new List<One>(found);
                foreach (var g in (creatures ?? Enumerable.Empty<(string, string)>()).GroupBy(c => (Owner(c.creature, c.code), c.code)))
                    if (g.Key.Item1 != null) all.Add(new One { Kind = "creature", Owner = g.Key.Item1, Thing = g.First().creature, Count = g.Select(c => c.creature).Distinct().Count(), Code = g.Key.code });
                return all;
            }
        }

        static string DomainOf(string code) { int colon = code?.IndexOf(':') ?? -1; return colon > 0 ? code.Substring(0, colon) : "game"; }

        /// <summary>Whose fault it is, as well as can be told; null when both are the game's own.</summary>
        static string Owner(string thing, string code)
        {
            string of = DomainOf(thing), named = DomainOf(code);
            return !ModSnapshot.IsGameMod(of) ? of : !ModSnapshot.IsGameMod(named) ? named : null;
        }

        static List<One> Read(ICoreServerAPI sapi, ref int looked)
        {
            var all = new Dictionary<(string, string, string), One>();
            void Add(string kind, string thing, string code)
            {
                string owner = kind == "tradefile" ? DomainOf(thing) : Owner(thing, code);
                if (owner == null) return;
                if (!all.TryGetValue((kind, owner, code), out One one)) all[(kind, owner, code)] = one = new One { Kind = kind, Owner = owner, Thing = thing, Code = code };
                one.Count++;
            }
            IWorldAccessor world = sapi.World;
            foreach (Block b in world.Blocks)
            {
                if (b?.Code == null || b.IsMissing) continue;
                if (b.Drops != null)
                    foreach (BlockDropItemStack d in b.Drops)
                    {
                        if (d?.Code == null) continue;
                        looked++;
                        if (d.ResolvedItemstack?.Collectible is { IsMissing: false }) continue;
                        if (!There(world, d.Type == EnumItemClass.Block, d.Code)) Add("block", b.Code.ToString(), d.Code.ToString());
                    }
                if (!(b.Attributes?.Token is JObject)) continue;
                foreach (var (type, code) in Entries(b.Attributes["lootList"], "codes", "game")) { looked++; if (!There(world, type, code)) Add("vessel", b.Code.ToString(), code.ToString()); }
                if (b.Attributes["panningDrops"].Token is JObject pans)
                    foreach (var pan in pans)
                        foreach (var (type, code) in Entries(new JsonObject(pan.Value), "code", "game")) { looked++; if (!There(world, type, code)) Add("pan", b.Code.ToString(), code.ToString()); }
            }
            foreach (EntityProperties e in world.EntityTypes)
            {
                JsonObject attributes = e?.Attributes;
                if (e?.Code == null || !(attributes?.Token is JObject)) continue;
                JsonObject trades = attributes["tradeProps"];
                string domain = "game", file = attributes["tradePropsFile"].AsString(null);
                if (file != null)
                {
                    AssetLocation at = AssetLocation.Create(file, e.Code.Domain).WithPathAppendixOnce(".json");
                    IAsset asset = sapi.Assets.TryGet(at);
                    if (asset == null) { Add("tradefile", e.Code.ToString(), at.ToString()); continue; }
                    // (a code without a mod's name in such a file is taken for the file's own mod's)
                    domain = at.Domain;
                    try { trades = JsonObject.FromJson(asset.ToText()); } catch { continue; }
                }
                if (!trades.Exists) continue;
                foreach (var (part, kind) in new[] { ("selling", "sell"), ("buying", "buy") })
                    foreach (var (type, code) in Entries(trades[part]["list"], "code", domain)) { looked++; if (!There(world, type, code)) Add(kind, e.Code.ToString(), code.ToString()); }
            }
            return all.Values.ToList();
        }

        /// <summary>The things a list of the game's kind names: each entry has a type (a block, when it says none) and one code or several. Ones with a place to be filled in ("{rocktype}") are left out.</summary>
        public static List<(bool block, AssetLocation code)> Entries(JsonObject list, string codes, string domain)
        {
            var named = new List<(bool, AssetLocation)>();
            if (!(list?.Token is JArray)) return named;
            foreach (JsonObject one in list.AsArray(Array.Empty<JsonObject>()))
            {
                if (!(one?.Token is JObject)) continue;
                bool block = !string.Equals(one["type"].AsString("block"), "item", StringComparison.OrdinalIgnoreCase);
                JToken said = one[codes].Token;
                foreach (JToken code in said is JArray several ? several.Children() : said == null ? Enumerable.Empty<JToken>() : new[] { said })
                {
                    string text = code.Type == JTokenType.String ? (string)code : null;
                    if (string.IsNullOrWhiteSpace(text) || text.IndexOf('{') >= 0 || text.IndexOf('*') >= 0) continue;
                    named.Add((block, AssetLocation.Create(text, domain)));
                }
            }
            return named;
        }
    }
}
