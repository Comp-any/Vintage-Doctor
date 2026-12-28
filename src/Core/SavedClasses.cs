using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using ProtoBuf;

namespace VintageDoctor
{
    /// <summary>A saved field that comes back wrong when it held 0, false or nothing.</summary>
    public sealed class StartingValue
    {
        public string Mod, Class, Member, Value;
        /// <summary>A list or table that starts with entries: what was saved is added to them.</summary>
        public bool List;
    }

    /// <summary>
    /// Classes mods save or send (1.17.0). The game writes them with a library that leaves out a field that is 0, false or
    /// empty and, when reading, makes a fresh object and fills in what was written. So a field that starts at 5 and was
    /// saved as 0 comes back as 5, and a list that starts with entries has them again on top of the saved ones.
    /// Every such class with a constructor without arguments is made once and its fields looked at.
    /// </summary>
    public static class SavedClasses
    {
        static readonly ConditionalWeakTable<ModSnapshot, List<StartingValue>> done = new ConditionalWeakTable<ModSnapshot, List<StartingValue>>();
        static readonly object gate = new object();

        /// <summary>Every mod's, looked for once (some of it slow, so off the main thread the first time).</summary>
        public static List<StartingValue> Of(ModSnapshot mods)
        {
            lock (gate)
            {
                if (done.TryGetValue(mods, out List<StartingValue> known)) return known;
                var found = new List<StartingValue>();
                foreach (ModEntry m in mods.UserMods)
                    foreach (Assembly a in m.Assemblies)
                    {
                        Type[] types;
                        try { types = a.GetTypes(); }
                        catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
                        catch { continue; }
                        // (The self-test's own examples of it aren't anybody's mistake.)
                        foreach (Type t in types.Where(t => t.DeclaringType != typeof(SelfTest))) { try { foreach (StartingValue v in Look(t)) { v.Mod = m.Id; found.Add(v); } } catch { } }
                    }
                done.Add(mods, found);
                return found;
            }
        }

        /// <summary>Classes that are part of the running game: making one could do something.</summary>
        static readonly HashSet<string> Leave = new HashSet<string>(StringComparer.Ordinal)
        {
            "ModSystem", "Entity", "EntityBehavior", "BlockEntity", "BlockEntityBehavior", "CollectibleObject", "CollectibleBehavior", "BlockBehavior", "GuiDialog", "GuiElement",
            "InventoryBase", "ServerSystem", "ClientSystem", "Thread", "Stream", "MapLayer", "AiTaskBase", "Delegate", "Attribute", "Exception"
        };

        static bool GameObject(Type t)
        {
            for (Type b = t; b != null; b = b.BaseType) if (Leave.Contains(b.Name)) return true;
            return typeof(IDisposable).IsAssignableFrom(t);
        }

        const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>The fields of one class that don't start at zero; nothing for a class that isn't saved this way or looks after them itself.</summary>
        public static List<StartingValue> Look(Type t)
        {
            var found = new List<StartingValue>();
            if (!t.IsClass || t.IsAbstract || t.ContainsGenericParameters) return found;
            var contract = t.GetCustomAttribute<ProtoContractAttribute>(false);
            // Made without its constructor when read: nothing has a starting value then.
            if (contract == null || contract.SkipConstructor || GameObject(t)) return found;
            if (t.GetConstructor(Own, null, Type.EmptyTypes, null) == null) return found;
            // A class that sets its fields itself just before it is read.
            if (t.GetMethods(Own).Any(m => m.IsDefined(typeof(ProtoBeforeDeserializationAttribute), true) || m.IsDefined(typeof(System.Runtime.Serialization.OnDeserializingAttribute), true))) return found;

            bool all = contract.ImplicitFields != ImplicitFields.None;
            var members = new List<(MemberInfo member, Type type, System.Func<object, object> get)>();
            foreach (FieldInfo f in t.GetFields(Own)) if (Counts(f, all && f.IsPublic)) members.Add((f, f.FieldType, f.GetValue));
            foreach (PropertyInfo p in t.GetProperties(Own))
                if (p.CanRead && p.GetIndexParameters().Length == 0 && Counts(p, all && p.CanWrite && p.GetMethod?.IsPublic == true)) members.Add((p, p.PropertyType, p.GetValue));
            if (members.Count == 0) return found;

            object fresh = Activator.CreateInstance(t, true);
            foreach (var (member, type, get) in members)
            {
                var how = member.GetCustomAttribute<ProtoMemberAttribute>(true);
                // The class says itself when to write the field.
                if (t.GetMethod("ShouldSerialize" + member.Name, Own) != null || t.GetProperty(member.Name + "Specified", Own) != null || t.GetField(member.Name + "Specified", Own) != null) continue;
                object value;
                try { value = get(fresh); } catch { continue; }
                if (value == null) continue;
                var v = new StartingValue { Class = (t.FullName ?? t.Name).Replace('+', '.'), Member = member.Name };
                if (!(value is string) && value is IEnumerable many)
                {
                    if (how?.OverwriteList == true) continue;
                    int n = many.Cast<object>().Take(1000).Count();
                    if (n == 0) continue;
                    v.List = true;
                    v.Value = n.ToString(CultureInfo.InvariantCulture);
                    found.Add(v);
                    continue;
                }
                if (how?.IsRequired == true) continue;
                object usual = member.GetCustomAttribute<DefaultValueAttribute>(true)?.Value;
                if (usual != null && Same(usual, value)) continue;
                if (value is string s) { if (s.Length == 0) continue; v.Value = "\"" + LogScan.Shorten(s, 40) + "\""; }
                else if (value is Enum) { if (Convert.ToDecimal(value, CultureInfo.InvariantCulture) == 0) continue; v.Value = value.ToString(); }
                else if (value is bool b) { if (!b) continue; v.Value = "true"; }
                else if (value is IConvertible && !(value is DateTime)) { if (Convert.ToDouble(value, CultureInfo.InvariantCulture) == 0) continue; v.Value = Convert.ToString(value, CultureInfo.InvariantCulture); }
                else continue;
                found.Add(v);
            }
            return found;
        }

        static bool Counts(MemberInfo m, bool implied) => m.IsDefined(typeof(ProtoMemberAttribute), true) || (implied && !m.IsDefined(typeof(ProtoIgnoreAttribute), true));

        static bool Same(object a, object b)
        {
            if (a.Equals(b)) return true;
            try { return Convert.ToString(a, CultureInfo.InvariantCulture) == Convert.ToString(b, CultureInfo.InvariantCulture) || (a is IConvertible && b is IConvertible && !(a is string) && !(b is string) && Convert.ToDouble(a, CultureInfo.InvariantCulture) == Convert.ToDouble(b, CultureInfo.InvariantCulture)); }
            catch { return false; }
        }
    }
}
