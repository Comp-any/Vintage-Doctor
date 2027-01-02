// The page about what took long when a world was loaded, with one real start's figures, for Base's tools/windows/window.sh (docs/windows.md there). Not part of the mod.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Common;
using VintageDoctor;
using WindowPreview;

static class LoadWindows
{
    static List<LoadRecord.Step> Steps(params (string, double)[] s) => s.Select(a => new LoadRecord.Step { Key = a.Item1, Seconds = a.Item2 }).ToList();

    static LoadRecord Real() => new LoadRecord
    {
        When = "2027-01-01 23:30", Game = "1.22.8", Mods = 29, Single = true, Seconds = 67,
        Steps = Steps(("server", 22.3), ("files", 4.6), ("models", 9.6), ("textures", 2.4), ("draw", 7.2), ("wait", 10.7), ("ready", 3.6), ("last", 6.2)),
        ServerSteps = Steps(("s-files", 3.0), ("s-read", 9.0), ("s-recipes", 3.5), ("s-start", 5.6), ("s-open", 35.1)),
        // (made up: a start hasn't been measured by mod on a real computer yet)
        Owns = new (string, bool, double, string, double)[] { ("Example Mod A", true, 21.4, "FirstModSystem.OnRunGame", 20.9), ("Example Mod B", false, 3.4, "SecondHandbook.OnLevelFinalize", 3.4), ("Example Mod B", true, 1.2, "SecondModSystem, AssetsFinalize", 0.9), ("Example Mod C", false, 0.3, "ThirdModSystem, Start", 0.2) }
            .Select(o => new LoadRecord.Own { Mod = o.Item1, Server = o.Item2, Seconds = o.Item3, Part = o.Item4, PartSeconds = o.Item5 }).ToList(),
        Contents = new[] { ("game", 15.2), ("Example Mod A", 8.1), ("Example Mod D", 3.7), ("Example Mod B", 0.9), ("Example Mod C", 0.2) }.Select(c => new LoadRecord.Content { Mod = c.Item1, Seconds = c.Item2 }).ToList(),
    };

    static void Open(Preview p, LoadRecord r, List<LoadRecord> all, bool fresh, bool measuring, float down = 0)
    {
        var report = new DoctorReport { Title = "Vintage Doctor", Key = "load|" };
        Checks.LoadCards(new DoctorContext { Api = p.Api, R = report }, r, all, fresh, measuring, null);
        var window = p.Show(new GuiDialogDoctor(p.Api, report.ToPacket(1), "1.26.0", (_, _, _) => { }));
        if (down > 0) typeof(GuiDialogDoctor).GetMethod("OnScroll", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(window, new object[] { down });
    }

    static LoadRecord Before(string when, double s, int mods) => new LoadRecord { When = when, Seconds = s, Mods = mods };

    [Window("load")] static void Page(Preview p) => Scrolled(p, 0);
    [Window("load-2")] static void Page2(Preview p) => Scrolled(p, 400);
    [Window("load-3")] static void Page3(Preview p) => Scrolled(p, 800);
    static void Scrolled(Preview p, float down) { LoadRecord r = Real(); Open(p, r, new List<LoadRecord> { Before("2026-12-30 19:02", 58.1, 28), Before("2026-12-31 20:44", 61.0, 28), r }, true, false, down); }
    [Window("load-none")] static void None(Preview p) => Open(p, null, new List<LoadRecord>(), false, false);
}
