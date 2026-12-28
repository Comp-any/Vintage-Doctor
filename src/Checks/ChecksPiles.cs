using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>What piles up while the game runs, and what mods keep in the save besides the world's own data (1.18.0).</summary>
    public static partial class Checks
    {
        public const string TopicPiles = "piles";

        /// <summary>The game skips new sounds at 250 playing at once.</summary>
        const int MostSounds = 250;

        public static void Piles(DoctorContext x, bool full)
        {
            if (full) x.Section(x.T("sec-piles"));
            PileWatch w = x.Doctor.Piles;
            int before = x.R.Lines.Count;
            if (w != null)
            {
                if (w.Error != null) x.Info(x.T("piles-error", w.Error));
                LeftBehind(x, w);
                Growing(x, w);
                if (x.Side == EnumAppSide.Client) SoundsPlaying(x, w, full);
            }
            if (x.Side == EnumAppSide.Client)
            {
                LostModels(x, full);
                OldWorldsKept(x);
            }
            // In single player both sides run in one program and share the patches: said once.
            if (!(x.Side == EnumAppSide.Server && x.SameProcess)) PatchedTwice(x, RepeatedPatch.Find(x.Ev.Mods));
            if (x.Side == EnumAppSide.Server && x.Api is ICoreServerAPI sapi) KeptWithPlayersAndLand(x, SavedExtras.Read(sapi), full);
            bool found = x.R.Lines.Skip(before).Any(l => l.Style == DoctorLineStyle.Check && l.Indent == 0 && (l.Text.StartsWith(DoctorReport.WarnMark) || l.Text.StartsWith(DoctorReport.ProblemMark)));
            if (!found) x.Ok(x.T("piles-ok"));
            if (full && w != null) x.Aside(x.T("piles-looks", w.Looks, N(w.LastLookMs, "0.0")));
            if (!full && found) x.LinkButton(TopicPiles, "", x.T("btn-piles"));
        }

        static string KindOfLeft(DoctorContext x, string kind) => kind == "tick" ? x.T("left-tick") : kind == "poi" ? x.T("left-poi") : x.T("left-handler");

        /// <summary>One card per mod: the classes whose blocks or creatures are gone and what each left running.</summary>
        public static void LeftBehind(DoctorContext x, PileWatch w)
        {
            foreach (var g in w.LeftBehind.GroupBy(l => l.Mod))
            {
                int n = g.Sum(l => l.Count);
                string title = g.Key == null ? x.T("left-title-game", n) : x.T("left-title", x.ModName(g.Key), n);
                // The game's own are nothing a player or a mod's author can do much about.
                if (g.Key == null) x.Info(title); else x.Warn(title);
                x.About(g.Key ?? DoctorReport.GameSection);
                foreach (PileWatch.Left l in g.OrderByDescending(l => l.Count).Take(8))
                    x.Detail(l.Count + "×  " + l.Type + ": " + KindOfLeft(x, l.Kind) + (l.Places.Count > 0 ? "  (" + string.Join("; ", l.Places) + ")" : ""));
                x.Explain(x.T("left-why"));
                if (g.Key != null) x.Advice(x.T("left-advice"));
            }
        }

        static string KindOfSeries(DoctorContext x, PileWatch.Series s)
        {
            switch (s.Kind)
            {
                case "handlers": return x.T("grow-handlers");
                case "renderers": return x.T("grow-renderers");
                case "lights": return x.T("grow-lights");
                case "particles": return x.T("grow-particles");
                default: return x.T("grow-cache", s.Name);
            }
        }

        public static void Growing(DoctorContext x, PileWatch w)
        {
            foreach (var g in w.Growers().GroupBy(s => s.Mod))
            {
                // A cache fills up as more of the world is seen, which is its job: only a note.
                bool cachesOnly = g.All(s => s.Kind == "cache");
                string title = g.Key == null ? x.T("grow-title-unknown") : x.T("grow-title", x.ModName(g.Key));
                if (cachesOnly) x.Info(title); else x.Warn(title);
                x.About(g.Key ?? DoctorReport.GameSection);
                foreach (PileWatch.Series s in g.Take(6))
                {
                    var last = s.Samples[s.Samples.Count - 1];
                    x.Detail(x.T("grow-line", KindOfSeries(x, s), s.Samples[0].count, last.count, N(last.minute - s.Samples[0].minute, "0")));
                }
                if (cachesOnly) x.Explain(x.T("grow-cache-why"));
                else { x.Explain(x.T("grow-why")); x.Advice(x.T("grow-advice")); }
            }
        }

        public static void SoundsPlaying(DoctorContext x, PileWatch w, bool full)
        {
            int stuck = w.Sounds.Sum(s => s.Stopped);
            bool nearly = w.SoundsPlaying >= MostSounds * 7 / 10;
            if (nearly || stuck >= 40)
            {
                x.Warn(nearly ? x.T("sounds-many", w.SoundsPlaying, MostSounds) : x.T("sounds-stuck", stuck));
                foreach (PileWatch.SoundCount s in (nearly ? w.Sounds : w.Sounds.OrderByDescending(s => s.Stopped).ToList()).Take(6))
                    x.Detail(s.Count + "×  " + s.Name + (s.Mod != null ? " [" + x.ModName(s.Mod) + "]" : "") + (s.Stopped > 0 ? ", " + x.T("sounds-finished", s.Stopped) : ""));
                x.About(w.Sounds.Take(3).Select(s => s.Mod).Where(m => m != null).DefaultIfEmpty(DoctorReport.GameSection).ToArray());
                x.Explain(x.T("sounds-many-why", MostSounds));
                x.Advice(x.T("sounds-many-advice"));
            }
            else if (full) x.Ok(x.T("sounds-playing", w.SoundsPlaying, MostSounds));
        }

        /// <summary>Models, textures and sounds that were dropped without being given back, from the game's own lines about them.</summary>
        public static void LostModels(DoctorContext x, bool full)
        {
            LeakLines lines = x.Ev.Leaks;
            LeakTrace trace = x.Doctor.LeakTrace;
            if (lines == null) return;
            if (trace.Running) x.Info(x.T("lost-tracing", trace.SecondsLeft));
            foreach (var g in lines.Groups.Where(g => g.Mod != null).GroupBy(g => g.Mod))
            {
                int n = g.Sum(q => q.Count);
                if (n >= 20) x.Warn(x.T("lost-mod", x.ModName(g.Key), n)); else x.Info(x.T("lost-mod", x.ModName(g.Key), n));
                x.About(g.Key);
                foreach (LeakLines.Group q in g.Take(8)) x.Detail(q.Count + "×  " + (q.Kind == "model" ? x.T("lost-model") : q.Kind == "texture" ? x.T("lost-texture") : x.T("lost-sound")) + ": " + q.Where);
                x.Explain(x.T("lost-why"));
                x.Advice(x.T("lost-advice"));
            }
            int unknown = lines.Models + lines.Textures;
            if (trace.Running || unknown < (full ? 1 : 100)) return;
            x.Info(x.T("lost-unknown", lines.Models, lines.Textures));
            x.About(DoctorReport.GameSection);
            x.Explain(x.T("lost-unknown-why"));
            x.FixButton("doctor:leaktrace", "120", x.T("btn-leaktrace", 120));
        }

        /// <summary>Worlds left earlier that are still in memory because a mod holds on to them.</summary>
        static void OldWorldsKept(DoctorContext x)
        {
            var alive = OldWorlds.Alive();
            if (alive.Count == 0) return;
            var code = x.Ev.Mods.UserMods.SelectMany(m => m.Assemblies.Select(a => (m.Id, a)));
            OldWorldCards(x, alive.Count, OldWorlds.Holders(alive.Select(a => a.world).ToList(), code));
        }

        public static void OldWorldCards(DoctorContext x, int worlds, List<(string mod, string field)> holders)
        {
            foreach (var g in holders.GroupBy(h => h.mod))
            {
                x.Warn(x.T("oldworld-mod", x.ModName(g.Key), worlds));
                x.About(g.Key);
                foreach (var h in g.Take(8)) x.Detail(h.field);
                x.Explain(x.T("oldworld-why"));
                x.Advice(x.T("oldworld-advice"));
            }
            if (holders.Count > 0) return;
            x.Info(x.T("oldworld-unknown", worlds));
            x.About(DoctorReport.GameSection);
            x.Explain(x.T("oldworld-why"));
        }

        public static void PatchedTwice(DoctorContext x, List<RepeatedPatch> repeated)
        {
            foreach (var g in repeated.GroupBy(r => r.Mod))
            {
                string title = x.T("twice-title", g.Key == null ? "?" : x.ModName(g.Key), g.Count());
                // Twice can be harmless (both halves of a single-player game did it); more means one more with each world.
                if (g.Max(r => r.Times) > 2) x.Warn(title); else x.Info(title);
                x.About(g.Key ?? DoctorReport.GameSection);
                foreach (RepeatedPatch r in g.OrderByDescending(r => r.Times).Take(8)) x.Detail(r.Times + "×  " + r.Place + ": " + r.Method);
                x.Explain(x.T("twice-why"));
                x.Advice(x.T("twice-advice"));
            }
        }

        public static void KeptWithPlayersAndLand(DoctorContext x, SavedExtras s, bool full)
        {
            if (s.Error != null) x.Info(x.T("extras-error", s.Error));
            bool Big(SavedExtras.Entry e) => e.Largest >= (e.Kind == "player" ? SavedExtras.BigForPlayer : SavedExtras.BigForLand);
            foreach (SavedExtras.Entry e in s.Entries.Where(Big).Take(6))
            {
                string who = e.Mod == null ? x.T("extras-unknown") : x.ModName(e.Mod);
                x.Warn(e.Kind == "player" ? x.T("extras-player", who, Size(e.Largest), e.LargestAt) : x.T("extras-land", who, Size(e.Largest), e.LargestAt));
                x.About(e.Mod ?? DoctorReport.GameSection);
                x.Detail(x.T("extras-line", e.Name, e.Owners, Size(e.Bytes)));
                x.Explain(e.Kind == "player" ? x.T("extras-player-why") : x.T("extras-land-why"));
                x.Advice(x.T("extras-advice"));
            }
            if (full && s.Entries.Count > 0)
            {
                x.Info(x.T("extras-title", s.Entries.Count(e => e.Kind == "player"), s.Entries.Count(e => e.Kind == "land")));
                x.About(DoctorReport.GameSection);
                foreach (SavedExtras.Entry e in s.Entries.Take(12))
                    x.Detail((e.Kind == "player" ? x.T("extras-with-player") : x.T("extras-with-land")) + ": " + x.T("extras-line", e.Name, e.Owners, Size(e.Bytes)));
            }
            // The spawn's own pieces are a handful.
            if (s.KeptLoaded >= 64 || (full && s.KeptLoaded > 0))
            {
                x.Info(x.T("keptland", s.KeptLoaded));
                x.About(DoctorReport.GameSection);
                if (s.KeptLoaded >= 64) x.Explain(x.T("keptland-why"));
            }
        }
    }
}
