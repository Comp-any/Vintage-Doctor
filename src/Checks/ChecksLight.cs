using System.Collections.Generic;
using System.Linq;

namespace VintageDoctor
{
    /// <summary>
    /// Loaded land whose light two threads wrote at the same moment (1.24.0). Left alone, the server stops when that land is packed or saved ("Compressing light mismatch") and the save
    /// is lost. <see cref="LightGuard"/> looks for it every five seconds and before each save, and mends it; here it is said that it happened. One guard works for the whole server:
    /// a dimension mod may have its own, and what that one finds is said here too.
    /// </summary>
    public static partial class Checks
    {
        const int LightFindsShown = 5;

        public static void LightCheck(DoctorContext x, bool full)
        {
            IReadOnlyList<string> finds = LightGuard.Finds(x.Api);
            if (finds.Count == 0)
            {
                // (only on its page: the check-up doesn't grow for a healthy game)
                if (!full) return;
                if (LightGuard.By(x.Api) == null) x.Info(x.T("light-off"));
                else if (LightGuard.Problem != null && LightGuard.By(x.Api) == "vintagedoctor") x.Info(x.T("light-unreadable", LightGuard.Problem));
                else x.Ok(x.T("light-ok"));
                return;
            }
            bool left = finds.Any(f => f.Contains(LightGuard.CantMend));
            if (left) x.Problem(x.T("light-left")); else x.Warn(x.T("light-mended", finds.Count));
            foreach (string f in finds.Skip(finds.Count - System.Math.Min(finds.Count, LightFindsShown))) x.Detail(f);
            x.Explain(x.T("light-why"));
            x.Advice(left ? x.T("light-left-advice") : x.T("light-advice"));
        }
    }
}
