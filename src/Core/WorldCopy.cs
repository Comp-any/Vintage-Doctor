using System;
using System.Data.Common;
using System.Globalization;
using System.IO;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>A whole copy of the world that is being opened (1.23.0), made before any of its land is loaded, and calling the opening off when none can be made.</summary>
    public static class WorldCopy
    {
        /// <summary>For the test on a real server: a copy that can't be made.</summary>
        internal static string FailFor => Environment.GetEnvironmentVariable("VINTAGEDOCTOR_TEST_NOCOPY");

        /// <summary>The world's file, before the game says it itself.</summary>
        public static string SaveFile(ICoreServerAPI sapi)
        {
            object store = TickListeners.Get(TickListeners.Get(sapi.World, "chunkThread"), "gameDatabase");
            string file = store?.GetType().GetProperty("DatabaseFilename")?.GetValue(store) as string;
            return !string.IsNullOrEmpty(file) ? file : sapi.WorldManager.CurrentWorldFilepath;
        }

        /// <summary>The world was made just now: there is nothing in it to lose.</summary>
        public static bool IsNew(ICoreServerAPI sapi) { try { return sapi.WorldManager.SaveGame.IsNew; } catch { return false; } }

        /// <summary>
        /// Makes the copy and reads it to its end. Returns its name; error says why there is none. The game's own connection isn't used: a second one, for reading only, writes out all of the world as it stood
        /// at one moment.
        /// </summary>
        public static string Make(ICoreServerAPI sapi, string save, string why, out string error)
        {
            error = null;
            string copy = null;
            try
            {
                if (FailFor != null) throw new IOException(FailFor);
                long size = new FileInfo(save).Length;
                if (File.Exists(save + "-wal")) size += new FileInfo(save + "-wal").Length;
                Directory.CreateDirectory(GamePaths.Backups);
                long free = new DriveInfo(Path.GetFullPath(GamePaths.Backups)).AvailableFreeSpace;
                if (free < size + size / 4 + 200L * 1024 * 1024) throw new IOException("not enough room on the disk: " + free / 1048576 + " MB free, the world has " + size / 1048576 + " MB");
                Type type = SavedLand.ConnectionType(sapi);
                copy = Path.Combine(GamePaths.Backups, Path.GetFileNameWithoutExtension(save) + "-" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + "-" + why + ".vcdbs");
                using (var open = (DbConnection)Activator.CreateInstance(type))
                {
                    open.ConnectionString = new DbConnectionStringBuilder { { "Data Source", save }, { "Mode", "ReadOnly" }, { "Pooling", "false" } }.ToString();
                    open.Open();
                    using DbCommand c = open.CreateCommand();
                    c.CommandTimeout = 0;
                    c.CommandText = "VACUUM INTO '" + copy.Replace("'", "''") + "'";
                    c.ExecuteNonQuery();
                }
                var wrong = BackupLook.WhatIsWrong(copy, type, true);
                if (wrong != null) throw new IOException("the copy is no good: " + wrong.Value.key + " " + string.Join(" ", wrong.Value.with));
                return Path.GetFileName(copy);
            }
            catch (Exception e)
            {
                error = e.Message;
                try { if (copy != null && File.Exists(copy)) File.Delete(copy); } catch { }
                return null;
            }
        }

        /// <summary>
        /// Has the server stop before any land is loaded, and without saving, as soon as it can be stopped at all: a start that must not go on. If the game doesn't have that way of stopping any more, the usual one.
        /// </summary>
        public static void CallOff(ICoreServerAPI sapi, string reason)
        {
            sapi.Event.ServerRunPhase(EnumServerRunPhase.ModsAndConfigReady, () =>
            {
                sapi.Logger.Error("[vintagedoctor] {0}", reason);
                try
                {
                    MethodInfo stop = null;
                    foreach (MethodInfo m in sapi.World.GetType().GetMethods()) if (m.Name == "Stop" && m.GetParameters().Length == 4 && m.GetParameters()[1].ParameterType.IsEnum) stop = m;
                    Type mode = stop.GetParameters()[1].ParameterType;
                    stop.Invoke(sapi.World, new[] { reason, Enum.Parse(mode, "HardExit"), null, (object)EnumLogType.Notification });
                }
                catch (Exception e)
                {
                    sapi.Logger.Error("[vintagedoctor] The quick way to stop didn't work ({0}); the usual one then.", e.GetBaseException().Message);
                    sapi.Server.ShutDown();
                }
            });
        }
    }
}
