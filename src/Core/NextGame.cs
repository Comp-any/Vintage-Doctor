using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace VintageDoctor
{
    /// <summary>
    /// Which mods have a release for the next version of the game (1.23.0), as the Mod DB says it: one question for the list of versions, one or two for all mods together, only when a button is pressed, and the answer is
    /// kept for half a day. What is sent is the ids of the mods and the doctor's name and version. Nothing is judged and nothing downloaded.
    /// </summary>
    public sealed class NextGame
    {
        public const string Db = "https://mods.vintagestory.at", Versions = Db + "/api/gameversions", Ask = Db + "/api/v2/mods/install-information?ids={0}&gv={1}";
        const int KeepHours = 12, AtOnce = 80;

        public sealed class Answer
        {
            public DateTime At;
            public string Mine;
            /// <summary>The next version, and one that is being tried out behind it, if that is a larger step. None: the player has the newest.</summary>
            public List<Round> Rounds = new List<Round>();
        }

        public sealed class Round
        {
            public string Game;
            /// <summary>Mods with a release for it, and that release's version; and the ones without. A mod the Mod DB doesn't know gets the same answer as one without a release.</summary>
            public Dictionary<string, string> Ready = new Dictionary<string, string>();
            public List<string> NotYet = new List<string>();
        }

        readonly string file;
        public Answer Last { get; private set; }
        public bool Asking { get; private set; }
        public string Error { get; private set; }

        public NextGame(string folder)
        {
            file = Path.Combine(folder, "next-game.json");
            try { if (File.Exists(file)) Last = JsonConvert.DeserializeObject<Answer>(File.ReadAllText(file)); } catch { }
            if (Last != null && (Last.Mine != GameVersion.ShortGameVersion || Last.Rounds == null || Last.Rounds.Any(r => r?.Ready == null || r.NotYet == null))) Last = null;
        }

        /// <summary>The answer that is kept still counts for these mods.</summary>
        public bool Fresh(IEnumerable<string> ids) => Last != null && DateTime.Now - Last.At < TimeSpan.FromHours(KeepHours) && Last.Rounds.All(r => ids.All(id => r.Ready.ContainsKey(id) || r.NotYet.Contains(id)));

        /// <summary>1.23.0-pre.5 as numbers that can be compared: a pre-release and a release candidate come before the version itself. Null: not a version.</summary>
        public static long[] Number(string version)
        {
            var m = System.Text.RegularExpressions.Regex.Match(version ?? "", @"^v?(\d+)\.(\d+)\.(\d+)(?:-(dev|pre|rc)\.?(\d+))?$");
            if (!m.Success) return null;
            int kind = m.Groups[4].Value switch { "dev" => 0, "pre" => 1, "rc" => 2, _ => 3 };
            return new[] { long.Parse(m.Groups[1].Value), long.Parse(m.Groups[2].Value), long.Parse(m.Groups[3].Value), kind, m.Groups[5].Success ? long.Parse(m.Groups[5].Value) : 0 };
        }

        static int Compare(long[] a, long[] b) { for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return a[i].CompareTo(b[i]); return 0; }

        /// <summary>The versions to look at: the newest finished one that is newer than the player's, and the newest unfinished one if that is newer still and more than a small step. Empty: there is nothing newer.</summary>
        public static List<string> NextOf(string mine, IEnumerable<string> versions)
        {
            long[] now = Number(mine);
            if (now == null) return new List<string>();
            var newer = versions.Select(v => (v, n: Number(v))).Where(p => p.n != null && Compare(p.n, now) > 0).OrderBy(p => p.n, Comparer<long[]>.Create(Compare)).ToList();
            var done = newer.LastOrDefault(p => p.n[3] == 3);
            var last = newer.LastOrDefault();
            var found = new List<string>();
            if (done.v != null) found.Add(done.v);
            if (last.v != null && last.v != done.v && (done.v == null || !Small(done.v, last.v))) found.Add(last.v);
            return found;
        }

        /// <summary>Two versions that differ in their last number only.</summary>
        public static bool Small(string a, string b) => Number(a) is { } x && Number(b) is { } y && x[0] == y[0] && x[1] == y[1];

        /// <summary>Sorts the Mod DB's answer for some mods: one with a file to download has a release for that version.</summary>
        public static void Sort(JObject said, IEnumerable<string> ids, Round into)
        {
            var data = said?["data"] as JObject ?? throw new FormatException("the answer isn't what it was");
            foreach (string id in ids)
            {
                var one = data.Properties().FirstOrDefault(p => p.Name.Equals(id, StringComparison.OrdinalIgnoreCase))?.Value;
                if (one is JObject mod && !string.IsNullOrEmpty((string)mod["fileUrl"])) into.Ready[id] = (string)mod["recommendedUpgrade"] ?? "";
                else into.NotYet.Add(id);
            }
        }

        /// <summary>Asks, on a thread of its own, and then goes on on the game's.</summary>
        public void Start(ICoreAPI api, List<string> ids, string doctor, Action then)
        {
            if (Asking) return;
            Asking = true;
            Error = null;
            Task.Run(async () =>
            {
                try
                {
                    using var web = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
                    web.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "VintageDoctor/" + doctor);
                    JObject all = JObject.Parse(await web.GetStringAsync(Versions));
                    var a = new Answer { At = DateTime.Now, Mine = GameVersion.ShortGameVersion };
                    foreach (string game in NextOf(a.Mine, (all["gameversions"] as JArray ?? throw new FormatException("the list of versions isn't what it was")).Select(v => (string)v["name"])))
                    {
                        var round = new Round { Game = game };
                        a.Rounds.Add(round);
                        for (int i = 0; i < ids.Count; i += AtOnce)
                        {
                            await Task.Delay(1000);
                            var some = ids.Skip(i).Take(AtOnce).ToList();
                            Sort(JObject.Parse(await web.GetStringAsync(string.Format(Ask, string.Join(",", some.Select(Uri.EscapeDataString)), Uri.EscapeDataString(game)))), some, round);
                        }
                    }
                    Last = a;
                    try { File.WriteAllText(file, JsonConvert.SerializeObject(a, Formatting.Indented)); } catch { }
                }
                catch (Exception e) { Error = e.GetBaseException().Message; }
                finally { Asking = false; }
                api.Event.EnqueueMainThreadTask(then, "vintagedoctor-nextgame");
            });
        }
    }

    public static partial class Checks
    {
        public const string TopicNext = "nextgame", FixAskNext = "doctor:ask-moddb";

        public static void NextGamePage(DoctorContext x)
        {
            x.Section(x.T("sec-nextgame"));
            NextGame n = x.Doctor.Next;
            if (n == null) return;
            NextGameCards(x, n.Last, n.Asking, n.Error, x.Ev.Mods.UserMods.Where(m => m.Id != API.DoctorApi.ModId).ToList());
        }

        public static void NextGameCards(DoctorContext x, NextGame.Answer a, bool asking, string error, List<ModEntry> mods)
        {
            void Button() => x.FixButton(FixAskNext, "", x.T("btn-ask-moddb"));
            if (asking) { x.Info(x.T("next-asking")); return; }
            if (error != null) { x.Info(x.T("next-failed")); x.Detail(Anonymise.Line(error)); }
            if (a == null) { x.Info(x.T("next-what", mods.Count)); x.Explain(x.T("next-sent")); Button(); return; }
            if (a.Rounds.Count == 0) { x.Ok(x.T("next-none", a.Mine, Time(a.At))); x.Explain(x.T("next-sent")); Button(); return; }
            foreach (NextGame.Round r in a.Rounds)
            {
                string Of(IEnumerable<ModEntry> list) => string.Join(", ", list.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).Select(m => m.Name + (r.Ready.TryGetValue(m.Id, out string v) && !string.IsNullOrEmpty(v) && v != m.Version ? " (" + v + ")" : "")));
                var ready = mods.Where(m => r.Ready.ContainsKey(m.Id)).ToList();
                var not = mods.Where(m => !r.Ready.ContainsKey(m.Id)).ToList();
                x.Info(x.T("next-title", r.Game, ready.Count, mods.Count, Time(a.At)));
                if (NextGame.Small(a.Mine, r.Game)) x.Explain(x.T("next-small"));
                if (ready.Count > 0) x.Detail(x.T("next-ready", Of(ready)));
                if (not.Count > 0) x.Detail(x.T("next-notyet", Of(not)));
            }
            x.Explain(x.T("next-title-why", a.Mine));
            x.Explain(x.T("next-sent"));
            Button();
        }

        internal static string AskNextRun(DoctorFixContext x)
        {
            NextGame n = x.Doctor.Next;
            if (n == null) return x.Failed("?");
            if (n.Asking) return x.T("next-asking");
            var ids = x.Doctor.Snapshot().UserMods.Where(m => m.Id != API.DoctorApi.ModId).Select(m => m.Id).ToList();
            if (n.Fresh(ids)) return x.T("next-kept", Time(n.Last.At));
            string asker = x.Player?.PlayerUID;
            n.Start(x.Api, ids, x.Doctor.DoctorVersion, () => x.Doctor.OpenWhereAsked(asker, TopicNext));
            return x.T("next-asking");
        }
    }
}
