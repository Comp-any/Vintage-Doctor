using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;

namespace VintageDoctor
{
    /// <summary>Where the files of world generation are read from: the game's assets, or the self-test's made-up ones.</summary>
    public sealed class WorldGenSource
    {
        /// <summary>
        /// Every mod's files whose path begins with this ("worldgen/structures.json", "worldgen/story/"), read, in the
        /// order the game goes through them: the mod (asset domain), the path and the text.
        /// </summary>
        public System.Func<string, List<(string domain, string path, string text)>> Files;
        /// <summary>The paths of the files that begin with this, not read: one mod's, or every mod's for a null domain.</summary>
        public System.Func<string, string, List<(string domain, string path)>> Paths;
        /// <summary>One file's text (mod, path); null when it isn't there.</summary>
        public System.Func<string, string, string> Text;
        /// <summary>Whether a block or an item of this name ("game:soil-low-normal") is in the game.</summary>
        public System.Func<string, bool> BlockExists, ItemExists;
        /// <summary>
        /// A structure file's block and item names as the game looks them up: a structure saved with an older game has
        /// the names that were changed since swapped for the new ones first (the game version it was saved with, its
        /// blocks, its items; both changed in place). Null: as they are.
        /// </summary>
        public Action<string, Dictionary<int, string>, Dictionary<int, string>> Rename;
        /// <summary>
        /// The mod a file came with, when that isn't the mod its name says (the name and the path): a mod can ship a
        /// file under the game's name or another mod's. Null: the file is its name's own.
        /// </summary>
        public System.Func<string, string, string> Owner;

        /// <summary>The game's own files and names (on the server, where world generation's files are).</summary>
        public static WorldGenSource Of(ICoreAPI api)
        {
            return new WorldGenSource
            {
                Files = begins =>
                {
                    var list = new List<(string, string, string)>();
                    foreach (IAsset a in api.Assets.GetMany(begins, null, true))
                    {
                        string text;
                        try { text = a.ToText(); } catch { continue; }
                        list.Add((a.Location.Domain, a.Location.Path, text));
                    }
                    return list;
                },
                Paths = (domain, begins) => api.Assets.GetLocations(begins, domain).Select(l => (l.Domain, l.Path)).ToList(),
                Text = (domain, path) => { try { return api.Assets.TryGet(new AssetLocation(domain, path))?.ToText(); } catch { return null; } },
                BlockExists = code => { try { return api.World.GetBlock(new AssetLocation(code)) != null; } catch { return false; } },
                ItemExists = code => { try { return api.World.GetItem(new AssetLocation(code)) != null; } catch { return false; } },
                Rename = (version, blocks, items) =>
                {
                    // The game's own renaming (BlockSchematic.Remap), on a structure that holds nothing but the names.
                    if (BlockSchematic.BlockRemaps == null || BlockSchematic.ItemRemaps == null) return;
                    var s = new BlockSchematic { GameVersion = version };
                    foreach (var kv in blocks) s.BlockCodes[kv.Key] = new AssetLocation(kv.Value);
                    foreach (var kv in items) s.ItemCodes[kv.Key] = new AssetLocation(kv.Value);
                    s.Remap();
                    foreach (var kv in s.BlockCodes) blocks[kv.Key] = kv.Value.ToString();
                    foreach (var kv in s.ItemCodes) items[kv.Key] = kv.Value.ToString();
                },
            };
        }
    }

    /// <summary>
    /// What the mods' world generation files say, read the way the game reads them when a world starts, and what is
    /// wrong in them: a file that stops the game reading every mod's structures, groups of structures the game can't
    /// set up, structures that name blocks that don't exist, and heights and names two mods share without knowing.
    ///
    /// The game (GenStructures.LoadStructures, 1.22) reads "worldgen/structures.json" from every mod and goes through
    /// each one's rocktypeRemapGroups, schematicYOffsets and structures without checking that they are there: one file
    /// without them and the whole of it fails ("Error during Init worldgen for ...GenStructures"), after which the game
    /// writes an error for every piece of land it makes. "worldgen/villages.json" (villageTypes) and
    /// "worldgen/storystructures.json" are read the same way. A group that can't be set up (WorldGenStructure.Init: a
    /// structure file that isn't there, a pattern that matches none, a block that doesn't exist) is given up on with
    /// "The following exception occurred while initialising structure for worldgen". A name without a mod in front of
    /// it ("sickhut", "soil-low-normal") is looked for in the mod the file is in, not in the game. Height offsets are
    /// kept by the structure file's path without its mod, and the first file to give one wins.
    /// </summary>
    public sealed class WorldGenScan
    {
        /// <summary>A file that stops the game reading everyone's: the parts it lacks.</summary>
        public sealed class BrokenFile
        {
            public string Domain, Path;
            /// <summary>The part of the game that reads it, by its class: "GenStructures" or "GenStoryStructures".</summary>
            public string System;
            public List<string> Lacks = new List<string>();
        }

        /// <summary>A group of structures the game can't set up. Kind: nofile, nomatch, nolayer, noinside, noremap.</summary>
        public sealed class GroupFault
        {
            public string Domain, Code, Kind, What;
            /// <summary>
            /// A story location rather than a group of structures. The game sets all of those up in one go without
            /// carrying on past one that fails, so what only loses a group here stops every story location there.
            /// </summary>
            public bool Story;
            /// <summary>The story location can be set up, but never placed ("nodepend", "latedepend").</summary>
            public bool NeverPlaced => Kind == "nodepend" || Kind == "latedepend";
        }

        /// <summary>A structure file that names blocks or items the game doesn't have.</summary>
        public sealed class SchematicFault
        {
            public string Domain, Path;
            /// <summary>The name the file goes by ("game" for one a mod ships under the game's name); <see cref="Domain"/> is whose it is.</summary>
            public string FileDomain;
            public List<string> Blocks = new List<string>(), Items = new List<string>();
        }

        /// <summary>
        /// A structure placed at another height than its mod says: the height another mod (or the game) gave a structure
        /// of the same name is used. Own: what the mod itself says (null: nothing); HasFile: the mod has a structure
        /// of that name (otherwise it only tried to change someone else's).
        /// </summary>
        public sealed class OffsetClash { public string Domain, Key, From; public int Used; public int? Own; public bool HasFile; }

        /// <summary>
        /// A mod's "chanceMultiplier" (how often structures or villages are placed), which the game never uses: it
        /// takes that number from its own file alone.
        /// </summary>
        public sealed class IgnoredChance { public string Domain, Path; public double Own; public double? Games; }

        public readonly List<IgnoredChance> IgnoredChances = new List<IgnoredChance>();
        /// <summary>
        /// The other mods whose blocks and items a mod's structures are built from, with in how many of its structure
        /// files (filled as the structures are looked into).
        /// </summary>
        public readonly Dictionary<string, Dictionary<string, int>> BuiltFrom = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        public readonly List<BrokenFile> BrokenFiles = new List<BrokenFile>();
        public readonly List<GroupFault> GroupFaults = new List<GroupFault>();
        public readonly List<SchematicFault> SchematicFaults = new List<SchematicFault>();
        public readonly List<OffsetClash> OffsetClashes = new List<OffsetClash>();
        /// <summary>Every group of structures by its name: the mods that have one of that name ("game" for the game's), in the order read.</summary>
        public readonly Dictionary<string, List<string>> GroupDomains = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        /// <summary>The story locations' names.</summary>
        public readonly HashSet<string> StoryCodes = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>The kinds of villages there are: a locator map can lead to one of those too.</summary>
        public readonly HashSet<string> VillageCodes = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Mods' files with groups of structures, and their groups (the game's own aren't counted).</summary>
        public int Files, Groups;
        /// <summary>The mods' own story locations.</summary>
        public int StoryLocations;
        /// <summary>Mods' structure files, and how many of them have been looked into so far.</summary>
        public int SchematicsTotal, SchematicsRead;
        public string Error;
        readonly Queue<(string domain, string owner, string path)> pending = new Queue<(string, string, string)>();

        public bool SchematicsDone => pending.Count == 0;

        const string SchematicsFolder = "worldgen/schematics/";
        public const string StructuresSystem = "GenStructures", StorySystem = "GenStoryStructures";
        static readonly string[] StructureParts = { "structures", "rocktypeRemapGroups", "schematicYOffsets" };

        static bool IsGame(string domain) => ModSnapshot.IsGameMod(domain);

        /// <summary>Reads the files (not yet what is inside the structures: <see cref="ReadSchematics"/>). Never throws.</summary>
        public static WorldGenScan Read(WorldGenSource src)
        {
            var scan = new WorldGenScan();
            try { scan.ReadFiles(src); }
            catch (Exception e) { scan.Error = e.GetType().Name + ": " + e.Message; }
            return scan;
        }

        static JObject Parse(string text)
        {
            try { return JObject.Parse(text ?? ""); } catch { return null; }
        }

        static JToken Get(JObject o, string name)
        {
            JToken t = o?.GetValue(name, StringComparison.OrdinalIgnoreCase);
            return t == null || t.Type == JTokenType.Null ? null : t;
        }

        static string Str(JToken t)
        {
            return t != null && (t.Type == JTokenType.String || t.Type == JTokenType.Integer || t.Type == JTokenType.Float) ? t.ToString() : null;
        }

        void Lacking(string domain, string path, JObject o, string system, params string[] parts)
        {
            var lacks = parts.Where(p => Get(o, p) == null).ToList();
            if (lacks.Count > 0) BrokenFiles.Add(new BrokenFile { Domain = domain, Path = path, System = system, Lacks = lacks });
        }

        /// <summary>"mod:name" as the game reads a name in a mod's file: the file's own mod when none is given.</summary>
        static void Split(string name, string fileDomain, out string domain, out string path)
        {
            int colon = name.IndexOf(':');
            if (colon > 0) { domain = name.Substring(0, colon); path = name.Substring(colon + 1); }
            else { domain = fileDomain; path = name; }
        }

        static string DomainIn(string code)
        {
            int colon = code == null ? -1 : code.IndexOf(':');
            return colon > 0 ? code.Substring(0, colon) : "game";
        }

        static string Full(string name, string fileDomain)
        {
            Split(name, fileDomain, out string d, out string p);
            return d + ":" + p;
        }

        static double? Number(JToken t) => t != null && (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) ? (double)t : (double?)null;

        /// <summary>The mods' own "chanceMultiplier" in one of the files the game takes it from its own alone.</summary>
        void Chances(List<(string domain, string owner, string path, JObject o)> files)
        {
            // The file under the game's own name is the one whose number counts, whoever shipped it.
            double? games = null;
            foreach (var (domain, _, _, o) in files) if (domain == "game") { games = Number(Get(o, "chanceMultiplier")); break; }
            foreach (var (domain, owner, path, o) in files)
            {
                if (IsGame(owner) || domain == "game") continue;
                double? own = Number(Get(o, "chanceMultiplier"));
                if (own.HasValue && (!games.HasValue || Math.Abs(own.Value - games.Value) > 0.0001)) IgnoredChances.Add(new IgnoredChance { Domain = owner, Path = path, Own = own.Value, Games = games });
            }
        }

        /// <summary>
        /// Whose a file is: the mod it came with. That is the mod its name says, unless another mod ships it under
        /// that name (a file in the game's own folder, "assets/game/...", is the game's by name and that mod's in fact).
        /// </summary>
        static string OwnerOf(WorldGenSource src, string domain, string path)
        {
            string owner = null;
            try { owner = src.Owner?.Invoke(domain, path); } catch { }
            return string.IsNullOrEmpty(owner) ? domain : owner;
        }

        void ReadFiles(WorldGenSource src)
        {
            var remapGroups = new HashSet<string>(StringComparer.Ordinal);
            var offsets = new Dictionary<string, (string owner, int value)>(StringComparer.Ordinal);
            var own = new Dictionary<string, int>(StringComparer.Ordinal);   // "mod|name" -> the height that mod gives
            var read = new List<(string domain, string owner, string path, JObject o)>();

            // ---- every mod's structures.json, as GenStructures.LoadStructures goes through them
            foreach (var (domain, path, text) in src.Files("worldgen/structures.json"))
            {
                if (path != "worldgen/structures.json") continue;
                JObject o = Parse(text);
                if (o == null) continue;   // the game says so itself ("Syntax error in json file") and leaves the file out
                string owner = OwnerOf(src, domain, path);
                read.Add((domain, owner, path, o));
                if (!IsGame(owner)) { Files++; Lacking(owner, path, o, StructuresSystem, StructureParts); }
                if (Get(o, "rocktypeRemapGroups") is JObject groups) foreach (JProperty p in groups.Properties()) remapGroups.Add(p.Name);
                if (Get(o, "schematicYOffsets") is JObject ys)
                {
                    foreach (JProperty p in ys.Properties())
                    {
                        if (p.Value.Type != JTokenType.Integer && p.Value.Type != JTokenType.Float) continue;
                        int v = (int)Math.Round((double)p.Value);
                        own[owner + "|" + p.Name] = v;
                        if (!offsets.ContainsKey(p.Name)) offsets[p.Name] = (owner, v);
                    }
                }
            }
            foreach (var (domain, owner, path, o) in read) ReadGroups(src, domain, owner, o, remapGroups);
            Chances(read);

            // ---- villages and story locations are read the same way
            var villages = new List<(string domain, string owner, string path, JObject o)>();
            foreach (var (domain, path, text) in src.Files("worldgen/villages.json"))
            {
                if (path != "worldgen/villages.json") continue;
                JObject o = Parse(text);
                if (o == null) continue;
                string owner = OwnerOf(src, domain, path);
                villages.Add((domain, owner, path, o));
                if (!IsGame(owner)) Lacking(owner, path, o, StructuresSystem, "villageTypes");
                if (Get(o, "villageTypes") is JArray kinds)
                    foreach (JToken k in kinds) { string code = Str(Get(k as JObject, "code")); if (code != null) VillageCodes.Add(code); }
            }
            Chances(villages);

            // Story locations (GenStoryStructures.InitWorldGen): every mod's file is put together into one list, in
            // this order, and each location is then placed at a distance from "spawn" or from one earlier in the list.
            var story = new List<(string domain, string owner, string path, JObject o)>();
            var storyRemaps = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (domain, path, text) in src.Files("worldgen/storystructures.json"))
            {
                if (path != "worldgen/storystructures.json") continue;
                JObject o = Parse(text);
                if (o == null) continue;
                string owner = OwnerOf(src, domain, path);
                story.Add((domain, owner, path, o));
                if (!IsGame(owner)) Lacking(owner, path, o, StorySystem, StructureParts);
                if (Get(o, "rocktypeRemapGroups") is JObject groups) foreach (JProperty p in groups.Properties()) storyRemaps.Add(p.Name);
                if (Get(o, "structures") is JArray list)
                    foreach (JToken t in list) { string code = Str(Get(t as JObject, "code")); if (code != null) StoryCodes.Add(code); }
            }
            var earlier = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (domain, owner, path, o) in story)
            {
                if (!(Get(o, "structures") is JArray list)) continue;
                foreach (JToken t in list)
                {
                    if (!(t is JObject g)) continue;
                    string code = Str(Get(g, "code")) ?? "?";
                    if (!IsGame(owner))
                    {
                        StoryLocations++;
                        GroupFaultsOf(src, domain, owner, code, g, storyRemaps, true);
                        string near = Str(Get(g, "dependsOnStructure"));
                        if (string.IsNullOrEmpty(near)) GroupFaults.Add(new GroupFault { Domain = owner, Code = code, Kind = "nodepend", What = "", Story = true });
                        else if (near != "spawn" && !earlier.Contains(near))
                            GroupFaults.Add(new GroupFault { Domain = owner, Code = code, Kind = StoryCodes.Contains(near) ? "latedepend" : "nodepend", What = near, Story = true });
                    }
                    earlier.Add(code);
                }
            }
            // The structures of a story location's surroundings ("worldgen/story/<location>/structures.json"): each file is set up by itself.
            foreach (var (domain, path, text) in src.Files("worldgen/story/"))
            {
                if (!path.EndsWith("/structures.json", StringComparison.Ordinal)) continue;
                JObject o = Parse(text);
                if (o == null) continue;
                string owner = OwnerOf(src, domain, path);
                if (!IsGame(owner)) { Files++; Lacking(owner, path, o, StructuresSystem, "structures"); }
                var itsGroups = new HashSet<string>(StringComparer.Ordinal);
                if (Get(o, "rocktypeRemapGroups") is JObject groups) foreach (JProperty p in groups.Properties()) itsGroups.Add(p.Name);
                ReadGroups(src, domain, owner, o, itsGroups);
            }

            // ---- mods' structure files: which are placed at a height someone else gave, and all of them to look into later
            var theirs = src.Paths(null, SchematicsFolder).Where(l => l.path.EndsWith(".json", StringComparison.Ordinal))
                .Select(l => (l.domain, owner: OwnerOf(src, l.domain, l.path), l.path)).Where(l => !IsGame(l.owner)).ToList();
            var keysOf = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (domain, owner, path) in theirs)
            {
                pending.Enqueue((domain, owner, path));
                string key = path.Substring(SchematicsFolder.Length, path.Length - SchematicsFolder.Length - 5);
                keysOf.Add(owner + "|" + key);
                // A mod's file under the game's own name takes the game's file's place, height and all: nothing shared there.
                if (domain != owner && IsGame(domain)) continue;
                if (!offsets.TryGetValue(key, out var used) || used.owner == owner) continue;
                bool has = own.TryGetValue(owner + "|" + key, out int mine);
                if (has && mine == used.value) continue;
                OffsetClashes.Add(new OffsetClash { Domain = owner, Key = key, From = used.owner, Used = used.value, Own = has ? mine : (int?)null, HasFile = true });
            }
            SchematicsTotal = theirs.Count;
            // A height a mod gives to a structure that isn't its own, where someone gave another first: it is never used.
            foreach (var kv in own)
            {
                int bar = kv.Key.IndexOf('|');
                string owner = kv.Key.Substring(0, bar), key = kv.Key.Substring(bar + 1);
                if (IsGame(owner) || keysOf.Contains(kv.Key)) continue;
                var used = offsets[key];
                if (used.owner == owner || used.value == kv.Value) continue;
                OffsetClashes.Add(new OffsetClash { Domain = owner, Key = key, From = used.owner, Used = used.value, Own = kv.Value, HasFile = false });
            }
        }

        void ReadGroups(WorldGenSource src, string domain, string owner, JObject o, HashSet<string> remapGroups)
        {
            if (!(Get(o, "structures") is JArray list)) return;
            foreach (JToken t in list)
            {
                if (!(t is JObject g)) continue;
                string code = Str(Get(g, "code")) ?? "?";
                if (!GroupDomains.TryGetValue(code, out List<string> who)) GroupDomains[code] = who = new List<string>();
                who.Add(IsGame(owner) ? "game" : owner);
                if (IsGame(owner)) continue;
                Groups++;
                GroupFaultsOf(src, domain, owner, code, g, remapGroups, false);
            }
        }

        static List<string> Names(JToken t)
        {
            var names = new List<string>();
            if (t is JArray a) foreach (JToken n in a) { string s = Str(n); if (!string.IsNullOrWhiteSpace(s)) names.Add(s.Trim()); }
            else { string s = Str(t); if (!string.IsNullOrWhiteSpace(s)) names.Add(s.Trim()); }
            return names;
        }

        /// <summary>What WorldGenStructure.Init would throw on, in its order: the structure files, then the blocks it names, then its list of rock replacements.</summary>
        void GroupFaultsOf(WorldGenSource src, string domain, string owner, string code, JObject g, HashSet<string> remapGroups, bool story)
        {
            // (Names without a mod in front are looked for under the name the file itself goes by, "domain"; whose the file is, "owner", is who is told.)
            void Fault(string kind, string what) => GroupFaults.Add(new GroupFault { Domain = owner, Code = code, Kind = kind, What = what, Story = story });

            List<string> schematics = Names(Get(g, "schematics"));
            int found = 0;
            bool gone = false;
            foreach (string name in schematics)
            {
                Split(name, domain, out string d, out string p);
                if (p.EndsWith("*", StringComparison.Ordinal))
                {
                    found += src.Paths(d, SchematicsFolder + p.Substring(0, p.Length - 1)).Count;
                    continue;
                }
                string file = (p.StartsWith(SchematicsFolder, StringComparison.Ordinal) ? p : SchematicsFolder + p) + (p.EndsWith(".json", StringComparison.Ordinal) ? "" : ".json");
                if (src.Paths(d, file).Any(l => l.path == file)) found++;
                else { gone = true; Fault("nofile", d + ":" + p); }
            }
            if (!gone && found == 0) Fault("nomatch", schematics.Count == 0 ? "" : string.Join(", ", schematics.Select(s => Full(s, domain))));

            foreach (string block in Names(Get(g, "replacewithblocklayers")))
                if (!src.BlockExists(Full(block, domain))) Fault("nolayer", Full(block, domain));
            if (!story)   // a story location isn't placed inside anything
                foreach (string block in Names(Get(g, "insideblockcodes")))
                    if (!src.BlockExists(Full(block, domain))) Fault("noinside", Full(block, domain));
            string remap = Str(Get(g, "rockTypeRemapGroup"));
            if (!string.IsNullOrEmpty(remap) && !remapGroups.Contains(remap)) Fault("noremap", remap);
        }

        /// <summary>
        /// Looks into the mods' structure files for blocks and items that don't exist, for as long as it is given
        /// (they can be many and big); what is left is looked into the next time. Never throws.
        /// </summary>
        public void ReadSchematics(WorldGenSource src, int budgetMs)
        {
            var watch = Stopwatch.StartNew();
            while (pending.Count > 0 && (budgetMs < 0 || watch.ElapsedMilliseconds < budgetMs))
            {
                var (domain, owner, path) = pending.Dequeue();
                SchematicsRead++;
                try
                {
                    string text = src.Text(domain, path);
                    if (text == null || !Header(text, out string version, out var blocks, out var items)) continue;
                    try { src.Rename?.Invoke(version, blocks, items); } catch { }
                    var fault = new SchematicFault { Domain = owner, Path = path, FileDomain = domain };
                    foreach (string code in blocks.Values.Distinct()) if (!src.BlockExists(code)) fault.Blocks.Add(code);
                    foreach (string code in items.Values.Distinct()) if (!src.ItemExists(code)) fault.Items.Add(code);
                    if (fault.Blocks.Count + fault.Items.Count > 0) SchematicFaults.Add(fault);
                    // Whose blocks and items it is built from, besides the game's and its own.
                    foreach (string other in blocks.Values.Concat(items.Values).Select(DomainIn).Distinct())
                    {
                        if (IsGame(other) || other == owner || other == domain) continue;
                        if (!BuiltFrom.TryGetValue(owner, out Dictionary<string, int> others)) BuiltFrom[owner] = others = new Dictionary<string, int>(StringComparer.Ordinal);
                        others[other] = others.TryGetValue(other, out int n) ? n + 1 : 1;
                    }
                }
                catch { }
            }
        }

        /// <summary>
        /// A structure file's game version and its lists of block and item names, without building the rest in memory
        /// (the blocks themselves are long lists of numbers).
        /// </summary>
        public static bool Header(string text, out string version, out Dictionary<int, string> blocks, out Dictionary<int, string> items)
        {
            version = null;
            blocks = new Dictionary<int, string>();
            items = new Dictionary<int, string>();
            using var reader = new JsonTextReader(new StringReader(text));
            if (!reader.Read() || reader.TokenType != JsonToken.StartObject) return false;
            while (reader.Read() && reader.TokenType != JsonToken.EndObject)
            {
                if (reader.TokenType != JsonToken.PropertyName) continue;
                string name = (string)reader.Value;
                if (!reader.Read()) break;
                if (string.Equals(name, "GameVersion", StringComparison.OrdinalIgnoreCase)) version = reader.Value as string;
                else if (string.Equals(name, "BlockCodes", StringComparison.OrdinalIgnoreCase) && reader.TokenType == JsonToken.StartObject) Codes(reader, blocks);
                else if (string.Equals(name, "ItemCodes", StringComparison.OrdinalIgnoreCase) && reader.TokenType == JsonToken.StartObject) Codes(reader, items);
                else reader.Skip();
            }
            return true;
        }

        static void Codes(JsonTextReader reader, Dictionary<int, string> into)
        {
            while (reader.Read() && reader.TokenType != JsonToken.EndObject)
            {
                if (reader.TokenType != JsonToken.PropertyName) continue;
                string key = (string)reader.Value;
                if (!reader.Read()) break;
                if (reader.TokenType == JsonToken.String && int.TryParse(key, out int id)) into[id] = (string)reader.Value;
                else reader.Skip();
            }
        }
    }

    /// <summary>
    /// What the game wrote to server-worldgen.log while making land: "An error was thrown in pass X when generating
    /// chunk column ...", each with its exception. The same error over and over is one kind with a count.
    /// </summary>
    public sealed class WorldGenErrors
    {
        public sealed class Kind
        {
            public string Pass, Error, Mod, Column;
            public List<string> Stack = new List<string>();
            public int Count;
            /// <summary>The game's record of these stops at its own loop: it doesn't say which step threw them, and the others like it don't settle it.</summary>
            public bool Bare;
            /// <summary>How many of <see cref="Count"/> were recorded without their step and are counted here because every other error like them comes from this step.</summary>
            public int Unplaced;
        }

        public string File;
        public bool Found;
        /// <summary>Only the end of a long file was read: there may have been more.</summary>
        public bool Truncated;
        public int Total;
        public readonly List<Kind> Kinds = new List<Kind>();

        static readonly Regex Thrown = new Regex(@"An error was thrown in pass (\w+) when generating chunk column X=(-?\d+),Z=(-?\d+)", RegexOptions.Compiled);
        static readonly Regex Dated = new Regex(@"^\d{1,2}\.\d{1,2}\.\d{4} \d{2}:\d{2}:\d{2}", RegexOptions.Compiled);
        static readonly Regex Entry = new Regex(@"^\d{1,2}\.\d{1,2}\.\d{4} \d{2}:\d{2}:\d{2}\s*(\[[^\]]*\]\s*)*", RegexOptions.Compiled);
        const long Tail = 3 * 1024 * 1024;
        const string TimerFrame = "VintageDoctor.LandWatch.";
        /// <summary>The game's own loop that calls each step of world generation (ServerSystemSupplyChunks.runGenerators).</summary>
        const string LoopFrame = "at Vintagestory.Server.";

        /// <summary>Reads the file's end. Never throws.</summary>
        public static WorldGenErrors Read(string file, ModSnapshot mods)
        {
            var result = new WorldGenErrors { File = file };
            try
            {
                if (!System.IO.File.Exists(file)) return result;
                var lines = new List<string>();
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (fs.Length > Tail) { fs.Seek(fs.Length - Tail, SeekOrigin.Begin); result.Truncated = true; }
                    using var reader = new StreamReader(fs);
                    if (result.Truncated) reader.ReadLine();
                    string l;
                    while ((l = reader.ReadLine()) != null) lines.Add(l);
                }
                result.Found = true;
                result.Parse(lines, mods);
            }
            catch { }
            return result;
        }

        public static WorldGenErrors FromText(string text, ModSnapshot mods)
        {
            var result = new WorldGenErrors { File = "(text)", Found = true };
            try { result.Parse((text ?? "").Replace("\r\n", "\n").Split('\n').ToList(), mods); } catch { }
            return result;
        }

        void Parse(List<string> lines, ModSnapshot mods)
        {
            int from = lines.FindLastIndex(l => l.EndsWith("logger started.", StringComparison.Ordinal));
            var bySignature = new Dictionary<string, Kind>(StringComparer.Ordinal);
            for (int i = Math.Max(0, from); i < lines.Count; i++)
            {
                Match m = Thrown.Match(lines[i]);
                if (!m.Success) continue;
                string error = "";
                var stack = new List<string>();
                int j = i + 1;
                for (; j < lines.Count; j++)
                {
                    string l = lines[j];
                    if (Dated.IsMatch(l))
                    {
                        // The exception is an entry of its own, with its own date: only that one belongs to this error.
                        string said = Entry.Replace(l, "");
                        if (error.Length > 0 || !said.StartsWith("Exception", StringComparison.Ordinal)) break;
                        l = said;
                    }
                    l = l.Trim();
                    if (l.Length == 0) continue;
                    if (l.StartsWith("at ", StringComparison.Ordinal))
                    {
                        // During a measured run the doctor's timer stands between the game and each step: it isn't whose error it is.
                        if (stack.Count < 14 && l.IndexOf(TimerFrame, StringComparison.Ordinal) < 0) stack.Add(l);
                    }
                    else if (error.Length == 0) error = l.StartsWith("Exception: ", StringComparison.Ordinal) ? l.Substring(11) : l.StartsWith("Exception ", StringComparison.Ordinal) ? l.Substring(10) : l;
                }
                i = j - 1;
                Total++;
                string signature = m.Groups[1].Value + "|" + LogScan.Normalise(error) + "|" + (stack.Count > 0 ? LogScan.Normalise(stack[0]) : "");
                if (!bySignature.TryGetValue(signature, out Kind kind))
                {
                    kind = new Kind { Pass = m.Groups[1].Value, Error = error, Stack = stack, Column = m.Groups[2].Value + ", " + m.Groups[3].Value };
                    try { kind.Mod = mods?.ModOfStack(stack); } catch { }
                    bySignature[signature] = kind;
                    Kinds.Add(kind);
                }
                kind.Count++;
            }
            PlaceBare();
        }

        static bool InLoop(string frame) => frame.StartsWith(LoopFrame, StringComparison.Ordinal);

        /// <summary>The step the game's loop called: the type of the last frame before the game's own ("Vintagestory.ServerMods.GenStructures").</summary>
        static string StepOf(Kind k)
        {
            string step = null;
            foreach (string frame in k.Stack) { if (InLoop(frame)) break; step = frame; }
            if (step == null || step.Length < 4) return null;
            int paren = step.IndexOf('(');
            string name = paren > 3 ? step.Substring(3, paren - 3) : step.Substring(3);
            int dot = name.LastIndexOf('.');
            return dot > 0 ? name.Substring(0, dot) : name;
        }

        /// <summary>
        /// The game's record of an error sometimes stops at its own loop and leaves out the step that threw it: .NET
        /// drops the frames of code it has built into the caller once that code has run often (on the sick server 144
        /// of 338 errors of one cause were written that way, in one run out of four). Such errors are counted with the
        /// others of the same pass and the same exception when all of those come from one step; when they don't, or
        /// there are no others, the kind stays on its own and says that it can't tell.
        /// </summary>
        void PlaceBare()
        {
            foreach (Kind bare in Kinds.Where(k => k.Stack.All(InLoop)).ToList())
            {
                string error = LogScan.Normalise(bare.Error);
                var like = Kinds.Where(k => k != bare && k.Pass == bare.Pass && StepOf(k) != null && LogScan.Normalise(k.Error) == error).ToList();
                if (like.Count == 0 || like.Select(k => (k.Mod ?? "") + "|" + StepOf(k)).Distinct(StringComparer.Ordinal).Count() != 1) { bare.Bare = true; continue; }
                Kind into = like.OrderByDescending(k => k.Count).First();
                into.Count += bare.Count;
                into.Unplaced += bare.Count;
                Kinds.Remove(bare);
            }
        }
    }
}
