using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>
    /// Which dimension costs the server its time (1.21.0), as far as that can be measured: while the measured run goes on,
    /// the game's own loops over creatures, over what block entities asked to be called for, and over blocks that grow or
    /// flow have a clock put round each call, and the time is added up by the dimension the creature or block is in.
    /// The calls themselves are left as they are, so an error's trace has nothing of the doctor in it, and everything is
    /// taken out again when the run ends. What has no place (a mod's own clock, sending land, the creatures' movement,
    /// which the game works out on several threads together) is not in it, and the page says so.
    /// </summary>
    public sealed class PlaceWatch
    {
        const string Id = "vintagedoctor.places";
        public const int Creatures = 0, Machines = 1, Blocks = 2, Kinds = 3;

        public sealed class Cost
        {
            public readonly long[] Ticks = new long[Kinds], Calls = new long[Kinds];
            public long Total => Ticks.Sum();
            /// <summary>For a column of land: the height of the last thing in it that was called.</summary>
            public int Y;
        }

        /// <summary>By dimension. Only written on the server's own thread.</summary>
        static Dictionary<int, Cost> now;
        /// <summary>By column of land, for the places that hold the server up (1.22.0).</summary>
        static Dictionary<(int dim, int cx, int cz), Cost> spots;
        static readonly Dictionary<object, object> owners = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);

        public Dictionary<int, Cost> Result { get; private set; }
        public Dictionary<(int dim, int cx, int cz), Cost> Spots { get; private set; }
        /// <summary>Pieces of land in the server's memory when the run began and when it ended, by dimension.</summary>
        public Dictionary<int, int> LandBefore { get; private set; }
        public Dictionary<int, int> LandAfter { get; private set; }
        /// <summary>How many of them are new since the run began.</summary>
        public Dictionary<int, int> LandNew { get; private set; }
        public string Error { get; private set; }
        /// <summary>How many calls in the game's loops had a clock put round them.</summary>
        public int Clocks { get; private set; }
        public bool Running { get; private set; }

        HashSet<long> landThen;
        ICoreServerAPI sapi;
        readonly List<MethodBase> changed = new List<MethodBase>();
        static int placed;

        public void Start(ICoreServerAPI api)
        {
            if (Running) return;
            sapi = api;
            Result = null;
            Spots = null;
            Error = null;
            Clocks = 0;
            changed.Clear();
            owners.Clear();
            spots = new Dictionary<(int, int, int), Cost>();
            now = new Dictionary<int, Cost>();
            placed = 0;
            Running = true;
            try
            {
                Assembly lib = api.World.GetType().Assembly;
                var harmony = new Harmony(Id);
                var turn = new HarmonyMethod(typeof(PlaceWatch), nameof(WithClocks));
                foreach (var (type, method) in new[] { ("Vintagestory.Server.ServerSystemEntitySimulation", "TickEntities"), ("Vintagestory.Common.EventManager", "TriggerGameTick"),
                    ("Vintagestory.Common.EventManager", "TriggerGameTickDebug"), ("Vintagestory.Server.ServerSystemBlockSimulation", "OnServerTick") })
                {
                    MethodInfo m = lib.GetType(type) is { } t ? AccessTools.DeclaredMethod(t, method) : null;
                    if (m == null) { Error = method + " isn't where it was in this version of the game"; continue; }
                    harmony.Patch(m, transpiler: turn);
                    changed.Add(m);
                }
                Clocks = placed;
            }
            catch (Exception e) { Error = e.GetType().Name + ": " + e.Message; }
            landThen = Land();
            LandBefore = ByDimension(landThen);
        }

        public void Stop()
        {
            if (!Running) return;
            Running = false;
            Result = now;
            now = null;
            Spots = spots;
            spots = null;
            owners.Clear();
            try { var harmony = new Harmony(Id); foreach (MethodBase m in changed) harmony.Unpatch(m, HarmonyPatchType.Transpiler, Id); }
            catch (Exception e) { Error ??= e.GetType().Name + ": " + e.Message; }
            changed.Clear();
            HashSet<long> land = Land();
            LandAfter = ByDimension(land);
            land.ExceptWith(landThen);
            LandNew = ByDimension(land);
            landThen = null;
        }

        HashSet<long> Land() { try { return new HashSet<long>(sapi.WorldManager.AllLoadedChunks.Keys); } catch { return new HashSet<long>(); } }

        Dictionary<int, int> ByDimension(HashSet<long> pieces)
        {
            long each = sapi.WorldManager.ChunkIndex3D(0, 1, 0) * Vintagestory.API.Config.GlobalConstants.DimensionSizeInChunks;
            return each <= 0 ? new Dictionary<int, int>() : pieces.GroupBy(p => (int)(p / each)).ToDictionary(g => g.Key, g => g.Count());
        }

        // ---------------------------------------------------------------- the clock

        public static long Clock() => Stopwatch.GetTimestamp();

        /// <summary>One call is over. what: whose it was (a creature, a block's place, or one of the game's notes of who wants to be called).</summary>
        public static void Took(object what, long since, int kind)
        {
            Dictionary<int, Cost> all = now;
            if (all == null) return;
            long took = Stopwatch.GetTimestamp() - since;
            try
            {
                if (!(Whose(what) is { } at)) return;
                int dimension = at.dim;
                if (!all.TryGetValue(dimension, out Cost cost)) all[dimension] = cost = new Cost();
                cost.Ticks[kind] += took;
                cost.Calls[kind]++;
                if (!spots.TryGetValue((at.dim, at.x >> 5, at.z >> 5), out Cost spot)) spots[(at.dim, at.x >> 5, at.z >> 5)] = spot = new Cost();
                spot.Ticks[kind] += took;
                spot.Calls[kind]++;
                spot.Y = at.y;
            }
            catch { }
        }

        /// <summary>Where something is; null: it has no place.</summary>
        static (int dim, int x, int y, int z)? Whose(object what)
        {
            if (what is Entity e) return (e.Pos.Dimension, (int)Math.Floor(e.Pos.X), (int)Math.Floor(e.Pos.Y), (int)Math.Floor(e.Pos.Z));
            if (what is BlockPos p) return (p.dimension, p.X, p.Y, p.Z);
            if (what == null) return null;
            if (!owners.TryGetValue(what, out object owner)) owners[what] = owner = TickListeners.PlaceOf(what);
            return owner is Entity || owner is BlockPos ? Whose(owner) : null;
        }

        /// <summary>
        /// Puts the clock round the calls that matter in one of the game's loops. The values for a call are taken off the
        /// stack, looked at and put back, so the call is made exactly as the game makes it.
        /// </summary>
        static IEnumerable<CodeInstruction> WithClocks(IEnumerable<CodeInstruction> code, ILGenerator make)
        {
            MethodInfo clock = AccessTools.Method(typeof(PlaceWatch), nameof(Clock)), took = AccessTools.Method(typeof(PlaceWatch), nameof(Took));
            foreach (CodeInstruction one in code)
            {
                var call = one.operand as MethodInfo;
                (int kind, int place) = call == null || call.IsStatic || call.ReturnType != typeof(void) ? (-1, 0) : Matters(call);
                if (kind < 0) { yield return one; continue; }
                var types = new List<Type> { call.DeclaringType };
                types.AddRange(call.GetParameters().Select(p => p.ParameterType));
                LocalBuilder[] held = types.Select(t => make.DeclareLocal(t)).ToArray();
                LocalBuilder since = make.DeclareLocal(typeof(long));
                bool first = true;
                for (int i = held.Length - 1; i >= 0; i--)
                {
                    var off = new CodeInstruction(OpCodes.Stloc, held[i]);
                    // (whoever jumps to the call has to come here first)
                    if (first) { off.labels.AddRange(one.labels); one.labels.Clear(); first = false; }
                    yield return off;
                }
                yield return new CodeInstruction(OpCodes.Call, clock);
                yield return new CodeInstruction(OpCodes.Stloc, since);
                foreach (LocalBuilder l in held) yield return new CodeInstruction(OpCodes.Ldloc, l);
                yield return one;
                yield return new CodeInstruction(OpCodes.Ldloc, held[place]);
                yield return new CodeInstruction(OpCodes.Ldloc, since);
                yield return new CodeInstruction(OpCodes.Ldc_I4, kind);
                yield return new CodeInstruction(OpCodes.Call, took);
                placed++;
            }
        }

        /// <summary>What kind of work a call in those loops is, and which of its values says where; -1: not one of them.</summary>
        static (int kind, int place) Matters(MethodInfo call)
        {
            if (call.Name == "OnGameTick" && typeof(Entity).IsAssignableFrom(call.DeclaringType)) return (Creatures, 0);
            if (call.Name == "OnTriggered") return (Machines, 0);
            if (call.Name == "OnServerGameTick" && typeof(Block).IsAssignableFrom(call.DeclaringType)) return (Blocks, 2);
            if (call.Name == "Invoke" && call.DeclaringType == typeof(Action<IWorldAccessor, BlockPos, float>)) return (Machines, 2);
            return (-1, 0);
        }
    }
}
