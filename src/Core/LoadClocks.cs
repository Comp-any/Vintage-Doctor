using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;
using Vintagestory.API.Common;

namespace VintageDoctor
{
    /// <summary>
    /// Clocks round what the game calls while a world starts (1.26.0): each mod's own start-up code, and the game's work on each block, item, model and texture, added up by the mod it belongs to.
    /// One set for the whole program, since in single player the server and the player's game start in it side by side. Put in when the doctor starts, taken out when the world runs.
    /// What ran before the doctor's own start is not in it: the earliest step of the mods that come before it.
    /// </summary>
    public static class LoadClocks
    {
        public enum Kind { Own, Read, Models, Textures, Draw }
        /// <summary>What was measured of one thing: a mod (by <see cref="Mod"/>, by the file its code is in, or by the name its things go by).</summary>
        public sealed class Sum
        {
            public Kind Kind;
            public bool Server;
            public string Mod, Domain, Part;
            public Assembly Code;
            internal long Ticks;
            public double Seconds { get => Interlocked.Read(ref Ticks) / (double)Stopwatch.Frequency; internal set => Ticks = (long)(value * Stopwatch.Frequency); }
        }

        const string Id = "vintagedoctor.load";
        static readonly object gate = new object();
        static readonly ConcurrentDictionary<(Kind, bool, object, object), Sum> sums = new ConcurrentDictionary<(Kind, bool, object, object), Sum>();
        static readonly List<MethodBase> changed = new List<MethodBase>();
        static readonly List<string> missing = new List<string>();
        static volatile bool on;
        static int placed;

        public static bool On => on;
        public static List<Sum> Sums() => sums.Values.Where(s => s.Seconds > 0).ToList();
        public static List<string> Missing() { lock (gate) return missing.ToList(); }
        /// <summary>How many of the game's methods have a clock now.</summary>
        internal static int Places { get { lock (gate) return changed.Count; } }

        /// <summary>A new start: nothing of the one before is kept.</summary>
        public static void Begin() { lock (gate) { sums.Clear(); missing.Clear(); on = true; } }

        public static void Install(ICoreAPI api) => Install(api.World.GetType().Assembly, api.Side == EnumAppSide.Server);

        /// <summary>For the tests, which only have a server: whether the clocks of the player's game find their places.</summary>
        internal static void TryClient(ICoreAPI api) { lock (gate) missing.Clear(); Install(api.World.GetType().Assembly, false); Remove(); }

        static void Install(Assembly lib, bool server)
        {
            lock (gate)
            {
                on = true;
                var harmony = new Harmony(Id);
                HarmonyMethod Mine(string name) => new HarmonyMethod(typeof(LoadClocks), name);
                void Put(string what, MethodBase m, string before = null, string after = null, string inside = null, int calls = 0)
                {
                    try
                    {
                        if (m == null) { missing.Add(what); return; }
                        if (changed.Contains(m)) return;
                        placed = 0;
                        harmony.Patch(m, before == null ? null : Mine(before), after == null ? null : Mine(after), inside == null ? null : Mine(inside));
                        changed.Add(m);
                        if (placed < calls) missing.Add(what);
                    }
                    catch (Exception e) { missing.Add(what + " (" + e.GetType().Name + ")"); }
                }
                MethodInfo In(Assembly a, string type, string method) => a?.GetType(type) is { } t ? AccessTools.GetDeclaredMethods(t).FirstOrDefault(m => m.Name == method) : null;
                // What a method hands on as "for each listener, do this" is a method of its own, in a class the compiler made.
                MethodInfo Made(Assembly a, string type, string method) => a?.GetType(type) is not { } t ? null : t.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public).Append(t).SelectMany(AccessTools.GetDeclaredMethods).FirstOrDefault(m => m.Name.StartsWith("<" + method + ">b__", StringComparison.Ordinal));
                void Around(string what, MethodBase m) => Put(what, m, inside: nameof(WithClocks), calls: 1);
                void Of(string what, MethodBase m, string after) => Put(what, m, nameof(Since), after);

                Of("mods' steps", In(lib, "Vintagestory.Common.ModLoader", "TryRunModPhase"), nameof(StepDone));
                if (server)
                {
                    Around("server stages", In(lib, "Vintagestory.Server.ServerEventAPI", "OnServerStage"));
                    foreach (string e in new[] { "TriggerFinalizeAssets", "TriggerSaveGameLoaded", "TriggerWorldgenStartup", "TriggerPlayerJoin", "TriggerPlayerNowPlaying" }) Around("server " + e, Made(lib, "Vintagestory.Server.ServerEventManager", e));
                    Around("server blocks", In(lib, "Vintagestory.Server.ServerSystemBlockSimulation", "OnBeginModsAndConfigReady"));
                    Around("server items", Made(lib, "Vintagestory.Server.ServerSystemBlockSimulation", "OnBeginModsAndConfigReady"));
                    const string loader = "Vintagestory.ServerMods.NoObf.ModRegistryObjectTypeLoader";
                    Assembly essentials = AppDomain.CurrentDomain.GetAssemblies().LastOrDefault(a => a.GetType(loader, false) != null);
                    Of("reading types", In(essentials, loader, "GatherVariantsAndPopulate"), nameof(TypeRead));
                    Of("adding blocks", Made(essentials, loader, "LoadBlocks"), nameof(TypesAdded));
                    Of("adding items", Made(essentials, loader, "LoadItems"), nameof(TypesAdded));
                }
                else
                {
                    foreach (string e in new[] { "TriggerLevelFinalize", "TriggerBlockTexturesLoaded", "TriggerPlayerJoin" }) Around("client " + e, Made(lib, "Vintagestory.Client.NoObf.ClientEventAPI", e));
                    foreach (string e in new[] { "OnAllAssetsLoaded_Blocks", "OnAllAssetsLoaded_Items" }) Around("client " + e, In(lib, "Vintagestory.Client.NoObf.ClientSystemStartup", e));
                    Of("models", In(lib, "Vintagestory.Client.NoObf.UnloadableShape", "Load"), nameof(ModelRead));
                    Of("textures", In(lib, "Vintagestory.Client.NoObf.BlockTextureAtlasManager", "ResolveTextureCodes"), nameof(TexturesDone));
                    Of("textures of blocks", In(lib, "Vintagestory.Client.NoObf.BlockTextureAtlasManager", "collectTexturesForBlock"), nameof(TexturesDone));
                    Of("drawing", In(lib, "Vintagestory.Client.NoObf.ShapeTesselatorManager", "TesselateBlockForInventory"), nameof(Drawn));
                }
            }
        }

        /// <summary>The world runs: every clock is taken out again. What was measured stays until the next start.</summary>
        public static void Remove()
        {
            lock (gate)
            {
                on = false;
                var harmony = new Harmony(Id);
                foreach (MethodBase m in changed) { try { harmony.Unpatch(m, HarmonyPatchType.All, Id); } catch (Exception e) { missing.Add(m.Name + " (" + e.GetType().Name + ")"); } }
                changed.Clear();
            }
        }

        // ---------------------------------------------------------------- the clocks. None may ever throw: it would stop what it measures.

        static void Add(Kind kind, bool server, object whose, object part, long since, System.Func<Sum> make)
        {
            if (!on) return;
            long took = Stopwatch.GetTimestamp() - since;
            if (!sums.TryGetValue((kind, server, whose, part), out Sum s)) s = sums.GetOrAdd((kind, server, whose, part), _ => { Sum n = make(); n.Kind = kind; n.Server = server; return n; });
            Interlocked.Add(ref s.Ticks, took);
        }

        static void Thing(Kind kind, bool server, AssetLocation code, long since) { if (code?.Domain is { } d) Add(kind, server, d, null, since, () => new Sum { Domain = d }); }

        /// <summary>Work of the doctor's own that isn't called by the game in one of those places.</summary>
        internal static void Mine(bool server, string part, long since) => Add(Kind.Own, server, API.DoctorApi.ModId, part, since, () => new Sum { Mod = API.DoctorApi.ModId, Part = part });

        public static void Since(out long __state) => __state = Stopwatch.GetTimestamp();

        public static void StepDone(ModSystem system, ICoreAPI api, object phase, long __state)
        {
            try
            {
                if (!on || system == null || phase.ToString() == "Dispose") return;
                string type = system.GetType().Name;
                Add(Kind.Own, api.Side == EnumAppSide.Server, system.GetType(), phase, __state, () => new Sum { Mod = system.Mod?.Info?.ModID, Code = system.GetType().Assembly, Part = type + ", " + phase });
            }
            catch { }   // (a clock never stops what it measures)
        }

        static readonly ConcurrentDictionary<Type, FieldInfo> codes = new ConcurrentDictionary<Type, FieldInfo>();
        static AssetLocation CodeOf(object type) => type == null ? null : codes.GetOrAdd(type.GetType(), t => AccessTools.Field(t, "Code"))?.GetValue(type) as AssetLocation;

        public static void TypeRead(object __0, long __state) { try { Thing(Kind.Read, true, CodeOf(__0), __state); } catch { } }
        public static void TypesAdded(object __0, long __state) { try { if (__0 is System.Collections.IList l && l.Count > 0) Thing(Kind.Read, true, CodeOf(l[0]), __state); } catch { } }
        public static void ModelRead(AssetLocation __1, long __state) { try { Thing(Kind.Models, false, __1, __state); } catch { } }
        public static void TexturesDone(Block __0, long __state) { try { Thing(Kind.Textures, false, __0?.Code, __state); } catch { } }
        public static void Drawn(Block __0, long __state) { try { Thing(Kind.Draw, false, __0?.Code, __state); } catch { } }

        public static long Clock() => Stopwatch.GetTimestamp();

        /// <summary>A listener was called, or a block or item was told that it is loaded.</summary>
        public static void Called(object what, long since, bool server)
        {
            if (!on) return;
            try
            {
                if (what is CollectibleObject c)
                {
                    // (a block made by a file alone runs the game's code: then it is the one whose block it is)
                    if (c.Code?.Domain is { } d) Add(Kind.Own, server, d, "OnLoaded", since, () => new Sum { Domain = d, Part = "OnLoaded" });
                    return;
                }
                if (!(what is Delegate call)) return;
                MethodInfo m = call.Method;
                Type type = m.DeclaringType ?? call.Target?.GetType();
                if (type == null) return;
                Add(Kind.Own, server, m, null, since, () => new Sum { Code = type.Assembly, Part = TickListeners.Named(m) });
            }
            catch { }
        }

        /// <summary>Puts the clock round each call of a listener, and of a block's or item's OnLoaded. The call itself is made exactly as the game makes it.</summary>
        static IEnumerable<CodeInstruction> WithClocks(IEnumerable<CodeInstruction> code, ILGenerator make, MethodBase original)
        {
            MethodInfo clock = AccessTools.Method(typeof(LoadClocks), nameof(Clock)), called = AccessTools.Method(typeof(LoadClocks), nameof(Called));
            bool server = original.DeclaringType.FullName.StartsWith("Vintagestory.Server.", StringComparison.Ordinal);
            foreach (CodeInstruction one in code)
            {
                var call = one.operand as MethodInfo;
                if (call == null || call.IsStatic || call.ReturnType != typeof(void) || !(call.Name == "OnLoadedNative" || call.Name == "Invoke" && typeof(Delegate).IsAssignableFrom(call.DeclaringType))) { yield return one; continue; }
                var types = new List<Type> { call.DeclaringType };
                types.AddRange(call.GetParameters().Select(p => p.ParameterType));
                LocalBuilder[] held = types.Select(t => make.DeclareLocal(t)).ToArray();
                LocalBuilder since = make.DeclareLocal(typeof(long));
                for (int i = held.Length - 1; i >= 0; i--)
                {
                    var off = new CodeInstruction(OpCodes.Stloc, held[i]);
                    // (whoever jumps to the call has to come here first)
                    if (i == held.Length - 1) { off.labels.AddRange(one.labels); one.labels.Clear(); }
                    yield return off;
                }
                yield return new CodeInstruction(OpCodes.Call, clock);
                yield return new CodeInstruction(OpCodes.Stloc, since);
                foreach (LocalBuilder l in held) yield return new CodeInstruction(OpCodes.Ldloc, l);
                yield return one;
                yield return new CodeInstruction(OpCodes.Ldloc, held[0]);
                yield return new CodeInstruction(OpCodes.Ldloc, since);
                yield return new CodeInstruction(server ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
                yield return new CodeInstruction(OpCodes.Call, called);
                placed++;
            }
        }
    }
}
