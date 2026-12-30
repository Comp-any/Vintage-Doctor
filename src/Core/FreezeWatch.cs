using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>One time the server stood still.</summary>
    public sealed class Freeze
    {
        public string When;
        public double Seconds;
        /// <summary>"memory" (the clean-up of memory), "saving", "mod" (a mod's own clock was running), "program" (all of it stood still, the watch too), or "unknown".</summary>
        public string Why = "unknown";
        public string Mod, Method;
        /// <summary>How much of one processor the server used meanwhile, 0 to 1 and more; near 0: it was waiting for something (the disk, the network, another thread).</summary>
        public double Work;
        /// <summary>It never came back: the program ended while it stood still.</summary>
        public bool Never;
        public bool Going;
    }

    /// <summary>
    /// Notices from another thread when the server's own stands still (1.23.0). What a thread is doing can't be looked at from outside in this kind of program, so nothing is made up: what can be told is whether
    /// memory was being cleaned up, whether the world was being saved, how busy the processor was, and, when mods' clocks are being gone through, which one's turn it is. That last one is read from the game's own
    /// list: each clock is given the time once it is done, so the first that is due and hasn't got it yet is the one that is running.
    /// </summary>
    public sealed class FreezeWatch
    {
        public const double Least = 5;
        readonly ICoreServerAPI sapi;
        readonly string file;
        readonly System.Func<ModSnapshot> mods;
        long beat;
        volatile bool stop;
        readonly object gate = new object();
        readonly List<Freeze> all;
        /// <summary>The freezes of this start began here in the list.</summary>
        readonly int old;
        /// <summary>For the test: how long a wait counts, in seconds.</summary>
        internal double LeastNow = Least;

        public FreezeWatch(ICoreServerAPI sapi, string folder, System.Func<ModSnapshot> mods)
        {
            this.sapi = sapi;
            this.mods = mods;
            file = Path.Combine(folder, "freezes.json");
            try { all = File.Exists(file) ? JsonConvert.DeserializeObject<List<Freeze>>(File.ReadAllText(file)) : null; } catch { }
            all ??= new List<Freeze>();
            // One that was still going on when the last note of it was written: the server never came back from it.
            bool ended = all.Any(f => f.Going);
            foreach (Freeze f in all.Where(f => f.Going)) { f.Going = false; f.Never = true; }
            while (all.Count > 20) all.RemoveAt(0);
            // (the last start's end is news in this one)
            old = all.Count - (ended ? 1 : 0);
        }

        /// <summary>Those that are news: this start's, and the one the last start ended in.</summary>
        public List<Freeze> News() { lock (gate) return all.Skip(old).ToList(); }
        public List<Freeze> Older() { lock (gate) return all.Take(old).ToList(); }

        void Save() { try { File.WriteAllText(file + ".new", JsonConvert.SerializeObject(all, Formatting.Indented)); File.Move(file + ".new", file, true); } catch { } }

        /// <summary>From the server's own thread, every tick.</summary>
        public void Beat() => Volatile.Write(ref beat, Environment.TickCount64);

        public void Start()
        {
            Beat();
            Save();
            new Thread(Watch) { IsBackground = true, Name = "vintagedoctor-freeze", Priority = ThreadPriority.AboveNormal }.Start();
        }

        /// <summary>From the server's own thread as it closes: whatever stood still came back.</summary>
        public void Stop()
        {
            stop = true;
            lock (gate) if (all.Any(f => f.Going)) { foreach (Freeze f in all) f.Going = false; Save(); }
        }

        void Watch()
        {
            const int every = 250;
            long last = Environment.TickCount64;
            Freeze now = null;
            long began = 0, stood = 0;
            TimeSpan clean = default, work = default;
            var seen = new Dictionary<(string mod, string method), int>();
            int looks = 0, saving = 0;
            TimeSpan cleanBefore = GC.GetTotalPauseDuration(), workBefore = Work();
            while (!stop)
            {
                Thread.Sleep(every);
                long time = Environment.TickCount64, since = Volatile.Read(ref beat);
                // This thread should have been back long ago: everything stood still, not only the server.
                if (time - last > every + 1500) stood += time - last - every;
                last = time;
                try
                {
                    // (closing down takes the time it takes; and in single player the server stands still while the game is paused)
                    if (sapi.Server.CurrentRunPhase != EnumServerRunPhase.RunGame || !sapi.Server.IsDedicated && Saving())
                    {
                        if (now != null) { Done(now, now.Seconds); now = null; }
                        Beat();
                        Reset(time);
                        continue;
                    }
                    if (time - since < 1000)
                    {
                        if (now != null) { Done(now, (since - began) / 1000.0); now = null; }
                        Reset(time);
                        continue;
                    }
                    began = since;
                    looks++;
                    if (Saving()) saving++;
                    if (Running() is { } one) seen[one] = seen.TryGetValue(one, out int n) ? n + 1 : 1;
                    double seconds = (time - since) / 1000.0;
                    if (seconds < LeastNow) continue;
                    bool fresh = now == null;
                    now ??= new Freeze { When = DateTime.Now.AddSeconds(-seconds).ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture), Going = true };
                    clean = GC.GetTotalPauseDuration() - cleanBefore;
                    work = Work() - workBefore;
                    Judge(now, seconds, clean.TotalSeconds, stood / 1000.0, work.TotalSeconds, looks, saving, seen);
                    lock (gate) { if (fresh) { all.Add(now); } if (fresh || looks % 40 == 0) Save(); }
                }
                catch { }
            }
            void Reset(long time) { cleanBefore = GC.GetTotalPauseDuration(); workBefore = Work(); seen.Clear(); looks = saving = 0; stood = 0; }
            void Done(Freeze f, double seconds) { lock (gate) { f.Seconds = Math.Max(f.Seconds, seconds); f.Going = false; Save(); } }
        }

        /// <summary>What it was, from what was seen. Only what nearly all of the time speaks for is said.</summary>
        public static void Judge(Freeze f, double seconds, double clean, double stood, double work, int looks, int saving, Dictionary<(string mod, string method), int> seen)
        {
            f.Seconds = seconds;
            f.Work = Math.Round(work / Math.Max(0.1, seconds), 2);
            f.Why = "unknown"; f.Mod = f.Method = null;
            if (clean > seconds * 0.6) { f.Why = "memory"; return; }
            if (stood > seconds * 0.6) { f.Why = "program"; return; }
            if (looks >= 3 && saving > looks * 0.6) { f.Why = "saving"; return; }
            if (looks < 3 || seen.Count == 0) return;
            var most = seen.OrderByDescending(kv => kv.Value).First();
            if (most.Value < looks * 0.8 || most.Key.mod == null) return;
            f.Why = "mod"; f.Mod = most.Key.mod; f.Method = most.Key.method;
        }

        static TimeSpan Work() { try { return Process.GetCurrentProcess().TotalProcessorTime; } catch { return default; } }

        bool Saving() => sapi.World.GetType().GetProperty("Suspended", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(sapi.World) is bool b && b;

        /// <summary>Whose clock is running, read from the game's lists without holding them up: a look that falls into a change of them tells nothing.</summary>
        (string mod, string method)? Running()
        {
            try
            {
                foreach (object manager in TickListeners.Managers(sapi))
                    foreach (string name in new[] { "GameTickListenersEntity", "GameTickListenersBlock" })
                    {
                        if (!(TickListeners.Get(manager, name) is IList list)) continue;
                        object one = TurnOf(list);
                        if (one == null) continue;
                        MethodInfo method = ((TickListeners.Get(one, "Handler") ?? TickListeners.Get(one, "HandlerBare")) as Delegate)?.Method;
                        if (method == null) continue;
                        string mod = method.DeclaringType == null ? null : mods().ModOfAssembly(method.DeclaringType.Assembly);
                        return (mod, TickListeners.Named(method));
                    }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// Of a list of clocks that is gone through in order, the one that is running: the first that is due by the time the others were given, behind the last that was given it. Null: all that were due are done.
        /// </summary>
        internal static object TurnOf(IList list)
        {
            long time = long.MinValue;
            int behind = -1;
            var each = new List<(object one, long last, long every)>();
            for (int i = 0; i < list.Count; i++)
            {
                object one = list[i];
                each.Add(one == null ? (null, 0, 0) : (one, Convert.ToInt64(TickListeners.Get(one, "LastUpdateMilliseconds")), Convert.ToInt64(TickListeners.Get(one, "Millisecondinterval"))));
                if (one == null || each[i].last < time) continue;
                time = each[i].last;
                behind = i;
            }
            for (int i = behind + 1; i < each.Count; i++) if (each[i].one != null && time - each[i].last > each[i].every) return each[i].one;
            return null;
        }
    }

    public static partial class Checks
    {
        /// <summary>
        /// On the check-up only a freeze there is something to do about: a mod's own clock, memory that ran short, or one the server never came back from. The performance page has them all.
        /// </summary>
        public static void FreezeCheck(DoctorContext x, bool full)
        {
            if (x.Doctor.Freezes == null) return;
            FreezeCards(x, full, x.Doctor.Freezes.News(), x.Doctor.Freezes.Older());
        }

        public static void FreezeCards(DoctorContext x, bool full, List<Freeze> news, List<Freeze> older)
        {
            string Line(Freeze f) => x.T("freeze-line", f.When, N(f.Seconds, "0"), f.Why == "mod" ? x.T("freeze-mod", x.ModName(f.Mod), f.Method) : f.Why == "memory" ? x.T("freeze-memory") : f.Why == "saving" ? x.T("freeze-saving") : f.Why == "program" ? x.T("freeze-program")
                : f.Work < 0.2 ? x.T("freeze-waiting") : x.T("freeze-busy")) + (f.Never ? " " + x.T("freeze-never") : "");
            foreach (var g in news.Where(f => f.Why == "mod" && (full || f.Mod != API.DoctorApi.ModId)).GroupBy(f => f.Mod))
            {
                x.Warn(x.T("freeze-title-mod", x.ModName(g.Key), g.Count(), N(g.Max(f => f.Seconds), "0")));
                x.About(g.Key);
                foreach (Freeze f in g.Reverse().Take(full ? 10 : 3)) x.Detail(Line(f));
                x.Explain(x.T("freeze-mod-why"));
                x.Advice(x.T("freeze-mod-advice", x.ModName(g.Key)));
            }
            var rest = news.Where(f => f.Why != "mod").ToList();
            var act = rest.Where(f => f.Why == "memory" || f.Never).ToList();
            if (act.Count > 0)
            {
                x.Warn(act.Any(f => f.Never) ? x.T("freeze-title-never") : x.T("freeze-title-memory", act.Count, N(act.Max(f => f.Seconds), "0")));
                foreach (Freeze f in Enumerable.Reverse(act).Take(full ? 10 : 3)) x.Detail(Line(f));
                x.Explain(x.T("freeze-cannot-why"));
                x.Advice(act.Any(f => f.Why == "memory") ? x.T("perf-memory-advice-server") : x.T("freeze-never-advice"));
            }
            if (!full) return;
            rest = rest.Except(act).ToList();
            if (rest.Count > 0)
            {
                x.Info(x.T("freeze-title", rest.Count, N(rest.Max(f => f.Seconds), "0")));
                foreach (Freeze f in Enumerable.Reverse(rest).Take(10)) x.Detail(Line(f));
                x.Explain(x.T("freeze-cannot-why"));
            }
            if (news.Count == 0) x.Ok(x.T("freeze-none", N(FreezeWatch.Least, "0")));
            if (older.Count > 0) { x.Info(x.T("freeze-older", older.Count)); foreach (Freeze f in Enumerable.Reverse(older).Take(6)) x.Detail(Line(f)); }
        }
    }
}
