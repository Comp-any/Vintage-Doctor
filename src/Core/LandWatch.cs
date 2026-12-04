using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>
    /// Times the making of new land, step by step, to say whose code takes the time (1.10.0).
    ///
    /// The game makes land in passes (terrain, structures, plants, light...), and for each pass it calls, one after
    /// the other, the steps the game and the mods have registered (IServerEventAPI.ChunkColumnGeneration; the same for
    /// a map chunk and a map region). Those lists are public (GetRegisteredWorldGenHandlers) and the game walks them by
    /// number, so a step can be swapped for one that times it and calls it, and swapped back, while the game runs.
    ///
    /// That is only done for a measured run, asked for by a button, and undone when it ends: other mods find the
    /// game's steps in those lists by the class they belong to, to take one out or put their own in front, and would
    /// not find them behind a timer; and an error in a step would have the doctor in its trace. (The parts that start
    /// world generation, InitWorldGenerator, are left alone altogether: the game names the class that failed from the
    /// step itself.)
    ///
    /// For something to time, the run has the game make land the way a translocator looks for its other end
    /// (IWorldManagerAPI.PeekChunkColumn): pieces of land far from anyone, made from scratch, never saved, never sent
    /// to anyone and dropped when done. One such piece made to the end takes the land around it part of the way, so
    /// the early passes are timed on many pieces and the last on one.
    /// </summary>
    public sealed class LandWatch
    {
        /// <summary>One registered step, and what it took.</summary>
        public sealed class Step
        {
            /// <summary>"column" (a piece of land, in one pass), "mapchunk" (what is kept about a piece of land) or "region" (a map region, 16 by 16 pieces).</summary>
            public string Kind;
            /// <summary>The pass, for a piece of land: "Terrain", "TerrainFeatures", "Vegetation", "NeighbourSunLightFlood", "PreDone".</summary>
            public string Pass;
            /// <summary>The class and the method ("GenStructures", "OnChunkColumnGen"), and the class's full name.</summary>
            public string Type, Method, FullType;
            /// <summary>The mod it belongs to; null for the game's own.</summary>
            public string Mod;
            public long Ticks;
            public int Calls, Errors;
            /// <summary>Milliseconds each time it ran, on average.</summary>
            public double Ms => Calls == 0 ? 0 : Ticks * 1000.0 / Stopwatch.Frequency / Calls;
            public string Name => Type + "." + Method;
        }

        /// <summary>What a run found.</summary>
        public sealed class Result
        {
            public List<Step> Steps = new List<Step>();
            /// <summary>Pieces of test land asked for, and how many of them the game made.</summary>
            public int Spots, SpotsDone;
            public double Seconds;
            /// <summary>The game never said it was done (it drops the request when its land-making threads are too busy to pause): what was timed until then is what there is.</summary>
            public bool TimedOut;
            public DateTime At;
            public string WorldType;

            /// <summary>The steps that ran at least once, for a piece of land (not a region).</summary>
            public IEnumerable<Step> PerPiece => Steps.Where(s => s.Calls > 0 && s.Kind != "region");
            /// <summary>Milliseconds to make one piece of land: every step's average, added up.</summary>
            public double PieceMs => PerPiece.Sum(s => s.Ms);
            /// <summary>The same for one mod (null: the game's own steps).</summary>
            public double ModMs(string mod) => PerPiece.Where(s => s.Mod == mod).Sum(s => s.Ms);
            /// <summary>Milliseconds to make a new map region.</summary>
            public double RegionMs => Steps.Where(s => s.Calls > 0 && s.Kind == "region").Sum(s => s.Ms);
            public int Errors => Steps.Sum(s => s.Errors);
            /// <summary>The mods with steps that ran, slowest first.</summary>
            public List<(string mod, double ms)> Mods => PerPiece.Where(s => s.Mod != null).GroupBy(s => s.Mod).Select(g => (g.Key, g.Sum(s => s.Ms))).OrderByDescending(m => m.Item2).ToList();

            /// <summary>
            /// A mod whose steps take long enough to feel: at least this many milliseconds a piece, and this share of
            /// the whole.
            /// </summary>
            public const double SlowMs = 15, SlowShare = 0.2;
            public bool IsSlow(string mod) { double ms = ModMs(mod), all = PieceMs; return mod != null && ms >= SlowMs && all > 0 && ms / all >= SlowShare; }
        }

        /// <summary>A step in the game's list with a timer around it.</summary>
        sealed class Timed
        {
            public Step Step;
            public ChunkColumnGenerationDelegate Column;
            public MapChunkGeneratorDelegate MapChunk;
            public MapRegionGeneratorDelegate Region;

            public void RunColumn(IChunkColumnGenerateRequest request)
            {
                long began = Stopwatch.GetTimestamp();
                try { Column(request); }
                catch { Interlocked.Increment(ref Step.Errors); throw; }
                finally { Interlocked.Add(ref Step.Ticks, Stopwatch.GetTimestamp() - began); Interlocked.Increment(ref Step.Calls); }
            }

            public void RunMapChunk(IMapChunk mapChunk, int chunkX, int chunkZ)
            {
                long began = Stopwatch.GetTimestamp();
                try { MapChunk(mapChunk, chunkX, chunkZ); }
                catch { Interlocked.Increment(ref Step.Errors); throw; }
                finally { Interlocked.Add(ref Step.Ticks, Stopwatch.GetTimestamp() - began); Interlocked.Increment(ref Step.Calls); }
            }

            public void RunRegion(IMapRegion mapRegion, int regionX, int regionZ, ITreeAttribute chunkGenParams = null)
            {
                long began = Stopwatch.GetTimestamp();
                try { Region(mapRegion, regionX, regionZ, chunkGenParams); }
                catch { Interlocked.Increment(ref Step.Errors); throw; }
                finally { Interlocked.Add(ref Step.Ticks, Stopwatch.GetTimestamp() - began); Interlocked.Increment(ref Step.Calls); }
            }
        }

        readonly object gate = new object();
        readonly List<Action> putBack = new List<Action>();
        List<Step> steps;
        int run, spots, spotsDone;
        long startedTicks;
        string worldType;

        public bool Running { get; private set; }
        /// <summary>Why the last run couldn't start.</summary>
        public string Error { get; private set; }
        /// <summary>The last finished run this session.</summary>
        public Result Last { get; private set; }
        public bool HasResult => Last != null;
        /// <summary>Called on the main thread when a run is over.</summary>
        public Action OnFinished;
        /// <summary>The steps there are timers around right now (none outside a run).</summary>
        public int TimersInPlace { get { lock (gate) return putBack.Count; } }

        /// <summary>How long a run may wait for the game to make its test land.</summary>
        public const int TimeoutMs = 90000;

        /// <summary>The outermost class a step's method is in ("GenStructures" for a lambda inside it too).</summary>
        static Type Owner(Delegate d)
        {
            Type t = d.Target?.GetType() ?? d.Method.DeclaringType;
            while (t?.DeclaringType != null) t = t.DeclaringType;
            return t;
        }

        /// <summary>What a step is called and whose it is; never throws.</summary>
        public static Step Describe(Delegate d, string kind, string pass, ModSnapshot mods)
        {
            var step = new Step { Kind = kind, Pass = pass, Type = "?", Method = "?" };
            try
            {
                Type t = Owner(d);
                step.Type = t?.Name ?? "?";
                step.FullType = t?.FullName;
                step.Method = d.Method.Name;
                // A lambda's own name ("<StartServerSide>b__3_0") says where it was written, which is the useful part.
                int open = step.Method.IndexOf('<'), close = step.Method.IndexOf('>');
                if (open == 0 && close > 1) step.Method = step.Method.Substring(1, close - 1);
                if (mods != null && step.FullType != null)
                {
                    step.Mod = mods.ModOfType(step.FullType) ?? mods.ModOfType((t.Assembly.GetName().Name ?? "") + ".x");
                    if (step.Mod != null && ModSnapshot.IsGameMod(step.Mod)) step.Mod = null;
                }
            }
            catch { }
            return step;
        }

        void Wrap<T>(List<T> list, string kind, string pass, ModSnapshot mods, System.Func<Timed, T, T> timer) where T : Delegate
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                T original = list[i];
                if (original == null || original.Target is Timed) continue;
                var timed = new Timed { Step = Describe(original, kind, pass, mods) };
                T wrapper = timer(timed, original);
                // One element swapped for another: the game reads these lists by number, so it sees one or the other.
                list[i] = wrapper;
                steps.Add(timed.Step);
                putBack.Add(() =>
                {
                    int at = list.IndexOf(wrapper);
                    if (at >= 0) list[at] = original;
                });
            }
        }

        /// <summary>
        /// Starts a run: timers go around every step, and the game is asked to make <paramref name="pieces"/> pieces of
        /// test land (one, made to the end, has the game take 81 pieces around it through the first pass, 49 through
        /// the second, 25 through the third: a few seconds' work). False (and <see cref="Error"/>) when it can't. Main thread.
        /// </summary>
        public bool Start(ICoreServerAPI sapi, ModSnapshot mods, int pieces = 1)
        {
            int mine;
            var where = new List<(int cx, int cz)>();
            lock (gate)
            {
                if (Running) return false;
                Error = null;
                try
                {
                    if (sapi.Server.CurrentRunPhase != EnumServerRunPhase.RunGame) { Error = "the world hasn't started yet"; return false; }
                    worldType = sapi.WorldManager.SaveGame?.WorldType ?? "standard";
                    IWorldGenHandler handlers = sapi.Event.GetRegisteredWorldGenHandlers(worldType);
                    if (handlers == null) { Error = "nothing makes land for a world of the kind '" + worldType + "'"; return false; }

                    steps = new List<Step>();
                    putBack.Clear();
                    List<ChunkColumnGenerationDelegate>[] passes = handlers.OnChunkColumnGen;
                    for (int pass = 0; passes != null && pass < passes.Length; pass++)
                        Wrap(passes[pass], "column", ((EnumWorldGenPass)pass).ToString(), mods, (timed, original) => { timed.Column = original; return timed.RunColumn; });
                    Wrap(handlers.OnMapChunkGen, "mapchunk", null, mods, (timed, original) => { timed.MapChunk = original; return timed.RunMapChunk; });
                    Wrap(handlers.OnMapRegionGen, "region", null, mods, (timed, original) => { timed.Region = original; return timed.RunRegion; });
                    if (steps.Count == 0) { Error = "nothing is registered to make land"; PutBack(); return false; }

                    // Far from where anyone starts, well inside the map: the same places every time, so two runs compare.
                    const int size = Vintagestory.API.Config.GlobalConstants.ChunkSize;
                    int mapX = Math.Max(1, sapi.WorldManager.MapSizeX / size), mapZ = Math.Max(1, sapi.WorldManager.MapSizeZ / size);
                    int away = Math.Max(12, Math.Min(2500, Math.Min(mapX, mapZ) / 4));
                    int Clamp(int v, int max) => Math.Max(Math.Min(6, max / 2), Math.Min(max - 1 - Math.Min(6, max / 2), v));
                    for (int i = 0; i < Math.Max(1, Math.Min(6, pieces)); i++)
                    {
                        int sign = i % 2 == 0 ? 1 : -1, further = i / 2 * 40;
                        where.Add((Clamp(mapX / 2 + sign * (away + further), mapX), Clamp(mapZ / 2 + sign * (away + further), mapZ)));
                    }
                }
                catch (Exception e)
                {
                    Error = e.GetType().Name + ": " + e.Message;
                    PutBack();
                    return false;
                }
                Running = true;
                mine = ++run;
                spots = where.Count;
                spotsDone = 0;
                startedTicks = Stopwatch.GetTimestamp();
            }

            try
            {
                foreach (var (cx, cz) in where)
                    sapi.WorldManager.PeekChunkColumn(cx, cz, new ChunkPeekOptions { UntilPass = EnumWorldGenPass.Done, OnGenerated = _ => SpotDone(mine) });
                sapi.Event.RegisterCallback(_ => Finish(mine, true), TimeoutMs);
            }
            catch (Exception e)
            {
                Error = e.GetType().Name + ": " + e.Message;
                Finish(mine, true);
                return false;
            }
            return true;
        }

        /// <summary>How many pieces of test land the run in progress asked for.</summary>
        public int Spots { get { lock (gate) return spots; } }

        void SpotDone(int ofRun)
        {
            bool all;
            lock (gate)
            {
                if (!Running || ofRun != run) return;
                spotsDone++;
                all = spotsDone >= spots;
            }
            if (all) Finish(ofRun, false);
        }

        void PutBack()
        {
            foreach (Action back in putBack) { try { back(); } catch { } }
            putBack.Clear();
        }

        void Finish(int ofRun, bool timedOut)
        {
            lock (gate)
            {
                if (!Running || ofRun != run) return;
                PutBack();
                Running = false;
                Last = new Result
                {
                    Steps = steps, Spots = spots, SpotsDone = spotsDone, TimedOut = timedOut, At = DateTime.Now, WorldType = worldType,
                    Seconds = (Stopwatch.GetTimestamp() - startedTicks) / (double)Stopwatch.Frequency,
                };
                steps = null;
            }
            try { OnFinished?.Invoke(); } catch { }
        }

        /// <summary>Takes the timers away, whatever state a run is in (the world is closing).</summary>
        public void Stop()
        {
            lock (gate)
            {
                PutBack();
                Running = false;
                run++;
                steps = null;
            }
        }
    }
}
