using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>One thing kept in the world's save under a name.</summary>
    public sealed class SaveEntry
    {
        public string Name;
        public long Bytes;
        /// <summary>The mod's id, "game", or null when nobody could be told.</summary>
        public string Owner;
    }

    /// <summary>
    /// What mods keep in the world's save (1.17.0): the game holds it as names with bytes, all of it in memory, and writes
    /// all of it at every save. Whose an entry is comes from its name, or from the code that holds that name.
    /// </summary>
    public static class SaveData
    {
        public const string Game = "game";
        static readonly Dictionary<string, string> owners = new Dictionary<string, string>(StringComparer.Ordinal);
        static readonly object gate = new object();

        public static List<SaveEntry> Entries(ICoreServerAPI sapi, ModSnapshot mods)
        {
            var list = new List<SaveEntry>();
            if (!(TickListeners.Get(sapi.WorldManager.SaveGame, "ModData") is IDictionary data)) return null;
            foreach (DictionaryEntry kv in data)
            {
                if (!(kv.Key is string name)) continue;
                list.Add(new SaveEntry { Name = name, Bytes = (kv.Value as byte[])?.LongLength ?? 0 });
            }
            Own(list, sapi, mods);
            return list.OrderByDescending(e => e.Bytes).ThenBy(e => e.Name, StringComparer.Ordinal).ToList();
        }

        /// <summary>The mod whose id the name begins with or holds; the longest id wins ("vintagee" over "vintage").</summary>
        public static string OwnerByName(string name, IEnumerable<string> ids)
        {
            string loose = ModSnapshot.Loose(name);
            return ids.Where(id => ModSnapshot.Loose(id).Length >= 4 && loose.Contains(ModSnapshot.Loose(id))).OrderByDescending(id => id.Length).FirstOrDefault()
                ?? ids.FirstOrDefault(id => name.StartsWith(id + ":", StringComparison.OrdinalIgnoreCase));
        }

        static void Own(List<SaveEntry> list, ICoreServerAPI sapi, ModSnapshot mods)
        {
            lock (gate)
            {
                var open = list.Where(e => !owners.ContainsKey(e.Name)).ToList();
                foreach (SaveEntry e in open) owners[e.Name] = OwnerByName(e.Name, mods.UserMods.Select(m => m.Id));
                open.RemoveAll(e => owners[e.Name] != null || e.Name.Length < 4);
                if (open.Count > 0)
                {
                    // The name as code holds it: whole, two bytes a letter. The game's own code first, since mods read its entries too.
                    var files = new List<(string mod, string file)>();
                    void Add(string mod, Assembly a) { try { if (!string.IsNullOrEmpty(a?.Location) && File.Exists(a.Location)) files.Add((mod, a.Location)); } catch { } }
                    Add(Game, sapi.World.GetType().Assembly);
                    foreach (ModEntry m in mods.Mods.OrderBy(m => m.Core ? 0 : 1)) foreach (Assembly a in m.Assemblies) Add(m.Core ? Game : m.Id, a);
                    foreach (var (mod, file) in files)
                    {
                        if (open.Count == 0) break;
                        byte[] bytes;
                        try { bytes = File.ReadAllBytes(file); } catch { continue; }
                        foreach (SaveEntry e in open.ToList())
                        {
                            if (bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(e.Name)) < 0) continue;
                            owners[e.Name] = mod;
                            open.Remove(e);
                        }
                    }
                }
                foreach (SaveEntry e in list) e.Owner = owners[e.Name];
            }
        }

        // ---------------------------------------------------------------- from session to session

        public sealed class Session
        {
            public string Time;
            public Dictionary<string, long> Sizes = new Dictionary<string, long>();
        }

        /// <summary>By world: how big each entry was when the world was opened, the last ten times.</summary>
        public sealed class History
        {
            public Dictionary<string, List<Session>> Worlds = new Dictionary<string, List<Session>>();

            public static History Load(string file)
            {
                try { if (File.Exists(file)) return JsonConvert.DeserializeObject<History>(File.ReadAllText(file)) ?? new History(); } catch { }
                return new History();
            }

            public void Save(string file)
            {
                string tmp = file + ".tmp";
                File.WriteAllText(tmp, JsonConvert.SerializeObject(this, Formatting.Indented));
                File.Move(tmp, file, true);
            }

            public List<Session> Of(string world) => Worlds.TryGetValue(world ?? "", out List<Session> s) && s != null ? s : new List<Session>();

            public void Add(string world, IEnumerable<SaveEntry> entries, DateTime when)
            {
                if (!Worlds.TryGetValue(world ?? "", out List<Session> list) || list == null) Worlds[world ?? ""] = list = new List<Session>();
                var s = new Session { Time = when.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) };
                // The small ones can't become a problem from one session to the next.
                foreach (SaveEntry e in entries.Where(e => e.Bytes >= 1024).OrderByDescending(e => e.Bytes).Take(100)) s.Sizes[e.Name] = e.Bytes;
                list.Add(s);
                while (list.Count > 10) list.RemoveAt(0);
                while (Worlds.Count > 30) Worlds.Remove(Worlds.Keys.First(k => k != (world ?? "")));
            }
        }

        /// <summary>The least an entry must hold before growing is worth a word, and how many sessions in a row it must have grown.</summary>
        public const long GrowFloor = 100 * 1024, Large = 1024 * 1024;
        public const int GrowSessions = 5;

        /// <summary>Whether an entry was bigger each time the world was opened: at least five times running, and half as big again by now. Gives the first size.</summary>
        public static bool Grows(IList<Session> sessions, string name, out long first)
        {
            first = 0;
            if (sessions == null || sessions.Count < GrowSessions) return false;
            var sizes = sessions.Skip(sessions.Count - GrowSessions).Select(s => s.Sizes.TryGetValue(name, out long n) ? n : 0).ToList();
            for (int i = 1; i < sizes.Count; i++) if (sizes[i] <= sizes[i - 1]) return false;
            first = sizes[0];
            return sizes[sizes.Count - 1] >= GrowFloor && sizes[sizes.Count - 1] >= first * 3 / 2;
        }
    }
}
