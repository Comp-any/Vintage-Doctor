using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace VintageDoctor
{
    /// <summary>The one sentence at the top of the check-up (1.22.0): the game is fine, or the one thing to do first.</summary>
    public static partial class Pages
    {
        /// <summary>Buttons that only look, measure or tidy up: having one doesn't mean that the card can be dealt with.</summary>
        static readonly HashSet<string> OnlyLooks = new HashSet<string>(StringComparer.Ordinal)
        {
            "doctor:profile", "doctor:netmeasure", "doctor:landmeasure", "doctor:leaktrace", "doctor:delete-crashes", "doctor:count-land", "doctor:check-backup", "doctor:count-left", "doctor:count-mod", "doctor:ask-moddb", "doctor:mod-known"
        };

        /// <summary>What a player can do about a card (lines <paramref name="at"/> up to <paramref name="end"/>): 2 there is a button that mends it, 1 it says what to do, 0 neither.</summary>
        static int CanDo(List<DoctorLine> lines, int at, int end)
        {
            int can = 0;
            for (int i = at + 1; i < end; i++)
            {
                string text = lines[i].Text ?? "";
                if (text.StartsWith(DoctorReport.AdviceMark, StringComparison.Ordinal)) can = Math.Max(can, 1);
                if (text.IndexOf("{{fix|", StringComparison.Ordinal) < 0) continue;
                foreach (Match m in DoctorReport.ActionToken.Matches(text))
                    if (m.Groups[1].Value == "fix" && !OnlyLooks.Contains(m.Groups[2].Value.Length > 2 && m.Groups[2].Value[1] == ':' ? m.Groups[2].Value.Substring(2) : m.Groups[2].Value)) can = 2;
            }
            return can;
        }

        /// <summary>
        /// Chosen from the cards that are on the page, so it can't say anything they don't: the worst colour first, and among those of one colour the first that can be dealt with.
        /// "Fine" is only said when no card is red or yellow. <paramref name="whole"/>: nothing is missing (the server's half came, or there is none).
        /// </summary>
        public static DoctorLine FirstThing(DoctorContext x, List<DoctorLine> lines, bool whole)
        {
            string heading = null;
            var red = new List<(int can, string title, string under)>();
            var yellow = new List<(int can, string title, string under)>();
            for (int i = 0; i < lines.Count; i++)
            {
                DoctorLine l = lines[i];
                if (l.Style == DoctorLineStyle.Heading) { heading = l.Text; continue; }
                if (!IsCard(l)) continue;
                string text = l.Text ?? "";
                List<(int, string, string)> list = text.StartsWith(DoctorReport.ProblemMark, StringComparison.Ordinal) ? red : text.StartsWith(DoctorReport.WarnMark, StringComparison.Ordinal) ? yellow : null;
                if (list == null) continue;
                int end = i + 1;
                while (end < lines.Count && IsDetail(lines[end])) end++;
                string title = text.Substring(1).Trim().TrimEnd('.', ':');
                list.Add((CanDo(lines, i, end), title, heading ?? ""));
            }
            DoctorLine Say(string words, DoctorLineStyle style) => new DoctorLine { Text = words, Style = style };
            if (red.Count > 0)
            {
                var one = red.OrderByDescending(c => c.can > 0).First();
                return Say(one.can > 0 ? x.T("first-do", one.title, one.under) : x.T("first-worst", one.title, one.under), DoctorLineStyle.Warn);
            }
            if (yellow.Count > 0)
            {
                // Nothing is broken: here a button that mends it is worth more than advice.
                var one = yellow.OrderByDescending(c => c.can).First();
                return Say(one.can > 0 ? x.T("first-could", one.title, one.under) : x.T("first-look", yellow.Select(c => c.title).Distinct(StringComparer.Ordinal).Count()), DoctorLineStyle.Text);
            }
            return Say(whole ? x.T("first-fine") : x.T("first-fine-half"), DoctorLineStyle.Total);
        }
    }
}
