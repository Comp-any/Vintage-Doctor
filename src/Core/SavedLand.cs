using System;
using System.Collections;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>
    /// The land in the world's save, by dimension (1.21.0). A piece's place is one number in the save, with the dimension
    /// in ten of its bits (0 to 1023). The counting goes through the save on a thread of its own, over a connection of its
    /// own that can only read, a few thousand pieces at a time, so that the game's own reading and writing goes on.
    /// Clearing one dimension's land: a copy of the save first, looked over before anything else happens; then the pieces go
    /// the way the game's own command for thinning out a world takes land away: on the server's own thread, with the
    /// thread that loads and writes land standing still, a little at a time.
    /// </summary>
    public sealed class SavedLand
    {
        /// <summary>The highest number a dimension can have in the save, and one more.</summary>
        public const int Numbers = 1024;

        public sealed class Amount { public long Pieces, Bytes; }

        public enum Stage { Idle, CopyingSave, Clearing, Done, Failed }

        readonly ICoreServerAPI sapi;
        readonly System.Func<List<DimensionClaim>> claims;
        readonly System.Func<List<string>> silent;

        /// <param name="silent">Loaded mods that keep dimensions and don't say which (<see cref="DimensionUse.Silent"/>): while there is one, nothing is cleared.</param>
        public SavedLand(ICoreServerAPI sapi, System.Func<List<DimensionClaim>> claims, System.Func<List<string>> silent)
        {
            this.sapi = sapi;
            this.claims = claims;
            this.silent = silent;
        }

        /// <summary>The loaded mods that any unclaimed land may belong to.</summary>
        public List<string> MayBeOf() => silent();

        // ---------------------------------------------------------------- where a piece is

        /// <summary>The dimension in a piece's number in the save.</summary>
        public static int DimensionOf(long position) => (int)(position >> 22 & 31) + (int)(position >> 44 & 992);

        /// <summary>The number a piece has in the save. (For the self-test.)</summary>
        public static long PositionOf(int x, int y, int z, int dimension) =>
            x | (long)z << 27 | (long)y << 54 | (long)(dimension & 31) << 22 | (long)(dimension & 992) << 44;

        // ---------------------------------------------------------------- counting

        public bool Counting { get; private set; }
        public long CountedSoFar { get; private set; }
        public DateTime CountedAt { get; private set; }
        public string CountError { get; private set; }
        /// <summary>What the last count found, by dimension; null before the first.</summary>
        public Dictionary<int, Amount> Counted { get; private set; }
        volatile bool stop;

        /// <summary>Goes through a save's pieces. Everything that is read is a piece's number and size, never its land.</summary>
        public static Dictionary<int, Amount> Count(DbConnection open, System.Func<long, bool> goOn = null, int atOnce = 4000, List<long> placesOf = null, int dimension = -1)
        {
            var found = new Dictionary<int, Amount>();
            long last = long.MinValue, all = 0;
            while (true)
            {
                int got = 0;
                using (DbCommand command = open.CreateCommand())
                {
                    command.CommandText = "SELECT position, length(data) FROM chunk WHERE position > " + last.ToString(System.Globalization.CultureInfo.InvariantCulture) + " ORDER BY position LIMIT " + atOnce;
                    using DbDataReader reader = command.ExecuteReader();
                    while (reader.Read())
                    {
                        last = reader.GetInt64(0);
                        got++;
                        int d = DimensionOf(last);
                        if (!found.TryGetValue(d, out Amount a)) found[d] = a = new Amount();
                        a.Pieces++;
                        if (!reader.IsDBNull(1)) a.Bytes += reader.GetInt64(1);
                        if (d == dimension) placesOf?.Add(last);
                    }
                }
                all += got;
                if (got < atOnce) return found;
                if (goOn != null && !goOn(all)) throw new OperationCanceledException();
            }
        }

        /// <summary>The game's own store of the world: found by name, so a game version that keeps it elsewhere only means nothing is counted.</summary>
        object Store()
        {
            object thread = TickListeners.Get(sapi.World, "chunkThread");
            return TickListeners.Get(thread, "gameDatabase") ?? throw new InvalidOperationException("the world's store isn't where it was in this version of the game");
        }

        /// <summary>What the game reads its worlds with.</summary>
        internal static Type ConnectionType(ICoreServerAPI sapi) =>
            (TickListeners.Get(TickListeners.Get(TickListeners.Get(TickListeners.Get(sapi.World, "chunkThread"), "gameDatabase"), "conn"), "sqliteConn") ?? throw new InvalidOperationException("the world's store isn't what it was in this version of the game")).GetType();

        /// <summary>A second connection to a save file, for reading only, made of the same parts the game's own is.</summary>
        DbConnection OpenToRead(string file)
        {
            var made = (DbConnection)Activator.CreateInstance(ConnectionType(sapi));
            made.ConnectionString = new DbConnectionStringBuilder { { "Data Source", file }, { "Mode", "ReadOnly" }, { "Pooling", "false" } }.ToString();
            made.Open();
            return made;
        }

        public string SaveFile
        {
            get
            {
                object store = Store();
                return store.GetType().GetProperty("DatabaseFilename")?.GetValue(store) as string ?? throw new InvalidOperationException("the save's file isn't known");
            }
        }

        static long Size(string file)
        {
            long size = 0;
            foreach (string f in new[] { file, file + "-wal" }) try { if (File.Exists(f)) size += new FileInfo(f).Length; } catch { }
            return size;
        }

        public long SaveSize { get { try { return Size(SaveFile); } catch { return 0; } } }

        /// <summary>Starts a count, unless one is going on.</summary>
        public void StartCount(Action then = null)
        {
            if (Counting) return;
            Counting = true;
            CountedSoFar = 0;
            stop = false;
            string file;
            try { file = SaveFile; }
            catch (Exception e) { CountError = e.Message; Counting = false; return; }
            var thread = new Thread(() =>
            {
                try
                {
                    using DbConnection open = OpenToRead(file);
                    var found = Count(open, all => { CountedSoFar = all; Thread.Sleep(15); return !stop; });
                    Counted = found;
                    CountedAt = DateTime.Now;
                    CountError = null;
                }
                catch (OperationCanceledException) { }
                catch (Exception e) { CountError = e.GetType().Name + ": " + e.Message; }
                finally { Counting = false; }
                if (then != null && !stop) sapi.Event.EnqueueMainThreadTask(then, "vintagedoctor-savedland");
            }) { IsBackground = true, Name = "vintagedoctor-savedland", Priority = ThreadPriority.BelowNormal };
            thread.Start();
        }

        public void Dispose() => stop = true;

        // ---------------------------------------------------------------- clearing

        public Stage Now { get; private set; }
        /// <summary>The dimension that is being cleared, or was last.</summary>
        public int Clearing { get; private set; }
        public int Cleared { get; private set; }
        public int ToClear { get; private set; }
        public string Copy { get; private set; }
        /// <summary>Why it was called off (a text's key and what goes into it), or null.</summary>
        public (string key, object[] with)? Why { get; private set; }
        public bool Busy => Now == Stage.CopyingSave || Now == Stage.Clearing;

        readonly Dictionary<int, (string code, long until)> asked = new Dictionary<int, (string, long)>();
        public const long AskedForMs = 5 * 60000;

        /// <summary>The first press: what the second one has to bring.</summary>
        public string Ask(int dimension)
        {
            string code = new Random().Next(1000, 9999).ToString(System.Globalization.CultureInfo.InvariantCulture);
            asked[dimension] = (code, Environment.TickCount64 + AskedForMs);
            return code;
        }

        /// <summary>The code of a first press that still counts, or null.</summary>
        public string AskedFor(int dimension) => asked.TryGetValue(dimension, out var a) && Environment.TickCount64 < a.until ? a.code : null;

        /// <summary>Why a dimension's land can't be cleared, as a text's key and its values; null: it can.</summary>
        public (string key, object[] with)? Refusal(int dimension, bool freshly = true)
        {
            if (dimension < 0 || dimension >= Numbers || DimensionUse.IsGames(dimension)) return ("fix-clearland-games", new object[] { dimension });
            DimensionClaim whose = claims().FirstOrDefault(c => c.Dimension == dimension);
            if (whose != null) return ("fix-clearland-claimed", new object[] { dimension, whose.ModId });
            // (a number too high for the save lands on this one: its land is somebody's too)
            whose = claims().FirstOrDefault(c => c.Dimension >= Numbers && c.Dimension % Numbers == dimension);
            if (whose != null) return ("fix-clearland-claimed", new object[] { dimension, whose.ModId });
            var quiet = silent();
            if (quiet.Count > 0) return ("fix-clearland-silent", new object[] { dimension, string.Join(", ", quiet) });
            if (freshly) DimensionUse.InUse(sapi, true);
            if (DimensionUse.SeenSinceStart(dimension)) return ("fix-clearland-used", new object[] { dimension });
            return null;
        }

        void Fail(string key, params object[] with)
        {
            Now = Stage.Failed;
            Why = (key, with);
            sapi.Logger.Warning("[vintagedoctor] Dimension {0}'s land was not cleared, or not all of it ({1} of {2} pieces): {3} {4}", Clearing, Cleared, ToClear, key, string.Join(", ", with));
        }

        /// <summary>The second press. Null when it has begun, else why not.</summary>
        public (string key, object[] with)? Clear(int dimension, string code)
        {
            if (Busy) return ("fix-clearland-busy", new object[] { Clearing });
            if (code == null || AskedFor(dimension) != code) return ("fix-clearland-askagain", new object[] { dimension });
            var no = Refusal(dimension);
            if (no != null) return no;
            object store, thread;
            string file, copy, name;
            FieldInfo busyMark;
            MethodInfo makeCopy;
            try
            {
                if (sapi.Server.Config.HostedMode) return ("fix-clearland-hosted", Array.Empty<object>());
                store = Store();
                thread = TickListeners.Get(sapi.World, "chunkThread");
                file = SaveFile;
                busyMark = TickListeners.Field(thread.GetType(), "BackupInProgress");
                makeCopy = store.GetType().GetMethod("CreateBackup", new[] { typeof(string) });
                if (busyMark == null || makeCopy == null || Delete(store, null) == null) return ("fix-clearland-version", Array.Empty<object>());
                if ((bool)busyMark.GetValue(thread)) return ("fix-clearland-copying", Array.Empty<object>());
                Directory.CreateDirectory(GamePaths.Backups);
                name = Path.GetFileNameWithoutExtension(file) + "-before-clearing-dimension-" + dimension + "-" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture) + ".vcdbs";
                copy = Path.Combine(GamePaths.Backups, name);
                long need = Size(file) + Size(file) / 20 + 100L * 1024 * 1024, free = new DriveInfo(Path.GetFullPath(GamePaths.Backups)).AvailableFreeSpace;
                if (free < need) return ("fix-clearland-room", new object[] { DoctorBytes(need), DoctorBytes(free) });
            }
            catch (Exception e) { return ("fix-clearland-nocopy", new object[] { e.GetType().Name + ": " + e.Message }); }

            asked.Remove(dimension);
            Clearing = dimension;
            Cleared = ToClear = 0;
            Copy = name;
            Why = null;
            Now = Stage.CopyingSave;
            sapi.Logger.Notification("[vintagedoctor] Clearing dimension {0}'s land was asked for. First a copy of the save: Backups/{1}", dimension, name);
            busyMark.SetValue(thread, true);
            Task.Run(() =>
            {
                string wrong = null;
                var places = new List<long>();
                Dictionary<int, Amount> before = null;
                try
                {
                    makeCopy.Invoke(store, new object[] { name });
                    using (DbConnection live = OpenToRead(file)) before = Count(live, null, 4000, places, dimension);
                    if (!File.Exists(copy)) throw new IOException("the copy isn't there");
                    using DbConnection made = OpenToRead(copy);
                    var inCopy = Count(made);
                    // Every dimension's land has to be in the copy, not only this one's. (Land may have been added since it was made.)
                    foreach (var kv in inCopy) if (!before.TryGetValue(kv.Key, out Amount a) || a.Pieces < kv.Value.Pieces) throw new InvalidDataException("the copy and the save differ in dimension " + kv.Key);
                    if (!inCopy.TryGetValue(dimension, out Amount mine) || mine.Pieces != places.Count) throw new InvalidDataException("the copy has " + (mine?.Pieces ?? 0) + " of dimension " + dimension + "'s " + places.Count + " pieces");
                    if (before.TryGetValue(0, out Amount world) && (!inCopy.TryGetValue(0, out Amount its) || its.Pieces < world.Pieces * 0.9)) throw new InvalidDataException("much of the world's land isn't in the copy");
                    using DbCommand check = made.CreateCommand();
                    check.CommandText = "SELECT count(*) FROM gamedata";
                    if (Convert.ToInt64(check.ExecuteScalar()) < 1) throw new InvalidDataException("the copy lacks the world's own data");
                }
                catch (Exception e) { e = (e as TargetInvocationException)?.InnerException ?? e; wrong = e.GetType().Name + ": " + e.Message; }
                sapi.Event.EnqueueMainThreadTask(() =>
                {
                    busyMark.SetValue(thread, false);
                    if (wrong != null) { Fail("fix-clearland-nocopy", wrong); return; }
                    ToClear = places.Count;
                    Now = Stage.Clearing;
                    Remove(store, dimension, places);
                }, "vintagedoctor-clearland");
            });
            return null;
        }

        static string DoctorBytes(long bytes) => (bytes / 1024.0 / 1024 / 1024).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " GB";

        /// <summary>The game's way of taking pieces out of its store: what to call, and the list of places it wants, made from their numbers.</summary>
        static Action Delete(object store, IEnumerable<long> positions)
        {
            MethodInfo delete = store.GetType().GetMethods().FirstOrDefault(m => m.Name == "DeleteChunks" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsGenericType);
            Type place = delete?.GetParameters()[0].ParameterType.GetGenericArguments()[0];
            ConstructorInfo make = place?.GetConstructor(new[] { typeof(int), typeof(int), typeof(int), typeof(int) });
            MethodInfo number = place?.GetMethod("ToChunkIndex", Type.EmptyTypes);
            if (make == null || number == null) return null;
            if (positions == null) return () => { };
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(place));
            foreach (long p in positions)
            {
                object one = make.Invoke(new object[] { (int)(p & 4194303), (int)(p >> 54 & 511), (int)(p >> 27 & 4194303), DimensionOf(p) });
                // (the way there and back again, or nothing is touched)
                if ((long)(ulong)number.Invoke(one, null) != p) throw new InvalidDataException("a piece's place was misread");
                list.Add(one);
            }
            return () => delete.Invoke(store, new object[] { list });
        }

        void Remove(object store, int dimension, List<long> places)
        {
            const string Writer = "chunkdbthread";
            const int AtOnce = 100, SliceMs = 100;
            int next = 0, misses = 0;
            long listener = 0;
            void End() => sapi.Event.UnregisterGameTickListener(listener);
            listener = sapi.Event.RegisterGameTickListener(_ =>
            {
                bool paused = false;
                try
                {
                    var no = Refusal(dimension);
                    if (no != null) { End(); Fail(no.Value.key, no.Value.with); return; }
                    paused = sapi.Server.PauseThread(Writer, 1000);
                    if (!paused) { if (++misses >= 20) { End(); Fail("fix-clearland-stuck"); } return; }
                    long until = Environment.TickCount64 + SliceMs;
                    while (next < places.Count && Environment.TickCount64 < until)
                    {
                        List<long> some = places.GetRange(next, Math.Min(AtOnce, places.Count - next));
                        if (some.Any(p => DimensionOf(p) != dimension)) throw new InvalidDataException("a piece of another dimension was in the list");
                        Delete(store, some)();
                        next += some.Count;
                        Cleared = next;
                    }
                    if (next < places.Count) return;
                    End();
                    Now = Stage.Done;
                    sapi.Logger.Notification("[vintagedoctor] Dimension {0}'s land was cleared from the save: {1} pieces. The copy from before: Backups/{2}", dimension, next, Copy);
                    StartCount();
                }
                catch (Exception e)
                {
                    e = (e as TargetInvocationException)?.InnerException ?? e;
                    End();
                    Fail("fix-clearland-error", e.GetType().Name + ": " + e.Message);
                }
                finally { sapi.Server.ResumeThread(Writer); }
            }, 400);
        }
    }
}
