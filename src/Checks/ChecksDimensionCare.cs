using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>Dimensions looked after (1.21.0): numbers that can't be or are far up, land that nobody claims any more, and what each costs the server.</summary>
    public static partial class Checks
    {
        public const string FixCountLand = "doctor:count-land", FixClearLand = "doctor:clear-land";

        // ---------------------------------------------------------------- numbers

        /// <summary>
        /// Numbers a world has no room for, by who claims them and by what is really loaded under one; ones the game may want for itself; and ones far up.
        /// Returns how many problems it found. A mod is only judged by what it says it uses or what is loaded, never by what its settings ask for: it may have changed that.
        /// </summary>
        static int NumberCards(DoctorContext x, string onlyMod, List<DimensionClaim> claims, Dictionary<int, DimensionUse.Loaded> use)
        {
            bool Wanted(string mod) => onlyMod == null || string.Equals(mod, onlyMod, StringComparison.OrdinalIgnoreCase);
            int found = 0;
            foreach (var g in claims.Where(c => c.Dimension < 0 || c.Dimension >= SavedLand.Numbers).GroupBy(c => (c.Dimension, mod: c.ModId.ToLowerInvariant())).OrderBy(g => g.Key.Dimension))
            {
                if (!Wanted(g.Key.mod)) continue;
                found++;
                x.Problem(x.T("dim-impossible", x.ModName(g.First().ModId), g.Key.Dimension));
                x.About(g.First().ModId);
                Impossible(x, g.Key.Dimension, claims, use);
            }
            if (onlyMod == null && use != null)
                foreach (var kv in use.OrderBy(kv => kv.Key))
                {
                    if (kv.Key >= 0 && kv.Key < SavedLand.Numbers || claims.Any(c => c.Dimension == kv.Key) || kv.Value.Chunks + kv.Value.Entities == 0) continue;
                    found++;
                    x.Problem(x.T("dim-impossible-nobody", kv.Key));
                    Impossible(x, kv.Key, claims, use);
                }

            foreach (var g in claims.Where(c => c.Dimension >= 3 && c.Dimension <= 9).GroupBy(c => c.ModId, StringComparer.OrdinalIgnoreCase))
            {
                if (!Wanted(g.Key)) continue;
                x.Info(x.T("dim-low", x.ModName(g.Key), string.Join(", ", g.Select(c => c.Dimension).OrderBy(d => d))));
                x.About(g.Key);
                x.Explain(x.T("dim-low-why"));
            }
            foreach (var g in claims.Where(c => c.Dimension > 255 && c.Dimension < SavedLand.Numbers).GroupBy(c => c.ModId, StringComparer.OrdinalIgnoreCase))
            {
                if (!Wanted(g.Key)) continue;
                var numbers = g.Select(c => c.Dimension).Distinct().OrderBy(d => d).ToList();
                x.Info(x.T("dim-high", x.ModName(g.Key), string.Join(", ", numbers.Take(12)) + (numbers.Count > 12 ? ", ..." : "")));
                x.About(g.Key);
                x.Explain(x.T("dim-high-why", numbers.Last() > 511 ? x.T("dim-high-whole") : x.T("dim-high-half")));
                x.Advice(x.T("dim-high-advice"));
            }
            return found;
        }

        static void Impossible(DoctorContext x, int number, List<DimensionClaim> claims, Dictionary<int, DimensionUse.Loaded> use)
        {
            // (ten bits of the number are what the save keeps: the same for one below 0)
            int lands = number & SavedLand.Numbers - 1;
            var whose = claims.Where(c => c.Dimension == lands).Select(c => c.ModId).Distinct(StringComparer.OrdinalIgnoreCase).Select(x.ModName).ToList();
            x.Detail(lands == Dimensions.NormalWorld ? x.T("dim-impossible-world") : lands == Dimensions.MiniDimensions ? x.T("dim-impossible-games", lands, x.T("dim-games-mini"))
                : lands == Dimensions.AltWorld ? x.T("dim-impossible-games", lands, x.T("dim-games-alt")) : whose.Count > 0 ? x.T("dim-impossible-mods", lands, NameList(x, whose)) : x.T("dim-impossible-free", lands));
            if (use != null && use.TryGetValue(number, out DimensionUse.Loaded there) && there.Chunks + there.Entities > 0)
            {
                x.Detail(x.T("dim-loaded", there.Chunks, there.Entities));
                if (there.Players.Count > 0) x.Detail(x.T("dim-players", string.Join(", ", there.Players)));
            }
            else if (use != null) x.Detail(x.T("dim-impossible-notyet"));
            x.Explain(x.T("dim-impossible-why"));
            x.Advice(x.T("dim-impossible-advice"));
        }

        // ---------------------------------------------------------------- land nobody claims

        public static void LeftoverLand(DoctorContext x, bool full)
        {
            if (!(x.Api is ICoreServerAPI) || x.Doctor.SavedLand == null) return;
            // (what is loaded this moment counts as used, not what was at the last look)
            if (x.Doctor.SavedLand.Counted != null) DimensionUse.InUse((ICoreServerAPI)x.Api, true);
            LeftoverCards(x, full, x.Doctor.SavedLand, x.Doctor.SavedLand.Counted, x.Doctor.DimensionClaims());
        }

        public static void LeftoverCards(DoctorContext x, bool full, SavedLand land, Dictionary<int, SavedLand.Amount> counted, List<DimensionClaim> claims)
        {
            // What became of the last clearing, first.
            if (land.Now == SavedLand.Stage.CopyingSave) x.Info(x.T("land-clearing-copy", land.Clearing));
            else if (land.Now == SavedLand.Stage.Clearing) x.Info(x.T("land-clearing", land.Clearing, land.Cleared, land.ToClear));
            else if (land.Now == SavedLand.Stage.Done && full) { x.Ok(x.T("land-cleared", land.Clearing, land.Cleared)); x.Detail(x.T("land-cleared-copy", land.Copy)); x.Detail(x.T("land-cleared-size")); }
            else if (land.Now == SavedLand.Stage.Failed)
            {
                x.Warn(x.T("land-clear-failed", land.Clearing));
                x.Detail(land.Why == null ? "?" : WhyNotCleared(x.T, land.Why.Value.key, land.Why.Value.with));
                if (land.Cleared > 0) x.Detail(x.T("land-clear-part", land.Cleared, land.ToClear, land.Copy));
            }

            if (counted == null)
            {
                if (!full) return;
                if (land.Counting) x.Info(x.T("land-counting", land.CountedSoFar));
                else
                {
                    x.Info(x.T("land-notcounted", Size(land.SaveSize)));
                    if (land.CountError != null) x.Detail(land.CountError);
                    x.FixButton(FixCountLand, "", x.T("btn-count-land"));
                }
                return;
            }
            var left = counted.Where(kv => !DimensionUse.IsGames(kv.Key) && !claims.Any(c => (c.Dimension & SavedLand.Numbers - 1) == kv.Key)).OrderByDescending(kv => kv.Value.Bytes).ToList();
            long all = counted.Values.Sum(a => a.Bytes);
            // A loaded mod that keeps dimensions without saying which: this may all be its land, so there is no button.
            List<string> quiet = left.Count > 0 ? land.MayBeOf() : new List<string>();
            foreach (var kv in left.Take(full ? 40 : 6))
            {
                int d = kv.Key;
                string code = land.AskedFor(d);
                bool used = DimensionUse.SeenSinceStart(d);
                string title = x.T("land-left", d, kv.Value.Pieces, Size(kv.Value.Bytes), N(all > 0 ? kv.Value.Bytes * 100.0 / all : 0, "0.#"));
                if (code != null && !used) x.Warn(title); else x.Info(title);
                if (used) { x.Detail(x.T("land-left-used")); continue; }
                if (quiet.Count > 0) { x.Detail(x.T("land-left-silent", NameList(x, quiet.Select(x.ModName).ToList()))); continue; }
                x.Explain(x.T("land-left-why"));
                if (land.Busy) continue;
                if (code == null)
                {
                    x.Advice(x.T("land-left-advice"));
                    x.FixButton(FixClearLand, d.ToString(System.Globalization.CultureInfo.InvariantCulture), x.T("btn-clear-land", d));
                }
                else
                {
                    x.Advice(x.T("land-left-sure", d));
                    x.FixButton(FixClearLand, d + " " + code, x.T("btn-clear-land-sure", d));
                }
            }
            if (left.Count > 0) { if (full) x.Detail(x.T("land-counted-at", Time(land.CountedAt))); }
            else if (Listed(x, full))
            {
                var kept = counted.Where(kv => !DimensionUse.IsGames(kv.Key)).OrderBy(kv => kv.Key).ToList();
                x.Ok(x.T("land-left-none"));
                if (full) foreach (var kv in kept.Take(40)) x.Detail(x.T("land-kept", kv.Key, NameList(x, claims.Where(c => (c.Dimension & SavedLand.Numbers - 1) == kv.Key).Select(c => x.ModName(c.ModId)).Distinct().ToList()), kv.Value.Pieces, Size(kv.Value.Bytes)));
            }
            if (full && !land.Counting && !land.Busy) x.FixButton(FixCountLand, "", x.T("btn-count-land-again"));
        }

        public static string CountLandRun(DoctorFixContext x)
        {
            if (x.Doctor.SavedLand == null) return x.Failed("server only");
            if (!x.Doctor.SavedLand.Counting) x.Doctor.SavedLand.StartCount();
            return x.Doctor.SavedLand.CountError != null && !x.Doctor.SavedLand.Counting ? x.Failed(x.T("fix-count-land-failed", x.Doctor.SavedLand.CountError)) : x.T("fix-count-land");
        }

        /// <summary>The first press asks again, with a number that the second has to bring back within five minutes; the second begins.</summary>
        public static string ClearLandRun(DoctorFixContext x)
        {
            SavedLand land = x.Doctor.SavedLand;
            if (land == null) return x.Failed("server only");
            string[] said = (x.Argument ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (said.Length == 0 || !int.TryParse(said[0], System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out int d)) return x.Failed(x.T("fix-clearland-which"));
            if (land.Busy) return x.Failed(x.T("fix-clearland-busy", land.Clearing));
            if (said.Length == 1)
            {
                var no = land.Refusal(d);
                if (no != null) return x.Failed(WhyNotCleared(x.T, no.Value.key, no.Value.with));
                if (land.Counted == null || !land.Counted.TryGetValue(d, out SavedLand.Amount a)) return x.Failed(x.T("fix-clearland-none", d));
                string code = land.Ask(d);
                return x.T("fix-clearland-sure", d, a.Pieces, Size(a.Bytes), code);
            }
            var why = land.Clear(d, said[1]);
            return why != null ? x.Failed(WhyNotCleared(x.T, why.Value.key, why.Value.with)) : x.T("fix-clearland-begun", d, land.Copy);
        }

        /// <summary>Why land isn't cleared, in words. (Each text is written out here, so that tools/check_lang.py sees it used.)</summary>
        static string WhyNotCleared(System.Func<string, object[], string> words, string key, object[] with)
        {
            string T(string k, params object[] values) => words(k, values);
            object V(int i) => with != null && i < with.Length ? with[i] : "?";
            switch (key)
            {
                case "fix-clearland-games": return T("fix-clearland-games", V(0));
                case "fix-clearland-claimed": return T("fix-clearland-claimed", V(0), V(1));
                case "fix-clearland-silent": return T("fix-clearland-silent", V(0), V(1));
                case "fix-clearland-used": return T("fix-clearland-used", V(0));
                case "fix-clearland-busy": return T("fix-clearland-busy", V(0));
                case "fix-clearland-askagain": return T("fix-clearland-askagain", V(0));
                case "fix-clearland-hosted": return T("fix-clearland-hosted");
                case "fix-clearland-version": return T("fix-clearland-version");
                case "fix-clearland-copying": return T("fix-clearland-copying");
                case "fix-clearland-room": return T("fix-clearland-room", V(0), V(1));
                case "fix-clearland-nocopy": return T("fix-clearland-nocopy", V(0));
                case "fix-clearland-stuck": return T("fix-clearland-stuck");
                default: return T("fix-clearland-error", V(0));
            }
        }

        // ---------------------------------------------------------------- what each dimension costs

        /// <summary>What the measured run found by dimension: only what was timed or counted, and what isn't in it.</summary>
        public static void SlowPlaces(DoctorContext x, int ticks, double work, PlaceWatch p, List<DimensionClaim> claims)
        {
            if (p?.Result == null || ticks <= 0) return;
            if (p.Clocks < 8)
            {
                x.Info(x.T("slowplaces-notmeasured"));
                if (p.Error != null) x.Detail(p.Error);
                return;
            }
            var all = p.Result.OrderByDescending(kv => kv.Value.Total).ToList();
            var numbers = all.Select(kv => kv.Key).Union(p.LandAfter?.Keys ?? Enumerable.Empty<int>()).ToList();
            if (!numbers.Any(d => d != 0)) return;
            double Ms(long t) => TickProfile.Ms(t) / ticks;
            string Name(int d) => d == 0 ? x.T("slowplaces-world") : claims.FirstOrDefault(c => c.Dimension == d) is { } c ? x.T("slowplaces-mods", d, x.ModName(c.ModId))
                : DimensionUse.IsGames(d) ? x.T("slowplaces-games", d) : x.T("slowplaces-nobodys", d);
            var most = all.Where(kv => kv.Key != 0).Select(kv => (d: kv.Key, ms: Ms(kv.Value.Total))).DefaultIfEmpty((d: 0, ms: 0)).First();
            // (one place in it that takes most of that has a card of its own already)
            bool onePlace = p.Spots != null && p.Spots.Where(s => s.Key.dim == most.d).Any(s => Ms(s.Value.Total) >= Math.Max(Math.Max(HeavyMs, work * HeavyShare), most.ms * 0.7));
            bool heavy = most.d != 0 && !onePlace && most.ms >= Math.Max(4, work * 0.3);
            string title = heavy ? x.T("slowplaces-heavy", Name(most.d), N(most.ms, "0.0"), N(work > 0 ? most.ms * 100 / work : 0, "0")) : x.T("slowplaces-title");
            if (heavy) x.Warn(title); else x.Info(title);
            if (heavy) x.About(claims.Where(c => c.Dimension == most.d).Select(c => c.ModId).Take(1).ToArray());
            foreach (int d in numbers.Take(12))
            {
                p.Result.TryGetValue(d, out PlaceWatch.Cost cost);
                cost ??= new PlaceWatch.Cost();
                int land = 0, fresh = 0;
                p.LandAfter?.TryGetValue(d, out land);
                p.LandNew?.TryGetValue(d, out fresh);
                x.Detail(x.T("slowplaces-line", Name(d), N(Ms(cost.Total), "0.00"), N(Ms(cost.Ticks[PlaceWatch.Creatures]), "0.00"), N(Ms(cost.Ticks[PlaceWatch.Machines]), "0.00"), N(Ms(cost.Ticks[PlaceWatch.Blocks]), "0.00"), land, fresh));
            }
            x.Explain(x.T("slowplaces-why"));
        }

        // ---------------------------------------------------------------- drops and trades that aren't there

        public static void MissingDropsCheck(DoctorContext x, bool full, string onlyMod = null)
        {
            if (!(x.Api is ICoreServerAPI sapi)) return;
            MissingDropCards(x, full, onlyMod, MissingDrops.Of(sapi, x.Ev?.Log?.CreatureDrops), MissingDrops.LookedAt, id => x.Ev?.Mods?.Has(id) == true || ModSnapshot.IsGameMod(id));
        }

        public static void MissingDropCards(DoctorContext x, bool full, string onlyMod, List<MissingDrops.One> all, int looked, System.Func<string, bool> installed)
        {
            if (all.Count == 0)
            {
                if (onlyMod == null && looked > 0 && Listed(x, full)) x.Ok(x.T("nodrops-ok", looked));
                return;
            }
            foreach (var g in all.GroupBy(o => o.Owner, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                if (onlyMod != null && !string.Equals(g.Key, onlyMod, StringComparison.OrdinalIgnoreCase)) continue;
                // (naming a thing of a mod that isn't here is most often meant for whoever has it)
                bool HereToo(MissingDrops.One o) { int colon = o.Code.IndexOf(':'); return o.Kind == "tradefile" || installed(colon > 0 ? o.Code.Substring(0, colon) : "game"); }
                int wrong = g.Count(HereToo);
                string title = x.T("nodrops-title", x.ModName(g.Key), g.Count());
                if (wrong > 0) x.Warn(title); else x.Info(title);
                x.About(g.Key);
                int most = full || onlyMod != null ? 25 : 5, shown = 0;
                foreach (MissingDrops.One o in g.OrderByDescending(HereToo).ThenBy(o => o.Kind, StringComparer.Ordinal).ThenBy(o => o.Code, StringComparer.Ordinal))
                {
                    if (shown++ >= most) break;
                    x.Detail(DropWords(x, o) + (o.Count > 1 ? " " + x.T("nodrops-more", o.Count - 1) : "") + (HereToo(o) ? "" : " " + x.T("nodrops-notinstalled")));
                }
                if (g.Count() > most) x.Detail(x.T("nodrops-rest", g.Count() - most));
                x.Explain(x.T("nodrops-why"));
                if (wrong > 0) x.Advice(x.T("nodrops-advice"));
            }
        }

        static string DropWords(DoctorContext x, MissingDrops.One o)
        {
            switch (o.Kind)
            {
                case "block": return x.T("nodrops-block", o.Thing, o.Code);
                case "creature": return x.T("nodrops-creature", o.Thing, o.Code);
                case "sell": return x.T("nodrops-sell", o.Thing, o.Code);
                case "buy": return x.T("nodrops-buy", o.Thing, o.Code);
                case "vessel": return x.T("nodrops-vessel", o.Thing, o.Code);
                case "pan": return x.T("nodrops-pan", o.Thing, o.Code);
                default: return x.T("nodrops-tradefile", o.Thing, o.Code);
            }
        }
    }
}
