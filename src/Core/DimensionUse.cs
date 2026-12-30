using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>A mod saying a dimension's number is its own.</summary>
    public sealed class DimensionClaim
    {
        public int Dimension;
        public string ModId;
        /// <summary>What the mod keeps there, in a few words ("the pools"); may be null.</summary>
        public string What;
    }

    /// <summary>
    /// Which mod keeps which dimension. A dimension is a separate space of the world kept under a number (its chunks
    /// are stored 1024 chunks further up for every number). The game has no list of who uses which: a mod picks a
    /// number, and two mods that pick the same one write into the same space. The game's own are 0 (the world), 1 (the
    /// small moving spaces of the WorldEdit preview and of vehicles) and 2 (the other time of the Devastation).
    ///
    /// Mods say theirs through the doctor's API (ClaimDimension) or, without knowing the doctor, with a public
    /// "int[] DimensionsInUse" on a ModSystem. Stacked Sky (LayerDimensions), Vintage Doors (its server's PocketDim and
    /// LimboDim) and Manifold are read as they are.
    /// </summary>
    public static class DimensionUse
    {
        /// <summary>Public int[] (or int list) properties and fields of a ModSystem that are taken as its dimensions.</summary>
        public static readonly string[] Conventions = { "DimensionsInUse", "LayerDimensions", "PoolDimensions" };
        const BindingFlags Open = BindingFlags.Public | BindingFlags.Instance;

        /// <summary>True for the numbers the game uses itself.</summary>
        public static bool IsGames(int dimension) => dimension == Dimensions.NormalWorld || dimension == Dimensions.MiniDimensions || dimension == Dimensions.AltWorld;

        /// <summary>The numbers a mod's system says it keeps, by one of the <see cref="Conventions"/>; nothing when it says none.</summary>
        public static List<int> Conventional(object system)
        {
            var found = new List<int>();
            if (system == null) return found;
            Type type = system.GetType();
            foreach (string name in Conventions)
            {
                try
                {
                    object value = type.GetProperty(name, Open)?.GetValue(system) ?? type.GetField(name, Open)?.GetValue(system);
                    if (value is IEnumerable<int> dims) foreach (int d in dims) if (!found.Contains(d)) found.Add(d);
                }
                catch { }
            }
            return found;
        }

        /// <summary>Every claim: those made through the API, and those read from the mods' own systems. One per mod and number.</summary>
        public static List<DimensionClaim> Claims(ICoreAPI api, IEnumerable<DimensionClaim> told)
        {
            var list = new List<DimensionClaim>();
            void Add(string modId, int d, string what)
            {
                if (d == 0 || string.IsNullOrEmpty(modId)) return;   // 0 is the world itself: a mod listing it means "none"
                DimensionClaim same = list.FirstOrDefault(c => c.Dimension == d && string.Equals(c.ModId, modId, StringComparison.OrdinalIgnoreCase));
                if (same == null) list.Add(new DimensionClaim { Dimension = d, ModId = modId, What = what });
                else same.What ??= what;
            }
            if (told != null) foreach (DimensionClaim c in told) Add(c.ModId, c.Dimension, c.What);

            foreach (ModSystem sys in api.ModLoader.Systems)
            {
                string modId = null;
                try { modId = sys?.Mod?.Info?.ModID; } catch { }
                if (modId == null || ModSnapshot.IsGameMod(modId) || modId == API.DoctorApi.ModId) continue;
                Type type = sys.GetType();
                foreach (int d in Conventional(sys)) Add(modId, d, null);
                if (modId == "vintagedoors")
                {
                    try
                    {
                        object server = type.GetProperty("Server", Open)?.GetValue(sys);
                        if (server != null)
                            foreach (string name in new[] { "PocketDim", "LimboDim" })
                                if (server.GetType().GetProperty(name, Open)?.GetValue(server) is int d) Add(modId, d, null);
                    }
                    catch { }
                }
            }

            // Manifold keeps a list of the dimensions other mods ask it for.
            try
            {
                Type ext = null;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    ext = a.GetType("Manifold.Api.Server.CoreServerApiExtensions", false);
                    if (ext != null) break;
                }
                if (ext != null && api is ICoreServerAPI sapi)
                {
                    object server = ext.GetMethod("GetManifoldServer", new[] { typeof(ICoreServerAPI) })?.Invoke(null, new object[] { sapi });
                    object registry = server?.GetType().GetProperty("Registry")?.GetValue(server);
                    if (registry?.GetType().GetProperty("All")?.GetValue(registry) is IEnumerable all)
                        foreach (object dim in all)
                            if (dim?.GetType().GetProperty("InternalId")?.GetValue(dim) is int id) Add("manifold", id, null);
                }
            }
            catch { }
            return list;
        }

        static readonly Dictionary<string, bool> asksForLand = new Dictionary<string, bool>(StringComparer.Ordinal);

        /// <summary>True when code names one of the game's calls for a dimension's land, in its own metadata or as a text for reflection.</summary>
        public static bool AsksForLand(byte[] code)
        {
            foreach (string call in new[] { "LoadChunkColumnForDimension", "CreateChunkColumnForDimension" })
                if (code.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(call)) >= 0 || code.AsSpan().IndexOf(System.Text.Encoding.Unicode.GetBytes(call)) >= 0) return true;
            return false;
        }

        /// <summary>
        /// Loaded mods whose code can make or load land in a dimension and that say of none that it is theirs. Land nobody claims may well be theirs. A mod whose
        /// code can't be read counts too: nothing may be thrown away on a guess.
        /// </summary>
        public static List<string> Silent(ICoreAPI api, List<DimensionClaim> claims)
        {
            var found = new List<string>();
            foreach (ModSystem sys in api.ModLoader.Systems)
            {
                string modId = null;
                try { modId = sys?.Mod?.Info?.ModID; } catch { }
                if (modId == null || ModSnapshot.IsGameMod(modId) || modId == API.DoctorApi.ModId || found.Contains(modId) || claims.Any(c => string.Equals(c.ModId, modId, StringComparison.OrdinalIgnoreCase))) continue;
                bool asks = true;
                try
                {
                    string file = sys.GetType().Assembly.Location;
                    if (!string.IsNullOrEmpty(file))
                        lock (asksForLand) if (!asksForLand.TryGetValue(file, out asks)) asksForLand[file] = asks = AsksForLand(System.IO.File.ReadAllBytes(file));
                }
                catch { asks = true; }
                if (asks) found.Add(modId);
            }
            return found;
        }

        /// <summary>What is loaded in each dimension right now: chunks and creatures.</summary>
        public sealed class Loaded
        {
            public int Chunks, Entities;
            /// <summary>The players who are there.</summary>
            public List<string> Players = new List<string>();
        }

        /// <summary>Dimensions that had land or creatures loaded at any look since the server started: something uses them, whoever it is.</summary>
        static readonly HashSet<int> seen = new HashSet<int>();
        public static bool SeenSinceStart(int dimension) { lock (seen) return seen.Contains(dimension); }
        /// <summary>A new world: what the last one had loaded says nothing about it.</summary>
        public static void ForgetSeen() { lock (seen) seen.Clear(); remembered = null; }

        static Dictionary<int, Loaded> remembered;
        static long rememberedAt;

        /// <summary>
        /// The dimensions that have chunks or creatures loaded, with how many. Counting the chunks holds the game's list
        /// of them for a moment, so the answer is kept for a while.
        /// </summary>
        public static Dictionary<int, Loaded> InUse(ICoreServerAPI sapi, bool fresh = false)
        {
            long now = Environment.TickCount64;
            if (!fresh && remembered != null && now - rememberedAt < 20000) return remembered;
            var use = new Dictionary<int, Loaded>();
            Loaded Of(int d) { if (!use.TryGetValue(d, out Loaded l)) use[d] = l = new Loaded(); return l; }
            try
            {
                // A chunk's number is x, z and y packed together, y uppermost: one step of y is this much.
                long step = sapi.WorldManager.ChunkIndex3D(0, 1, 0);
                if (step > 0)
                    foreach (long index in sapi.WorldManager.AllLoadedChunks.Keys)
                        Of((int)(index / step / GlobalConstants.DimensionSizeInChunks)).Chunks++;
            }
            catch { }
            try
            {
                foreach (Entity e in sapi.World.LoadedEntities.Values)
                {
                    if (e?.Pos == null) continue;
                    Loaded there = Of(e.Pos.Dimension);
                    there.Entities++;
                    if (e is EntityPlayer p && there.Players.Count < 20) there.Players.Add(p.Player?.PlayerName ?? p.GetName() ?? "?");
                }
            }
            catch { }
            lock (seen) foreach (var kv in use) if (kv.Value.Chunks + kv.Value.Entities > 0) seen.Add(kv.Key);
            remembered = use;
            rememberedAt = now;
            return use;
        }
    }
}
