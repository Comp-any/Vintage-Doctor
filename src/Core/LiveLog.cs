using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using VintageDoctor.API;

namespace VintageDoctor
{
    /// <summary>An error of the game's or a mod's code (an exception) that was written to the log while the game ran: one kind, as it was first written.</summary>
    public sealed class LiveError
    {
        /// <summary>The mod it was traced to; null when nobody could be named.</summary>
        public string Mod;
        /// <summary>"NullReferenceException"; the line's own words when it names no exception.</summary>
        public string What;
        /// <summary>The first place in the trace that isn't the game's own: "VintageDoors.StabilityTie.Apply". Null when the line came without a trace.</summary>
        public string Where;
        /// <summary>The time of day it was written, "02:01:41".</summary>
        public string Time;
        /// <summary>The line as written, without time and level.</summary>
        public string Line;
    }

    /// <summary>
    /// Follows a main log while the game runs and keeps each new kind of exception in it (1.13.0). The check-up reads
    /// the whole log, but only when somebody opens it: a mod whose code threw once while a player was joining said so in
    /// the log, and nobody was told. With this the doctor says it in chat the first time each kind turns up.
    ///
    /// Only what was added to the file since the last look is read, by the same reader the check-up uses
    /// (<see cref="LogScan"/>), so what is announced is what the check-up will show. An entry is taken once it is whole:
    /// when another entry follows it, or when the file has stopped growing between two looks (an exception's trace is
    /// written line by line after it). <see cref="Poll"/> may run on any thread, one call at a time.
    /// </summary>
    public sealed class LiveLog
    {
        /// <summary>How many kinds are remembered in a session.</summary>
        public const int MostKinds = 40;
        /// <summary>How many chat lines one player gets in a session; the last one says so.</summary>
        public const int MostNotices = 5;
        /// <summary>At most this much of a log is read in one look (a log that grew by more is read from that far back).</summary>
        const int MostBytes = 4 * 1024 * 1024;

        readonly string file;
        string reading;
        long offset, lastSize = -1;
        readonly HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
        readonly List<LiveError> errors = new List<LiveError>();
        readonly object gate = new object();

        public LiveLog(string file)
        {
            this.file = file;
            reading = file;
        }

        /// <summary>How many kinds of errors were found so far.</summary>
        public int Count { get { lock (gate) return errors.Count; } }

        /// <summary>The kinds found from the <paramref name="index"/>th on, oldest first.</summary>
        public List<LiveError> From(int index) { lock (gate) return errors.Skip(Math.Max(0, index)).ToList(); }

        /// <summary>Reads what the log gained since the last look. Returns how many new kinds of errors were in it. Never throws.</summary>
        public int Poll(ModSnapshot mods, KnownProblems known, DoctorConfig config, EnumAppSide side)
        {
            try
            {
                string text = ReadNew();
                return string.IsNullOrEmpty(text) ? 0 : Take(text, mods, known, config, side);
            }
            catch { return 0; }
        }

        /// <summary>The file the game is writing to now: the main log, or the newest of the files it carried on in after very many lines.</summary>
        string Newest()
        {
            string split = LogScan.LatestSplit(file);
            if (split == null) return file;
            try { return File.GetLastWriteTimeUtc(split) > File.GetLastWriteTimeUtc(file) ? split : file; }
            catch { return file; }
        }

        /// <summary>The whole entries added since the last look, as text; null when there are none yet.</summary>
        string ReadNew()
        {
            string now = Newest();
            if (now != reading) { reading = now; offset = 0; lastSize = -1; }
            if (!File.Exists(reading)) return null;
            using var fs = new FileStream(reading, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long size = fs.Length;
            if (size < offset) { offset = 0; lastSize = -1; }   // a new file under the old name
            bool settled = size == lastSize;
            lastSize = size;
            if (size <= offset) return null;
            long from = offset;
            bool cut = size - from > MostBytes;
            if (cut) from = size - MostBytes;
            fs.Seek(from, SeekOrigin.Begin);
            var bytes = new byte[size - from];
            int got = 0;
            while (got < bytes.Length)
            {
                int n = fs.Read(bytes, got, bytes.Length - got);
                if (n <= 0) break;
                got += n;
            }
            int start = 0;
            if (cut)
            {
                // Begun in the middle of a line: from the next one.
                start = Array.IndexOf(bytes, (byte)'\n', 0, got) + 1;
                if (start <= 0) { offset = from + got; return null; }
            }
            int end = got;
            if (!settled)
            {
                // The last entry may still be being written (its trace follows line by line): it waits for the next look.
                int last = LastEntryStart(bytes, start, got);
                if (last <= start) { offset = from + start; return null; }
                end = last;
            }
            offset = from + end;
            return end > start ? Encoding.UTF8.GetString(bytes, start, end - start) : null;
        }

        /// <summary>Where the last line that begins an entry ("5.12.2026 02:01:41 [Error] ...") starts; -1 when there is none.</summary>
        static int LastEntryStart(byte[] bytes, int from, int to)
        {
            int lineStart = to;
            for (int i = to - 1; i >= from - 1; i--)
            {
                if (i >= from && bytes[i] != (byte)'\n') continue;
                int begin = i + 1;
                if (begin < lineStart)
                {
                    int length = Math.Min(48, lineStart - begin);
                    if (length > 20 && LogScan.StartsEntry(Encoding.ASCII.GetString(bytes, begin, length))) return begin;
                }
                lineStart = i;
            }
            return -1;
        }

        int Take(string text, ModSnapshot mods, KnownProblems known, DoctorConfig config, EnumAppSide side)
        {
            LogScan scan = LogScan.FromText(text, mods);
            int added = 0;
            foreach (LogIssue issue in scan.Issues)
            {
                if (!issue.Bad || !issue.IsException) continue;
                if (config?.IgnoreLogMessages != null && config.IgnoreLogMessages.Any(s => !string.IsNullOrWhiteSpace(s) && issue.Message.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                // What the doctor, a mod or the owner explained as nothing to worry about is not worth a line in chat.
                KnownProblem explained = known?.Match(issue, side);
                if (explained != null && explained.Level <= DoctorLevel.Info) continue;
                lock (gate)
                {
                    if (!seen.Add(issue.Signature) || errors.Count >= MostKinds) continue;
                    errors.Add(new LiveError
                    {
                        Mod = issue.Mod ?? (explained != null && !string.IsNullOrEmpty(explained.ModId) && explained.ModId != DoctorApi.ModId ? explained.ModId : null),
                        What = WhatOf(issue.Message),
                        Where = WhereOf(issue.Stack),
                        Time = TimeOfDay(issue.FirstTime),
                        Line = issue.Message
                    });
                    added++;
                }
            }
            return added;
        }

        static readonly Regex ExceptionName = new Regex(@"\b((?:[A-Za-z_][A-Za-z0-9_]*\.)*[A-Za-z_][A-Za-z0-9_]*Exception)\b", RegexOptions.Compiled);
        static readonly Regex Tag = new Regex(@"^\[[^\]\s]{2,80}\]\s+", RegexOptions.Compiled);

        /// <summary>
        /// What went wrong, short: the exception's name without its namespace ("NullReferenceException"), or the
        /// line's own words when it only says "Exception: ..." or names none.
        /// </summary>
        public static string WhatOf(string message)
        {
            string text = Tag.Replace(message ?? "", "").Trim();
            Match m = ExceptionName.Match(text);
            if (m.Success && m.Groups[1].Value != "Exception")
            {
                string name = m.Groups[1].Value;
                return name.Substring(name.LastIndexOf('.') + 1);
            }
            if (text.StartsWith("Exception: ", StringComparison.Ordinal)) text = text.Substring(11).Trim();
            return LogScan.Shorten(text, 90);
        }

        /// <summary>
        /// Where it went wrong: the first place in the trace that isn't the game's own or .NET's (the mod's code that
        /// was running), without what it was given; the first place of all when every one is the game's. Null without a trace.
        /// </summary>
        public static string WhereOf(IEnumerable<string> stack)
        {
            string first = null;
            foreach (string frame in stack ?? Enumerable.Empty<string>())
            {
                string place = (frame ?? "").Trim();
                if (!place.StartsWith("at ", StringComparison.Ordinal)) continue;
                place = place.Substring(3);
                int paren = place.IndexOf('(');
                if (paren > 0) place = place.Substring(0, paren);
                place = place.Trim();
                if (place.Length == 0) continue;
                first ??= place;
                if (!GamesOwn.Any(own => place.StartsWith(own, StringComparison.Ordinal))) return place;
            }
            return first;
        }

        static readonly string[] GamesOwn = { "Vintagestory.", "System.", "Microsoft.", "HarmonyLib.", "Newtonsoft.", "ProtoBuf.", "OpenTK.", "Cairo.", "(wrapper" };

        static string TimeOfDay(string time)
        {
            int space = (time ?? "").IndexOf(' ');
            return space >= 0 ? time.Substring(space + 1) : time ?? "";
        }

        /// <summary>
        /// One chat line about errors that are new to a player: who, when and what for one, a count by mod for
        /// several, and how to see them. <paramref name="last"/>: it is the last line this player gets this session,
        /// and says so. Null for an empty list. The text is as written in the log: make it safe for chat before sending.
        /// </summary>
        public static string Notice(IList<LiveError> news, string lang, System.Func<string, string> modName, bool last)
        {
            if (news == null || news.Count == 0) return null;
            string Who(string mod) => string.IsNullOrEmpty(mod) ? Lang.GetL(lang, "vintagedoctor:live-nomod") : modName?.Invoke(mod) ?? mod;
            string said;
            if (news.Count == 1)
            {
                LiveError e = news[0];
                string what = string.IsNullOrEmpty(e.Where) ? e.What : Lang.GetL(lang, "vintagedoctor:live-in", e.What, e.Where);
                said = Lang.GetL(lang, "vintagedoctor:live-one", Who(e.Mod), e.Time, what);
            }
            else
            {
                var byMod = news.GroupBy(e => e.Mod ?? "").OrderByDescending(g => g.Count()).ToList();
                string list = string.Join(", ", byMod.Take(4).Select(g => Who(g.Key) + " (" + g.Count() + ")"));
                if (byMod.Count > 4) list += ", " + Lang.GetL(lang, "vintagedoctor:more-lines", byMod.Count - 4);
                said = Lang.GetL(lang, "vintagedoctor:live-many", news.Count, news[0].Time, list);
            }
            return Lang.GetL(lang, "vintagedoctor:join-prefix") + " " + said + " " + Lang.GetL(lang, "vintagedoctor:live-how") + (last ? " " + Lang.GetL(lang, "vintagedoctor:live-last") : "");
        }
    }
}
