// The page about what mods are able to do, in made-up states, for Base's tools/windows/window.sh (docs/windows.md there). Not part of the mod.
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Config;
using VintageDoctor;
using WindowPreview;

static class SafetyWindows
{
    static string T(string key, params object[] args) => Lang.Get("vintagedoctor:" + key, args);

    static void Warn(DoctorReport r, string mod, string id, params string[] seen)
    {
        r.Add(DoctorReport.WarnMark + " " + mod + " " + T("can-" + id), DoctorLineStyle.Check);
        foreach (string s in seen) r.Add(s, DoctorLineStyle.Note, 1);
        r.Add(T("why-" + id), DoctorLineStyle.Note, 1);
        r.Add(DoctorReport.AdviceMark + " " + T("cando-advice"), DoctorLineStyle.Text, 1);
    }

    static void Can(DoctorReport r, string mod, params (string id, string seen)[] what)
    {
        r.Add(DoctorReport.InfoMark + " " + T(what.Length == 0 ? "cando-none" : "cando-title", mod), DoctorLineStyle.Check);
        foreach (var (id, seen) in what) r.Add(T("can-" + id) + ": " + seen, DoctorLineStyle.Note, 1);
    }

    static DoctorReport Page() { var r = new DoctorReport { Title = T("sec-safety"), Key = "safety|" }; r.Section(T("sec-safety")); return r; }

    static GuiDialogDoctor Open(Preview p, DoctorReport r, params int[] cards)
    {
        var window = p.Show(new GuiDialogDoctor(p.Api, r.ToPacket(1), "1.23.0", (_, _, _) => { }));
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var open = (HashSet<int>)typeof(GuiDialogDoctor).GetField("expanded", hidden).GetValue(window);
        foreach (int i in cards) open.Add(i);
        typeof(GuiDialogDoctor).GetMethods(hidden).First(m => m.Name == "Compose" && m.GetParameters().All(a => a.IsOptional)).Invoke(window, typeof(GuiDialogDoctor).GetMethods(hidden).First(m => m.Name == "Compose" && m.GetParameters().All(a => a.IsOptional)).GetParameters().Select(a => a.DefaultValue).ToArray());
        return window;
    }

    static DoctorReport Bad()
    {
        DoctorReport r = Page();
        Warn(r, "Waypoint Together", "remotecommands", "WaypointTogether.ClientNetwork.HandlePacket");
        Warn(r, "A Mod With Quite A Long Name For Its Card", "oneplayerrights", "SomeAuthor.LongModName.Server.PlayerRightsHandler.OnPlayerJoined; SomeAuthor.LongModName.Server.CommandRelay.HandlePacketFromClient");
        Can(r, "Knapster", ("programs", "Gantry.Extensions.Helpers.BrowserEx.TryOpenUrl"), ("closes", "ApacheTech.Common.FunctionalCSharp.Extensions.TryCatchExtensions.TryOrFailFast"), ("hidetool", "Knapster.dll: PoweredByAttribute"));
        Can(r, "Vintage Doctor", ("web", "mods.vintagestory.at; github.com"), ("programs", "VintageDoctor.VintageDoctorSystem.OpenFile"));
        r.Add(T("cando-noproof"), DoctorLineStyle.Text);
        return r;
    }

    [Window("safety")] static void Folded(Preview p) => Open(p, Bad());
    [Window("safety-open")] static void Unfolded(Preview p) => Open(p, Bad(), 0, 1, 2, 3, 4, 5);
    [Window("safety-fine")]
    static void Fine(Preview p)
    {
        DoctorReport r = Page();
        r.Add(DoctorReport.InfoMark + " " + T("cando-tocome", 12), DoctorLineStyle.Check);
        r.Add(DoctorReport.OkMark + " " + T("cando-ok", 48), DoctorLineStyle.Check);
        r.Add(T("cando-noproof"), DoctorLineStyle.Text);
        Open(p, r);
    }
}
