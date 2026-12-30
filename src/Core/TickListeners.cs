using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>
    /// The game's lists of what mods asked to be called for (1.17.0): tick listeners (every so often, until taken away)
    /// and delayed callbacks (once). They are kept in the game's event manager and read by name, so a game version that
    /// keeps them elsewhere only means nothing is found. Each holds the method to call, and whose that is tells the mod.
    /// </summary>
    public static class TickListeners
    {
        public sealed class One
        {
            public string Mod, Method;
            /// <summary>The block entity or creature whose method it is; null for a mod's own.</summary>
            public object Owner;
            /// <summary>Kept in the game's list of listeners that belong to a place.</summary>
            public bool AtBlock;
            public Vintagestory.API.MathTools.BlockPos Pos;
        }

        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        static readonly string[] Lists = { "GameTickListenersEntity", "DelayedCallbacksEntity", "GameTickListenersBlock", "DelayedCallbacksBlock", "SingleDelayedCallbacksBlock" };
        static readonly Dictionary<(Type, string), FieldInfo> fields = new Dictionary<(Type, string), FieldInfo>();

        internal static FieldInfo Field(Type type, string name)
        {
            lock (fields)
            {
                if (fields.TryGetValue((type, name), out FieldInfo f)) return f;
                for (Type t = type; t != null && f == null; t = t.BaseType) f = t.GetField(name, Any);
                fields[(type, name)] = f;
                return f;
            }
        }

        internal static object Get(object from, string name) => from == null ? null : Field(from.GetType(), name)?.GetValue(from);

        /// <summary>The game's event managers on this side (the server has two, one of them the mods').</summary>
        internal static List<object> Managers(ICoreAPI api)
        {
            var found = new List<object>();
            foreach (string name in new[] { "EventManager", "ModEventManager", "eventManager" })
            {
                object m = Get(api.World, name);
                if (m != null && !found.Any(o => ReferenceEquals(o, m))) found.Add(m);
            }
            return found;
        }

        /// <summary>Whether the lists were found at all.</summary>
        public static bool CanRead(ICoreAPI api) => Managers(api).Any(m => Get(m, Lists[0]) != null);

        /// <summary>Every listener and callback of a mod's (the game's own are left out). Main thread only.</summary>
        public static IEnumerable<One> Read(ICoreAPI api, ModSnapshot mods)
        {
            foreach (object manager in Managers(api))
            {
                foreach (string name in Lists)
                {
                    object list = Get(manager, name);
                    if (list is IDictionary map) list = map.Values;
                    if (!(list is IEnumerable many)) continue;
                    foreach (object l in many)
                    {
                        // A listener that was taken away leaves an empty place in the list.
                        if (l == null) continue;
                        var handler = (Get(l, "Handler") ?? Get(l, "HandlerBare")) as Delegate;
                        if (handler == null) continue;
                        object target = Unwrap(handler.Target);
                        Type type = target?.GetType() ?? handler.Method.DeclaringType;
                        string mod = mods?.ModOfAssembly(type?.Assembly) ?? mods?.ModOfAssembly(handler.Method.DeclaringType?.Assembly);
                        if (mod == null) continue;
                        yield return new One
                        {
                            Mod = mod, Method = Named(handler.Method), AtBlock = name.EndsWith("Block", StringComparison.Ordinal),
                            Owner = target is BlockEntity || target is BlockEntityBehavior || target is Entity || target is EntityBehavior ? target : null,
                            Pos = Get(l, "Pos") as Vintagestory.API.MathTools.BlockPos
                        };
                    }
                }
            }
        }

        /// <summary>Where one of the game's listeners belongs: a block's place, or the creature it is of; null for one without a place.</summary>
        internal static object PlaceOf(object listener)
        {
            if (Get(listener, "Pos") is Vintagestory.API.MathTools.BlockPos pos) return pos;
            object target = Unwrap(((Get(listener, "Handler") ?? Get(listener, "HandlerBare")) as Delegate)?.Target);
            return (target as BlockEntity ?? (target as BlockEntityBehavior)?.Blockentity)?.Pos ?? (object)(target as Entity ?? (target as EntityBehavior)?.entity);
        }

        /// <summary>What a small piece of code written in place was made in: the compiler wraps it in a class of its own.</summary>
        static object Unwrap(object target)
        {
            for (int i = 0; i < 3 && target != null && target.GetType().Name.IndexOf("DisplayClass", StringComparison.Ordinal) >= 0; i++)
            {
                object inner = null;
                foreach (FieldInfo f in target.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    if (f.Name.IndexOf("__this", StringComparison.Ordinal) >= 0 || f.Name.IndexOf("$__locals", StringComparison.Ordinal) >= 0) { inner = f.GetValue(target); if (inner != null) break; }
                if (inner == null) return target;
                target = inner;
            }
            return target;
        }

        /// <summary>"SomeMod.Pump.Tick"; for code written in place, the method it stands in ("SomeMod.Pump.Start, code written in place").</summary>
        internal static string Named(MethodInfo method)
        {
            Type type = method.DeclaringType;
            while (type?.DeclaringType != null && type.Name.Length > 0 && !char.IsLetter(type.Name[0])) type = type.DeclaringType;
            string name = method.Name;
            int open = name.IndexOf('<'), close = name.IndexOf('>');
            if (open == 0 && close > 1) name = name.Substring(1, close - 1);
            else if (open >= 0) name = "?";
            return (type?.FullName ?? "?").Replace('+', '.') + "." + name;
        }

        /// <summary>
        /// The ones that belong to nothing that is loaded and unloaded: what a block entity or a creature asked for goes
        /// up and down with the land and is judged by whether its owner is still there (<see cref="Orphan"/>).
        /// </summary>
        public static void CountLoose(ICoreAPI api, ModSnapshot mods, Action<string> one)
        {
            foreach (One l in Read(api, mods)) if (l.Owner == null && !l.AtBlock) one(l.Mod);
        }

        /// <summary>
        /// Whether a listener's block entity or creature is no longer in the world: it was broken, unloaded or removed,
        /// but goes on being called and can't be cleared from memory.
        /// </summary>
        public static bool Orphan(ICoreAPI api, One l)
        {
            try
            {
                BlockEntity be = l.Owner as BlockEntity ?? (l.Owner as BlockEntityBehavior)?.Blockentity;
                if (be != null) return be.Pos != null && !ReferenceEquals(api.World.BlockAccessor.GetBlockEntity(be.Pos), be);
                Entity e = l.Owner as Entity ?? (l.Owner as EntityBehavior)?.entity;
                if (e == null || e is EntityPlayer || !(api is ICoreServerAPI sapi)) return false;
                return !sapi.World.LoadedEntities.ContainsKey(e.EntityId);
            }
            catch { return false; }
        }
    }
}
