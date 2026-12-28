using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>
    /// Things that pile up while a world runs (1.18.0): what blocks and creatures that are gone left running, handlers,
    /// renderers, lights, particle makers and caches by mod, and sounds that never stop. Looked at once a minute on the
    /// main thread, a few milliseconds each time. The lists are the game's own and are read by reflection: a game
    /// version that keeps them elsewhere makes the doctor say that it couldn't look, and breaks nothing.
    /// </summary>
    public sealed class PileWatch
    {
        /// <summary>One kind of thing a gone block or creature left behind.</summary>
        public sealed class Left
        {
            /// <summary>"tick", "handler" or "poi" (a place creatures are told of).</summary>
            public string Kind;
            /// <summary>The class it belongs to, the mod that class is from (null: the game's own), and where some of them were.</summary>
            public string Type, Mod;
            public int Count;
            public readonly List<string> Places = new List<string>();
        }

        /// <summary>The numbers of one kind of thing by whose it is, over time.</summary>
        public sealed class Series
        {
            /// <summary>"handlers", "renderers", "lights", "particles" or "cache".</summary>
            public string Kind;
            public string Mod, Name;
            public readonly List<(double minute, int count)> Samples = new List<(double, int)>();
        }

        public sealed class SoundCount
        {
            public string Name, Mod;
            public int Count, Stopped;
        }

        /// <summary>How long something must have been gone, over two looks at least, before it counts.</summary>
        public static int GoneForMs = 50000;
        const int KeepSamples = 240;

        readonly ICoreAPI api;
        readonly System.Func<ModSnapshot> mods;
        sealed class Since { public long At; }
        readonly ConditionalWeakTable<object, Since> gone = new ConditionalWeakTable<object, Since>();

        public readonly List<Left> LeftBehind = new List<Left>();
        public readonly Dictionary<string, Series> History = new Dictionary<string, Series>(StringComparer.Ordinal);
        /// <summary>Pieces of land loaded at each look: what is loaded may explain that there is more of everything.</summary>
        public readonly List<(double minute, int count)> Land = new List<(double, int)>();
        public readonly List<SoundCount> Sounds = new List<SoundCount>();
        public int SoundsPlaying;
        public int Looks { get; private set; }
        public double LastLookMs { get; private set; }
        public string Error { get; private set; }

        public PileWatch(ICoreAPI api, System.Func<ModSnapshot> mods)
        {
            this.api = api;
            this.mods = mods;
        }

        // ---------------------------------------------------------------- reading what isn't public

        static readonly BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        /// <summary>A field or property by name, whoever declares it; null when there is none.</summary>
        internal static object Get(object o, string name)
        {
            for (Type t = o?.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo f = t.GetField(name, All);
                if (f != null) return f.GetValue(o);
                PropertyInfo p = t.GetProperty(name, All);
                if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(o);
            }
            return null;
        }

        /// <summary>
        /// Every handler an event manager holds: its events, its lists of handlers, and lists of things that hold one
        /// (an event bus listener). The tick and callback lists are left out: they are read by themselves.
        /// </summary>
        public static IEnumerable<Delegate> Handlers(object manager)
        {
            for (Type t = manager?.GetType(); t != null && t != typeof(object); t = t.BaseType)
            {
                foreach (FieldInfo f in t.GetFields(All))
                {
                    if (f.Name.IndexOf("Tick", StringComparison.OrdinalIgnoreCase) >= 0 || f.Name.IndexOf("Callback", StringComparison.OrdinalIgnoreCase) >= 0
                        || f.Name.StartsWith("render", StringComparison.OrdinalIgnoreCase)) continue;
                    object v;
                    try { v = f.GetValue(manager); } catch { continue; }
                    foreach (Delegate d in Delegates(v, 0)) yield return d;
                }
            }
        }

        static IEnumerable<Delegate> Delegates(object v, int depth)
        {
            if (v == null || v is string || depth > 2) yield break;
            if (v is Delegate many) { foreach (Delegate d in many.GetInvocationList()) yield return d; yield break; }
            if (v is IDictionary map) { foreach (object item in map.Values.Cast<object>().ToArray()) foreach (Delegate d in Delegates(item, depth + 1)) yield return d; yield break; }
            if (v is IList list) { for (int i = 0; i < list.Count; i++) foreach (Delegate d in Delegates(list[i], depth + 1)) yield return d; yield break; }
            if (depth > 0 && Get(v, "handler") is Delegate held) yield return held;
        }

        /// <summary>
        /// Whose method a handler is: the object it was made in. A handler written in place (a lambda) belongs to an
        /// object the compiler made, which holds the real one.
        /// </summary>
        public static object OwnerOf(Delegate d)
        {
            object o = d?.Target;
            for (int guard = 0; guard < 4 && o != null && o.GetType().Name.StartsWith("<>c", StringComparison.Ordinal); guard++)
            {
                object inner = null;
                foreach (FieldInfo f in o.GetType().GetFields(All))
                {
                    if (f.Name.EndsWith("__this", StringComparison.Ordinal)) { inner = f.GetValue(o); break; }
                    if (f.Name.StartsWith("CS$<>", StringComparison.Ordinal)) inner = f.GetValue(o);
                }
                if (inner == null) return null;
                o = inner;
            }
            return o;
        }

        string ModOf(object owner, MethodInfo method)
        {
            ModSnapshot m = mods();
            if (m == null) return null;
            // The object's own class first: a mod's block that uses a method it inherits from the game is still the mod's.
            return m.ModOfAssembly(owner?.GetType().Assembly) ?? m.ModOfAssembly(method?.DeclaringType?.Assembly);
        }

        // ---------------------------------------------------------------- gone from the world

        /// <summary>
        /// Whether a block's or creature's object is no longer in the world: its land isn't loaded, or something else is
        /// in its place. Anything that isn't one of the two is never "gone".
        /// </summary>
        bool IsGone(object o, out string place)
        {
            place = null;
            if (o is BlockEntityBehavior part) o = part.Blockentity;
            if (o is EntityBehavior mind) o = mind.entity;
            if (o is BlockEntity be)
            {
                // Dimension 1 holds the small moving pieces of land, which count their places in their own way.
                if (be.Pos == null || be.Pos.dimension == Dimensions.MiniDimensions) return false;
                // The numbers the player sees: counted from the spawn.
                Vec3i at = be.Pos.ToLocalPosition(api);
                place = at.X + ", " + at.Y + ", " + at.Z;
                return api.World.BlockAccessor.GetChunkAtBlockPos(be.Pos) == null || !ReferenceEquals(api.World.BlockAccessor.GetBlockEntity(be.Pos), be);
            }
            if (o is Entity e)
            {
                if (e.EntityId == 0) return false;   // never put into the world: a figure shown in a window, say
                place = e.Code?.ToShortString();
                return !ReferenceEquals(api.World.GetEntityById(e.EntityId), e);
            }
            return false;
        }

        void Judge(Dictionary<string, Left> found, string kind, object owner, MethodInfo method, long now)
        {
            if (owner == null) return;
            if (!IsGone(owner, out string place)) { gone.Remove(owner); return; }
            if (!gone.TryGetValue(owner, out Since since)) { gone.Add(owner, new Since { At = now }); return; }
            if (now - since.At < GoneForMs) return;
            string type = owner.GetType().Name, mod = ModOf(owner, method);
            string key = kind + "|" + mod + "|" + type;
            if (!found.TryGetValue(key, out Left l)) found[key] = l = new Left { Kind = kind, Type = type, Mod = mod };
            l.Count++;
            if (place != null && l.Places.Count < 5 && !l.Places.Contains(place)) l.Places.Add(place);
        }

        // ---------------------------------------------------------------- one look

        /// <summary>Looks once. On the main thread, once a minute.</summary>
        public void Look()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                long now = Environment.TickCount64;
                var found = new Dictionary<string, Left>(StringComparer.Ordinal);
                var counts = new Dictionary<(string kind, string mod, string name), int>();
                void Count(string kind, string mod, string name, int n = 1)
                {
                    counts.TryGetValue((kind, mod, name), out int had);
                    counts[(kind, mod, name)] = had + n;
                }
                bool server = api.Side == EnumAppSide.Server;
                object game = api.World;
                // The server has two managers: ticks are on its own, most of the mods' events on the other.
                object[] managers = server ? new[] { Get(game, "EventManager"), Get(game, "ModEventManager") } : new[] { Get(game, "eventManager") };
                if (managers[0] == null) { Error = "event manager"; return; }

                foreach (object manager in managers)
                {
                    if (manager == null) continue;
                    foreach (string listName in new[] { "GameTickListenersEntity", "GameTickListenersBlock" })
                    {
                        if (!(Get(manager, listName) is IList ticks)) continue;
                        for (int i = 0; i < ticks.Count; i++)
                        {
                            object tick = ticks[i];
                            if (tick == null) continue;
                            Delegate d = Get(tick, "Handler") as Delegate ?? Get(tick, "HandlerBare") as Delegate;
                            if (d != null) Judge(found, "tick", OwnerOf(d), d.Method, now);
                        }
                    }
                    foreach (Delegate d in Handlers(manager))
                    {
                        object owner = OwnerOf(d);
                        Judge(found, "handler", owner, d.Method, now);
                        string mod = ModOf(owner, d.Method);
                        if (mod != null) Count("handlers", mod, "");
                    }
                }

                // The places creatures are told of (nests, troughs, crops).
                object places = api.ModLoader.GetModSystem("Vintagestory.GameContent.POIRegistry");
                if (Get(places, "PoisByChunkColumn") is IDictionary columns)
                    foreach (object list in columns.Values)
                        if (list is IList pois) for (int i = 0; i < pois.Count; i++) Judge(found, "poi", pois[i], null, now);

                if (!server) LookAtGame(game, Count);

                foreach (KeyValuePair<string, object> kv in api.ObjectCache.ToArray())
                {
                    int n = kv.Value is ICollection c ? c.Count : -1;
                    if (n >= 0) Count("cache", NetWatch.ModOfChannel(api, kv.Key) ?? ModOfValue(kv.Value), kv.Key, n);
                }

                LeftBehind.Clear();
                LeftBehind.AddRange(found.Values.OrderByDescending(l => l.Count));
                double minute = now / 60000.0;
                Note(Land, minute, server ? ((ICoreServerAPI)api).WorldManager.AllLoadedChunks.Count : (Get(Get(game, "WorldMap"), "chunks") as ICollection)?.Count ?? 0);
                foreach (var kv in counts)
                {
                    string key = kv.Key.kind + "|" + kv.Key.mod + "|" + kv.Key.name;
                    if (!History.TryGetValue(key, out Series s)) History[key] = s = new Series { Kind = kv.Key.kind, Mod = kv.Key.mod, Name = kv.Key.name };
                    Note(s.Samples, minute, kv.Value);
                }
                foreach (string key in History.Where(kv => kv.Value.Samples[kv.Value.Samples.Count - 1].minute != minute).Select(kv => kv.Key).ToList()) History.Remove(key);
                Looks++;
                Error = null;
            }
            catch (Exception e) { Error = e.GetType().Name + ": " + e.Message; }
            finally { LastLookMs = watch.Elapsed.TotalMilliseconds; }
        }

        static void Note(List<(double, int)> samples, double minute, int count)
        {
            samples.Add((minute, count));
            if (samples.Count > KeepSamples) samples.RemoveAt(0);
        }

        /// <summary>The mod whose class a cache's list or table holds.</summary>
        string ModOfValue(object value)
        {
            foreach (Type t in value.GetType().GetGenericArguments())
            {
                string mod = mods()?.ModOfAssembly(t.Assembly);
                if (mod != null) return mod;
            }
            return null;
        }

        /// <summary>The player's game only: what draws, lights and makes particles, and the sounds that play.</summary>
        void LookAtGame(object game, Action<string, string, string, int> count)
        {
            if (Get(Get(game, "eventManager"), "renderersByStage") is Array stages)
                foreach (object stage in stages)
                    if (stage is IList list)
                        for (int i = 0; i < list.Count; i++)
                        {
                            object renderer = Get(list[i], "Renderer");
                            if (renderer == null) continue;
                            // One made from a plain method: the method says whose it is.
                            Delegate action = renderer.GetType().Name == "DummyRenderer" ? Get(renderer, "action") as Delegate : null;
                            string mod = action != null ? ModOf(OwnerOf(action), action.Method) : ModOf(renderer, null);
                            if (mod != null) count("renderers", mod, "", 1);
                        }
            if (Get(game, "pointlights") is IList lights)
                for (int i = 0; i < lights.Count; i++) { string mod = lights[i] == null ? null : ModOf(lights[i], null); if (mod != null) count("lights", mod, "", 1); }
            if (Get(game, "asyncParticleSpawners") is IList makers)
            {
                Delegate[] all;
                object gate = Get(game, "asyncParticleSpawnersLock") ?? makers;
                lock (gate) all = makers.OfType<Delegate>().ToArray();
                foreach (Delegate d in all) { string mod = ModOf(OwnerOf(d), d.Method); if (mod != null) count("particles", mod, "", 1); }
            }
            Sounds.Clear();
            SoundsPlaying = 0;
            if (Get(game, "ActiveSounds") is IEnumerable sounds)
            {
                var by = new Dictionary<string, SoundCount>(StringComparer.Ordinal);
                foreach (ILoadedSound s in sounds.OfType<ILoadedSound>())
                {
                    SoundsPlaying++;
                    AssetLocation at = s.Params?.Location;
                    string name = at?.ToShortString() ?? "?";
                    if (!by.TryGetValue(name, out SoundCount c)) by[name] = c = new SoundCount { Name = name, Mod = mods()?.Get(at?.Domain)?.Id };
                    if (ModSnapshot.IsGameMod(c.Mod)) c.Mod = null;
                    c.Count++;
                    // Finished, and nobody says it may go: it stays on the list for good.
                    if (s.HasStopped && s.Params?.DisposeOnFinish == false) c.Stopped++;
                }
                Sounds.AddRange(by.Values.OrderByDescending(c => c.Count));
            }
        }

        // ---------------------------------------------------------------- growing

        /// <summary>
        /// Whether something has kept growing: over half an hour or more, never going back by more than a little, half as
        /// many again or more, still going in the last third, and by clearly more than the land that is loaded.
        /// </summary>
        public static bool Growing(IList<(double minute, int count)> samples, IList<(double minute, int count)> land, int floor, double minutes = 30)
        {
            if (samples.Count < 10) return false;
            // What there was in the first five minutes belongs to starting up.
            double begin = samples[0].minute + 5;
            var s = samples.Where(p => p.minute >= begin).ToList();
            if (s.Count < 8 || s[s.Count - 1].minute - s[0].minute < minutes) return false;
            int first = s[0].count, last = s[s.Count - 1].count, top = 0;
            if (last < floor || last - first < floor / 2 || last < first * 1.5) return false;
            foreach (var p in s)
            {
                if (p.count < top * 0.95) return false;
                top = Math.Max(top, p.count);
            }
            if (last <= s[s.Count * 2 / 3].count) return false;
            var l = (land ?? new List<(double, int)>()).Where(p => p.minute >= begin).ToList();
            double grown = last / (double)Math.Max(1, first), landGrown = l.Count < 2 ? 1 : l[l.Count - 1].count / (double)Math.Max(1, l[0].count);
            return grown > landGrown * 1.4;
        }

        /// <summary>How many of a kind there must be before growth is worth a word.</summary>
        public static int Floor(string kind) => kind == "cache" ? 2000 : kind == "handlers" ? 60 : 40;

        public IEnumerable<Series> Growers() => History.Values.Where(s => Growing(s.Samples, Land, Floor(s.Kind))).OrderByDescending(s => s.Samples[s.Samples.Count - 1].count);
    }

    /// <summary>
    /// The lines the game writes to its debug log when a model, a texture or a sound was dropped without being given back
    /// to the graphics card or the sound system: "... is leaking memory, missing call to Dispose". While the game keeps
    /// a trace of where each was made (<see cref="LeakTrace"/>), the trace is in the line and names the mod.
    /// </summary>
    public sealed class LeakLines
    {
        public sealed class Group
        {
            /// <summary>"model", "texture" or "sound".</summary>
            public string Kind;
            public string Mod;
            /// <summary>The mod's own method that made it, or the sound's name.</summary>
            public string Where;
            public int Count;
        }

        public readonly List<Group> Groups = new List<Group>();
        /// <summary>Those without a trace, by kind: nobody can say whose they are.</summary>
        public int Models, Textures, Traced;
        public string Error;
        const string Mark = " is leaking memory, missing call to Dispose";
        static readonly Regex Stamp = new Regex(@"^\d{1,2}\.\d{1,2}\.\d{4} \d{1,2}:\d{2}:\d{2} \[", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static LeakLines Read(IEnumerable<string> lines, ModSnapshot mods)
        {
            var r = new LeakLines();
            string kind = null, first = null;
            var trace = new List<string>();
            void Close()
            {
                if (kind == null) return;
                string mod = null, where = null;
                foreach (string frame in trace)
                {
                    mod = mods?.ModOfFrame(frame);
                    if (mod == null) continue;
                    where = frame.Trim();
                    if (where.StartsWith("at ", StringComparison.Ordinal)) where = where.Substring(3);
                    int paren = where.IndexOf('(');
                    if (paren > 0) where = where.Substring(0, paren);
                    break;
                }
                if (kind == "sound")
                {
                    int from = first.IndexOf("Loaded sound ", StringComparison.Ordinal) + 13;
                    where = first.Substring(from, first.IndexOf(Mark, StringComparison.Ordinal) - from);
                    int colon = where.IndexOf(':');
                    string id = colon > 0 ? mods?.Get(where.Substring(0, colon))?.Id : null;
                    if (id != null && !ModSnapshot.IsGameMod(id)) mod = id;
                }
                if (trace.Count > 0) r.Traced++;
                else if (kind == "model") r.Models++;
                else if (kind == "texture") r.Textures++;
                if (where != null || trace.Count > 0)
                {
                    Group g = r.Groups.FirstOrDefault(q => q.Kind == kind && q.Mod == mod && q.Where == where);
                    if (g == null) r.Groups.Add(g = new Group { Kind = kind, Mod = mod, Where = where });
                    g.Count++;
                }
                kind = null;
                trace.Clear();
            }
            foreach (string line in lines)
            {
                if (line == null) continue;
                bool entry = Stamp.IsMatch(line);
                if (!entry)
                {
                    if (kind != null && line.TrimStart().StartsWith("at ", StringComparison.Ordinal)) trace.Add(line);
                    continue;
                }
                Close();
                int at = line.IndexOf(Mark, StringComparison.Ordinal);
                if (at < 0) continue;
                kind = line.Contains("] MeshRef ") ? "model" : line.Contains("] Texture ") ? "texture" : line.Contains("] Loaded sound ") ? "sound" : null;
                first = line;
                int made = line.IndexOf("Allocated at ", at, StringComparison.Ordinal);
                if (made > 0 && line.IndexOf(" at ", made + 12, StringComparison.Ordinal) >= 0) trace.Add(line.Substring(line.IndexOf("at ", made + 12, StringComparison.Ordinal)));
            }
            Close();
            r.Groups.Sort((a, b) => b.Count.CompareTo(a.Count));
            return r;
        }

        /// <summary>Reads the last 24 MB of the debug log at most. Off the main thread.</summary>
        public static LeakLines ReadFile(string path, ModSnapshot mods)
        {
            try
            {
                if (!File.Exists(path)) return new LeakLines();
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (fs.Length > 24 * 1024 * 1024) fs.Seek(-24 * 1024 * 1024, SeekOrigin.End);
                using var reader = new StreamReader(fs);
                IEnumerable<string> Lines() { string l; while ((l = reader.ReadLine()) != null) yield return l; }
                return Read(Lines(), mods);
            }
            catch (Exception e) { return new LeakLines { Error = e.Message }; }
        }
    }

    /// <summary>
    /// Has the game note where each model and texture is made for a while, so that the lines about lost ones say whose
    /// they are. It costs frame rate, so it is only on for a measured run. Sounds have a switch of the same kind that is
    /// never touched: with it on, the game stops itself on purpose when the sound system runs out of room.
    /// </summary>
    public sealed class LeakTrace
    {
        long endsAt;
        bool hadModels, hadTextures;
        public bool Running { get; private set; }
        public bool Finished { get; private set; }
        public int SecondsLeft => Running ? Math.Max(0, (int)((endsAt - Environment.TickCount64) / 1000)) : 0;
        public System.Action OnFinished;
        bool closing;

        public bool Start(int seconds)
        {
            if (Running) return false;
            hadModels = RuntimeEnv.DebugVAODispose;
            hadTextures = RuntimeEnv.DebugTextureDispose;
            RuntimeEnv.DebugVAODispose = RuntimeEnv.DebugTextureDispose = true;
            endsAt = Environment.TickCount64 + Math.Max(10, Math.Min(600, seconds)) * 1000L;
            Finished = closing = false;
            Running = true;
            return true;
        }

        public void Tick(ICoreAPI api)
        {
            if (!Running || closing || Environment.TickCount64 < endsAt) return;
            // The lines are only written when the lost ones are cleaned up: that is done now, while the notes are still on.
            closing = true;
            Task.Run(() =>
            {
                try { GC.Collect(); GC.WaitForPendingFinalizers(); } catch { }
                api.Event.EnqueueMainThreadTask(() => { if (!Running) return; Stop(); Finished = true; OnFinished?.Invoke(); }, "vintagedoctor-leaktrace");
            });
        }

        public void Stop()
        {
            if (!Running) return;
            RuntimeEnv.DebugVAODispose = hadModels;
            RuntimeEnv.DebugTextureDispose = hadTextures;
            Running = false;
        }
    }

    /// <summary>
    /// Worlds that were left and are still in memory. The mods' code stays loaded when a world is left, so something a
    /// mod keeps in a static field stays too, and if that leads to the old world, all of it stays.
    /// </summary>
    public static class OldWorlds
    {
        sealed class Old { public WeakReference World; public int Collections; public DateTime Left; }
        static readonly List<Old> left = new List<Old>();

        /// <summary>A world is being left: only a weak note of it is kept, which doesn't hold it.</summary>
        public static void Leaving(object world)
        {
            if (world == null) return;
            lock (left) { left.Add(new Old { World = new WeakReference(world), Collections = GC.CollectionCount(2), Left = DateTime.Now }); if (left.Count > 20) left.RemoveAt(0); }
        }

        internal static void Forget() { lock (left) left.Clear(); }

        /// <summary>The ones still there although the game has cleaned its whole memory twice since.</summary>
        public static List<(object world, DateTime left)> Alive(int cleanups = 2)
        {
            lock (left)
            {
                left.RemoveAll(o => !o.World.IsAlive);
                return left.Where(o => GC.CollectionCount(2) - o.Collections >= cleanups).Select(o => (o.World.Target, o.Left)).Where(o => o.Target != null).ToList();
            }
        }

        /// <summary>
        /// The mods' static fields that lead to one of these worlds, as "Class.field" by mod. Looks three steps deep and
        /// stops after a fifth of a second. A class whose first use runs code of its own is left alone.
        /// </summary>
        public static List<(string mod, string field)> Holders(ICollection<object> worlds, IEnumerable<(string mod, Assembly code)> assemblies, long limitMs = 200)
        {
            var found = new List<(string, string)>();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var targets = new HashSet<object>(worlds, ReferenceEqualityComparer.Instance);
            foreach (var (mod, code) in assemblies)
            {
                Type[] types;
                try { types = code.GetTypes(); }
                catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
                catch { continue; }
                foreach (Type t in types)
                {
                    if (watch.ElapsedMilliseconds > limitMs) return found;
                    if (t.ContainsGenericParameters || (t.TypeInitializer != null && (t.Attributes & TypeAttributes.BeforeFieldInit) == 0)) continue;
                    foreach (FieldInfo f in t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (f.IsLiteral || f.FieldType.IsPrimitive || f.FieldType.IsEnum || f.FieldType == typeof(string)) continue;
                        try
                        {
                            int budget = 4000;
                            if (LeadsTo(f.GetValue(null), targets, 3, ref budget, new HashSet<object>(ReferenceEqualityComparer.Instance))) found.Add((mod, t.Name + "." + f.Name));
                        }
                        catch { }
                    }
                }
            }
            return found;
        }

        static bool LeadsTo(object o, HashSet<object> targets, int steps, ref int budget, HashSet<object> seen)
        {
            if (o == null || o is string || --budget < 0) return false;
            if (targets.Contains(o)) return true;
            Type t = o.GetType();
            if (steps == 0 || t.IsPrimitive || t.IsEnum || o is MemberInfo || o is Assembly || !seen.Add(o)) return false;
            // The game's own big objects lead everywhere (today's world too), so they are only compared, never looked into.
            if (t.Assembly == typeof(object).Assembly && !(o is IEnumerable) && !(o is Delegate) || o is ICoreAPI || o is IWorldAccessor || t.Assembly.GetName().Name == "VintagestoryLib") return false;
            if (o is Delegate d)
            {
                foreach (Delegate one in d.GetInvocationList()) if (LeadsTo(one.Target, targets, steps - 1, ref budget, seen)) return true;
                return false;
            }
            if (o is IDictionary map)
            {
                foreach (DictionaryEntry kv in map) { if (budget < 0) return false; if (LeadsTo(kv.Value, targets, steps - 1, ref budget, seen) || LeadsTo(kv.Key, targets, steps - 1, ref budget, seen)) return true; }
                return false;
            }
            if (o is ICollection list)
            {
                foreach (object item in list) { if (budget < 0) return false; if (LeadsTo(item, targets, steps - 1, ref budget, seen)) return true; }
                return false;
            }
            for (Type at = t; at != null && at != typeof(object); at = at.BaseType)
                foreach (FieldInfo f in at.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (f.FieldType.IsPrimitive || f.FieldType.IsEnum || f.FieldType == typeof(string) || f.FieldType.IsPointer) continue;
                    if (LeadsTo(f.GetValue(o), targets, steps - 1, ref budget, seen)) return true;
                }
            return false;
        }
    }

    /// <summary>A mod's code patch that sits at the same place more than once, so its code runs that many times.</summary>
    public sealed class RepeatedPatch
    {
        public string Mod, Place, Method;
        public int Times;

        public static List<RepeatedPatch> Find(ModSnapshot mods)
        {
            var list = new List<RepeatedPatch>();
            foreach (MethodBase method in Harmony.GetAllPatchedMethods().ToList())
            {
                Patches info = Harmony.GetPatchInfo(method);
                if (info == null || method.DeclaringType == null) continue;
                foreach (var kind in new[] { info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers })
                    foreach (var g in kind.Where(p => p.PatchMethod != null).GroupBy(p => (p.owner, p.PatchMethod)).Where(g => g.Count() > 1))
                        list.Add(new RepeatedPatch
                        {
                            Mod = mods?.ModOfAssembly(g.Key.PatchMethod.DeclaringType?.Assembly) ?? mods?.ByLooseName(g.Key.owner),
                            Place = method.DeclaringType.Name + "." + method.Name,
                            Method = g.Key.PatchMethod.DeclaringType?.Name + "." + g.Key.PatchMethod.Name,
                            Times = g.Count()
                        });
            }
            return list;
        }
    }

    /// <summary>What mods keep with players and with pieces of land in the save, and land that is kept loaded for good (server).</summary>
    public sealed class SavedExtras
    {
        public sealed class Entry
        {
            /// <summary>"player" or "land".</summary>
            public string Kind;
            public string Name, Mod;
            public int Owners;
            public long Bytes, Largest;
            /// <summary>Whose the largest is: the player's name, or where the land is.</summary>
            public string LargestAt;
        }

        public readonly List<Entry> Entries = new List<Entry>();
        public int KeptLoaded;
        public string Error;
        /// <summary>One piece of data as big as this is worth a warning: it is read and written whole each time, and land's goes to every player who comes near.</summary>
        public const long BigForPlayer = 512 * 1024, BigForLand = 128 * 1024;

        public static SavedExtras Read(ICoreServerAPI sapi)
        {
            var r = new SavedExtras();
            var by = new Dictionary<string, Entry>(StringComparer.Ordinal);
            void Add(string kind, IDictionary<string, byte[]> data, System.Func<string> where)
            {
                if (data == null || data.Count == 0) return;
                foreach (KeyValuePair<string, byte[]> kv in data.ToArray())
                {
                    long n = kv.Value?.Length ?? 0;
                    string key = kind + "|" + kv.Key;
                    if (!by.TryGetValue(key, out Entry e)) by[key] = e = new Entry { Kind = kind, Name = kv.Key, Mod = NetWatch.ModOfChannel(sapi, kv.Key) };
                    e.Owners++;
                    e.Bytes += n;
                    if (n > e.Largest) { e.Largest = n; e.LargestAt = where(); }
                }
            }
            try
            {
                // Every player whose data is loaded, not only the ones online.
                if (PileWatch.Get(PileWatch.Get(sapi.World, "PlayerDataManager"), "WorldDataByUID") is IDictionary players)
                    foreach (DictionaryEntry kv in players)
                        Add("player", PileWatch.Get(kv.Value, "ModData") as IDictionary<string, byte[]>, () => sapi.PlayerData.GetPlayerDataByUid(kv.Key as string)?.LastKnownPlayername ?? "?");
                foreach (KeyValuePair<long, IServerChunk> kv in sapi.WorldManager.AllLoadedChunks)
                    Add("land", PileWatch.Get(kv.Value, "ModData") as IDictionary<string, byte[]>, () => Place(sapi, kv.Key));
                r.KeptLoaded = (PileWatch.Get(sapi.World, "forceLoadedChunkColumns") as ICollection<long>)?.Count ?? 0;
            }
            catch (Exception e) { r.Error = e.GetType().Name + ": " + e.Message; }
            r.Entries.AddRange(by.Values.OrderByDescending(e => e.Largest));
            return r;
        }

        /// <summary>A piece of land's middle, the way the map shows it.</summary>
        static string Place(ICoreServerAPI sapi, long index)
        {
            // The game numbers pieces of land by its own width and depth, which can be more than the map's.
            object map = PileWatch.Get(sapi.World, "WorldMap");
            long wide = PileWatch.Get(map, "index3dMulX") is int w ? w : 0, deep = PileWatch.Get(map, "index3dMulZ") is int d ? d : 0;
            if (wide <= 0 || deep <= 0) return "?";
            Vec3i at = new BlockPos((int)(index % wide * 32 + 16), 0, (int)(index / wide % deep * 32 + 16), 0).ToLocalPosition(sapi);
            return at.X + ", " + at.Z;
        }
    }
}
