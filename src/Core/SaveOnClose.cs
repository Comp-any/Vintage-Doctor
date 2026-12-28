using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Vintagestory.API.Common;

namespace VintageDoctor
{
    /// <summary>A mod that may have cleared what it wants to save by the time the closing world is saved.</summary>
    public sealed class CloseLoss
    {
        public string Mod, Handler, Dispose;
        /// <summary>The fields its save code reads that its Dispose empties; empty when Dispose stops listening for the save instead.</summary>
        public List<string> Fields = new List<string>();
        public bool StopsListening;
    }

    /// <summary>
    /// Data lost when the world closes (1.17.0). A stopping server first tells every mod system to clear up (Dispose) and
    /// only then says "the world is being saved". Mods still listening are called then, so what a mod keeps is stored,
    /// unless its Dispose threw it away or stopped listening. Seen from the code: the fields the save handler reads, and
    /// the ones Dispose empties. A mod that stores in its Dispose too, or stores at every change, loses nothing; the
    /// first is seen, the second isn't, so this is only ever a note.
    /// </summary>
    public static class SaveOnClose
    {
        static readonly Dictionary<MethodBase, Reads> remembered = new Dictionary<MethodBase, Reads>();

        sealed class Reads
        {
            public readonly HashSet<FieldInfo> Loaded = new HashSet<FieldInfo>(), Emptied = new HashSet<FieldInfo>();
            public readonly HashSet<string> Calls = new HashSet<string>(StringComparer.Ordinal);
            public readonly HashSet<MethodBase> Methods = new HashSet<MethodBase>();
        }

        /// <summary>What a method and the methods of the same mod it calls (three deep) do with fields.</summary>
        static Reads Of(MethodBase method)
        {
            lock (remembered)
            {
                if (remembered.TryGetValue(method, out Reads known)) return known;
                var r = new Reads();
                Follow(method, method.DeclaringType?.Assembly, 3, r);
                return remembered[method] = r;
            }
        }

        static void Follow(MethodBase method, Assembly home, int deep, Reads r)
        {
            if (method == null || !r.Methods.Add(method) || method.GetMethodBody() == null) return;
            List<KeyValuePair<OpCode, object>> code;
            try { code = PatchProcessor.ReadMethodBody(method).Where(i => i.Key != OpCodes.Nop).ToList(); }
            catch { return; }
            for (int i = 0; i < code.Count; i++)
            {
                OpCode op = code[i].Key;
                if (code[i].Value is FieldInfo f)
                {
                    if (op == OpCodes.Ldfld || op == OpCodes.Ldsfld || op == OpCodes.Ldflda || op == OpCodes.Ldsflda)
                    {
                        r.Loaded.Add(f);
                        // field.Clear(), field?.Clear()
                        for (int k = i + 1; k < Math.Min(code.Count, i + 6); k++)
                        {
                            if (code[k].Value is FieldInfo) break;
                            if (code[k].Value is MethodBase called) { if (called.Name == "Clear") r.Emptied.Add(f); break; }
                        }
                    }
                    else if ((op == OpCodes.Stfld || op == OpCodes.Stsfld) && i > 0 && (code[i - 1].Key == OpCodes.Ldnull || code[i - 1].Key == OpCodes.Newobj)) r.Emptied.Add(f);
                }
                else if (code[i].Value is MethodBase m)
                {
                    r.Calls.Add(m.Name);
                    if (deep > 0 && m.DeclaringType?.Assembly == home) Follow(m, home, deep - 1, r);
                }
            }
        }

        /// <summary>The mods' methods that are called when the world is being saved.</summary>
        public static List<Delegate> Handlers(ICoreAPI api, ModSnapshot mods, out bool readable)
        {
            object manager = TickListeners.Get(api.World, "ModEventManager");
            FieldInfo field = manager == null ? null : TickListeners.Field(manager.GetType(), "OnGameWorldBeingSaved");
            readable = field != null;
            var all = (field?.GetValue(manager) as Delegate)?.GetInvocationList() ?? new Delegate[0];
            return all.Where(d => mods.ModOfAssembly(d.Method.DeclaringType?.Assembly) != null).ToList();
        }

        public static List<CloseLoss> Find(IEnumerable<Delegate> handlers, ModSnapshot mods)
        {
            var found = new List<CloseLoss>();
            foreach (Delegate h in handlers)
            {
                string mod = mods.ModOfAssembly(h.Method.DeclaringType?.Assembly);
                Reads save = Of(h.Method);
                foreach (Type t in Systems(h.Method.DeclaringType.Assembly))
                {
                    MethodInfo dispose = t.GetMethod("Dispose", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
                    if (dispose == null || dispose.DeclaringType?.Assembly != t.Assembly) continue;
                    CloseLoss loss = Between(h.Method, save, dispose);
                    if (loss == null || found.Any(k => k.Handler == loss.Handler && k.Dispose == loss.Dispose)) continue;
                    loss.Mod = mod;
                    found.Add(loss);
                }
            }
            return found;
        }

        static IEnumerable<Type> Systems(Assembly a)
        {
            Type[] types;
            try { types = a.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
            return types.Where(t => typeof(ModSystem).IsAssignableFrom(t) && !t.IsAbstract);
        }

        static CloseLoss Between(MethodInfo handler, Reads save, MethodInfo dispose)
        {
            Reads end = Of(dispose);
            // It stores what it has before it clears up.
            if (end.Methods.Contains(handler) || end.Calls.Contains("StoreData")) return null;
            bool stops = end.Calls.Contains("remove_GameWorldSave") && dispose.DeclaringType == Outer(handler.DeclaringType);
            var fields = save.Loaded.Where(f => end.Emptied.Contains(f)).Select(f => f.Name.TrimStart('_')).Distinct().ToList();
            if (!stops && fields.Count == 0) return null;
            return new CloseLoss { Handler = TickListeners.Named(handler), Dispose = TickListeners.Named(dispose), Fields = fields, StopsListening = stops };
        }

        static Type Outer(Type t) { while (t?.DeclaringType != null) t = t.DeclaringType; return t; }
    }
}
