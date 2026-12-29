using System;
using System.Collections.Generic;
using System.Linq;
using ModScanning;
using Vintagestory.API.Common;

namespace VintageDoctor
{
    /// <summary>What mods' code is able to do, and what of it is rarely innocent (1.19.0).</summary>
    public static partial class Checks
    {
        public const string TopicSafety = "safety";

        /// <summary>
        /// On the check-up only the warnings; on the page every mod's list; on a mod's page its own. A mod that the
        /// server has too is left to the server.
        /// </summary>
        public static void CanDo(DoctorContext x, bool full, string onlyMod = null)
        {
            if (x.Side == EnumAppSide.Server && x.SameProcess) return;   // single player: the player's half says it
            if (full) x.Section(x.T("sec-safety"));
            var scans = ModScans.Of(x.Ev.Mods.UserMods.Where(m => (onlyMod == null || m.Id == onlyMod) && Mine(x, m.Id)), x.Doctor.Config.SelfTestOnStart ? 60000 : full || onlyMod != null ? 4000 : 1200, out int toCome);
            int said = 0;
            foreach (var (mod, scan) in scans)
                foreach (ModAbility a in scan.Warnings)
                {
                    said++;
                    x.Warn(x.ModName(mod.Id) + " " + CanDoText(x, a.Id));
                    x.About(mod.Id);
                    foreach (string s in a.Seen.Take(6)) x.Detail(DoctorReport.Safe(s));
                    x.Explain(CanDoWhy(x, a.Id));
                    x.Advice(x.T("cando-advice"));
                }
            if (onlyMod != null || full)
                foreach (var (mod, scan) in scans)
                {
                    var rest = scan.Abilities.Where(a => !a.Warn).ToList();
                    if (rest.Count == 0 && scan.Unread.Count == 0 && onlyMod == null) continue;
                    x.Info(rest.Count == 0 ? x.T("cando-none", x.ModName(mod.Id)) : x.T("cando-title", x.ModName(mod.Id)));
                    x.About(mod.Id);
                    foreach (ModAbility a in rest) x.Detail(CanDoText(x, a.Id) + (a.Seen.Count > 0 ? ": " + DoctorReport.Safe(string.Join("; ", a.Seen.Take(onlyMod != null ? 8 : 3))) : ""));
                    foreach (string u in scan.Unread.Take(4)) x.Detail(x.T("cando-unread", DoctorReport.Safe(u)));
                    if (onlyMod != null) x.Explain(x.T("cando-why"));
                }
            if (toCome > 0) x.Info(x.T("cando-tocome", toCome));
            if (onlyMod == null && said == 0 && toCome == 0 && Listed(x, full)) x.Ok(x.T("cando-ok", scans.Count));
            if (full) x.Aside(x.T("cando-noproof"));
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
                default: return x.T("cando-why");
            }
        }
    }
}
