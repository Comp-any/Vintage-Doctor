using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TestHarness;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>
    /// Every test the harness runs. T.. are run one after the other in the order of their names, all in one tick, on the healthy server; Sick.. on the sick one. What takes time (the measured
    /// runs) is a live test. Just some: try.py only="Sounds|Piles".
    /// </summary>
    static partial class SelfTest
    {
        /// <summary>What a test writes its checks with.</summary>
        sealed class Run_
        {
            readonly Ctx c;
            public Run_(Ctx c) { this.c = c; }
            public void Check(string name, bool ok, string detail = null) => c.Results.Add((ok, name, detail ?? ""));
            public void Skip(string name, string why) => c.Note("skipped: " + name + " (" + why + ")");
            public void Guard(string name, Action body)
            {
                try { body(); }
                catch (Exception e) { Check(name, false, "threw " + Said.Describe(e)); }
            }
        }

        static VintageDoctorSystem Doctor => DoctorTests.Doctor;
        static string Folder => DoctorTests.Folder;

        static void Healthy(Ctx c, Action<Run_> test) { if (!DoctorTests.Sick) test(new Run_(c)); }
        static void OnSick(Ctx c, Action<Run_> test) { if (DoctorTests.Sick) test(new Run_(c)); }

        /// <summary>Small things.</summary>
        [QuickTest] static void T01_SmallThings(Ctx c) => Healthy(c, t => SmallThings(t));
        /// <summary>The log reader.</summary>
        [QuickTest] static void T02_LogReader(Ctx c) => Healthy(c, t => LogReader(t, Doctor));
        /// <summary>Errors while the game runs.</summary>
        [QuickTest] static void T03_LiveErrors(Ctx c) => Healthy(c, t => LiveErrors(t, Doctor, Folder));
        /// <summary>The crash reader.</summary>
        [QuickTest] static void T04_CrashReader(Ctx c) => Healthy(c, t => CrashReader(t));
        /// <summary>The Mods folder.</summary>
        [QuickTest] static void T05_ModsFolder(Ctx c) => Healthy(c, t => ModsFolder(t, Folder));
        /// <summary>A Mods folder with two names.</summary>
        [QuickTest] static void T06_LinkedFolders(Ctx c) => Healthy(c, t => LinkedFolders(t, Folder));
        /// <summary>Config files.</summary>
        [QuickTest] static void T07_ConfigFiles(Ctx c) => Healthy(c, t => ConfigFiles(t, Folder));
        /// <summary>Known problems from JSON.</summary>
        [QuickTest] static void T08_KnownJson(Ctx c) => Healthy(c, t => KnownJson(t));
        /// <summary>The API.</summary>
        [QuickTest] static void T09_Api(Ctx c) => Healthy(c, t => Api(t, Doctor, c.Sapi));
        /// <summary>Mods as guests.</summary>
        [QuickTest] static void T10_Guests(Ctx c) => Healthy(c, t => Guests(t, Doctor, c.Sapi));
        /// <summary>The pages.</summary>
        [QuickTest] static void T11_PagesOnRealServer(Ctx c) => Healthy(c, t => PagesOnRealServer(t, Doctor, c.Sapi, Folder));
        /// <summary>Opening logs.</summary>
        [QuickTest] static void T12_OpeningLogs(Ctx c) => Healthy(c, t => OpeningLogs(t, Doctor, c.Sapi, Folder));
        /// <summary>Code patches.</summary>
        [QuickTest] static void T13_SharedPatches(Ctx c) => Healthy(c, t => SharedPatches(t, Doctor, c.Sapi));
        /// <summary>Formatting tags.</summary>
        [QuickTest] static void T14_FormattingTags(Ctx c) => Healthy(c, t => FormattingTags(t, Doctor, c.Sapi, Folder));
        /// <summary>Where the window opens, and folded sections.</summary>
        [QuickTest] static void T15_WindowRules(Ctx c) => Healthy(c, t => WindowRules(t));
        /// <summary>A mod closing the game on purpose.</summary>
        [QuickTest] static void T16_AnnouncedClose(Ctx c) => Healthy(c, t => AnnouncedClose(t, Doctor, c.Sapi));
        /// <summary>The example mods.</summary>
        [QuickTest] static void T17_Examples(Ctx c) => Healthy(c, t => Examples(t, Doctor, c.Sapi, Folder));
        /// <summary>New land and dimensions.</summary>
        [QuickTest] static void T18_WorldGenAndDimensions(Ctx c) => Healthy(c, t => WorldGenAndDimensions(t, Doctor, c.Sapi, Folder));
        /// <summary>The log deep scan.</summary>
        [QuickTest] static void T19_DeepScan(Ctx c) => Healthy(c, t => DeepScanTests(t, Doctor, c.Sapi, Folder));
        /// <summary>Sounds.</summary>
        [QuickTest] static void T20_Sound(Ctx c) => Healthy(c, t => SoundTests(t, Doctor, c.Sapi, Folder));
        /// <summary>Bag slots the player's game doesn't know of.</summary>
        [QuickTest] static void T21_BagSlot(Ctx c) => Healthy(c, t => BagSlotTests(t, Doctor, c.Sapi, Folder));
        /// <summary>Dimensions looked after.</summary>
        [QuickTest] static void T22_DimensionCare(Ctx c) => Healthy(c, t => DimensionCareTests(t, Doctor, c.Sapi, Folder));
        /// <summary>The first sentence, copies of the world and places.</summary>
        [QuickTest] static void T23_FirstThings(Ctx c) => Healthy(c, t => FirstThingsTests(t, Doctor, c.Sapi, Folder));
        /// <summary>Players stranded in a dimension.</summary>
        [QuickTest] static void T24_Stranded(Ctx c) => Healthy(c, t => StrandedTests(t, Doctor, c.Sapi));
        /// <summary>Damaged light.</summary>
        [QuickTest] static void T25_Light(Ctx c) => Healthy(c, t => LightTests(t, Doctor, c.Sapi));
        /// <summary>Recipes marked as off that the game still uses.</summary>
        [QuickTest] static void T26_SwitchedOffRecipe(Ctx c) => Healthy(c, t => SwitchedOffRecipeTests(t, Doctor, c.Sapi));
        /// <summary>World settings the game only half keeps to.</summary>
        [QuickTest] static void T27_HalfKeptSettings(Ctx c) => Healthy(c, t => HalfKeptSettingsTests(t, Doctor, c.Sapi));
        /// <summary>What piles up.</summary>
        [QuickTest] static void T28_Pile(Ctx c) => Healthy(c, t => PileTests(t, Doctor, c.Sapi, Folder));
        /// <summary>What mods leave behind and keep.</summary>
        [QuickTest] static void T29_Leak(Ctx c) => Healthy(c, t => LeakTests(t, Doctor, c.Sapi, Folder));
        /// <summary>The search for a bad mod, freezes, the next version, a mod taken out.</summary>
        [QuickTest] static void T30_Change(Ctx c) => Healthy(c, t => ChangeTests(t, Doctor, c.Sapi, Folder));
        /// <summary>What took long when the world was loaded.</summary>
        [QuickTest] static void T30_Load(Ctx c) => Healthy(c, t => LoadTests(t, Doctor, c.Sapi, Folder));
        /// <summary>Fixes on the real server.</summary>
        [QuickTest] static void T31_RealFixes(Ctx c) => Healthy(c, t => RealFixes(t, Doctor, c.Sapi));

        /// <summary>What the game itself wrote and left on the disk of a server full of broken mods, and the doctor's fixes used on it for real.</summary>
        [QuickTest] static void Sick_Server(Ctx c) => OnSick(c, t => SickServer(t, Doctor, c.Sapi, Folder));

        /// <summary>The measured runs on the healthy server, each of a few seconds, and what the example mod delivers later.</summary>
        [LiveTest("measured: ticks, network, places and new land on the healthy server", Seconds = 1)]
        static void Measured(Ctx c, BlockPos at)
        {
            if (DoctorTests.Sick) return;
            var t = new Run_(c);
            (VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder) = (Doctor, c.Sapi, Folder);
            bool over = false;
            c.WaitFor.Add(() => over);
            c.Later.Add(("measured: all of it came to its end", () => over ? null : "it stopped on the way"));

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
                over = true;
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
                    t.Guard("what mods leave behind, sampled", () => LeakSamplesHealthy(t, doctor));
                    whatCameLater();
                    landThenFinish();
                }, 8000);
            }
            else sapi.Event.RegisterCallback(_ => { whatCameLater(); landThenFinish(); }, 4000);
        }

        /// <summary>One of the broken mods has a step in it that makes land far too slowly. After that: land left over in the save, the busy place, copies of the world, blocks left behind.</summary>
        [LiveTest("sick: measured land, leftover land, copies and blocks left behind", Seconds = 1)]
        static void SickMeasured(Ctx c, BlockPos at)
        {
            if (!DoctorTests.Sick) return;
            var t = new Run_(c);
            (VintageDoctorSystem doctor, ICoreServerAPI sapi, string folder) = (Doctor, c.Sapi, Folder);
            bool over = false;
            c.WaitFor.Add(() => over);
            c.Later.Add(("sick: all of it came to its end", () => over ? null : "it stopped on the way"));
            bool timing = doctor.Land.Start(sapi, doctor.Snapshot());
            t.Check("sick land: the measured run starts, with timers around the steps", timing && doctor.Land.Running && doctor.Land.TimersInPlace >= 8, (doctor.Land.Error ?? "") + " " + doctor.Land.TimersInPlace + " timers");
            if (!timing) { over = true; return; }
            WhenLandIsMeasured(doctor, sapi, () =>
            {
                t.Guard("land on the sick server", () => MeasuredLand(t, doctor, sapi, folder, true));
                SickDimensionCare(t, doctor, sapi, folder, () => SickFirstThings(t, doctor, sapi, folder, () => over = true));
            });
        }
    }
}
