using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace VintageDoctor
{
    /// <summary>An ordinary line of the log (not written as an error or a warning) that sounds like trouble.</summary>
    public sealed class QuietLine
    {
        /// <summary>"Notification" or "Event".</summary>
        public string Level;
        /// <summary>The line without its time and level.</summary>
        public string Text;
        /// <summary>The word in it that sounds like trouble ("failed", "could not").</summary>
        public string Word;
        public string FirstTime, LastTime;
        /// <summary>The mod it was traced to; null for the game's own lines and lines nobody signs.</summary>
        public string Mod;
        public int Count;
        public bool Startup;
        /// <summary>A message the doctor (or a mod) knows how to explain.</summary>
        public API.KnownProblem Known;
    }

    /// <summary>
    /// The log deep scan (1.11.0). The doctor's log reader looks at the lines the game marks as errors and warnings.
    /// Plenty of mods say that something went wrong in an ordinary line ("could not load config, using defaults"),
    /// and so does the game now and then ("Unable to autosave"). The deep scan goes through the ordinary lines with
    /// two lists: the words that make a line sound like trouble, and the lines that mean nothing however they sound
    /// (what every healthy game writes: "serverconfig.json not found, creating new one", "... no errors"). What is
    /// left is shown under the mod that wrote it.
    ///
    /// Both lists can grow without code: "harmless" in any mod's config/vintagedoctor.json adds lines that mean
    /// nothing (a mod's own chatter), and a known problem there explains an ordinary line just as it does an error.
    /// </summary>
    public static class LogDeepScan
    {
        /// <summary>The words (as patterns) that make an ordinary line sound like trouble.</summary>
        public static readonly string[] Words =
        {
            "fail(?:ed|s|ure|ures|ing)?", "could(?:n't| not)", "can(?:not|'t| not)", "unable", "errors?", "exceptions?", "missing", "not found",
            "invalid", "corrupt(?:ed|ion)?", "mismatch(?:ed|es)?", "deprecated", "obsolete", "skipp(?:ed|ing)", "ignor(?:ed|ing)", "timed out", "timeout",
            "broken", "incompatible", "conflicts?", "denied", "refus(?:ed|ing)", "abort(?:ed|ing)?", "retry(?:ing)?", "fall(?:ing|s)? back", "fallback",
            "unsupported", "not supported", "no such", "unknown", "outdated", "out of date", "overflow", "duplicates?", "crash(?:ed|es)?", "problems?",
            "wrong", "unexpected", "illegal", "malformed", "unresolved", "unhandled", "doesn't exist", "does not exist",
            "not (?:loaded|registered|installed|available|compatible|valid|defined)", "rejected", "too (?:many|large|long|big)", "warnings?",
        };

        static readonly Regex Trouble = new Regex(@"\b(?:" + string.Join("|", Words) + @")\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        // "no errors", "0 failed", "without any problems": the word is there to say there was none.
        static readonly Regex NoneBefore = new Regex(@"\b(?:no|0|zero|none|without|free of|not any)\s+(?:[\w-]+\s+){0,2}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        // "errors: 0", "failed to resolve 0 recipes"
        static readonly Regex NoneAfter = new Regex(@"^\w*(?:\s+[\w-]+){0,3}\s*[:=]?\s*\(?0\b(?![.,]\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        // "Full list: ModData/x/emc-missing.csv.", "see errors.log": the word is part of a file's name.
        static readonly Regex FileName = new Regex(@"\.[A-Za-z0-9]{2,5}[.,;:)\]'""]*$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
        // A line that is nothing but a name ("    Vintagestory.GameContent.ErrorReporter"): an entry in a list the game prints.
        static readonly Regex OnlyAName = new Regex(@"^\s*[A-Za-z_][\w.+`]*\s*$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>The lines that mean nothing whatever they sound like, as every healthy game and server writes them (more come from the JSON lists).</summary>
        public static readonly string[] BuiltInHarmless =
        {
            "self-test]",
        };

        /// <summary>How much of a long line is looked at.</summary>
        const int Looked = 500;

        /// <summary>
        /// Whether an ordinary line sounds like trouble: it has one of the words, and not only to say there was none
        /// of it ("no errors", "failed to resolve 0 recipes") or as part of a file's name ("emc-missing.csv").
        /// </summary>
        public static bool SoundsLikeTrouble(string text, out string word)
        {
            word = null;
            if (string.IsNullOrEmpty(text) || text.Length < 8) return false;
            string whole = text;
            if (text.Length > Looked) text = text.Substring(0, Looked);
            if (OnlyAName.IsMatch(text)) return false;
            foreach (Match m in Trouble.Matches(text))
            {
                // The word as part of a file's name says nothing about the line (taken from the whole line: a name may run past what is looked at).
                int from = m.Index, to = m.Index + m.Length;
                while (from > 0 && !char.IsWhiteSpace(whole[from - 1])) from--;
                while (to < whole.Length && !char.IsWhiteSpace(whole[to])) to++;
                if (to - from > m.Length && FileName.IsMatch(whole.Substring(from, to - from))) continue;
                string before = text.Substring(Math.Max(0, m.Index - 40), Math.Min(40, m.Index));
                if (NoneBefore.IsMatch(before)) continue;
                int after = m.Index + m.Length;
                if (NoneAfter.IsMatch(text.Substring(after, Math.Min(48, text.Length - after)))) continue;
                word = m.Value;
                return true;
            }
            return false;
        }

        /// <summary>Whether a line is on the list of those that mean nothing.</summary>
        public static bool Harmless(string text, IEnumerable<string> harmless)
        {
            if (string.IsNullOrEmpty(text)) return true;
            foreach (string h in BuiltInHarmless) if (text.IndexOf(h, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (harmless != null)
                foreach (string h in harmless)
                    if (!string.IsNullOrWhiteSpace(h) && text.IndexOf(h, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }
    }
}
