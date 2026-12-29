using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;

namespace VintageDoctor
{
    public static partial class Checks
    {
        // ---------------------------------------------------------------- sounds

        public const string TopicSounds = "sounds";

        static readonly object soundGate = new object();
        static SoundScan soundScan;
        static string soundScanFor;

        /// <summary>The mods' sounds, looked through once and remembered for as long as the same things are loaded.</summary>
        public static SoundScan SoundsNow(DoctorContext x)
        {
            var world = x.Api?.World;
            if (world?.Blocks == null) return null;
            string key = world.Blocks.Count + "|" + world.Items.Count + "|" + world.EntityTypes.Count + "|" + (x.Ev?.Mods?.Mods.Count ?? 0) + "|" + (x.Ev?.Folder != null);
            lock (soundGate)
            {
                if (soundScan == null || soundScanFor != key)
                {
                    soundScan = SoundScan.Read(SoundSource.Of(x.Api, LoadedFiles(x), x.Ev?.Mods));
                    soundScanFor = key;
                }
                return soundScan;
            }
        }

        static SoundScan taskScan;
        static string taskScanFor;

        /// <summary>
        /// (1.19.1) The sounds creatures make at their tasks, which a player's game isn't told of: the server looks at
        /// those also when the player's game does the rest. Only names that lead to no file; the files themselves are
        /// the other side's to judge.
        /// </summary>
        public static SoundScan TaskSoundsNow(DoctorContext x)
        {
            var world = x.Api?.World;
            if (world?.EntityTypes == null) return null;
            string key = world.EntityTypes.Count + "|" + (x.Ev?.Mods?.Mods.Count ?? 0) + "|" + (x.Ev?.Folder != null);
            lock (soundGate)
            {
                if (taskScan == null || taskScanFor != key)
                {
                    SoundScan scan = SoundScan.Read(SoundSource.Of(x.Api, LoadedFiles(x), x.Ev?.Mods, true));
                    scan.Unplayables.Clear();
                    scan.Stereos.Clear();
                    scan.Longs.Clear();
                    taskScan = scan;
                    taskScanFor = key;
                }
                return taskScan;
            }
        }

        public static void ForgetSounds()
        {
            lock (soundGate) { soundScan = null; soundScanFor = null; taskScan = null; taskScanFor = null; }
        }

        /// <summary>
        /// Which side looks at the sounds. The player's game when it has the doctor: it has the game's own sound files,
        /// which a server may not, and the same mods. The server for its console and for players whose game hasn't the doctor.
        /// </summary>
        public static bool SoundsHere(DoctorContext x) => x.Side == EnumAppSide.Client || !(x.SameProcess || (x.Doctor?.HasDoctor(x.Player) ?? false));

        /// <summary>
        /// Sounds: names that lead to no file, files the game can't play, stereo files used for things with a place in
        /// the world (<see cref="SoundScan"/>). By mod on the check-up and on a mod's own page; all of it on its own page.
        /// </summary>
        public static void Sounds(DoctorContext x, bool full, string onlyMod = null)
        {
            if (SoundsHere(x)) { SoundCards(x, full, onlyMod, SoundsNow(x)); return; }
            // The player's game looks at the rest. Nothing is said here when these are all there: that side says it.
            SoundScan tasks = TaskSoundsNow(x);
            if (tasks != null && tasks.Missings.Any(m => onlyMod == null || string.Equals(m.Mod, onlyMod, StringComparison.OrdinalIgnoreCase))) SoundCards(x, full, onlyMod, tasks, true);
        }

        internal static void SoundCards(DoctorContext x, bool full, string onlyMod, SoundScan scan, bool onlyTasks = false)
        {
            if (full) x.Section(onlyMod == null ? x.T("sec-sounds") : x.T("sec-sounds-mod", x.ModName(onlyMod)));
            if (scan == null) return;
            if (full && !onlyTasks)
            {
                x.Line(x.T("sounds-help", scan.Named, scan.Looked), DoctorLineStyle.Note);
                if (!scan.GameSoundsHere) x.Line(x.T("sounds-nogame"), DoctorLineStyle.Note);
            }
            bool Mine(string mod) => onlyMod == null || string.Equals(mod, onlyMod, StringComparison.OrdinalIgnoreCase);
            int shown = full ? 30 : 3, things = full ? SoundSource.MostThings : 2;
            bool any = false;
            void Tail(string mod)
            {
                if (!full) x.LinkButton(TopicSounds, mod, x.T("btn-sounds-mod", x.ModName(mod)));
                else if (onlyMod == null) ModButtons(x, mod, false);
            }
            string By(string kind, List<string> list, int uses)
            {
                string names = string.Join(", ", list.Take(things));
                int more = uses - Math.Min(list.Count, things);
                string by = kind == "creature" ? x.T("sounds-by-creature", names) : kind == "item" ? x.T("sounds-by-item", names) : x.T("sounds-by-block", names);
                return more > 0 ? x.T("sounds-and-more", by, more) : by;
            }

            // ---- names that lead to no file
            foreach (var g in scan.Missings.Where(m => Mine(m.Mod)).GroupBy(m => m.Mod, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal))
            {
                any = true;
                x.Warn(onlyMod != null ? x.T("sounds-missing-own", g.Count()) : x.T("sounds-missing", x.ModName(g.Key), g.Count()));
                x.About(g.Key);
                foreach (SoundScan.Missing m in g.Take(shown))
                {
                    x.Detail(x.T("sounds-missing-line", m.Sound, By(m.Kind, m.Things, m.Uses)));
                    string hint = m.Why == "nobegin" ? x.T("sounds-why-nobegin")
                        : m.Why == "set" ? x.T("sounds-why-set", m.Hint)
                        : m.HintKind == "kind" ? x.T("sounds-hint-kind", m.Hint)
                        : m.HintKind == "game" ? x.T("sounds-hint-game", m.Hint)
                        : m.HintKind == "nomod" ? x.T("sounds-hint-nomod", m.Hint) : null;
                    if (hint != null) x.Detail(hint, 2);
                }
                if (g.Count() > shown) x.Detail(x.T("more-lines", g.Count() - shown));
                x.Explain(x.T("sounds-missing-why"));
                x.Advice(x.T("sounds-missing-advice"));
                Tail(g.Key);
            }

            // ---- files the game can't play
            foreach (var g in scan.Unplayables.Where(u => Mine(u.Mod)).GroupBy(u => u.Mod, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal))
            {
                any = true;
                x.Warn(onlyMod != null ? x.T("sounds-unplayable-own", g.Count()) : x.T("sounds-unplayable", x.ModName(g.Key), g.Count()));
                x.About(g.Key);
                foreach (SoundScan.Unplayable u in g.Take(shown))
                {
                    string file = u.Domain + ":" + u.Path;
                    x.Detail(!u.NamedOgg ? x.T("sounds-kind-ending", file)
                        : u.Kind == SoundHeader.Opus ? x.T("sounds-kind-opus", file)
                        : u.Kind == SoundHeader.Flac || u.Kind == SoundHeader.Speex || u.Kind == SoundHeader.OtherOgg ? x.T("sounds-kind-ogg", file)
                        : u.Kind == SoundHeader.Empty ? x.T("sounds-kind-empty", file)
                        : u.Kind == SoundHeader.Unknown ? x.T("sounds-kind-unknown", file)
                        : x.T("sounds-kind-renamed", file, u.Kind.ToUpperInvariant()));
                }
                if (g.Count() > shown) x.Detail(x.T("more-lines", g.Count() - shown));
                x.Explain(x.T("sounds-unplayable-why"));
                x.Advice(x.T("sounds-unplayable-advice"));
                Tail(g.Key);
            }

            // ---- stereo files for things with a place in the world
            foreach (var g in scan.Stereos.Where(s => Mine(s.Mod)).GroupBy(s => s.Mod, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal))
            {
                any = true;
                x.Info(onlyMod != null ? x.T("sounds-stereo-own", g.Count()) : x.T("sounds-stereo", x.ModName(g.Key), g.Count()));
                x.About(g.Key);
                foreach (SoundScan.Stereo s in g.Take(shown))
                    x.Detail(x.T("sounds-missing-line", s.Domain + ":" + s.Path, By(s.Kind, s.Things, s.Uses)));
                if (g.Count() > shown) x.Detail(x.T("more-lines", g.Count() - shown));
                x.Explain(x.T("sounds-stereo-why"));
                x.Advice(x.T("sounds-stereo-advice"));
                Tail(g.Key);
            }

            // ---- long sounds: worth knowing, and only where someone asked about sounds or about that mod
            if (full || onlyMod != null)
                foreach (var g in scan.Longs.Where(l => Mine(l.Mod)).GroupBy(l => l.Mod, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Sum(l => l.Bytes)))
                {
                    any = true;
                    string mb = (g.Sum(l => l.Bytes) / 1048576.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
                    x.Info(onlyMod != null ? x.T("sounds-long-own", g.Count(), mb) : x.T("sounds-long", x.ModName(g.Key), g.Count(), mb));
                    x.About(g.Key);
                    foreach (SoundScan.Long l in g.OrderByDescending(l => l.Bytes).Take(full ? 10 : 3))
                        x.Detail(l.Domain + ":" + l.Path + "  " + (l.Bytes / 1048576.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " MB");
                    x.Explain(x.T("sounds-long-why"));
                }

            if (!any && (full || (x.ListAll && onlyMod == null)))
                x.Ok(onlyMod != null ? x.T("sounds-ok-mod", x.ModName(onlyMod)) : x.T("sounds-ok", scan.Judged, scan.Looked));
        }
    }
}
