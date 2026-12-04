using System;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

// A mod that is broken on purpose, for the doctor's "sick server" test: it writes the same error three times, slows
// the making of new land down, and then fails to start the way a mod built for another game version does.
namespace DoctorCrashy
{
    public class DoctorCrashySystem : ModSystem
    {
        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            for (int i = 0; i < 3; i++) api.Logger.Error("[doctorcrashy] a made-up error from the broken test mod");
            // Trouble said in an ordinary line, the way many mods do, and an ordinary line that only sounds like it: for the log deep scan.
            api.Logger.Notification("[doctorcrashy] Could not read its settings, carrying on with what it had");
            api.Logger.Notification("[doctorcrashy] Looked through 12 gadgets, 0 errors");
            // A step in making new land that takes far too long, for the doctor's measured run to find whose it is.
            api.Event.ChunkColumnGeneration(SlowLand, EnumWorldGenPass.Vegetation, "standard");
            // Two texts of the doctorsick mod with formatting tags out of place, read by the game's own parser the
            // way the chat, a tooltip or the handbook would: the game writes its errors about them to the log. The
            // same texts are in doctorsick's lang file, which is how the doctor is to find whose they are.
            Vintagestory.API.Common.VtmlParser.Tokenize(api.Logger, "Pull the lever -> the gate opens");   // font-ok: the broken text the test is about
            Vintagestory.API.Common.VtmlParser.Tokenize(api.Logger, "<strong>Hot!</font> Don't touch");
            throw new MissingMethodException("Method not found: 'Void Vintagestory.API.Common.DoesNotExist.Gone()'.");
        }

        static void SlowLand(IChunkColumnGenerateRequest request)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 60) System.Threading.Thread.SpinWait(500);
        }
    }
}
