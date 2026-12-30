// The doctor's window in each of its states, for Base's tools/windows/window.sh (see docs of that tool).
// The pages are real ones: text the test servers saved (tools/windows/pages/), read back into what the window is sent.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Vintagestory.API.Client;
using VintageDoctor;
using WindowPreview;

static class DoctorWindows
{
    const string Version = "1.23.0";

    static string Here([CallerFilePath] string file = "") => Path.GetDirectoryName(file);

    static readonly Regex Button = new Regex(@" \(((?:/doctor|\.doctor)[^()]*|https?://[^()\s]+)\)", RegexOptions.Compiled);

    /// <summary>A line that is only buttons ("Label (/doctor page)"...), as the tokens the window is sent; any other line as it is.</summary>
    static string Buttons(string text)
    {
        MatchCollection found = Button.Matches(text);
        if (found.Count == 0 || found[found.Count - 1].Index + found[found.Count - 1].Length != text.Length) return text;
        var tokens = new List<string>();
        int at = 0;
        foreach (Match m in found)
        {
            string label = text.Substring(at, m.Index - at).Trim();
            if (label.Length == 0) return text;
            string cmd = m.Groups[1].Value;
            at = m.Index + m.Length;
            if (cmd.StartsWith("http", StringComparison.Ordinal)) { tokens.Add(DoctorReport.Url(cmd, label)); continue; }
            bool client = cmd.StartsWith(".", StringComparison.Ordinal);
            string[] words = cmd.Substring(7).Trim().Split(new[] { ' ' }, 3, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 1 && words[0] == "fix") tokens.Add(DoctorReport.Fix(client ? 'c' : 's', words[1], words.Length > 2 ? words[2] : "", label));
            else tokens.Add(DoctorReport.Open(words.Length > 0 ? words[0] : "overview", string.Join(" ", words.Skip(1)), label));
        }
        return string.Join("", tokens);
    }

    static bool Marked(string t) => t.StartsWith(DoctorReport.OkMark) || t.StartsWith(DoctorReport.WarnMark) || t.StartsWith(DoctorReport.ProblemMark) || t.StartsWith(DoctorReport.InfoMark);

    /// <summary>A saved page's text as the report it was.</summary>
    static DoctorReport Read(string name, string key, string title = null)
    {
        var r = new DoctorReport { Title = title ?? "", Key = key };
        bool checkUp = key.StartsWith("overview|", StringComparison.Ordinal);
        string section = null;
        foreach (string raw in File.ReadAllLines(Path.Combine(Here(), "pages", name)))
        {
            if (raw.Trim().Length == 0) continue;
            Match heading = Regex.Match(raw, "^== (.*) ==$");
            if (heading.Success)
            {
                string h = heading.Groups[1].Value;
                if (checkUp)
                {
                    section = h.StartsWith("The game", StringComparison.Ordinal) ? DoctorReport.GameSection : h == "The other mods" ? DoctorReport.RestSection
                        : new string(h.Split(' ')[0].ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray()) + r.SectionTitles.Count;
                    r.SectionTitles[section] = h;
                }
                r.Lines.Add(new DoctorLine { Text = h, Style = DoctorLineStyle.Heading, Section = section });
                continue;
            }
            int indent = (raw.Length - raw.TrimStart(' ').Length) / 2;
            string t = Buttons(raw.Trim());
            DoctorLineStyle style = indent == 0 && Marked(t) ? DoctorLineStyle.Check : DoctorLineStyle.Text;
            if (r.Lines.Count == 0 && style == DoctorLineStyle.Text)
                style = t.StartsWith("Nothing is broken", StringComparison.Ordinal) ? DoctorLineStyle.Total : t.StartsWith("Do this first", StringComparison.Ordinal) ? DoctorLineStyle.Warn : style;
            r.Lines.Add(new DoctorLine { Text = t, Style = style, Indent = indent, Section = section });
        }
        return r;
    }

    static GuiDialogDoctor Open(Preview p, DoctorReport r) => p.Show(new GuiDialogDoctor(p.Api, r.ToPacket(), Version, (kind, target, arg) => { }));

    /// <summary>What the window does when the player clicks something it draws itself (a card, a chip, the list of mods).</summary>
    static void Do(GuiDialogDoctor d, string method, params object[] args)
    {
        MethodInfo m = typeof(GuiDialogDoctor).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly).First(x => x.Name == method && x.GetParameters().Length == args.Length);
        ParameterInfo[] ps = m.GetParameters();
        for (int i = 0; i < args.Length; i++) if (ps[i].ParameterType.IsEnum && args[i] is string s) args[i] = Enum.Parse(ps[i].ParameterType, s);
        m.Invoke(d, args);
    }

    /// <summary>The place in the page of the first card whose words hold this.</summary>
    static int Card(DoctorReport r, string words) => r.Lines.FindIndex(l => l.Style == DoctorLineStyle.Check && l.Indent == 0 && l.Text.Contains(words));

    static void ScrollTo(GuiDialogDoctor d, float y)
    {
        var content = (ElementBounds)typeof(GuiDialogDoctor).GetField("scrollContent", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(d);
        double list = (double)typeof(GuiDialogDoctor).GetField("ListHeight", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(d);
        y = (float)Math.Max(0, Math.Min(y, content.fixedHeight - list));
        d.SingleComposer.GetScrollbar("scrollbar").CurrentYPosition = y;
        Do(d, "OnScroll", y);
    }

    // ---- the check-up ----

    [Window("checkup-healthy")]
    static void Healthy(Preview p) => Open(p, Read("checkup-healthy.txt", "overview|"));

    [Window("checkup-healthy-end")]
    static void HealthyEnd(Preview p) { var d = Open(p, Read("checkup-healthy.txt", "overview|")); ScrollTo(d, 100000); }

    [Window("checkup-sick")]
    static void Sick(Preview p) => Open(p, Read("checkup-sick.txt", "overview|"));

    [Window("checkup-sick-card-open")]
    static void SickOpen(Preview p)
    {
        DoctorReport r = Read("checkup-sick.txt", "overview|");
        var d = Open(p, r);
        Do(d, "Toggle", Card(r, "5 file(s) in the Mods folder"));
        Do(d, "Toggle", Card(r, "is an archive the game can't read"));
        ScrollTo(d, 150);
    }

    [Window("checkup-sick-crash-open")]
    static void SickCrash(Preview p)
    {
        DoctorReport r = Read("checkup-sick.txt", "overview|");
        var d = Open(p, r);
        Do(d, "Toggle", Card(r, "The game crashed"));
    }

    [Window("checkup-sick-one-mod")]
    static void SickOneMod(Preview p)
    {
        DoctorReport r = Read("checkup-sick.txt", "overview|");
        var d = Open(p, r);
        Do(d, "OnModFilter", r.SectionTitles.First(s => s.Value.StartsWith("Doctor Sick")).Key, true);
    }

    [Window("checkup-sick-mods-part")]
    static void SickMods(Preview p)
    {
        var d = Open(p, Read("checkup-sick.txt", "overview|"));
        ScrollTo(d, 1500);
    }

    [Window("checkup-sick-end")]
    static void SickEnd(Preview p) { var d = Open(p, Read("checkup-sick.txt", "overview|")); ScrollTo(d, 100000); }

    [Window("checkup-sick-only-problems")]
    static void OnlyProblems(Preview p)
    {
        var d = Open(p, Read("checkup-sick.txt", "overview|"));
        Do(d, "ToggleFilter", "Ok");
        Do(d, "ToggleFilter", "Info");
        Do(d, "ToggleFilter", "Warn");
    }

    [Window("checkup-sick-buttons-hidden")]
    static void NoButtons(Preview p)
    {
        DoctorReport r = Read("checkup-sick.txt", "overview|");
        var d = Open(p, r);
        Do(d, "ToggleButtons");
        Do(d, "Toggle", Card(r, "can't be opened"));
    }

    // ---- while it works, and what a button answered ----

    [Window("busy-looking")]
    static void Busy(Preview p)
    {
        var d = Open(p, Read("checkup-healthy.txt", "overview|"));
        d.SetBusy(Vintagestory.API.Config.Lang.Get("vintagedoctor:gui-scanning-long"));
    }

    [Window("busy-measuring")]
    static void Measuring(Preview p)
    {
        var d = Open(p, Read("perf.txt", "perf|"));
        d.SetProfiling(Vintagestory.API.Config.Lang.Get("vintagedoctor:gui-profiling-both", 17, 20));
    }

    [Window("told-opened-file")]
    static void Told(Preview p)
    {
        var d = Open(p, Read("crash.txt", "crash|"));
        d.SetIdle(Vintagestory.API.Config.Lang.Get("vintagedoctor:gui-nofile", "server-crash.log"));
    }

    [Window("after-a-fix")]
    static void AfterFix(Preview p)
    {
        DoctorReport r = Read("mods.txt", "mods|");
        r.Lines.Insert(0, new DoctorLine { Text = "Moved doctor-sick-corrupt.zip out of the Mods folder, into the doctor's backups folder. It takes effect the next time the game starts.", Style = DoctorLineStyle.Total });
        Open(p, r);
    }

    [Window("after-a-fix-that-failed")]
    static void AfterFailedFix(Preview p)
    {
        DoctorReport r = Read("mods.txt", "mods|");
        r.Lines.Insert(0, new DoctorLine { Text = DoctorReport.WarnMark + " That didn't work: the file doctor-sick-corrupt.zip is in use by another program, so it could not be moved. Close whatever has it open and press the button again.", Style = DoctorLineStyle.Warn });
        Open(p, r);
    }

    [Window("server-says-no")]
    static void Denied(Preview p)
    {
        DoctorReport r = Read("checkup-healthy.txt", "overview|");
        r.Lines.Insert(0, new DoctorLine { Text = Vintagestory.API.Config.Lang.Get("vintagedoctor:server-denied"), Style = DoctorLineStyle.Note });
        Open(p, r);
    }

    [Window("empty-page")]
    static void Empty(Preview p) => Open(p, new DoctorReport { Title = "", Key = "nosuchpage|" });

    // ---- other pages ----

    [Window("page-perf")]
    static void Perf(Preview p) => Open(p, Read("perf.txt", "perf|"));

    [Window("page-network-graphs")]
    static void Network(Preview p)
    {
        DoctorReport r = Read("network.txt", "network|");
        int at = r.Lines.FindIndex(l => l.Text.StartsWith("Last minute", StringComparison.Ordinal));
        var rnd = new Random(3);
        var sent = Enumerable.Range(0, 60).Select(i => 40000 + 30000 * Math.Sin(i / 6.0) + rnd.Next(0, 9000) + (i == 41 ? 2400000 : 0)).ToList();
        var got = Enumerable.Range(0, 60).Select(i => 2500.0 + rnd.Next(0, 1500)).ToList();
        r.Lines[at] = new DoctorLine { Text = DoctorReport.Graph("Last minute: sent (orange), received (blue)", "bytes", sent, got), Style = DoctorLineStyle.Text };
        r.Lines.Insert(at + 1, new DoctorLine { Text = DoctorReport.Graph("Ticks, last minute", "ms", Enumerable.Range(0, 60).Select(i => 33.0 + (i % 17 == 0 ? 410 : rnd.Next(0, 6))).ToList()), Style = DoctorLineStyle.Text });
        Open(p, r);
    }

    [Window("page-mods")]
    static void Mods(Preview p) => Open(p, Read("mods.txt", "mods|"));

    [Window("page-safety")]
    static void Safety(Preview p)
    {
        DoctorReport r = Read("safety.txt", "safety|");
        var d = Open(p, r);
        int first = r.Lines.FindIndex(l => l.Style == DoctorLineStyle.Check && (l.Text.StartsWith(DoctorReport.WarnMark) || l.Text.StartsWith(DoctorReport.ProblemMark)));
        if (first >= 0) Do(d, "Toggle", first);
    }

    [Window("page-crash")]
    static void Crash(Preview p)
    {
        DoctorReport r = Read("crash.txt", "crash|");
        var d = Open(p, r);
        int first = r.Lines.FindIndex(l => l.Style == DoctorLineStyle.Check);
        if (first >= 0) Do(d, "Toggle", first);
    }

    [Window("page-item")]
    static void Item(Preview p) => Open(p, Read("item.txt", "item|game:ingot-copper"));

    [Window("page-search-question")]
    static void Search(Preview p)
    {
        DoctorReport r = Read("search.txt", "search|");
        var d = Open(p, r);
        Do(d, "Toggle", r.Lines.FindIndex(l => l.Style == DoctorLineStyle.Check));
    }

    // ---- the most it can get ----

    [Window("most-big-numbers")]
    static void Most(Preview p)
    {
        var r = new DoctorReport { Title = "", Key = "overview|" };
        r.Lines.Add(new DoctorLine { Text = "Do this first: Primitive Survival Extended Community Edition can't be loaded because Common Library For Everything 12.34.56-rc.7 is missing. How is on its card, under Primitive Survival Extended Community Edition 12.34.56-rc.7.", Style = DoctorLineStyle.Warn });
        void Section(string key, string title, int ok, int warn, int fail, int info)
        {
            r.SectionTitles[key] = title;
            r.Lines.Add(new DoctorLine { Text = title, Style = DoctorLineStyle.Heading, Section = key });
            void Cards(int n, string mark, string words)
            {
                for (int i = 0; i < n; i++)
                {
                    r.Lines.Add(new DoctorLine { Text = mark + " " + words + " (" + key + " " + i + ")", Style = DoctorLineStyle.Check, Section = key });
                    r.Lines.Add(new DoctorLine { Text = "assets/" + key + "/blocktypes/machines/processing/advanced/very-long-folder-name/another-long-folder-name/the-file-with-a-long-name-" + i + ".json", Style = DoctorLineStyle.Text, Indent = 1, Section = key });
                    r.Lines.Add(new DoctorLine { Text = DoctorReport.AdviceMark + " Ask the mod's author, and send them what the button below copies. Until then the block may be missing or look wrong.", Style = DoctorLineStyle.Text, Indent = 1, Section = key });
                    r.Lines.Add(new DoctorLine { Text = DoctorReport.Fix('s', "doctor:move-file", "0/x.zip", "Move the-mod-with-a-very-long-file-name-and-version_12.34.56-rc.7.zip out of the Mods folder") + DoctorReport.Open("mod", key, "Everything about " + title) + DoctorReport.FileIn(DoctorReport.LogsFolder, "server-main.log", "Open server-main.log"), Style = DoctorLineStyle.Text, Indent = 1, Section = key });
                }
            }
            Cards(fail, DoctorReport.ProblemMark, "Supercalifragilisticexpialidocious_block_entity_class_that_does_not_exist_anywhere can't be found, so 1284 blocks that need it are plain blocks that do nothing: every machine of the mod, its pipes, its tanks and its three kinds of furnace");
            Cards(warn, DoctorReport.WarnMark, "214 texts have formatting the game can't read, and write an error into the log every time they are drawn");
            Cards(info, DoctorReport.InfoMark, "48 mod(s) change the game's code in 1312 place(s)");
            Cards(ok, DoctorReport.OkMark, "Every block and item that needs code has it");
        }
        Section(DoctorReport.GameSection, "The game (Vintage Story 1.22.7)", 96, 6, 3, 12);
        Section("primitivesurvival", "Primitive Survival Extended Community Edition 12.34.56-rc.7", 180, 240, 110, 70);
        Section("b", "Better Ruins And Even Better Translocator Ruins 0.4.11", 300, 180, 24, 40);
        Section("c", "A mod", 520, 0, 0, 0);
        var d = Open(p, r);
        Do(d, "Toggle", r.Lines.FindIndex(l => l.Style == DoctorLineStyle.Check));
    }

    [Window("most-big-numbers-folded")]
    static void MostFolded(Preview p)
    {
        var r = new DoctorReport { Title = "", Key = "overview|" };
        r.Lines.Add(new DoctorLine { Text = "Nothing is broken.", Style = DoctorLineStyle.Total });
        for (int s = 0; s < 14; s++)
        {
            string key = s == 0 ? DoctorReport.GameSection : "mod" + s;
            string title = s == 0 ? "The game (Vintage Story 1.22.7)" : s % 3 == 0 ? "Primitive Survival Extended Community Edition With A Name That Goes On And On 12.34.56-rc.7" : "Mod number " + s + " 1." + s + ".0";
            r.SectionTitles[key] = title;
            r.Lines.Add(new DoctorLine { Text = title, Style = DoctorLineStyle.Heading, Section = key });
            for (int i = 0; i < 12 + s; i++)
                r.Lines.Add(new DoctorLine { Text = (s % 4 == 1 && i < 2 ? DoctorReport.WarnMark : s % 5 == 2 && i < 1 ? DoctorReport.ProblemMark : DoctorReport.OkMark) + " Check " + i + " of " + title, Style = DoctorLineStyle.Check, Section = key });
        }
        var d = Open(p, r);
        Do(d, "ToggleSection", DoctorReport.GameSection);
    }
}
