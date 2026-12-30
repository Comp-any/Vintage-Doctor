using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>The game's list of mods that are switched off ("id@version"): a player's own, which the Mod Manager shows and single player goes by, or a dedicated server's, in its config.</summary>
    public static class ModSwitches
    {
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        static Type PlayersSettings()
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()) if (a.GetType("Vintagestory.Client.NoObf.ClientSettings", false) is { } t) return t;
            return null;
        }

        static bool OnServer(ICoreAPI api) => api is ICoreServerAPI sapi && sapi.Server.IsDedicated;

        static (object holder, MemberInfo list) Servers(ICoreAPI api)
        {
            object config = ((ICoreServerAPI)api).Server.Config;
            object world = config.GetType().GetProperty("WorldConfig", Any)?.GetValue(config);
            MemberInfo list = world == null ? null : (MemberInfo)world.GetType().GetField("DisabledMods", Any) ?? world.GetType().GetProperty("DisabledMods", Any);
            return (world, list);
        }

        /// <summary>The list as it is now, a copy; null: this version of the game keeps it elsewhere.</summary>
        public static List<string> Read(ICoreAPI api)
        {
            try
            {
                object list;
                if (OnServer(api))
                {
                    var (holder, member) = Servers(api);
                    if (member == null) return null;
                    list = member is FieldInfo f ? f.GetValue(holder) : ((PropertyInfo)member).GetValue(holder);
                }
                else
                {
                    PropertyInfo own = PlayersSettings()?.GetProperty("DisabledMods", Any);
                    if (own == null) return null;
                    list = own.GetValue(null);
                }
                return (list as IEnumerable)?.Cast<string>().ToList() ?? new List<string>();
            }
            catch { return null; }
        }

        /// <summary>Puts another list in its place and has the game write it to disk. False: it isn't what was asked for now.</summary>
        public static bool Write(ICoreAPI api, List<string> list)
        {
            try
            {
                var own = new List<string>(list);
                if (OnServer(api))
                {
                    var (holder, member) = Servers(api);
                    if (member is FieldInfo f) f.SetValue(holder, own);
                    else if (member is PropertyInfo p) p.SetValue(holder, own);
                    else return false;
                    object config = ((ICoreServerAPI)api).Server.Config;
                    ((ICoreServerAPI)api).Server.MarkConfigDirty();
                    // (and at once, not at the next tick: whatever is written down after this has to be true after a crash too)
                    config.GetType().GetMethod("Save", Any, null, Type.EmptyTypes, null)?.Invoke(config, null);
                }
                else
                {
                    Type settings = PlayersSettings();
                    settings.GetProperty("DisabledMods", Any).SetValue(null, own);
                    // (at once: the game may be about to crash, which is what is being looked for)
                    object all = settings.GetField("Inst", Any)?.GetValue(null) ?? settings.GetProperty("Inst", Any)?.GetValue(null);
                    all?.GetType().GetMethod("Save", Any, null, new[] { typeof(bool) }, null)?.Invoke(all, new object[] { true });
                }
                return Read(api)?.SequenceEqual(list) == true;
            }
            catch { return false; }
        }
    }
}
