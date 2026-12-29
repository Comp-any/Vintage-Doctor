using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>
    /// A player in a dimension nobody looks after any more (1.20.0): the mod it was made by is gone. Some dimension mods
    /// write the way home into the player's own saved data when the player goes in, in a plain layout anybody may read:
    /// under "dimensions:wayhome" a tree of v (int, 1), dim (int), mod (string: its id), place (string), homeDim (int),
    /// x, y, z (double), yaw (float), at (string: when).
    /// </summary>
    public static class Stranded
    {
        public const string NoteKey = "dimensions:wayhome";

        public sealed class Note
        {
            public int Dimension, HomeDimension;
            public string Mod, Place, At;
            public double X, Y, Z;
            public float Yaw;
        }

        public static Note Read(byte[] raw)
        {
            if (raw == null || raw.Length == 0) return null;
            try
            {
                var tree = new TreeAttribute();
                tree.FromBytes(raw);
                if (tree.GetInt("v") < 1 || !tree.HasAttribute("x")) return null;
                return new Note
                {
                    Dimension = tree.GetInt("dim"), Mod = tree.GetString("mod"), Place = tree.GetString("place"), HomeDimension = tree.GetInt("homeDim"),
                    X = tree.GetDouble("x"), Y = tree.GetDouble("y"), Z = tree.GetDouble("z"), Yaw = tree.GetFloat("yaw"), At = tree.GetString("at")
                };
            }
            catch { return null; }
        }

        /// <summary>
        /// Whether somebody in this dimension is stranded. By the note: its mod isn't loaded. Without one that is about this
        /// dimension: no mod says the dimension is its own, and there is no land where they are.
        /// </summary>
        public static bool Judge(int dimension, Note note, System.Func<string, bool> loaded, bool claimed, bool land)
        {
            if (DimensionUse.IsGames(dimension) || claimed) return false;
            if (note != null && note.Dimension == dimension && !string.IsNullOrEmpty(note.Mod)) return !loaded(note.Mod);
            return !land;
        }

        /// <summary>Where the note's way home leads, if that is a place of the normal world on this map; else null.</summary>
        public static Vec3d Home(Note note, int dimension, int sizeX, int sizeY, int sizeZ) =>
            note == null || note.Dimension != dimension || note.HomeDimension != 0 || double.IsNaN(note.X + note.Y + note.Z)
            || note.X < 1 || note.Z < 1 || note.X >= sizeX - 1 || note.Z >= sizeZ - 1 || note.Y < 1 || note.Y >= sizeY ? null : new Vec3d(note.X, note.Y, note.Z);
    }

    public static partial class Checks
    {
        public const string FixBringHome = "doctor:bring-home";

        static byte[] NoteOf(IServerPlayer p) { try { return p.GetModdata(Stranded.NoteKey); } catch { return null; } }

        static bool LandAt(ICoreServerAPI sapi, IServerPlayer p)
        {
            try { return sapi.World.BlockAccessor.GetChunkAtBlockPos(p.Entity.Pos.AsBlockPos) != null; } catch { return true; }
        }

        static bool IsStranded(ICoreServerAPI sapi, IServerPlayer p, List<DimensionClaim> claims, out Stranded.Note note)
        {
            note = null;
            if (p?.Entity == null || p.ConnectionState != EnumClientState.Playing) return false;
            int dim = p.Entity.Pos.Dimension;
            if (dim == 0) return false;
            note = Stranded.Read(NoteOf(p));
            return Stranded.Judge(dim, note, id => sapi.ModLoader.IsModEnabled(id), claims.Any(c => c.Dimension == dim), LandAt(sapi, p));
        }

        public static void StrandedCheck(DoctorContext x, bool full)
        {
            if (!(x.Api is ICoreServerAPI sapi)) return;
            var claims = x.Doctor.DimensionClaims();
            int found = 0;
            foreach (IServerPlayer p in (sapi.World.AllOnlinePlayers ?? new IPlayer[0]).OfType<IServerPlayer>())
            {
                if (!IsStranded(sapi, p, claims, out Stranded.Note note)) continue;
                found++;
                int dim = p.Entity.Pos.Dimension;
                bool named = note != null && note.Dimension == dim;
                x.Problem(x.T("stranded-title", p.PlayerName, dim));
                x.Detail(named ? x.T("stranded-from", string.IsNullOrEmpty(note.Place) ? note.Mod : note.Place, note.Mod) : x.T("stranded-unknown"));
                x.Explain(x.T("stranded-why"));
                Vec3d home = Stranded.Home(note, dim, sapi.WorldManager.MapSizeX, sapi.WorldManager.MapSizeY, sapi.WorldManager.MapSizeZ);
                x.Advice(home != null ? x.T("stranded-advice-home", p.PlayerName) : x.T("stranded-advice-spawn", p.PlayerName));
                x.FixButton(FixBringHome, p.PlayerUID, x.T("btn-bring-home", p.PlayerName));
            }
            if (found == 0 && Listed(x, full)) x.Ok(x.T("stranded-ok"));
        }

        /// <summary>The fix: the player back to where they went in, or to the world's spawn. The argument is a player's id or name; nothing: whoever pressed it.</summary>
        public static string FixBringHomeRun(DoctorFixContext x)
        {
            if (!(x.Api is ICoreServerAPI sapi)) return x.Failed("server only");
            string arg = (x.Argument ?? "").Trim();
            if (arg.Length == 0) arg = x.Player?.PlayerUID ?? "?";
            var p = (sapi.World.AllOnlinePlayers ?? new IPlayer[0]).OfType<IServerPlayer>().FirstOrDefault(o => o.PlayerUID == arg || string.Equals(o.PlayerName, arg, StringComparison.OrdinalIgnoreCase));
            if (p?.Entity == null) return x.Failed(x.T("fix-home-nobody", arg));
            // (looked at again: the mod may be back, or they may be out by now)
            if (!IsStranded(sapi, p, x.Doctor.DimensionClaims(), out Stranded.Note note)) return x.Failed(x.T("fix-home-fine", p.PlayerName));
            int dim = p.Entity.Pos.Dimension;
            Vec3d home = Stranded.Home(note, dim, sapi.WorldManager.MapSizeX, sapi.WorldManager.MapSizeY, sapi.WorldManager.MapSizeZ);
            Vec3d to = home ?? sapi.World.DefaultSpawnPosition.XYZ;
            // The land first: until it is there the game moves nobody
            sapi.WorldManager.LoadChunkColumnPriority((int)to.X / 32, (int)to.Z / 32, new ChunkLoadOptions
            {
                OnLoaded = () =>
                {
                    if (p.Entity == null || p.ConnectionState != EnumClientState.Playing || p.Entity.Pos.Dimension != dim) return;
                    p.Entity.ChangeDimension(0);
                    p.Entity.TeleportToDouble(to.X, to.Y, to.Z);
                    if (note != null && note.Dimension == dim) try { p.RemoveModdata(Stranded.NoteKey); } catch { }
                    sapi.Logger.Notification("[vintagedoctor] {0} was brought out of dimension {1}, to {2:0}, {3:0}, {4:0}", p.PlayerName, dim, to.X, to.Y, to.Z);
                }
            });
            return home != null ? x.T("fix-home-done", p.PlayerName) : x.T("fix-home-spawn", p.PlayerName);
        }
    }
}
