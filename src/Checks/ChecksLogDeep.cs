using System;
using System.Collections.Generic;
using System.Linq;
using VintageDoctor.API;

namespace VintageDoctor
{
    public static partial class Checks
    {
        // ---------------------------------------------------------------- the log deep scan

        public const string TopicDeepScan = "deepscan";

        /// <summary>
        /// The log deep scan: ordinary lines of the log that sound like trouble though they weren't written as errors
        /// or warnings, by the mod that wrote them (<see cref="LogDeepScan"/>). On the check-up only what a mod can be
        /// named for or the doctor can explain; everything on its own page.
        /// </summary>
        public static void DeepScan(DoctorContext x, bool full, string onlyMod = null)
        {
            LogScan log = x.Ev.Log;
            if (full) x.Section(onlyMod == null ? x.T("sec-deepscan") : x.T("sec-deepscan-mod", x.ModName(onlyMod)));
            if (log == null || !log.Found) { if (full) x.Info(x.T("log-nofile", System.IO.Path.GetFileName(log?.File ?? "?"))); return; }
            if (full) x.Line(x.T("deepscan-help", log.OrdinaryLines), DoctorLineStyle.Note);

            List<QuietLine> lines = log.Quiet.Where(q => onlyMod == null || string.Equals(q.Mod, onlyMod, StringComparison.OrdinalIgnoreCase)).ToList();
            if (lines.Count == 0)
            {
                if (full || (x.ListAll && onlyMod == null)) x.Ok(onlyMod == null ? x.T("deepscan-clean") : x.T("deepscan-clean-mod", x.ModName(onlyMod)));
                return;
            }

            // Lines the doctor, a mod or the owner can explain get a card each, as errors do.
            foreach (var g in lines.Where(q => q.Known != null).GroupBy(q => q.Known.Id ?? q.Known.Match))
            {
                KnownProblem k = g.First().Known;
                if (!full && k.Level <= DoctorLevel.Info && onlyMod == null) continue; // the harmless ones stay on the scan's own page
                KnownCard(x, k, g.Select(q => new LogIssue { Level = q.Level, Message = q.Text, Count = q.Count, Mod = q.Mod, FirstTime = q.FirstTime, LastTime = q.LastTime }).ToList());
                var about = g.Select(q => q.Mod).Where(m => m != null).Distinct().ToList();
                x.About(about.Count > 0 ? about.ToArray() : new[] { DoctorReport.GameSection });
            }

            int shown = full ? 30 : 3;
            foreach (var g in lines.Where(q => q.Known == null).GroupBy(q => q.Mod ?? "").OrderBy(g => g.Key.Length == 0).ThenByDescending(g => g.Sum(q => q.Count)))
            {
                bool named = g.Key.Length > 0;
                if (!full && !named) continue;   // what nobody signs is mostly the game talking: on the scan's own page only
                int kinds = g.Count(), count = g.Sum(q => q.Count);
                x.Info(onlyMod != null ? x.T("deepscan-own", kinds, count) : named ? x.T("deepscan-mod", x.ModName(g.Key), kinds, count) : x.T("deepscan-nomod", kinds, count));
                x.About(named ? g.Key : DoctorReport.GameSection);
                foreach (QuietLine q in g.OrderByDescending(q => q.Count).Take(shown))
                    x.Detail((q.Count > 1 ? "×" + q.Count + " " : "") + LogScan.Shorten(Anonymise.Line(q.Text), full ? 320 : 200));
                if (kinds > shown) x.Detail(x.T("more-lines", kinds - shown));
                x.Explain(named ? x.T("deepscan-why") : x.T("deepscan-nomod-why"));
                if (!full) x.LinkButton(TopicDeepScan, named ? g.Key : "", named ? x.T("btn-deepscan-mod", x.ModName(g.Key)) : x.T("btn-deepscan"));
                else if (named && onlyMod == null) ModButtons(x, g.Key, false);
            }
        }
    }
}
