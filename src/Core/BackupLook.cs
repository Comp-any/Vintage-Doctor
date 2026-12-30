using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>
    /// The newest copy of this world (1.22.0): whether it opens, whether all of it is there, and how old it is beside how often copies were made before. It looks in the two folders the game puts copies in, on a
    /// thread of its own, and only reads: the copy is opened as a file nobody changes, so nothing is made next to it either. The world that is being played is never touched.
    /// </summary>
    public sealed class BackupLook
    {
        public enum State { NotLooked, None, Whole, Opens, Broken }

        public sealed class Result
        {
            public State State;
            public string Name;
            public DateTime Made;
            public long Bytes;
            /// <summary>What is wrong with it (a text's key and what goes into it).</summary>
            public (string key, object[] with)? Wrong;
            /// <summary>How many copies there are, and the usual time from one to the next; null: too few to tell.</summary>
            public int Copies;
            public TimeSpan? Every;
            /// <summary>Older than it would be if copies were made as before.</summary>
            public bool Late;
        }

        /// <summary>Up to this size a copy is read to its end without being asked; a larger one only opened.</summary>
        public const long ReadWhole = 1024L * 1024 * 1024;
        static readonly byte[] Head = Encoding.ASCII.GetBytes("SQLite format 3\0");

        readonly ICoreServerAPI sapi;
        readonly System.Func<string> saveFile;
        public Result Last { get; private set; } = new Result();
        public bool Looking { get; private set; }

        public BackupLook(ICoreServerAPI sapi, System.Func<string> saveFile) { this.sapi = sapi; this.saveFile = saveFile; }

        static readonly System.Text.RegularExpressions.Regex Dated = new System.Text.RegularExpressions.Regex(@"^(?:-bkp)?-\d{4}-\d\d-\d\d", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        /// <summary>The copies of a world in some folders, the newest first: the game names them after the world, with the date behind. The doctor's own (made before it clears land) are copies too.</summary>
        public static List<FileInfo> CopiesOf(string save, IEnumerable<string> folders)
        {
            string world = Path.GetFileNameWithoutExtension(save);
            var found = new List<FileInfo>();
            foreach (string folder in folders)
            {
                if (!Directory.Exists(folder)) continue;
                foreach (FileInfo f in new DirectoryInfo(folder).GetFiles("*.vcdbs"))
                {
                    if (!f.Name.StartsWith(world, StringComparison.OrdinalIgnoreCase)) continue;
                    string rest = Path.GetFileNameWithoutExtension(f.Name).Substring(world.Length);
                    // ("my world" and "my world 2" are two worlds)
                    if (Dated.IsMatch(rest) || rest.StartsWith("-before-clearing-dimension-", StringComparison.Ordinal)) found.Add(f);
                }
            }
            return found.OrderByDescending(f => f.LastWriteTimeUtc).ToList();
        }

        /// <summary>The usual time between copies, from the last ones; null with fewer than four, or when they come in no order at all.</summary>
        public static TimeSpan? Habit(IList<DateTime> newestFirst)
        {
            if (newestFirst.Count < 4) return null;
            var gaps = newestFirst.Zip(newestFirst.Skip(1), (a, b) => a - b).Take(12).OrderBy(g => g).ToList();
            TimeSpan usual = gaps[gaps.Count / 2];
            // A habit is something most of them keep to: made by hand now and then, they don't have one.
            if (usual < TimeSpan.FromMinutes(5) || gaps.Count(g => g.Ticks > usual.Ticks / 2 && g.Ticks < usual.Ticks * 2) * 3 < gaps.Count * 2) return null;
            return usual;
        }

        /// <summary>Whether a copy is overdue: several times the usual wait is over, and this server alone ran long enough for one that should have been made.</summary>
        public static bool IsLate(TimeSpan age, TimeSpan? every, TimeSpan up) => every is { } usual && age.Ticks > usual.Ticks * 4 && up.Ticks > usual.Ticks * 2;

        /// <summary>Looks at the newest copy, unless that is being done. thorough: a large one is read to its end too.</summary>
        public void Start(bool thorough, Action then = null)
        {
            if (Looking) return;
            Looking = true;
            string save;
            Type connection;
            var up = TimeSpan.FromMilliseconds(sapi.World.ElapsedMilliseconds);
            try
            {
                save = saveFile();
                connection = SavedLand.ConnectionType(sapi);
            }
            catch (Exception e) { sapi.Logger.Debug("[vintagedoctor] Copies of the world can't be looked at: {0}", e.Message); Looking = false; return; }
            new Thread(() =>
            {
                try { Last = Look(save, new[] { GamePaths.Backups, GamePaths.BackupSaves }, connection, thorough, DateTime.UtcNow, up); }
                catch (Exception e) { sapi.Logger.Debug("[vintagedoctor] Copies of the world couldn't be looked at: {0}", e.Message); }
                finally { Looking = false; }
                if (then != null) sapi.Event.EnqueueMainThreadTask(then, "vintagedoctor-backup");
            }) { IsBackground = true, Name = "vintagedoctor-backup", Priority = ThreadPriority.Lowest }.Start();
        }

        public static Result Look(string save, IEnumerable<string> folders, Type connection, bool thorough, DateTime nowUtc, TimeSpan up)
        {
            // (one that was written to a moment ago may still be being made)
            List<FileInfo> copies = CopiesOf(save, folders).Where(f => nowUtc - f.LastWriteTimeUtc > TimeSpan.FromMinutes(2)).ToList();
            if (copies.Count == 0) return new Result { State = State.None };
            FileInfo newest = copies[0];
            var r = new Result { Name = newest.Name, Made = newest.LastWriteTime, Bytes = newest.Length, Copies = copies.Count };
            r.Every = Habit(copies.Where(f => f.Name.IndexOf("-before-clearing-", StringComparison.Ordinal) < 0).Select(f => f.LastWriteTimeUtc).ToList());
            r.Late = IsLate(nowUtc - newest.LastWriteTimeUtc, r.Every, up);
            r.Wrong = WhatIsWrong(newest.FullName, connection, thorough || newest.Length <= ReadWhole);
            r.State = r.Wrong != null ? State.Broken : thorough || newest.Length <= ReadWhole ? State.Whole : State.Opens;
            return r;
        }

        /// <summary>What is wrong with a copy; null: nothing was found. all: every page of it is read and followed, which takes a while for a large one.</summary>
        public static (string key, object[] with)? WhatIsWrong(string file, Type connection, bool all)
        {
            long length = new FileInfo(file).Length;
            if (length == 0) return ("backup-empty", Array.Empty<object>());
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var start = new byte[100];
                int got = 0, n;
                while (got < 100 && (n = stream.Read(start, got, 100 - got)) > 0) got += n;
                if (got < 100 || !start.Take(16).SequenceEqual(Head)) return ("backup-notaworld", Array.Empty<object>());
                // Its own first lines say how long it should be: a copy that was cut off is shorter.
                long page = start[16] << 8 | start[17], pages = (long)start[28] << 24 | (long)start[29] << 16 | (long)start[30] << 8 | start[31];
                if (page == 1) page = 65536;
                bool lengthIsGood = Enumerable.Range(0, 4).All(i => start[24 + i] == start[92 + i]);
                if (lengthIsGood && pages > 0 && length < page * pages) return ("backup-cutoff", new object[] { Mb(length), Mb(page * pages) });
            }
            try
            {
                using var open = (DbConnection)Activator.CreateInstance(connection);
                open.ConnectionString = new DbConnectionStringBuilder { { "Data Source", new Uri(Path.GetFullPath(file)).AbsoluteUri + "?immutable=1" }, { "Mode", "ReadOnly" }, { "Pooling", "false" } }.ToString();
                open.Open();
                object Ask(string what) { using DbCommand c = open.CreateCommand(); c.CommandText = what; c.CommandTimeout = 0; return c.ExecuteScalar(); }
                foreach (string part in new[] { "gamedata", "chunk", "mapchunk" })
                    if (Convert.ToInt64(Ask("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='" + part + "'")) == 0) return ("backup-nopart", new object[] { part });
                if (Ask("SELECT 1 FROM gamedata LIMIT 1") == null) return ("backup-nogame", Array.Empty<object>());
                if (!all) return null;
                string said = Ask("PRAGMA quick_check(1)") as string;
                return said == "ok" ? null : ("backup-damaged", new object[] { LogScan.Shorten(said ?? "?", 160) });
            }
            catch (DbException e) { return ("backup-damaged", new object[] { LogScan.Shorten(e.Message, 160) }); }
        }

        static string Mb(long bytes) => (bytes / 1048576.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
    }
}
