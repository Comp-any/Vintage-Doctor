using System;
using System.Collections.Generic;
using System.Linq;
using ModScanning;
using VintageDoctor.API;
using Vintagestory.API.Common;

namespace VintageDoctor
{
    /// <summary>What mods' code is able to do, and what of it is rarely innocent (1.19.0).</summary>
    public static partial class Checks
    {
        public const string TopicSafety = "safety";

        public const string FixModKnown = "doctor:mod-known";

        /// <summary>
        /// On the check-up only the warnings; on the page every mod's list; on a mod's page its own. Each side speaks for the files
        /// on its own computer (1.25.0): what a mod does to a player's computer is that player's business, and the server's half is
        /// only shown to its admins. What both say alike is on the check-up once.
        /// </summary>
        public static void CanDo(DoctorContext x, bool full, string onlyMod = null)
        {
            if (x.Side == EnumAppSide.Server && x.SameProcess) return;   // single player: the player's half says it
            if (full) x.Section(x.T("sec-safety"));
            int wait = x.Doctor.Config.SelfTestOnStart ? 60000 : full || onlyMod != null ? 4000 : 1200;
            var scans = ModScans.Of(x.Ev.Mods.UserMods.Where(m => onlyMod == null || m.Id == onlyMod), wait, out int toCome);
            var hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int said = CanDoTrial(x, scans, onlyMod) + CanDoFooled(x, onlyMod) + CanDoList(x, onlyMod, hidden);
            foreach (var (mod, scan) in scans)
            {
                foreach (ModAbility a in scan.Warnings)
                {
                    said++;
                    x.Warn(x.ModName(mod.Id) + " " + CanDoText(x, a.Id));
                    x.About(mod.Id);
                    foreach (string s in a.Seen.Take(6)) x.Detail(DoctorReport.Safe(s));
                    if (a.Library != null) x.Detail(x.T("cando-library", DoctorReport.Safe(a.Library)));
                    CanDoSays(x, a);
                    x.Explain(CanDoWhy(x, a.Id));
                    x.Advice(x.T("cando-advice"));
                    if (CanDoAuthor(x, a.Id) is string author) x.Explain(x.T("cando-author", author) + (a.Reason == null ? " " + x.T("cando-author-reason", ModScan.ReasonsFile, a.Id) : ""));
                    CanDoButtons(x, mod, a.Id);
                }
                said += CanDoNews(x, mod, scan);
                if (scan.Whole) continue;
                // Never "nothing suspicious" about what wasn't read.
                said++;
                x.Warn(x.T("cando-partly", x.ModName(mod.Id)));
                x.About(mod.Id);
                if (scan.Error != null) x.Detail(DoctorReport.Safe(Anonymise.Line(scan.Error)));
                foreach (string u in scan.Unread.Take(6)) x.Detail(x.T("cando-unread", DoctorReport.Safe(u)));
                x.Explain(x.T("cando-partly-why"));
                x.Advice(x.T("cando-partly-advice"));
                x.Explain(x.T("cando-author-partly"));
                CanDoButtons(x, mod, "partly");
            }
            if (onlyMod == null) { said += CanDoWaiting(x, wait, hidden, ref toCome); said += CanDoForgot(x, x.Doctor.Prints); }
            if (onlyMod != null || full)
                foreach (var (mod, scan) in scans)
                {
                    var rest = scan.Abilities.Where(a => !a.Warn).ToList();
                    if (rest.Count == 0 && onlyMod == null) continue;
                    x.Info(rest.Count > 0 ? x.T("cando-title", x.ModName(mod.Id)) : scan.Whole ? x.T("cando-none", x.ModName(mod.Id)) : x.T("cando-none-read", x.ModName(mod.Id)));
                    x.About(mod.Id);
                    foreach (ModAbility a in rest) x.Detail(CanDoText(x, a.Id) + (a.Seen.Count > 0 ? ": " + DoctorReport.Safe(string.Join("; ", a.Seen.Take(onlyMod != null ? 8 : 3))) : "") + (a.Library != null ? " (" + x.T("cando-library", DoctorReport.Safe(a.Library)) + ")" : "") + (a.Reason != null ? ". " + x.T("cando-says", DoctorReport.Safe(a.Reason)) : ""));
                    if (onlyMod != null) foreach (string bad in scan.ReasonTrouble.Take(6)) x.Detail(x.T("cando-reasons-bad", ModScan.ReasonsFile, DoctorReport.Safe(bad)));
                    if (onlyMod != null) x.Explain(x.T("cando-why"));
                }
            if (toCome > 0) x.Info(x.T("cando-tocome", toCome));
            if (onlyMod == null && said == 0 && toCome == 0 && Listed(x, full)) x.Ok(x.T("cando-ok", scans.Count));
            if (!full) return;
            x.Aside(x.T("cando-noproof"));
            x.Aside(x.T("cando-genuine"));
            if (!x.Compact) x.Line(DoctorReport.Url(AuthorGuide, x.T("btn-genuine")));
            x.Aside(x.T("cando-afterload"));
            if (!x.Ev.Mods.Has("vintageautoupdate")) x.Aside(x.T("cando-autoupdate"));
        }

        /// <summary>A mod that has changed the doctor itself: red, and first, as nothing else on the page can be relied on then.</summary>
        static int CanDoFooled(DoctorContext x, string onlyMod)
        {
            List<(System.Reflection.Assembly by, string owner, string place)> found;
            try { found = DoctorGuard.Look(); }
            catch (Exception e) { x.Warn(x.T("cando-noguard", e.Message)); return 1; }
            int said = 0;
            foreach (var g in found.GroupBy(f => x.Ev.Mods.ModOfAssembly(f.by) ?? x.Ev.Mods.ByLooseName(f.owner) ?? f.owner ?? "?"))
            {
                if (onlyMod != null && g.Key != onlyMod) continue;
                said++;
                x.Problem(x.T("cando-fooled", x.ModName(g.Key)));
                x.About(g.Key);
                foreach (string place in g.Select(f => f.place).Distinct().Take(6)) x.Detail(DoctorReport.Safe(place));
                x.Explain(x.T("cando-fooled-why"));
                x.Advice(x.T("cando-fooled-advice"));
                x.Buttons(x.PlayerFixToken("doctor:disable-mod", g.Key, x.T("btn-disable", x.ModName(g.Key))));
            }
            return said;
        }

        /// <summary>The scan is tried on a sample it has to warn about, and on the doctor itself. Which mod broke it can't be told from that.</summary>
        static int CanDoTrial(DoctorContext x, List<(ModEntry mod, ModScan scan)> scans, string onlyMod)
        {
            if (onlyMod != null) return 0;
            string wrong;
            try { wrong = ScanTrial.Failure(); } catch (Exception e) { wrong = e.GetType().Name + ": " + e.Message; }
            if (wrong == null)
                try { if (x.Doctor.ScanLists != null && x.Doctor.ScanLists != ScanTrial.Lists()) wrong = x.T("cando-trial-lists"); } catch (Exception e) { wrong = e.GetType().Name + ": " + e.Message; }
            // The doctor's own file, read from the disk like any mod's, surely reads the code of mods.
            if (wrong == null && scans.Any(s => s.mod.Id == DoctorApi.ModId && s.scan.Whole && !s.scan.Has("readscode"))) wrong = DoctorApi.ModId;
            if (wrong == null) return 0;
            x.Problem(x.T("cando-trial"));
            x.Detail(x.T("cando-trial-missed", DoctorReport.Safe(wrong)));
            x.Explain(x.T("cando-trial-why"));
            x.Advice(x.T("cando-trial-advice"));
            return 1;
        }

        /// <summary>Mods that left the game's list, and files that aren't what is running: what the page says of them would be about something else.</summary>
        static int CanDoList(DoctorContext x, string onlyMod, HashSet<string> hidden)
        {
            int said = 0;
            var sides = VintageDoctorSystem.Sides();
            if (!sides.Contains(x.Doctor)) sides.Add(x.Doctor);
            void Hidden(string id, string name, string path)
            {
                if (!hidden.Add(id) || onlyMod != null && onlyMod != id) return;
                said++;
                x.Problem(x.T("cando-hidden", DoctorReport.Safe(name)));
                x.About(id);
                if (!string.IsNullOrEmpty(path)) x.Detail(DoctorReport.Safe(System.IO.Path.GetFileName(path)));
                foreach (var (_, scan) in ModScans.Of(new[] { new ModEntry { Id = id, Name = name, SourcePath = path } }, 1000, out _))
                    foreach (ModAbility a in scan.Warnings) { x.Detail(CanDoText(x, a.Id) + (a.Seen.Count > 0 ? ": " + DoctorReport.Safe(string.Join("; ", a.Seen.Take(3))) : "")); CanDoSays(x, a); }
                x.Explain(x.T("cando-hidden-why"));
                x.Advice(x.T("cando-fooled-advice"));
            }
            try
            {
                foreach (VintageDoctorSystem side in sides)
                    if (side.StartedWith != null) foreach (DoctorGuard.Started s in DoctorGuard.Missing(side.StartedWith, side.ListedNow())) Hidden(s.Id, s.Name, s.Path);
                foreach (ModFile f in DoctorGuard.Unlisted(x.Ev.Folder, sides.Select(s => s.Snapshot()))) Hidden(f.ModId, f.ModName ?? f.ModId, f.Path);
            }
            catch (Exception e) { x.Warn(x.T("cando-noguard", e.Message)); said++; }

            if (x.Doctor.StartedWith == null) return said;
            List<Undo.Change> own = null;
            foreach (DoctorGuard.Started s in x.Doctor.StartedWith.Where(s => (onlyMod == null || s.Id == onlyMod) && !hidden.Contains(s.Id)))
            {
                char now = DoctorGuard.Now(s);
                if (now == 's') continue;
                own = own ?? Undo.List(x.Doctor).Where(c => c.Kind == "file").ToList();
                if (own.Any(c => (c.Was == s.Path || c.Left == s.Path) && (string.CompareOrdinal(c.When, s.When) >= 0 || c.UndoneAt != null && string.CompareOrdinal(c.UndoneAt, s.When) >= 0))) continue;   // the doctor did it
                said++;
                if (now == 'c') x.Warn(x.T("cando-swapped", x.ModName(s.Id))); else x.Info(x.T("cando-gone", x.ModName(s.Id)));
                x.About(s.Id);
                x.Detail(DoctorReport.Safe(System.IO.Path.GetFileName(s.Path)));
                x.Explain(now == 'c' ? x.T("cando-swapped-why") : x.T("cando-gone-why"));
                x.Advice(x.T("cando-swapped-advice"));
            }
            return said;
        }

        /// <summary>What the mod's author says about one thing it does (1.25.0). It stands beside the warning, never instead of it: a harmful mod can say anything.</summary>
        static void CanDoSays(DoctorContext x, ModAbility a) { if (a.Reason != null) x.Detail(x.T("cando-says", DoctorReport.Safe(a.Reason))); }

        /// <summary>The doctor couldn't read or write what it remembers of the mods, so changes would go unnoticed.</summary>
        internal static int CanDoForgot(DoctorContext x, ModPrints prints)
        {
            if (prints == null || prints.Trouble == null && prints.Error == null) return 0;
            x.Warn(prints.Trouble != null ? x.T("cando-forgot") : x.T("cando-nonotes"));
            x.Detail(DoctorReport.Safe(Anonymise.Line(prints.Trouble ?? prints.Error)));
            x.Explain(prints.Trouble == null ? x.T("cando-nonotes-why") : prints.Aside != null ? x.T("cando-forgot-why", prints.Aside) : x.T("cando-forgot-stuck"));
            return 1;
        }

        /// <summary>What is new about a mod that was here before: what its update can do, or another file under the same version.</summary>
        static int CanDoNews(DoctorContext x, ModEntry mod, ModScan scan)
        {
            ModPrint p = x.Doctor.Prints?.Noticed(mod.Id, mod.Version);
            if (p == null) return 0;
            int said = 0;
            void Buttons() => x.Buttons(x.FixToken(FixModKnown, mod.Id, x.T("btn-mod-known")), x.PlayerFixToken("doctor:disable-mod", mod.Id, x.T("btn-disable", mod.Name)));
            if (p.New.Count > 0)
            {
                string title = p.NewSince == mod.Version ? x.T("cando-new-same", x.ModName(mod.Id), mod.Version) : x.T("cando-new", x.ModName(mod.Id), mod.Version, p.NewSince ?? "?");
                if (ModPrints.Serious(p.New)) { x.Warn(title); said++; } else x.Info(title);
                x.About(mod.Id);
                foreach (string id in p.New)
                {
                    ModAbility a = scan.Get(id);
                    x.Detail(CanDoText(x, id) + (a != null && a.Seen.Count > 0 ? ": " + DoctorReport.Safe(string.Join("; ", a.Seen.Take(3))) : ""));
                    if (a != null) CanDoSays(x, a);
                }
                x.Explain(x.T("cando-new-why"));
                x.Advice(x.T("cando-new-advice"));
                Buttons();
            }
            if (p.Changed != null)
            {
                x.Warn(x.T("cando-changed", x.ModName(mod.Id), mod.Version));
                said++;
                x.About(mod.Id);
                x.Explain(x.T("cando-changed-why"));
                x.Advice(x.T("cando-changed-advice"));
                Buttons();
            }
            return said;
        }

        /// <summary>Mods that are in the Mods folder and didn't run this time: switched off, an older copy, or put there just now.</summary>
        static int CanDoWaiting(DoctorContext x, int wait, HashSet<string> hidden, ref int toCome)
        {
            if (x.Ev.Folder == null) return 0;
            int said = 0;
            var files = x.Ev.Folder.Files.Where(f => !f.Loaded && f.ReadError == null && !hidden.Contains(f.ModId ?? "") && (f.Kind == "zip" || f.Kind == "folder" || f.Kind == "dll" || f.Kind == "cs"));
            var scans = ModScans.Of(files, wait, out int more);
            toCome += more;
            foreach (var (file, scan) in scans)
            {
                var warnings = scan.Warnings.ToList();
                if (warnings.Count == 0) continue;
                said++;
                x.Warn(x.T("cando-waiting", file.Name));
                if (!string.IsNullOrEmpty(file.ModId)) x.About(file.ModId);
                foreach (ModAbility a in warnings)
                {
                    x.Detail(CanDoText(x, a.Id) + (a.Seen.Count > 0 ? ": " + DoctorReport.Safe(string.Join("; ", a.Seen.Take(3))) : ""));
                    CanDoSays(x, a);
                }
                x.Explain(x.T("cando-waiting-why"));
                x.Advice(x.T("cando-waiting-advice"));
                x.FixButton("doctor:move-file", FileArg(x.Ev.Folder, file), x.T("btn-move-aside", file.Name));
            }
            return said;
        }

        /// <summary>For authors of genuine mods: why each warning comes and how to be rid of the reason. Each warning's id is a heading there.</summary>
        const string AuthorGuide = "https://github.com/Comp-any/Vintage-Doctor/blob/main/docs/genuine-mods.md";

        static void CanDoButtons(DoctorContext x, ModEntry mod, string id)
        {
            if (x.Compact) return;
            x.Buttons(DoctorReport.Open(TopicMod, mod.Id, x.T("btn-modpage", x.ModName(mod.Id))), x.PlayerFixToken("doctor:disable-mod", mod.Id, x.T("btn-disable", mod.Name)), DoctorReport.Url(AuthorGuide + "#" + id, x.T("btn-genuine")));
        }

        /// <summary>What the mod's author can do about a warning, in a sentence.</summary>
        static string CanDoAuthor(DoctorContext x, string id)
        {
            switch (id)
            {
                case "remotecommands": return x.T("author-remotecommands");
                case "downloadrun": return x.T("author-downloadrun");
                case "closesothers": return x.T("author-closesothers");
                case "sendslogin": return x.T("author-sendslogin");
                case "hiddenrisk": return x.T("author-hiddenrisk");
                case "spies": return x.T("author-spies");
                case "disguised": return x.T("author-disguised");
                case "oneplayerrights": return x.T("author-oneplayerrights");
                case "hidescrash": return x.T("author-hidescrash");
                case "fetchrun": return x.T("author-fetchrun");
                case "autostart": return x.T("author-autostart");
                case "hiddencalls": return x.T("author-hiddencalls");
                case "stowaway": return x.T("author-stowaway");
                case "badzip": return x.T("author-badzip");
                case "foolsdoctor": return x.T("author-foolsdoctor");
                case "rewritescode": return x.T("author-rewritescode");
                case "changesmods": return x.T("author-changesmods");
                case "webhook": return x.T("author-webhook");
                default: return null;
            }
        }

        static string CanDoText(DoctorContext x, string id)
        {
            switch (id)
            {
                case "remotecommands": return x.T("can-remotecommands");
                case "downloadrun": return x.T("can-downloadrun");
                case "closesothers": return x.T("can-closesothers");
                case "sendslogin": return x.T("can-sendslogin");
                case "hiddenrisk": return x.T("can-hiddenrisk");
                case "spies": return x.T("can-spies");
                case "disguised": return x.T("can-disguised");
                case "oneplayerrights": return x.T("can-oneplayerrights");
                case "hidescrash": return x.T("can-hidescrash");
                case "readscode": return x.T("can-readscode");
                case "crashlogs": return x.T("can-crashlogs");
                case "partcommands": return x.T("can-partcommands");
                case "web": return x.T("can-web");
                case "server": return x.T("can-server");
                case "programs": return x.T("can-programs");
                case "loadcode": return x.T("can-loadcode");
                case "packed": return x.T("can-packed");
                case "native": return x.T("can-native");
                case "login": return x.T("can-login");
                case "secrets": return x.T("can-secrets");
                case "userfolders": return x.T("can-userfolders");
                case "closes": return x.T("can-closes");
                case "rights": return x.T("can-rights");
                case "oneplayer": return x.T("can-oneplayer");
                case "hidden": return x.T("can-hidden");
                case "hidetool": return x.T("can-hidetool");
                case "scripts": return x.T("can-scripts");
                case "fetchrun": return x.T("can-fetchrun");
                case "autostart": return x.T("can-autostart");
                case "hiddencalls": return x.T("can-hiddencalls");
                case "stowaway": return x.T("can-stowaway");
                case "badzip": return x.T("can-badzip");
                case "foolsdoctor": return x.T("can-foolsdoctor");
                case "rewritescode": return x.T("can-rewritescode");
                case "changesmods": return x.T("can-changesmods");
                case "wrongkind": return x.T("can-wrongkind");
                case "webhook": return x.T("can-webhook");
                case "fetchapart": return x.T("can-fetchapart");
                case "outsideprogram": return x.T("can-outsideprogram");
                case "oddaddress": return x.T("can-oddaddress");
                case "modfiles": return x.T("can-modfiles");
                case "savefiles": return x.T("can-savefiles");
                case "personalfiles": return x.T("can-personalfiles");
                case "latecalls": return x.T("can-latecalls");
                case "patchesgame": return x.T("can-patchesgame");
                case "unpatchesall": return x.T("can-unpatchesall");
                case "commands": return x.T("can-commands");
                case "credstore": return x.T("can-credstore");
                case "unsafedata": return x.T("can-unsafedata");
                case "scriptengine": return x.T("can-scriptengine");
                case "registry": return x.T("can-registry");
                case "portmap": return x.T("can-portmap");
                case "playerips": return x.T("can-playerips");
                case "identity": return x.T("can-identity");
                case "clipboard": return x.T("can-clipboard");
                case "screen": return x.T("can-screen");
                case "microphone": return x.T("can-microphone");
                case "stops": return x.T("can-stops");
                case "openslink": return x.T("can-openslink");
                case "loadapart": return x.T("can-loadapart");
                case "files": return x.T("can-files");
                default: return id;
            }
        }

        static string CanDoWhy(DoctorContext x, string id)
        {
            switch (id)
            {
                case "remotecommands": return x.T("why-remotecommands");
                case "downloadrun": return x.T("why-downloadrun");
                case "closesothers": return x.T("why-closesothers");
                case "sendslogin": return x.T("why-sendslogin");
                case "hiddenrisk": return x.T("why-hiddenrisk");
                case "spies": return x.T("why-spies");
                case "disguised": return x.T("why-disguised");
                case "oneplayerrights": return x.T("why-oneplayerrights");
                case "hidescrash": return x.T("why-hidescrash");
                case "fetchrun": return x.T("why-fetchrun");
                case "autostart": return x.T("why-autostart");
                case "hiddencalls": return x.T("why-hiddencalls");
                case "stowaway": return x.T("why-stowaway");
                case "badzip": return x.T("why-badzip");
                case "foolsdoctor": return x.T("why-foolsdoctor");
                case "rewritescode": return x.T("why-rewritescode");
                case "changesmods": return x.T("why-changesmods");
                case "webhook": return x.T("why-webhook");
                default: return x.T("cando-why");
            }
        }
    }
}
