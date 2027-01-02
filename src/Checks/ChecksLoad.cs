using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace VintageDoctor
{
    /// <summary>What took the time when the world was loaded (1.26.0): by step, and by mod where that can be measured or worked out.</summary>
    public static partial class Checks
    {
        public const string TopicLoad = "load";
        /// <summary>Less than this isn't worth a bar of its own.</summary>
        const double LoadLeast = 0.5;

        public static void LoadPage(DoctorContext x)
        {
            LoadTimes t = x.Doctor.Loads;
            LoadCards(x, t?.Last, t?.All ?? new List<LoadRecord>(), t?.Fresh == true, LoadClocks.On, t?.Trouble);
        }

        public static void LoadCards(DoctorContext x, LoadRecord r, List<LoadRecord> all, bool fresh, bool measuring, string trouble)
        {
            x.Section(x.T("sec-load"));
            if (trouble != null) x.Warn(x.T("load-trouble", trouble));
            if (!fresh && measuring) x.Line(x.T("load-wait"), DoctorLineStyle.Note);
            if (r == null) { if (!measuring) x.Line(x.T("load-none"), DoctorLineStyle.Note); return; }
            if (!fresh && !measuring) x.Line(x.T("load-old", r.When), DoctorLineStyle.Note);

            bool dedicated = r.Steps.Count == 0 && r.ServerSteps.Count > 0;
            List<LoadRecord.Step> main = dedicated ? r.ServerSteps : r.Steps;
            string StepName(LoadRecord.Step s) => LoadStep(x, s.Key, r.Single);
            if (main.Count == 0) x.Line(x.T("load-nosteps"), DoctorLineStyle.Note);
            else
            {
                string longest = StepName(main.OrderByDescending(s => s.Seconds).First());
                x.Line(dedicated ? x.T("load-total-server", N(r.Seconds, "0"), longest) : x.T("load-total", N(r.Seconds, "0"), longest));
                LoadBars(x, main.Select(s => (StepName(s), s.Seconds)), false, 20);
            }

            x.Section(x.T("sec-load-own"));
            bool two = r.Owns.Any(o => o.Server) && r.Owns.Any(o => !o.Server);
            string Mod(string id) => ModSnapshot.IsGameMod(id) ? x.T("load-thegame") : x.ModName(id);
            var owns = r.Owns.GroupBy(o => Mod(o.Mod) + "|" + o.Server).Select(g => (!two ? Mod(g.First().Mod) : g.First().Server ? x.T("load-own-server", Mod(g.First().Mod)) : x.T("load-own-client", Mod(g.First().Mod)), g.Sum(o => o.Seconds), game: ModSnapshot.IsGameMod(g.First().Mod))).ToList();
            // (the game's own systems do the steps above: here it is about the mods)
            var mods = owns.Where(o => !o.game).Select(o => (o.Item1, o.Item2)).ToList();
            if (mods.All(m => m.Item2 < LoadLeast)) x.Line(x.T("load-own-none"), DoctorLineStyle.Note);
            else LoadBars(x, mods, false, 12);

            if (r.Contents.Count > 0)
            {
                x.Section(x.T("sec-load-content"));
                LoadBars(x, r.Contents.GroupBy(c => Mod(c.Mod)).Select(g => (g.Key, g.Sum(c => c.Seconds))), true, 12);
            }
            if (!dedicated && r.ServerSteps.Count > 0)
            {
                x.Section(x.T("sec-load-server"));
                x.Line(x.T("load-server-note"), DoctorLineStyle.Note);
                LoadBars(x, r.ServerSteps.Select(s => (StepName(s), s.Seconds)), false, 20);
            }
            var before = all.Where(o => o.Seconds > 0).Reverse().Take(6).ToList();
            if (before.Count > 1)
            {
                x.Section(x.T("sec-load-before"));
                double most = before.Max(o => o.Seconds);
                foreach (LoadRecord o in before) x.Line(DoctorReport.Bar(x.T("load-before-line", o.When, o.Mods), o.Seconds, most));
            }

            x.Section(x.T("load-cannot"));
            x.Info(x.T("load-cannot-shared"));
            foreach (string key in new[] { "background", "game", "early", "estimate" }) x.Detail(CannotTell(x, key));
            if (r.Missing.Count > 0) x.Detail(x.T("load-cannot-missing", string.Join(", ", r.Missing)));
            var parts = r.Owns.Where(o => !ModSnapshot.IsGameMod(o.Mod) && o.PartSeconds >= 0.1).Take(12).ToList();
            if (parts.Count > 0)
            {
                x.Info(x.T("load-parts"));
                x.About(DoctorReport.GameSection);
                foreach (LoadRecord.Own o in parts) x.Detail(x.T("load-part-line", N(o.PartSeconds, "0.0"), Mod(o.Mod), o.Part));
            }
        }

        static string LoadStep(DoctorContext x, string key, bool single)
        {
            switch (key)
            {
                case "server": return single ? x.T("load-step-server") : x.T("load-step-server-multi");
                case "files": return x.T("load-step-files");
                case "models": return x.T("load-step-models");
                case "textures": return x.T("load-step-textures");
                case "draw": return x.T("load-step-draw");
                case "wait": return x.T("load-step-wait");
                case "ready": return x.T("load-step-ready");
                case "last": return x.T("load-step-last");
                case "s-files": return x.T("load-step-s-files");
                case "s-read": return x.T("load-step-s-read");
                case "s-recipes": return x.T("load-step-s-recipes");
                case "s-start": return x.T("load-step-s-start");
                case "s-open": return x.T("load-step-s-open");
                default: return key;
            }
        }

        static string CannotTell(DoctorContext x, string key)
        {
            switch (key)
            {
                case "background": return x.T("load-cannot-background");
                case "game": return x.T("load-cannot-game");
                case "early": return x.T("load-cannot-early");
                default: return x.T("load-cannot-estimate");
            }
        }

        /// <summary>A bar for each, the longest first; the small ones in one line.</summary>
        static void LoadBars(DoctorContext x, IEnumerable<(string name, double seconds)> what, bool about, int most)
        {
            var all = what.OrderByDescending(w => w.seconds).ToList();
            var shown = all.Where(w => w.seconds >= LoadLeast).Take(most).ToList();
            foreach (var (name, seconds) in shown) x.Line(DoctorReport.Bar(name, seconds, shown[0].seconds, about));
            var rest = all.Skip(shown.Count).Where(w => w.seconds >= 0.05).ToList();
            if (rest.Count > 0) x.Line(x.T("load-small", rest.Count, N(rest.Sum(w => w.seconds), "0.0")), DoctorLineStyle.Note);
        }
    }

    public partial class VintageDoctorSystem
    {
        /// <summary>How long the last starts took (1.26.0). In single player the player's half has them, the server's part too.</summary>
        public LoadTimes Loads { get; private set; }
        /// <summary>The steps of the server in this program, for the player's half.</summary>
        static volatile List<LoadRecord.Step> serverSteps;
        bool loadNoted;

        static bool OwnProgram(ICoreAPI api) => !(api is ICoreClientAPI c) || !c.IsSinglePlayer;

        void BeginLoad()
        {
            try
            {
                // In single player the server starts first, and the player's game joins in.
                if (OwnProgram(api)) { LoadClocks.Begin(); serverSteps = null; }
                LoadClocks.Install(api);
                if (LoadClocks.Missing().Count > 0) api.Logger.Notification("[vintagedoctor] The start can't be timed everywhere in this version of the game: {0}", string.Join(", ", LoadClocks.Missing()));
            }
            catch (Exception e) { api.Logger.Warning("[vintagedoctor] The start can't be timed: {0}", e.Message); }
        }

        void OpenLoads() => Loads = new LoadTimes(System.IO.Path.Combine(DataFolder, "load-times-" + (api.Side == EnumAppSide.Server ? "server" : "client") + ".json"));

        /// <summary>The server's first tick: it is open.</summary>
        void ServerLoaded()
        {
            if (loadNoted) return;
            loadNoted = true;
            DateTime now = DateTime.Now;
            bool alone = IsDedicated;
            ModSnapshot snap = Snapshot();
            System.Threading.Tasks.Task.Run(() =>
            {
                List<LoadRecord.Step> steps = null;
                try { steps = LoadTimes.Read(LoadTimes.Lines(LoadTimes.LogFile(EnumAppSide.Server)), LoadTimes.ServerStart, LoadTimes.ServerLines, LoadTimes.ServerLast, now); }
                catch (Exception e) { api.Logger.Warning("[vintagedoctor] Could not read how long the start took: {0}", e.Message); }
                if (alone) NoteLoad(snap, null, steps, now); else serverSteps = steps;
            });
        }

        /// <summary>The player is in the world.</summary>
        void ClientLoaded()
        {
            if (loadNoted) return;
            loadNoted = true;
            DateTime now = DateTime.Now;
            ModSnapshot snap = Snapshot();
            // A little later: other mods' listeners come after this one, and the game writes its last line behind them all.
            capi.Event.RegisterCallback(_ => System.Threading.Tasks.Task.Run(() =>
            {
                List<LoadRecord.Step> steps = null;
                try { steps = LoadTimes.Read(LoadTimes.Lines(LoadTimes.LogFile(EnumAppSide.Client)), LoadTimes.ClientStart, LoadTimes.ClientLines); }
                catch (Exception e) { api.Logger.Warning("[vintagedoctor] Could not read how long loading took: {0}", e.Message); }
                NoteLoad(snap, steps, capi.IsSinglePlayer ? serverSteps : null, now);
            }), 4000);
        }

        void NoteLoad(ModSnapshot snap, List<LoadRecord.Step> steps, List<LoadRecord.Step> server, DateTime now)
        {
            try
            {
                LoadClocks.Remove();
                LoadRecord r = LoadTimes.Make(steps, server, LoadClocks.Sums(), s => ModOfSum(snap, s));
                r.When = now.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
                r.Game = RunningGame.Short;
                r.Mods = snap.UserMods.Count();
                r.Single = capi?.IsSinglePlayer == true;
                r.Missing = LoadClocks.Missing();
                Loads.Add(r);
            }
            catch (Exception e) { api.Logger.Warning("[vintagedoctor] Could not note how long the start took: {0}", e.Message); }
        }

        /// <summary>Whose a measured thing is: the mod itself, the one its code is in, or the one its things are named after. What belongs to none is the game's.</summary>
        internal static string ModOfSum(ModSnapshot snap, LoadClocks.Sum s)
        {
            string id = s.Mod ?? (s.Code != null ? snap.ModOfAssembly(s.Code) : null) ?? (s.Domain == null ? null : snap.Get(s.Domain)?.Id ?? snap.ByLooseName(s.Domain));
            return id == null || ModSnapshot.IsGameMod(id) ? "game" : id;
        }
    }
}
