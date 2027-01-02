using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using VintageDoctor.API;

namespace VintageDoctor
{
    /// <summary>
    /// The doctor examining itself on a real server (the CI run sets SelfTestOnStart): made-up logs, crash reports,
    /// Mods folders and config files with known faults go through the same readers and fixes the players get, every
    /// page is built from the real server's own logs, and the API is used the way another mod would. Results go to
    /// ModData/vintagedoctor/selftest (selftest.txt and one text per page).
    /// </summary>
    public static partial class SelfTest
    {
        sealed class Run_
        {
            public readonly List<string> Lines = new List<string>();
            public int Passed, Failed;
            public void Check(string name, bool ok, string detail = null)
            {
                if (ok) Passed++; else Failed++;
                Lines.Add((ok ? "PASS " : "FAIL ") + name + (string.IsNullOrEmpty(detail) ? "" : " (" + detail + ")"));
            }
            public void Skip(string name, string why) => Lines.Add("SKIP " + name + " (" + why + ")");
            public void Guard(string name, Action body)
            {
                try { body(); }
                catch (Exception e) { Check(name, false, "threw " + e.GetType().Name + ": " + e.Message + " @ " + (e.StackTrace ?? "").Split('\n').FirstOrDefault()?.Trim()); }
            }
        }

        const string FixtureLog = @"21.11.2026 10:00:00 [Notification] Server logger started.
21.11.2026 10:00:00 [Notification] Game Version: v1.22.7 (Stable)
21.11.2026 10:00:00 [Notification] Operating System: Linux (Ubuntu 26.04.1 LTS) [Kernel 7.0.0.1019]
21.11.2026 10:00:00 [Notification] CPU: Test CPU
21.11.2026 10:00:00 [Notification] Available RAM: 15983 MB
21.11.2026 10:00:00 [Notification] Entering runphase LoadAssets
21.11.2026 10:00:00 [Notification] Will search the following paths for mods:
21.11.2026 10:00:00 [Notification]     /home/someone/.config/VintagestoryData/Mods
21.11.2026 10:00:01 [Warning] The following mods where blocked from loading:
21.11.2026 10:00:01 [Warning]   badmod@1.0.0: known to corrupt saves
21.11.2026 10:00:01 [Warning] Multiple mods share the mod ID 'twice' ('twice_1.0.0.zip', 'twice_1.1.0.zip'). Will only load the highest version one - v1.1.0.
21.11.2026 10:00:01 [Notification] Found 9 mods (1 disabled)
21.11.2026 10:00:01 [Error] [needy] Could not resolve some dependencies:
21.11.2026 10:00:01 [Error] [needy]     somelib@1.2.0 - Missing
21.11.2026 10:00:01 [Error] [needy]     otherlib@2.0.0 - Version mismatch (has 1.5.0)
21.11.2026 10:00:01 [Error] [broken.zip] Missing modinfo.json
21.11.2026 10:00:01 [Notification] Mods, sorted by dependency: game, creative, survival, crashy
21.11.2026 10:00:02 [Error] [crashy] An exception was thrown when trying to start the mod:
21.11.2026 10:00:02 [Error] [crashy] Exception: Method not found: 'Void Vintagestory.API.Common.Something.Gone()'.
   at Crashy.CrashySystem.StartServerSide(ICoreServerAPI api) in C:\Users\someone\src\Crashy.cs:line 12
   at Vintagestory.Common.ModLoader.TryRunModPhase(Mod mod, ModSystem system, ICoreAPI api, ModRunPhase phase)
21.11.2026 10:00:02 [Error] Failed to start system Crashy.CrashySystem
21.11.2026 10:00:03 [Error] Patch 0 (target: game:blocktypes/plant/crop/pineapple.json) in patchy:patches/crops.json failed because supplied path /dropsByType/*-16/1/x is invalid
21.11.2026 10:00:03 [Error] Patch 3 (target: game:itemtypes/x.json) in patchy:patches/items.json failed because supplied path /a/b is invalid
21.11.2026 10:00:03 [Error] Patch 1 in patchy:patches/compat.json: File selftestabsentmod:itemtypes/thing.json not found
21.11.2026 10:00:03 [Error] Patch 2 in oldpatchy:patches/old.json: File game:itemtypes/removed.json not found
21.11.2026 10:00:03 [Error] Block with code ghosty:machine-north has defined a block class GhostMachine, no such class registered. Will ignore.
21.11.2026 10:00:03 [Error] Block with code ghosty:machine-north has defined a block entity class GhostMachineEntity, no such class registered. Will ignore.
21.11.2026 10:00:03 [Error] Item with code ghosty:wand has defined an item class GhostWand, but no such class registered. Will ignore.
21.11.2026 10:00:03 [Warning] Collectible behavior GhostGlow for item ghosty:wand not found
21.11.2026 10:00:03 [Warning] Block or Collectible behavior GhostHum for block ghosty:machine-north not found
21.11.2026 10:00:03 [Warning] Block entity behavior GhostPower for block ghosty:machine-north not found
21.11.2026 10:00:03 [Error] Failed registering item ghosty:wand:
21.11.2026 10:00:03 [Error] Failed registering block ghosty:machine-north
21.11.2026 10:00:03 [Error] Item type ghosty:itemtypes/broken.json could not be loaded. Will ignore. Exception:
21.11.2026 10:00:03 [Error] Syntax error in json file 'ghosty:recipes/grid/cutshort.json': Failed deserializing cutshort.json: Unexpected end when reading token. Path ''.
21.11.2026 10:00:03 [Warning] [ghosty] Is a Content mod, but .cs or .dll files were found. These will be ignored.
21.11.2026 10:00:04 [Warning] Failed resolving crafting recipe ingredient with code armory:part-hammerhead-steel in Grid recipe
21.11.2026 10:00:04 [Error] Grid Recipe with output 'armory:part-hammerhead-steel' contains an ingredient that cannot be resolved: Item code armory:part-hammerhead-steel
21.11.2026 10:00:05 [Notification] Entering runphase RunGame
21.11.2026 10:00:06 [Warning] Drink portion size 1 is greater than capacity 0.4 for bricks:mug-red, setting drink portion size to capacity.
21.11.2026 10:00:06 [Warning] Drink portion size 1 is greater than capacity 0.2 for bricks:mug-blue, setting drink portion size to capacity.
21.11.2026 10:00:07 [Error] Exception: Object reference not set to an instance of an object.
   at Crashy.Machines.Pump.Tick(Single dt)
   at Vintagestory.Common.GameTickListener.OnTriggered(Int64 ellapsedMilliseconds)
21.11.2026 10:00:08 [Error] Exception: Object reference not set to an instance of an object.
   at Crashy.Machines.Pump.Tick(Single dt)
   at Vintagestory.Common.GameTickListener.OnTriggered(Int64 ellapsedMilliseconds)
21.11.2026 10:00:09 [Warning] Server overloaded. A tick took 2377ms to complete.
21.11.2026 10:00:10 [Error] The doctor self-test's made-up problem number 7 from 203.0.113.9:42420
";

        const string FixtureCrash = @"Game Version: v1.22.6 (Stable)
11/20/2026 9:15:01 PM: Critical error occurred in the following mod: crashy@0.9.0
Loaded Mods: crashy@0.9.0, game@1.22.6, creative@1.22.6, survival@1.22.6
Involved Harmony IDs: crashy.patches
System.NullReferenceException: Object reference not set to an instance of an object.
   at Crashy.Machines.Pump.Tick(Single dt) in C:\Users\someone\src\Pump.cs:line 40
   at Vintagestory.Common.GameTickListener.OnTriggered(Int64 ellapsedMilliseconds)
Game Version: v1.22.7 (Stable)
11/21/2026 8:01:44 AM: Critical error occurred
Loaded Mods: game@1.22.7, creative@1.22.7, survival@1.22.7
System.IO.FileNotFoundException: Could not load file or assembly 'SomeLib, Version=1.0.0.0'. The system cannot find the file specified.
   at Vintagestory.Server.ServerMain.Process()
";

        public static string Run(VintageDoctorSystem doctor, ICoreServerAPI sapi)
        {
            var t = new Run_();
            string folder = Path.Combine(doctor.DataFolder, "selftest");
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch { }
            Directory.CreateDirectory(folder);
            bool ci = doctor.Config.SelfTestOnStart;

            // The test run's second server is full of broken things on purpose: there, only those are looked at.
            if (File.Exists(Path.Combine(Vintagestory.API.Config.GamePaths.ModConfig, SickMarker)))
            {
                t.Guard("the sick server", () => SickServer(t, doctor, sapi, folder));
                // Making land is timed there too: one of the broken mods has a step in it that takes far too long.
                bool timing = false;
                t.Guard("timing land on the sick server", () =>
                {
                    timing = doctor.Land.Start(sapi, doctor.Snapshot());
                    t.Check("sick land: the measured run starts, with timers around the steps", timing && doctor.Land.Running && doctor.Land.TimersInPlace >= 8, (doctor.Land.Error ?? "") + " " + doctor.Land.TimersInPlace + " timers");
                });
                if (!timing) { Finish(t, doctor, sapi, folder); return string.Join("\n", t.Lines); }
                try { File.WriteAllText(Path.Combine(folder, "selftest-sync.txt"), string.Join("\n", t.Lines) + "\n" + t.Passed + " passed, " + t.Failed + " failed before land was timed\n"); } catch { }
                WhenLandIsMeasured(doctor, sapi, () =>
                {
                    t.Guard("land on the sick server", () => MeasuredLand(t, doctor, sapi, folder, true));
                    SickDimensionCare(t, doctor, sapi, folder, () => SickFirstThings(t, doctor, sapi, folder, () =>
                    {
                        Finish(t, doctor, sapi, folder);
                        // Closed the way an owner does: the leaky mod writes down whether it is cleared up before it is asked to save.
                        sapi.Event.RegisterCallback(_ => sapi.InjectConsole("/stop"), 3000);
                    }));
                });
                return string.Join("\n", t.Lines) + "\n" + t.Passed + " passed, " + t.Failed + " failed so far; timing land follows";
            }

            t.Guard("small things", () => SmallThings(t));
            t.Guard("the log reader", () => LogReader(t, doctor));
            t.Guard("errors while the game runs", () => LiveErrors(t, doctor, folder));
            t.Guard("the crash reader", () => CrashReader(t));
            t.Guard("the Mods folder", () => ModsFolder(t, folder));
            t.Guard("a Mods folder with two names", () => LinkedFolders(t, folder));
            t.Guard("config files", () => ConfigFiles(t, folder));
            t.Guard("known problems from JSON", () => KnownJson(t));
            t.Guard("the API", () => Api(t, doctor, sapi));
            t.Guard("mods as guests", () => Guests(t, doctor, sapi));
            t.Guard("the pages", () => PagesOnRealServer(t, doctor, sapi, folder));
            t.Guard("opening logs", () => OpeningLogs(t, doctor, sapi, folder));
            t.Guard("code patches", () => SharedPatches(t, doctor, sapi));
            t.Guard("formatting tags", () => FormattingTags(t, doctor, sapi, folder));
            t.Guard("where the window opens, and folded sections", () => WindowRules(t));
            t.Guard("a mod closing the game on purpose", () => AnnouncedClose(t, doctor, sapi));
            t.Guard("the example mods", () => Examples(t, doctor, sapi, folder));
            t.Guard("new land and dimensions", () => WorldGenAndDimensions(t, doctor, sapi, folder));
            t.Guard("the log deep scan", () => DeepScanTests(t, doctor, sapi, folder));
            t.Guard("sounds", () => SoundTests(t, doctor, sapi, folder));
            t.Guard("bag slots the player's game doesn't know of", () => BagSlotTests(t, doctor, sapi, folder));
            t.Guard("dimensions looked after", () => DimensionCareTests(t, doctor, sapi, folder));
            t.Guard("the first sentence, copies of the world and places", () => FirstThingsTests(t, doctor, sapi, folder));
            t.Guard("players stranded in a dimension", () => StrandedTests(t, doctor, sapi));
            t.Guard("damaged light", () => LightTests(t, doctor, sapi));
            t.Guard("recipes marked as off that the game still uses", () => SwitchedOffRecipeTests(t, doctor, sapi));
            t.Guard("world settings the game only half keeps to", () => HalfKeptSettingsTests(t, doctor, sapi));
            t.Guard("what piles up", () => PileTests(t, doctor, sapi, folder));
            t.Guard("what mods leave behind and keep", () => LeakTests(t, doctor, sapi, folder));
            t.Guard("the search for a bad mod, freezes, the next version, a mod taken out", () => ChangeTests(t, doctor, sapi, folder));
            if (ci) t.Guard("fixes on the real server", () => RealFixes(t, doctor, sapi));
            else t.Skip("fixes on the real server", "only with SelfTestOnStart");

            // What is known so far, in case the server doesn't live to see the end.
            try { File.WriteAllText(Path.Combine(folder, "selftest-sync.txt"), string.Join("\n", t.Lines) + "\n" + t.Passed + " passed, " + t.Failed + " failed before the profiler\n"); } catch { }

            // A page and a fix of the example mod that it delivers half a second later, through the game's own ticks:
            // asked for here, looked at when the profiler is done.
            DoctorReport slowPage = null;
            string slowFix = null;
            bool withExample = doctor.Snapshot().Has("doctorexample");
            if (withExample)
            {
                t.Guard("asking the example mod for what takes a while", () =>
                {
                    Evidence evNow = doctor.EvidenceNow(false);
                    doctor.BuildPageThen(evNow, null, "en", "example-tanks", "slow", null, null, false, null, null, false, r => slowPage = r);
                    doctor.RunFixThen("bus:doctorexample:slowfill", "", null, "en", evNow, null, o => slowFix = o);
                    t.Check("example: a page and a fix that take a while aren't there at once", slowPage == null && slowFix == null, slowFix);
                    sapi.InjectConsole("/doctor example-tanks slow");
                });
            }
            Action whatCameLater = () =>
            {
                if (!withExample) return;
                t.Guard("what the example mod delivered later", () =>
                {
                    string page = slowPage?.PlainText(sapi.World) ?? "";
                    t.Check("example: the page came, through the game's own ticks", page.Contains("This page came a moment later") && page.Contains("== The example tanks =="), page.Replace("\n", " / "));
                    t.Check("example: so did the fix's result", slowFix == "Filled 2 example tanks, slowly", slowFix);
                    string last = File.ReadAllText(Path.Combine(doctor.DataFolder, "last-report-server.txt"));
                    t.Check("example: asked for from the console, the page is written out when it comes", last.Contains("This page came a moment later"), First(last, "This page"));
                    t.Check("example: nothing is still being waited for", doctor.WaitingRequests().Count == 0, string.Join(",", doctor.WaitingRequests()));
                });
            };

            // Making land is timed too: a step of the self-test's own goes in first, to be found and traced to this mod.
            t.Guard("timing land", () =>
            {
                sapi.Event.ChunkColumnGeneration(TestLandStep, EnumWorldGenPass.Vegetation, sapi.WorldManager.SaveGame.WorldType);
                bool timing = doctor.Land.Start(sapi, doctor.Snapshot());
                t.Check("land real: the measured run starts, with a timer around every step", timing && doctor.Land.Running && doctor.Land.TimersInPlace >= 10 && doctor.Land.Spots == 1,
                    (doctor.Land.Error ?? "") + " " + doctor.Land.TimersInPlace + " timers");
                t.Check("land real: a second run can't start while one is going", !doctor.Land.Start(sapi, doctor.Snapshot()) && doctor.RunFix("doctor:landmeasure", "", null, "en", doctor.EvidenceNow(false)).Contains("already going"));
            });
            Action landThenFinish = () => WhenLandIsMeasured(doctor, sapi, () =>
            {
                t.Guard("land on the real server", () => MeasuredLand(t, doctor, sapi, folder, false));
                Finish(t, doctor, sapi, folder);
            });

            // The measured run takes a few seconds: its result is added when it is over, and the file written then.
            bool netStarted = doctor.Net.Start(5);
            t.Check("network: measuring starts, with the game's own count by kind switched on", netStarted && doctor.Net.GameCounting && doctor.Net.SecondsLeft >= 3, doctor.Net.MeasureError);
            t.Check("network: counting mods' messages by channel is patched into both of the server's ways of sending them", NetWatch.ChannelPatches == 2, NetWatch.ChannelPatches + " patched");
            bool started = doctor.Profile.Start(sapi.World, 5);
            t.Check("the tick profiler starts", started, doctor.Profile.Error);
            t.Check("while it runs it knows its seconds left, which go to the player's window with each page", !started || (doctor.Profile.Running && doctor.Profile.SecondsLeft >= 3 && doctor.Profile.SecondsLeft <= 5), doctor.Profile.SecondsLeft + " s left");
            if (started)
            {
                sapi.Event.RegisterCallback(_ =>
                {
                    t.Guard("the tick profiler", () =>
                    {
                        TickProfile p = doctor.Profile;
                        t.Check("the tick profiler finished with ticks", p.HasResult, "ticks " + p.Ticks + ", entries " + p.ByPath.Count + (p.Error != null ? ", " + p.Error : ""));
                        var (all, work) = p.PerTick();
                        t.Check("a tick's time was measured", all > 0, "all " + all.ToString("0.00") + " ms, work " + work.ToString("0.00") + " ms");
                        DoctorReport r = doctor.BuildPage(doctor.EvidenceNow(false), null, "en", Checks.TopicPerf, "");
                        string text = r.PlainText(sapi.World);
                        File.WriteAllText(Path.Combine(folder, "page-perf-profiled.txt"), text);
                        t.Check("the performance page shows the measured run", text.Contains("ms") && text.Contains("%"), null);
                        PlaceWatch places = doctor.Places;
                        t.Check("places: the clocks went round the game's own calls, and out again", places.Clocks >= 8 && !places.Running && places.Error == null && places.Result != null && places.LandAfter.TryGetValue(0, out int land) && land > 0
                            && !HarmonyLib.Harmony.GetAllPatchedMethods().Any(m => HarmonyLib.Harmony.GetPatchInfo(m)?.Transpilers.Any(p2 => p2.owner == "vintagedoctor.places") == true),
                            places.Clocks + " clocks, " + places.Error + "; " + string.Join(", ", (places.Result ?? new Dictionary<int, PlaceWatch.Cost>()).Select(kv => kv.Key + ": " + string.Join("/", kv.Value.Calls))));
                    });
                    t.Guard("the network", () =>
                    {
                        NetWatch n = doctor.Net;
                        t.Check("network: the traffic is sampled every second", n.Error == null && n.Seconds().Count >= 5, (n.Error ?? "") + " " + n.Seconds().Count + " seconds");
                        t.Check("network: the measured run finished, and the game's count by kind is off again", n.HasResult && !n.GameCounting && n.MeasureError == null, n.MeasureError);
                        DoctorReport r = doctor.BuildPage(doctor.EvidenceNow(false), null, "en", Checks.TopicNetwork, "");
                        string text = r.PlainText(sapi.World);
                        File.WriteAllText(Path.Combine(folder, "page-network-measured.txt"), text);
                        t.Check("network: the page shows the measured run and graphs", text.Contains("Measured over") && text.Contains("Last minute") && text.Contains("avg"), First(text, "Measured"));
                        t.Check("network: the page has the measure button and the perf page a button to it", text.Contains("fix doctor:netmeasure")
                            && doctor.BuildPage(doctor.EvidenceNow(false), null, "en", Checks.TopicPerf, "").PlainText(sapi.World).Contains("/doctor network"), null);
                    });
                    if (ci) t.Guard("what mods leave behind, sampled", () => LeakSamplesHealthy(t, doctor));
                    whatCameLater();
                    landThenFinish();
                }, 8000);
            }
            else sapi.Event.RegisterCallback(_ => { whatCameLater(); landThenFinish(); }, 4000);
            return string.Join("\n", t.Lines) + "\n" + t.Passed + " passed, " + t.Failed + " failed so far; the profiler's result follows in " + Anonymise.Short(Path.Combine(folder, "selftest.txt"));
        }

        static void Finish(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder)
        {
            string summary = "Self-test: " + t.Passed + " passed, " + t.Failed + " failed";
            try { File.WriteAllText(Path.Combine(folder, "selftest.txt"), string.Join("\n", t.Lines) + "\n" + summary + "\n"); }
            catch (Exception e) { sapi.Logger.Error("[vintagedoctor] Could not write the self-test's results: {0}", e.Message); }
            if (t.Failed == 0) sapi.Logger.Notification("[vintagedoctor self-test] {0}", summary);
            else sapi.Logger.Error("[vintagedoctor self-test] {0}: {1}", summary, string.Join(" | ", t.Lines.Where(l => l.StartsWith("FAIL", StringComparison.Ordinal)).Take(10)));
            // The console command, as an admin would type it (its text lands in the server's console).
            try { sapi.InjectConsole("/doctor"); sapi.InjectConsole("/doctor mods"); } catch (Exception e) { sapi.Logger.Warning("[vintagedoctor] /doctor from the console failed: {0}", e.Message); }
        }

        static void SmallThings(Run_ t)
        {
            string g = DoctorReport.Graph("Sent and received", "bytes", new double[] { 0, 1024, 2048 }, new double[] { 10, 20.5, 30 });
            var gm = DoctorReport.ActionToken.Match(g);
            var gv = DoctorReport.GraphValues(gm.Groups[2].Value);
            t.Check("graph: a token holds two lines of numbers and reads back", gm.Success && gm.Groups[1].Value == "graph" && gv.Count == 2 && gv[0].Count == 3 && gv[1][1] == 20.5, g);
            string gp = DoctorReport.Plain(null, g);
            t.Check("graph: written out, it is the newest, the average and the top of each line", gp == "Sent and received: 2.0 KB/s (avg 1.0 KB/s, top 2.0 KB/s) / 30 B/s (avg 20 B/s, top 30 B/s)", gp);
            t.Check("network: rates in B/s, KB/s, MB/s", DoctorReport.Rate(500) == "500 B/s" && DoctorReport.Rate(20 * 1024) == "20 KB/s" && DoctorReport.Rate(3 * 1024 * 1024) == "3.00 MB/s");
            t.Check("network: a lot is over 1.5 MB/s for each player for half a minute", Checks.NetHigh(4e6, 2, 60) && !Checks.NetHigh(2e6, 2, 60) && !Checks.NetHigh(4e6, 2, 10) && Checks.NetHigh(2e6, 0, 60));
            var secs = Enumerable.Range(0, 120).Select(i => new NetWatch.Second { SentTcp = i }).ToList();
            var pts = NetWatch.Points(secs, q => q.Sent, 60);
            t.Check("network: ten minutes put together into points for a graph", pts.Count == 60 && pts[0] == 0.5 && pts[59] == 118.5, string.Join(",", pts.Take(3)));
            t.Check("versions: 1.10.0 is newer than 1.9.2", Versions.Compare("1.10.0", "1.9.2") > 0);
            t.Check("versions: 1.0.0 is newer than 1.0.0-rc.1", Versions.Compare("1.0.0", "1.0.0-rc.1") > 0);
            t.Check("versions: rc.2 is newer than rc.1", Versions.Compare("1.0.0-rc.2", "1.0.0-rc.1") > 0);
            t.Check("versions: v1.2 equals 1.2.0", Versions.Compare("v1.2", "1.2.0") == 0);
            string anon = Anonymise.Line("from 203.0.113.9:42420 at /home/someone/data and C:\\Users\\Some One\\x, Version=1.2.3.4");
            t.Check("addresses and user folders are taken out", !anon.Contains("203.0.113.9") && !anon.Contains("someone") && anon.Contains("1.2.3.4"), anon);
            t.Check("messages that differ only in a code or a number count as one",
                LogScan.Normalise("Drink portion size 1 is greater than capacity 0.4 for bricks:mug-red") == LogScan.Normalise("Drink portion size 2 is greater than capacity 0.2 for bricks:mug-blue"));
            var r = new DoctorReport();
            r.Add(DoctorReport.OkMark + " fine", DoctorLineStyle.Check);
            r.Add(DoctorReport.ProblemMark + " bad " + DoctorReport.Fix('s', "doctor:x", "a|b{c}", "Do it"), DoctorLineStyle.Check);
            r.Add(DoctorReport.Open("mod", "carryon", "Carry On's page"), DoctorLineStyle.Text, 1);
            string plain = r.PlainText(null);
            t.Check("a page as text names the commands behind its buttons", plain.Contains("/doctor fix doctor:x a/b(c)") && plain.Contains("/doctor mod carryon"), plain.Replace("\n", " / "));
            t.Check("a page counts its problems", r.Problems == 1 && r.Warnings == 0);
            DoctorReport back = DoctorReport.FromPacket(r.ToPacket(7));
            t.Check("a page survives being sent", back.Lines.Count == r.Lines.Count && back.Lines[2].Indent == 1 && back.Lines[0].Style == DoctorLineStyle.Check && back.Lines[0].Section == null);
            r.Lines[0].Section = "carryon";
            r.Lines[1].Section = "carryon,game";
            r.SectionTitles["carryon"] = "Carry On 1.14.3";
            back = DoctorReport.FromPacket(r.ToPacket(8));
            r.About = "Carry On 1.14.3";
            t.Check("so does the mod a whole page is about", DoctorReport.FromPacket(r.ToPacket(9)).About == "Carry On 1.14.3" && back.About == null);
            t.Check("a card copied for a report names the versions, the mod and the page: the card's own section first, else what the page is about",
                DoctorReport.ReportHead("1.2", "1.22.8", null, "Vintage-E 1.29.20", "emc|values") == "Vintage Doctor 1.2, Vintage Story 1.22.8, about Vintage-E 1.29.20, page /doctor emc values"
                && DoctorReport.ReportHead("1.2", "1.22.8", "Carry On 1.14.3", null, "overview|") == "Vintage Doctor 1.2, Vintage Story 1.22.8, about Carry On 1.14.3"
                && DoctorReport.ReportHead("1.2", "1.22.8", "", null, "perf|") == "Vintage Doctor 1.2, Vintage Story 1.22.8, page /doctor perf");
            t.Check("so do the check-up's sections and their headings", back.Lines[0].Section == "carryon" && back.Lines[1].Section == "carryon,game" && back.Lines[2].Section == "" && back.SectionTitles["carryon"] == "Carry On 1.14.3");
            r.Add(DoctorReport.ProblemMark + " bad " + DoctorReport.Fix('s', "doctor:x", "a|b{c}", "Do it"), DoctorLineStyle.Check);
            t.Check("a card that is under two mods counts once", r.Problems == 1);

            t.Check("check-up: a card is filed under the mods its words name: a name as whole words, a log tag, a file of the mod's, and for a mod that wasn't loaded its bare id",
                Pages.Names("Carry On can't lift this", "carryon", "Carry On", true) && !Pages.Names("Carry Onwards", "carryon", "Carry On", true) && Pages.Names("[Error] [carryon] oops", "carryon", "Carry On", true)
                && Pages.Names("in carryon:patches/x.json", "carryon", "Carry On", true) && !Pages.Names("a carryon bag", "carryon", "Carry On", true) && Pages.Names("left out: configlib (needs vsimgui)", "configlib", null, false)
                && !Pages.Names("the Map is fine", "map", "Map", true));

            // The game's font can't be counted on for symbols: what is handed to it to draw has them written out.
            string marks = DoctorReport.OkMark + " fine\n" + DoctorReport.WarnMark + "\uFE0F careful\n" + DoctorReport.ProblemMark + " broken\n" + DoctorReport.InfoMark + " to know\n  " + DoctorReport.AdviceMark + " do this";
            string drawn = GameFont.Drawable(marks);
            t.Check("font: a page's marks are written in ordinary characters where the game draws them", drawn == "[ok] fine\n[!] careful\n[x] broken\n\u2022 to know\n  -> do this", drawn.Replace("\n", " / "));
            string symbols = GameFont.Drawable("Esc \u2192 Settings \u2190 back \u25B8 open \u25BE shut, a \u2264 b \u2260 c, \u2692 Fix it, 5\u202F000, done \uD83D\uDD27 here \u2B50");
            t.Check("font: arrows, triangles, signs and pictures too", symbols == "Esc -> Settings <- back > open v shut, a <= b != c, Fix it, 5 000, done here *", symbols);
            string plainWords = "Pr\u00FCfung \u00D7 3 \u00B7 \u2018quoted\u2019 \u2026 \u2013 \u2014 \u041F\u0440\u0438\u0432\u0435\u0442 \u65E5\u672C\u8A9E 50 \u00B0C";
            t.Check("font: letters of any language and ordinary punctuation are left alone", GameFont.Drawable(plainWords) == plainWords && GameFont.Drawable("") == "" && GameFont.Drawable(null) == "");
            string chat = VintageDoctorSystem.ChatSafe(DoctorReport.WarnMark + " <b>1 < 2</b> " + DoctorReport.AdviceMark + " go");
            t.Check("font: chat gets the same, with its own markup signs written out", chat == "[!] &lt;b&gt;1 &lt; 2&lt;/b&gt; -&gt; go", chat);
        }

        /// <summary>The part of a page under the heading that has <paramref name="heading"/> in it, up to the next heading.</summary>
        static string Under(string page, string heading)
        {
            var sb = new StringBuilder();
            bool inside = false;
            foreach (string line in page.Split('\n'))
            {
                if (line.StartsWith("== ", StringComparison.Ordinal)) { inside = line.IndexOf(heading, StringComparison.Ordinal) >= 0; continue; }
                if (inside) sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>The symbols the game's font may lack that are still in a text (none, after GameFont.Drawable).</summary>
        static string Undrawable(string text)
        {
            var found = new StringBuilder();
            foreach (char c in text ?? "")
            {
                bool symbol = (c >= '\u2190' && c <= '\u21FF') || (c >= '\u2300' && c <= '\u27BF') || (c >= '\u2B00' && c <= '\u2BFF') || (c >= '\uFE00' && c <= '\uFE0F') || char.IsSurrogate(c);
                if (symbol && found.ToString().IndexOf(c) < 0) found.Append(c);
            }
            return found.ToString();
        }

        static void LogReader(Run_ t, VintageDoctorSystem doctor)
        {
            LogScan log = LogScan.FromText(FixtureLog, doctor.Snapshot());
            t.Check("log: read without error", log.Error == null, log.Error);
            t.Check("log: the game version", log.GameVersion == "v1.22.7 (Stable)", log.GameVersion);
            t.Check("log: a mod left out for missing dependencies, with both reasons", log.Skipped.Count == 1 && log.Skipped[0].Mod == "needy" && log.Skipped[0].Needs.Count == 2
                && log.Skipped[0].Needs[0].dep == "somelib@1.2.0" && log.Skipped[0].Needs[1].why.StartsWith("Version mismatch"), log.Skipped.Count + " skipped");
            t.Check("log: a blocked mod", log.Blocked.Count == 1 && log.Blocked[0].StartsWith("badmod@1.0.0"), string.Join(";", log.Blocked));
            t.Check("log: a mod id installed twice", log.DuplicateIds.Count == 1 && log.DuplicateIds[0].StartsWith("twice"), string.Join(";", log.DuplicateIds));
            t.Check("log: mods found and disabled", log.ModsFound == 9 && log.ModsDisabled == 1, log.ModsFound + "/" + log.ModsDisabled);
            StartFailure crashy = log.StartFailures.FirstOrDefault(f => f.Mod == "crashy");
            t.Check("log: a mod that threw while starting, with its error, trace and system", crashy != null && crashy.Error.StartsWith("Method not found") && crashy.Stack.Count == 2 && crashy.Systems.Contains("Crashy.CrashySystem"),
                crashy == null ? "none" : crashy.Error + " / " + crashy.Stack.Count + " frames / " + string.Join(",", crashy.Systems));
            t.Check("log: a file that isn't a mod", log.StartFailures.Any(f => f.Mod == "broken.zip" && f.IsFile), string.Join(";", log.StartFailures.Select(f => f.Mod)));
            t.Check("log: failed JSON patches by mod", log.FailedPatches.TryGetValue("patchy", out int n) && n == 2, string.Join(";", log.FailedPatches.Select(kv => kv.Key + "=" + kv.Value)));
            t.Check("log: recipes naming things that don't exist, once each", log.Unresolved.TryGetValue("armory", out int u) && u == 1, string.Join(";", log.Unresolved.Select(kv => kv.Key + "=" + kv.Value)));
            t.Check("log: a patch for a mod that isn't installed is noted, not counted as failed", log.MissingTargets.TryGetValue("patchy", out List<string> compat) && compat.Count == 1
                && compat[0] == "selftestabsentmod:itemtypes/thing.json", string.Join(";", log.MissingTargets.Select(kv => kv.Key + "=" + string.Join(",", kv.Value))));
            t.Check("log: a patch for a file the game no longer has counts as failed", log.FailedPatches.TryGetValue("oldpatchy", out int old) && old == 1 && log.MissingTargets.ContainsKey("oldpatchy"));
            t.Check("log: blocks and items whose code is missing", log.MissingClasses.Count == 6 && log.MissingClasses.Contains(("block", "ghosty:machine-north", "GhostMachine"))
                && log.MissingClasses.Contains(("behavior", "ghosty:wand", "GhostGlow")) && log.MissingClasses.Contains(("behavior", "ghosty:machine-north", "GhostHum"))
                && log.MissingClasses.Contains(("behavior", "ghosty:machine-north", "GhostPower"))
                && log.MissingClasses.Contains(("entity", "ghosty:machine-north", "GhostMachineEntity")) && log.MissingClasses.Contains(("item", "ghosty:wand", "GhostWand")),
                string.Join(";", log.MissingClasses.Select(m => m.kind + " " + m.code + " " + m.className)));
            t.Check("log: files of a mod the game couldn't read, in the words of two game versions", log.BrokenTypes.TryGetValue("ghosty", out List<string> unread) && unread.Count == 2
                && unread[0] == "itemtypes/broken.json" && unread[1] == "recipes/grid/cutshort.json",
                string.Join(";", log.BrokenTypes.Select(kv => kv.Key + "=" + string.Join(",", kv.Value))));
            t.Check("log: blocks and items the game refused to add", log.FailedRegistrations.Count == 2 && log.FailedRegistrations.Contains(("item", "ghosty:wand"))
                && log.FailedRegistrations.Contains(("block", "ghosty:machine-north")), string.Join(";", log.FailedRegistrations.Select(r => r.kind + " " + r.code)));
            t.Check("log: code in a mod that calls itself a content mod", log.IgnoredCode.Count == 1 && log.IgnoredCode[0] == "ghosty", string.Join(";", log.IgnoredCode));
            t.Check("log: a slow tick", log.Overloads.Count == 1 && log.Overloads[0].ms == 2377);
            LogIssue drink = log.Issues.FirstOrDefault(i => i.Message.StartsWith("Drink portion"));
            t.Check("log: the same warning twice is one entry with a count", drink != null && drink.Count == 2 && !drink.Startup, drink?.Count.ToString());
            LogIssue nre = log.Issues.FirstOrDefault(i => i.Message.StartsWith("Exception: Object reference"));
            t.Check("log: an exception keeps its stack trace and count", nre != null && nre.Count == 2 && nre.Stack.Count == 2, nre == null ? "none" : nre.Count + "x, " + nre.Stack.Count + " frames");
            t.Check("log: start-up lines aren't counted as errors of their own", !log.Issues.Any(i => i.Message.Contains("Could not resolve") || i.Message.Contains("Patch 0")), log.Issues.Count + " issues");
            t.Check("an error is explained in plain words", WhyFor(doctor, "Method not found: 'Void X.Y()'") != null && WhyFor(doctor, "Could not load file or assembly 'A'") != null && WhyFor(doctor, "all is well") == null);
            t.Check("more errors explained: a name taken twice, a library for another system, a mod packed wrong",
                WhyFor(doctor, "System.ArgumentException: An item with the same key has already been added. Key: pump") == WhyFor(doctor, "Block class 'Pump' is already registered")
                && WhyFor(doctor, "System.DllNotFoundException: Unable to load shared library 'thing'") != null && WhyFor(doctor, "System.BadImageFormatException: Bad IL format.") != null
                && WhyFor(doctor, "Found multiple .dll files with ModSystems and/or ModInfo attributes") != null
                && WhyFor(doctor, "Please restart the game. The mod's .dll was already loaded and cannot be reloaded.") != null && WhyFor(doctor, "Block class 'Pump' is already registered") != null
                && WhyFor(doctor, "Attempted to register Item with code a:b, but an item with such code already exists. Must use a unique code") == WhyFor(doctor, "Block class 'Pump' is already registered"));
            var growing = new MemoryWatch();
            var steady = new MemoryWatch();
            for (int step = 0; step < 8; step++) { growing.Add(40 - step * 5, (1000L + step * 150) * 1024 * 1024); steady.Add(40 - step * 5, (1000L + step % 2 * 30) * 1024 * 1024); }
            var up = growing.Trend();
            var flat = steady.Trend();
            t.Check("memory that keeps growing is told from memory that is only large", up != null && flat != null && Checks.Leaking(up.Value.minutes, up.Value.was, up.Value.now)
                && !Checks.Leaking(flat.Value.minutes, flat.Value.was, flat.Value.now) && new MemoryWatch().Trend() == null,
                up == null ? "no trend" : up.Value.minutes + " min, " + up.Value.was / 1048576 + " to " + up.Value.now / 1048576 + " MB");

            // The same through the known-problem list and the ignore list.
            var known = new KnownProblems();
            known.Add(new KnownProblem { Id = "t:made-up", ModId = "tester", Match = "made-up problem number \\d+", IsRegex = true, Level = DoctorLevel.Problem, Title = "A made-up problem" });
            var ev = new Evidence { Side = EnumAppSide.Server, Mods = doctor.Snapshot(), Log = LogScan.FromText(FixtureLog, doctor.Snapshot()) };
            ev.Apply(known, new DoctorConfig { IgnoreLogMessages = new List<string> { "Drink portion" } });
            LogIssue made = ev.Log.Issues.FirstOrDefault(i => i.Message.Contains("made-up"));
            t.Check("a known problem is recognised by its pattern and counted against its mod", made?.Known != null && made.Known.Id == "t:made-up" && made.Mod == "tester", made?.Mod);
            t.Check("ignored messages are left out", !ev.Log.Issues.Any(i => i.Message.StartsWith("Drink portion")));
        }

        static string WhyFor(VintageDoctorSystem doctor, string message)
        {
            var x = new DoctorContext { Doctor = doctor, LanguageCode = "en" };
            return Checks.Why(x, message);
        }

        /// <summary>
        /// 1.13.0: the watch on a log that is being written (<see cref="LiveLog"/>), with the very lines a player sent
        /// in on 2026-12-05: Vintage Doors caught an error in its StabilityTick while they were joining, wrote it to
        /// the log, and the doctor said nothing because nobody had opened it since.
        /// </summary>
        static void LiveErrors(Run_ t, VintageDoctorSystem doctor, string folder)
        {
            string file = Path.Combine(folder, "live-main.log");
            const string head = "5.12.2026 02:00:00 [Notification] Server logger started.\n5.12.2026 02:00:01 [Notification] Game Version: v1.22.7 (Stable)\n";
            string[] doors =
            {
                "5.12.2026 02:01:41 [Error] [vintagedoors] System.NullReferenceException: Object reference not set to an instance of an object.",
                "   at Vintagestory.API.Common.Entities.Entity.GetBehavior[TEntityBehavior]()",
                "   at VintageDoors.StabilityTie.Apply(Entity entity, SystemTemporalStability system, Nullable`1 target, Boolean shelter)",
                "   at VintageDoors.DoorsServer.StabilityTick()",
                "   at VintageDoors.DoorsServer.Guard(Action a)"
            };
            const string other = "5.12.2026 02:02:10 [Error] [vintagedoors] System.InvalidOperationException: Sequence contains no elements\n"
                + "   at System.Linq.ThrowHelper.ThrowNoElementsException()\n   at VintageDoors.RiftTick.Run()\n";
            ModSnapshot mods = doctor.Snapshot();
            var known = new KnownProblems();
            var config = new DoctorConfig();
            File.WriteAllText(file, head);
            var live = new LiveLog(file);
            int Look() => live.Poll(mods, known, config, EnumAppSide.Server);

            int atStart = Look();
            // The error's first lines are in the file, the rest of its trace not yet.
            File.AppendAllText(file, doors[0] + "\n" + doors[1] + "\n");
            int half = Look();
            File.AppendAllText(file, string.Join("\n", doors.Skip(2)) + "\n");
            int justWritten = Look();
            int settled = Look();
            int again = Look();
            LiveError e = live.From(0).FirstOrDefault();
            t.Check("live: an error is taken when its trace is whole (the file has stopped growing), and once", atStart == 0 && half == 0 && justWritten == 0 && settled == 1 && again == 0 && live.Count == 1,
                atStart + "/" + half + "/" + justWritten + "/" + settled + "/" + again + ", " + live.Count + " kept");
            t.Check("live: whose it is, what, when, and where: the first place in the trace that isn't the game's own", e != null && e.Mod == "vintagedoors" && e.What == "NullReferenceException"
                && e.Where == "VintageDoors.StabilityTie.Apply" && e.Time == "02:01:41", e == null ? "none" : e.Mod + " | " + e.What + " | " + e.Where + " | " + e.Time);

            // With another line after it an error is whole already; the same kind again is not news; an error that is no exception is the check-up's.
            File.AppendAllText(file, other + "5.12.2026 02:02:11 [Notification] Saved the world\n");
            int followed = Look();
            File.AppendAllText(file, string.Join("\n", doors).Replace("02:01:41", "02:02:30") + "\n5.12.2026 02:02:31 [Error] [vintagedoors] Could not find the pocket of a player\n5.12.2026 02:02:32 [Notification] Saved the world\n");
            int sameAgain = Look();
            Look();
            LiveError second = live.From(1).FirstOrDefault();
            t.Check("live: an error followed by another line is taken at once; the same kind again and an error without an exception are not announced", followed == 1 && sameAgain == 0 && live.Count == 2
                && second != null && second.What == "InvalidOperationException" && second.Where == "VintageDoors.RiftTick.Run", followed + "/" + sameAgain + ", " + live.Count + " kept, " + second?.What + " in " + second?.Where);

            // What its author or the owner called harmless is not said in chat.
            var explained = new KnownProblems();
            explained.Add(new KnownProblem { Id = "selftest-live-harmless", ModId = "vintagedoors", Match = "Sequence contains no elements", Title = "Nothing to worry about", Level = DoctorLevel.Info });
            var quiet = new LiveLog(file);
            quiet.Poll(mods, explained, new DoctorConfig { IgnoreLogMessages = new List<string> { "NullReferenceException" } }, EnumAppSide.Server);
            quiet.Poll(mods, explained, new DoctorConfig { IgnoreLogMessages = new List<string> { "NullReferenceException" } }, EnumAppSide.Server);
            var warned = new KnownProblems();
            warned.Add(new KnownProblem { Id = "selftest-live-warning", ModId = "vintagedoors", Match = "Sequence contains no elements", Title = "Worth knowing", Level = DoctorLevel.Warning });
            var loud = new LiveLog(file);
            loud.Poll(mods, warned, config, EnumAppSide.Server);
            loud.Poll(mods, warned, config, EnumAppSide.Server);
            t.Check("live: an error explained as harmless, or on the owner's list of lines to ignore, is not announced; one explained as a warning is", quiet.Count == 0 && loud.Count == 2, quiet.Count + " / " + loud.Count);

            // The chat line.
            System.Func<string, string> name = id => id == "vintagedoors" ? "Vintage Doors" : id;
            string one = e == null ? "" : LiveLog.Notice(new[] { e }, "en", name, false);
            t.Check("live: the chat line for one error says which mod, when, what and where, and how to see and copy it",
                one == "[Vintage Doctor] Vintage Doors ran into an error at 02:01:41: NullReferenceException in VintageDoors.StabilityTie.Apply. Press Ctrl+Shift+D or type /doctor to see it. The card there has a button that copies it for the mod's author.", one);
            var three = new List<LiveError> { e ?? new LiveError(), second ?? new LiveError(), new LiveError { What = "KeyNotFoundException", Where = "Some.<>c.<Start>b__0", Time = "02:03:00" } };
            string many = LiveLog.Notice(three, "en", name, true);
            t.Check("live: several new errors are one line, counted by mod, and the last line a player gets says it is the last", many.Contains("3 new kinds of errors since 02:01:41: Vintage Doors (2), The game or a mod that couldn't be named (1).")
                && many.EndsWith("the check-up keeps count of them.") && LiveLog.Notice(new List<LiveError>(), "en", name, false) == null, many);
            string lone = VintageDoctorSystem.ChatSafe(LiveLog.Notice(new[] { three[2] }, "en", name, false));
            t.Check("live: a place with < and > in its name is written out for chat, which reads those as formatting", lone.Contains("KeyNotFoundException in Some.&lt;&gt;c.&lt;Start&gt;b__0") && lone.IndexOf('<') < 0 && lone.IndexOf('>') < 0, lone);
            t.Check("live: what and where from the line and its trace", LiveLog.WhatOf("Exception: Object reference not set to an instance of an object.") == "Object reference not set to an instance of an object."
                && LiveLog.WhatOf("[mymod] Could not save: System.IO.IOException: The disk is full") == "IOException"
                && LiveLog.WhereOf(new[] { "at Vintagestory.Server.ServerMain.Process()", "at System.Threading.Thread.StartCallback()" }) == "Vintagestory.Server.ServerMain.Process"
                && LiveLog.WhereOf(new string[0]) == null && LiveLog.WhereOf(null) == null,
                LiveLog.WhatOf("Exception: Object reference not set to an instance of an object.") + " | " + LiveLog.WhatOf("[mymod] Could not save: System.IO.IOException: The disk is full"));

            // A log that began anew under the same name (the game was started again) is read from its top.
            File.WriteAllText(file, head + "5.12.2026 03:00:00 [Error] [othermod] System.ArgumentException: Bad value\n   at OtherMod.Thing.Do()\n");
            Look();
            int afterNew = Look() + Look();
            t.Check("live: a log begun anew under the same name is read from its top", afterNew == 1 && live.Count == 3 && live.From(2)[0].Mod == "othermod" && live.From(2)[0].Where == "OtherMod.Thing.Do", afterNew + ", " + live.Count + " kept");
        }

        static void CrashReader(Run_ t)
        {
            CrashScan scan = CrashScan.FromText(FixtureCrash, null);
            t.Check("crash: two reports read", scan.Error == null && scan.Entries.Count == 2, scan.Error ?? scan.Entries.Count.ToString());
            if (scan.Entries.Count < 2) return;
            CrashEntry a = scan.Entries[0], b = scan.Entries[1];
            t.Check("crash: the mod the game named, and its version then", a.NamedMods.Count == 1 && a.NamedMods[0] == "crashy@0.9.0" && a.VersionAtCrash("crashy") == "0.9.0" && a.Culprits.First() == "crashy", string.Join(",", a.NamedMods));
            t.Check("crash: the error and its trace", a.ExceptionType == "System.NullReferenceException" && a.Message.StartsWith("Object reference") && a.Stack.Count == 2, a.ExceptionType + " / " + a.Stack.Count);
            t.Check("crash: the Harmony ids involved", a.HarmonyIds.Count == 1 && a.HarmonyIds[0] == "crashy.patches");
            t.Check("crash: when it happened is kept as written", a.When == "11/20/2026 9:15:01 PM", a.When);
            t.Check("crash: one with no mod named", b.NamedMods.Count == 0 && b.ExceptionType == "System.IO.FileNotFoundException" && b.LoadedMods.Count == 3, b.ExceptionType);
            t.Check("crash: the latest is the last in the file", scan.Latest == b);
            // A server's own report: the mod list is empty there.
            CrashScan server = CrashScan.FromText("Game Version: v1.22.7 (Stable)\n11/21/2026 05:56:18: Critical error occurred\nLoaded Mods: \nSystem.NullReferenceException: Object reference not set to an instance of an object.\n   at Vintagestory.API.Common.FrameProfilerUtil.End()\n", null);
            t.Check("crash: a server's report with an empty mod list", server.Entries.Count == 1 && server.Latest.ExceptionType == "System.NullReferenceException" && server.Latest.LoadedMods.Count == 0 && server.Latest.Stack.Count == 1,
                server.Latest?.ExceptionType + " / " + server.Latest?.Message);
        }

        static void WriteZip(string path, params (string name, string text)[] entries)
        {
            using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (name, text) in entries)
            {
                using Stream s = zip.CreateEntry(name).Open();
                byte[] bytes = Encoding.UTF8.GetBytes(text);
                s.Write(bytes, 0, bytes.Length);
            }
        }

        static string Info(string id, string version, string game = "1.22.0") =>
            "{ \"type\": \"content\", \"modid\": \"" + id + "\", \"name\": \"" + id + "\", \"version\": \"" + version + "\", \"dependencies\": { \"game\": \"" + game + "\", \"somelib\": \"1.0.0\" } }";

        /// <summary>
        /// One Mods folder under two names (the second a symbolic link to the first), which is what a player has whose
        /// data folder's Mods is a link to the game's own Mods folder: the folder is read once, no mod is counted twice,
        /// a mod the game loaded under the other name is still known as loaded, and moving "the older copies" never
        /// moves the only copy.
        /// </summary>
        static void LinkedFolders(Run_ t, string folder)
        {
            string real = Path.Combine(folder, "fixture-linked-real"), link = Path.Combine(folder, "fixture-linked-name"), backups = Path.Combine(folder, "fixture-linked-backups");
            Directory.CreateDirectory(real);
            WriteZip(Path.Combine(real, "one_1.0.0.zip"), ("modinfo.json", Info("one", "1.0.0")));
            WriteZip(Path.Combine(real, "pair_1.0.0.zip"), ("modinfo.json", Info("pair", "1.0.0")));
            WriteZip(Path.Combine(real, "pair_1.1.0.zip"), ("modinfo.json", Info("pair", "1.1.0")));
            try { Directory.CreateSymbolicLink(link, real); }
            catch (Exception e) { t.Skip("a Mods folder with two names", "no link could be made here: " + e.Message); Directory.Delete(real, true); return; }
            try
            {
                t.Check("linked: where a link really leads is found, and a plain folder is itself", string.Equals(FolderScan.Real(link), FolderScan.Real(real), StringComparison.Ordinal)
                    && string.Equals(FolderScan.Real(Path.Combine(link, "one_1.0.0.zip")), FolderScan.Real(Path.Combine(real, "one_1.0.0.zip")), StringComparison.Ordinal)
                    && FolderScan.Entry(Path.Combine(link, "one_1.0.0.zip")) == FolderScan.Entry(Path.Combine(real, "one_1.0.0.zip"))
                    && FolderScan.Entry(Path.Combine(real, "one_1.0.0.zip")) != FolderScan.Entry(Path.Combine(real, "pair_1.0.0.zip")),
                    FolderScan.Real(link) + " / " + FolderScan.Real(real));

                // The game loaded the mods under the link's name; the folder is listed under both names
                var mods = new ModSnapshot();
                mods.Mods.Add(new ModEntry { Id = "one", Version = "1.0.0", SourcePath = Path.Combine(link, "one_1.0.0.zip") });
                mods.Mods.Add(new ModEntry { Id = "pair", Version = "1.1.0", SourcePath = Path.Combine(link, "pair_1.1.0.zip") });
                foreach (string[] order in new[] { new[] { real, link }, new[] { link, real } })
                {
                    FolderScan scan = FolderScan.Read(order, mods);
                    var dups = scan.Duplicates();
                    string said = scan.Files.Count + " files in " + scan.Folders.Count + " folder(s), " + scan.SameFolders.Count + " same; twice: " + string.Join(",", dups.Select(d => d.id + " x" + d.copies.Count));
                    string which = order[0] == real ? "the folder first" : "the link first";
                    t.Check("linked: one folder under two names is read once (" + which + ")", scan.Folders.Count == 1 && scan.Files.Count == 3 && scan.SameFolders.Count == 1
                        && scan.SameFolders[0].folder == order[1] && scan.SameFolders[0].sameAs == order[0], said);
                    t.Check("linked: a mod there once isn't counted twice, a mod there twice is counted twice (" + which + ")", dups.Count == 1 && dups[0].id == "pair" && dups[0].copies.Count == 2
                        && dups[0].copies[0].Version == "1.1.0", said);
                    t.Check("linked: a mod the game loaded under the folder's other name is known as loaded (" + which + ")",
                        scan.Files.Count(f => f.Loaded) == 2 && scan.Files.Any(f => f.Name == "one_1.0.0.zip" && f.Loaded) && scan.Files.Any(f => f.Name == "pair_1.0.0.zip" && !f.Loaded),
                        string.Join(",", scan.Files.Where(f => f.Loaded).Select(f => f.Name)));
                }

                // What the fix does when it is handed one file under two names all the same (the reading above no longer
                // does that, but nothing may be lost if it ever comes about another way): nothing is moved.
                ModFile viaReal = FolderScan.Look(Path.Combine(real, "one_1.0.0.zip")), viaLink = FolderScan.Look(Path.Combine(link, "one_1.0.0.zip"));
                var same = new List<string>();
                var moved = FolderScan.MoveOlderCopies(new List<ModFile> { viaLink, viaReal }, backups, same);
                t.Check("linked fix: one file under two names is not moved away", moved.Count == 0 && same.Count == 1 && File.Exists(Path.Combine(real, "one_1.0.0.zip"))
                    && (!Directory.Exists(backups) || Directory.GetFileSystemEntries(backups).Length == 0), moved.Count + " moved, " + same.Count + " the same");

                // And the real thing still works: the older of two real copies is moved, the newer stays
                FolderScan again = FolderScan.Read(new[] { link, real }, mods);
                var pair = again.Duplicates().First(d => d.id == "pair");
                same.Clear();
                moved = FolderScan.MoveOlderCopies(pair.copies, backups, same);
                t.Check("linked fix: of two real copies the older is moved to the backups, through the link too", moved.Count == 1 && moved[0] == "pair_1.0.0.zip" && same.Count == 0
                    && File.Exists(Path.Combine(real, "pair_1.1.0.zip")) && !File.Exists(Path.Combine(real, "pair_1.0.0.zip")) && File.Exists(Path.Combine(backups, "pair_1.0.0.zip")),
                    string.Join(",", moved) + " moved, " + same.Count + " the same");
            }
            finally
            {
                // Nothing of this is kept: a link among the results would point at a folder that is gone
                try { Directory.Delete(link); } catch { }
                try { Directory.Delete(real, true); } catch { }
                try { if (Directory.Exists(backups)) Directory.Delete(backups, true); } catch { }
            }
        }

        static void ModsFolder(Run_ t, string folder)
        {
            string mods = Path.Combine(folder, "fixture-mods"), backups = Path.Combine(folder, "fixture-backups");
            Directory.CreateDirectory(mods);
            WriteZip(Path.Combine(mods, "good_1.0.0.zip"), ("modinfo.json", Info("good", "1.0.0")), ("assets/good/lang/en.json", "{}"));
            WriteZip(Path.Combine(mods, "backslash.zip"), ("modinfo.json", Info("backslash", "1.0.0")), ("assets\\backslash\\lang\\en.json", "{}"));
            WriteZip(Path.Combine(mods, "nested.zip"), ("Nested-main/modinfo.json", Info("nested", "2.0.0")), ("Nested-main/assets/nested/lang/en.json", "{}"));
            WriteZip(Path.Combine(mods, "notamod.zip"), ("readme.txt", "hello"));
            WriteZip(Path.Combine(mods, "source.zip"), ("Thing.csproj", "<Project/>"), ("src/Thing.cs", "class Thing {}"));
            WriteZip(Path.Combine(mods, "twice_1.0.0.zip"), ("modinfo.json", Info("twice", "1.0.0")));
            WriteZip(Path.Combine(mods, "twice_1.10.0.zip"), ("modinfo.json", Info("twice", "1.10.0")));
            WriteZip(Path.Combine(mods, "future.zip"), ("modinfo.json", Info("future", "1.0.0", "9.0.0")));
            WriteZip(Path.Combine(mods, "badinfo.zip"), ("modinfo.json", "{ \"modid\": \"badinfo\", "));
            WriteZip(Path.Combine(folder, "inner-real.zip"), ("modinfo.json", Info("wrapped", "1.0.0")));
            using (ZipArchive outer = ZipFile.Open(Path.Combine(mods, "wrapped-download.zip"), ZipArchiveMode.Create)) outer.CreateEntryFromFile(Path.Combine(folder, "inner-real.zip"), "wrapped_1.0.0.zip");
            File.WriteAllBytes(Path.Combine(mods, "corrupt.zip"), Encoding.ASCII.GetBytes("this is not a zip file at all, just some text pretending"));
            File.WriteAllText(Path.Combine(mods, "packed.rar"), "x");
            File.WriteAllText(Path.Combine(mods, "half.zip.crdownload"), "x");
            File.WriteAllText(Path.Combine(mods, "notes.txt"), "x");
            Directory.CreateDirectory(Path.Combine(mods, "foldermod"));
            File.WriteAllText(Path.Combine(mods, "foldermod", "modinfo.json"), Info("foldermod", "0.1.0"));
            Directory.CreateDirectory(Path.Combine(mods, "foldermod", "assets", "game", "recipes", "grid"));
            File.WriteAllText(Path.Combine(mods, "foldermod", "assets", "game", "recipes", "grid", "x.json"), "[]");
            WriteZip(Path.Combine(mods, "libs_1.0.0.zip"), ("modinfo.json", Info("libs", "1.0.0")), ("libs.dll", "not really code"), ("0Harmony.dll", "not really code"), ("native/thing.dll", "x"),
                ("assets/libs/itemtypes/thing.json", "{}"), ("assets/libs/lang/en.json", "{}"), ("assets/game/recipes/grid/x.json", "[]"), ("assets/game/lang/en.json", "{}"),
                ("assets/game/textures/block/z.png", "x"), ("assets/othermod/itemtypes/y.json", "{}"));
            WriteZip(Path.Combine(mods, "stray.zip"), ("modinfo.json", Info("stray", "1.0.0")), ("lib/Helper.dll", "not really code"));

            FolderScan scan = FolderScan.Read(new[] { mods }, null);
            ModFile F(string name) => scan.Files.FirstOrDefault(f => f.Name == name);
            t.Check("folder: every mod file found, a text file left alone", scan.Files.Count == 16 && F("notes.txt") == null, scan.Files.Count + ": " + string.Join(",", scan.Files.Select(f => f.Name)));
            t.Check("folder: a good zip", F("good_1.0.0.zip") is ModFile g && !g.Broken && g.ModId == "good" && g.Version == "1.0.0" && g.GameDep == "1.22.0" && g.Deps.Count == 1);
            t.Check("folder: backslashes in file names", F("backslash.zip")?.Backslashes == true);
            t.Check("folder: modinfo one folder down", F("nested.zip")?.NestedFolder == "Nested-main" && F("nested.zip").ModId == "nested");
            t.Check("folder: a zip that isn't a mod", F("notamod.zip")?.NoModInfo == true && F("notamod.zip").SourceCode == false);
            t.Check("folder: source code instead of a release", F("source.zip")?.SourceCode == true);
            t.Check("folder: a broken modinfo.json", F("badinfo.zip")?.ModInfoError != null);
            t.Check("folder: a zip inside a zip", F("wrapped-download.zip")?.InnerZip == "wrapped_1.0.0.zip");
            t.Check("folder: a damaged zip", F("corrupt.zip")?.ReadError != null);
            t.Check("folder: an archive the game can't read, and a download that didn't finish", F("packed.rar")?.Kind == "archive" && F("half.zip.crdownload")?.Kind == "partial");
            t.Check("folder: a mod in a folder", F("foldermod")?.Kind == "folder" && F("foldermod").ModId == "foldermod");
            ModFile libs = F("libs_1.0.0.zip");
            t.Check("folder: what a mod brings: its libraries, its own files, and what it puts into the game's and other mods' folders", libs != null && !libs.Broken
                && libs.Dlls.Count == 2 && libs.Dlls.Contains("0Harmony.dll") && libs.OwnData.Count == 1 && libs.OwnData.Contains("itemtypes/thing.json")
                && libs.ForeignAssets.Count == 3 && libs.ForeignAssets.Contains("game:recipes/grid/x.json") && libs.ForeignAssets.Contains("othermod:itemtypes/y.json")
                && libs.ForeignAssets.Contains("game:textures/block/z.png") && libs.Misplaced.Count == 0,
                libs == null ? "not found" : string.Join(",", libs.Dlls) + " / " + string.Join(",", libs.OwnData) + " / " + string.Join(",", libs.ForeignAssets) + " / " + string.Join(",", libs.Misplaced));
            t.Check("folder: the same for a mod kept as a folder", F("foldermod").ForeignAssets.Count == 1 && F("foldermod").ForeignAssets[0] == "game:recipes/grid/x.json", string.Join(",", F("foldermod").ForeignAssets));
            t.Check("folder: a .dll in a subfolder, which the game refuses to load", F("stray.zip") is ModFile stray && stray.Broken && stray.Misplaced.Count == 1 && stray.Misplaced[0] == "lib/Helper.dll");
            var dups = scan.Duplicates();
            t.Check("folder: a mod installed twice, newest first", dups.Count == 1 && dups[0].id == "twice" && dups[0].copies[0].Version == "1.10.0", dups.Count + " duplicates");
            t.Check("folder: reading a damaged zip to the end fails, a good one doesn't", FolderScan.TestZip(Path.Combine(mods, "good_1.0.0.zip")) == null && FolderScan.TestZip(Path.Combine(mods, "corrupt.zip")) != null);
            ZipHealth.Test(scan.Files, -1);
            t.Check("folder: every zip that opens is read to its end as part of the look, and the whole ones pass", F("good_1.0.0.zip") is ModFile whole && whole.Tested && whole.Damage == null
                && scan.Files.Where(f => f.Kind == "zip" && f.ReadError == null).All(f => f.Tested) && !(F("corrupt.zip")?.Tested ?? true));

            int changed = FolderScan.Repack(Path.Combine(mods, "backslash.zip"), backups, out string backup1);
            ModFile fixedSlash = FolderScan.Look(Path.Combine(mods, "backslash.zip"));
            t.Check("fix: backslashes repacked, the original kept", changed == 1 && fixedSlash != null && !fixedSlash.Backslashes && !fixedSlash.Broken && fixedSlash.Entries == 2 && File.Exists(backup1), "changed " + changed);
            FolderScan.Repack(Path.Combine(mods, "nested.zip"), backups, out string backup2);
            ModFile fixedNested = FolderScan.Look(Path.Combine(mods, "nested.zip"));
            t.Check("fix: the outer folder taken away, the original kept", fixedNested != null && fixedNested.NestedFolder == null && !fixedNested.NoModInfo && fixedNested.ModId == "nested" && File.Exists(backup2));
            int dropped = FolderScan.Repack(Path.Combine(mods, "libs_1.0.0.zip"), backups, out string backup3, n => n == "0Harmony.dll");
            ModFile stripped = FolderScan.Look(Path.Combine(mods, "libs_1.0.0.zip"));
            t.Check("fix: a library the game already has taken out of a mod, the rest and the original kept", dropped == 1 && stripped != null && !stripped.Broken && stripped.Dlls.Count == 1
                && stripped.Dlls[0] == "libs.dll" && stripped.ForeignAssets.Count == 3 && stripped.Entries == 9 && File.Exists(backup3), "dropped " + dropped + ", " + stripped?.Entries + " entries");
            bool refused = false;
            try { FolderScan.Repack(Path.Combine(mods, "notamod.zip"), backups, out _); } catch (InvalidOperationException) { refused = true; }
            t.Check("fix: a zip that can't be made right is left as it was", refused && File.Exists(Path.Combine(mods, "notamod.zip")) && !File.Exists(Path.Combine(mods, "notamod.zip.doctor-tmp")));
            string moved = FolderScan.MoveAside(Path.Combine(mods, "corrupt.zip"), backups);
            string movedFolder = FolderScan.MoveAside(Path.Combine(mods, "foldermod"), backups);
            t.Check("fix: a file and a folder moved aside, not deleted", File.Exists(moved) && !File.Exists(Path.Combine(mods, "corrupt.zip")) && Directory.Exists(movedFolder) && !Directory.Exists(Path.Combine(mods, "foldermod")));
            string again = FolderScan.MoveAside(Path.Combine(mods, "packed.rar"), backups);
            File.WriteAllText(Path.Combine(mods, "packed.rar"), "y");
            string again2 = FolderScan.MoveAside(Path.Combine(mods, "packed.rar"), backups);
            t.Check("fix: a second file of the same name doesn't overwrite the first backup", again != again2 && File.Exists(again) && File.Exists(again2));
        }

        static void ConfigFiles(Run_ t, string folder)
        {
            string dir = Path.Combine(folder, "fixture-config");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "good.json"), "{ // a comment, as the game allows\n  \"a\": 1, \"b\": [1, 2, 3] }");
            File.WriteAllText(Path.Combine(dir, "broken.json"), "{ \"a\": 1,\n  \"b\": [1, 2,\n}");
            File.WriteAllText(Path.Combine(dir, "cutshort.json"), "{ \"a\": 1, \"b\": ");
            File.WriteAllText(Path.Combine(dir, "empty.json"), "");
            File.WriteAllBytes(Path.Combine(dir, "zeros.json"), new byte[64]);
            ConfigFile good = ConfigScan.Check(Path.Combine(dir, "good.json")), broken = ConfigScan.Check(Path.Combine(dir, "broken.json")),
                empty = ConfigScan.Check(Path.Combine(dir, "empty.json")), zeros = ConfigScan.Check(Path.Combine(dir, "zeros.json"));
            t.Check("config: a good file with a comment passes", !good.Bad, good.Error);
            t.Check("config: a broken file fails with where", broken.Error != null && broken.Error.Contains("line"), broken.Error);
            t.Check("config: an empty file and one full of zeros", empty.Empty && zeros.Empty);
            t.Check("config: a file cut short fails", ConfigScan.Check(Path.Combine(dir, "cutshort.json")).Error != null);
            ConfigScan scan = ConfigScan.Read(dir, dir, null, new[] { new KeyValuePair<string, string>("good.json", "ownermod") });
            t.Check("config: a folder is read, and a declared owner kept", scan.Files.Count == 5 && scan.Files.First(f => f.Name == "good.json").Mod == "ownermod", scan.Files.Count + " files");
        }

        static void KnownJson(Run_ t)
        {
            var known = new KnownProblems();
            JObject root = JObject.Parse(@"{
              ""knownProblems"": [
                { ""id"": ""old"", ""match"": ""config is outdated"", ""level"": ""warning"", ""title"": ""The config is from an older version"", ""explain"": ""why"", ""advice"": ""do"",
                  ""fix"": { ""type"": ""resetConfig"", ""file"": ""mymod.json"", ""label"": ""Start it afresh"" } },
                { ""id"": ""rx"", ""match"": ""pump \\d+ jammed"", ""regex"": true, ""level"": ""problem"", ""title"": ""A pump jammed"", ""side"": ""server"",
                  ""fix"": { ""type"": ""command"", ""command"": ""/mymod unjam"" } },
                { ""match"": ""no title here"" },
                { ""id"": ""bad"", ""match"": ""x"", ""title"": ""y"", ""fix"": { ""type"": ""format-disk"" } }
              ],
              ""conflicts"": [ { ""with"": ""othermod"", ""level"": ""problem"", ""why"": ""both replace the firepit"" } ],
              ""recommends"": [ { ""mod"": ""helper"", ""why"": ""nicer"" } ],
              ""configFiles"": [ ""mymod.json"", ""mymod/extra.json"" ]
            }");
            List<JsonFix> fixes = known.LoadJson("mymod", "test.json", root);
            t.Check("json: known problems read, the incomplete one refused", known.Count == 3 && known.LoadErrors.Count == 2, known.Count + " read, errors: " + string.Join(" | ", known.LoadErrors));
            t.Check("json: fixes read, an unknown kind refused", fixes.Count == 2 && fixes[0].Type == "resetconfig" && fixes[0].File == "mymod.json" && fixes[1].Type == "command" && fixes[1].Command == "/mymod unjam", fixes.Count.ToString());
            t.Check("json: conflicts, recommendations and config files", known.Conflicts.Count == 1 && known.Conflicts[0].other == "othermod" && known.Conflicts[0].level == DoctorLevel.Problem
                && known.Recommends.Count == 1 && known.ConfigOwners.Count == 2 && known.ConfigOwners["mymod/extra.json"] == "mymod");
            var issue = new LogIssue { Level = "Error", Message = "[mymod] pump 12 jammed" };
            t.Check("json: a pattern matches on its side only", known.Match(issue, EnumAppSide.Server)?.Id == "mymod:rx" && known.Match(issue, EnumAppSide.Client) == null);
        }

        static void Api(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi)
        {
            IDoctorApi api = DoctorApi.Get(sapi);
            t.Check("api: other mods can find the doctor", api != null && api.ApiVersion == 5 && api.DoctorVersion == doctor.DoctorVersion);
            if (api == null) return;
            const string me = "doctorselftest";
            bool fixRan = false;
            api.RegisterCheck(new DoctorCheck(me, me + ":pipes", ctx =>
            {
                ctx.Warn("3 pipes aren't connected");
                ctx.Detail("at 10 5 10");
                ctx.Explain("pipes need a neighbour");
                ctx.Advice("connect them");
                ctx.FixButton(me + ":reconnect", "all", "Reconnect them");
                ctx.Ok("pumps are fine");
            }));
            api.RegisterCheck(new DoctorCheck(me, me + ":slow", ctx => ctx.Info("a deeper look")) { Deep = true });
            api.RegisterCheck(new DoctorCheck(me, me + ":throws", ctx => throw new InvalidOperationException("the check's own bug")));
            api.RegisterFix(new DoctorFix(me, me + ":reconnect", ctx => { fixRan = true; return ctx.Argument == "all" ? "Reconnected 3 pipes" : ctx.Failed("which?"); }));
            api.RegisterTopic(new DoctorTopic(me, "selftest-pipes", "My pipes aren't moving anything", ctx => ctx.Ok("page built with " + ctx.Argument)));
            api.RegisterKnownProblem(new KnownProblem { Id = me + ":known", ModId = me, Match = "pipe network overflow", Title = "The pipe network overflowed" });
            api.ReportIncident(me, DoctorLevel.Warning, "A pump jammed", "at 1 2 3");
            api.ReportIncident(me, DoctorLevel.Warning, "A pump jammed", "at 4 5 6");
            busTest = true;
            EventBusListenerDelegate collect = (string name, ref EnumHandling handling, IAttribute data) =>
            {
                if (!busTest || !(data is ITreeAttribute tree) || !(tree["results"] is ITreeAttribute results)) return;
                ITreeAttribute r = results.GetOrAddTreeAttribute("busmod:tanks");
                r.SetString("level", "warning");
                r.SetString("title", "2 tanks are leaking");
                r.SetString("details", "tank at 1 1 1\ntank at 2 2 2");
                r.SetString("fix", "busmod:seal");
                r.SetString("fixLabel", "Seal them");
            };
            EventBusListenerDelegate busFix = (string name, ref EnumHandling handling, IAttribute data) =>
            {
                if (busTest && data is ITreeAttribute tree && tree.GetString("id") == "busmod:seal") tree.SetString("result", "Sealed 2 tanks");
            };
            sapi.Event.RegisterEventBusListener(collect, 0.5, VintageDoctorSystem.CollectEvent);
            sapi.Event.RegisterEventBusListener(busFix, 0.5, VintageDoctorSystem.FixEvent);

            Evidence ev = doctor.EvidenceNow(false);
            string overview = doctor.BuildPage(ev, null, "en", Pages.Overview, "").PlainText(sapi.World);
            t.Check("api: a registered check shows in the check-up with its details and fix", overview.Contains("3 pipes aren't connected") && overview.Contains("at 10 5 10") && overview.Contains("/doctor fix " + me + ":reconnect all")
                && overview.Contains("pumps are fine"), null);
            t.Check("api: a check marked Deep runs in the check-up like any other (there is no second, slower round since 1.3.0)", overview.Contains("a deeper look") && Pages.Canonical("deep") == Pages.Overview);
            t.Check("api: a check that throws is reported, and the rest still runs", overview.Contains("the check's own bug") && overview.Contains("A pump jammed"));
            t.Check("api: an incident reported twice is shown once with a count", overview.Contains("A pump jammed (×2)"));
            t.Check("api: findings handed over on the event bus show too", overview.Contains("2 tanks are leaking") && overview.Contains("tank at 2 2 2") && overview.Contains("/doctor fix bus:busmod:seal"));
            string outcome = doctor.RunFix(me + ":reconnect", "all", null, "en", ev);
            t.Check("api: a registered fix runs and reports", fixRan && outcome == "Reconnected 3 pipes", outcome);
            t.Check("api: a fix can say it failed", doctor.RunFix(me + ":reconnect", "", null, "en", ev).StartsWith(DoctorReport.WarnMark));
            t.Check("api: an unknown fix is refused", doctor.RunFix("nobody:nothing", "", null, "en", ev).StartsWith(DoctorReport.WarnMark));
            t.Check("api: a fix over the event bus runs", doctor.RunFix("bus:busmod:seal", "", null, "en", ev) == "Sealed 2 tanks");
            t.Check("api: a fix nobody answers on the event bus is reported", doctor.RunFix("bus:busmod:other", "", null, "en", ev).StartsWith(DoctorReport.WarnMark));
            string topic = doctor.BuildPage(ev, null, "en", "selftest-pipes", "north").PlainText(sapi.World);
            t.Check("api: a registered page opens with its argument", topic.Contains("page built with north") && topic.Contains("My pipes aren't moving anything"), topic.Replace("\n", " / "));
            bool refused = false;
            try { api.RegisterTopic(new DoctorTopic(me, "crash", "x", ctx => { })); } catch (ArgumentException) { refused = true; }
            t.Check("api: a page can't take one of the doctor's own names", refused);
            // The check-up as it is shown: the game's section first, then one for each mod, with that mod's cards and the buttons it added.
            DoctorReport half = doctor.BuildPage(ev, null, "en", Pages.Overview, "");
            DoctorReport whole = doctor.CheckUp(half, ev, null, "en");
            string shown = whole.PlainText(sapi.World);
            File.WriteAllText(Path.Combine(doctor.DataFolder, "selftest", "checkup-by-mod.txt"), shown);
            string mine = Under(shown, me), game = Under(shown, "The game (Vintage Story");
            t.Check("check-up: every card has a section, and after the first sentence the page begins with the game's", half.Lines.All(l => l.Section != null) && string.Join("\n", shown.Split('\n').Skip(1)).TrimStart().StartsWith("== The game (Vintage Story " + GameVersion.ShortGameVersion + ") =="),
                First(shown, "=="));
            t.Check("check-up: a mod's cards are under that mod's heading, not the game's", mine.Contains("3 pipes aren't connected") && mine.Contains("pumps are fine") && mine.Contains("A pump jammed") && !game.Contains("3 pipes aren't connected"),
                mine.Replace("\n", " / "));
            t.Check("check-up: findings handed over on the event bus are under their mod too", whole.Lines.Any(l => l.Section == me && l.Style == DoctorLineStyle.Check) && Under(shown, "busmod").Contains("2 tanks are leaking"),
                Under(shown, "busmod").Replace("\n", " / "));
            t.Check("check-up: a page a mod added is a button in that mod's section", mine.Contains("My pipes aren't moving anything (/doctor selftest-pipes)") && !game.Contains("selftest-pipes"));
            t.Check("check-up: the doctor's own pages are buttons in the game's section", game.Contains("/doctor crash") && game.Contains("/doctor bugreport") && !mine.Contains("/doctor crash"));
            t.Check("check-up: every line that is shown is in one section, so the window can show one mod alone",
                whole.Lines.Where(l => l.Style == DoctorLineStyle.Check || l.Style == DoctorLineStyle.Heading).All(l => !string.IsNullOrEmpty(l.Section) && l.Section.IndexOf(',') < 0),
                string.Join(" | ", whole.Lines.Where(l => (l.Style == DoctorLineStyle.Check || l.Style == DoctorLineStyle.Heading) && (string.IsNullOrEmpty(l.Section) || l.Section.IndexOf(',') >= 0)).Select(l => l.Text).Take(3)));
            // Two halves, as a player's game puts its own and the server's together.
            DoctorReport other = DoctorReport.FromPacket(half.ToPacket(1));
            other.Lines.Add(new DoctorLine { Text = DoctorReport.WarnMark + " only the server saw this", Style = DoctorLineStyle.Check, Section = DoctorReport.GameSection });
            var both = new DoctorReport();
            var bothX = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Topic = Pages.Overview, Ev = ev, R = both };
            Pages.Arrange(bothX, new List<(DoctorReport half, string note)> { (half, null), (other, "On the server:") }, null, true, false);
            string merged = both.PlainText(sapi.World);
            int noteAt = merged.IndexOf("On the server:", StringComparison.Ordinal), onlyAt = merged.IndexOf("only the server saw this", StringComparison.Ordinal);
            t.Check("check-up: two halves make one list: what both found alike is said once, and what only the server found comes under a line saying so",
                both.Lines.Count(l => l.Text == "On the server:") == 1 && noteAt > 0 && onlyAt > noteAt && both.Lines.First(l => l.Text == "On the server:").Style == DoctorLineStyle.Text
                && both.Lines.Where(l => l.Style == DoctorLineStyle.Check).GroupBy(l => l.Section + "|" + l.Text).All(g => g.Count() == 1) && both.Lines.Count(l => l.Style == DoctorLineStyle.Check) == whole.Lines.Count(l => l.Style == DoctorLineStyle.Check) + 1,
                both.Lines.Count(l => l.Style == DoctorLineStyle.Check) + " cards from two halves, " + whole.Lines.Count(l => l.Style == DoctorLineStyle.Check) + " from one; the note at " + noteAt + ", the server's card at " + onlyAt);
            // (above it all stands the one sentence)
            string below = shown.Substring(shown.IndexOf('\n') + 1).TrimStart();
            int gameAt = below.IndexOf("== The game (", StringComparison.Ordinal), mineAt = below.IndexOf(me, StringComparison.Ordinal), restAt = below.IndexOf("== The other mods ==", StringComparison.Ordinal);
            t.Check("check-up: the game first, then the mods with something to say, then the rest in one card", gameAt == 0 && mineAt > gameAt && (restAt < 0 || restAt > mineAt), gameAt + ", " + mineAt + ", " + restAt);
            t.Check("check-up: nothing in it needs a character the game's font may lack once it is made drawable", Undrawable(GameFont.Drawable(shown)).Length == 0, Undrawable(GameFont.Drawable(shown)));
            t.Check("check-up: a check that found nothing says so too", (shown.Contains("no two mods replacing the same thing") || shown.Contains("replaced or removed by more than one mod"))
                && (shown.Contains("have names") || shown.Contains("instead of a name")), First(shown, "names") + " / " + First(shown, "replac"));
            LogIssue issue = new LogIssue { Level = "Error", Message = "pipe network overflow in sector 7" };
            t.Check("api: a registered known problem matches", doctor.Known.Match(issue, EnumAppSide.Server)?.Id == me + ":known");
            api.Unregister(me);
            busTest = false;
            string after = doctor.BuildPage(ev, null, "en", Pages.Overview, "").PlainText(sapi.World);
            t.Check("api: unregistering takes everything of that mod away", !after.Contains("3 pipes aren't connected") && !after.Contains("A pump jammed") && doctor.TopicFor("selftest-pipes") == null
                && doctor.Known.Match(issue, EnumAppSide.Server) == null);
        }

        static bool guestTest;

        /// <summary>
        /// A mod as a guest (1.2.0): pages it writes itself over the event bus, now or later, fixes that finish later,
        /// what its copy on the player's game sends along, cards on the pages about one thing, opening the window.
        /// The "later" cases are delivered by the test itself here; the example mod does it through real game ticks.
        /// </summary>
        static void Guests(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi)
        {
            IDoctorApi api = DoctorApi.Get(sapi);
            if (api == null) { t.Check("guests: the doctor is there", false); return; }
            const string me = "guestmod";
            guestTest = true;
            string askedFacts = null, askedHeld = null, askedAbout = null, laterRequest = null;

            void Fill(ITreeAttribute tree, string last)
            {
                tree["texts"] = new StringArrayAttribute(new[]
                {
                    "Guest notes", DoctorReport.WarnMark + " 1 note is unread", "note 7",
                    "{{fix|guestmod:read|7|Read it}} {{fix|c:bus:guestmod:show|7|Show it}} {{open|guest-notes|all|All notes}}", last
                });
                tree.SetBytes("styles", new byte[] { 1, 5, 3, 0, 3 });
                tree.SetBytes("indents", new byte[] { 0, 0, 1, 1, 0 });
            }
            EventBusListenerDelegate topics = (string name, ref EnumHandling handling, IAttribute data) =>
            {
                if (!guestTest || !(data is ITreeAttribute tree)) return;
                ITreeAttribute list = tree.GetOrAddTreeAttribute("topics");
                ITreeAttribute notes = list.GetOrAddTreeAttribute("guest-notes");
                notes.SetString("mod", me);
                notes.SetString("question", "My guest notes are missing");
                notes.SetBool("ownHeadings", true);
                list.GetOrAddTreeAttribute("crash").SetString("question", "a name the doctor uses itself");
                // A question given as a lang key is shown in the asker's language.
                list.GetOrAddTreeAttribute("guest-keyed").SetString("question", "vintagedoctor:q-crash");
            };
            EventBusListenerDelegate page = (string name, ref EnumHandling handling, IAttribute data) =>
            {
                if (!guestTest || !(data is ITreeAttribute tree) || tree.GetString("topic") != "guest-notes") return;
                byte[] sent = (tree["clientfacts"] as ITreeAttribute)?.GetBytes(me, null);
                askedFacts = sent == null ? null : Encoding.UTF8.GetString(sent);
                askedHeld = tree.GetString("heldCode");
                if (tree.GetString("argument") == "slow")
                {
                    laterRequest = tree.GetString("request");
                    tree.SetBool("later", true);
                    tree.SetInt("seconds", 30);
                    return;
                }
                Fill(tree, "argument: " + tree.GetString("argument"));
            };
            EventBusListenerDelegate fix = (string name, ref EnumHandling handling, IAttribute data) =>
            {
                if (!guestTest || !(data is ITreeAttribute tree)) return;
                string id = tree.GetString("id");
                if (id == "guestmod:read") tree.SetString("result", "Read note " + tree.GetString("argument"));
                if (id == "guestmod:slowread") { laterRequest = tree.GetString("request"); tree.SetBool("later", true); }
            };
            EventBusListenerDelegate about = (string name, ref EnumHandling handling, IAttribute data) =>
            {
                if (!guestTest || !(data is ITreeAttribute tree) || !(tree["results"] is ITreeAttribute results)) return;
                askedAbout = tree.GetString("topic") + " " + tree.GetString("subject");
                ITreeAttribute r = results.GetOrAddTreeAttribute("guestmod:worth");
                r.SetString("level", "info");
                r.SetString("title", "Worth 3 guest notes");
                r.SetString("link", "guest-notes");
                r.SetString("linkArgument", "all");
                r.SetString("linkLabel", "All guest notes");
            };
            EventBusListenerDelegate clientFacts = (string name, ref EnumHandling handling, IAttribute data) =>
            {
                if (!guestTest || !(data is ITreeAttribute tree) || !(tree["facts"] is ITreeAttribute f)) return;
                f.SetBytes("busfacts", Encoding.UTF8.GetBytes("asked for " + tree.GetString("topic")));
                f.SetBytes("toobig", new byte[70000]);
                f.SetString("notbytes", "left out");
            };
            sapi.Event.RegisterEventBusListener(topics, 0.5, VintageDoctorSystem.TopicsEvent);
            sapi.Event.RegisterEventBusListener(page, 0.5, VintageDoctorSystem.PageEvent);
            sapi.Event.RegisterEventBusListener(fix, 0.5, VintageDoctorSystem.FixEvent);
            sapi.Event.RegisterEventBusListener(about, 0.5, VintageDoctorSystem.AboutEvent);
            sapi.Event.RegisterEventBusListener(clientFacts, 0.5, VintageDoctorSystem.ClientFactsEvent);
            doctor.ForgetBusTopics();

            Evidence ev = doctor.EvidenceNow(false);
            t.Check("guests: a page offered on the event bus is known, one with a name the doctor uses isn't", doctor.TopicFor("guest-notes")?.ModId == me && !doctor.AllTopics().Any(tp => tp.Id == "crash"),
                string.Join(",", doctor.AllTopics().Select(tp => tp.Id)));
            var ask = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Ev = ev };
            string asked = doctor.CheckUp(doctor.BuildPage(ev, null, "en", Pages.Overview, ""), ev, null, "en").PlainText(sapi.World);
            t.Check("guests: it is a button on the check-up, in its mod's section", Under(asked, me).Contains("My guest notes are missing (/doctor guest-notes)"), First(asked, "guest-notes"));
            string crashWords = ask.T("q-crash");
            DoctorTopic handed = doctor.AllTopics().FirstOrDefault(tp => ev.Mods.Get(tp.ModId) != null);
            string whose = handed == null ? null : doctor.BuildPage(ev, null, "en", handed.Id, "").About, own = doctor.BuildPage(ev, null, "en", Checks.TopicMod, DoctorApi.ModId).About;
            t.Check("guests: a page a mod hands over knows whose it is, with the version, as a mod's own page does; the check-up is about none in particular", whose != null && whose.EndsWith(" " + ev.Mods.Get(handed.ModId).Version)
                && own == "Vintage Doctor " + ev.Mods.Get(DoctorApi.ModId).Version && doctor.BuildPage(ev, null, "en", Pages.Overview, "").About == null, (handed?.Id ?? "no topic") + ": " + (whose ?? "none") + "; " + (own ?? "none"));
            t.Check("guests: a question given as a lang key is shown in words, here and for a player's game", asked.Contains(crashWords + " (/doctor guest-keyed)") && !asked.Contains("vintagedoctor:q-crash")
                && VintageDoctorSystem.WordsIn("en", "vintagedoctor:q-crash") == crashWords && VintageDoctorSystem.WordsIn("en", "Plain words: kept") == "Plain words: kept", First(asked, "guest-keyed"));

            // What the player's game sends along: gathered there, packed, unpacked here, handed to the mod.
            api.RegisterClientFacts(me, (topic, arg) => Encoding.UTF8.GetBytes("table 5 for " + topic + " " + arg));
            ITreeAttribute gathered = doctor.GatherClientFacts("guest-notes", "all");
            ITreeAttribute facts = VintageDoctorSystem.FactsFromBytes(VintageDoctorSystem.FactsToBytes(gathered));
            t.Check("guests: what mods send along from the player's game is gathered, packed and unpacked; too much and the wrong kind are left out",
                facts != null && facts.Count == 2 && Encoding.UTF8.GetString(facts.GetBytes(me, null) ?? new byte[0]) == "table 5 for guest-notes all"
                && Encoding.UTF8.GetString(facts.GetBytes("busfacts", null) ?? new byte[0]) == "asked for guest-notes", facts == null ? "nothing" : facts.Count + " entries");

            Item copper = sapi.World.GetItem(new AssetLocation("game:ingot-copper"));
            ItemStack held = copper == null ? null : new ItemStack(copper);
            DoctorReport now = null;
            doctor.BuildPageThen(ev, null, "en", "guest-notes", "all", held, null, false, null, facts, false, r => now = r);
            string text = now?.PlainText(sapi.World) ?? "";
            t.Check("guests: the mod's own lines make the page, at once, under its own heading", now != null && text.Contains("== Guest notes ==") && text.Contains(DoctorReport.WarnMark + " 1 note is unread")
                && text.Contains("  note 7") && text.Contains("argument: all") && !text.Contains("My guest notes are missing") && now.Warnings == 1, text.Replace("\n", " / "));
            t.Check("guests: its buttons: a fix for the event bus on this side, one for the player's side, a link", text.Contains("Read it (/doctor fix bus:guestmod:read 7)")
                && text.Contains("Show it (.doctor fix bus:guestmod:show 7)") && text.Contains("All notes (/doctor guest-notes all)"), First(text, "Read it"));
            t.Check("guests: what the player's game sent along and what they hold reach the mod", askedFacts == "table 5 for guest-notes all" && askedHeld == "item:game:ingot-copper", askedFacts + " / " + askedHeld);

            // A page that comes later.
            DoctorReport slow = null;
            int told = 0;
            doctor.BuildPageThen(ev, null, "en", "guest-notes", "slow", null, null, false, null, null, false, r => slow = r, s => told = s);
            string firstRequest = laterRequest;
            t.Check("guests: a page that comes later isn't handed on yet, and how long it may take is passed on", slow == null && told == 30 && firstRequest != null && doctor.WaitingRequests().Contains(firstRequest),
                "told " + told + ", waiting " + string.Join(",", doctor.WaitingRequests()));
            var answer = new TreeAttribute();
            answer.SetString("request", firstRequest ?? "");
            Fill(answer, "delivered later");
            sapi.Event.PushEvent(VintageDoctorSystem.DeliverEvent, answer);
            t.Check("guests: it is handed on when the mod delivers", slow != null && slow.PlainText(sapi.World).Contains("delivered later") && answer.GetBool("accepted") && !doctor.WaitingRequests().Contains(firstRequest ?? ""));
            var again = new TreeAttribute();
            again.SetString("request", firstRequest ?? "");
            sapi.Event.PushEvent(VintageDoctorSystem.DeliverEvent, again);
            t.Check("guests: a second delivery for the same page is ignored", !again.GetBool("accepted"));
            DoctorReport never = null;
            laterRequest = null;
            doctor.BuildPageThen(ev, null, "en", "guest-notes", "slow", null, null, false, null, null, false, r => never = r);
            bool expired = laterRequest != null && doctor.ExpireNow(laterRequest);
            t.Check("guests: a mod that never delivers leaves a warning, not a page that hangs", expired && never != null && never.Warnings == 1 && never.PlainText(sapi.World).Contains("didn't answer"),
                never?.PlainText(sapi.World).Replace("\n", " / "));
            string sync = doctor.BuildPage(ev, null, "en", "guest-notes", "slow").PlainText(sapi.World);
            t.Check("guests: where nothing can wait, the page says the mod is still working", sync.Contains("is still putting its part together"), sync.Replace("\n", " / "));

            // Fixes, at once and later.
            string fixNow = null, fixLater = null;
            int fixTold = 0;
            doctor.RunFixThen("bus:guestmod:read", "7", null, "en", ev, null, o => fixNow = o);
            t.Check("guests: a fix over the event bus answers at once when it can", fixNow == "Read note 7", fixNow);
            laterRequest = null;
            doctor.RunFixThen("bus:guestmod:slowread", "8", null, "en", ev, null, o => fixLater = o, s => fixTold = s);
            bool fixWaits = fixLater == null && laterRequest != null && fixTold == 60;
            var done = new TreeAttribute();
            done.SetString("request", laterRequest ?? "");
            done.SetString("result", "Read note 8, slowly");
            sapi.Event.PushEvent(VintageDoctorSystem.DeliverEvent, done);
            t.Check("guests: a fix that needs time is waited for", fixWaits && fixLater == "Read note 8, slowly", fixLater + ", told " + fixTold);
            laterRequest = null;
            doctor.RunFixThen("bus:guestmod:slowread", "9", null, "en", ev, null, o => fixLater = o);
            t.Check("guests: a fix that is never finished says so", laterRequest != null && doctor.ExpireNow(laterRequest) && fixLater.StartsWith(DoctorReport.WarnMark), fixLater);
            t.Check("guests: where nothing can wait, the fix says the mod is working on it", doctor.RunFix("bus:guestmod:slowread", "9", null, "en", ev).Contains("working on it"));

            // Cards on the pages about one thing, from the event bus and from code.
            api.RegisterCheck(new DoctorCheck(me, me + ":about", ctx => ctx.Info("typed check about " + ctx.Subject?.Code + (ctx.ClientFacts(me) != null ? " with facts" : ""))) { Pages = new[] { "item", "craft" } });
            string item = doctor.BuildPage(ev, null, "en", Checks.TopicItem, "game:ingot-copper", facts: facts).PlainText(sapi.World);
            t.Check("guests: a mod's card on an item's page, with a link to its own page", item.Contains("What your mods say about it") && item.Contains("guestmod: Worth 3 guest notes")
                && item.Contains("All guest notes (/doctor guest-notes all)") && askedAbout == "item item:game:ingot-copper", askedAbout + " / " + First(item, "Worth"));
            t.Check("guests: a check registered for the item page runs there, with the thing and the facts", item.Contains("typed check about game:ingot-copper with facts"), First(item, "typed check"));
            string craft = doctor.BuildPage(ev, null, "en", Checks.TopicCraft, "game:ingot-copper").PlainText(sapi.World);
            t.Check("guests: and on the crafting page", craft.Contains("typed check about game:ingot-copper") && craft.Contains("Worth 3 guest notes"), First(craft, "typed check"));
            string overview = doctor.BuildPage(ev, null, "en", Pages.Overview, "").PlainText(sapi.World);
            t.Check("guests: but not on the check-up", !overview.Contains("typed check about") && !overview.Contains("Worth 3 guest notes"));

            // A page written in code with its own headings, several buttons on a line, and the block looked at.
            api.RegisterTopic(new DoctorTopic(me, "guest-typed", "A typed guest page", ctx =>
            {
                ctx.Section("My own heading");
                ctx.Write("Plain line " + ctx.LinkText("guest-notes", "all", "notes") + " " + ctx.FixText(me + ":x", "1", "do it"), 1);
                ctx.Info("looked at " + (ctx.LookedAt == null ? "nothing" : ctx.LookedAt.X + "," + ctx.LookedAt.Y + "," + ctx.LookedAt.Z));
            }) { OwnHeadings = true });
            string typed = doctor.BuildPage(ev, null, "en", "guest-typed", "", lookedAt: new Vintagestory.API.MathTools.BlockPos(1, 2, 3, 0)).PlainText(sapi.World);
            t.Check("guests: a page in code with its own heading, buttons on one line and the block looked at", typed.Contains("== My own heading ==") && !typed.Contains("A typed guest page")
                && typed.Contains("Plain line notes (/doctor guest-notes all) do it (/doctor fix guestmod:x 1)") && typed.Contains("looked at 1,2,3"), typed.Replace("\n", " / "));

            // A page that only the other side of the game has: nothing from here, and not the check-up instead.
            DoctorReport other = null;
            doctor.BuildPageThen(ev, null, "en", "only-on-the-client", "x", null, null, false, null, null, true, r => other = r);
            t.Check("guests: a page only the other side has gets nothing from this side", other != null && other.Lines.Count == 0 && other.Key == "only-on-the-client|x", other?.Lines.Count + " lines, " + other?.Key);

            // Opening the window for someone.
            var open = new TreeAttribute();
            open.SetString("topic", "guest-notes");
            open.SetString("player", "nobody");
            sapi.Event.PushEvent(VintageDoctorSystem.OpenEvent, open);
            t.Check("guests: opening the window for a player who isn't there says it couldn't", !api.OpenPage("guest-notes", "all", null) && open.TryGetBool("opened") == false);

            api.Unregister(me);
            guestTest = false;
            doctor.ForgetBusTopics();
            t.Check("guests: when the mod stops answering, its page is gone", doctor.TopicFor("guest-notes") == null && doctor.TopicFor("guest-keyed") == null && doctor.TopicFor("guest-typed") == null && doctor.GatherClientFacts("x", "") == null);
        }

        public const string SickMarker = "doctor-sick-server.marker";

        static string SickPage(VintageDoctorSystem doctor, ICoreServerAPI sapi, Evidence ev, string folder, string topic, string arg, string name)
        {
            string text = doctor.BuildPage(ev, null, "en", topic, arg).PlainText(sapi.World);
            File.WriteAllText(Path.Combine(folder, name + ".txt"), text);
            return text;
        }

        /// <summary>
        /// A real server set up by tools/ci_sick_server.py with the mods in tests/mods: a mod that fails to start, a
        /// patch and a recipe that don't fit, zips packed wrongly, a mod installed twice, a config file cut short and
        /// an old crash report. Everything the doctor says here comes from what the game itself wrote and left on disk,
        /// so this is where a wrong guess about the game's messages would show. Then the fixes are used for real.
        /// </summary>
        static void SickServer(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder)
        {
            Evidence ev = doctor.EvidenceNow(true);
            string overview = SickPage(doctor, sapi, ev, folder, Pages.Overview, "", "sick-overview");
            string startup = SickPage(doctor, sapi, ev, folder, Checks.TopicStartup, "", "sick-startup");
            string files = SickPage(doctor, sapi, ev, folder, Checks.TopicFiles, "", "sick-files");
            string crash = SickPage(doctor, sapi, ev, folder, Checks.TopicCrash, "", "sick-crash");
            string log = SickPage(doctor, sapi, ev, folder, Checks.TopicLog, "", "sick-log");
            string mods = SickPage(doctor, sapi, ev, folder, Checks.TopicMods, "", "sick-mods");
            string crashy = SickPage(doctor, sapi, ev, folder, Checks.TopicMod, "doctorcrashy", "sick-mod-doctorcrashy");
            SickPage(doctor, sapi, ev, folder, Pages.BugReportTopic, "", "sick-bugreport");
            string clashes = SickPage(doctor, sapi, ev, folder, Checks.TopicClashes, "", "sick-clashes");
            string flint = SickPage(doctor, sapi, ev, folder, Checks.TopicCraft, "game:flint", "sick-craft-flint");
            string checkup = doctor.CheckUp(doctor.BuildPage(ev, null, "en", Pages.Overview, ""), ev, null, "en").PlainText(sapi.World);
            File.WriteAllText(Path.Combine(folder, "sick-checkup.txt"), checkup);
            string sickMod = SickPage(doctor, sapi, ev, folder, Checks.TopicMod, "doctorsick", "sick-mod-doctorsick");
            t.Guard("the leaky mod", () => SickLeaks(t, doctor, sapi, ev, folder, checkup));

            {
                int wait = PileWatch.GoneForMs;
                try { PileWatch.GoneForMs = 0; doctor.Piles.Look(); doctor.Piles.Look(); }
                finally { PileWatch.GoneForMs = wait; }
                string perf = SickPage(doctor, sapi, ev, folder, Checks.TopicPerf, "", "sick-freezes");
                t.Check("sick: a mod that held the server up for four seconds is named, with the code whose turn it was, on the check-up and on the performance page",
                    new[] { checkup, perf }.All(p => p.Contains("Doctor Crashy held the server up 1 time(s), for up to 4 seconds") && p.Contains("DoctorCrashySystem")), First(perf, "stood still") + " / " + First(perf, "at work in") + " / " + Newtonsoft.Json.JsonConvert.SerializeObject(doctor.Freezes.News()));
                string leaks = SickPage(doctor, sapi, ev, folder, Checks.TopicLeaks, "", "sick-piles");
                t.Check("sick: a block that is gone but still hears of events is told to its mod", leaks.Contains("Doctor Crashy left 1 thing(s) running") && leaks.Contains("LostBox: it is still told of the game's events"),
                    First(leaks, "LostBox") + " " + doctor.Piles.Error);
                t.Check("sick: a mod that keeps a lot with a piece of land is named, with how much", leaks.Contains("Doctor Crashy keeps 195 KB with one piece of land") && leaks.Contains("doctorcrashy-history"), First(leaks, "piece of land"));
            }
            t.Check("sick: a mod that failed to start is named, with its error", startup.Contains("Doctor Crashy threw an error while starting: Method not found"), First(startup, "threw an error"));
            t.Check("sick: the error is explained", startup.Contains("built for a different version"));
            t.Check("sick: the part of the mod the game gave up on is named", startup.Contains("Not started: ") && startup.Contains("DoctorCrashy"), First(startup, "Not started"));
            t.Check("sick: files the game couldn't load as mods, each with what it really is", startup.Contains("5 file(s) in the Mods folder aren't mods the game can load") && !startup.Contains("doctorsickstray")
                && startup.Contains("doctor-sick-straydll.zip: it has code in the wrong place (lib/Helper.dll)")
                && startup.Contains("doctor-sick-notamod.zip: it has no modinfo.json") && startup.Contains("doctor-sick-nested.zip: the mod sits one folder down")
                && startup.Contains("doctor-sick-wrapped.zip: it holds another zip") && startup.Contains("doctor-sick-corrupt.zip: the zip is damaged"), First(startup, "aren't mods"));
            t.Check("sick: the game's own notice of a mod installed twice", startup.Contains("in the Mods folder more than once") && startup.Contains("doctordup"), First(startup, "more than once"));
            t.Check("sick: a JSON patch that didn't apply, by mod", startup.Contains("JSON patch(es) didn't apply") && startup.Contains("Doctor Sick ("), First(startup, "patch"));
            t.Check("sick: a recipe naming something that doesn't exist", startup.Contains("name things that don't exist") && startup.Contains("doctorsick ("), First(startup, "don't exist"));
            t.Check("sick: backslashes in a zip", files.Contains("doctor-sick-backslash.zip was packed with"), First(files, "backslash"));
            t.Check("sick: a mod one folder down in its zip", files.Contains("doctor-sick-nested.zip has its files one folder down, in 'Nested-main'"), First(files, "nested"));
            t.Check("sick: a zip that isn't a mod", files.Contains("doctor-sick-notamod.zip isn't a mod"), First(files, "notamod"));
            t.Check("sick: a zip inside a zip", files.Contains("doctor-sick-wrapped.zip holds nothing but another zip"), First(files, "wrapped"));
            t.Check("sick: a damaged zip", files.Contains("doctor-sick-corrupt.zip can't be opened"), First(files, "corrupt"));
            t.Check("sick: an archive the game can't read", files.Contains("doctor-sick-packed.rar is an archive the game can't read"), First(files, ".rar"));
            t.Check("sick: a mod installed twice, newest first", files.Contains("doctordup is installed 2 times (1.1.0, 1.0.0)"), First(files, "doctordup"));
            t.Check("sick: a config file cut short, and whose it is", files.Contains("The config file doctorcrashy.json can't be read (most likely Doctor Crashy's)"), First(files, "doctorcrashy.json"));
            t.Check("sick: the crash report left by an earlier session", crash.Contains("The game crashed (11/21/2026 05:56:18): NullReferenceException"), First(crash, "crashed"));
            t.Check("sick: the crash is explained and its trace shown", crash.Contains("used something that wasn't there") && crash.Contains("FrameProfilerUtil.End()"));
            // Formatting tags out of place: the test mod had the game's own parser read two of doctorsick's texts.
            {
                var tagged = ev.Log?.TagErrors ?? new List<(string, string)>();
                string lever = TextTags.Errors("Pull the lever -> the gate opens")[0].message, hot = TextTags.Errors("<strong>Hot!</font> Don't touch")[0].message;   // font-ok: the test mod's text
                t.Check("sick: the game's errors about formatting tags are read from its log, and are word for word what the doctor expects", tagged.Any(e => e.Item2 == lever) && tagged.Any(e => e.Item2 == hot),
                    string.Join(" | ", tagged.Select(e => e.Item2)));
                string doctorSick = Under(checkup, "Doctor Sick");
                t.Check("sick: on the check-up they are traced to doctorsick's texts, under that mod, with the texts' keys", doctorSick.Contains("Doctor Sick's texts have formatting tags out of place: 2 error(s)")
                    && doctorSick.Contains("doctorsick:lever-help") && doctorSick.Contains("doctorsick:hot-warning") && !doctorSick.Contains("doctorsick:fine-text"), First(doctorSick, "formatting tags") + " / " + First(doctorSick, "lever-help"));
                t.Check("sick: and they aren't counted again as errors no mod could be named for", !log.Contains("Found closing tag"), First(log, "Found closing tag"));
                // Whether the game wrote the whole text to a debug log is what this run finds out: said, not asserted.
                t.Check("sick: the debug log was looked in for the texts themselves", true, ev.TagTexts.Count + " text(s) found there: " + string.Join(" | ", ev.TagTexts.Values.Take(2)));
            }
            // The same pages as the world's side of a single-player game builds them: there the logs are on the
            // player's own computer, and what speaks of one has a button that opens it.
            {
                string Built(string topic, string arg)
                {
                    var c = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Topic = topic, Argument = arg, Ev = ev, SameProcess = true };
                    Pages.Build(c);
                    string text = string.Join("\n", c.R.Lines.Select(l => new string(' ', l.Indent * 2) + l.Text));
                    File.WriteAllText(Path.Combine(folder, "sick-single-player-" + topic + (arg.Length > 0 ? "-" + arg : "") + ".txt"), text);
                    return text;
                }
                const string crashButton = "{{folder|logs|server-crash.log|Open server-crash.log}}", logButton = "{{folder|logs|server-main.log|Open server-main.log}}";
                string spCrash = Built(Checks.TopicCrash, ""), spLog = Built(Checks.TopicLog, ""), spMods = Built(Checks.TopicMods, ""), spUp = Built(Pages.Overview, ""), spMod = Built(Checks.TopicMod, "doctorcrashy");
                string[] crashLines = spCrash.Split('\n');
                t.Check("sick: the crash reports' page has a button that opens server-crash.log at its top and on the latest crash", crashLines.Length > 1 && crashLines[1].Trim() == crashButton
                    && crashLines.Count(l => l.Contains(crashButton)) == 2, crashLines.Length > 1 ? crashLines[1] + " (" + crashLines.Count(l => l.Contains(crashButton)) + " in all)" : spCrash);
                t.Check("sick: the log's page has one that opens server-main.log at its top", spLog.Split('\n').Length > 1 && spLog.Split('\n')[1].Trim() == logButton, First(spLog, "{{folder"));
                t.Check("sick: on the check-up, the card for a mod's errors in the log has it next to the button for the doctor's own page of them",
                    spUp.Split('\n').Any(l => l.Contains("{{open|log|doctorcrashy|") && l.Contains(logButton)), First(spUp, "{{open|log|doctorcrashy|"));
                t.Check("sick: in the list of mods, a mod with errors in the log has it too", spMods.Split('\n').Any(l => l.Contains("{{open|mod|doctorcrashy|") && l.Contains(logButton)), First(spMods, "{{open|mod|doctorcrashy|"));
                t.Check("sick: this server's own pages, which its players would read from another computer, have none", !crash.Contains("Open server-crash.log") && !log.Contains("Open server-main.log") && !checkup.Contains("Open server-"));
            }
            t.Check("sick: the same error three times is one kind, counted against its mod", log.Contains("×3 [Error] [doctorcrashy] a made-up error") && log.Contains("Doctor Crashy: 2 kind(s) of errors"), First(log, "Doctor Crashy"));
            t.Check("sick: the mods page puts the broken mod first", mods.Contains("Doctor Crashy 1.0.0: 1 error(s) while starting"), First(mods, "Doctor Crashy"));
            t.Check("sick: the broken mod's own page has all of it and offers to switch it off", crashy.Contains("threw an error while starting") && crashy.Contains("doctorcrashy.json can't be read")
                && crashy.Contains("/doctor fix doctor:disable-mod doctorcrashy") && crashy.Contains("a made-up error"));

            // Mods in each other's way, or their own.
            bool LineHas(string text, string key, params string[] words)
            {
                foreach (string line in text.Split('\n')) if (line.Contains(key)) return words.All(w => line.Contains(w));
                return false;
            }
            string replacedFile = "";
            try { replacedFile = File.ReadAllText(Path.Combine(Vintagestory.API.Config.GamePaths.ModConfig, "doctor-sick-override.txt")).Trim(); } catch { }
            t.Check("sick: a .dll in a subfolder of a zip", files.Contains("doctor-sick-straydll.zip has code where the game doesn't accept it (lib/Helper.dll)"), First(files, "straydll"));
            t.Check("sick: a block and an item whose code is missing, the block's data code too", clashes.Contains("Doctor Sick: 2 block(s) or item(s) need code that isn't in the game")
                && clashes.Contains("doctorsick:ghost (its code: DoctorGhostItem)") && clashes.Contains("doctorsick:ghostblock (its code: DoctorGhostBlock)")
                && clashes.Contains("doctorsick:ghostblock (its data code: DoctorGhostEntity)"), First(clashes, "need code") + " / " + First(clashes, "DoctorGhostEntity"));
            t.Check("sick: a behaviour no mod has", clashes.Contains("doctorsick:ghost (a behaviour: DoctorGhostBehavior)"), First(clashes, "DoctorGhostBehavior"));
            t.Check("sick: an item two files both add", clashes.Contains("Doctor Sick: 1 block(s) or item(s) couldn't be added to the game") && clashes.Contains("doctorsick:ghost"), First(clashes, "couldn't be added"));
            t.Check("sick: an item file the game couldn't read", clashes.Contains("Doctor Sick: 1 of its files couldn't be read") && clashes.Contains("doctorsick:itemtypes/broken.json"),
                First(clashes, "couldn't be read"));
            t.Check("sick: a patch for a file the game doesn't have, and one for a mod that isn't installed", clashes.Contains("Doctor Sick tries to change 1 file(s) that aren't there")
                && clashes.Contains("game:itemtypes/doctor-no-such-file.json") && clashes.Contains("Doctor Sick has 1 patch(es) for mods that aren't installed (doctornosuchmod)"),
                First(clashes, "aren't there") + " / " + First(clashes, "aren't installed"));
            t.Check("sick: code in a mod that calls itself a content mod", LineHas(clashes, "doctorsickbundled has code in it", "0Harmony.dll", "SickShared.dll", "calls itself a content mod"), First(clashes, "has code in it"));
            t.Check("sick: a mod whose items never arrived, with the reason and the fix", clashes.Contains("doctorsickslash has 1 block and item file(s), but none of its blocks or items are in the game")
                && clashes.Contains("/doctor fix doctor:repack"), First(clashes, "none of its"));
            t.Check("sick: a library the game already has, and one that two mods bring", clashes.Contains("doctorsickbundled brings its own copy of 0Harmony.dll")
                && LineHas(clashes, "SickShared.dll is in more than one mod", "doctorsickbundled", "doctorsickshared") && clashes.Contains("/doctor fix doctor:strip-libraries"),
                First(clashes, "brings its own") + " / " + First(clashes, "more than one mod"));
            if (replacedFile.Length > 0)
            {
                t.Check("sick: two mods replacing the same files", clashes.Contains("2 file(s) are replaced by more than one mod") && LineHas(clashes, "game:" + replacedFile + ":", "Doctor Sick", "doctorsickold")
                    && LineHas(clashes, "doctorsick:config/note.json:", "Doctor Sick", "doctorsickold"), First(clashes, "replaced by more") + " / " + First(clashes, replacedFile));
                t.Check("sick: a mod made for an older game that replaces the game's own files", clashes.Contains("1 mod(s) made for an older game replace 1 of the game's own files")
                    && clashes.Contains("doctorsickold (made for 1.19.0): 1 file(s)") && clashes.Contains("Doctor Sick replaces 1 of the game's own files outright"),
                    First(clashes, "older game replace") + " / " + First(clashes, "outright"));
            }
            else t.Skip("sick: replaced files", "no file of the game's was found to replace");
            t.Check("sick: a mod with code made for an older game that has errors now", LineHas(clashes, "with code were made for an older game", "1 mod(s)", "have errors now", "Doctor Crashy (1.20.0)"),
                First(clashes, "with code were made"));
            t.Check("sick: two recipes with the same ingredients", clashes.Contains("1 recipe(s) have exactly the same ingredients as another recipe"), First(clashes, "same ingredients"));
            // Doctor Sick's wet-a and wet-b take a bucket and a flint each, one a bucket of water and one of honey: the grid tells them apart (1.24.1).
            t.Check("sick: a bucket of water and a bucket of honey aren't the same ingredient", !clashes.Contains("game:woodbucket"), First(clashes, "game:woodbucket"));
            t.Check("sick: the same on the item's own crafting page", flint.Contains("Another recipe has exactly the same ingredients"), First(flint, "same ingredients"));
            t.Check("sick: a mod's own page has what is wrong with its files", sickMod.Contains("2 block(s) or item(s) need code that isn't in the game") && sickMod.Contains("1 of its files couldn't be read")
                && sickMod.Contains("tries to change 1 file(s) that aren't there") && sickMod.Contains("It replaces 1 of the game's own files"), First(sickMod, "need code") + " / " + First(sickMod, "replaces"));
            t.Check("sick: the check-up lists every clash check, the harmless findings too, and leads to the page", overview.Contains("need code that isn't in the game") && overview.Contains("/doctor clashes")
                && overview.Contains("brings its own copy"), First(overview, "/doctor clashes"));
            string crashyPart = Under(checkup, "Doctor Crashy"), sickPart = Under(checkup, "Doctor Sick ");
            t.Check("sick: on the check-up a mod that failed to start has its own section, with the failure and its errors in the log", crashyPart.Contains("threw an error while starting") && crashyPart.Contains("kind(s) of errors in the log")
                && crashyPart.Contains("/doctor mod doctorcrashy"), crashyPart.Length + " chars: " + First(crashyPart, "error"));
            // ---- an error thrown in a mod's own tick, which the mod caught and wrote down (1.13.0): Vintage Doors'
            // StabilityTick did that and its author heard nothing of it. The log's page and the mod's card on the
            // check-up have it with where it was thrown, and the watch on the growing log has it for the chat.
            t.Check("sick: an error a mod caught in its own tick is one of its errors, with where it was thrown", log.Contains("[Error] [doctorcrashy] System.NullReferenceException") && log.Contains("at DoctorCrashy.DoctorCrashySystem.Tie("),
                First(log, "NullReferenceException") + " / " + First(log, "DoctorCrashySystem.Tie"));
            t.Check("sick: the check-up has it on the mod's card with its trace, so the card's copy button holds what the author needs", crashyPart.Contains("[doctorcrashy] System.NullReferenceException")
                && crashyPart.Contains("at DoctorCrashy.DoctorCrashySystem.Tie("), First(crashyPart, "NullReferenceException") + " / " + First(crashyPart, "DoctorCrashySystem.Tie"));
            t.Guard("the watch on the sick server's log", () =>
            {
                var live = new LiveLog(Evidence.LogFile(EnumAppSide.Server));
                // The game is still writing: the first look leaves the last entry, the second takes it if nothing was added.
                live.Poll(doctor.Snapshot(), doctor.Known, doctor.Config, EnumAppSide.Server);
                live.Poll(doctor.Snapshot(), doctor.Known, doctor.Config, EnumAppSide.Server);
                List<LiveError> found = live.From(0);
                File.WriteAllLines(Path.Combine(folder, "sick-live.txt"), found.Select(e => e.Time + " | " + (e.Mod ?? "-") + " | " + e.What + " | " + (e.Where ?? "-") + " | " + e.Line));
                LiveError tie = found.FirstOrDefault(e => e.Mod == "doctorcrashy" && e.What == "NullReferenceException");
                t.Check("sick live: the error in the mod's tick is found in the game's own log as it grows: whose, what, where and when", tie != null && tie.Where == "DoctorCrashy.DoctorCrashySystem.Tie" && tie.Time.Length == 8,
                    tie == null ? found.Count + " kinds, none of them it" : tie.Where + " at " + tie.Time);
                t.Check("sick live: an error that is no exception is left to the check-up", !found.Any(e => (e.Line ?? "").Contains("a made-up error")), found.Count + " kinds");
                string notice = tie == null ? "" : LiveLog.Notice(new[] { tie }, "en", id => doctor.Snapshot().NameOf(id), false);
                t.Check("sick live: the chat line says which mod, when, what and where, and how to see it", notice.StartsWith("[Vintage Doctor] Doctor Crashy ran into an error at " + tie?.Time + ": NullReferenceException in DoctorCrashy.DoctorCrashySystem.Tie.")
                    && notice.Contains("/doctor"), notice);
            });
            t.Check("sick: and a mod with broken files has them under its own heading", sickPart.Contains("need code that isn't in the game") && sickPart.Contains("kind(s) of errors in the log"), First(sickPart, "need code"));
            t.Check("sick: what isn't about one mod is the game's (the crash, files that aren't mods)", Under(checkup, "The game (").Contains("The game crashed") && Under(checkup, "The game (").Contains("aren't mods the game can load"),
                First(Under(checkup, "The game ("), "crashed"));

            // ---- new land and dimensions (1.10.0): broken world generation files, from what the game itself wrote about
            // them and from the files; whether the two agree is what a wrong guess about the game would show in.
            {
                string world = SickPage(doctor, sapi, ev, folder, Checks.TopicWorld, "", "sick-world");
                string newLand = Under(world, "Making new land");
                LogScan sickLog = ev.Log ?? LogScan.FromText("", doctor.Snapshot());
                t.Check("sick land: the game says the part that places structures failed to start, and the doctor names the file that did it", sickLog.WorldGenFailures.Any(f => f.ShortSystem == WorldGenScan.StructuresSystem)
                    && newLand.Contains(DoctorReport.ProblemMark + " A part of world generation failed to start: structures (ruins, villages, traders)") && newLand.Contains("Doctor Sick's file worldgen/villages.json has no 'villageTypes'")
                    && newLand.Contains("Take Doctor Sick out until it is fixed"),
                    string.Join(" | ", sickLog.WorldGenFailures.Select(f => f.System + ": " + f.Error)) + " / " + First(newLand, "failed to start") + " / " + First(newLand, "villages.json"));
                t.Check("sick land: the story locations did start (the broken mod's own can be set up, it just can't be placed)", !sickLog.WorldGenFailures.Any(f => f.ShortSystem == WorldGenScan.StorySystem),
                    string.Join(" | ", sickLog.WorldGenFailures.Select(f => f.System + ": " + f.Error)));
                var gaveUp = sickLog.StructureFailures.Select(f => f.code).Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList();
                t.Check("sick land: the game gave up on exactly the groups of structures the doctor's reading of the files names", gaveUp.SequenceEqual(new[] { "doctorsick-nofile", "doctorsick-nolayer", "doctorsick-nomatch", "doctorsick-noremap" }),
                    string.Join(" | ", sickLog.StructureFailures.Select(f => f.code + ": " + f.error)));
                bool soil = sapi.World.GetBlock(new AssetLocation("game:soil-low-normal")) != null;
                t.Check("sick land: each group the game can't set up is said in plain words, with why", newLand.Contains(DoctorReport.WarnMark + " Doctor Sick: 4 group(s) of structures can't be set up")
                    && newLand.Contains("doctorsick-nofile: its structure file doctorsick:sickmissing isn't there") && newLand.Contains("doctorsick-nomatch: no structure file matches doctorsick:sicknothing/*")
                    && newLand.Contains("doctorsick-nolayer: the ground block doctorsick:soil-low-normal it should blend into doesn't exist")
                    && newLand.Contains("doctorsick-noremap: the list of rock replacements 'sicknogroup' it names doesn't exist") && !newLand.Contains("The game gave up on"),
                    First(newLand, "can't be set up") + " / " + First(newLand, "doctorsick-nolayer") + " / " + First(newLand, "gave up on"));
                t.Check("sick land: a name that only lacks 'game:' in front is pointed out", !soil || (newLand.Contains("The game has a block called soil-low-normal: 'game:soil-low-normal' would find it.")
                    && newLand.Contains("The game's need 'game:' in front")), soil ? First(newLand, "would find it") : "this game has no soil-low-normal");
                WorldGenErrors made = ev.WorldGenLog;
                t.Check("sick land: the errors the game writes for every piece of land it makes are read from server-worldgen.log", made != null && made.Found && made.Total > 0
                    && made.Kinds.Any(k => k.Pass == "TerrainFeatures" && k.Stack.Any(s => s.Contains("GenStructures."))), made == null ? "not read" : !made.Found ? "no such file" : made.Total + " error(s), " + made.Kinds.Count + " kind(s): "
                    + string.Join(" | ", made.Kinds.Take(3).Select(k => k.Pass + " x" + k.Count + " at " + k.Column + ": " + k.Error + " @ " + string.Join(" < ", k.Stack.Take(2)))));
                t.Check("sick land: and said as land being made wrong, following from the part that failed to start", newLand.Contains(DoctorReport.ProblemMark + " Making new land goes wrong: " + made?.Total + " error(s) in the step structures and caves (TerrainFeatures)")
                    && newLand.Split('\n').Count(l => l.Contains("Making new land goes wrong")) == 1
                    && newLand.Contains("This follows from the part of world generation that failed to start.") && newLand.Contains("The game writes these to server-worldgen.log."),
                    First(newLand, "goes wrong") + " / " + First(newLand, "follows from") + " / " + First(newLand, "server-worldgen.log"));
                t.Check("sick land: structures that name blocks and items that don't exist, one of them shipped under the game's name, and the mod that isn't installed", newLand.Contains(DoctorReport.WarnMark
                    + " Doctor Sick: 2 structure(s) name 4 block(s) or item(s) that don't exist") && newLand.Contains("doctorsick:ghostwall (in 1 structure(s))") && newLand.Contains("doctorsick:ghostroof (in 1 structure(s))")
                    && newLand.Contains("Some belong to mods that aren't installed: sicknotinstalled")
                    && newLand.Contains("1 of them it ships under another name than its own: game:worldgen/schematics/surface/sickgamehut.json"),
                    First(newLand, "that don't exist") + " / " + First(newLand, "aren't installed") + " / " + First(newLand, "another name"));
                t.Check("sick land: a structure with the same file name as one of the game's is placed at the game's height, and a height given to a structure that isn't the mod's is never used",
                    newLand.Contains(DoctorReport.WarnMark + " Doctor Sick: 1 structure(s) are placed at a height someone else chose")
                    && newLand.Contains("surface/standalone/witch-hut1: the mod says -3, but the game itself said -9 for a structure of the same name first")
                    && newLand.Contains("surface/standalone/monument-s1: the mod says 4, but the structure isn't its own and the game itself said -2 first"), First(newLand, "someone else chose") + " / " + First(newLand, "witch-hut1") + " / " + First(newLand, "monument-s1"));
                t.Check("sick land: a map that leads nowhere", newLand.Contains("can never find anything: it looks for structures called 'doctorsick-nowhere', which nothing makes") && newLand.Contains("doctorsick:sickmap")
                    && newLand.Split('\n').Count(l => l.Contains("can never find anything")) == 1, First(newLand, "can never find"));
                Checks.WorldGenState gameSays = Checks.WorldGenState.Of(sapi);
                t.Check("sick land: a story location that can never be placed is found in the file, the game itself says it couldn't place it, and the page says it once", newLand.Contains(DoctorReport.WarnMark
                    + " Doctor Sick: 1 story location(s) of its own can never be placed") && newLand.Contains("doctorsick-lost: it is to be placed near the story location 'doctorsick-nowhere', which doesn't exist")
                    && gameSays.StoryAsked && gameSays.MissingStory.Contains("doctorsick-lost") && !newLand.Contains("could not be placed in this world"),
                    First(newLand, "can never be placed") + " / the game: " + string.Join(",", gameSays.MissingStory) + " / " + First(newLand, "could not be placed"));
                t.Check("sick land: for the mod's author: structures built with another mod's things, a 'how often' the game ignores, a group's name the game uses too", newLand.Contains(DoctorReport.InfoMark
                    + " Doctor Sick's structures are built with blocks or items from doctordup, which it doesn't list as needed") && newLand.Contains("('chanceMultiplier' 1 in worldgen/structures.json), which the game doesn't use: it takes its own, 0.46")
                    && newLand.Contains("1 name(s) of groups of structures are used by more than one mod") && newLand.Contains("raresurfaceruins: the game itself, Doctor Sick"),
                    First(newLand, "built with") + " / " + First(newLand, "chanceMultiplier") + " / " + First(newLand, "raresurfaceruins"));
                string sickLand = Under(checkup, "Doctor Sick ");
                t.Check("sick land: on the check-up these are under the mod's own heading, and its own page has them", sickLand.Contains("A part of world generation failed to start") && sickLand.Contains("group(s) of structures can't be set up")
                    && sickLand.Contains("can never find anything") && !sickLand.Contains("chanceMultiplier") && sickMod.Contains("group(s) of structures can't be set up") && sickMod.Contains("A part of world generation failed to start")
                    && sickMod.Contains("chanceMultiplier") && sickMod.Contains("story location(s) of its own can never be placed"), First(sickLand, "failed to start") + " / " + First(sickMod, "can't be set up"));
                t.Check("sick land: the game's lines about all this aren't listed again as errors no mod could be named for", sickLog.WorldGenLinesSetAside >= 10 && !log.Contains("Init worldgen")
                    && !log.Contains("initialising structure") && !log.Contains("dependent structure") && sickLog.StoryUnplaced.Any(s => s.code == "doctorsick-lost" && s.near == "doctorsick-nowhere"),
                    sickLog.WorldGenLinesSetAside + " set aside / " + First(log, "worldgen") + " / " + First(log, "dependent structure"));
                t.Guard("sick dimension numbers and drops", () => SickNumbersAndDrops(t, doctor, sapi, ev, folder, checkup, world, sickMod));
                // Read on the player's own computer, the card about land made wrong opens the file it names.
                var sp = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Topic = Checks.TopicWorld, Argument = "", Ev = ev, SameProcess = true };
                Pages.Build(sp);
                string spWorld = string.Join("\n", sp.R.Lines.Select(l => new string(' ', l.Indent * 2) + l.Text));
                t.Check("sick land: in a single-player game that card has a button that opens server-worldgen.log", spWorld.Contains("{{folder|logs|server-worldgen.log|Open server-worldgen.log}}") && !world.Contains("Open server-worldgen.log"),
                    First(spWorld, "server-worldgen.log"));
            }

            // ---- the log deep scan (1.11.0): the broken mod says in an ordinary line that something went wrong
            {
                string deep = SickPage(doctor, sapi, ev, folder, Checks.TopicDeepScan, "", "sick-deepscan");
                string crashyDeep = Under(checkup, "Doctor Crashy");
                t.Check("sick deep scan: a mod's ordinary line that sounds like trouble is found and shown under that mod; one that only says there were no errors isn't", deep.Contains("Log deep scan: Doctor Crashy wrote 1 kind(s) of ordinary line(s) that sound like trouble (1 line(s))")
                    && deep.Contains("[doctorcrashy] Could not read its settings, carrying on with what it had") && !deep.Contains("Looked through 12 gadgets"),
                    First(deep, "Doctor Crashy wrote") + " / " + First(deep, "Could not read its settings") + " / " + First(deep, "gadgets"));
                t.Check("sick deep scan: the check-up has it under the mod's heading, and the mod's own page too", crashyDeep.Contains("Log deep scan: Doctor Crashy wrote 1 kind(s)") && crashyDeep.Contains("/doctor deepscan doctorcrashy")
                    && crashy.Contains("Log deep scan: it wrote 1 kind(s) of ordinary line(s) that sound like trouble"), First(crashyDeep, "Log deep scan") + " / " + First(crashy, "Log deep scan"));
                // What the game itself writes in ordinary lines on a server like this: listed here to see what else means nothing.
                var said = (ev.Log?.Quiet ?? new List<QuietLine>()).Where(q => q.Mod == null).Select(q => LogScan.Shorten(q.Text, 90)).ToList();
                t.Check("sick deep scan: the game's own ordinary lines that mean nothing are left out, its count of patches too (the patches have their own cards)",
                    !said.Any(s => s.Contains("serverconfig.json not found") || s.Contains("no errors") || s.Contains("JsonPatch Loader")), said.Count + " unsigned: " + string.Join(" | ", said.Take(14)));
                t.Check("sick deep scan: the game's own count of recipes it left out is explained", deep.Contains(DoctorReport.InfoMark + " The game left some recipes out") && deep.Contains("failed to resolve 1 recipes"),
                    First(deep, "The game left some recipes out") + " / " + First(deep, "failed to resolve"));
            }

            // ---- sounds (1.12.0): a mod whose block and item name sounds that aren't there, and that brings files the game can't play
            {
                string sounds = SickPage(doctor, sapi, ev, folder, Checks.TopicSounds, "", "sick-sounds");
                string drumMod = SickPage(doctor, sapi, ev, folder, Checks.TopicMod, "doctorsicksound", "sick-mod-doctorsicksound");
                string drum = Under(checkup, "doctorsicksound");
                const string d = "doctorsicksound";
                t.Check("sick sounds: a block's sounds that lead to no file are told to its mod, each with what is the matter", sounds.Contains(d + " names ") && sounds.Contains(d + ":sounds/drum/nosuchhit: named by block " + d + ":drum (break)")
                    && sounds.Contains(d + ":sounds/drum/thump: named by block " + d + ":drum (hit)") && sounds.Contains("There is a file of that name ending in .wav.") && sounds.Contains(d + ":sounds/drum/roll*: named by block " + d + ":drum (walk)")
                    && sounds.Contains("No sound file begins with that.") && sounds.Contains(d + ":sounds/block/planks: named by block " + d + ":drum (place)"),
                    First(sounds, " names ") + " / " + First(sounds, "nosuchhit") + " / " + First(sounds, "drum/thump:") + " / " + First(sounds, "roll*") + " / " + First(sounds, "block/planks"));
                t.Check("sick sounds: an item's sound too", sounds.Contains(d + ":sounds/drum/nosuchswing: named by item " + d + ":drumstick (attack)"), First(sounds, "nosuchswing"));
                t.Check("sick sounds: what a creature's task names (1.19.1): looked for among its mod's own sounds, one that is there isn't told, nor one of a task that is switched off, nor a newer task's, which is the game's",
                    sounds.Contains(d + ":sounds/creature/nosuchhowl: named by creature " + d + ":howler (wander sound)") && !sounds.Contains("drum/fine") && !sounds.Contains("switchedoff") && !sounds.Contains(d + ":sounds/creature/newkind"), First(sounds, "howler"));
                SoundScan tasks = Checks.TaskSoundsNow(new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Ev = ev });
                t.Check("sick sounds: beside a player's game that looks at the rest, the server tells of the creature's alone", tasks != null && tasks.Missings.Any(m => m.Sound == d + ":sounds/creature/nosuchhowl")
                    && tasks.Missings.All(m => m.Kind == "creature") && tasks.Unplayables.Count == 0, tasks == null ? "nothing" : string.Join(", ", tasks.Missings.Select(m => m.Sound)));
                bool gameHere = !sounds.Contains("aren't on this server");
                t.Check("sick sounds: where the game's own sounds are here, a name the game has is said to need game: in front", !gameHere || sounds.Contains("it has to be written game:block/planks"),
                    (gameHere ? "the game's sounds are on this server" : "the game's sounds aren't on this server") + " / " + First(sounds, "has to be written"));
                // 1.13.1: the sick mod brings one sound under the game's name, and its stick names one of the game's own. On a
                // server without the game's sound files that name is left alone, as before the mod brought its file.
                int underGamesName = sapi.Assets.GetLocations("sounds/", "game").Count(l => l.Path.EndsWith(".ogg", StringComparison.Ordinal));
                bool broughtOne = sapi.Assets.Exists(new AssetLocation("game", "sounds/drum/extra.ogg"));
                t.Check("sick sounds: a sound the mod brings under the game's name doesn't make the game's own sounds count as here, and a name of the game's own isn't called missing",
                    broughtOne && !sounds.Contains("game:sounds/block/planks: named by") && (underGamesName > 1) == gameHere,
                    underGamesName + " sound file(s) under the game's name on this server (the sick mod's is there: " + broughtOne + "); the page says the game's own sounds " + (gameHere ? "are here" : "aren't here"));
                t.Check("sick sounds: files the game can't play: a .wav, Opus in an Ogg file, an MP3 under the name .ogg", sounds.Contains(d + " has 3 sound file(s) the game can't play")
                    && sounds.Contains(d + ":sounds/drum/thump.wav: the game only looks for sound files ending in .ogg") && sounds.Contains(d + ":sounds/drum/hum.ogg: Opus sound in an Ogg file")
                    && sounds.Contains(d + ":sounds/drum/song.ogg: MP3 sound under a name ending in .ogg") && !sounds.Contains("fine.ogg"), First(sounds, "can't play") + " / " + First(sounds, "hum.ogg") + " / " + First(sounds, "song.ogg"));
                t.Check("sick sounds: a stereo file a block uses", sounds.Contains(d + " uses 1 stereo sound(s) for things that have a place in the world") && sounds.Contains(d + ":sounds/drum/wide.ogg: named by block " + d + ":drum (inside)"),
                    First(sounds, "stereo") + " / " + First(sounds, "wide.ogg"));
                t.Check("sick sounds: the check-up has them under the mod's heading, and the mod's own page too", drum.Contains(" sound(s) that aren't there") && drum.Contains("sound file(s) the game can't play") && drum.Contains("/doctor sounds " + d)
                    && drumMod.Contains("It names ") && drumMod.Contains("It has 3 sound file(s) the game can't play"), First(drum, "aren't there") + " / " + First(drum, "/doctor sounds") + " / " + First(drumMod, "It names"));
            }

            var counted = new DoctorReport();
            foreach (string line in overview.Split('\n')) if (line.StartsWith(DoctorReport.ProblemMark) || line.StartsWith(DoctorReport.WarnMark)) counted.Add(line, DoctorLineStyle.Check);
            t.Check("sick: the check-up counts the problems", counted.Problems >= 6 && counted.Warnings >= 5, counted.Problems + " problems, " + counted.Warnings + " warnings");

            // A recipe marked as off that the anvil still uses: doctorsick's anvil recipe, marked by DoctorCrashy once the
            // world runs (tests/mods/doctorsick/assets/doctorsick/recipes/smithing).
            {
                List<Checks.SwitchedOffRecipe> offNow = Checks.SwitchedOffRecipes(sapi, out _);
                t.Check("sick recipes: the broken mod's anvil recipe is marked as off and still in the anvil's list", offNow.Any(r => r.List == "SmithingRecipes" && (r.Name ?? "").StartsWith("doctorsick:") && r.Owner == "doctorsick"),
                    offNow.Count == 0 ? "none is marked as off (the test mod's line in sick-server-main.log says whether it found its recipe)" : string.Join(", ", offNow.Select(r => r.List + " " + r.Name + " of " + r.Owner)));
                t.Check("sick recipes: the check-up says whose recipe it is and where it is still used", checkup.Contains(" switched off 1 of its recipes, but the game still uses them") && checkup.Contains("On the anvil: game:ingot-iron (the recipe doctorsick:"),
                    First(checkup, "switched off") + " / " + First(checkup, "On the anvil"));
            }

            // Bag slots the player's game doesn't know of (tests/mods/DoctorBags: the game's own backpack read from what the
            // game writes for one with six, as a save keeps it after the mod that added two is gone; no player can join here).
            {
                string bagCard = "sickplayer's backpack has 6 bag slots on the server, but sickplayer's game only knows of 4";
                var pack = BagSlots.Others(sapi).FirstOrDefault(bp => bp.name == "sickplayer");
                BagSlots.Finding bagBefore = pack.inv == null ? null : BagSlots.Read(pack.inv, sapi.World);
                t.Check("sick bags: the test mod's backpack is the game's own, with six bag slots where the player's game knows of four", bagBefore != null && bagBefore.Affected && bagBefore.Slots == 6 && bagBefore.Known == 4 && bagBefore.Bags.Count == 2,
                    bagBefore == null ? "no backpack in the object cache (the test mod's line in sick-server-main.log says why)" : bagBefore.Error ?? bagBefore.Slots + "/" + bagBefore.Known);
                t.Check("sick bags: the check-up has its card, with the bags, the mod they are most likely from and the fix", checkup.Contains(bagCard) && checkup.Contains("game:linensack (vwowBackpack")
                    && checkup.Contains("Most likely left by Vintage WoW") && checkup.Contains("/doctor fix " + Checks.FixBagSlots + " cache:sickplayer"), First(checkup, "bag slots") + " / " + First(checkup, "Most likely"));
                string bagsFixed = doctor.RunFix(Checks.FixBagSlots, "cache:sickplayer", null, "en", ev);
                var bagsGiven = sapi.ObjectCache.TryGetValue("doctorbags-given", out object gobj) ? gobj as List<ItemStack> : null;
                BagSlots.Finding afterFix = pack.inv == null ? null : BagSlots.Read(pack.inv, sapi.World);
                t.Check("sick bags: after the fix the backpack has 4 bag slots, and all 17 things and the plain sack came back (not Vintage WoW's sack)", bagsFixed.Contains("cut back from 6 to 4")
                    && afterFix != null && afterFix.Slots == 4 && !afterFix.Affected && bagsGiven != null && Items(bagsGiven) == 18 && !bagsGiven.Any(gs => gs.Attributes?.HasAttribute("vwowBackpack") == true),
                    bagsFixed + " / " + (afterFix?.Slots.ToString() ?? "-") + " slots / " + (bagsGiven == null ? "nothing given" : string.Join(", ", bagsGiven.Select(gs => gs.StackSize + " " + gs.Collectible?.Code))));
                string worldAfter = SickPage(doctor, sapi, doctor.EvidenceNow(false), folder, Checks.TopicWorld, "", "sick-world-after-bag-fix");
                t.Check("sick bags: the card is gone after the fix", !worldAfter.Contains(bagCard) && worldAfter.Contains("bag slots"), First(worldAfter, "bag slots"));
            }

            // The fixes, on the real Mods folder.
            string Arg(string name) { ModFile f = ev.Folder.Files.FirstOrDefault(x => x.Name == name); return f == null ? "?/" + name : Checks.FileArg(ev.Folder, f); }
            string Where(string name) => ev.Folder.Files.FirstOrDefault(x => x.Name == name)?.Path ?? "";
            bool Ok(string outcome) => !outcome.StartsWith(DoctorReport.WarnMark);
            string slash = Where("doctor-sick-backslash.zip"), nested = Where("doctor-sick-nested.zip"), wrapped = Where("doctor-sick-wrapped.zip");
            string r1 = doctor.RunFix("doctor:repack", Arg("doctor-sick-backslash.zip"), null, "en", ev);
            t.Check("sick fix: the backslash zip repacked", Ok(r1) && FolderScan.Look(slash) is ModFile a && !a.Backslashes && !a.Broken, r1);
            string r2 = doctor.RunFix("doctor:repack", Arg("doctor-sick-nested.zip"), null, "en", ev);
            t.Check("sick fix: the nested zip repacked", Ok(r2) && FolderScan.Look(nested) is ModFile b && b.NestedFolder == null && b.ModId == "doctorsicknested", r2);
            string r3 = doctor.RunFix("doctor:unwrap", Arg("doctor-sick-wrapped.zip"), null, "en", ev);
            t.Check("sick fix: the inner zip taken out", Ok(r3) && !File.Exists(wrapped) && File.Exists(Path.Combine(Path.GetDirectoryName(wrapped), "doctorwrapped_1.0.0.zip")), r3);
            string r4 = doctor.RunFix("doctor:move-file", Arg("doctor-sick-notamod.zip"), null, "en", ev);
            string r5 = doctor.RunFix("doctor:move-file", Arg("doctor-sick-corrupt.zip"), null, "en", ev);
            string r6 = doctor.RunFix("doctor:move-file", Arg("doctor-sick-packed.rar"), null, "en", ev);
            t.Check("sick fix: three files that aren't mods moved aside", Ok(r4) && Ok(r5) && Ok(r6) && !File.Exists(Where("doctor-sick-notamod.zip")) && !File.Exists(Where("doctor-sick-corrupt.zip")) && !File.Exists(Where("doctor-sick-packed.rar")), r4 + " | " + r5 + " | " + r6);
            string r7 = doctor.RunFix("doctor:move-duplicates", "doctordup", null, "en", ev);
            t.Check("sick fix: the older copy moved, the newer kept", Ok(r7) && !File.Exists(Where("doctordup_1.0.0.zip")) && File.Exists(Where("doctordup_1.1.0.zip")), r7);
            string r8 = doctor.RunFix("doctor:reset-config", "doctorcrashy.json", null, "en", ev);
            t.Check("sick fix: the broken config moved aside", Ok(r8) && !File.Exists(Path.Combine(Vintagestory.API.Config.GamePaths.ModConfig, "doctorcrashy.json")), r8);
            string r9 = doctor.RunFix("doctor:move-file", Arg("doctordup_1.1.0.zip"), null, "en", ev);
            t.Check("sick fix: a mod the game has loaded is not moved", !Ok(r9) && File.Exists(Where("doctordup_1.1.0.zip")), r9);
            string bundled = Where("doctor-sick-bundled.zip");
            string r11 = doctor.RunFix("doctor:strip-libraries", Arg("doctor-sick-bundled.zip"), null, "en", ev);
            t.Check("sick fix: the game's library taken out of a mod, the mod's own files kept", Ok(r11) && FolderScan.Look(bundled) is ModFile c && c.Dlls.Count == 1 && c.Dlls[0] == "SickShared.dll" && c.ModId == "doctorsickbundled", r11);
            string r12 = doctor.RunFix("doctor:strip-libraries", Arg("doctor-sick-shared.zip"), null, "en", ev);
            t.Check("sick fix: a mod with nothing of the game's in it is left alone", !Ok(r12), r12);
            string r13 = doctor.RunFix("doctor:move-file", Arg("doctor-sick-straydll.zip"), null, "en", ev);
            t.Check("sick fix: the zip the game refuses moved aside", Ok(r13) && !File.Exists(Where("doctor-sick-straydll.zip")), r13);
            string r10 = doctor.RunFix("doctor:disable-mod", "doctorcrashy", null, "en", ev);
            t.Check("sick fix: the broken mod switched off for the next start", Ok(r10), r10);

            Evidence after = doctor.EvidenceNow(true);
            string filesAfter = SickPage(doctor, sapi, after, folder, Checks.TopicFiles, "", "sick-files-after-fixes");
            t.Check("sick: after the fixes the Mods folder and the config files are clean", filesAfter.Contains("nothing wrong with them") && filesAfter.Contains("read without a problem"), First(filesAfter, DoctorReport.ProblemMark) + First(filesAfter, DoctorReport.WarnMark));
            int kept = Directory.Exists(Path.Combine(doctor.DataFolder, "backups")) ? Directory.GetFiles(Path.Combine(doctor.DataFolder, "backups"), "*", SearchOption.AllDirectories).Length : 0;
            t.Check("sick: everything that was moved is in the backups, nothing deleted", kept == 11, kept + " files in the backups");

            // The crash reports are the one thing the doctor deletes outright, when its button is pressed.
            string crashFile = Evidence.CrashFile(EnumAppSide.Server);
            bool crashWasThere = File.Exists(crashFile);
            string crashBefore = SickPage(doctor, sapi, after, folder, Checks.TopicCrash, "", "sick-crash-before-delete");
            t.Check("sick fix: the latest crash's card has a button that deletes the crash reports", crashBefore.Contains("fix doctor:delete-crashes") && crashBefore.Contains("Delete this crash report"), First(crashBefore, "Delete"));
            string rd = doctor.RunFix("doctor:delete-crashes", "", null, "en", after);
            string crashAfter = SickPage(doctor, sapi, doctor.EvidenceNow(true), folder, Checks.TopicCrash, "", "sick-crash-after-delete");
            t.Check("sick fix: it deletes the file and says how many reports were in it; the page then has none", crashWasThere && Ok(rd) && rd.Contains("Deleted server-crash.log, with 1 crash report(s) in it") && !File.Exists(crashFile)
                && crashAfter.Contains("No crash reports") && !crashAfter.Contains("doctor:delete-crashes") && !doctor.NewCrashThisSession, rd + " / " + First(crashAfter, "crash"));
            string rdAgain = doctor.RunFix("doctor:delete-crashes", "", null, "en", after);
            t.Check("sick fix: asked again, it says there is nothing to delete", rdAgain.Contains("There is no server-crash.log to delete"), rdAgain);
            t.Check("sick fix: nothing else in the Logs folder was touched", File.Exists(Path.Combine(Vintagestory.API.Config.GamePaths.Logs, "server-main.log")));
        }

        const string WorldGenFixtureLog = @"21.11.2026 10:00:00 [Notification] Server logger started.
21.11.2026 10:00:00 [Notification] Game Version: v1.22.7 (Stable)
21.11.2026 10:00:03 [Error] The following exception occurred while initialising structure for worldgen: beta-nofile
21.11.2026 10:00:03 [Error] Exception: Asset beta:worldgen/schematics/missing.json could not be found
   at Vintagestory.ServerMods.WorldGenStructure.Init(ICoreServerAPI api, WorldGenStructuresConfig scfg) in VSEssentials\Systems\WorldGen\WorldGenStructure.cs:line 120
21.11.2026 10:00:03 [Error] The following exception occurred while initialising structure for worldgen: alpha-fine
21.11.2026 10:00:03 [Error] Exception: Something else went wrong in there
   at Vintagestory.ServerMods.WorldGenStructure.Init(ICoreServerAPI api, WorldGenStructuresConfig scfg) in VSEssentials\Systems\WorldGen\WorldGenStructure.cs:line 131
21.11.2026 10:00:03 [Error] The following exception occurred while initialising structure for worldgen: whoknows
21.11.2026 10:00:03 [Error] Exception: The given key 'x' was not present in the dictionary.
21.11.2026 10:00:03 [Error] Error during Init worldgen for Vintagestory.ServerMods.GenStructures
21.11.2026 10:00:03 [Error] Exception: Object reference not set to an instance of an object.
   at Vintagestory.ServerMods.GenStructures.LoadStructures() in VSEssentials\Systems\WorldGen\Standard\ChunkGen\6.GenStructures\GenStructures.cs:line 184
   at Vintagestory.ServerMods.GenStructures.initWorldGen() in VSEssentials\Systems\WorldGen\Standard\ChunkGen\6.GenStructures\GenStructures.cs:line 118
21.11.2026 10:00:04 [Warning] Block schematic file beta:worldgen/schematics/bhut.json uses blocks that could no longer be found. These will turn into air blocks! (affected: beta:ghostwall,gone:lamp)
21.11.2026 10:00:04 [Warning] Block schematic file omega:rooms/hall.json uses items that could no longer be found. These will turn into unknown items! (affected: omega:key)
21.11.2026 10:00:04 [Warning] Block patch Nr. 12: Unable to resolve block with code gone:flower-poppy. Will ignore.
21.11.2026 10:00:04 [Warning] Deposit gone:worldgen/deposits/tin.json: No block with code/wildcard 'gone:ore-tin-*' was found (unresolved code: gone:ore-tin-*)
21.11.2026 10:00:04 [Error] Could not find dependent structure nowhere to generate structure: deltalost. Make sure that the dependent structure is before this one in the list.
21.11.2026 10:00:04 [Error] You will need to add them manually by running /wgen story setpos nowhere and /wgen story setpos deltalost at two different locations about at least 1000 blocks apart.
21.11.2026 10:00:05 [Notification] Starting world generators...
";

        // As the game writes them (ServerSystemSupplyChunks.runGenerators, 1.22): the error's first line, then "Exception " and the exception as text.
        const string WorldGenFixtureLandLog = @"21.11.2026 10:00:00 [Notification] Server logger started.
21.11.2026 10:00:06 [Worldgen] An error was thrown in pass TerrainFeatures when generating chunk column X=15998,Z=15998 in world 'test' with seed 12345
Exception System.NullReferenceException: Object reference not set to an instance of an object.
   at Vintagestory.ServerMods.GenStructures.TryGenVillages(IMapRegion region, Int32 chunkX, Int32 chunkZ, Boolean postPass, ITreeAttribute chunkGenParams) in VSEssentials\Systems\WorldGen\Standard\ChunkGen\6.GenStructures\GenStructures.cs:line 453
   at Vintagestory.ServerMods.GenStructures.OnChunkColumnGen(IChunkColumnGenerateRequest request) in VSEssentials\Systems\WorldGen\Standard\ChunkGen\6.GenStructures\GenStructures.cs:line 290


21.11.2026 10:00:06 [Worldgen] An error was thrown in pass TerrainFeatures when generating chunk column X=15999,Z=15998 in world 'test' with seed 12345
Exception System.NullReferenceException: Object reference not set to an instance of an object.
   at Vintagestory.ServerMods.GenStructures.TryGenVillages(IMapRegion region, Int32 chunkX, Int32 chunkZ, Boolean postPass, ITreeAttribute chunkGenParams) in VSEssentials\Systems\WorldGen\Standard\ChunkGen\6.GenStructures\GenStructures.cs:line 453
   at Vintagestory.ServerMods.GenStructures.OnChunkColumnGen(IChunkColumnGenerateRequest request) in VSEssentials\Systems\WorldGen\Standard\ChunkGen\6.GenStructures\GenStructures.cs:line 290


21.11.2026 10:00:06 [Worldgen] An error was thrown in pass TerrainFeatures when generating chunk column X=15999,Z=15999 in world 'test' with seed 12345
Exception System.NullReferenceException: Object reference not set to an instance of an object.
   at Vintagestory.ServerMods.GenStructures.OnChunkColumnGenPostPass(IChunkColumnGenerateRequest request) in VSEssentials\Systems\WorldGen\Standard\ChunkGen\6.GenStructures\GenStructures.cs:line 260
   at VintageDoctor.LandWatch.Timed.RunColumn(IChunkColumnGenerateRequest request)
   at Vintagestory.Server.ServerSystemSupplyChunks.runGenerators(ChunkColumnLoadRequest chunkRequest, Int32 forPass) in VintagestoryLib\Server\Systems\World\LoadThread\SupplyChunks.cs:line 1964


21.11.2026 10:00:07 [Worldgen] An error was thrown in pass Vegetation when generating chunk column X=16001,Z=15990 in world 'test' with seed 12345
Exception System.IndexOutOfRangeException: Index was outside the bounds of the array.
   at VintageDoctor.SelfTest.Run(VintageDoctorSystem doctor, ICoreServerAPI sapi) in x.cs:line 1


21.11.2026 10:00:08 [Notification] Something else
";

        static int testLandCalls;

        /// <summary>A step in making land that is the self-test's own, for the measured run to find and trace to this mod.</summary>
        static void TestLandStep(IChunkColumnGenerateRequest request)
        {
            System.Threading.Interlocked.Increment(ref testLandCalls);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (watch.Elapsed.TotalMilliseconds < 3) System.Threading.Thread.SpinWait(200);
        }

        /// <summary>Waits for a measured run of making land to end (it ends by itself after a while if the game never answers), then carries on.</summary>
        static void WhenLandIsMeasured(VintageDoctorSystem doctor, ICoreServerAPI sapi, Action then)
        {
            int waited = 0;
            Action<float> look = null;
            look = _ =>
            {
                if (doctor.Land != null && doctor.Land.Running && waited++ < 110) { sapi.Event.RegisterCallback(look, 1000); return; }
                then();
            };
            look(0);
        }

        /// <summary>What a measured run of making land found on the real server: every step timed, and the timers gone again.</summary>
        static void MeasuredLand(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder, bool sick)
        {
            LandWatch land = doctor.Land;
            LandWatch.Result r = land.Last;
            string kind = sick ? "sick land: " : "land real: ";
            t.Check(kind + "the measured run ended and left a result", !land.Running && r != null, land.Error);
            if (r == null) return;
            string Steps(IEnumerable<LandWatch.Step> steps) => string.Join(" | ", steps.Select(s => s.Name + " " + (s.Pass ?? s.Kind) + " x" + s.Calls + " " + s.Ms.ToString("0.00") + "ms" + (s.Errors > 0 ? " " + s.Errors + " errors" : "") + (s.Mod != null ? " [" + s.Mod + "]" : "")));
            File.WriteAllText(Path.Combine(folder, "land-measured.txt"), "pieces " + r.SpotsDone + "/" + r.Spots + (r.TimedOut ? ", timed out" : "") + ", " + r.Seconds.ToString("0.0") + " s, a piece " + r.PieceMs.ToString("0.00") + " ms, a region "
                + r.RegionMs.ToString("0") + " ms, " + r.Errors + " errors\n" + string.Join("\n", r.Steps.OrderByDescending(s => s.Ms).Select(s => Steps(new[] { s }))) + "\n");
            t.Check(kind + "the game made the test land asked for", r.SpotsDone == r.Spots && r.Spots >= 1 && !r.TimedOut, r.SpotsDone + " of " + r.Spots + (r.TimedOut ? ", gave up waiting" : "") + " in " + r.Seconds.ToString("0.0") + " s");
            var ran = r.PerPiece.ToList();
            t.Check(kind + "the game's own steps were timed, in every pass that has any", ran.Count(s => s.Mod == null) >= 8 && r.PieceMs > 0 && ran.Any(s => s.Pass == "Terrain" && s.Calls >= 9) && ran.Any(s => s.Pass == "TerrainFeatures")
                && ran.Any(s => s.Pass == "Vegetation") && ran.Any(s => s.Kind == "mapchunk"), ran.Count + " steps ran, a piece takes " + r.PieceMs.ToString("0.00") + " ms: " + Steps(ran.OrderByDescending(s => s.Ms).Take(6)));
            // No timer is left in the game's lists.
            int left = 0, steps = 0;
            IWorldGenHandler handlers = sapi.Event.GetRegisteredWorldGenHandlers(sapi.WorldManager.SaveGame.WorldType);
            foreach (var list in handlers.OnChunkColumnGen) if (list != null) foreach (var d in list) { steps++; if (d.Target?.GetType().DeclaringType == typeof(LandWatch)) left++; }
            foreach (var d in handlers.OnMapChunkGen) { steps++; if (d.Target?.GetType().DeclaringType == typeof(LandWatch)) left++; }
            foreach (var d in handlers.OnMapRegionGen) { steps++; if (d.Target?.GetType().DeclaringType == typeof(LandWatch)) left++; }
            t.Check(kind + "when the run is over every step is the game's and the mods' own again", left == 0 && land.TimersInPlace == 0 && steps >= r.Steps.Count, left + " timers left among " + steps + " steps; " + r.Steps.Count + " were timed");

            Evidence ev = doctor.EvidenceNow(true);
            string world = doctor.BuildPage(ev, null, "en", Checks.TopicWorld, "").PlainText(sapi.World);
            string perf = doctor.BuildPage(ev, null, "en", Checks.TopicPerf, "").PlainText(sapi.World);
            File.WriteAllText(Path.Combine(folder, (sick ? "sick-" : "") + "page-world-measured.txt"), world);
            t.Check(kind + "the world's page and the performance page show what it found", world.Contains("Making a piece of new land takes") && world.Contains("The slowest steps:") && world.Contains("Measure making land again")
                && Under(perf, "How long making new land takes").Contains("Making a piece of new land takes"), First(world, "Making a piece") + " / " + First(perf, "Making a piece"));
            if (!sick)
            {
                LandWatch.Step mine = r.Steps.FirstOrDefault(s => s.Type == "SelfTest" && s.Method == "TestLandStep");
                t.Check(kind + "a step a mod added is timed and traced to that mod", mine != null && mine.Mod == DoctorApi.ModId && mine.Calls >= 1 && mine.Pass == "Vegetation" && mine.Ms >= 2.5 && testLandCalls >= mine.Calls,
                    mine == null ? "not among the steps" : mine.Calls + " calls, " + mine.Ms.ToString("0.00") + " ms, [" + mine.Mod + "]; called " + testLandCalls + " times in all");
                t.Check(kind + "the page has that mod in its list by mod", world.Contains("By mod:") && Under(world, "Making new land").Contains("Vintage Doctor"), First(world, "By mod") + " / " + First(Under(world, "Making new land"), "Vintage Doctor"));
                // Whether the game's own steps get through land that is only looked at: what this run finds out.
                t.Check(kind + "no step threw an error on the test land", r.Errors == 0, Steps(r.Steps.Where(s => s.Errors > 0)));
                t.Check(kind + "and the game wrote none about making land", ev.WorldGenLog != null && ev.WorldGenLog.Total == 0, ev.WorldGenLog == null ? "not read" : ev.WorldGenLog.Total + " error(s): "
                    + string.Join(" | ", ev.WorldGenLog.Kinds.Take(3).Select(k => k.Pass + " x" + k.Count + " " + k.Error + " @ " + string.Join(" < ", k.Stack.Take(2)))));
            }
            else
            {
                LandWatch.Step slow = r.Steps.FirstOrDefault(s => s.Method == "SlowLand");
                t.Check(kind + "the broken mod's slow step is found and traced to it", slow != null && slow.Mod == "doctorcrashy" && slow.Type == "DoctorCrashySystem" && slow.Calls >= 1 && slow.Ms >= 50,
                    slow == null ? "not among the steps: " + Steps(r.Steps.Where(s => s.Mod != null)) : slow.Calls + " calls, " + slow.Ms.ToString("0.00") + " ms, [" + slow.Mod + "]");
                t.Check(kind + "it is slow enough to be a warning, on the world's page, the check-up and the mod's own page", r.IsSlow("doctorcrashy") && world.Contains(DoctorReport.WarnMark + " Doctor Crashy makes new land slow: its code takes")
                    && doctor.CheckUp(doctor.BuildPage(ev, null, "en", Pages.Overview, ""), ev, null, "en").PlainText(sapi.World).Contains("Doctor Crashy makes new land slow")
                    && doctor.BuildPage(ev, null, "en", Checks.TopicMod, "doctorcrashy").PlainText(sapi.World).Contains("makes new land slow"),
                    "a piece " + r.PieceMs.ToString("0.00") + " ms, Doctor Crashy " + r.ModMs("doctorcrashy").ToString("0.00") + " ms / " + First(world, "makes new land slow"));
                // Structures fail on every piece of land here (the villages file): the run counts what was thrown while it timed.
                t.Check(kind + "the errors the game's structures step throws on this server are counted", r.Errors > 0 && world.Contains("a step threw an error while it was measured"),
                    r.Errors + " errors: " + Steps(r.Steps.Where(s => s.Errors > 0)));
            }
        }

        /// <summary>A mod's system that says which dimensions it keeps, the way the doctor reads it without the mod knowing the doctor.</summary>
        sealed class SaysItsDimensions
        {
            public int[] DimensionsInUse => new[] { 5, 0 };
            public List<int> LayerDimensions = new List<int> { 6, 5 };
            public string PoolDimensions = "not numbers";
        }

        /// <summary>
        /// New land and dimensions: the mods' world generation files read from made-up files, the game's lines about
        /// them from a made-up log, the cards they make, and on the real server what the game itself holds.
        /// </summary>
        static void WorldGenAndDimensions(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder)
        {
            // ---- the files, as five made-up mods have them
            const string hut = "{\"GameVersion\":\"1.22.7\",\"SizeX\":1,\"BlockCodes\":{\"1\":\"game:cobblestone-granite\"},\"ItemCodes\":{},\"Indices\":[0],\"BlockIds\":[1]}";
            var files = new List<(string domain, string path, string text)>
            {
                ("game", "worldgen/structures.json", "{ \"chanceMultiplier\": 0.46, \"rocktypeRemapGroups\": { \"std\": {} }, \"schematicYOffsets\": { \"surface/hut\": -9, \"surface/tower\": -2 }, \"structures\": [ { \"code\": \"ruins\", \"schematics\": [\"surface/hut\"] } ] }"),
                ("game", "worldgen/schematics/surface/hut.json", hut),
                ("game", "worldgen/villages.json", "{ \"chanceMultiplier\": 1, \"villageTypes\": [] }"),
                ("game", "worldgen/storystructures.json", "{ \"rocktypeRemapGroups\": {}, \"schematicYOffsets\": {}, \"structures\": [ { \"code\": \"resonancearchive\" } ] }"),
                ("alpha", "worldgen/structures.json", "{ \"structures\": [ { \"code\": \"alpha-fine\", \"schematics\": [\"ahut\"] } ] }"),
                ("alpha", "worldgen/schematics/ahut.json", "{\"GameVersion\":\"1.19.0\",\"BlockCodes\":{\"1\":\"game:oldname\"},\"ItemCodes\":{\"1\":\"" + DoctorApi.ModId + ":pill\"},\"Indices\":[0,1,2],\"BlockIds\":[1,1,1]}"),
                ("beta", "worldgen/structures.json", "{ \"chanceMultiplier\": 3, \"rocktypeRemapGroups\": {}, \"schematicYOffsets\": { \"surface/hut\": -3, \"surface/tower\": 5, \"bhut\": 1 }, \"structures\": ["
                    + "{ \"code\": \"beta-nofile\", \"schematics\": [\"missing\"] },"
                    + "{ \"code\": \"beta-nomatch\", \"schematics\": [\"nothing/*\"] },"
                    + "{ \"code\": \"beta-none\", \"schematics\": [] },"
                    + "{ \"code\": \"beta-nolayer\", \"schematics\": [\"bhut\"], \"replacewithblocklayers\": [\"soil-low-normal\"] },"
                    + "{ \"code\": \"beta-noinside\", \"schematics\": [\"bhut\"], \"insideblockcodes\": [\"game:nosuchblock\"] },"
                    + "{ \"code\": \"beta-noremap\", \"schematics\": [\"bhut\"], \"rockTypeRemapGroup\": \"nogroup\" },"
                    + "{ \"code\": \"beta-remap-ok\", \"schematics\": [\"game:surface/hut\"], \"rockTypeRemapGroup\": \"std\", \"replacewithblocklayers\": [\"game:soil-low-normal\"] },"
                    + "{ \"code\": \"beta-wild\", \"schematics\": [\"sub/*\"] },"
                    + "{ \"code\": \"ruins\", \"schematics\": [\"bhut\"] } ] }"),
                ("beta", "worldgen/schematics/bhut.json", "{\"GameVersion\":\"1.22.7\",\"SizeX\":2,\"BlockCodes\":{\"1\":\"game:cobblestone-granite\",\"2\":\"beta:ghostwall\",\"3\":\"gone:lamp\"},\"ItemCodes\":{\"1\":\"game:flint\",\"2\":\"beta:lostcoin\"},"
                    + "\"Indices\":[0,1,2],\"BlockIds\":[1,2,3],\"BlockEntities\":{\"5\":\"abc\"},\"Entities\":[\"x\"]}"),
                ("beta", "worldgen/schematics/sub/one.json", hut),
                ("beta", "worldgen/schematics/surface/hut.json", hut),
                ("gamma", "worldgen/schematics/surface/hut.json", hut),
                ("gamma", "worldgen/villages.json", "{ \"chanceMultiplier\": 1 }"),
                ("delta", "worldgen/storystructures.json", "{ \"structures\": ["
                    + "{ \"code\": \"deltaplace\", \"schematics\": [\"dhall\"], \"dependsOnStructure\": \"spawn\" },"
                    + "{ \"code\": \"deltalost\", \"schematics\": [\"dhall\"], \"dependsOnStructure\": \"nowhere\" },"
                    + "{ \"code\": \"deltaearly\", \"schematics\": [\"dhall\"], \"dependsOnStructure\": \"deltalate\" },"
                    + "{ \"code\": \"deltalate\", \"schematics\": [\"dhall\"], \"insideblockcodes\": [\"game:nosuchblock\"] },"
                    + "{ \"code\": \"deltabroken\", \"schematics\": [\"dgone\"], \"dependsOnStructure\": \"resonancearchive\", \"rockTypeRemapGroup\": \"nogroup\" } ] }"),
                ("delta", "worldgen/schematics/dhall.json", hut),
                ("delta", "worldgen/story/deltaplace/structures.json", "{ \"chanceMultiplier\": 1 }"),
                // A structure a mod ships under the game's name (it sits in the mod's assets/game folder).
                ("game", "worldgen/schematics/surface/undername.json", "{\"GameVersion\":\"1.22.7\",\"BlockCodes\":{\"1\":\"epsilon:roof\"},\"ItemCodes\":{},\"Indices\":[0],\"BlockIds\":[1]}"),
            };
            var blocks = new HashSet<string> { "game:soil-low-normal", "game:cobblestone-granite" };
            var items = new HashSet<string> { "game:flint", DoctorApi.ModId + ":pill" };   // an item of a mod that is installed here, the doctor itself
            var src = new WorldGenSource
            {
                Files = begins => files.Where(f => f.path.StartsWith(begins, StringComparison.Ordinal)).ToList(),
                Paths = (domain, begins) => files.Where(f => (domain == null || f.domain == domain) && f.path.StartsWith(begins, StringComparison.Ordinal)).Select(f => (f.domain, f.path)).ToList(),
                Text = (domain, path) => files.Where(f => f.domain == domain && f.path == path).Select(f => f.text).FirstOrDefault(),
                BlockExists = blocks.Contains,
                ItemExists = items.Contains,
                // A structure saved with an older game: the names that changed since are swapped for today's first.
                Rename = (version, b, i) => { if (version == "1.19.0") foreach (int k in b.Keys.ToList()) if (b[k] == "game:oldname") b[k] = "game:cobblestone-granite"; },
                Owner = (domain, path) => domain == "game" && path == "worldgen/schematics/surface/undername.json" ? "epsilon" : null,
            };
            WorldGenScan scan = WorldGenScan.Read(src);
            string Broken() => string.Join(" | ", scan.BrokenFiles.Select(b => b.Domain + ":" + b.Path + " [" + b.System + "] " + string.Join(",", b.Lacks)));
            t.Check("worldgen: the made-up files are read without error", scan.Error == null && scan.Files == 3 && scan.Groups == 10 && scan.SchematicsTotal == 7 && scan.StoryLocations == 5,
                scan.Error ?? scan.Files + " files, " + scan.Groups + " groups, " + scan.SchematicsTotal + " structure files, " + scan.StoryLocations + " story locations");
            t.Check("worldgen: files that stop the game reading every mod's, each with the parts it lacks and what it stops", scan.BrokenFiles.Count == 4
                && scan.BrokenFiles.Any(b => b.Domain == "alpha" && b.System == WorldGenScan.StructuresSystem && b.Lacks.SequenceEqual(new[] { "rocktypeRemapGroups", "schematicYOffsets" }))
                && scan.BrokenFiles.Any(b => b.Domain == "gamma" && b.Path == "worldgen/villages.json" && b.Lacks.SequenceEqual(new[] { "villageTypes" }))
                && scan.BrokenFiles.Any(b => b.Domain == "delta" && b.System == WorldGenScan.StorySystem && b.Lacks.Count == 2)
                && scan.BrokenFiles.Any(b => b.Domain == "delta" && b.Path == "worldgen/story/deltaplace/structures.json" && b.Lacks.SequenceEqual(new[] { "structures" })), Broken());
            string Faults() => string.Join(" | ", scan.GroupFaults.Select(f => f.Domain + " " + f.Code + " " + f.Kind + " " + f.What));
            bool Fault(string code, string kind, string what) => scan.GroupFaults.Any(f => f.Domain == "beta" && !f.Story && f.Code == code && f.Kind == kind && f.What == what);
            bool StoryFault(string code, string kind, string what) => scan.GroupFaults.Any(f => f.Domain == "delta" && f.Story && f.Code == code && f.Kind == kind && f.What == what);
            t.Check("worldgen: story locations that can't be set up (which stops them all) or can never be placed: near nothing, near one that doesn't exist, near one further down the list",
                scan.GroupFaults.Count(f => f.Story) == 5 && StoryFault("deltalost", "nodepend", "nowhere") && StoryFault("deltaearly", "latedepend", "deltalate") && StoryFault("deltalate", "nodepend", "")
                && StoryFault("deltabroken", "nofile", "delta:dgone") && StoryFault("deltabroken", "noremap", "nogroup") && scan.GroupFaults.Count(f => f.Story && !f.NeverPlaced) == 2, Faults());
            t.Check("worldgen: groups of structures the game can't set up, each with why; a name without a mod is the mod's own", scan.GroupFaults.Count(f => !f.Story) == 6
                && Fault("beta-nofile", "nofile", "beta:missing") && Fault("beta-nomatch", "nomatch", "beta:nothing/*") && Fault("beta-none", "nomatch", "")
                && Fault("beta-nolayer", "nolayer", "beta:soil-low-normal") && Fault("beta-noinside", "noinside", "game:nosuchblock") && Fault("beta-noremap", "noremap", "nogroup"), Faults());
            t.Check("worldgen: a group's name two mods use, and the story locations there are", scan.GroupDomains.TryGetValue("ruins", out List<string> ruins) && ruins.SequenceEqual(new[] { "game", "beta" })
                && scan.StoryCodes.SetEquals(new[] { "resonancearchive", "deltaplace", "deltalost", "deltaearly", "deltalate", "deltabroken" }) && scan.VillageCodes.Count == 0, string.Join(",", scan.StoryCodes));
            string Offsets() => string.Join(" | ", scan.OffsetClashes.Select(c => c.Domain + " " + c.Key + " own " + (c.Own?.ToString() ?? "-") + " used " + c.Used + " from " + c.From + (c.HasFile ? "" : " (not its file)")));
            t.Check("worldgen: heights that go by the file's name alone: one a mod gives and the game's wins, one borrowed, one given to a structure that isn't the mod's", scan.OffsetClashes.Count == 3
                && scan.OffsetClashes.Any(c => c.Domain == "beta" && c.Key == "surface/hut" && c.Own == -3 && c.Used == -9 && c.From == "game" && c.HasFile)
                && scan.OffsetClashes.Any(c => c.Domain == "gamma" && c.Key == "surface/hut" && c.Own == null && c.Used == -9 && c.HasFile)
                && scan.OffsetClashes.Any(c => c.Domain == "beta" && c.Key == "surface/tower" && c.Own == 5 && c.Used == -2 && !c.HasFile), Offsets());
            t.Check("worldgen: a mod's own 'how often', which the game doesn't use; the same number as the game's is left alone", scan.IgnoredChances.Count == 1 && scan.IgnoredChances[0].Domain == "beta"
                && scan.IgnoredChances[0].Own == 3 && scan.IgnoredChances[0].Games == 0.46, string.Join(" | ", scan.IgnoredChances.Select(c => c.Domain + " " + c.Path + " " + c.Own + " vs " + c.Games)));
            t.Check("worldgen: the structures themselves are looked into later, a few at a time", !scan.SchematicsDone && scan.SchematicFaults.Count == 0);
            scan.ReadSchematics(src, -1);
            WorldGenScan.SchematicFault bhut = scan.SchematicFaults.FirstOrDefault(f => f.Domain == "beta"), under = scan.SchematicFaults.FirstOrDefault(f => f.Domain == "epsilon");
            t.Check("worldgen: a structure that names blocks and items that don't exist; one saved with an older game has its names brought up to date first", scan.SchematicsDone && scan.SchematicsRead == 7
                && scan.SchematicFaults.Count == 2 && bhut != null && bhut.Path == "worldgen/schematics/bhut.json" && bhut.Blocks.SequenceEqual(new[] { "beta:ghostwall", "gone:lamp" })
                && bhut.Items.SequenceEqual(new[] { "beta:lostcoin" }),
                scan.SchematicsRead + " read; " + string.Join(" | ", scan.SchematicFaults.Select(f => f.Domain + ":" + f.Path + " " + string.Join(",", f.Blocks) + " / " + string.Join(",", f.Items))));
            t.Check("worldgen: a structure a mod ships under the game's name is that mod's, not the game's", under != null && under.FileDomain == "game" && under.Path == "worldgen/schematics/surface/undername.json"
                && under.Blocks.SequenceEqual(new[] { "epsilon:roof" }), under == null ? "not found" : under.FileDomain + ":" + under.Path);
            t.Check("worldgen: whose blocks and items a mod's structures are built from, besides the game's and its own", scan.BuiltFrom.TryGetValue("alpha", out Dictionary<string, int> alphaFrom) && alphaFrom.Count == 1
                && alphaFrom[DoctorApi.ModId] == 1 && scan.BuiltFrom.TryGetValue("beta", out Dictionary<string, int> betaFrom) && betaFrom.ContainsKey("gone") && !scan.BuiltFrom.ContainsKey("gamma") && !scan.BuiltFrom.ContainsKey("epsilon"),
                string.Join(" | ", scan.BuiltFrom.Select(kv => kv.Key + ": " + string.Join(",", kv.Value.Select(v => v.Key + " " + v.Value)))));
            t.Check("worldgen: a structure file's names are read without the rest of it", WorldGenScan.Header("{\"Indices\":[1,2,3],\"gameversion\":\"1.20.1\",\"blockcodes\":{\"7\":\"game:a\",\"x\":\"game:b\",\"8\":5},\"BlockEntities\":{\"1\":{\"a\":[1]}},\"ItemCodes\":{\"2\":\"game:c\"}}",
                out string hv, out Dictionary<int, string> hb, out Dictionary<int, string> hi) && hv == "1.20.1" && hb.Count == 1 && hb[7] == "game:a" && hi.Count == 1 && hi[2] == "game:c"
                && !WorldGenScan.Header("[1,2]", out _, out _, out _));
            var empty = WorldGenScan.Read(new WorldGenSource { Files = b => throw new InvalidOperationException("no files here"), Paths = (d, b) => new List<(string, string)>(), Text = (d, p) => null, BlockExists = c => true, ItemExists = c => true });
            t.Check("worldgen: files that can't be read are said, not thrown", empty.Error != null && empty.Error.Contains("no files here"), empty.Error);

            // ---- the game's own lines
            LogScan log = LogScan.FromText(WorldGenFixtureLog, doctor.Snapshot());
            WorldGenFailure failed = log.WorldGenFailures.FirstOrDefault();
            t.Check("worldgen log: a part of world generation that failed to start, with its error and trace", log.WorldGenFailures.Count == 1 && failed.System == "Vintagestory.ServerMods.GenStructures"
                && failed.ShortSystem == "GenStructures" && failed.Error == "Object reference not set to an instance of an object." && failed.Stack.Count == 2,
                failed == null ? "none" : failed.System + " / " + failed.Error + " / " + failed.Stack.Count + " frames");
            t.Check("worldgen log: groups of structures the game gave up on, each with its error", log.StructureFailures.Count == 3 && log.StructureFailures[0].code == "beta-nofile"
                && log.StructureFailures[0].error.StartsWith("Asset beta:worldgen/schematics/missing.json") && log.StructureFailures[2].code == "whoknows" && log.StructureFailures[2].error.StartsWith("The given key"),
                string.Join(" | ", log.StructureFailures.Select(f => f.code + ": " + f.error)));
            t.Check("worldgen log: structures the game found blocks or items missing in", log.SchematicLosses.Count == 2 && log.SchematicLosses[0].file == "beta:worldgen/schematics/bhut.json" && !log.SchematicLosses[0].items
                && log.SchematicLosses[0].affected == "beta:ghostwall,gone:lamp" && log.SchematicLosses[1].items && log.SchematicLosses[1].affected == "omega:key",
                string.Join(" | ", log.SchematicLosses.Select(l => l.file + (l.items ? " items " : " blocks ") + l.affected)));
            t.Check("worldgen log: those lines are set aside for the cards about new land, and what the game leaves out of it stays among the warnings", log.WorldGenLinesSetAside == 10
                && log.StoryUnplaced.Count == 1 && log.StoryUnplaced[0].code == "deltalost" && log.StoryUnplaced[0].near == "nowhere"
                && !log.Issues.Any(i => i.Message.Contains("Init worldgen") || i.Message.Contains("initialising structure") || i.Message.StartsWith("Exception: ") || i.Message.Contains("dependent structure") || i.Message.Contains("/wgen story"))
                && log.Issues.Count(i => i.Message.StartsWith("Block patch Nr.") || i.Message.StartsWith("Deposit ") || i.Message.StartsWith("Block schematic file ")) == 4,
                log.WorldGenLinesSetAside + " set aside; left: " + string.Join(" | ", log.Issues.Select(i => LogScan.Shorten(i.Message, 60))));
            WorldGenErrors land = WorldGenErrors.FromText(WorldGenFixtureLandLog, doctor.Snapshot());
            WorldGenErrors.Kind structures = land.Kinds.FirstOrDefault(k => k.Pass == "TerrainFeatures"), plants = land.Kinds.FirstOrDefault(k => k.Pass == "Vegetation");
            WorldGenErrors.Kind timed = land.Kinds.FirstOrDefault(k => k.Stack.Any(s => s.Contains("OnChunkColumnGenPostPass")));
            t.Check("worldgen log: an error thrown while the doctor timed the steps isn't the doctor's: its timer is left out of the trace", timed != null && timed.Mod == null && timed.Stack.Count == 2
                && !timed.Stack.Any(s => s.Contains("LandWatch")), timed == null ? "not found" : "[" + timed.Mod + "] " + string.Join(" < ", timed.Stack));
            t.Check("worldgen log: land made with errors: the same error is one kind with a count, its step, where it first happened and whose code it was", land.Total == 4 && land.Kinds.Count == 3
                && structures != null && structures.Count == 2 && structures.Column == "15998, 15998" && structures.Error == "System.NullReferenceException: Object reference not set to an instance of an object."
                && structures.Stack.Count == 2 && structures.Mod == null && plants != null && plants.Count == 1 && plants.Mod == DoctorApi.ModId && plants.Error.StartsWith("System.IndexOutOfRangeException: Index was outside"),
                land.Total + " errors, " + land.Kinds.Count + " kinds: " + string.Join(" | ", land.Kinds.Select(k => k.Pass + " x" + k.Count + " at " + k.Column + " [" + k.Mod + "] " + k.Error + " (" + k.Stack.Count + " frames)")));
            WorldGenErrors bare = WorldGenErrors.FromText("An error was thrown in pass Terrain when generating chunk column X=1,Z=-2 in world 'w' with seed 5\nException System.NullReferenceException: nothing there\n   at A.B.C()\n"
                + "4.12.2026 09:00:00 [Error] An error was thrown in pass Vegetation when generating chunk column X=3,Z=4 in world 'w' with seed 5\n4.12.2026 09:00:00 [Error] Exception: something else\n   at D.E.F()\n   at G.H.I()\n"
                + "4.12.2026 09:00:01 [Error] Exception: this one is another error's\n   at J.K.L()\n", null);
            // The game's record of an error sometimes stops at its own loop (seen on the sick server: 144 of 338 in one run).
            string Thrown(string pass, string error, params string[] frames) => "4.12.2026 09:00:00 [Worldgen] An error was thrown in pass " + pass + " when generating chunk column X=7,Z=8 in world 'w' with seed 5\nException " + error + "\n"
                + string.Concat(frames.Select(f => "   at " + f + "\n")) + "\n";
            const string loop = "Vintagestory.Server.ServerSystemSupplyChunks.runGenerators(ChunkColumnLoadRequest chunkRequest, Int32 forPass) in SupplyChunks.cs:line 196", nre = "System.NullReferenceException: Object reference not set to an instance of an object.",
                ioe = "System.InvalidOperationException: Nope";
            WorldGenErrors stops = WorldGenErrors.FromText("4.12.2026 09:00:00 [Notification] Server logger started.\n"
                + Thrown("TerrainFeatures", nre, "Vintagestory.ServerMods.GenStructures.TryGenVillages(IMapRegion region) in GenStructures.cs:line 453", "Vintagestory.ServerMods.GenStructures.OnChunkColumnGen(IChunkColumnGenerateRequest request) in GenStructures.cs:line 291", loop)
                + Thrown("TerrainFeatures", nre, "Vintagestory.ServerMods.GenStructures.TryGenVillages(IMapRegion region) in GenStructures.cs:line 453", "Vintagestory.ServerMods.GenStructures.OnChunkColumnGenPostPass(IChunkColumnGenerateRequest request) in GenStructures.cs:line 260", loop)
                + Thrown("TerrainFeatures", nre, "Vintagestory.ServerMods.GenStructures.OnChunkColumnGen(IChunkColumnGenerateRequest request) in GenStructures.cs:line 291", loop)
                + Thrown("TerrainFeatures", nre, loop) + Thrown("TerrainFeatures", nre, loop)
                + Thrown("Vegetation", nre, loop)
                + Thrown("TerrainFeatures", ioe, "ModA.Gen.OnColumn(IChunkColumnGenerateRequest request)", loop) + Thrown("TerrainFeatures", ioe, "ModB.Gen.OnColumn(IChunkColumnGenerateRequest request)", loop) + Thrown("TerrainFeatures", ioe, loop), null);
            string Stops() => string.Join(" | ", stops.Kinds.Select(k => k.Pass + " " + LogScan.Shorten(k.Error, 40) + " x" + k.Count + (k.Unplaced > 0 ? " (" + k.Unplaced + " without their step)" : "") + (k.Bare ? " bare" : "") + " " + k.Stack.Count + " frames"));
            WorldGenErrors.Kind villages = stops.Kinds.FirstOrDefault(k => k.Stack.Any(f => f.Contains("TryGenVillages")));
            t.Check("worldgen log: errors recorded without the step that threw them are counted with the others of that pass and that exception when those all come from one step", stops.Total == 9 && stops.Kinds.Count == 6
                && villages != null && villages.Count == 4 && villages.Unplaced == 2 && !villages.Bare && stops.Kinds.Sum(k => k.Count) == 9, Stops());
            t.Check("worldgen log: and are left on their own, saying so, when no other error is like them or the others come from more than one step",
                stops.Kinds.Count(k => k.Bare) == 2 && stops.Kinds.Any(k => k.Bare && k.Pass == "Vegetation" && k.Count == 1) && stops.Kinds.Any(k => k.Bare && k.Pass == "TerrainFeatures" && k.Error == ioe && k.Count == 1), Stops());
            t.Check("worldgen log: the same without dates, and with the exception as an entry of its own", bare.Kinds.Count == 2 && bare.Kinds[0].Column == "1, -2" && bare.Kinds[0].Error == "System.NullReferenceException: nothing there"
                && bare.Kinds[0].Stack.Count == 1 && bare.Kinds[1].Pass == "Vegetation" && bare.Kinds[1].Error == "something else" && bare.Kinds[1].Stack.Count == 2,
                string.Join(" | ", bare.Kinds.Select(k => k.Pass + " " + k.Column + " / " + k.Error + " / " + k.Stack.Count)));

            // ---- the cards
            string Cards(bool full, string onlyMod, WorldGenScan s, LogScan l, WorldGenErrors made, Checks.WorldGenState state, List<(string item, string name, string wants)> maps)
            {
                var ev = new Evidence { Side = EnumAppSide.Server, Mods = doctor.Snapshot(), Log = l ?? LogScan.FromText("", doctor.Snapshot()) };
                var x = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Topic = Checks.TopicWorld, Ev = ev, ListAll = true };
                Checks.WorldGenCards(x, full, onlyMod, s, l, made, state, maps, src);
                return x.R.PlainText(sapi.World);
            }
            var theMaps = new List<(string item, string name, string wants)>
            {
                ("beta:deadmap", "Map to nowhere", "beta-nowhere"), ("game:locatormap-archive", "Map", "resonancearchive"), ("beta:okmap", "Ruin map", "ruins"), ("beta:filemap", null, "bhut.json"),
            };
            var theState = new Checks.WorldGenState { StructuresUnread = true, MissingStory = new List<string> { "resonancearchive" }, StoryAsked = true };
            string page = Cards(true, null, scan, log, land, theState, theMaps);
            File.WriteAllText(Path.Combine(folder, "worldgen-cards.txt"), page);
            t.Check("worldgen cards: the part that failed to start is a problem, with the game's error and the files that did it", page.Contains(DoctorReport.ProblemMark + " A part of world generation failed to start: structures (ruins, villages, traders)")
                && page.Contains("Vintagestory.ServerMods.GenStructures: Object reference not set to an instance of an object.") && page.Contains("alpha's file worldgen/structures.json has no 'rocktypeRemapGroups', 'schematicYOffsets'")
                && page.Contains("gamma's file worldgen/villages.json has no 'villageTypes'") && page.Contains("delta's file worldgen/story/deltaplace/structures.json has no 'structures'")
                && page.Contains("One file without them stops it reading all of them") && page.Contains("Take alpha, gamma and delta out until it is fixed"), First(page, "failed to start") + " / " + First(page, "'s file") + " / " + First(page, "Take "));
            t.Check("worldgen cards: a file that will stop another part, which the log doesn't show failing", page.Contains(DoctorReport.ProblemMark + " delta will stop the game reading story locations: its file worldgen/storystructures.json has no 'rocktypeRemapGroups', 'schematicYOffsets'")
                && !page.Contains("The game has no structures to place"), First(page, "will stop"));
            t.Check("worldgen cards: a story location that can't be set up stops them all, and is a problem", page.Contains(DoctorReport.ProblemMark + " delta will stop the game setting up every story location: 1 of its own can't be set up")
                && page.Contains("deltabroken: its structure file delta:dgone isn't there") && page.Contains("deltabroken: the list of rock replacements 'nogroup' it names doesn't exist")
                && page.Contains("doesn't carry on past one it can't set up"), First(page, "every story location") + " / " + First(page, "deltabroken"));
            t.Check("worldgen cards: story locations that can never be placed, each with why", page.Contains(DoctorReport.WarnMark + " delta: 3 story location(s) of its own can never be placed")
                && page.Contains("deltalost: it is to be placed near the story location 'nowhere', which doesn't exist") && page.Contains("deltaearly: it is to be placed near the story location 'deltalate', which comes after it in the list")
                && page.Contains("deltalate: it doesn't say what it is to be placed near") && !page.Contains("deltaplace:"), First(page, "can never be placed") + " / " + First(page, "deltaearly"));
            {
                LogScan storyLog = LogScan.FromText("21.11.2026 10:00:00 [Notification] Server logger started.\n21.11.2026 10:00:03 [Error] Error during Init worldgen for Vintagestory.GameContent.GenStoryStructures\n"
                    + "21.11.2026 10:00:03 [Error] Exception: Asset delta:worldgen/schematics/dgone.json could not be found\n   at Vintagestory.ServerMods.WorldGenStructureBase.LoadSchematics[T](ICoreAPI api) in x.cs:line 358\n", doctor.Snapshot());
                string storyPage = Cards(true, null, scan, storyLog, null, new Checks.WorldGenState(), null);
                t.Check("worldgen cards: when the log shows the story locations failing to start, the location that did it is named there and not a second time",
                    storyPage.Contains(DoctorReport.ProblemMark + " A part of world generation failed to start: story locations") && storyPage.Contains("delta's file worldgen/storystructures.json has no")
                    && storyPage.Contains("delta's story location deltabroken: its structure file delta:dgone isn't there") && !storyPage.Contains("will stop the game setting up every story location")
                    && !storyPage.Contains("will stop the game reading story locations") && storyPage.Contains("Story locations aren't placed"), First(storyPage, "failed to start") + " / " + First(storyPage, "story location deltabroken"));
            }
            t.Check("worldgen cards: land made with errors: what follows from the failed part is one card however many places trip over it, and a mod's own error another", page.Contains(DoctorReport.ProblemMark + " Making new land goes wrong: 3 error(s) in the step structures and caves (TerrainFeatures)")
                && page.Split('\n').Count(l => l.Contains("Making new land goes wrong")) == 2 && page.Split('\n').Count(l => l.Contains("This follows from the part of world generation that failed to start.")) == 1
                && page.Contains("First at chunk column 15998, 15998. The game writes these to server-worldgen.log.")
                && page.Contains("Making new land goes wrong: 1 error(s) in the step plants and creatures (Vegetation)") && page.Contains("The error comes from Vintage Doctor's code."), First(page, "goes wrong") + " / " + First(page, "follows") + " / " + First(page, "comes from"));
            t.Check("worldgen cards: a mod's groups the game can't set up, each in plain words, with the slip of a missing 'game:' pointed out", page.Contains(DoctorReport.WarnMark + " beta: 6 group(s) of structures can't be set up")
                && page.Contains("beta-nofile: its structure file beta:missing isn't there") && page.Contains("beta-nomatch: no structure file matches beta:nothing/*") && page.Contains("beta-none: it names no structure files")
                && page.Contains("beta-nolayer: the ground block beta:soil-low-normal it should blend into doesn't exist") && page.Contains("The game has a block called soil-low-normal: 'game:soil-low-normal' would find it.")
                && page.Contains("beta-noinside: the block game:nosuchblock it must be placed in doesn't exist") && page.Contains("beta-noremap: the list of rock replacements 'nogroup' it names doesn't exist")
                && page.Contains("The game's need 'game:' in front"), First(page, "can't be set up") + " / " + First(page, "beta-nolayer") + " / " + First(page, "would find it"));
            t.Check("worldgen cards: what the game gave up on and the files don't explain is said from the log; what they do explain isn't said twice", page.Contains(DoctorReport.WarnMark + " The game gave up on alpha's group of structures 'alpha-fine'")
                && page.Contains("Something else went wrong in there") && page.Contains("The game gave up on the group of structures 'whoknows'") && !page.Contains("group of structures 'beta-nofile'"), First(page, "gave up on"));
            t.Check("worldgen cards: structures that name things that don't exist, and the mods that would have them", page.Contains(DoctorReport.WarnMark + " beta: 1 structure(s) name 3 block(s) or item(s) that don't exist")
                && page.Contains("beta:ghostwall (in 1 structure(s))") && page.Contains("Some belong to mods that aren't installed: gone")
                && page.Contains("The game went to build 1 more structure(s) and found blocks or items missing") && page.Contains("omega:rooms/hall.json: omega:key") && !page.Contains("bhut.json: beta:ghostwall"),
                First(page, "that don't exist") + " / " + First(page, "aren't installed") + " / " + First(page, "went to build"));
            t.Check("worldgen cards: a structure shipped under the game's name is told to the mod that ships it, with the name it goes by", page.Contains(DoctorReport.WarnMark + " epsilon: 1 structure(s) name 1 block(s) or item(s) that don't exist")
                && page.Contains("1 of them it ships under another name than its own: game:worldgen/schematics/surface/undername.json"), First(page, "epsilon: 1") + " / " + First(page, "another name"));
            t.Check("worldgen cards: structures built with another mod's things that the mod doesn't list as needed; a mod that isn't installed is the missing blocks' business", page.Contains(DoctorReport.InfoMark
                + " alpha's structures are built with blocks or items from Vintage Doctor, which it doesn't list as needed") && page.Contains("Vintage Doctor: in 1 of its structure(s)") && !page.Contains("from gone"),
                First(page, "built with"));
            t.Check("worldgen cards: heights someone else chose", page.Contains(DoctorReport.WarnMark + " beta: 1 structure(s) are placed at a height someone else chose")
                && page.Contains("surface/hut: the mod says -3, but the game itself said -9 for a structure of the same name first") && page.Contains("surface/tower: the mod says 5, but the structure isn't its own and the game itself said -2 first")
                && page.Contains(DoctorReport.WarnMark + " gamma: 1 structure(s) are placed at a height someone else chose") && page.Contains("surface/hut: the height offset -9 is used, which the game itself gives to a structure of the same name"),
                First(page, "someone else chose") + " / " + First(page, "surface/tower") + " / " + First(page, "is used"));
            t.Check("worldgen cards: a map that leads nowhere; one to a group, to a story location or to one structure file is left alone", page.Contains(DoctorReport.WarnMark + " Map to nowhere (beta:deadmap) can never find anything: it looks for structures called 'beta-nowhere', which nothing makes")
                && !page.Contains("okmap") && !page.Contains("locatormap-archive") && !page.Contains("filemap"), First(page, "can never find"));
            t.Check("worldgen cards: story locations that found no room, with the command that places one", page.Contains(DoctorReport.WarnMark + " 1 story location(s) could not be placed in this world: resonancearchive")
                && page.Contains("/wgen story setpos [name]"), First(page, "story location(s)"));
            t.Check("worldgen cards: plants and ore left out for want of their blocks", page.Contains(DoctorReport.WarnMark + " World generation leaves out 2 thing(s) whose blocks don't exist") && page.Contains("gone:flower-poppy") && page.Contains("gone:ore-tin-*"),
                First(page, "leaves out"));
            t.Check("worldgen cards: a group's name two use, and a mod's own 'how often' the game ignores, are things to know", page.Contains(DoctorReport.InfoMark + " 1 name(s) of groups of structures are used by more than one mod")
                && page.Contains("ruins: the game itself, beta") && page.Contains(DoctorReport.InfoMark + " beta sets how often structures are placed ('chanceMultiplier' 3 in worldgen/structures.json), which the game doesn't use: it takes its own, 0.46"),
                First(page, "more than one mod") + " / " + First(page, "ruins:") + " / " + First(page, "how often"));
            t.Check("worldgen cards: nothing in them is a text missing from the lang file, or a character the game's font may lack", !System.Text.RegularExpressions.Regex.IsMatch(page, @"vintagedoctor:[a-z]+-[a-z0-9-]+")
                && Undrawable(GameFont.Drawable(page)).Length == 0, Undrawable(GameFont.Drawable(page)));
            string betas = Cards(false, "beta", scan, log, land, theState, theMaps), gammas = Cards(false, "gamma", scan, log, land, theState, theMaps), nobodys = Cards(false, "zeta", scan, log, land, theState, theMaps);
            t.Check("worldgen cards: a mod's own page has what is about that mod and nothing else", betas.Contains("beta: 6 group(s) of structures can't be set up") && betas.Contains("Map to nowhere") && betas.Contains("sets how often")
                && !betas.Contains("alpha") && !betas.Contains("gamma") && !betas.Contains("story location(s)") && !betas.Contains("leaves out")
                && gammas.Contains("A part of world generation failed to start") && gammas.Contains("gamma: 1 structure(s) are placed at a height") && !gammas.Contains("can't be set up")
                && nobodys.Trim().Length == 0, "beta: " + First(betas, "group(s)") + " / gamma: " + First(gammas, "failed to start") + " / zeta: " + nobodys.Trim().Length + " chars");
            string checkupCards = Cards(false, null, scan, log, land, theState, theMaps);
            t.Check("worldgen cards: the check-up has the same findings but not what is only for a mod's author", checkupCards.Contains("failed to start") && checkupCards.Contains("can't be set up") && !checkupCards.Contains("sets how often")
                && !checkupCards.Contains("built with"), First(checkupCards, "how often") + " / " + First(checkupCards, "built with"));
            var noFailure = LogScan.FromText("", doctor.Snapshot());
            string unread = Cards(true, null, new WorldGenScan(), noFailure, null, new Checks.WorldGenState { StructuresUnread = true }, null);
            t.Check("worldgen cards: the game holding no structures at all is said even when the log doesn't show why", unread.Contains(DoctorReport.ProblemMark + " The game has no structures to place"), unread.Replace("\n", " / "));
            var cleanScan = WorldGenScan.Read(new WorldGenSource { Files = b => files.Where(f => f.domain == "game" && f.path.StartsWith(b, StringComparison.Ordinal)).ToList(),
                Paths = (d, b) => new List<(string, string)>(), Text = (d, p) => null, BlockExists = c => true, ItemExists = c => true });
            string clean = Cards(true, null, cleanScan, noFailure, WorldGenErrors.FromText("", null), new Checks.WorldGenState { StructuresUnread = false }, new List<(string, string, string)> { ("game:locatormap-archive", "Map", "resonancearchive") });
            t.Check("worldgen cards: with nothing wrong it says so", clean.Contains(DoctorReport.OkMark + " Nothing wrong found with how new land is made (0 group(s) of structures from mods, 0 structure file(s) of theirs)."), clean.Replace("\n", " / "));

            // ---- dimensions, from made-up claims
            string Dims(bool full, string onlyMod, Dictionary<int, DimensionUse.Loaded> use, params (int dim, string mod, string what)[] claims)
            {
                var ev = new Evidence { Side = EnumAppSide.Server, Mods = doctor.Snapshot(), Log = LogScan.FromText("", doctor.Snapshot()) };
                var x = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Topic = Checks.TopicWorld, Ev = ev, ListAll = true };
                Checks.DimensionCards(x, full, onlyMod, claims.Select(c => new DimensionClaim { Dimension = c.dim, ModId = c.mod, What = c.what }).ToList(), use);
                return x.R.PlainText(sapi.World);
            }
            var loaded = new Dictionary<int, DimensionUse.Loaded>
            {
                [0] = new DimensionUse.Loaded { Chunks = 900, Entities = 40 }, [1] = new DimensionUse.Loaded { Chunks = 2 }, [2] = new DimensionUse.Loaded { Chunks = 30 },
                [5] = new DimensionUse.Loaded { Chunks = 8, Entities = 2, Players = new List<string> { "Tester" } }, [7] = new DimensionUse.Loaded { Chunks = 16, Entities = 1, Players = new List<string> { "Lost" } },
            };
            var onlyWorld = new Dictionary<int, DimensionUse.Loaded> { [0] = new DimensionUse.Loaded { Chunks = 900, Entities = 40 }, [2] = new DimensionUse.Loaded { Chunks = 30 } };
            string none = Dims(true, null, onlyWorld), fine = Dims(true, null, onlyWorld, (5, "alpha", "the pools"), (6, "beta", null));
            t.Check("dimensions: no mod keeps one, and the game's own aren't anyone's", none.Contains(DoctorReport.OkMark + " No mod keeps a dimension of its own.") && !none.Contains("in use"), none.Replace("\n", " / "));
            t.Check("dimensions: each mod its own number", fine.Contains(DoctorReport.OkMark + " 2 dimension(s) kept by mods, no number used twice: 5 alpha, 6 beta") && fine.Contains("5: alpha (the pools)") && fine.Contains("6: beta"), fine.Replace("\n", " / "));
            string clash = Dims(true, null, loaded, (5, "alpha", "the pools"), (5, "beta", "rooms"), (7, "gamma", null), (5, "alpha", "the pools again"));
            t.Check("dimensions: two mods under one number is a problem, with what each keeps there and who is there now", clash.Contains(DoctorReport.ProblemMark + " alpha and beta keep their dimensions under the same number, 5")
                && clash.Contains("alpha: the pools") && clash.Contains("beta: rooms") && clash.Contains("Loaded there now: 8 chunk(s) and 2 creature(s).") && clash.Contains("Players there now: Tester")
                && clash.Contains("each one's land overwrites the other's") && !clash.Contains("no number used twice") && !clash.Contains("Dimension 7"), clash.Replace("\n", " / "));
            string games = Dims(true, null, onlyWorld, (2, "alpha", null), (1, "beta", "boats"));
            t.Check("dimensions: a mod on one of the game's own numbers", games.Contains(DoctorReport.ProblemMark + " The number 2, which the game uses itself for the other time of the Devastation, is also used by alpha for a dimension of its own")
                && games.Contains("The number 1, which the game uses itself for small moving spaces (the WorldEdit preview, vehicles), is also used by beta"), games.Replace("\n", " / "));
            string unclaimed = Dims(true, null, loaded, (5, "alpha", null));
            t.Check("dimensions: land and players in a dimension no mod has said is theirs is something to know; the game's own aren't", unclaimed.Contains(DoctorReport.InfoMark + " Dimension 7 is in use (16 chunk(s) and 1 creature(s) loaded), and no mod has said it is theirs")
                && unclaimed.Contains("Players there now: Lost") && unclaimed.Contains("ClaimDimension") && !unclaimed.Contains("Dimension 1 ") && !unclaimed.Contains("Dimension 2 ") && !unclaimed.Contains("Dimension 0 "),
                unclaimed.Replace("\n", " / "));
            string alphas = Dims(false, "alpha", loaded, (5, "alpha", "the pools"), (6, "beta", null)), alphaClash = Dims(false, "alpha", loaded, (5, "alpha", null), (5, "beta", null)), others = Dims(false, "gamma", loaded, (5, "alpha", null), (5, "beta", null));
            t.Check("dimensions: a mod's own page says its number, or the clash it is in, and another mod's page nothing", alphas.Contains(DoctorReport.InfoMark + " It keeps a dimension of its own under the number 5.") && !alphas.Contains("beta")
                && alphaClash.Contains("keep their dimensions under the same number, 5") && others.Trim().Length == 0, alphas.Replace("\n", " / ") + " // " + others.Trim().Length + " chars");
            var said = DimensionUse.Conventional(new SaysItsDimensions());
            t.Check("dimensions: a mod's system says its numbers with a public int[] DimensionsInUse (or a list), without knowing the doctor", said.SequenceEqual(new[] { 5, 0, 6 }) && DimensionUse.Conventional(new object()).Count == 0
                && DimensionUse.Conventional(null).Count == 0 && DimensionUse.IsGames(0) && DimensionUse.IsGames(1) && DimensionUse.IsGames(2) && !DimensionUse.IsGames(3), string.Join(",", said));

            // ---- how long making land takes, from a made-up run
            LandWatch.Step Took(string kind, string pass, string type, string method, string mod, double ms, int calls, int errors = 0) => new LandWatch.Step
            {
                Kind = kind, Pass = pass, Type = type, Method = method, Mod = mod, Calls = calls, Errors = errors, Ticks = (long)(ms * calls * System.Diagnostics.Stopwatch.Frequency / 1000.0),
            };
            var measured = new LandWatch.Result
            {
                Spots = 1, SpotsDone = 1, Seconds = 4.2, At = new DateTime(2026, 12, 4, 10, 30, 0), WorldType = "standard",
                Steps = new List<LandWatch.Step>
                {
                    Took("column", "Terrain", "GenTerra", "OnChunkColumnGen", null, 20, 81), Took("column", "TerrainFeatures", "GenStructures", "OnChunkColumnGen", null, 6, 49, 3),
                    Took("column", "Vegetation", "GenVegetationAndPatches", "OnChunkColumnGen", null, 10, 25), Took("column", "Vegetation", "SlowThing", "Grow", "slowmod", 30, 25),
                    Took("column", "PreDone", "Tidy", "Finish", "quickmod", 0.5, 1), Took("mapchunk", null, "GenMaps", "OnMapChunkGen", null, 1, 81),
                    Took("region", null, "GenMaps", "OnMapRegionGen", null, 400, 2), Took("column", "Terrain", "Unused", "Never", "idlemod", 0, 0),
                },
            };
            string Land(bool full, string onlyMod, LandWatch.Result r, bool running = false, string error = null)
            {
                var ev = new Evidence { Side = EnumAppSide.Server, Mods = doctor.Snapshot(), Log = LogScan.FromText("", doctor.Snapshot()) };
                var x = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Topic = Checks.TopicWorld, Ev = ev, ListAll = true };
                Checks.LandCards(x, full, onlyMod, r, running, error);
                return x.R.PlainText(sapi.World);
            }
            t.Check("land: a piece of land costs every step's average added up; a mod's share, and whether it is slow enough to feel", Math.Abs(measured.PieceMs - 67.5) < 0.01 && Math.Abs(measured.ModMs("slowmod") - 30) < 0.01
                && Math.Abs(measured.ModMs(null) - 37) < 0.01 && Math.Abs(measured.RegionMs - 400) < 0.01 && measured.Errors == 3 && measured.IsSlow("slowmod") && !measured.IsSlow("quickmod") && !measured.IsSlow(null)
                && measured.Mods.Select(m => m.mod).SequenceEqual(new[] { "slowmod", "quickmod" }), measured.PieceMs + " ms, slowmod " + measured.ModMs("slowmod") + ", the game " + measured.ModMs(null));
            string landPage = Land(true, null, measured);
            File.WriteAllText(Path.Combine(folder, "land-cards.txt"), landPage);
            t.Check("land cards: a mod that makes new land slow is a warning, with its steps", landPage.Contains(DoctorReport.WarnMark + " slowmod makes new land slow: its code takes 30 ms of the 67.5 ms a piece of land takes (44%)")
                && landPage.Contains("30.00 ms  SlowThing.Grow (plants and creatures)") && landPage.Contains("players wait at the edge of the land they have seen"), First(landPage, "makes new land slow") + " / " + First(landPage, "SlowThing"));
            t.Check("land cards: what a piece of land takes, by mod and by step, with what a new region adds and the errors thrown", landPage.Contains(DoctorReport.InfoMark + " Making a piece of new land takes 67.5 ms here: 37 ms in the game's own steps, 30.5 ms in mods'")
                && landPage.Contains("By mod:") && landPage.Contains("30.00 ms  44%  slowmod") && landPage.Contains("0.50 ms  1%  quickmod") && !landPage.Contains("idlemod") && landPage.Contains("The slowest steps:")
                && landPage.Contains("20.00 ms  GenTerra.OnChunkColumnGen (the ground)") && landPage.Contains("6.00 ms  GenStructures.OnChunkColumnGen (structures and caves)  (3 error(s))")
                && landPage.Contains("1.00 ms  GenMaps.OnMapChunkGen (the map)") && landPage.Contains("0.50 ms  Tidy.Finish (finishing)  quickmod") && !landPage.Contains("OnMapRegionGen")
                && landPage.Contains("A new region (16 by 16 pieces of land) takes another 400 ms, once.") && landPage.Contains("3 time(s) a step threw an error while it was measured.")
                && landPage.Contains("Measured at 10:30 on 1 piece(s) of test land and the land around them, in 4.2 s.") && landPage.Contains("fix doctor:landmeasure") && landPage.Contains("Measure making land again"),
                First(landPage, "Making a piece") + " / " + First(landPage, "GenStructures") + " / " + First(landPage, "Measured at"));
            string slowsPage = Land(false, "slowmod", measured), quicksPage = Land(false, "quickmod", measured), upLand = Land(false, null, measured);
            t.Check("land cards: a mod's own page has its share, a warning only when it is slow; a mod with no step in it nothing", slowsPage.Contains(DoctorReport.WarnMark + " slowmod makes new land slow")
                && quicksPage.Contains(DoctorReport.InfoMark + " Its code takes 0.50 ms of the 67.5 ms it takes to make a piece of new land (1%).") && quicksPage.Contains("Tidy.Finish") && !quicksPage.Contains("slowmod")
                && Land(false, "idlemod", measured).Trim().Length == 0 && Land(false, "nosuchmod", measured).Trim().Length == 0, quicksPage.Replace("\n", " / "));
            t.Check("land cards: the check-up has the result once it has been measured, without the button", upLand.Contains("slowmod makes new land slow") && upLand.Contains("Making a piece of new land takes 67.5 ms")
                && !upLand.Contains("doctor:landmeasure"), First(upLand, "doctor:landmeasure"));
            string notYet = Land(true, null, null, false, "the world hasn't started yet");
            t.Check("land cards: before a run the world's page offers one, and the check-up says nothing", notYet.Contains("hasn't been measured this session") && notYet.Contains("fix doctor:landmeasure") && notYet.Contains("Measure making land")
                && notYet.Contains("the world hasn't started yet") && notYet.Contains("nothing is saved and nothing in the world changes") && Land(false, null, null).Trim().Length == 0 && Land(false, "slowmod", null).Trim().Length == 0, notYet.Replace("\n", " / "));
            t.Check("land cards: while a run is going the page says so", Land(true, null, measured, true).Contains("Measuring how long making new land takes") && Land(false, null, measured, true).Trim().Length == 0);
            var gameOnly = new LandWatch.Result { Spots = 1, SpotsDone = 0, TimedOut = true, At = DateTime.Now, Steps = new List<LandWatch.Step> { Took("column", "Terrain", "GenTerra", "OnChunkColumnGen", null, 31, 9) } };
            string gamePage = Land(true, null, gameOnly);
            t.Check("land cards: with no mod in it, it is all the game's; a run the game didn't finish says how far it got", gamePage.Contains(DoctorReport.OkMark + " Making a piece of new land takes 31 ms here, all of it in the game's own steps")
                && !gamePage.Contains("By mod:") && gamePage.Contains("The game made 0 of the 1 pieces of test land asked for"), gamePage.Replace("\n", " / "));
            string nothingRan = Land(true, null, new LandWatch.Result { Spots = 1, TimedOut = true, At = DateTime.Now, Steps = new List<LandWatch.Step> { Took("column", "Terrain", "GenTerra", "OnChunkColumnGen", null, 0, 0) } });
            t.Check("land cards: a run in which nothing ran says so", nothingRan.Contains("couldn't be measured") && nothingRan.Contains("fix doctor:landmeasure"), nothingRan.Replace("\n", " / "));
            LandWatch.Step named = LandWatch.Describe((ChunkColumnGenerationDelegate)TestLandStep, "column", "Vegetation", doctor.Snapshot());
            ChunkColumnGenerationDelegate unnamed = request => { if (request == null) testLandCalls += 0; };
            LandWatch.Step lambda = LandWatch.Describe(unnamed, "column", "Terrain", doctor.Snapshot());
            t.Check("land: a step is named by its class and method and traced to its mod, a nameless one by where it was written", named.Type == "SelfTest" && named.Method == "TestLandStep" && named.Mod == DoctorApi.ModId
                && named.Name == "SelfTest.TestLandStep" && lambda.Type == "SelfTest" && lambda.Method == "WorldGenAndDimensions" && lambda.Mod == DoctorApi.ModId
                && LandWatch.Describe((ChunkColumnGenerationDelegate)TestLandStep, "column", "Vegetation", null).Mod == null, named.Name + " [" + named.Mod + "] / " + lambda.Name + " [" + lambda.Mod + "]");

            // ---- the real server: what the game itself holds, and a dimension made here
            Checks.WorldGenState real = Checks.WorldGenState.Of(sapi);
            string worldType = sapi.WorldManager.SaveGame?.WorldType ?? "?";
            if (string.Equals(worldType, "standard", StringComparison.OrdinalIgnoreCase))
                t.Check("worldgen real: the game is asked whether it read the mods' structures, and it did", real.StructuresUnread == false, "StructuresUnread " + (real.StructuresUnread?.ToString() ?? "can't tell"));
            else t.Skip("worldgen real: whether the game read the mods' structures", "this world is '" + worldType + "'");
            t.Check("worldgen real: the game is asked for the story locations it couldn't place", real.StoryAsked, real.MissingStory.Count + " missing: " + string.Join(",", real.MissingStory) + " (world type " + worldType + ")");
            WorldGenScan realScan = Checks.WorldGenFiles(sapi, -1);
            t.Check("worldgen real: the game's own files are read: its groups of structures and its story locations", realScan.Error == null && realScan.GroupDomains.Values.Count(v => v.Contains("game")) >= 10 && realScan.StoryCodes.Count >= 1
                && realScan.SchematicsDone, realScan.Error ?? realScan.GroupDomains.Count + " group names, " + realScan.StoryCodes.Count + " story locations (" + string.Join(",", realScan.StoryCodes.Take(8)) + "), "
                + realScan.Groups + " groups and " + realScan.SchematicsTotal + " structure files from mods, " + realScan.BrokenFiles.Count + " broken files, " + realScan.GroupFaults.Count + " group faults");
            Evidence evNow = doctor.EvidenceNow(true);
            t.Check("worldgen real: the land-making log is looked for", evNow.WorldGenLog != null, evNow.WorldGenLog == null ? "not read" : (evNow.WorldGenLog.Found ? "found, " + evNow.WorldGenLog.Total + " error(s)" : "no such file yet"));
            string world = doctor.BuildPage(evNow, null, "en", Checks.TopicWorld, "").PlainText(sapi.World);
            File.WriteAllText(Path.Combine(folder, "page-world-newland.txt"), world);
            string newLand = Under(world, "Making new land");
            t.Check("worldgen real: the world's page has a part about making new land, and none of the game's own maps is called dead", newLand.Trim().Length > 0 && !world.Contains("can never find anything")
                && !world.Contains("failed to start") && !world.Contains("The game has no structures to place"), newLand.Replace("\n", " / "));

            // A structure the game placed is on the list of the map region it is in: one is put there for the test.
            {
                BlockPos at = sapi.World.DefaultSpawnPosition.AsBlockPos;
                at.Y = Math.Max(2, sapi.World.BlockAccessor.GetTerrainMapheightAt(at));
                int regionSize = sapi.WorldManager.RegionSize;
                IMapRegion region = sapi.World.BlockAccessor.GetMapRegion(at.X / regionSize, at.Z / regionSize);
                if (region == null) t.Skip("structures real: the structure a block is part of", "the map region at the world's start isn't loaded");
                else
                {
                    var placed = new GeneratedStructure { Code = "doctorexample:testhut.json/doctor-test-group", Group = "surface", Location = new Cuboidi(at.X - 3, at.Y - 3, at.Z - 3, at.X + 3, at.Y + 3, at.Z + 3) };
                    region.AddGeneratedStructures(new[] { placed });
                    try
                    {
                        List<Checks.PlacedStructure> here = Checks.StructuresAt(sapi, at), away = Checks.StructuresAt(sapi, at.AddCopy(40, 0, 40));
                        Checks.PlacedStructure found = here.FirstOrDefault(s => s.File == "doctorexample:testhut.json");
                        bool withExample = doctor.Snapshot().Has("doctorexample");
                        t.Check("structures real: the structure a place is inside is found from what the game recorded, with its file, group and mod", found != null && found.Group == "doctor-test-group" && found.Kind == "surface"
                            && found.Mod == "doctorexample" && !found.Story && !away.Any(s => s.File == "doctorexample:testhut.json"), here.Count + " here: " + string.Join(" | ", here.Select(s => s.File + "/" + s.Group + " [" + s.Mod + "]")));
                        var shipped = new Dictionary<string, string> { ["doctorexample:worldgen/schematics/deep/down/testhut.json"] = "someothermod", ["game:worldgen/schematics/testhut.json"] = "wrongmod" };
                        t.Check("structures real: a structure a mod ships under another's name is that mod's", Checks.StructuresAt(sapi, at, shipped).Any(s => s.File == "doctorexample:testhut.json" && s.Mod == "someothermod"));
                        var bx = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Topic = Checks.TopicBlock, Ev = evNow, LookedAt = at };
                        Checks.StructureHere(bx, at);
                        string blockCard = bx.R.PlainText(sapi.World);
                        t.Check("structures real: a block's page says which structure it is part of and whose", blockCard.Contains("It is part of a structure the game placed: doctorexample:testhut.json, of the group 'doctor-test-group', from "
                            + (withExample ? doctor.Snapshot().Get("doctorexample").Name : "doctorexample")), blockCard.Replace("\n", " / "));
                        var pageX = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Topic = Checks.TopicBlock, Ev = evNow, LookedAt = at };
                        Pages.Build(pageX);
                        string blockPage = pageX.R.PlainText(sapi.World);
                        File.WriteAllText(Path.Combine(folder, "page-block-in-structure.txt"), blockPage);
                        t.Check("structures real: the page of the block looked at has it", blockPage.Contains("It is part of a structure the game placed") || blockPage.Contains("Look at a block"), First(blockPage, "structure") + " / " + First(blockPage, DoctorReport.InfoMark));
                    }
                    finally { region.GeneratedStructures.Remove(placed); }
                    t.Check("structures real: with the test's structure taken away again there is none there", !Checks.StructuresAt(sapi, at).Any(s => s.File == "doctorexample:testhut.json"));
                }
            }

            IDoctorApi api = DoctorApi.Get(sapi);
            const string me = "doctorselftest";
            const int dim = 9;
            Dictionary<int, DimensionUse.Loaded> before = DimensionUse.InUse(sapi, true);
            t.Check("dimensions real: the world itself has land loaded, and dimension " + dim + " none yet", before.TryGetValue(0, out DimensionUse.Loaded home) && home.Chunks > 0 && !before.ContainsKey(dim),
                string.Join(", ", before.OrderBy(kv => kv.Key).Select(kv => kv.Key + ": " + kv.Value.Chunks + " chunks, " + kv.Value.Entities + " creatures")));
            int cx = sapi.World.DefaultSpawnPosition.AsBlockPos.X / 32, cz = sapi.World.DefaultSpawnPosition.AsBlockPos.Z / 32;
            sapi.WorldManager.CreateChunkColumnForDimension(cx, cz, dim);
            Dictionary<int, DimensionUse.Loaded> withIt = DimensionUse.InUse(sapi, true);
            t.Check("dimensions real: land made in dimension " + dim + " is counted there", withIt.TryGetValue(dim, out DimensionUse.Loaded made9) && made9.Chunks > 0 && withIt.Keys.All(k => k == 0 || k == dim || before.ContainsKey(k)),
                string.Join(", ", withIt.OrderBy(kv => kv.Key).Select(kv => kv.Key + ": " + kv.Value.Chunks + " chunks")));
            string WorldPage() { return doctor.BuildPage(doctor.EvidenceNow(false), null, "en", Checks.TopicWorld, "").PlainText(sapi.World); }
            string nobody = WorldPage();
            t.Check("dimensions real: the world's page says a dimension is in use that no mod has said is theirs", nobody.Contains("Dimension " + dim + " is in use (") && nobody.Contains("no mod has said it is theirs"), First(nobody, "Dimension " + dim));
            api.ClaimDimension(me, dim, "test land");
            api.ClaimDimension(me, dim, "test land");
            api.ClaimDimension(me, 0, "the world itself is nobody's");
            string mine = WorldPage();
            t.Check("dimensions real: a mod says through the API that the number is its own, and the page names it", api.DimensionOwner(dim) == me && api.DimensionOwner(2) == "game" && api.DimensionOwner(dim + 1) == null
                && doctor.DimensionClaims().Count(c => c.ModId == me) == 1 && mine.Contains("no number used twice") && mine.Contains(dim + " " + me) && mine.Contains(dim + ": " + me + " (test land)") && !mine.Contains("no mod has said it is theirs"),
                First(mine, "no number used twice") + " / " + First(mine, dim + ": "));
            api.ClaimDimension("doctorselftest2", dim, "more test land");
            string both = WorldPage();
            string up = doctor.CheckUp(doctor.BuildPage(doctor.EvidenceNow(false), null, "en", Pages.Overview, ""), doctor.EvidenceNow(false), null, "en").PlainText(sapi.World);
            t.Check("dimensions real: a second mod under the same number is a problem on the world's page and on the check-up", both.Contains(DoctorReport.ProblemMark + " " + me + " and doctorselftest2 keep their dimensions under the same number, " + dim)
                && both.Contains("doctorselftest2: more test land") && both.Contains("Loaded there now: ") && up.Contains("keep their dimensions under the same number, " + dim), First(both, "same number") + " / check-up: " + First(up, "same number"));
            api.Unregister(me);
            api.Unregister("doctorselftest2");
            t.Check("dimensions real: unregistering a mod takes its dimensions away", api.DimensionOwner(dim) == null && !doctor.DimensionClaims().Any(c => c.ModId.StartsWith(me)), string.Join(", ", doctor.DimensionClaims().Select(c => c.Dimension + " " + c.ModId)));
            t.Check("api: the page for mod authors says how to tell the doctor a dimension", doctor.BuildPage(evNow, null, "en", Pages.Api, "").PlainText(sapi.World).Contains("ClaimDimension"));
        }

        const string DeepFixtureLog = @"21.11.2026 10:00:00 [Notification] Server logger started.
21.11.2026 10:00:00 [Notification] Game Version: v1.22.7 (Stable)
21.11.2026 10:00:01 [Notification] serverconfig.json not found, creating new one
21.11.2026 10:00:01 [Notification] JsonPatch Loader: 12 patches total, successfully applied 12 patches, unmet conditions on 0 patches, no errors
21.11.2026 10:00:01 [Event] 5 grid recipes loaded from 3 files, failed to resolve 0 recipes
21.11.2026 10:00:01 [Event] 9 barrel recipes loaded from 2 files, failed to resolve 2 recipes
21.11.2026 10:00:01 [Notification]         Vintagestory.GameContent.ErrorReporter
21.11.2026 10:00:02 [Notification] [quietmod] Could not read quietmod.json, using the defaults
21.11.2026 10:00:02 [Notification] [quietmod] Could not read quietmod.json, using the defaults
21.11.2026 10:00:02 [Notification] [quietmod] Loaded 14 machines without any problems
21.11.2026 10:00:02 [Notification] [quietmod] Checked 3 pipes: errors: 0
21.11.2026 10:00:02 [Notification] [othermod] Fallback texture used for pipe-7
21.11.2026 10:00:02 [Notification] [vintagedoctor] Fix 'x' failed: nothing
21.11.2026 10:00:03 [Notification] Entity behavior tameable for entity quietmod:dog not found, will not load it.
21.11.2026 10:00:03 [Notification] [RP Chat self-test] PASS the refusal has its text (missing: )
21.11.2026 10:00:03 [Notification] All systems are go and nothing to report
21.11.2026 10:00:03 [Notification] Connection to the list of servers timed out, trying again later
21.11.2026 10:00:03 [Notification] JsonPatch Loader: 9 patches total, successfully applied 7 patches, missing files on 2 patches, no errors
21.11.2026 10:00:03 [Warning] [quietmod] A real warning
";

        /// <summary>
        /// The log deep scan: which ordinary lines sound like trouble, which mean nothing all the same, whose they are,
        /// and what the pages say; and the list of messages the doctor can explain, which grew by a sweep of the game's own.
        /// </summary>
        static void DeepScanTests(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder)
        {
            var sounds = new (string line, bool trouble)[]
            {
                ("Could not read the settings file", true), ("Failed to connect, retrying", true), ("Using fallback shader", true), ("Config outdated, migrating", true), ("3 recipes skipped", true),
                ("JsonPatch Loader: 12 patches total, no errors", false), ("failed to resolve 0 recipes", false), ("failed to resolve 2 recipes", true), ("Loaded without any problems", false),
                ("Checked 3 pipes: errors: 0", false), ("errors: 10", true), ("0 errors, 2 warnings", true), ("0 errors, 0 warnings", false), ("    Vintagestory.GameContent.ErrorReporter", false),
                ("A world unbroken...", false), ("All systems are go", false), ("Loaded 14 machines", false), ("unknown key 'methodz', ignored", true), ("no such item: x", true), ("short", false),
                ("21 without a value. Full list: /data/ModData/vintagee/emc-missing.csv. Give them values in the config", false), ("Wrote 3 lines to errors.log", false), ("The file config.json is missing.", true),
                ("3 recipes failed/skipped", true), ("Could not open errors.log", true),
            };
            var wrong = sounds.Where(s => LogDeepScan.SoundsLikeTrouble(s.line, out _) != s.trouble).Select(s => s.line).ToList();
            t.Check("deep scan: which ordinary lines sound like trouble, and which only use the word to say there was none", wrong.Count == 0, string.Join(" | ", wrong));

            LogScan log = LogScan.FromText(DeepFixtureLog, doctor.Snapshot());
            string Lines(IEnumerable<QuietLine> lines) => string.Join(" | ", lines.Select(q => "x" + q.Count + " [" + q.Mod + "] " + LogScan.Shorten(q.Text, 60)));
            t.Check("deep scan: the ordinary lines of a log are gone through; the same line is one with a count, and the doctor's own are left out", log.OrdinaryLines == 18 && log.Quiet.Count == 8
                && log.Quiet.Any(q => q.Mod == "quietmod" && q.Count == 2 && q.Word == "Could not" && q.Level == "Notification") && log.Quiet.Any(q => q.Mod == "othermod" && q.Word == "Fallback")
                && log.Quiet.Any(q => q.Mod == null && q.Level == "Event" && q.Text.Contains("failed to resolve 2")) && !log.Quiet.Any(q => q.Text.Contains("vintagedoctor"))
                && log.Issues.Count == 1, log.OrdinaryLines + " ordinary lines, " + log.Quiet.Count + " kept: " + Lines(log.Quiet));
            var ev = new Evidence { Side = EnumAppSide.Server, Mods = doctor.Snapshot(), Log = log };
            ev.Apply(doctor.Known, new DoctorConfig());
            QuietLine creature = log.Quiet.FirstOrDefault(q => q.Text.StartsWith("Entity behavior"));
            t.Check("deep scan: lines on the list of those that mean nothing are taken out, and one the doctor can explain is explained", log.Quiet.Count == 5 && !log.Quiet.Any(q => q.Text.Contains("serverconfig.json"))
                && !log.Quiet.Any(q => q.Text.Contains("self-test")) && !log.Quiet.Any(q => q.Text.Contains("JsonPatch Loader")) && creature?.Known != null && creature.Known.Id == DoctorApi.ModId + ":creature-behaviour-missing"
                && log.Quiet.FirstOrDefault(q => q.Text.Contains("failed to resolve 2"))?.Known?.Id == DoctorApi.ModId + ":recipes-unresolved", Lines(log.Quiet) + " / " + creature?.Known?.Id);

            string Page(bool full, string onlyMod, Evidence e)
            {
                var x = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Topic = Checks.TopicDeepScan, Ev = e, ListAll = true };
                Checks.DeepScan(x, full, onlyMod);
                return x.R.PlainText(sapi.World);
            }
            string page = Page(true, null, ev);
            File.WriteAllText(Path.Combine(folder, "deepscan-cards.txt"), page);
            t.Check("deep scan page: each mod's lines under that mod, with how often", page.Contains("== Log deep scan ==") && page.Contains("went through 18 ordinary line(s)")
                && page.Contains(DoctorReport.InfoMark + " Log deep scan: quietmod wrote 1 kind(s) of ordinary line(s) that sound like trouble (2 line(s))") && page.Contains("×2 [Notification] [quietmod] Could not read quietmod.json") == false
                && page.Contains("×2 [quietmod] Could not read quietmod.json, using the defaults") && page.Contains("Log deep scan: othermod wrote 1 kind(s)") && page.Contains("[othermod] Fallback texture used for pipe-7"),
                First(page, "quietmod wrote") + " / " + First(page, "Could not read"));
            t.Check("deep scan page: what no mod signs is listed last, and a line the doctor can explain has its card", page.Contains("Log deep scan: 1 kind(s) of ordinary line(s) that sound like trouble and no mod could be named for (1 line(s))")
                && page.Contains("Connection to the list of servers timed out") && page.Contains(DoctorReport.WarnMark + " A creature names a behaviour no mod has")
                && page.Contains(DoctorReport.InfoMark + " The game left some recipes out") && page.Contains("9 barrel recipes loaded from 2 files, failed to resolve 2 recipes") && !page.Contains("JsonPatch Loader")
                && page.IndexOf("no mod could be named for", StringComparison.Ordinal) > page.IndexOf("othermod wrote", StringComparison.Ordinal), First(page, "no mod could be named") + " / " + First(page, "A creature names"));
            string up = Page(false, null, ev), own = Page(false, "quietmod", ev), others = Page(false, "nosuchmod", ev);
            t.Check("deep scan: the check-up has what a mod can be named for, with a button to that mod's lines, and not what nobody signs", up.Contains("Log deep scan: quietmod wrote 1 kind(s)")
                && up.Contains("Log deep scan: quietmod (/doctor deepscan quietmod)") && up.Contains("A creature names a behaviour no mod has") && !up.Contains("no mod could be named for") && !up.Contains("== Log deep scan")
                && !up.Contains("The game left some recipes out"),
                First(up, "quietmod") + " / " + First(up, "/doctor deepscan"));
            t.Check("deep scan: a mod's own page has its lines, another mod's nothing", own.Contains(DoctorReport.InfoMark + " Log deep scan: it wrote 1 kind(s) of ordinary line(s) that sound like trouble (2 line(s))")
                && own.Contains("Could not read quietmod.json") && !own.Contains("othermod") && others.Trim().Length == 0, own.Replace("\n", " / "));
            var cleanEv = new Evidence { Side = EnumAppSide.Server, Mods = doctor.Snapshot(), Log = LogScan.FromText("21.11.2026 10:00:00 [Notification] Server logger started.\n21.11.2026 10:00:01 [Notification] All is well\n", doctor.Snapshot()) };
            t.Check("deep scan: with nothing that sounds like trouble it says so", Page(true, null, cleanEv).Contains(DoctorReport.OkMark + " Log deep scan: no ordinary line of the log sounds like trouble.")
                && Page(false, null, cleanEv).Contains("no ordinary line of the log sounds like trouble") && Page(false, "quietmod", cleanEv).Trim().Length == 0);
            // The owner's own list of lines to leave out counts here too.
            LogScan again = LogScan.FromText(DeepFixtureLog, doctor.Snapshot());
            new Evidence { Side = EnumAppSide.Server, Mods = doctor.Snapshot(), Log = again }.Apply(doctor.Known, new DoctorConfig { IgnoreLogMessages = new List<string> { "quietmod.json" } });
            t.Check("deep scan: a line the owner asked to be left out is left out", !again.Quiet.Any(q => q.Mod == "quietmod") && again.Quiet.Any(q => q.Mod == "othermod"), Lines(again.Quiet));

            // ---- the lists: a mod's own file can give several texts for one explanation, and lines that mean nothing
            var lists = new KnownProblems();
            lists.LoadJson("listmod", "test", JObject.Parse("{ \"knownProblems\": [ { \"id\": \"pipes\", \"match\": [\"pipe network overflow\", \"pipe network underflow\"], \"level\": \"info\", \"title\": \"Pipes\" },"
                + " { \"id\": \"bad\", \"match\": [\"a\", \"b\"], \"regex\": \"true\", \"title\": \"Two patterns\" } ], \"harmless\": [\"means nothing at all\"], \"harmlessFromMods\": [\"nor does this\"] }"));
            KnownProblem second = lists.Match(new LogIssue { Level = "Error", Message = "[listmod] Pipe network UNDERFLOW in sector 3" }, EnumAppSide.Server);
            t.Check("known problems: one explanation can have several texts, and a line with any of them is it", lists.Count == 1 && second != null && second.Id == "listmod:pipes" && second.AlsoMatch.Count == 1
                && lists.Match(new LogIssue { Level = "Error", Message = "pipe network overflow" }, EnumAppSide.Server) == second && lists.Match(new LogIssue { Level = "Error", Message = "pipes are fine" }, EnumAppSide.Server) == null
                && lists.LoadErrors.Count == 1 && lists.LoadErrors[0].Contains("regular expression"), lists.Count + " known, errors: " + string.Join(" | ", lists.LoadErrors));
            t.Check("known problems: a file's lines that mean nothing are read, from both of its lists", lists.Harmless.SequenceEqual(new[] { "means nothing at all", "nor does this" }) && LogDeepScan.Harmless("It MEANS NOTHING at all, really", lists.Harmless)
                && !LogDeepScan.Harmless("something else", lists.Harmless) && LogDeepScan.Harmless("[x self-test] PASS", null), string.Join(" | ", lists.Harmless));
            // The doctor's own list after the sweep of the game's messages (tools/check_known.py holds each text to the game's own files).
            string Explained(string message) => doctor.Known.Match(new LogIssue { Level = "Warning", Message = message }, EnumAppSide.Client)?.Id ?? "-";
            string me = DoctorApi.ModId + ":";
            var expect = new (string message, string id)[]
            {
                ("Audio File not found: game:sounds/creature/dog/bark", "sound-missing"), ("Audio File game:sounds/x.ogg is a stereo sound but loaded as a locational sound, will not attenuate correctly.", "sound-stereo"),
                ("Entity shape for entity mymod:dog not found or errored, was supposed to be at mymod:shapes/dog.json. Entity will be invisible!", "shape-missing"),
                ("Container block mymod:crate, type: big: Shape file mymod:shapes/crate.json not found!", "container-shape-missing"), ("Texture asset 'mymod:textures/a.png' not found (defined in x).", "texture-missing"),
                ("Shader compile error in chunkopaque.fsh 0:12", "shader-broken"), ("Failed resolving a blocks itemdrop or smeltedstack with code wildcraftfruit:oilportion-olive in Liquid container", "drop-unresolved"),
                ("Task with code meleeattack for entity mymod:dog does not exist, will skip it.", "creature-task"), ("Mod exception during event OnEntitySpawn. Will skip to next event", "mod-event-failed"),
                ("Command /home already registered:", "command-twice"), ("Somecommand already registered: yes", "-"), ("Improperly configured mod. Server sends me channel name pipes, but no client side mod registered it.", "server-mod-mismatch"),
                ("Failed deserializing a chunk. Not in repair mode, will exit.", "land-damaged"), ("Translation string format exception thrown for: \"{0} EMC/s\"", "language-file"),
                ("Drink portion size 2 is greater than capacity 1.5 for x:mug", "drink-portion"), ("Nothing the doctor has heard of", "-"),
            };
            var missed = expect.Where(e => Explained(e.message) != (e.id == "-" ? "-" : me + e.id)).Select(e => e.id + " got " + Explained(e.message)).ToList();
            t.Check("known problems: the doctor's own list explains the game's messages about models, sounds, shaders, drops, creatures, mods' code and saves", doctor.Known.Count >= 80 && missed.Count == 0
                && doctor.Known.Harmless.Count >= 15, doctor.Known.Count + " known, " + doctor.Known.Harmless.Count + " lines that mean nothing; wrong: " + string.Join(" | ", missed));

            // Ordinary lines of real mods that sounded like trouble on a server with 63 mods and mean nothing (1.12.1).
            var quiet = new[]
            {
                "[vintagee] EMC mapping time: base values and lists 61 ms, reading recipes 738 ms, guesses against recipes 45 ms, coverage and missing items 171 ms, origins 58 ms",
                "[vintagee] EMC: crafting methods from vintagee: 2 methods, 19 recipes (server, code); 0 problems, 5 warnings (/emc diagnose methods vintagee)",
                "[vintagee] EMC: 2 compatibility file(s) not loaded: Vintage Engineering (vintageengineering isn't loaded)",
                "EMC: 2 compatibility file(s) not loaded: Vintage Engineering (vintageengineering isn't loaded)",
                "[OverhaullibLegacyCompat] Enabled vanilla grinding wheel sharpening for 266 weapon items; added Buffable to 187 missing items.",
            };
            var stillShown = quiet.Where(q => !LogDeepScan.SoundsLikeTrouble(q, out _) || !LogDeepScan.Harmless(q, doctor.Known.Harmless)).ToList();
            t.Check("deep scan: the lines of real mods that sounded like trouble on a 63-mod server and mean nothing are left out, and nothing else of those mods is", stillShown.Count == 0
                && !LogDeepScan.Harmless("[vintagee] EMC: could not read its rules, using the ones it came with", doctor.Known.Harmless), string.Join(" | ", stillShown));

            // ---- the real server's own log
            Evidence real = doctor.EvidenceNow(true);
            string realPage = doctor.BuildPage(real, null, "en", Checks.TopicDeepScan, "").PlainText(sapi.World);
            File.WriteAllText(Path.Combine(folder, "page-deepscan.txt"), realPage);
            t.Check("deep scan real: the page is built from this server's log", realPage.Contains("== Log deep scan") && realPage.Contains("ordinary line(s)") && real.Log.OrdinaryLines > 50
                && !realPage.Contains("stopped with an error"), real.Log.OrdinaryLines + " ordinary lines, " + real.Log.Quiet.Count + " sound like trouble: " + Lines(real.Log.Quiet.Take(12)));
            t.Check("deep scan real: the check-up's questions lead to it", doctor.CheckUp(doctor.BuildPage(real, null, "en", Pages.Overview, ""), real, null, "en").PlainText(sapi.World).Contains("/doctor deepscan"));
        }

        /// <summary>The first line of a page that has a word in it, for a failed check's detail.</summary>
        // ---- sounds (1.12.0)

        static byte[] OggPage(byte[] packet)
        {
            var b = new List<byte> { (byte)'O', (byte)'g', (byte)'g', (byte)'S', 0, 2 };
            b.AddRange(new byte[8]); b.AddRange(new byte[] { 1, 0, 0, 0 }); b.AddRange(new byte[8]);
            b.Add(1); b.Add((byte)packet.Length); b.AddRange(packet);
            return b.ToArray();
        }

        static byte[] VorbisFile(int channels, int rate = 44100)
        {
            var p = new List<byte> { 1 };
            p.AddRange(Encoding.ASCII.GetBytes("vorbis")); p.AddRange(new byte[4]); p.Add((byte)channels); p.AddRange(BitConverter.GetBytes(rate)); p.AddRange(new byte[12]); p.Add(0xB8); p.Add(1);
            return OggPage(p.ToArray());
        }

        static byte[] OpusFile()
        {
            var p = new List<byte>(Encoding.ASCII.GetBytes("OpusHead"));
            p.AddRange(new byte[] { 1, 2, 0, 0, 0x80, 0xBB, 0, 0, 0, 0, 0 });
            return OggPage(p.ToArray());
        }

        static byte[] WavFile() => Encoding.ASCII.GetBytes("RIFF").Concat(BitConverter.GetBytes(36)).Concat(Encoding.ASCII.GetBytes("WAVEfmt ")).Concat(new byte[24]).ToArray();
        static byte[] Mp3File() => new byte[] { (byte)'I', (byte)'D', (byte)'3', 3, 0, 0, 0, 0, 0, 10 }.Concat(new byte[10]).Concat(new byte[] { 0xFF, 0xFB, 0x90, 0 }).ToArray();

        /// <summary>
        /// Sounds: what a file is from its first bytes, which of a mod's files are sounds, names that lead to no file
        /// (and what was probably meant), files the game can't play, stereo files used in the world; then this server's own.
        /// </summary>
        static void SoundTests(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder)
        {
            string Kind(byte[] b, out int ch, out int rate) => SoundHeader.Read(b, Math.Min(b.Length, SoundHeader.Needed), out ch, out rate);
            string mono = Kind(VorbisFile(1), out int c1, out int r1), wide = Kind(VorbisFile(2, 48000), out int c2, out int r2);
            var kinds = new (byte[] bytes, string kind)[]
            {
                (OpusFile(), SoundHeader.Opus), (OggPage(new byte[] { 0x7F, (byte)'F', (byte)'L', (byte)'A', (byte)'C', 1, 0 }), SoundHeader.Flac), (OggPage(Encoding.ASCII.GetBytes("Speex   1.2")), SoundHeader.Speex),
                (OggPage(Encoding.ASCII.GetBytes("fishead")), SoundHeader.OtherOgg), (WavFile(), SoundHeader.Wav), (Mp3File(), SoundHeader.Mp3), (new byte[] { 0xFF, 0xFB, 0x90, 0 }, SoundHeader.Mp3),
                (Encoding.ASCII.GetBytes("fLaC and more"), SoundHeader.Flac), (Encoding.ASCII.GetBytes("just some text, not a sound"), SoundHeader.Unknown), (new byte[0], SoundHeader.Empty), (Encoding.ASCII.GetBytes("OggS"), SoundHeader.OtherOgg),
            };
            var wrongKinds = kinds.Where(k => Kind(k.bytes, out _, out _) != k.kind).Select(k => k.kind + " read as " + Kind(k.bytes, out _, out _)).ToList();
            t.Check("sounds: what a sound file is, told from its first bytes (Vorbis with its channels and rate; Opus, FLAC, WAV, MP3; no sound at all)",
                mono == SoundHeader.Vorbis && c1 == 1 && r1 == 44100 && wide == SoundHeader.Vorbis && c2 == 2 && r2 == 48000 && wrongKinds.Count == 0, mono + " " + c1 + " " + r1 + ", " + wide + " " + c2 + " " + r2 + "; wrong: " + string.Join(" | ", wrongKinds));

            var paths = new (string name, string expect)[]
            {
                ("assets/mymod/sounds/a/B.OGG", "mymod|sounds/a/b.ogg|False"), ("assets/MyMod/music/track.ogg", "mymod|music/track.ogg|True"), ("assets/mymod/sounds/a/hit.wav", "mymod|sounds/a/hit.wav|False"),
                ("assets/mymod/sounds/soundconfig.json", "-"), ("assets/mymod/textures/x.png", "-"), ("assets/mymod/sounds/", "-"), ("modinfo.json", "-"), ("assets/mymod/shapes/sounds/x.ogg", "-"),
            };
            string Sorted(string name) => SoundFiles.IsSound(name, out string d, out string p, out bool m) ? d + "|" + p + "|" + m : "-";
            var wrongPaths = paths.Where(p => Sorted(p.name) != p.expect).Select(p => p.name + " -> " + Sorted(p.name)).ToList();
            t.Check("sounds: which of a mod's files are its sounds and its music", wrongPaths.Count == 0, string.Join(" | ", wrongPaths));

            // ---- a zip's and a folder's sound files
            string temp = Path.Combine(Path.GetTempPath(), "doctor-sound-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(temp);
                void Zip(string name, string prefix, string modid)
                {
                    using ZipArchive zip = ZipFile.Open(Path.Combine(temp, name), ZipArchiveMode.Create);
                    void Put(string entry, byte[] bytes) { using Stream s = zip.CreateEntry(prefix + entry).Open(); s.Write(bytes, 0, bytes.Length); }
                    Put("modinfo.json", Encoding.UTF8.GetBytes("{ \"type\": \"content\", \"modid\": \"" + modid + "\", \"name\": \"" + modid + "\", \"version\": \"1.0.0\" }"));
                    Put("assets/" + modid + "/sounds/a/ok.ogg", VorbisFile(1));
                    Put("assets/" + modid + "/sounds/a/wide.ogg", VorbisFile(2));
                    Put("assets/" + modid + "/sounds/a/hum.ogg", OpusFile());
                    Put("assets/" + modid + "/sounds/a/thump.wav", WavFile());
                    Put("assets/" + modid + "/sounds/readme.txt", Encoding.ASCII.GetBytes("not a sound"));
                    Put("assets/" + modid + "/music/track.ogg", VorbisFile(2));
                    Put("assets/game/sounds/block/new.ogg", VorbisFile(1));
                }
                Zip("zipmod.zip", "", "zipmod");
                Zip("nestedmod.zip", "Outer-main/", "nestedmod");
                string dir = Path.Combine(temp, "foldmod");
                Directory.CreateDirectory(Path.Combine(dir, "assets", "foldmod", "sounds", "deep"));
                File.WriteAllText(Path.Combine(dir, "modinfo.json"), "{ \"type\": \"content\", \"modid\": \"foldmod\", \"name\": \"foldmod\", \"version\": \"1.0.0\" }");
                File.WriteAllBytes(Path.Combine(dir, "assets", "foldmod", "sounds", "deep", "Song.ogg"), Mp3File());
                File.WriteAllBytes(Path.Combine(dir, "assets", "foldmod", "sounds", "ok.ogg"), VorbisFile(1));

                ModFile zf = FolderScan.Look(Path.Combine(temp, "zipmod.zip")), nf = FolderScan.Look(Path.Combine(temp, "nestedmod.zip")), ff = FolderScan.Look(dir);
                List<SoundFile> zs = SoundFiles.Of(zf), ns = SoundFiles.Of(nf), fs = SoundFiles.Of(ff);
                string Told(List<SoundFile> list) => string.Join(", ", list.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => s.Key + "=" + s.Kind + "/" + s.Channels + (s.Music ? "/music" : "")));
                SoundFile Get(List<SoundFile> list, string key) => list.FirstOrDefault(s => s.Key == key) ?? new SoundFile { Domain = "", Path = "" };
                t.Check("sounds: a zip's sound and music files are found, each with what it is", zs.Count == 6 && Get(zs, "zipmod:sounds/a/ok.ogg").Kind == SoundHeader.Vorbis && Get(zs, "zipmod:sounds/a/ok.ogg").Channels == 1
                    && Get(zs, "zipmod:sounds/a/wide.ogg").Channels == 2 && Get(zs, "zipmod:sounds/a/hum.ogg").Kind == SoundHeader.Opus && Get(zs, "zipmod:sounds/a/thump.wav").Kind == SoundHeader.Wav
                    && Get(zs, "zipmod:sounds/a/thump.wav").Extension == ".wav" && Get(zs, "zipmod:music/track.ogg").Music && Get(zs, "game:sounds/block/new.ogg").Kind == SoundHeader.Vorbis && zs.All(s => s.Bytes > 0), Told(zs));
                t.Check("sounds: also in a zip with the mod one folder down, and in a mod kept as a folder", ns.Count == 6 && Get(ns, "nestedmod:sounds/a/hum.ogg").Kind == SoundHeader.Opus
                    && fs.Count == 2 && Get(fs, "foldmod:sounds/deep/song.ogg").Kind == SoundHeader.Mp3 && Get(fs, "foldmod:sounds/ok.ogg").Kind == SoundHeader.Vorbis, nf?.NestedFolder + ": " + Told(ns) + " / folder: " + Told(fs));
            }
            finally { try { Directory.Delete(temp, true); } catch { } }

            // ---- names and files, with the game's own sounds here (a player's game) and without (a server that has none)
            SoundSource Source(bool gameHere, bool broughtGame = false)
            {
                var s = new SoundSource { IsMod = d => d == "mymod" };
                foreach (string f in new[] { "mymod:sounds/a/ok.ogg", "mymod:sounds/a/wide.ogg", "mymod:sounds/a/hum.ogg", "mymod:sounds/roll1.ogg", "mymod:sounds/roll2.ogg", "mymod:sounds/walk/metal1.ogg", "mymod:sounds/walk/metal2.ogg" }) s.Files.Add(f);
                if (gameHere)
                {
                    foreach (string f in new[] { "game:sounds/block/planks.ogg", "game:sounds/walk/grass1.ogg", "game:sounds/walk/grass2.ogg" }) s.Files.Add(f);
                    s.Config = "{ // the game's sets\n soundsets: { \"walk/grass\": [\"walk/grass1\", \"walk/grass2\"], \"mymod:walk/metal\": [\"mymod:walk/metal1\", \"mymod:walk/metal2\"], \"walk/broken\": [\"walk/grass1\", \"walk/gone\"] } }";
                }
                void U(string kind, string domain, string sound, int count, params string[] things) => s.Uses.Add(new SoundUse { Kind = kind, ThingDomain = domain, Sound = sound, Count = count, Things = things.ToList() });
                U("block", "mymod", "mymod:sounds/block/planks", 7, "mymod:crate (place)", "mymod:crate-oak (place)", "mymod:crate-pine (place)", "mymod:crate-fir (place)");
                U("block", "mymod", "mymod:sounds/a/nosuch", 1, "mymod:crate (break)");
                U("block", "mymod", "mymod:sounds/a/thump", 1, "mymod:crate (hit)");
                U("block", "mymod", "mymod:sounds/zzz*", 1, "mymod:crate (walk)");
                U("block", "mymod", "mymod:sounds/roll*", 1, "mymod:crate (inside)");
                U("creature", "mymod", "othermod:sounds/creature/howl", 1, "mymod:dog (hurt)");
                U("item", "mymod", "game:sounds/walk/grass", 1, "mymod:stick (attack)");
                U("item", "mymod", "game:sounds/walk/broken", 1, "mymod:stick (equip)");
                U("block", "mymod", "mymod:sounds/walk/metal", 1, "mymod:floor (walk)");
                U("block", "mymod", "mymod:sounds/a/wide", 2, "mymod:crate (ambient)", "mymod:bell (hit)");
                U("block", "mymod", "mymod:sounds/a/ok", 1, "mymod:crate (hit, axe)");
                U("block", "mymod", "mymod:sounds/a/hum", 1, "mymod:lamp (ambient)");
                U("block", "game", "game:sounds/block/nosuchgame", 3, "game:planks (place)");
                U("block", "game", "mymod:sounds/a/gone", 1, "game:planks (hit)");
                U("block", "mymod", "mymod:textures/oops", 1, "mymod:odd (hit)");
                SoundFile F(string path, string kind, int channels = 1, long bytes = 20000) => new SoundFile { Domain = "mymod", Path = path, Kind = kind, Channels = channels, Bytes = bytes, Music = path.StartsWith("music/") };
                s.ModFiles.Add(("mymod", new List<SoundFile>
                {
                    F("sounds/a/ok.ogg", SoundHeader.Vorbis), F("sounds/a/wide.ogg", SoundHeader.Vorbis, 2), F("sounds/a/thump.wav", SoundHeader.Wav), F("sounds/a/hum.ogg", SoundHeader.Opus), F("sounds/a/song.ogg", SoundHeader.Mp3),
                    F("sounds/a/big.ogg", SoundHeader.Vorbis, 1, 3 * 1024 * 1024), F("music/track.ogg", SoundHeader.Opus, 2, 5 * 1024 * 1024), F("sounds/roll1.ogg", SoundHeader.Vorbis), F("sounds/a/notlooked.ogg", null),
                }));
                // A mod that brings a sound under the game's name (assets/game/sounds/...), and a block of its that names one of the game's own.
                if (broughtGame)
                {
                    s.Files.Add("game:sounds/block/new.ogg");
                    s.ModFiles.Add(("mymod", new List<SoundFile> { new SoundFile { Domain = "game", Path = "sounds/block/new.ogg", Kind = SoundHeader.Vorbis, Channels = 1, Bytes = 20000 } }));
                    U("block", "mymod", "game:sounds/block/planks", 2, "mymod:shelf (place)", "mymod:shelf (break)");
                }
                return s;
            }
            SoundScan scan = SoundScan.Read(Source(true)), bare = SoundScan.Read(Source(false));
            SoundScan broughtBare = SoundScan.Read(Source(false, true)), broughtHere = SoundScan.Read(Source(true, true));
            string Gone(SoundScan s) => string.Join(" | ", s.Missings.Select(m => m.Mod + " " + m.Sound + " " + m.Why + (m.HintKind != null ? "/" + m.HintKind : "") + (m.Hint != null ? "=" + m.Hint : "") + " x" + m.Uses));
            SoundScan.Missing Lost(SoundScan s, string sound) => s.Missings.FirstOrDefault(m => m.Sound == sound) ?? new SoundScan.Missing();
            t.Check("sounds: names that lead to no file, each told to the mod whose thing names it; a set of sounds and a name ending in * count as found when a file is there",
                scan.Named == 15 && scan.Judged == 13 && scan.GameSoundsHere && scan.ConfigRead && scan.Sets == 3 && scan.Missings.Count == 7 && scan.Missings.All(m => m.Mod == "mymod")
                && Lost(scan, "mymod:sounds/a/nosuch").Why == "nofile" && Lost(scan, "mymod:sounds/a/nosuch").HintKind == null && Lost(scan, "mymod:sounds/a/gone").Why == "nofile" && Lost(scan, "mymod:sounds/zzz*").Why == "nobegin"
                && !scan.Missings.Any(m => m.Sound.Contains("roll") || m.Sound.Contains("metal") || m.Sound.EndsWith("walk/grass") || m.Sound.Contains("nosuchgame") || m.Sound.Contains("oops")), scan.Named + " names, " + scan.Judged + " judged: " + Gone(scan));
            t.Check("sounds: what was probably meant is said: the file is there with another ending, the game has the sound under its own name, the sound is of a mod that isn't installed, a set has a file missing",
                Lost(scan, "mymod:sounds/a/thump").HintKind == "kind" && Lost(scan, "mymod:sounds/a/thump").Hint == ".wav" && Lost(scan, "mymod:sounds/block/planks").HintKind == "game" && Lost(scan, "mymod:sounds/block/planks").Hint == "game:block/planks"
                && Lost(scan, "mymod:sounds/block/planks").Uses == 7 && Lost(scan, "othermod:sounds/creature/howl").HintKind == "nomod" && Lost(scan, "othermod:sounds/creature/howl").Kind == "creature"
                && Lost(scan, "game:sounds/walk/broken").Why == "set" && Lost(scan, "game:sounds/walk/broken").Hint == "game:sounds/walk/gone", Gone(scan));
            t.Check("sounds: files the game can't play (another ending, Opus or an MP3 under the name .ogg), a stereo file used in the world, and a long one",
                scan.Unplayables.Count == 4 && scan.Unplayables.Any(u => u.Path == "sounds/a/thump.wav" && u.Kind == "wav" && !u.NamedOgg) && scan.Unplayables.Any(u => u.Path == "sounds/a/hum.ogg" && u.Kind == SoundHeader.Opus && u.NamedOgg)
                && scan.Unplayables.Any(u => u.Path == "sounds/a/song.ogg" && u.Kind == SoundHeader.Mp3) && scan.Unplayables.Any(u => u.Path == "music/track.ogg" && u.Music) && scan.Stereos.Count == 1 && scan.Stereos[0].Path == "sounds/a/wide.ogg"
                && scan.Stereos[0].Uses == 2 && scan.Longs.Count == 1 && scan.Longs[0].Path == "sounds/a/big.ogg" && scan.Looked == 8 && !scan.Clean,
                string.Join(", ", scan.Unplayables.Select(u => u.Path + "=" + u.Kind)) + " / stereo: " + string.Join(", ", scan.Stereos.Select(s => s.Path + " x" + s.Uses)) + " / long: " + string.Join(", ", scan.Longs.Select(l => l.Path)));
            t.Check("sounds: on a side without the game's own sounds, names of the game's sounds are left alone and a mod's numbered files are taken for a set", !bare.GameSoundsHere && !bare.ConfigRead && bare.Missings.Count == 6
                && !bare.Missings.Any(m => m.Sound.StartsWith("game:") || m.Sound.Contains("metal")) && Lost(bare, "mymod:sounds/block/planks").Why == "nofile" && Lost(bare, "mymod:sounds/block/planks").HintKind == null, Gone(bare));

            t.Check("sounds: a sound a mod brings under the game's name doesn't make the game's own sounds count as here: on a server the game's names are still left alone, with them here they are found",
                !broughtBare.GameSoundsHere && broughtBare.GameFiles == 0 && broughtBare.Missings.Count == bare.Missings.Count && !broughtBare.Missings.Any(m => m.Sound.StartsWith("game:"))
                && broughtHere.GameSoundsHere && broughtHere.GameFiles == scan.GameFiles && broughtHere.Missings.Count == scan.Missings.Count,
                "on a server: the game's sound files " + broughtBare.GameFiles + ", " + broughtBare.Missings.Count + " missing (" + Gone(broughtBare) + ") / with the game's sounds: " + broughtHere.GameFiles + " files, " + broughtHere.Missings.Count + " missing");

            string Page(bool full, string onlyMod, SoundScan s)
            {
                var x = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Topic = Checks.TopicSounds, Ev = doctor.EvidenceNow(false), ListAll = true };
                Checks.SoundCards(x, full, onlyMod, s);
                return x.R.PlainText(sapi.World);
            }
            string page = Page(true, null, scan), up = Page(false, null, scan), own = Page(false, "mymod", scan), others = Page(false, "nosuchmod", scan), server = Page(true, null, bare);
            File.WriteAllText(Path.Combine(folder, "sound-cards.txt"), page + "\n\n---- on the check-up\n" + up + "\n\n---- on the mod's own page\n" + own + "\n\n---- a server without the game's sounds\n" + server);
            t.Check("sounds page: the names that lead nowhere under the mod, with what names each and what was probably meant", page.Contains("== Sounds ==") && page.Contains("15 sound name(s) in use and 8 sound file(s)")
                && page.Contains(DoctorReport.WarnMark + " mymod names 7 sound(s) that aren't there") && page.Contains("mymod:sounds/block/planks: named by block mymod:crate (place), mymod:crate-oak (place), mymod:crate-pine (place), mymod:crate-fir (place) and 3 more")
                && page.Contains("The game has a sound of that name. In a mod's own files it has to be written game:block/planks.") && page.Contains("There is a file of that name ending in .wav. The game only looks for .ogg.")
                && page.Contains("othermod:sounds/creature/howl: named by creature mymod:dog (hurt)") && page.Contains("It would be a sound of othermod, which isn't installed.") && page.Contains("No sound file begins with that.")
                && page.Contains("game:sounds/walk/broken: named by item mymod:stick (equip)") && page.Contains("It is a set of sounds, and game:sounds/walk/gone of the set isn't there."),
                First(page, "names 7") + " / " + First(page, "block/planks:") + " / " + First(page, "howl"));
            t.Check("sounds page: the files the game can't play, the stereo ones and the long ones", page.Contains(DoctorReport.WarnMark + " mymod has 4 sound file(s) the game can't play")
                && page.Contains("mymod:sounds/a/thump.wav: the game only looks for sound files ending in .ogg") && page.Contains("mymod:sounds/a/hum.ogg: Opus sound in an Ogg file") && page.Contains("mymod:sounds/a/song.ogg: MP3 sound under a name ending in .ogg")
                && page.Contains(DoctorReport.InfoMark + " mymod uses 1 stereo sound(s) for things that have a place in the world") && page.Contains("mymod:sounds/a/wide.ogg: named by block mymod:crate (ambient), mymod:bell (hit)")
                && page.Contains(DoctorReport.InfoMark + " mymod has 1 long sound(s), 3 MB together") && !page.Contains("aren't on this server"), First(page, "can't play") + " / " + First(page, "song.ogg") + " / " + First(page, "stereo") + " / " + First(page, "long sound"));
            t.Check("sounds: the check-up has the cards short, with a button to the mod's sounds, and leaves the long sounds out", up.Contains("mymod names 7 sound(s) that aren't there") && up.Contains("... and 4 more")
                && up.Contains("mymod's sounds (/doctor sounds mymod)") && up.Contains("can't play") && up.Contains("stereo") && !up.Contains("long sound") && !up.Contains("== Sounds"), First(up, "names 7") + " / " + First(up, "/doctor sounds") + " / " + First(up, "more"));
            t.Check("sounds: a mod's own page has its sounds, another mod's nothing", own.Contains(DoctorReport.WarnMark + " It names 7 sound(s) that aren't there") && own.Contains("It has 4 sound file(s) the game can't play")
                && own.Contains("It uses 1 stereo sound(s)") && own.Contains("It has 1 long sound(s), 3 MB together") && others.Trim().Length == 0, own.Replace("\n", " / ").Substring(0, Math.Min(300, own.Length)));
            t.Check("sounds: a server without the game's sounds says that it left those names alone", server.Contains("aren't on this server") && server.Contains("mymod names 6 sound(s)"), First(server, "this server") + " / " + First(server, "names "));
            var fine = new SoundScan { Judged = 12, Looked = 30, GameSoundsHere = true };
            t.Check("sounds: with nothing wrong it says so", Page(true, null, fine).Contains(DoctorReport.OkMark + " Sounds: the 12 sound name(s)") && Page(false, null, fine).Contains("all lead to a file") && Page(false, "mymod", fine).Trim().Length == 0
                && Page(true, "mymod", fine).Contains("mymod's sounds are all there"), First(Page(true, null, fine), "Sounds:"));

            // ---- which side looks
            DoctorContext Asked(EnumAppSide side, bool sameProcess) => new DoctorContext { Doctor = doctor, Api = sapi, Side = side, SameProcess = sameProcess };
            t.Check("sounds: one side looks: the player's game when it has the doctor, the server for its console and for players without", Checks.SoundsHere(Asked(EnumAppSide.Client, false)) && Checks.SoundsHere(Asked(EnumAppSide.Client, true))
                && Checks.SoundsHere(Asked(EnumAppSide.Server, false)) && !Checks.SoundsHere(Asked(EnumAppSide.Server, true)) && !doctor.HasDoctor(null));

            // ---- creatures' tasks (1.19.1): the older kind looks among the creature's own mod's sounds, the newer among the game's
            SoundSource.TaskSoundRule K(string code) => SoundSource.TaskKind(code);
            t.Check("sounds: the game's own list says which kind a creature's task is", K("wander") == SoundSource.TaskSoundRule.Creatures && K("meleeattack") == SoundSource.TaskSoundRule.Creatures && K("wander-r") == SoundSource.TaskSoundRule.Games
                && K("nosuchtask") == SoundSource.TaskSoundRule.Unknown, K("wander") + ", " + K("meleeattack") + ", " + K("wander-r") + ", " + K("nosuchtask"));
            var brain = JsonObject.FromJson("{ code: 'taskai', aitasks: [ { code: 'wander', sound: 'creature/howl', finishSound: 'game:creature/end' }, { code: 'wander-r', sound: 'sounds/creature/new' }, { code: 'idle', enabled: false, sound: 'off' }, { code: 'nosuchtask', sound: 'x' }, { code: 'fleeentity' } ] }");
            string heard = string.Join(" | ", SoundSource.TaskSounds(brain, "mymod", K).Select(s => s.slot + "=" + s.sound.Domain + ":" + s.sound.Path));
            t.Check("sounds: a creature's tasks name theirs the way the game reads them", heard == "wander sound=mymod:sounds/creature/howl | wander finishSound=game:sounds/creature/end | wander-r sound=game:sounds/creature/new"
                && !SoundSource.TaskSounds(JsonObject.FromJson("{ code: 'health' }"), "mymod", K).Any(), heard);
            int gamesTasks = sapi.World.EntityTypes.Where(e => e?.Server?.BehaviorsAsJsonObj != null).Sum(e => e.Server.BehaviorsAsJsonObj.Sum(b => SoundSource.TaskSounds(b, e.Code.Domain, K).Count()));
            t.Check("sounds: the game's own creatures have such sounds, so they are read where they are", gamesTasks > 20, gamesTasks + " in all");

            // ---- this server's own blocks, items, creatures and mods
            Evidence real = doctor.EvidenceNow(true);
            var rx = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Topic = Checks.TopicSounds, Ev = real, ListAll = true };
            SoundScan now = Checks.SoundsNow(rx);
            string realPage = doctor.BuildPage(real, null, "en", Checks.TopicSounds, "").PlainText(sapi.World);
            string summary = now == null ? "no scan" : now.Named + " names in use, " + now.Judged + " judged; the game's sound files here: " + now.GameFiles + ", mods': " + now.ModFilesHere + "; mods' files looked into: " + now.Looked
                + "; sets: " + now.Sets + " (soundconfig.json read: " + now.ConfigRead + "); missing: " + (now.Missings.Count == 0 ? "none" : Gone(now)) + "; can't be played: " + now.Unplayables.Count + "; stereo: " + now.Stereos.Count + "; long: " + now.Longs.Count;
            File.WriteAllText(Path.Combine(folder, "page-sounds.txt"), realPage + "\n\n" + summary + "\n");
            t.Check("sounds real: this server's blocks, items and creatures are gone through for the sounds they name", now != null && now.Named > 50 && realPage.Contains("== Sounds") && !realPage.Contains("stopped with an error"), summary);
            t.Check("sounds real: the check-up's questions lead to the page", doctor.CheckUp(doctor.BuildPage(real, null, "en", Pages.Overview, ""), real, null, "en").PlainText(sapi.World).Contains("/doctor sounds"));
        }

        static string First(string text, string word)
        {
            foreach (string line in text.Split('\n')) if (line.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return LogScan.Shorten(line.Trim(), 260);
            return "no line with '" + word + "'";
        }

        /// <summary>The self-test's listeners on the event bus only answer while it runs (they can't be taken off again).</summary>
        static bool busTest;

        static void PagesOnRealServer(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder)
        {
            Evidence ev = doctor.EvidenceNow(true);
            t.Check("real: the server's log was read", ev.Log != null && ev.Log.Found && ev.Log.Error == null && ev.Log.GameVersion != null, ev.Log?.Error ?? (ev.Log?.Lines + " lines, " + ev.Log?.Issues.Count + " kinds of errors and warnings, read in " + ev.ReadMilliseconds + " ms"));
            t.Check("real: the Mods folders were looked through", ev.Folder != null && ev.Folder.Folders.Count > 0 && ev.Folder.Files.Any(f => f.ModId == DoctorApi.ModId && f.Loaded),
                ev.Folder == null ? "none" : ev.Folder.Folders.Count + " folders, " + ev.Folder.Files.Count + " files");
            t.Check("real: the doctor knows its own mod", ev.Mods.Get(DoctorApi.ModId) != null && ev.Mods.ModOfType(typeof(SelfTest).FullName) == DoctorApi.ModId
                && ev.Mods.ModOfFrame("   at VintageDoctor.SelfTest.Run(VintageDoctorSystem doctor) in x.cs:line 1") == DoctorApi.ModId && ev.Mods.ModOfFrame("   at Vintagestory.Server.ServerMain.Process()") == null);
            t.Check("real: the doctor's own list of known problems was read from its assets", doctor.Known.Sources.Any(s => s.StartsWith("vintagedoctor:")) && doctor.Known.Count > 0,
                doctor.Known.Count + " known, sources: " + string.Join(", ", doctor.Known.Sources) + (doctor.Known.LoadErrors.Count > 0 ? "; errors: " + string.Join(" | ", doctor.Known.LoadErrors) : ""));
            t.Check("real: no known-problem list failed to load", doctor.Known.LoadErrors.Count == 0, string.Join(" | ", doctor.Known.LoadErrors));

            string firstMod = ev.Mods.UserMods.FirstOrDefault(m => m.Id != DoctorApi.ModId)?.Id ?? DoctorApi.ModId;
            var pages = new List<(string topic, string arg)>
            {
                (Pages.Overview, ""), ("deep", ""), (Checks.TopicCrash, ""), (Checks.TopicStartup, ""), (Checks.TopicLog, ""), (Checks.TopicLog, firstMod), (Checks.TopicMods, ""),
                (Checks.TopicMod, DoctorApi.ModId), (Checks.TopicMod, firstMod), (Checks.TopicMod, "nosuchmod"), (Checks.TopicPerf, ""), (Checks.TopicNetwork, ""), (Checks.TopicLeaks, ""), (Checks.TopicFiles, ""), (Checks.TopicPatches, ""), (Checks.TopicClashes, ""),
                (Checks.TopicChanges, ""), (Checks.TopicWorld, ""), (Checks.TopicItem, "game:ingot-copper"), (Checks.TopicItem, "game:nosuchitem"), (Checks.TopicItem, ""), (Checks.TopicBlock, ""),
                (Checks.TopicCraft, "game:axe-copper"), (Checks.TopicCraft, "game:ingot-copper"), (Pages.BugReportTopic, ""), (Pages.BugReportTopic, firstMod), (Pages.Api, ""),
                ("example-tanks", ""), ("example-pipes", ""), ("nosuchpage", ""), (firstMod, ""), ("game:ingot-copper", "")
            };
            foreach (var (topic, arg) in pages)
            {
                string name = "page-" + topic.Replace(':', '_') + (arg.Length > 0 ? "-" + arg.Replace(':', '_') : "");
                try
                {
                    var x = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Topic = topic, Argument = arg, Ev = ev };
                    Pages.Build(x);
                    string text = (x.Topic == Pages.Overview ? doctor.CheckUp(x.R, ev, null, "en") : x.R).PlainText(sapi.World);
                    File.WriteAllText(Path.Combine(folder, name + ".txt"), text);
                    // A text missing from the lang file comes back as its key.
                    bool keys = System.Text.RegularExpressions.Regex.IsMatch(text, @"vintagedoctor:[a-z]+-[a-z0-9-]+");
                    bool crashed = text.Contains("check-crashed") || text.Contains("stopped with an error");
                    t.Check("real: " + name, text.Length > 20 && !keys && !crashed, text.Length + " chars" + (keys ? ", a text is missing from the lang file" : "") + (crashed ? ", a check threw" : ""));
                }
                catch (Exception e) { t.Check("real: " + name, false, e.GetType().Name + ": " + e.Message); }
            }
            string overview = File.ReadAllText(Path.Combine(folder, "page-overview.txt"));
            t.Check("real: the check-up has cards and buttons", overview.Contains(DoctorReport.OkMark) && overview.Contains("/doctor crash") && overview.Contains("/doctor bugreport"));
            t.Check("real: what used to be the deeper checks is in it (patches of two mods on one thing, things without a name, every zip read to its end)",
                (overview.Contains("no two mods replacing the same thing") || overview.Contains("replaced or removed by more than one mod")) && (overview.Contains("have names") || overview.Contains("instead of a name"))
                && ev.Folder.Files.Any(f => f.Tested) && ev.Folder.Files.Where(f => f.Kind == "zip" && f.ReadError == null).All(f => f.Tested),
                First(overview, "names") + " / " + First(overview, "replac") + " / " + ev.Folder.Files.Count(f => f.Tested) + " zips read to the end");
            string bug = File.ReadAllText(Path.Combine(folder, "page-bugreport.txt"));
            t.Check("real: the bug report has the mod list and no addresses", bug.Contains("Mods (") && bug.Contains("Findings") && !System.Text.RegularExpressions.Regex.IsMatch(bug, @"\b\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}:\d+"));
            t.Check("real: the bug report was saved", File.Exists(Path.Combine(doctor.DataFolder, "bug-report-server.txt")));
        }

        /// <summary>
        /// A place for code patches to meet, for the test run only: the example mod patches it (its code runs after
        /// it) and the self-test patches it too (before it), so the page about code patches has a real place that
        /// two mods share to show.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static int SharedPlace() => 1;
        public static void BeforeSharedPlace() { }

        /// <summary>
        /// Wherever a page speaks of a log there is a button that opens it (1.4.0): the file where one log is meant,
        /// the Logs folder for the logs as a whole. Only on the player's own computer: a server that is another
        /// computer (as this test's is) has nothing the player could open, so the pages are built here as single
        /// player would build them, too.
        /// </summary>
        static void OpeningLogs(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder)
        {
            Evidence ev = doctor.EvidenceNow(false);
            DoctorContext New(EnumAppSide side, bool sameComputer, string topic) => new DoctorContext { Doctor = doctor, Api = sapi, Side = side, LanguageCode = "en", Topic = topic, Ev = ev, SameProcess = sameComputer };
            // The files a line's buttons open ("folder" for the Logs folder itself).
            IEnumerable<string> Opens(DoctorLine l) => DoctorReport.ActionToken.Matches(l.Text ?? "").Cast<System.Text.RegularExpressions.Match>()
                .Where(m => m.Groups[1].Value == "folder" && m.Groups[2].Value == DoctorReport.LogsFolder).Select(m => m.Groups[3].Value.Length == 0 ? "folder" : m.Groups[3].Value);
            // What the buttons of a card (or of a line by itself) open: the line with these words, and what is under it.
            string Of(DoctorContext c, string words)
            {
                int i = c.R.Lines.FindIndex(l => (l.Text ?? "").Contains(words));
                if (i < 0) return "(no line says '" + words + "')";
                var found = new List<string>();
                for (int k = i; k < c.R.Lines.Count; k++)
                {
                    DoctorLine l = c.R.Lines[k];
                    bool buttonsOnly = DoctorReport.ActionToken.Replace(l.Text ?? "", "").Trim().Length == 0;
                    if (k > i && (l.Style == DoctorLineStyle.Heading || !(l.Indent > 0 || l.Style == DoctorLineStyle.Note || buttonsOnly))) break;
                    found.AddRange(Opens(l));
                }
                return string.Join("+", found.OrderBy(f => f, StringComparer.Ordinal));
            }
            bool Offers(DoctorContext c) => c.R.Lines.Any(l => (l.Text ?? "").Contains("{{folder|"));

            t.Check("logs: only a plain log or text file's name is ever opened", DoctorReport.OpenableFile("client-main.log") && DoctorReport.OpenableFile("server-main-2.log") && DoctorReport.OpenableFile("notes.txt")
                && !DoctorReport.OpenableFile("../client-main.log") && !DoctorReport.OpenableFile("a/b.log") && !DoctorReport.OpenableFile("a\\b.log") && !DoctorReport.OpenableFile("evil.txt".Replace("txt", "exe"))
                && !DoctorReport.OpenableFile("x.log.txt".Replace("txt", "exe")) && !DoctorReport.OpenableFile(".log") && !DoctorReport.OpenableFile("") && !DoctorReport.OpenableFile(null) && !DoctorReport.OpenableFile("a b.log") && !DoctorReport.OpenableFile("C:x.log"));

            // A page put together by hand, with every way a log is spoken of.
            void Write(DoctorContext x)
            {
                x.Section(x.T("sec-log"));
                x.Line(x.T("log-summary", 1, 2, 3, 4, x.MainLogName), DoctorLineStyle.Note);
                x.Warn(x.T("log-errors", 2, 5, 1));
                x.Explain(x.T("log-errors-why"));
                x.LinkButton(Checks.TopicLog, "", x.T("btn-log"));
                x.Ok(x.T("crash-none"));
                x.Info("A mod's card: see server-debug.log, and client-main.log on your side");
                x.Info("An oak log is worth nothing, the catalogue is long and so is the backlog");
                x.Warn("Some Mod 1.0: " + x.T("mods-crashes", 2) + ", " + x.T("mods-errors", 3));
                x.Info("A card that has its button already");
                x.Detail("from its author, who names " + x.MainLogName);
                x.LogButton();
                Pages.LogButtons(x);
            }
            // Whether a log's file is there decides between the file and its folder: here, first, they all are.
            System.Func<string, bool> real = Pages.LogFileExists;
            try
            {
                Pages.LogFileExists = _ => true;
                DoctorContext here = New(EnumAppSide.Server, true, Checks.TopicLog);
                Write(here);
                File.WriteAllText(Path.Combine(folder, "log-buttons.txt"), string.Join("\n", here.R.Lines.Select(l => new string(' ', l.Indent * 2) + l.Text)));
                t.Check("logs: the log's own page has one button for its file, under its heading, however often the page names it",
                    Of(here, x_("sec-log")) == "server-main.log" && here.R.Lines.Count > 1 && Opens(here.R.Lines[1]).SequenceEqual(new[] { "server-main.log" }), Of(here, x_("sec-log")));
                t.Check("logs: a card that speaks of the log gets a button that opens it, next to the buttons it has",
                    Of(here, "kind(s) of errors in the log this session") == "server-main.log" && here.R.Lines.Any(l => l.Text.Contains("{{open|log|") && l.Text.Contains("{{folder|logs|server-main.log|Open server-main.log}}")),
                    Of(here, "kind(s) of errors in the log this session"));
                t.Check("logs: where it is the logs as a whole, or a file that may not be there, the button opens the Logs folder", Of(here, "No crash reports") == "folder"
                    && here.R.Lines.Any(l => l.Text.Contains("{{folder|logs||Open the Logs folder}}")), Of(here, "No crash reports"));
                t.Check("logs: a log named by its file gets a button whoever wrote the line, and a wooden log gets none", Of(here, "A mod's card") == "client-main.log+server-debug.log" && Of(here, "An oak log") == "",
                    Of(here, "A mod's card") + " / " + Of(here, "An oak log"));
                t.Check("logs: a card about a mod's crashes and its errors opens the crash reports and the log", Of(here, "Some Mod 1.0") == "server-crash.log+server-main.log", Of(here, "Some Mod 1.0"));
                t.Check("logs: a card that has the button already keeps the one", Of(here, "A card that has its button already") == "server-main.log", Of(here, "A card that has its button already"));
                string once = string.Join("\n", here.R.Lines.Select(l => l.Text));
                Pages.LogButtons(here);
                t.Check("logs: looking twice adds nothing", string.Join("\n", here.R.Lines.Select(l => l.Text)) == once);
                DoctorContext away = New(EnumAppSide.Server, false, Checks.TopicLog);
                Write(away);
                t.Check("logs: a server that is another computer offers no buttons for its files", !Offers(away), string.Join(" | ", away.R.Lines.Where(l => l.Text.Contains("{{folder|")).Select(l => l.Text).Take(3)));
                DoctorContext game = New(EnumAppSide.Client, false, Checks.TopicLog);
                Write(game);
                t.Check("logs: the player's game opens its own log, and not a server's by name when that server is elsewhere",
                    Of(game, "kind(s) of errors in the log this session") == "client-main.log" && Of(game, "A mod's card") == "client-main.log" && Of(game, "Some Mod 1.0") == "client-crash.log+client-main.log",
                    Of(game, "kind(s) of errors in the log this session") + " / " + Of(game, "A mod's card") + " / " + Of(game, "Some Mod 1.0"));
                // A file that isn't there: its folder instead, and no button at all for it next to a file that is.
                Pages.LogFileExists = name => name == "server-main.log";
                DoctorContext some = New(EnumAppSide.Server, true, Checks.TopicLog);
                Write(some);
                t.Check("logs: a log that was never written (no crash yet) isn't offered: the folder is, or the file that is there", Of(some, "Some Mod 1.0") == "server-main.log" && Of(some, "A mod's card") == "folder"
                    && Of(some, "kind(s) of errors in the log this session") == "server-main.log", Of(some, "Some Mod 1.0") + " / " + Of(some, "A mod's card") + " / " + Of(some, "kind(s) of errors in the log this session"));
            }
            finally { Pages.LogFileExists = real; }
            bool crashed = File.Exists(Path.Combine(GamePaths.Logs, "server-crash.log"));

            // The real pages, as the world's side of a single-player game builds them, and as this server does.
            foreach (bool sp in new[] { true, false })
            {
                var built = new Dictionary<string, DoctorContext>();
                foreach (string topic in new[] { Checks.TopicLog, Checks.TopicCrash, Checks.TopicStartup, Checks.TopicMods, Pages.Overview })
                {
                    DoctorContext c = New(EnumAppSide.Server, sp, topic);
                    Pages.Build(c);
                    built[topic] = c;
                    if (sp) File.WriteAllText(Path.Combine(folder, "single-player-" + topic + ".txt"), string.Join("\n", c.R.Lines.Select(l => new string(' ', l.Indent * 2) + l.Text)));
                }
                if (!sp)
                {
                    t.Check("logs: on this server, which is another computer to its players, the real pages offer none either", !built.Values.Any(Offers),
                        string.Join(" | ", built.Values.SelectMany(c => c.R.Lines).Where(l => l.Text.Contains("{{folder|")).Select(l => l.Text).Take(3)));
                    continue;
                }
                t.Check("logs: the real page of the log has the button for server-main.log at its top", Of(built[Checks.TopicLog], x_("sec-log")) == "server-main.log", Of(built[Checks.TopicLog], x_("sec-log")));
                t.Check("logs: the real page of crash reports has the one for server-crash.log, or for the folder when there never was a crash",
                    crashed ? Of(built[Checks.TopicCrash], x_("sec-crash")) == "server-crash.log" && Of(built[Checks.TopicCrash], "The game crashed").Contains("server-crash.log")
                        : Of(built[Checks.TopicCrash], x_("sec-crash")) == "folder" && Of(built[Checks.TopicCrash], "No crash reports") == "folder",
                    Of(built[Checks.TopicCrash], x_("sec-crash")) + " / " + Of(built[Checks.TopicCrash], "No crash reports") + " / " + Of(built[Checks.TopicCrash], "The game crashed"));
                t.Check("logs: the real page of the start-up, which is read from the log, has it too", Of(built[Checks.TopicStartup], x_("sec-startup")) == "server-main.log", Of(built[Checks.TopicStartup], x_("sec-startup")));
                // Every card of the check-up that says "the log" or "crash report" has a button for one or the other.
                DoctorContext up = built[Pages.Overview];
                var without = new List<string>();
                int spoken = 0;
                for (int i = 0; i < up.R.Lines.Count; i++)
                {
                    DoctorLine l = up.R.Lines[i];
                    if (l.Style != DoctorLineStyle.Check || l.Indent != 0) continue;
                    string title = DoctorReport.ActionToken.Replace(l.Text ?? "", "");
                    if (!System.Text.RegularExpressions.Regex.IsMatch(title, @"\bin the log\b|\b[Cc]rash reports?\b")) continue;
                    spoken++;
                    bool has = false;
                    for (int k = i; k < up.R.Lines.Count && (k == i || up.R.Lines[k].Indent > 0 || up.R.Lines[k].Style == DoctorLineStyle.Note); k++) has |= Opens(up.R.Lines[k]).Any();
                    if (!has) without.Add(title);
                }
                t.Check("logs: on the real check-up every card that speaks of the log or of crash reports has a button for it", spoken > 0 && without.Count == 0, spoken + " such card(s); without: " + string.Join(" | ", without.Take(4)));
            }

            // Both sides of a single-player game find "no errors in the log": said once, with a button for each side's log.
            var mine = new DoctorReport();
            var worlds = new DoctorReport();
            void Clean(DoctorReport r, string file)
            {
                r.Lines.Add(new DoctorLine { Text = DoctorReport.OkMark + " No errors in the log this session.", Style = DoctorLineStyle.Check, Section = DoctorReport.GameSection });
                r.Lines.Add(new DoctorLine { Text = DoctorReport.FileIn(DoctorReport.LogsFolder, file, "Open " + file), Style = DoctorLineStyle.Text, Indent = 1, Section = DoctorReport.GameSection });
            }
            Clean(mine, "client-main.log");
            Clean(worlds, "server-main.log");
            var both = new DoctorReport();
            var bothX = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Topic = Pages.Overview, Ev = ev, R = both };
            Pages.Arrange(bothX, new List<(DoctorReport half, string note)> { (mine, null), (worlds, "From the world's side:") }, null, true, true);
            string buttons = both.Lines.FirstOrDefault(l => l.Text.Contains("|client-main.log|"))?.Text ?? "";
            t.Check("logs: what both sides found alike is one card with a button for each side's log", both.Lines.Count(l => l.Text.Contains("No errors in the log this session.")) == 1
                && buttons.Contains("|server-main.log|") && !both.Lines.Any(l => l.Text == "From the world's side:"), both.Lines.Count(l => l.Text.Contains("No errors in the log this session.")) + " card(s): " + buttons);

            string x_(string key) => Vintagestory.API.Config.Lang.GetL("en", "vintagedoctor:" + key);
        }

        /// <summary>
        /// Formatting tags out of place (1.5.0): the game's errors read the way the game writes them, and traced to
        /// the text, and so the mod, they came from. The sick server has the real thing (a test mod makes the game's
        /// own parser write them).
        /// </summary>
        static void FormattingTags(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder)
        {
            string Msgs(string text) => string.Join(" | ", TextTags.Errors(text).Select(e => e.message));
            const string tail = " See debug log for full text.";
            t.Check("tags: a > on its own is found where the game finds it, in the game's words", Msgs("Pull the lever -> the gate opens")
                == "Found closing tag char > but no tag was opened at 16. Use &gt;/&lt; if you want to display them as plain characters." + tail, Msgs("Pull the lever -> the gate opens"));
            t.Check("tags: a closing tag that doesn't match the one open", Msgs("<strong>Hot!</font> Don't touch") == "Found closing tag <font> at position 18 but <strong> should be closed first." + tail, Msgs("<strong>Hot!</font> Don't touch"));
            t.Check("tags: a closing tag never opened", Msgs("done</i>") == "Found closing tag <i> at position 7 but it was never opened." + tail, Msgs("done</i>"));
            t.Check("tags: what the game reads fine is fine", Msgs("A <strong>proper</strong> text, &gt; written out<br><icon name=x/> and <font color=\"#fff\">this</font>") == "", Msgs("A <strong>proper</strong> text"));
            t.Check("tags: as in the game, a > on its own then counts as a tag left open", Msgs("a > b </x>") == "Found closing tag char > but no tag was opened at 2. Use &gt;/&lt; if you want to display them as plain characters." + tail
                + " | Found closing tag <x> at position 9 but <> should be closed first." + tail, Msgs("a > b </x>"));
            t.Check("tags: an error's kind and place are read back from its words", TextTags.Kind(TextTags.Errors("x -> y")[0].message) == ">" && TextTags.Position(TextTags.Errors("x -> y")[0].message) == 3
                && TextTags.Kind(TextTags.Errors("<b>x</i>")[0].message) == "</i><b>" && !TextTags.IsTagError("Found closing tags everywhere") && TextTags.IsTagError(TextTags.Errors("x -> y")[0].message));
            string fixture = "1.1.2026 10:00:00 [Error] " + TextTags.Errors("x -> y")[0].message + "\n1.1.2026 10:00:01 [Error] " + TextTags.Errors("x -> y")[0].message + "\n1.1.2026 10:00:02 [Error] [somemod] a real error\n";
            LogScan scanned = LogScan.FromText(fixture, doctor.Snapshot());
            t.Check("tags: the log reader sets the game's tag errors aside, each time, and doesn't count them among the errors", scanned.TagErrors.Count == 2 && scanned.Issues.Count == 1, scanned.TagErrors.Count + " / " + scanned.Issues.Count);

            // Whose they are: made-up texts of made-up mods, and made-up errors in the log.
            string Run(string[] errors, Dictionary<string, string> shown, params (string key, string text)[] texts)
            {
                var ev = new Evidence { Side = EnumAppSide.Server, Mods = doctor.Snapshot(), Log = LogScan.FromText("", doctor.Snapshot()) };
                foreach (string e in errors) ev.Log.TagErrors.Add(("1.1.2026 10:00:00", e));
                if (shown != null) ev.TagTexts = shown;
                var x = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Topic = Checks.TopicClashes, Ev = ev, ListAll = true };
                Checks.TextTagsCheck(x, true, null, TextTags.Scan(texts.Select(p => new KeyValuePair<string, string>(p.key, p.text))));
                return x.R.PlainText(sapi.World);
            }
            string err = TextTags.Errors("Press it -> done")[0].message;
            string exact = Run(new[] { err, err }, null, ("alpha:help", "Press it -> done"), ("alpha:other", "a <b>x</i>"), ("beta:fine", "all good"));
            t.Check("tags: errors that fit one mod's text word for word are that mod's, with the text's key and what is wrong",
                exact.Contains("alpha's texts have formatting tags out of place: 2 error(s) about them in the log this session") && exact.Contains("alpha:help: a > with no < before it, at character 10: Press it -> done")
                && exact.Contains("Also alpha:other: </i> while <b> is still open") && !exact.Contains("beta"), exact.Replace("\n", " / "));
            string moved = Run(new[] { TextTags.Errors("Name: Press it -> done")[0].message }, null, ("alpha:help", "Press it -> done"));
            t.Check("tags: the same mistake at another place (something was put in front) is that mod's too, as likely", moved.Contains("alpha's texts are the likely cause of 1 error(s)") && moved.Contains("(likely"), moved.Replace("\n", " / "));
            string shownIn = Run(new[] { err }, new Dictionary<string, string> { [err] = "Press it -> done" }, ("alpha:help", "Press it -> done"), ("gamma:same", "Press it -> done!"));
            t.Check("tags: with the text the debug log held, the one text it is decides", shownIn.Contains("alpha's texts have formatting tags out of place") && !shownIn.Contains("gamma's texts have"), shownIn.Replace("\n", " / "));
            string nobody = Run(new[] { err }, new Dictionary<string, string> { [err] = "Press it -> done" });
            t.Check("tags: an error no mod's text fits is said as such, with the text shown and where to find it", nobody.Contains("1 error(s) about formatting tags in the log this session that no mod could be named for")
                && nobody.Contains("Press it -> done") && nobody.Contains("server-debug.log"), nobody.Replace("\n", " / "));
            string quiet = Run(new string[0], null, ("alpha:help", "Press it -> done"));
            t.Check("tags: a mod's texts that would make the error, with none in the log, are something to know", quiet.Contains("• alpha: 1 of its texts have formatting tags out of place") && !quiet.Contains("⚠"), quiet.Replace("\n", " / "));
            string clean = Run(new string[0], null, ("alpha:help", "all good"));
            t.Check("tags: nothing out of place, and the check-up says so", clean.Contains("No formatting tags out of place"), clean.Replace("\n", " / "));
            // A command's help with a tag left open: the game wraps the help in its own formatting, so "<id>" there
            // makes "</font> ... but <id> should be closed first" (seen in a real game with the doctor's own .doctor help, 1.6.1).
            t.Check("tags: a tag left open is found", TextTags.Unclosed("mod <id>, log [what]").SequenceEqual(new[] { "id" }) && TextTags.Unclosed("a <b>x</b>").Count == 0 && TextTags.Errors("mod <id>, log").Count == 0);
            string help = "A test command: /doctortagtest mod " + "<" + "id" + ">";
            sapi.ChatCommands.Create("doctortagtest").WithDescription(help).RequiresPrivilege(Privilege.controlserver).HandleWith(_ => TextCommandResult.Success());
            {
                var ev = new Evidence { Side = EnumAppSide.Server, Mods = doctor.Snapshot(), Log = LogScan.FromText("", doctor.Snapshot()) };
                ev.Log.TagErrors.Add(("1.1.2026 10:00:00", "Found closing tag <font> at position 5366 but <id> should be closed first. See debug log for full text."));
                var x = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Topic = Checks.TopicClashes, Ev = ev, ListAll = true };
                Checks.TextTagsCheck(x, true, null, TextTags.CommandProblems(sapi));
                string page = x.R.PlainText(sapi.World);
                t.Check("tags: an error from a command's help is traced to that command", page.Contains("the help of the command /doctortagtest: <id> is opened and never closed") && page.Contains("(likely"), page.Replace("\n", " / "));
                t.Check("tags: the doctor's own commands' help has no tag left open", !TextTags.CommandProblems(sapi).Any(b => b.Command == "/doctor"), string.Join(" | ", TextTags.CommandProblems(sapi).Select(b => b.Command)));
            }
            // The chat window (1.7.0): the game draws a tab's lines as one text, so one line with a tag left open or a
            // stray closing tag upsets all of it. The lines here are made up; on the player's game they are the chat's own.
            {
                var lines = new List<(int, IList<string>)> { (0, new List<string> { "Hello there", "<strong>Bob:</strong> fine", "A mod says <font color=\"#f00\">red forever", "x -> y" }), (1, new List<string> { "<i>ok</i>" }) };
                List<Checks.ChatBreak> breaks = Checks.ChatBreaks(lines);
                t.Check("chat: the lines that break the chat are found (a tag left open, a stray >), and the fine ones aren't", breaks.Count == 2 && breaks.Any(b => b.Open.SequenceEqual(new[] { "font" })) && breaks.Any(b => b.Message != null && b.Text == "x -> y"),
                    string.Join(" | ", breaks.Select(b => b.Text)));
                var x = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Client, LanguageCode = "en", Topic = Pages.Overview, Ev = doctor.EvidenceNow(false), ListAll = true };
                Checks.Chat(x, false, breaks);
                string card = x.R.PlainText(sapi.World);
                t.Check("chat: the card says how many lines, shows them, and offers to clear the chat and to copy the lines", card.Contains("2 line(s) in the chat have formatting tags out of place")
                    && card.Contains("red forever") && card.Contains("Clear the chat") && card.Contains("doctor:clear-chat") && card.Contains("Copy the lines"), card.Replace("\n", " / "));
                var none = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Client, LanguageCode = "en", Topic = Pages.Overview, Ev = doctor.EvidenceNow(false), ListAll = true };
                Checks.Chat(none, false, Checks.ChatBreaks(new List<(int, IList<string>)> { (0, new List<string> { "<i>ok</i>", "plain" }) }));
                t.Check("chat: a chat without such lines is said to be fine", none.R.PlainText(sapi.World).Contains("The chat's lines have no formatting tags out of place."));
            }
            // The real texts of the mods on this server.
            List<BrokenText> real = TextTags.LangProblems();
            File.WriteAllText(Path.Combine(folder, "formatting-tags-in-lang.txt"), string.Join("\n", real.Select(b => b.Key + " | " + b.Message + " | " + b.Text.Replace("\n", "\\n"))));
            t.Check("tags: every text of the game and its mods was read", real != null, real.Count + " text(s) with tags out of place, by domain: " + string.Join(", ", real.GroupBy(b => b.Domain).Select(g => g.Key + " " + g.Count())));
        }

        /// <summary>
        /// A mod that closes the game on purpose says so first (1.6.0): the doctor notes it at once, and the next start
        /// says who closed it and why instead of "didn't close properly". Undone afterwards, so this run's own record stays true.
        /// </summary>
        static void AnnouncedClose(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi)
        {
            string file = Path.Combine(doctor.DataFolder, "state-server.json");
            var tree = new TreeAttribute();
            tree.SetString("mod", "vintageautoupdate");
            tree.SetString("reason", "restarting to install 3 mod update(s)");
            sapi.Event.PushEvent(VintageDoctorSystem.ClosingEvent, tree);
            SessionRecord now = DoctorState.Load(file).Sessions.LastOrDefault();
            t.Check("closing: a mod's word that it is closing the game is noted in this session's record at once", tree.GetBool("noted") && now?.ClosedBy == "vintageautoupdate" && now.ClosedWhy == "restarting to install 3 mod update(s)" && !now.CleanExit,
                now == null ? "no record" : now.ClosedBy + " / " + now.ClosedWhy);
            SessionRecord before = doctor.PreviousSession;
            try
            {
                doctor.PreviousSession = new SessionRecord { Time = "2026-11-24 17:00", CleanExit = false, ClosedBy = "vintageautoupdate", ClosedWhy = "restarting to install 3 mod update(s)" };
                Evidence ev = doctor.EvidenceNow(false);
                string crash = doctor.BuildPage(ev, null, "en", Checks.TopicCrash, "").PlainText(sapi.World);
                t.Check("closing: at the next start it is said as on purpose, by whom and why, and not as the game not closing properly",
                    crash.Contains("closed the game last time (2026-11-24 17:00), on purpose: restarting to install 3 mod update(s)") && !crash.Contains("didn't close properly"), First(crash, "closed the game"));
            }
            finally { doctor.PreviousSession = before; }
            // This run isn't closing on purpose.
            doctor.ForgetClosing();
            t.Check("closing: taken back, the record is as it was", DoctorState.Load(file).Sessions.LastOrDefault()?.ClosedBy == null);
        }

        /// <summary>Where the window opens when another mod asks, and which sections of the check-up start folded (1.5.0).</summary>
        static void WindowRules(Run_ t)
        {
            t.Check("window: a mod's key or command with nothing more said opens the check-up, not the mod's page", VintageDoctorSystem.Landing("emc", "") == Pages.Overview && VintageDoctorSystem.Landing("farrelief", " ") == Pages.Overview);
            t.Check("window: asked for something in particular, it opens that", VintageDoctorSystem.Landing("emc", "machines") == "emc" && VintageDoctorSystem.Landing("crash", "") == "crash" && VintageDoctorSystem.Landing("mods", "") == "mods");
            t.Check("window: a mod's section starts folded when nothing in it needs attention, and open when something does; the game's starts open",
                GuiDialogDoctor.FoldedAtFirst("carryon", 0) && !GuiDialogDoctor.FoldedAtFirst("carryon", 2) && !GuiDialogDoctor.FoldedAtFirst(DoctorReport.GameSection, 0) && GuiDialogDoctor.FoldedAtFirst(DoctorReport.RestSection, 0));
            t.Check("window: with the buttons hidden, a line that is only buttons isn't drawn; one with words or a graph is, and so is every line while they are shown",
                !GuiDialogDoctor.LineShown(true, false, 0, 2) && GuiDialogDoctor.LineShown(true, true, 0, 2) && GuiDialogDoctor.LineShown(true, false, 1, 1) && GuiDialogDoctor.LineShown(true, false, 0, 0)
                && GuiDialogDoctor.LineShown(false, false, 0, 2));
            t.Check("window: a section is coloured, and marked in the list of mods, by the worst in it", GuiDialogDoctor.Worst(1, 3) == 2 && GuiDialogDoctor.Worst(0, 3) == 1 && GuiDialogDoctor.Worst(0, 0) == 0
                && GuiDialogDoctor.ListName("Carry On 1.14.3", 1, 0) == "[x] Carry On 1.14.3" && GuiDialogDoctor.ListName("Carry On 1.14.3", 0, 2) == "[!] Carry On 1.14.3" && GuiDialogDoctor.ListName("Carry On 1.14.3", 0, 0) == "Carry On 1.14.3");
        }

        /// <summary>
        /// The page about code patches says which places more than one mod changes, which mods, and what each does
        /// there (1.4.0). With made-up patches here; the example mods' test has a real one.
        /// </summary>
        static void SharedPatches(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi)
        {
            Evidence ev = doctor.EvidenceNow(false);
            DoctorContext New() => new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Topic = Checks.TopicPatches, Ev = ev };
            var hurt = new Checks.PatchedMethod { Name = "EntityPlayer.OnHurt" };
            hurt.Add("alpha", 'b'); hurt.Add("beta", 'a');
            var tick = new Checks.PatchedMethod { Name = "BlockEntityChest.OnTick" };
            tick.Add("alpha", 'r'); tick.Add("beta", 'r'); tick.Add("beta", 'a');
            var three = new Checks.PatchedMethod { Name = "Thing.Done" };
            three.Add("alpha", 'a'); three.Add("beta", 'e'); three.Add("gamma", 'a');
            var alone = new Checks.PatchedMethod { Name = "Alone.Here" };
            alone.Add("gamma", 'a');
            DoctorContext x = New();
            Checks.CodePatches(x, true, new List<Checks.PatchedMethod> { hurt, tick, three, alone });
            string page = x.R.PlainText(sapi.World);
            t.Check("patches: how many mods change the game's code, and in how many places", page.Contains("3 mod(s) change the game's code in 4 place(s)") && page.Contains("alpha (3)") && page.Contains("gamma (2)"), First(page, "mod(s) change"));
            t.Check("patches: a place two mods change is named, with the mods and what each does there",
                page.Contains("alpha and beta change the same 2 place(s) in the game's code") && page.Contains("EntityPlayer.OnHurt: alpha (runs before it), beta (runs after it)")
                && page.Contains("BlockEntityChest.OnTick: alpha (rewrites it), beta (rewrites it, runs after it)"), page.Replace("\n", " / "));
            t.Check("patches: three mods at one place are named too", page.Contains("alpha, beta and gamma change the same 1 place(s) in the game's code")
                && page.Contains("Thing.Done: alpha (runs after it), beta (steps in when it ends or fails), gamma (runs after it)"), First(page, "Thing.Done"));
            t.Check("patches: two mods rewriting the same piece of code is a warning, the rest is to know", x.R.Lines.Any(l => l.Text.StartsWith(DoctorReport.WarnMark, StringComparison.Ordinal) && l.Text.Contains("alpha and beta"))
                && x.R.Lines.Any(l => l.Text.StartsWith(DoctorReport.InfoMark, StringComparison.Ordinal) && l.Text.Contains("alpha, beta and gamma")) && x.R.Warnings == 1);
            t.Check("patches: the page about all of them has no card for one mod alone", !page.Contains(" changes the game's code in "), First(page, "changes the game's code"));
            // On the check-up each mod's section has what that mod does, and of the others only how many (1.12.3).
            string me = DoctorApi.ModId;
            var own = new Checks.PatchedMethod { Name = "Doctor.Alone" };
            own.Add(me, 'b');
            var both = new Checks.PatchedMethod { Name = "Shared.Place" };
            both.Add(me, 'a'); both.Add("beta", 'r');
            var trio = new Checks.PatchedMethod { Name = "Shared.Other" };
            trio.Add(me, 'b'); trio.Add("beta", 'a'); trio.Add("gamma", 'a');
            DoctorContext up = New();
            up.ListAll = true;
            Checks.CodePatches(up, false, new List<Checks.PatchedMethod> { own, both, trio, alone });
            string upText = up.R.PlainText(sapi.World), myName = up.ModName(me);
            int at = up.R.Lines.FindIndex(l => l.Text.Contains(myName + " changes the game's code in"));
            var card = new List<DoctorLine>();
            for (int i = at; at >= 0 && i < up.R.Lines.Count && (i == at || up.R.Lines[i].Indent > 0 || up.R.Lines[i].Style == DoctorLineStyle.Note); i++) card.Add(up.R.Lines[i]);
            string cardText = string.Join(" / ", card.Select(l => l.Text));
            DoctorLine everyone = up.R.Lines.FirstOrDefault(l => l.Text.Contains("mod(s) change the game's code in"));
            t.Check("patches on the check-up: the card with every mod in it is the game's", everyone != null && everyone.About == DoctorReport.GameSection && upText.Contains("3 mod(s) change the game's code in 4 place(s)"),
                everyone == null ? "no such card" : "about '" + everyone.About + "': " + everyone.Text);
            t.Check("patches on the check-up: a mod's own card says what that mod changes, and how many other mods change the same places", at >= 0 && card[0].About == me
                && card[0].Text.Contains(myName + " changes the game's code in 3 place(s); 2 other mod(s) change 2 of the same place(s)")
                && cardText.Contains("Shared.Other: runs before it; 2 other mod(s) change it too") && cardText.Contains("Shared.Place: runs after it; 1 other mod(s) change it too") && cardText.Contains("Doctor.Alone: runs before it")
                && !cardText.Contains("Doctor.Alone: runs before it;"), cardText);
            t.Check("patches on the check-up: that card names no other mod, and a patch nobody can be named for gets no card", at >= 0 && !cardText.Contains("beta") && !cardText.Contains("gamma")
                && !upText.Contains("beta changes the game's code") && !upText.Contains("gamma changes the game's code"), cardText);
            DoctorContext lone = New();
            lone.ListAll = true;
            Checks.CodePatches(lone, false, new List<Checks.PatchedMethod> { own });
            t.Check("patches on the check-up: a mod that is alone at its places says so", lone.R.PlainText(sapi.World).Contains(myName + " changes the game's code in 1 place(s), none of them changed by another mod"), First(lone.R.PlainText(sapi.World), "changes the game's code"));
            DoctorContext none = New();
            none.ListAll = true;
            Checks.CodePatches(none, false, new List<Checks.PatchedMethod> { alone });
            t.Check("patches: when no two mods meet, the check-up says so", none.R.PlainText(sapi.World).Contains("No two mods change the same place in the game's code."), none.R.PlainText(sapi.World).Replace("\n", " / "));
        }

        /// <summary>The two example mods from the repository's example folder, when the test run loaded them: the API as a real mod uses it.</summary>
        static void Examples(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder)
        {
            Evidence ev = doctor.EvidenceNow(false);
            if (!ev.Mods.Has("doctorexample") || !ev.Mods.Has("doctorexamplejson")) { t.Skip("the example mods", "not loaded in this run"); return; }
            DoctorReport exampleHalf = doctor.BuildPage(ev, null, "en", Pages.Overview, "");
            string overview = exampleHalf.PlainText(sapi.World);
            string byMod = doctor.CheckUp(exampleHalf, ev, null, "en").PlainText(sapi.World);
            string own = Under(byMod, "Doctor Example 1");
            t.Check("example: on the check-up the mod has a section of its own: its cards without its name in front, the buttons for its two pages, and one for everything about it",
                own.Split('\n').Any(l => l.Length > 2 && l.Substring(2).StartsWith("3 example pumps are jammed", StringComparison.Ordinal)) && own.Contains("(/doctor example-tanks)") && own.Contains("(/doctor example-pipes)")
                && own.Contains("Everything about Doctor Example (/doctor mod doctorexample)") && !Under(byMod, "The game (").Contains("example-tanks"), First(own, "pumps") + " / " + First(own, "example-tanks"));
            t.Check("example: on the check-up the mod's section says what the mod itself changes in the game's code, and the card with every mod in it is the game's",
                own.Contains("Doctor Example changes the game's code in ") && !own.Contains("mod(s) change the game's code") && Under(byMod, "The game (").Contains("mod(s) change the game's code in"),
                First(own, "the game's code") + " / " + First(Under(byMod, "The game ("), "mod(s) change"));
            t.Check("example: a mod's check, registered without the doctor being a requirement", overview.Contains("3 example pumps are jammed") && overview.Contains("/doctor fix doctorexample:unjam all"));
            t.Check("example: the check can read the log through the doctor", overview.Contains("message(s) from this mod in the log"));
            t.Check("example: a finding over the event bus, and an incident", overview.Contains("2 example tanks are half empty") && overview.Contains("The example mod started"));
            t.Check("example: a known problem and a clash from a JSON file, with no code", overview.Contains("An example pump jammed") && overview.Contains("Doctor Example (JSON) and Doctor Example don't get on")
                && overview.Contains("/doctor fix doctorexamplejson:pump-jammed/fix"));
            string modPage = doctor.BuildPage(ev, null, "en", Checks.TopicMod, "doctorexample").PlainText(sapi.World);
            File.WriteAllText(Path.Combine(folder, "page-mod-doctorexample.txt"), modPage);
            t.Check("example: the mod's own page has its check, its event-bus finding and its log lines", modPage.Contains("example pumps are jammed") && modPage.Contains("example tanks are half empty") && modPage.Contains("pump 3 jammed"));
            string jsonPage = doctor.BuildPage(ev, null, "en", Checks.TopicMod, "doctorexamplejson").PlainText(sapi.World);
            File.WriteAllText(Path.Combine(folder, "page-mod-doctorexamplejson.txt"), jsonPage);
            t.Check("example: a recommended mod that isn't installed shows on the mod's page", jsonPage.Contains("works better with doctorexamplemissing"));
            string topic = doctor.BuildPage(ev, null, "en", "example-pumps", "").PlainText(sapi.World);
            t.Check("example: the mod's own page of the doctor", topic.Contains("My example pumps aren't pumping") && topic.Contains("jammed pumps"));
            t.Check("example: the mod's fix runs", doctor.RunFix("doctorexample:unjam", "all", null, "en", ev) == "Restarted 3 example pumps");
            t.Check("example: after the fix the check passes", doctor.BuildPage(ev, null, "en", Pages.Overview, "").PlainText(sapi.World).Contains("All example pumps are running"));
            t.Check("example: the fix over the event bus runs", doctor.RunFix("bus:doctorexample:fill", "", null, "en", ev) == "Filled 2 example tanks");
            // The fix the JSON file describes: its config file moved aside.
            string config = Path.Combine(Vintagestory.API.Config.GamePaths.ModConfig, "doctorexample.json");
            File.WriteAllText(config, "{ }");
            string reset = doctor.RunFix("doctorexamplejson:pump-jammed/fix", "", null, "en", ev);
            t.Check("example: the fix described in JSON runs", !reset.StartsWith(DoctorReport.WarnMark) && !File.Exists(config), reset);
            string tanks = doctor.BuildPage(ev, null, "en", "example-tanks", "").PlainText(sapi.World);
            t.Check("example: a whole page written by the mod over the event bus", tanks.Contains("== The example tanks ==") && tanks.Contains("This page came at once")
                && tanks.Contains("/doctor fix bus:doctorexample:fill") && tanks.Contains("The same page, slowly (/doctor example-tanks slow)"), tanks.Replace("\n", " / "));
            string copper = doctor.BuildPage(ev, null, "en", Checks.TopicItem, "game:ingot-copper").PlainText(sapi.World);
            File.WriteAllText(Path.Combine(folder, "page-item-with-examples.txt"), copper);
            t.Check("example: the mod's cards on an item's page, over the event bus and from code", copper.Contains("Example pumps are made of this") && copper.Contains("The example tanks (/doctor example-tanks)")
                && copper.Contains("(game:ingot-copper) for its pipes") && copper.Contains("The example pumps (/doctor example-pumps)"), First(copper, "Example pumps") + " / " + First(copper, "for its pipes"));
            string pipes = doctor.BuildPage(ev, null, "en", "example-pipes", "").PlainText(sapi.World);
            t.Check("example: a page in code with its own heading and three buttons on a line", pipes.Contains("== The example pipes ==") && !pipes.Contains("My example pipes leak")
                && pipes.Contains("The pumps (/doctor example-pumps) The tanks (/doctor example-tanks) Restart the pumps (/doctor fix doctorexample:unjam all)"), pipes.Replace("\n", " / "));
            // A real place two mods patch: the example mod's patch on SharedPlace, and one made here.
            try
            {
                new HarmonyLib.Harmony("vintagedoctor.selftest").Patch(typeof(SelfTest).GetMethod(nameof(SharedPlace)), prefix: new HarmonyLib.HarmonyMethod(typeof(SelfTest).GetMethod(nameof(BeforeSharedPlace))));
                string patches = doctor.BuildPage(ev, null, "en", Checks.TopicPatches, "").PlainText(sapi.World);
                File.WriteAllText(Path.Combine(folder, "page-patches-shared.txt"), patches);
                t.Check("example: a place in the code that two real mods patch is named, with both mods and what each does there",
                    patches.Contains("Doctor Example and Vintage Doctor change the same 1 place(s) in the game's code") && patches.Contains("SelfTest.SharedPlace: Doctor Example (runs after it), Vintage Doctor (runs before it)"),
                    First(patches, "SharedPlace") + " / " + First(patches, "change the same"));
                string its = doctor.BuildPage(ev, null, "en", Checks.TopicMod, "doctorexample").PlainText(sapi.World);
                t.Check("example: the mod's own page says which of its places another mod is at", its.Contains("SelfTest.SharedPlace: runs after it; also changed by Vintage Doctor (runs before it)"), First(its, "SharedPlace"));
                string upNow = doctor.CheckUp(doctor.BuildPage(ev, null, "en", Pages.Overview, ""), ev, null, "en").PlainText(sapi.World);
                t.Check("example: on the check-up that card is under both mods, not the game's", Under(upNow, "Doctor Example 1").Contains("change the same 1 place(s)") && Under(upNow, "Vintage Doctor " + doctor.DoctorVersion).Contains("change the same 1 place(s)")
                    && !Under(upNow, "The game (").Contains("change the same 1 place(s)"), First(Under(upNow, "Doctor Example 1"), "change the same") + " / " + First(Under(upNow, "Vintage Doctor " + doctor.DoctorVersion), "change the same"));
            }
            catch (Exception e) { t.Check("example: a place in the code that two real mods patch", false, e.GetType().Name + ": " + e.Message); }
            // The API's own button for the log (API 3): there when the log is on the player's computer.
            var sp = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en", Topic = Pages.Overview, Ev = ev, SameProcess = true };
            Pages.Build(sp);
            int said = sp.R.Lines.FindIndex(l => l.Text.Contains("kind(s) of messages from the example mod this session"));
            t.Check("example: a mod's check asks for a button that opens the log", said >= 0 && said + 1 < sp.R.Lines.Count && sp.R.Lines[said + 1].Text.Contains("{{folder|logs|server-main.log|Open server-main.log}}"),
                said < 0 ? "no such card" : sp.R.Lines[Math.Min(said + 1, sp.R.Lines.Count - 1)].Text);
            string api = doctor.BuildPage(ev, null, "en", Pages.Api, "").PlainText(sapi.World);
            File.WriteAllText(Path.Combine(folder, "page-api-with-examples.txt"), api);
            t.Check("example: the page for mod authors lists what was handed over", api.Contains("doctorexample:pumps") && api.Contains("doctorexamplejson:config/vintagedoctor.json"));
        }

        // ---------------------------------------------------------------- bag slots the player's game doesn't know of (1.14.0)

        static ItemStack BagTestStack(IWorldAccessor world, string code, int size)
        {
            var loc = new AssetLocation(code);
            Item item = world.GetItem(loc);
            if (item != null) return new ItemStack(item, size);
            Block block = world.GetBlock(loc);
            return block == null ? null : new ItemStack(block, size);
        }

        /// <summary>A linen sack holding things, saved the way the game's bags save them (CollectibleBehaviorHeldBag.Store).</summary>
        static ItemStack BagTestSack(IWorldAccessor world, params ItemStack[] inside)
        {
            ItemStack sack = BagTestStack(world, "game:linensack", 1);
            var slots = new TreeAttribute();
            for (int i = 0; i < inside.Length; i++) slots["slot-" + i] = new ItemstackAttribute(inside[i]);
            var backpack = new TreeAttribute();
            backpack["slots"] = slots;
            sack.Attributes["backpack"] = backpack;
            return sack;
        }

        static Type BackpackType() => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Vintagestory.Common.InventoryPlayerBackpacks", false)).FirstOrDefault(x => x != null);

        /// <summary>
        /// The game's own backpack (its (className, playerUID, api) constructor), loaded from the tree the game itself
        /// writes for one with six bag slots, as a save keeps it after Vintage WoW's WowBags is gone: in slot 5 a sack
        /// marked as Vintage WoW's own (vwowBackpack), in slot 6 a plain one, both with things in them.
        /// </summary>
        static InventoryBase SixBagSlots(ICoreServerAPI sapi, string uid, out ITreeAttribute saved)
        {
            Type type = BackpackType() ?? throw new Exception("the game has no Vintagestory.Common.InventoryPlayerBackpacks");
            IWorldAccessor world = sapi.World;
            var writer = (InventoryBase)Activator.CreateInstance(type, GlobalConstants.backpackInvClassName, uid, sapi);
            var six = new ItemSlot[6];
            for (int i = 0; i < 6; i++) six[i] = new ItemSlotBackpack(writer);
            ItemStack wow = BagTestSack(world, BagTestStack(world, "game:flint", 5), BagTestStack(world, "game:stick", 3));
            wow.Attributes.SetBool("vwowBackpack", true);
            six[4].Itemstack = wow;
            six[5].Itemstack = BagTestSack(world, BagTestStack(world, "game:rot", 7), BagTestStack(world, "game:flint", 2));
            type.GetField("bagSlots").SetValue(writer, six);
            saved = new TreeAttribute();
            writer.ToTreeAttributes(saved);
            var inv = (InventoryBase)Activator.CreateInstance(type, GlobalConstants.backpackInvClassName, uid, sapi);
            inv.FromTreeAttributes(saved);
            inv.AfterBlocksLoaded(world);
            return inv;
        }

        static int Items(IEnumerable<ItemStack> stacks) => stacks.Where(s => s != null).Sum(s => s.StackSize);

        /// <summary>
        /// Recipes marked as off where the game doesn't go by the mark (ChecksRecipes.cs): one of the game's own anvil
        /// recipes is marked for a moment, the way a mod's setting would, and put back.
        /// </summary>
        static void SwitchedOffRecipeTests(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi)
        {
            var lists = Checks.StationRecipeLists(sapi);
            int In(string list) => lists.Where(l => l.list == list).Select(l => l.recipes.Count).FirstOrDefault();
            t.Check("recipes: the game's lists of anvil, barrel, clay forming and knapping recipes are found", In("SmithingRecipes") > 0 && In("BarrelRecipes") > 0 && In("ClayFormingRecipes") > 0 && In("KnappingRecipes") > 0,
                string.Join(", ", lists.Select(l => l.list + " " + l.recipes.Count)));
            List<Checks.SwitchedOffRecipe> before = Checks.SwitchedOffRecipes(sapi, out int looked);
            t.Check("recipes: every anvil, barrel, clay forming and knapping recipe's mark can be read", looked >= In("SmithingRecipes") + In("BarrelRecipes") + In("ClayFormingRecipes") + In("KnappingRecipes"),
                looked + " looked at, " + before.Count + " marked as off before the test: " + string.Join(", ", before.Take(5).Select(r => r.List + " " + (r.Name ?? r.Makes))));
            object recipe = lists.Where(l => l.list == "SmithingRecipes").SelectMany(l => l.recipes).FirstOrDefault(r => Checks.RecipeMember(r, "Enabled") as bool? == true);
            string name = (Checks.RecipeMember(recipe, "Name") as AssetLocation)?.ToString();
            bool marked = Checks.SetRecipeMark(recipe, false);
            List<Checks.SwitchedOffRecipe> found = Checks.SwitchedOffRecipes(sapi, out _);
            string page = "";
            try { page = doctor.BuildPage(doctor.EvidenceNow(false), null, "en", Checks.TopicWorld, "").PlainText(sapi.World); }
            finally { Checks.SetRecipeMark(recipe, true); }
            t.Check("recipes: an anvil recipe marked as off after the game loaded it is found, in the anvil's list, by its name", marked && found.Count == before.Count + 1 && found.Any(f => f.List == "SmithingRecipes" && f.Name == name),
                (marked ? "" : "the mark couldn't be set; ") + found.Count + " found against " + before.Count + " before, looking for " + name);
            t.Check("recipes: the world page says it is marked as off but still used, and where", page.Contains("marked as off, but the game still uses them") && page.Contains("On the anvil: "), First(page, "still uses") + " / " + First(page, "On the anvil"));
            t.Check("recipes: put back, it is no longer listed", Checks.SwitchedOffRecipes(sapi, out _).Count == before.Count, null);
        }

        /// <summary>
        /// World settings the game only half keeps to (ChecksSettings.cs): the world is put in each state for a moment,
        /// and an anvil recipe is given a class, then everything is put back as it was.
        /// </summary>
        // ---------------------------------------------------------------- what piles up (1.18.0)

        /// <summary>Stands for a mod's static field that holds on to something of an earlier world.</summary>
        static object heldForTheTest;
        sealed class Holder { public object Inner; }
        static int patchedRuns;
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void PatchedForTheTest() { }
        static void PatchForTheTest() => patchedRuns++;

        static void PileTests(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder)
        {
            // Growth, from made-up samples a minute apart.
            List<(double, int)> Samples(int n, System.Func<int, int> f) => Enumerable.Range(0, n).Select(i => ((double)i, f(i))).ToList();
            var flat = Samples(60, i => 400);
            t.Check("growing: steady growth over an hour is seen", PileWatch.Growing(Samples(60, i => 50 + i * 5), flat, 60));
            t.Check("growing: not in the first half hour", !PileWatch.Growing(Samples(30, i => 50 + i * 5), flat, 60));
            t.Check("growing: what goes up and down isn't a leak", !PileWatch.Growing(Samples(60, i => 100 + i % 10 * 20), flat, 60));
            t.Check("growing: what filled up and stopped isn't a leak", !PileWatch.Growing(Samples(60, i => 50 + Math.Min(i, 20) * 10), flat, 60));
            t.Check("growing: a few aren't worth a word", !PileWatch.Growing(Samples(60, i => i / 2), flat, 60));
            t.Check("growing: more of everything because more land is loaded isn't a leak", !PileWatch.Growing(Samples(60, i => 50 + i * 5), Samples(60, i => 400 + i * 40), 60));

            // The game's lines about lost models, as it writes them; the trace names a class of this mod.
            var lines = LeakLines.Read(new[]
            {
                "28.12.2026 10:00:00 [Debug] MeshRef with vao id 12 with 36 indices is leaking memory, missing call to Dispose. Set env var VAO_DEBUG_DISPOSE to get allocation trace.",
                "28.12.2026 10:00:01 [Debug] Texture with texture id 7 is leaking memory, missing call to Dispose. Set env var TEXTURE_DEBUG_DISPOSE to get allocation trace.",
                "28.12.2026 10:00:02 [Debug] MeshRef with vao id 13 with 36 indices is leaking memory, missing call to Dispose. Allocated at    at System.Environment.get_StackTrace()",
                "   at Vintagestory.Client.NoObf.VAO..ctor()",
                "   at VintageDoctor.NetWatch.Sample() in /src/NetWatch.cs:line 10.",
                "28.12.2026 10:00:03 [Debug] something else",
                "   at VintageDoctor.NetWatch.Sample()",
                "28.12.2026 10:00:04 [Debug] Loaded sound vintagedoctor:sounds/hum.ogg is leaking memory, missing call to Dispose()"
            }, doctor.Snapshot());
            t.Check("lost: models and textures without a trace are counted", lines.Models == 1 && lines.Textures == 1 && lines.Traced == 1, lines.Models + " " + lines.Textures + " " + lines.Traced);
            t.Check("lost: a trace names the mod and its method", lines.Groups.Any(g => g.Kind == "model" && g.Mod == "vintagedoctor" && g.Where == "VintageDoctor.NetWatch.Sample" && g.Count == 1), string.Join("; ", lines.Groups.Select(g => g.Kind + " " + g.Mod + " " + g.Where)));
            t.Check("lost: a sound's own name names the mod", lines.Groups.Any(g => g.Kind == "sound" && g.Mod == "vintagedoctor" && g.Where == "vintagedoctor:sounds/hum.ogg"));

            // An earlier world held through a static field, two steps away.
            object world = new object();
            var here = new[] { ("vintagedoctor", typeof(SelfTest).Assembly) };
            t.Check("old world: nothing holds one that isn't held", OldWorlds.Holders(new[] { world }, here, 5000).Count == 0);
            heldForTheTest = new List<object> { new Holder { Inner = world } };
            var holders = OldWorlds.Holders(new[] { world }, here, 5000);
            t.Check("old world: the static field that leads to it is named", holders.Count == 1 && holders[0].field == "SelfTest.heldForTheTest", string.Join("; ", holders.Select(h => h.field)));
            heldForTheTest = null;
            OldWorlds.Leaving(world);
            t.Check("old world: one still there after a clean-up is noticed", OldWorlds.Alive(0).Count == 1 && OldWorlds.Alive(1000000).Count == 0);
            OldWorlds.Forget();
            GC.KeepAlive(world);

            // A patch put on twice really runs twice, and is found.
            var harmony = new HarmonyLib.Harmony("vintagedoctor.selftest.twice");
            var place = HarmonyLib.AccessTools.Method(typeof(SelfTest), nameof(PatchedForTheTest));
            var patch = new HarmonyLib.HarmonyMethod(HarmonyLib.AccessTools.Method(typeof(SelfTest), nameof(PatchForTheTest)));
            try
            {
                harmony.Patch(place, prefix: patch);
                bool once = !RepeatedPatch.Find(doctor.Snapshot()).Any(r => r.Method == "SelfTest.PatchForTheTest");
                harmony.Patch(place, prefix: patch);
                patchedRuns = 0;
                PatchedForTheTest();
                var twice = RepeatedPatch.Find(doctor.Snapshot()).Where(r => r.Method == "SelfTest.PatchForTheTest").ToList();
                t.Check("patched twice: the second copy stays and both run", patchedRuns == 2, patchedRuns + " runs");
                t.Check("patched twice: found, with the mod and the place, and not when it is there once", once && twice.Count == 1 && twice[0].Times == 2 && twice[0].Mod == "vintagedoctor" && twice[0].Place == "SelfTest.PatchedForTheTest", twice.Count + "");
            }
            finally { harmony.Unpatch(place, HarmonyLib.HarmonyPatchType.All, "vintagedoctor.selftest.twice"); }

            // The cards that only a player's game can fill, from made-up findings.
            var x = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Client, Ev = doctor.EvidenceNow(false) };
            var made = new PileWatch(sapi, doctor.Snapshot) { SoundsPlaying = 240 };
            made.Sounds.Add(new PileWatch.SoundCount { Name = "game:sounds/hum", Count = 230, Stopped = 200 });
            Checks.SoundsPlaying(x, made, false);
            Checks.OldWorldCards(x, 1, holders);
            x.Ev.Leaks = lines;
            Checks.LostModels(x, true);
            x.Ev.Leaks = null;
            string cards = x.R.PlainText(sapi.World);
            File.WriteAllText(Path.Combine(folder, "leak-cards.txt"), cards);
            t.Check("cards: sounds, an old world and lost models are told", cards.Contains("240 sounds are playing at once") && cards.Contains("230×  game:sounds/hum") && cards.Contains("SelfTest.heldForTheTest")
                && cards.Contains("lost 2 model(s)") && cards.Contains("1 model(s) and 1 texture(s) were lost"), cards.Replace("\n", " / "));

            // The real server, looked at twice: nothing here leaves anything behind.
            int wait = PileWatch.GoneForMs;
            try
            {
                PileWatch.GoneForMs = 0;
                doctor.Piles.Look();
                doctor.Piles.Look();
            }
            finally { PileWatch.GoneForMs = wait; }
            t.Check("leaks real: the game's lists could be read", doctor.Piles.Error == null && doctor.Piles.Looks >= 2 && doctor.Piles.History.Values.Any(s => s.Kind == "handlers" && s.Mod == "vintagedoctor") && doctor.Piles.Land.Last().count > 0,
                (doctor.Piles.Error ?? "") + " " + string.Join(", ", doctor.Piles.History.Keys.Take(12)));
            t.Check("leaks real: a look is quick", doctor.Piles.LastLookMs < 50, doctor.Piles.LastLookMs + " ms");
            string page = doctor.BuildPage(doctor.EvidenceNow(false), null, "en", Checks.TopicLeaks, "").PlainText(sapi.World);
            File.WriteAllText(Path.Combine(folder, "page-piles.txt"), page);
            // The sick server has a mod that does; there this part is looked at in its own test.
            if (!doctor.Snapshot().Has("doctorcrashy")) t.Check("leaks real: a healthy server has nothing left behind", doctor.Piles.LeftBehind.All(l => l.Mod == null) && page.Contains("Nothing found that mods leave running"), page.Replace("\n", " / "));
        }

        static void HalfKeptSettingsTests(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi)
        {
            ITreeAttribute config = sapi.World.Config;
            string Said(bool full)
            {
                var c = new DoctorContext { Doctor = doctor, Api = sapi, Side = EnumAppSide.Server, LanguageCode = "en" };
                Checks.HalfKeptSettings(c, full);
                return c.R.PlainText(sapi.World);
            }
            string[] keys = { "allowCoordinateHud", "allowMap", "allowFireSpread" };
            var was = keys.ToDictionary(k => k, k => config.HasAttribute(k) ? (bool?)config.GetBool(k) : null);
            object recipe = Checks.StationRecipeLists(sapi).Where(l => l.list == "SmithingRecipes").SelectMany(l => l.recipes).FirstOrDefault(r => string.IsNullOrEmpty(Checks.RecipeMember(r, "RequiresTrait") as string));
            int classesBefore = Checks.ClassRecipesOutsideGrid(sapi).Count;
            string hidden = "", hiddenCheckup = "", mapOff = "", classes = "", classesCheckup = "", fireOn = "", fireOff = "", fireOffCheckup = "";
            bool classSet = false;
            try
            {
                config.SetBool("allowCoordinateHud", false); config.SetBool("allowMap", true); config.SetBool("allowFireSpread", true);
                hidden = Said(true); hiddenCheckup = Said(false);
                config.SetBool("allowMap", false);
                mapOff = Said(true);
                config.SetBool("allowCoordinateHud", true); config.SetBool("allowMap", true);
                classSet = Checks.SetRecipeMember(recipe, "RequiresTrait", "doctortesttrait");
                classes = Said(true); classesCheckup = Said(false);
                Checks.SetRecipeMember(recipe, "RequiresTrait", null);
                fireOn = Said(true);
                config.SetBool("allowFireSpread", false);
                fireOff = Said(true); fireOffCheckup = Said(false);
            }
            finally
            {
                Checks.SetRecipeMember(recipe, "RequiresTrait", null);
                foreach (var pair in was) { if (pair.Value == null) config.RemoveAttribute(pair.Key); else config.SetBool(pair.Key, pair.Value.Value); }
            }
            const string coords = "Coordinates are hidden, but the map still shows them";
            t.Check("settings: coordinates hidden with the map on is said, on the check-up too, with the command that closes the gap", hidden.Contains(coords) && hiddenCheckup.Contains(coords) && hidden.Contains("/worldconfig allowMap false"), First(hidden, "Coordinates are hidden"));
            t.Check("settings: with the map off as well, or coordinates shown, nothing is said about them", !mapOff.Contains(coords) && !classes.Contains(coords), null);
            t.Check("settings: a recipe for one class at the anvil is said on the world page, with what it makes and the class", classSet && classes.Contains("for one class are made where the server doesn't check the class") && classes.Contains("(needs doctortesttrait)") && !classesCheckup.Contains("doctortesttrait"),
                (classSet ? "" : "the recipe's class couldn't be set; ") + First(classes, "for one class") + " / " + First(classes, "doctortesttrait") + " / " + classesBefore + " such recipe(s) on this server before the test");
            const string fire = "Fire spread is off, but lava still sets things alight";
            t.Check("settings: fire spread off is said as a note, on the check-up too, and not while it is on", fireOff.Contains(fire) && fireOffCheckup.Contains(fire) && !fireOn.Contains("Fire spread is off"), First(fireOffCheckup, "Fire spread is off"));
            t.Check("settings: everything is back as it was", keys.All(k => (config.HasAttribute(k) ? (bool?)config.GetBool(k) : null) == was[k]) && Checks.ClassRecipesOutsideGrid(sapi).Count == classesBefore, null);
        }

        /// <summary>A loaded piece of land is given the damage two writers leave (its list of brightnesses one longer than its store), and the guard has to put it right before the game packs it.</summary>
        static void LightTests(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi)
        {
            string Page() => doctor.BuildPage(doctor.EvidenceNow(false), null, "en", Checks.TopicWorld, "").PlainText(sapi.World);
            string ok = Page();
            t.Check("light: the guard is at work and says that all is well", LightGuard.By(sapi) == "vintagedoctor" && ok.Contains("The light of the loaded land is sound"), LightGuard.By(sapi) + " " + LightGuard.Problem + " " + First(ok, "light of the loaded land"));
            t.Check("light: how many bits a list of brightnesses needs", new[] { (1, 1), (2, 1), (3, 2), (4, 2), (5, 3), (64, 6), (65, 7) }.All(p => LightGuard.BitsFor(p.Item1) == p.Item2));
            const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            int looked = 0;
            string wrong = "no loaded land with light was found";
            foreach (var chunk in sapi.WorldManager.AllLoadedChunks.Values)
            {
                if (chunk == null) continue;
                chunk.Unpack();
                looked++;
                if (LightGuard.Read(chunk) is not { bits: > 0 } was) continue;
                object layer = chunk.Lighting.GetType().GetField("lightLayer", any).GetValue(chunk.Lighting);
                var length = layer.GetType().GetField("paletteCount", any);
                try
                {
                    length.SetValue(layer, was.places + 1);
                    int mended = LightGuard.Look(sapi);
                    var now = LightGuard.Read(chunk);
                    string page = Page();
                    wrong = mended == 1 && now is { } n && n.count == was.places && n.bits == was.bits && page.Contains("Damaged light was found in loaded land 1 time(s), and mended") && page.Contains("Compressing light mismatch: paletteCount " + (was.places + 1)) ? null
                        : $"mended {mended}, the list is {now?.count} for {now?.bits} bits ({was.places} places); {LightGuard.Problem} {LightGuard.Last} / {First(page, "amaged light")}";
                }
                // (never left broken: the server would stop when it packs this land)
                finally { length.SetValue(layer, was.count); LightGuard.ForgetFinds(sapi); }
                break;
            }
            t.Check("light: land damaged by two writers is mended, and the check-up says so", wrong == null, wrong);
            t.Check("light: nothing is left to mend", LightGuard.Look(sapi) == 0 && LightGuard.LastMs < 50 && Page().Contains("The light of the loaded land is sound"), LightGuard.LastMs + " ms " + LightGuard.Last);
            sapi.Logger.Notification("[vintagedoctor] light: the last look at {0} pieces of loaded land took {1:0.00} ms, the longest {2:0.0} ms", sapi.WorldManager.AllLoadedChunks.Count, LightGuard.LastMs, LightGuard.LongestMs);
        }

        /// <summary>No player ever joins a test run: the reading and the judging are tried, not the moving.</summary>
        static void StrandedTests(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi)
        {
            var tree = new TreeAttribute();
            tree.SetInt("v", 1); tree.SetInt("dim", 57); tree.SetString("mod", "gonemod"); tree.SetString("place", "Gone Place"); tree.SetInt("homeDim", 0);
            tree.SetDouble("x", 5000.5); tree.SetDouble("y", 120); tree.SetDouble("z", 6000.5);
            Stranded.Note note = Stranded.Read(tree.ToBytes());
            t.Check("stranded: the way home a dimension mod writes is read", note != null && note.Dimension == 57 && note.Mod == "gonemod" && note.Place == "Gone Place" && note.X == 5000.5);
            t.Check("stranded: what isn't such a note is none", Stranded.Read(null) == null && Stranded.Read(new byte[] { 1, 2, 3 }) == null && Stranded.Read(new TreeAttribute().ToBytes()) == null);
            t.Check("stranded: a player whose dimension's mod is gone is, one whose mod is there isn't", Stranded.Judge(57, note, id => false, false, true) && !Stranded.Judge(57, note, id => true, false, false));
            t.Check("stranded: without a note about it, only where nobody claims the dimension and there is no land", Stranded.Judge(58, note, id => true, false, false)
                && !Stranded.Judge(58, note, id => true, false, true) && !Stranded.Judge(58, null, id => true, true, false) && !Stranded.Judge(0, null, id => false, false, false) && !Stranded.Judge(1, null, id => false, false, false));
            Vec3d home = Stranded.Home(note, 57, 1000000, 256, 1000000);
            t.Check("stranded: the way home is the note's place, and none off the map or for another dimension", home != null && home.X == 5000.5 && home.Y == 120
                && Stranded.Home(note, 57, 4000, 256, 4000) == null && Stranded.Home(note, 58, 1000000, 256, 1000000) == null);
            string nobody = doctor.RunFix(Checks.FixBringHome, "nobody-at-all", null, "en", null);
            t.Check("stranded: the fix says so when the player isn't there", nobody.Contains("nobody-at-all") && nobody.Contains("online"), nobody);
        }

        static void BagSlotTests(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder)
        {
            IWorldAccessor world = sapi.World;
            InventoryBase inv = SixBagSlots(sapi, "doctor-selftest-bags", out ITreeAttribute saved);
            t.Check("bags: the game writes a backpack with six bag slots as six, and reads it back as six", saved.GetInt("qslots") == 6 && inv.CountForNetworkPacket == 4
                && BagSlots.Reach(inv, out _, out ItemSlot[] read, out BagInventory bagsRead, out _) && read.Length == 6 && bagsRead.Count > 0,
                "qslots " + saved.GetInt("qslots") + ", told of " + inv.CountForNetworkPacket + ", " + inv.Count + " slots in all");
            t.Check("bags: the bags' own slots then begin at 6, where the player's game has only 4 bag slots", inv[6] is ItemSlotBagContent && !(inv[4] is ItemSlotBagContent) && inv[6].Itemstack != null,
                inv[6]?.GetType().Name + " at 6, " + inv[4]?.GetType().Name + " at 4");

            BagSlots.Finding f = BagSlots.Read(inv, world);
            t.Check("bags: the check finds the extra bags, names them and what is in them, and Vintage WoW from its mark", f.Affected && f.Slots == 6 && f.Known == 4 && f.Bags.Count == 2
                && f.Bags[0].Slot == 4 && f.Bags[0].Code == "game:linensack" && f.Bags[0].Marks.Any(m => m.StartsWith("vwowBackpack")) && f.Bags[0].Items == 8 && f.Bags[0].Throwaway
                && f.Bags[1].Marks.Count == 0 && f.Bags[1].Items == 9 && !f.Bags[1].Throwaway && f.Mod == "vintagewow",
                f.Error ?? string.Join(" | ", f.Bags.Select(b => b.Slot + " " + b.Code + " [" + string.Join(",", b.Marks) + "] " + b.Items + " " + b.Mod)));

            // The fix, watched: every slot marked as changed while it runs (the game's event and its list of slots to send).
            var marked = new List<int>();
            inv.SlotModified += id => marked.Add(id);
            System.Reflection.FieldInfo dirtyField = typeof(InventoryBase).GetField("dirtySlots", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            var dirty = dirtyField?.GetValue(inv) as ICollection<int>;
            dirty?.Clear();
            List<int> markedWhileTrimming = null, dirtyWhileTrimming = null;
            var given = new List<ItemStack>();
            var dropped = new List<ItemStack>();
            int before = f.Items + f.Bags.Count(b => !b.Throwaway);
            BagSlots.Trimmed r = BagSlots.Trim(inv, world, s =>
            {
                // What the fix did before it gives anything back is all it did to the slots.
                markedWhileTrimming ??= marked.ToList();
                dirtyWhileTrimming ??= dirty?.ToList() ?? new List<int>();
                // A bag goes into the first bag slot, the way the game gives one back; four stacks fit elsewhere, the rest is dropped.
                if (s.Collectible?.GetCollectibleInterface<IHeldBag>() != null && inv[0].Empty) { inv[0].Itemstack = s; inv[0].MarkDirty(); return null; }
                if (given.Count < 2) { given.Add(s); return null; }
                return s;
            }, s => dropped.Add(s));
            t.Check("bags: the fix leaves the 4 bag slots the player's game knows of", r.Error == null && !r.AlreadyTrimmed && r.Before == 6 && r.After == 4
                && BagSlots.Reach(inv, out _, out ItemSlot[] now, out _, out _) && now.Length == 4 && BagSlots.Read(inv, world).Affected == false,
                r.Error ?? r.Before + " -> " + r.After);
            ItemStack backBag = inv[0].Itemstack;
            int back = Items(given) + Items(dropped) + (backBag != null ? backBag.StackSize : 0);
            t.Check("bags: nothing is lost: what was in the extra slots is given back or dropped", r.Taken == before && back == before && r.Given + r.Dropped == before && r.Dropped == Items(dropped) && dropped.Count > 0,
                "before " + before + ", taken " + r.Taken + ", given " + r.Given + ", dropped " + r.Dropped + ", counted back " + back);
            var all = given.Concat(dropped).Concat(backBag != null ? new[] { backBag } : new ItemStack[0]).ToList();
            t.Check("bags: Vintage WoW's sack isn't given back, the plain one is, and empty (what it held came back on its own)", r.SacksLeft == 1 && r.BagsBack == 1
                && !all.Any(s => s.Attributes?.HasAttribute("vwowBackpack") == true) && all.Count(s => s.Collectible?.Code?.Path == "linensack") == 1
                && backBag?.Collectible?.Code?.Path == "linensack" && Items(given.Concat(dropped).Where(s => s.Collectible?.Code?.Path == "flint")) == 7,
                string.Join(", ", all.Select(s => s.StackSize + " " + s.Collectible?.Code)));
            t.Check("bags: no slot from 4 up was marked as changed while the extra slots were there (nor sent to the player's game)", markedWhileTrimming != null && !markedWhileTrimming.Any(id => id >= 4)
                && !dirtyWhileTrimming.Any(id => id >= 4) && marked.Contains(0),
                "while trimming: " + string.Join(",", markedWhileTrimming ?? new List<int>()) + " / dirty " + (dirty == null ? "(the list wasn't found)" : string.Join(",", dirtyWhileTrimming ?? new List<int>())) + "; after: " + string.Join(",", marked));
            t.Check("bags: the bag given back has its slots right after the four bag slots", inv[4] is ItemSlotBagContent, inv[4]?.GetType().Name);
            BagSlots.Trimmed again = BagSlots.Trim(inv, world, s => null, s => { });
            t.Check("bags: a backpack already cut back (by Vintage WoW Gen, say) is left as it is", again.AlreadyTrimmed && again.Taken == 0 && again.Before == 4, again.Before + " slots");
            t.Check("bags: a backpack the game didn't make is said to be out of reach, not passed over", BagSlots.Read(new InventoryGeneric(2, "doctor-selftest-generic", sapi), world).Error != null);

            // On the page and through the button, as a backpack another mod hands over.
            InventoryBase second = SixBagSlots(sapi, "doctor-selftest-bags-2", out _);
            var givenBack = new List<ItemStack>();
            var cache = new Dictionary<string, Tuple<InventoryBase, Action<ItemStack>>> { ["selftester"] = Tuple.Create(second, (Action<ItemStack>)(s => givenBack.Add(s))) };
            object old = sapi.ObjectCache.TryGetValue(BagSlots.CacheKey, out object o) ? o : null;
            sapi.ObjectCache[BagSlots.CacheKey] = cache;
            try
            {
                Evidence ev = doctor.EvidenceNow(false);
                string page = doctor.BuildPage(ev, null, "en", Checks.TopicWorld, "").PlainText(world);
                File.WriteAllText(Path.Combine(folder, "page-world-bags.txt"), page);
                t.Check("bags: the world's page has the card, the bags, the mod they are from and the fix", page.Contains("selftester's backpack has 6 bag slots on the server, but selftester's game only knows of 4")
                    && page.Contains("Bag slot 5: game:linensack (vwowBackpack") && page.Contains("Bag slot 6: game:linensack, 9 item(s)") && page.Contains("Vintage WoW")
                    && page.Contains("/doctor fix " + Checks.FixBagSlots + " cache:selftester"), First(page, "bag slots") + " / " + First(page, "Bag slot 5") + " / " + First(page, "fix-bag"));
                string outcome = doctor.RunFix(Checks.FixBagSlots, "cache:selftester", null, "en", ev);
                t.Check("bags: the button cuts it back and gives everything back", !outcome.StartsWith(DoctorReport.WarnMark) && outcome.Contains("cut back from 6 to 4") && BagSlots.Read(second, world).Slots == 4
                    && Items(givenBack) == 18, outcome + " / " + Items(givenBack) + " back");
                string twice = doctor.RunFix(Checks.FixBagSlots, "cache:selftester", null, "en", ev);
                t.Check("bags: pressed again, it has nothing to do", twice.Contains("nothing to fix") && Items(givenBack) == 18, twice);
                t.Check("bags: nobody online by that name is said so", doctor.RunFix(Checks.FixBagSlots, "nobody-here", null, "en", ev).StartsWith(DoctorReport.WarnMark));
                string after = doctor.BuildPage(doctor.EvidenceNow(false), null, "en", Checks.TopicWorld, "").PlainText(world);
                t.Check("bags: after the fix the card is gone", !after.Contains("selftester's backpack"), First(after, "selftester"));
            }
            finally
            {
                if (old != null) sapi.ObjectCache[BagSlots.CacheKey] = old; else sapi.ObjectCache.Remove(BagSlots.CacheKey);
            }

            // The player's game's side: the crash line itself, from its log or its crash reports.
            const string line = "Client received server InventoryUpdate for backpack-0aBcD, slot 6 but max is 3. For backpack at ";
            t.Check("bags: the player's game's crash on such a slot is a known problem, and is told apart from other inventories",
                doctor.Known.Match(new LogIssue { Level = "Fatal", Message = "System.Exception: " + line }, EnumAppSide.Client)?.Id == DoctorApi.ModId + ":bag-slots-crash"
                && Checks.IsBagSlotCrash(line) && !Checks.IsBagSlotCrash("Client received server InventoryUpdate for chest-1/2/3, slot 30 but max is 15."));
        }

        static void RealFixes(Run_ t, VintageDoctorSystem doctor, ICoreServerAPI sapi)
        {
            // A broken config file in the real ModConfig folder: found, then moved aside by the fix.
            string name = "doctor-selftest-broken.json";
            string path = Path.Combine(Vintagestory.API.Config.GamePaths.ModConfig, name);
            File.WriteAllText(path, "{ \"half\": ");
            Evidence ev = doctor.EvidenceNow(true);
            string configs = doctor.BuildPage(ev, null, "en", Checks.TopicFiles, "").PlainText(sapi.World);
            t.Check("real fix: a broken config file is found", configs.Contains(name) && configs.Contains("/doctor fix doctor:reset-config " + name), null);
            string outcome = doctor.RunFix("doctor:reset-config", name, null, "en", ev);
            t.Check("real fix: it is moved aside", !outcome.StartsWith(DoctorReport.WarnMark) && !File.Exists(path) && Directory.Exists(Path.Combine(doctor.DataFolder, "backups")), outcome);
            t.Check("real fix: a path outside ModConfig is refused", doctor.RunFix("doctor:reset-config", "../serverconfig.json", null, "en", ev).StartsWith(DoctorReport.WarnMark));
            t.Check("real fix: the doctor's own config is refused", doctor.RunFix("doctor:reset-config", VintageDoctorSystem.ConfigFile, null, "en", ev).StartsWith(DoctorReport.WarnMark));
            string items = doctor.RunFix("doctor:remove-items", "", null, "en", ev);
            t.Check("real fix: removing dropped items runs", !items.StartsWith(DoctorReport.WarnMark), items);
            t.Check("real fix: a loaded mod's file can't be moved by a made-up argument", doctor.RunFix("doctor:move-file", "9/whatever.zip", null, "en", ev).StartsWith(DoctorReport.WarnMark));
            UndoTests(t, doctor, sapi, name, path, ev);
            // Switching a mod off on a dedicated server goes through the server's own config.
            ModEntry victim = ev.Mods.UserMods.FirstOrDefault(m => m.Id == "doctorexamplejson") ?? ev.Mods.UserMods.FirstOrDefault(m => m.Id != DoctorApi.ModId && !m.Id.StartsWith("doctorexample"));
            if (victim != null && sapi.Server.IsDedicated)
            {
                string off = doctor.RunFix("doctor:disable-mod", victim.Id, null, "en", ev);
                t.Check("real fix: switching a mod off on a dedicated server", !off.StartsWith(DoctorReport.WarnMark), off);
                Undo.Change last = Undo.List(doctor).LastOrDefault();
                string undone = doctor.RunFix(Checks.FixUndo, last?.Nr.ToString(), null, "en", ev);
                t.Check("undo: the mod is switched on again, in the server's own list on the disk too", last?.Kind == "mod" && ModSwitches.Read(sapi)?.Contains(victim.Key) == false && !undone.StartsWith(DoctorReport.WarnMark)
                    && !File.ReadAllText(Path.Combine(Vintagestory.API.Config.GamePaths.Config, "serverconfig.json")).Contains("\"" + victim.Key + "\""), undone);
            }
            else t.Skip("real fix: switching a mod off", "no other mod loaded, or not a dedicated server");
            t.Check("real fix: the doctor won't switch itself off", doctor.RunFix("doctor:disable-mod", DoctorApi.ModId, null, "en", ev).StartsWith(DoctorReport.WarnMark));
            doctor.ForgetEvidence();
        }
    }
}
