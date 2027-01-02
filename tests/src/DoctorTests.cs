using System.IO;
using System.Linq;
using TestHarness;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>
    /// Tells the harness whose tests these are, and keeps what they said: every check with its details and every page as text go to ModData/vintagedoctor/selftest
    /// (selftest.txt for the checks), which a build puts on its results branch. The harness's own log has the details of those that failed only.
    /// </summary>
    public sealed class DoctorTests : TestMod
    {
        public override string Of => "vintagedoctor";

        internal static VintageDoctorSystem Doctor;
        internal static string Folder;
        /// <summary>The test run's second server is full of broken things on purpose (tools/ci_sick_server.py): there, only those are looked at.</summary>
        internal static bool Sick;

        static bool SickServer => File.Exists(Path.Combine(GamePaths.ModConfig, VintageDoctorSystem.SickMarker));

        /// <summary>
        /// The doctor clears no left-over land while a loaded mod can make land in dimensions and claims none, and the tests can (they ask the game for some). So they say a number of their own
        /// on the server where land is cleared. Nothing is ever there.
        /// </summary>
        public int[] DimensionsInUse => SickServer ? new[] { 990 } : new int[0];

        ICoreServerAPI sapi;
        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            // (a slow start, for the page about what took long: one part while mods start, one when the server opens)
            System.Threading.Thread.Sleep(150);
            api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () => System.Threading.Thread.Sleep(150));
        }


        public override Ctx NewContext()
        {
            Doctor = sapi.ModLoader.GetModSystem<VintageDoctorSystem>();
            Folder = Path.Combine(Doctor.DataFolder, "selftest");
            Sick = SickServer;
            if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
            Directory.CreateDirectory(Folder);
            return new Ctx();
        }

        public override void After(Ctx c)
        {
            int failed = c.Results.Count(r => !r.ok);
            File.WriteAllText(Path.Combine(Folder, "selftest.txt"), string.Join("\n", c.Results.Select(r => (r.ok ? "PASS " : "FAIL ") + r.name + (string.IsNullOrEmpty(r.detail) ? "" : " (" + r.detail + ")")))
                + "\nSelf-test: " + (c.Results.Count - failed) + " passed, " + failed + " failed\n");
            // The console command, as an admin would type it (its text lands in the server's console and log, where smoke.sh looks at it).
            c.Sapi.InjectConsole("/doctor");
            c.Sapi.InjectConsole("/doctor mods");
        }
    }
}
