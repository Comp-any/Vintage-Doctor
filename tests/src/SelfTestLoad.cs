using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>The self-test's part for 1.26.0: what took long when the world was loaded.</summary>
    static partial class SelfTest
    {
        static void LoadTests(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder)
        {
            // ---- reading the steps
            string At(string time, string words) => "2.1.2027 " + time + " [VerboseDebug] " + words;
            string Steps(List<LoadRecord.Step> s) => s == null ? "none" : string.Join(" ", s.Select(a => a.Key + "=" + a.Seconds.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)));
            var log = new List<string> { "junk", At("09:00:00.000", LoadTimes.ClientStart), At("09:00:50.000", "Received server assets"), At("10:00:00.000", LoadTimes.ClientStart), At("10:00:20.500", "Received server assets"), "   at Some.Trace()",
                At("10:00:25.000", "Resolved blocks and items stacks and drops"), At("10:00:30.000", "Done block shape loading"), At("10:00:31.000", "Done block shape loading"), At("10:00:40.000", "Received level finalize"), At("10:00:42.000", "Done level finalize") };
            string read = Steps(LoadTimes.Read(log, LoadTimes.ClientStart, LoadTimes.ClientLines));
            t.Check("load: the last start in the log is read, and a step without its line is part of the next", read == "server=20.5 files=4.5 models=5 ready=10 last=2", read);
            var night = new List<string> { "1.1.2027 23:59:58 [Event] " + LoadTimes.ServerStart, At("00:00:03", "Patchloader finished") };
            read = Steps(LoadTimes.Read(night, LoadTimes.ServerStart, LoadTimes.ServerLines, LoadTimes.ServerLast, new DateTime(2027, 1, 2, 0, 0, 10)));
            t.Check("load: past midnight, and the server's last step ends with its first tick", read == "s-files=5 s-open=7", read);
            t.Check("load: a log without a start has no steps", LoadTimes.Read(new[] { "", At("10:00:00", "Patchloader finished") }, LoadTimes.ServerStart, LoadTimes.ServerLines) == null);

            // ---- a mod's share
            var sums = new List<LoadClocks.Sum>();
            void Took(LoadClocks.Kind kind, string mod, double seconds, string part = null, bool server = false) => sums.Add(new LoadClocks.Sum { Kind = kind, Mod = mod, Seconds = seconds, Part = part, Server = server });
            Took(LoadClocks.Kind.Models, "game", 6); Took(LoadClocks.Kind.Models, "a", 2); Took(LoadClocks.Kind.Draw, "a", 5); Took(LoadClocks.Kind.Own, "a", 1, "X", true); Took(LoadClocks.Kind.Own, "a", 2, "Y", true); Took(LoadClocks.Kind.Own, "b", 0.6, "Z"); Took(LoadClocks.Kind.Own, "game", 9, "G", true);
            LoadRecord made = LoadTimes.Make(LoadTimes.Read(log, LoadTimes.ClientStart, LoadTimes.ClientLines), null, sums, s => s.Mod);
            string shares = string.Join(" ", made.Contents.Select(c => c.Mod + "=" + c.Seconds)) + " | " + string.Join(" ", made.Owns.Select(o => o.Mod + "=" + o.Seconds + "/" + o.Part));
            t.Check("load: a step is shared out by the work, a step that wasn't found by nothing, and the slowest part is named", made.Seconds == 42 && shares == "game=3.75 a=1.25 | game=9/G a=3/Y b=0.6/Z", made.Seconds + " " + shares);

            // ---- the file
            string file = Path.Combine(folder, "load-try.json");
            File.Delete(file);
            var times = new LoadTimes(file);
            for (int i = 0; i < 12; i++) times.Add(new LoadRecord { Seconds = i, Mods = 1 });
            var again = new LoadTimes(file);
            t.Check("load: the last ten are kept, and an earlier start isn't taken for this one", again.All.Count == LoadTimes.Keep && again.Last.Seconds == 11 && !again.Fresh && times.Fresh, again.All.Count + "");
            File.WriteAllText(file, "{ not a list");
            var bad = new LoadTimes(file);
            t.Check("load: a file that can't be read is put aside, not written over", bad.Trouble != null && bad.Last == null && File.ReadAllText(file + ".unreadable") == "{ not a list" && !File.Exists(file), bad.Trouble);

            // ---- the page
            string Page(LoadRecord r, List<LoadRecord> all, bool fresh, bool measuring, string trouble = null) { DoctorContext x = Blank(doctor, sapi); Checks.LoadCards(x, r, all, fresh, measuring, trouble); return x.R.PlainText(sapi.World); }
            made.When = "2027-01-02 10:00"; made.Missing.Add("some place"); made.Single = true;
            string page = Page(made, new List<LoadRecord> { new LoadRecord { When = "2027-01-01 10:00", Seconds = 30, Mods = 4 }, made }, true, false);
            File.WriteAllText(Path.Combine(folder, "load-page.txt"), page);
            t.Check("load page: the steps with their seconds, each mod, the last starts and what it can't tell", page.Contains("took 42 seconds") && page.Contains("20.5 s  Server getting the world ready") && page.Contains("3.0 s  a (server)") && page.Contains("0.6 s  b (your game)")
                && page.Contains("~1.2 s  a") && page.Contains("30.0 s  2027-01-01 10:00, 4 mods") && page.Contains("some place") && !page.Contains("vintagedoctor:"), page);
            t.Check("load page: before there is a start, while one is measured, and with an old one", Page(null, new List<LoadRecord>(), false, false).Contains("No start has been measured") && Page(null, new List<LoadRecord>(), false, true).Contains("Still measuring")
                && Page(made, new List<LoadRecord> { made }, false, false).Contains("From the start of 2027-01-02 10:00") && Page(null, new List<LoadRecord>(), false, false, "why").Contains("put aside (why)"));

            // ---- this server's own start
            LoadRecord real = doctor.Loads?.Last;
            string what = real == null ? "none" : real.Seconds + " s, " + Steps(real.ServerSteps) + " | " + string.Join(" ", real.Owns.Select(o => o.Mod + "=" + o.Seconds + " (" + o.Part + " " + o.PartSeconds + ")")) + " | " + string.Join(" ", real.Contents.Select(c => c.Mod + "=" + c.Seconds)) + " | missing: " + string.Join(", ", real.Missing);
            File.WriteAllText(Path.Combine(folder, "load-real.txt"), what);
            t.Check("load: this server's start was measured, with each of its steps", doctor.Loads?.Fresh == true && real.ServerSteps.Count == LoadTimes.ServerLines.Length + 1 && real.Steps.Count == 0 && real.Mods > 1, what);
            t.Check("load: every clock found its place in this version of the game", real != null && real.Missing.Count == 0, what);
            t.Check("load: the tests' own slow start is told to the tests' mod", real?.Owns.FirstOrDefault(o => o.Mod == Here && o.Server) is { } o && o.Seconds >= 0.28 && o.Seconds < 10 && real.Owns.Any(a => a.Mod == "game"), what);
            t.Check("load: the game's things took most of the reading", real != null && real.Contents.Count > 0 && real.Contents[0].Mod == "game", what);
            t.Check("load: the clocks are out again", !LoadClocks.On && LoadClocks.Places == 0 && !HarmonyLib.Harmony.HasAnyPatches("vintagedoctor.load"));

            // ---- the player's side: its code is in the server's files too, and no more than finding and changing it can be tried here
            LoadClocks.TryClient(sapi);
            t.Check("load: the clocks of the player's game find their places too", LoadClocks.Missing().Count == 0 && LoadClocks.Places == 0, string.Join(", ", LoadClocks.Missing()));
        }
    }
}
