using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>
    /// The search for a bad mod in the game (1.23.0): what happens at a start while one is going on, its buttons and its page. The mods that are switched off are the player's own list in single player and the
    /// server's on a dedicated server; which side of the game looks after it goes by that. What is tried and why is <see cref="ModSearch"/>'s.
    /// </summary>
    public partial class VintageDoctorSystem
    {
        /// <summary>Set once an answer was given: the mods for the next try are loaded by the next start only.</summary>
        internal static bool SearchWaitsForStart;

        /// <summary>This side of the game looks after the search: the server on a dedicated one, the player's game in single player.</summary>
        public bool OwnsSearch => api.Side == EnumAppSide.Server ? sapi?.Server.IsDedicated == true : capi?.IsSinglePlayer == true;

        public ModSearch Search() => ModSearch.Load(DataFolder);

        /// <summary>The mods both sides of the game in this program loaded.</summary>
        internal List<ModEntry> LoadedEverywhere()
        {
            List<VintageDoctorSystem> all;
            lock (live) all = live.ToList();
            if (!all.Contains(this)) all.Add(this);
            return all.SelectMany(d => d.Snapshot().UserMods).GroupBy(m => m.Id).Select(g => g.First()).ToList();
        }

        /// <summary>Mods of the search that are loaded now though they should be off, and ones that should be loaded and aren't.</summary>
        internal static (List<string> extra, List<string> lacking) Compare(ModSearch s, IEnumerable<string> loaded)
        {
            var now = new HashSet<string>(loaded, StringComparer.Ordinal);
            return (s.Off.Where(now.Contains).ToList(), s.On.Where(id => !now.Contains(id)).ToList());
        }

        /// <summary>
        /// The server's start, before anything of the world is loaded: a world that is opened without some of its mods loses what those mods' machines and chests hold, so it is copied first, and if it can't
        /// be, the start is called off and all mods are switched on again. Here too it is seen that the last start for a try never got anywhere.
        /// </summary>
        void SearchAtStart(ICoreServerAPI server)
        {
            ModSearch s;
            try { s = ModSearch.Load(DataFolder); } catch { return; }
            if (s == null || !s.Active) return;
            try
            {
                var loaded = server.ModLoader.Mods.Where(m => m?.Info?.ModID != null).Select(m => (id: m.Info.ModID, version: m.Info.Version ?? "")).ToList();
                // A mod that was updated in the middle goes by another name in the game's list now.
                foreach (SearchMod m in s.Mods)
                    foreach (var one in loaded.Where(l => l.id == m.Id)) if (!m.Keys.Contains(one.id + "@" + one.version)) m.Keys.Add(one.id + "@" + one.version);
                var (extra, _) = Compare(s, loaded.Select(l => l.id));
                // Off because of this search, by the list this start went by. (One that isn't there because its file was taken away meanwhile is nothing the search did.)
                List<string> list = ModSwitches.Read(server) ?? new List<string>();
                bool without = s.Mods.Any(m => !loaded.Any(l => l.id == m.Id) && m.Keys.Any(list.Contains));

                if (s.Broken)
                {
                    // How far it came can't be read any more: everything is switched on again, and a world isn't opened without its mods.
                    if (!ModSwitches.Write(server, s.PutBack(list))) return;
                    s.Stop();
                    s.Save(DataFolder);
                    if (without) WorldCopy.CallOff(server, "What the search for a bad mod had written down can't be read any more. All mods are switched on again: start once more.");
                    return;
                }

                if (without)
                {
                    string file = WorldCopy.SaveFile(server);
                    if (!s.Worlds.Any(w => string.Equals(w.File, file, StringComparison.OrdinalIgnoreCase)))
                    {
                        if (WorldCopy.IsNew(server)) s.Worlds.Add(new SearchWorld { File = file });
                        else
                        {
                            server.Logger.Notification("[vintagedoctor] Some mods are switched off for a search: the world is copied before it is opened. A large one takes a while.");
                            string copy = WorldCopy.Make(server, file, "before-mod-search", out string error);
                            if (copy == null)
                            {
                                HoldSearch(server, s, "nocopy: " + error);
                                s.Save(DataFolder);
                                WorldCopy.CallOff(server, "The world can't be copied (" + error + "), and it isn't opened without its mods when there is no copy. All mods are switched on again: start once more.");
                                return;
                            }
                            s.Worlds.Add(new SearchWorld { File = file, Copy = copy });
                            server.Logger.Notification("[vintagedoctor] The copy is in the Backups folder: {0}", copy);
                        }
                    }
                }

                if (s.Held) { s.Save(DataFolder); return; }
                if (extra.Count > 0)
                {
                    // The mods weren't switched as they should have been (the game was killed in between), or somebody switched them on again: this start doesn't count. Which it was can't be known, so
                    // nothing is switched here; the page asks.
                    s.Save(DataFolder);
                    return;
                }
                if (s.Starts > 0 && !s.Reached)
                {
                    // The start before this one, with the same mods, ended before there was a world to ask in. This one has them once more; should it end that way too, everything is on again in the next.
                    HoldSearch(server, s, "nostart");
                }
                s.Starts++;
                s.Save(DataFolder);
            }
            catch (Exception e) { server.Logger.Error("[vintagedoctor] The search for a bad mod couldn't be gone on with: {0}", e); }
        }

        static void HoldSearch(ICoreAPI api, ModSearch s, string why)
        {
            ModSwitches.Write(api, s.PutBack(ModSwitches.Read(api)));
            s.Held = true;
            s.HeldFor = why;
        }

        /// <summary>A world is there and somebody can answer.</summary>
        void SearchInWorld()
        {
            if (!OwnsSearch) return;
            ModSearch s = Search();
            if (s == null) return;
            SearchWaitsForStart = false;
            if (s.Active && !s.Broken)
            {
                var (extra, _) = Compare(s, LoadedEverywhere().Select(m => m.Id));
                if (extra.Count == 0 && s.HeldFor == "nostart") { s.Held = false; s.HeldFor = null; s.Reached = true; GoOn(s); SearchWaitsForStart = false; }   // (it got here after all)
                else if (extra.Count == 0 && !s.Reached) { s.Reached = true; s.Save(DataFolder); }
            }
            if (!s.Active && s.Seen) return;
            if (sapi != null) sapi.Logger.Notification("[vintagedoctor] {0}", s.Active ? "Mods are switched off for the search for a bad mod. /doctor search asks how this try went, and can end it." : "The search for a bad mod is over: /doctor search says what it found.");
            else capi.Event.RegisterCallback(_ => OpenDoctor(Checks.TopicSearch, ""), 2500);
        }

        /// <summary>Writes down where the search stands, then switches the mods. In this order, so that whatever happens in between is seen at the next start.</summary>
        internal bool GoOn(ModSearch s)
        {
            s.Save(DataFolder);
            SearchWaitsForStart = true;
            return ModSwitches.Write(api, s.ForTry(ModSwitches.Read(api)));
        }

        /// <summary>All mods of the search on again, then the search written down as over. In this order: a search that is over must never leave one off.</summary>
        internal bool PutBackAll(ModSearch s)
        {
            List<string> now = ModSwitches.Read(api);
            if (now == null || !ModSwitches.Write(api, s.PutBack(now))) return false;
            SearchWaitsForStart = true;
            s.Save(DataFolder);
            return true;
        }
    }

    public static partial class Checks
    {
        public const string TopicSearch = "search", FixSearch = "doctor:search";

        /// <summary>On the check-up only while mods are off because of a search.</summary>
        public static void SearchCheck(DoctorContext x)
        {
            if (!x.Doctor.OwnsSearch) return;
            ModSearch s = x.Doctor.Search();
            if (s == null || !s.Active) return;
            x.Warn(x.T("search-card", s.Broken || s.Held ? 0 : s.Off.Count));
            x.Advice(x.T("search-card-advice"));
            x.Buttons(DoctorReport.Open(TopicSearch, "", x.T("btn-search")), x.FixToken(FixSearch, "end", x.T("btn-search-end")));
        }

        static string Names(DoctorContext x, ModSearch s, IEnumerable<string> ids) => string.Join(", ", ids.Select(id => s.Get(id)?.Name ?? id));

        public static void SearchPage(DoctorContext x)
        {
            if (!x.Doctor.OwnsSearch)
            {
                // (the other side has it, or nobody can: a player's own mods while they play on somebody's server)
                if (x.Side == EnumAppSide.Client && !x.Doctor.ServerAnswers) { x.Section(x.T("sec-search")); x.Info(x.T("search-notthere")); }
                return;
            }
            x.Section(x.T("sec-search"));
            ModSearch s = x.Doctor.Search();
            SearchCards(x, s, x.Doctor.LoadedEverywhere(), VintageDoctorSystem.SearchWaitsForStart, ModSwitches.Read(x.Api) != null);
            // Its end is told by itself once, after the start that has all mods again.
            if (s != null && !s.Active && !s.Seen && !VintageDoctorSystem.SearchWaitsForStart) try { s.Seen = true; s.Save(x.Doctor.DataFolder); } catch { }
        }

        public static void SearchCards(DoctorContext x, ModSearch s, List<ModEntry> loaded, bool waits, bool canSwitch)
        {
            string Fix(string what, string label) => x.FixToken(FixSearch, what, label);
            if (s == null || !s.Active)
            {
                if (s != null && s.Phase == ModSearch.Over)
                {
                    SearchResult(x, s);
                    if (waits) { x.Line(x.T("search-restart-all")); return; }
                }
                int n = loaded.Count(m => !m.Core && m.Id != API.DoctorApi.ModId);
                if (n < 2) { x.Info(x.T("search-toofew")); return; }
                if (!canSwitch) { x.Info(x.T("search-cannot")); return; }
                x.Info(x.T("search-what", n));
                x.Explain(x.T("search-how", ModSearch.Begin(Enumerable.Range(0, n).Select(i => new SearchMod { Id = i.ToString() }), DateTime.Now).MostLeft));
                x.Explain(x.T("search-worlds"));
                x.Explain(x.T("search-safe"));
                x.Buttons(Fix("begin", x.T("btn-search-begin")));
                return;
            }
            if (s.Broken)
            {
                x.Warn(x.T("search-broken", s.Mods.Count));
                x.Detail(Names(x, s, s.All));
                x.Buttons(Fix("end", x.T("btn-search-end")));
                return;
            }
            string Rest(bool answers) => string.Join(" ", new[]
            {
                answers ? Fix("yes", x.T("btn-search-yes")) : null, answers ? Fix("no", x.T("btn-search-no")) : null, s.Before.Count > 0 ? Fix("back", x.T("btn-search-back")) : null, Fix("end", x.T("btn-search-end"))
            }.Where(b => b != null));
            var (extra, lacking) = VintageDoctorSystem.Compare(s, loaded.Select(m => m.Id));
            if (waits) { x.Info(x.T("search-restart", s.Try, s.Off.Count, s.On.Count)); x.Explain(WhichWorld(x)); x.Buttons(Rest(false)); }
            else if (s.Held && (extra.Count > 0 || s.HeldFor?.StartsWith("nocopy", StringComparison.Ordinal) == true))
            {
                bool copy = s.HeldFor?.StartsWith("nocopy", StringComparison.Ordinal) == true;
                x.Warn(copy ? x.T("search-nocopy") : x.T("search-nostart", s.Try));
                if (copy) x.Detail(s.HeldFor.Substring(7).Trim());
                x.Explain(copy ? x.T("search-nocopy-why") : x.T("search-nostart-why"));
                x.Detail(x.T("search-offthen", Names(x, s, s.Off)));
                x.Buttons(string.Join(" ", new[] { Fix("again", x.T("btn-search-again")), copy ? null : Rest(true), copy ? Rest(false) : null }.Where(b => b != null)));
            }
            else if (extra.Count > 0) { x.Warn(x.T("search-notswitched", Names(x, s, extra))); x.Explain(x.T("search-notswitched-why")); x.Buttons(Fix("again", x.T("btn-search-again")) + " " + Rest(false)); }
            else
            {
                x.Info(x.T("search-ask", s.Try, s.MostLeft - 1));
                x.Detail(s.Phase == ModSearch.AllOff ? x.T("search-alloff") : x.T("search-offnow", s.Off.Count, Names(x, s, s.Off)));
                if (s.Phase != ModSearch.AllOff) x.Detail(x.T("search-onnow", s.On.Count, Names(x, s, s.On)));
                if (lacking.Count > 0) x.Detail(x.T("search-lacking", Names(x, s, lacking)));
                x.Explain(x.T("search-ask-why"));
                x.Buttons(Rest(true));
            }
            SearchWorlds(x, s);
        }

        static string WhichWorld(DoctorContext x) => x.Side == EnumAppSide.Client ? x.T("search-restart-client") : x.T("search-restart-server");

        static void SearchResult(DoctorContext x, ModSearch s)
        {
            switch (s.Result)
            {
                case ModSearch.OneMod: x.Warn(s.First.Count == 1 ? x.T("search-found", Names(x, s, s.First)) : x.T("search-found-some", Names(x, s, s.First))); break;
                case ModSearch.Pair: x.Warn(x.T("search-found-pair", Names(x, s, s.First), Names(x, s, s.Second))); break;
                case ModSearch.More: x.Warn(x.T("search-found-more", Names(x, s, s.First), Names(x, s, s.Second))); break;
                case ModSearch.NotMods: x.Info(x.T("search-notmods")); x.Explain(x.T("search-notmods-why")); break;
                default: x.Info(x.T("search-stopped")); break;
            }
            if (s.First.Count > 0 && s.Result != ModSearch.Stopped)
            {
                x.About(s.First.Concat(s.Second).ToArray());
                List<string> needs = s.With(s.First.Concat(s.Second)).Where(id => !s.First.Contains(id) && !s.Second.Contains(id)).ToList();
                if (needs.Count > 0) x.Detail(x.T("search-found-needs", Names(x, s, needs)));
                x.Advice(x.T("search-found-advice"));
                x.Buttons(s.First.Concat(s.Second).Take(6).Select(id => DoctorReport.Open(TopicMod, id, x.T("btn-modpage", s.Get(id)?.Name ?? id))).ToArray());
            }
            x.Detail(x.T("search-allon", s.Mods.Count));
            if (s.Before.Count > 0) x.Buttons(x.FixToken(FixSearch, "back", x.T("btn-search-back")));
            SearchWorlds(x, s);
        }

        /// <summary>Worlds that were opened without some of their mods, and where each is as it was.</summary>
        static void SearchWorlds(DoctorContext x, ModSearch s)
        {
            var own = s.Worlds.Where(w => w.Copy != null).ToList();
            if (own.Count == 0) return;
            x.Info(x.T("search-worldcopies", own.Count));
            foreach (SearchWorld w in own) x.Detail(x.T("search-worldcopy", System.IO.Path.GetFileName(w.File), w.Copy));
            x.Explain(x.T("search-worldcopies-how"));
        }

        internal static string SearchRun(DoctorFixContext x)
        {
            VintageDoctorSystem d = x.Doctor;
            if (!d.OwnsSearch) return x.Failed(x.T("search-notthere"));
            ModSearch s = d.Search();
            string what = (x.Argument ?? "").Trim().ToLowerInvariant();
            if (what == "begin")
            {
                if (s?.Active == true) return x.Failed(x.T("search-going"));
                // (which mods there are is only known again once they are loaded)
                if (VintageDoctorSystem.SearchWaitsForStart) return x.Failed(x.T("search-restart-all"));
                List<ModEntry> all = d.LoadedEverywhere().Where(m => !m.Core && m.Id != API.DoctorApi.ModId).ToList();
                if (all.Count < 2) return x.Failed(x.T("search-toofew"));
                List<string> off = ModSwitches.Read(x.Api);
                if (off == null) return x.Failed(x.T("search-cannot"));
                var ids = new HashSet<string>(all.Select(m => m.Id), StringComparer.Ordinal);
                s = ModSearch.Begin(all.Select(m => new SearchMod { Id = m.Id, Name = m.Name, Keys = { m.Key }, Needs = m.Deps.Select(n => n.id).Where(ids.Contains).Distinct().ToList() }), DateTime.Now);
                return Went(x, d, s);
            }
            if (s == null || !s.Active && what != "back") return x.Failed(x.T("search-none"));
            switch (what)
            {
                case "yes":
                case "no":
                    if (s.Broken) return x.Failed(x.T("search-none"));
                    if (VintageDoctorSystem.SearchWaitsForStart) return x.Failed(x.T("search-restart", s.Try, s.Off.Count, s.On.Count));
                    // (a try that never got into a world can be answered from one with all mods on; any other only with its own mods loaded)
                    if (!(s.Held && s.HeldFor == "nostart") && VintageDoctorSystem.Compare(s, d.LoadedEverywhere().Select(m => m.Id)).extra.Count > 0) return x.Failed(x.T("search-notcounted"));
                    s.Answer(what == "yes");
                    if (s.Active) return Went(x, d, s);
                    return d.PutBackAll(s) ? x.T("search-over") : x.Failed(x.T("search-cannotback", ModSearch.NoteIn(d.DataFolder)));
                case "again":
                    s.Held = false; s.HeldFor = null; s.Starts = 0; s.Reached = false;
                    return Went(x, d, s);
                case "back":
                    if (s.Broken || !s.Back()) return x.Failed(x.T("search-noback"));
                    return Went(x, d, s);
                case "end":
                    s.Stop();
                    return d.PutBackAll(s) ? x.T("search-ended") : x.Failed(x.T("search-cannotback", ModSearch.NoteIn(d.DataFolder)));
                default: return x.Failed(x.T("search-none"));
            }
        }

        static string Went(DoctorFixContext x, VintageDoctorSystem d, ModSearch s)
        {
            try
            {
                if (d.GoOn(s)) return x.T("search-went", s.Try, s.Off.Count, s.On.Count);
                // Not switched: nothing may stay half done.
                s.Stop();
                d.PutBackAll(s);
                return x.Failed(x.T("search-cannot"));
            }
            catch (Exception e)
            {
                try { ModSwitches.Write(x.Api, s.PutBack(ModSwitches.Read(x.Api))); } catch { }
                return x.Failed(x.T("search-cannotwrite", e.Message));
            }
        }
    }
}
