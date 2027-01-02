using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace VintageDoctor
{
    /// <summary>A text whose places for values ({0}, {1}) don't fit.</summary>
    public sealed class PlaceProblem
    {
        public string Mod, Key, Language;
        /// <summary>Numbers the English text has and this one lacks, and numbers only this one has.</summary>
        public List<int> Missing = new List<int>(), Extra = new List<int>();
        /// <summary>The English text itself leaves a number out ({0} and {2}).</summary>
        public bool Gap;
    }

    /// <summary>
    /// The places for values in mods' translations (1.17.0), each against the English text of the same file. A number
    /// that only the translation has makes the game write an error and show the text with its braces; one it lacks
    /// means the player is never told that value. Read from the mods' own files, off the main thread, once.
    /// </summary>
    public static class LangPlaces
    {
        static readonly ConditionalWeakTable<ModSnapshot, List<PlaceProblem>> done = new ConditionalWeakTable<ModSnapshot, List<PlaceProblem>>();
        static readonly object gate = new object();

        public static List<PlaceProblem> Of(ModSnapshot mods)
        {
            lock (gate)
            {
                if (done.TryGetValue(mods, out List<PlaceProblem> known)) return known;
                var found = new List<PlaceProblem>();
                foreach (ModEntry m in mods.UserMods)
                {
                    try { foreach (PlaceProblem p in Compare(Files(m.SourcePath))) { p.Mod = m.Id; found.Add(p); } }
                    catch { }
                }
                done.Add(mods, found);
                return found;
            }
        }

        static readonly Regex LangPath = new Regex(@"^assets/([^/]+)/lang/(?:.*/)?(worldconfig-)?([a-z]{2,3}(?:-[a-z0-9]{2,4})?)\.json$", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>A mod's lang files, from its zip or its folder: (domain and kind, language, texts).</summary>
        public static List<(string group, string language, Dictionary<string, string> texts)> Files(string source)
        {
            var list = new List<(string, string, Dictionary<string, string>)>();
            void Add(string path, System.Func<string> read)
            {
                Match m = LangPath.Match(path);
                if (!m.Success) return;
                var texts = new Dictionary<string, string>(StringComparer.Ordinal);
                // A file that can't be read has a card of its own.
                try { foreach (JProperty p in JObject.Parse(read()).Properties()) if (p.Value.Type == JTokenType.String) texts[p.Name] = (string)p.Value; }
                catch (JsonException) { return; }
                list.Add((m.Groups[1].Value + "/" + m.Groups[2].Value, m.Groups[3].Value.ToLowerInvariant(), texts));
            }
            if (Directory.Exists(source))
            {
                string assets = Path.Combine(source, "assets");
                if (Directory.Exists(assets))
                    foreach (string f in Directory.GetFiles(assets, "*.json", SearchOption.AllDirectories)) Add("assets/" + Path.GetRelativePath(assets, f).Replace('\\', '/'), () => File.ReadAllText(f));
            }
            else if (File.Exists(source) && source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using (ZipArchive zip = ZipFile.OpenRead(source))
                    foreach (ZipArchiveEntry e in zip.Entries) Add(e.FullName, () => { try { return FolderScan.TextOf(e, FolderScan.MostText); } catch (InvalidDataException) { return ""; } });
            }
            return list;
        }

        // {0}, {0:0.##}, {0,5} and the game's own {p0:none|one|many}; two braces are a brace.
        static readonly Regex Place = new Regex(@"\{p?(\d{1,2})\s*(?:[,:][^{}]*)?\}", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static SortedSet<int> Places(string text)
        {
            var set = new SortedSet<int>();
            if (string.IsNullOrEmpty(text) || text.IndexOf('{') < 0) return set;
            foreach (Match m in Place.Matches(text.Replace("{{", "  ").Replace("}}}", "}  "))) set.Add(int.Parse(m.Groups[1].Value));
            return set;
        }

        public static List<PlaceProblem> Compare(IList<(string group, string language, Dictionary<string, string> texts)> files)
        {
            var found = new List<PlaceProblem>();
            foreach (var g in files.GroupBy(f => f.group))
            {
                var english = new Dictionary<string, SortedSet<int>>(StringComparer.Ordinal);
                foreach (var f in g.Where(f => f.language == "en"))
                    foreach (var kv in f.texts)
                    {
                        SortedSet<int> places = english[kv.Key] = Places(kv.Value);
                        if (places.Count > 0 && places.Max + 1 != places.Count)
                            found.Add(new PlaceProblem { Key = kv.Key, Language = "en", Gap = true, Missing = Enumerable.Range(0, places.Max).Where(n => !places.Contains(n)).ToList() });
                    }
                foreach (var f in g.Where(f => f.language != "en"))
                    foreach (var kv in f.texts)
                    {
                        // An empty text isn't a translation, and a key the English file lacks has nothing to be held against.
                        if (string.IsNullOrWhiteSpace(kv.Value) || !english.TryGetValue(kv.Key, out SortedSet<int> want)) continue;
                        SortedSet<int> has = Places(kv.Value);
                        if (has.SetEquals(want)) continue;
                        found.Add(new PlaceProblem { Key = kv.Key, Language = f.language, Missing = want.Except(has).ToList(), Extra = has.Except(want).ToList() });
                    }
            }
            return found;
        }
    }
}
