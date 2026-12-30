using System;
using System.Runtime.CompilerServices;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

// A mod that is broken on purpose, for the doctor's "sick server" test: it writes the same error three times, throws once
// in a tick of its own, slows the making of new land down, and then fails to start the way a mod built for another game version does.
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
            // An error in one of the mod's own ticks, caught by the mod and written down, the way a mod that guards
            // its ticks does (Vintage Doors' StabilityTick asked a player for a behaviour while they were still
            // joining, 2026-12-05): once, a moment after the world starts, long after the mod "started".
            bool tied = false;
            api.Event.RegisterGameTickListener(_ => { if (tied) return; tied = true; Guard(Tie); }, 100);
            // A recipe of the doctorsick mod marked as off once the world runs, the way a mod's setting for turning
            // recipes off often does it: the anvil doesn't go by that mark and goes on offering it.
            bool marked = false;
            api.Event.RegisterGameTickListener(_ => { if (marked) return; marked = true; Guard(() => SwitchOff(api)); }, 100);
            // A tick that holds the whole server up for four seconds, once, a few seconds after the world is there.
            long first = 0;
            api.Event.RegisterGameTickListener(_ => { if (first == 0) first = Environment.TickCount64; if (first > 0 && Environment.TickCount64 - first > 4000) { first = -1; Dawdle(); } }, 100);
            // A block's object that isn't in the world and still hears of events, the way one is left when a
            // mod forgets to call the game's own clean-up; and far too much kept with one piece of land.
            var lost = new LostBox { Pos = new BlockPos(5, 5, 5, 0) };
            api.Event.DidBreakBlock += lost.Broken;
            bool kept = false;
            api.Event.RegisterGameTickListener(_ =>
            {
                if (kept) return;
                foreach (IServerChunk land in api.WorldManager.AllLoadedChunks.Values) { land.SetModdata("doctorcrashy-history", new byte[200000]); kept = true; break; }
            }, 100);
            // A step in making new land that takes far too long, for the doctor's measured run to find whose it is.
            api.Event.ChunkColumnGeneration(SlowLand, EnumWorldGenPass.Vegetation, "standard");
            // Two texts of the doctorsick mod with formatting tags out of place, read by the game's own parser the
            // way the chat, a tooltip or the handbook would: the game writes its errors about them to the log. The
            // same texts are in doctorsick's lang file, which is how the doctor is to find whose they are.
            Vintagestory.API.Common.VtmlParser.Tokenize(api.Logger, "Pull the lever -> the gate opens");   // font-ok: the broken text the test is about
            Vintagestory.API.Common.VtmlParser.Tokenize(api.Logger, "<strong>Hot!</font> Don't touch");
            throw new MissingMethodException("Method not found: 'Void Vintagestory.API.Common.DoesNotExist.Gone()'.");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Dawdle() => System.Threading.Thread.Sleep(4000);

        class LostBox : BlockEntity
        {
            public void Broken(IServerPlayer byPlayer, int oldBlockId, BlockSelection at) { }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        void Guard(Action tick)
        {
            try { tick(); }
            catch (Exception e) { Mod.Logger.Error(e.ToString()); }
        }

        /// <summary>Asks a creature the game hasn't set up for one of its behaviours: the game's own code throws.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Tie()
        {
            Entity entity = null;
            try { entity = new EntityItem(); } catch { }
            try { entity.GetBehavior<EntityBehavior>(); }
            catch (NullReferenceException) { throw; }
            catch { }
            // (Should a game version answer instead of throwing, the error is the same kind from here.)
            throw new NullReferenceException("Object reference not set to an instance of an object.");
        }

        /// <summary>Marks doctorsick's anvil recipe as off, and says in the log whether it found it.</summary>
        static void SwitchOff(ICoreServerAPI api)
        {
            int off = 0;
            object recipes = api.ModLoader.GetModSystem("Vintagestory.GameContent.RecipeRegistrySystem");
            object list = recipes?.GetType().GetField("SmithingRecipes")?.GetValue(recipes);
            if (list is System.Collections.IEnumerable many)
                foreach (object recipe in many)
                    if (recipe is IRecipeBase known && known.Name?.Domain == "doctorsick" && known.Enabled) { known.Enabled = false; off++; }
            api.Logger.Notification("[doctorcrashy] marked " + off + " anvil recipe(s) of doctorsick as off");
        }

        static void SlowLand(IChunkColumnGenerateRequest request)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 60) System.Threading.Thread.SpinWait(500);
        }
    }
}
