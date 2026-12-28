using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>What was counted at one moment: how many of each thing each mod had, and how busy the world was.</summary>
    public sealed class LeakSample
    {
        /// <summary>Minutes of the game running since the first sample (a paused game doesn't count).</summary>
        public double Minutes;
        public int Players;
        /// <summary>Pieces of land (map chunks) that were loaded; 0 on a player's game, which doesn't say.</summary>
        public int Land;
        /// <summary>"counter|whose" to how many: "creatures|somemod" to 73.</summary>
        public readonly Dictionary<string, int> Counts = new Dictionary<string, int>(StringComparer.Ordinal);
        public int Of(string key) => Counts.TryGetValue(key, out int n) ? n : 0;
    }

    /// <summary>One thing that is counted over time, and from when on its growth is worth a card.</summary>
    public sealed class LeakCounter
    {
        /// <summary>Short name without '|' ("creatures"): the first part of the keys in <see cref="LeakSample.Counts"/>.</summary>
        public string Id;
        /// <summary>Fewer than this at the end is never a finding.</summary>
        public int Floor = 50;
        /// <summary>It has to have grown by at least this many.</summary>
        public int Growth = 25;
        /// <summary>Counts now: calls the action with whose (a mod's id) and one more. Runs on the main thread, once a sample.</summary>
        public Action<ICoreAPI, ModSnapshot, Action<string>> Count;
    }

    /// <summary>Something of a mod's that only ever became more.</summary>
    public sealed class LeakFinding
    {
        public string Mod;
        public int From, To;
        public double Minutes;
    }

    /// <summary>
    /// Counts things mods can leave behind (1.17.0), about once a minute, and keeps the last hours of it. A new thing to
    /// watch is one more <see cref="LeakCounter"/> in <see cref="Counters"/>; judging it is <see cref="Judge"/>, which
    /// only looks at samples, so the self-test can feed it hours of made-up ones.
    /// </summary>
    public sealed class LeakWatch
    {
        public const string Creatures = "creatures", Listeners = "listeners";
        /// <summary>How often a sample is taken, and for how long something must have grown. The test run shortens both.</summary>
        public int IntervalMs = 60000;
        public double WindowMinutes = 30;
        const int Keep = 240;

        public readonly List<LeakCounter> Counters = new List<LeakCounter>
        {
            new LeakCounter { Id = Creatures, Floor = 50, Growth = 25, Count = CountCreatures },
            new LeakCounter { Id = Listeners, Floor = 100, Growth = 50, Count = TickListeners.CountLoose }
        };
        public readonly List<LeakSample> Samples = new List<LeakSample>();
        public string Error;
        /// <summary>How long the slowest sample took on the main thread.</summary>
        public double SlowestMs { get; private set; }
        readonly ICoreAPI api;
        readonly System.Func<ModSnapshot> mods;
        long last;

        public LeakWatch(ICoreAPI api, System.Func<ModSnapshot> mods) { this.api = api; this.mods = mods; }

        /// <summary>Called every so often on the main thread; counts when it is time.</summary>
        public void Tick()
        {
            long now = Environment.TickCount64;
            if (last != 0 && now - last < IntervalMs) return;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var s = new LeakSample { Players = api.World.AllOnlinePlayers?.Length ?? 0 };
                // A paused game takes no samples: the time it stood still isn't time something grew in.
                s.Minutes = Samples.Count == 0 ? 0 : Samples[Samples.Count - 1].Minutes + Math.Min(now - last, IntervalMs * 2L) / 60000.0;
                if (api is ICoreServerAPI sapi) s.Land = sapi.WorldManager.AllLoadedMapchunks.Count;
                ModSnapshot snap = mods();
                foreach (LeakCounter c in Counters)
                {
                    c.Count(api, snap, whose =>
                    {
                        string key = c.Id + "|" + whose;
                        s.Counts[key] = s.Of(key) + 1;
                    });
                }
                Samples.Add(s);
                if (Samples.Count > Keep) Samples.RemoveAt(0);
                Error = null;
            }
            catch (Exception e) { Error = e.GetType().Name + ": " + e.Message; }
            last = now;
            SlowestMs = Math.Max(SlowestMs, watch.Elapsed.TotalMilliseconds);
        }

        /// <summary>The findings for one of the counters over the samples kept.</summary>
        public List<LeakFinding> Judge(string counter)
        {
            LeakCounter c = Counters.First(k => k.Id == counter);
            return Judge(Samples, counter, WindowMinutes, c.Floor, c.Growth);
        }

        /// <summary>Whether two numbers of players or pieces of land are about the same.</summary>
        static bool Steady(int least, int most, int slack) => most - least <= Math.Max(slack, least / 10);

        /// <summary>
        /// Who has had more and more of something: from the newest sample back, as long as the count never went down and
        /// players and loaded land stayed about the same, for at least <paramref name="window"/> minutes. One jump isn't a
        /// leak (a raid that has just begun): it has to have grown in at least three of the four quarters of that time.
        /// </summary>
        public static List<LeakFinding> Judge(IList<LeakSample> samples, string counter, double window, int floor, int growth)
        {
            var found = new List<LeakFinding>();
            if (samples == null || samples.Count < 5) return found;
            LeakSample end = samples[samples.Count - 1];
            foreach (string key in end.Counts.Keys.Where(k => k.StartsWith(counter + "|", StringComparison.Ordinal)).ToList())
            {
                int now = end.Of(key);
                if (now < floor) continue;
                int first = samples.Count - 1;
                int leastLand = end.Land, mostLand = end.Land, leastPlayers = end.Players, mostPlayers = end.Players;
                while (first > 0 && samples[first - 1].Of(key) <= samples[first].Of(key))
                {
                    LeakSample s = samples[first - 1];
                    leastLand = Math.Min(leastLand, s.Land); mostLand = Math.Max(mostLand, s.Land);
                    leastPlayers = Math.Min(leastPlayers, s.Players); mostPlayers = Math.Max(mostPlayers, s.Players);
                    if (!Steady(leastLand, mostLand, 20) || !Steady(leastPlayers, mostPlayers, 0)) break;
                    first--;
                }
                // The time before it began to grow isn't part of it.
                while (first < samples.Count - 1 && samples[first + 1].Of(key) == samples[first].Of(key)) first++;
                double minutes = end.Minutes - samples[first].Minutes;
                int from = samples[first].Of(key);
                if (minutes < window || now - from < growth) continue;
                var quarters = new HashSet<int>();
                for (int i = first + 1; i < samples.Count; i++)
                    if (samples[i].Of(key) > samples[i - 1].Of(key)) quarters.Add(Math.Min(3, (int)((samples[i].Minutes - samples[first].Minutes) / minutes * 3.9999)));
                if (quarters.Count < 3) continue;
                found.Add(new LeakFinding { Mod = key.Substring(counter.Length + 1), From = from, To = now, Minutes = minutes });
            }
            return found.OrderByDescending(f => f.To).ToList();
        }

        // ---------------------------------------------------------------- creatures

        /// <summary>The loaded creatures and things, without players and items lying about (those have a check of their own).</summary>
        public static IEnumerable<Entity> LoadedCreatures(ICoreAPI api)
        {
            if (!(api is ICoreServerAPI sapi)) yield break;
            foreach (var kv in sapi.World.LoadedEntities)
            {
                Entity e = kv.Value;
                if (e?.Code == null || e is EntityPlayer || e is EntityItem) continue;
                yield return e;
            }
        }

        static void CountCreatures(ICoreAPI api, ModSnapshot snap, Action<string> one)
        {
            foreach (Entity e in LoadedCreatures(api)) one(e.Code.Domain);
        }
    }
}
