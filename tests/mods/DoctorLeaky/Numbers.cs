using System;
using System.Diagnostics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace DoctorLeaky
{
    /// <summary>
    /// Says it keeps dimensions under numbers it shouldn't: one a world has no room for (1500: it is only said, nothing is ever made or loaded there), one the
    /// game may want for itself, and one far up. In the last something is busy, for the measured run to find.
    /// </summary>
    public class DoctorNumbersSystem : ModSystem
    {
        public int[] DimensionsInUse => new[] { 1500, 4, 700 };
        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;
        public override void StartServerSide(ICoreServerAPI api) =>
            api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () => api.Event.RegisterGameTickListener(Busy, new BlockPos(1000, 100, 1000, 700), 20));

        static void Busy(IWorldAccessor world, BlockPos pos, float dt)
        {
            long until = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 200;
            while (Stopwatch.GetTimestamp() < until) { }
        }
    }
}
