using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace VintageDoctor
{
    /// <summary>
    /// Where the blocks of mods that are gone stand (1.22.0), in the land that is loaded: how many of each, and the nearest. The game names what is missing itself; this only counts. A few milliseconds a tick, and it changes nothing.
    /// </summary>
    public sealed class LeftBlocks
    {
        public sealed class Kind
        {
            public Block Block;
            public int Count;
            public BlockPos Nearest;
            internal double Far = double.MaxValue;
        }

        public const int BudgetMs = 4;
        readonly ICoreServerAPI sapi;
        public bool Running { get; private set; }
        public List<Kind> Found { get; private set; }
        public DateTime At { get; private set; }
        /// <summary>Pieces of land looked through.</summary>
        public int Pieces { get; private set; }

        public LeftBlocks(ICoreServerAPI sapi) => this.sapi = sapi;

        /// <summary>from: what "nearest" is counted from. which: other blocks than those whose mod is gone.</summary>
        public void Start(BlockPos from, Action then, System.Func<Block, bool> which = null)
        {
            if (Running) return;
            List<Block> gone = sapi.World.Blocks.Where(b => b != null && b.Id != 0 && (which?.Invoke(b) ?? b.IsMissing)).ToList();
            Running = true;
            Pieces = 0;
            var kinds = new Dictionary<int, Kind>();
            var todo = new Queue<long>(gone.Count == 0 ? new long[0] : sapi.WorldManager.AllLoadedChunks.Keys.ToArray());
            var is_ = new bool[sapi.World.Blocks.Count];
            foreach (Block b in gone) if (b.Id < is_.Length) is_[b.Id] = true;
            long id = 0;
            id = sapi.Event.RegisterGameTickListener(_ =>
            {
                var watch = Stopwatch.StartNew();
                while (todo.Count > 0 && watch.ElapsedMilliseconds < BudgetMs)
                {
                    long piece = todo.Dequeue();
                    try { Look(piece, gone, is_, from, kinds); }
                    catch (Exception e) { sapi.Logger.Debug("[vintagedoctor] A piece of land couldn't be looked through: {0}", e.Message); }
                    Pieces++;
                }
                if (todo.Count > 0) return;
                sapi.Event.UnregisterGameTickListener(id);
                Found = kinds.Values.OrderByDescending(k => k.Count).ToList();
                At = DateTime.Now;
                Running = false;
                then?.Invoke();
            }, 20);
        }

        void Look(long piece, List<Block> gone, bool[] is_, BlockPos from, Dictionary<int, Kind> kinds)
        {
            IServerChunk chunk = sapi.WorldManager.GetChunk(piece);
            if (chunk == null || chunk.Disposed) return;
            chunk.Unpack_ReadOnly();
            IChunkBlocks data = chunk.Data;
            // (each piece has a list of the blocks in it: most needn't be gone through)
            if (data == null || !gone.Any(b => data.ContainsBlock(b.Id))) return;
            const int size = GlobalConstants.ChunkSize;
            BlockPos corner = CornerOf(sapi, piece);
            chunk.AcquireBlockReadLock();
            try
            {
                for (int i = 0; i < size * size * size; i++)
                {
                    int block = data.GetBlockIdUnsafe(i);
                    if (block <= 0 || block >= is_.Length || !is_[block]) continue;
                    if (!kinds.TryGetValue(block, out Kind kind)) kinds[block] = kind = new Kind { Block = sapi.World.Blocks[block] };
                    kind.Count++;
                    int x = corner.X + i % size, y = corner.Y + i / (size * size), z = corner.Z + i / size % size;
                    // (another dimension is further away than anything)
                    double far = Math.Pow(x - from.X, 2) + Math.Pow(y - from.Y, 2) + Math.Pow(z - from.Z, 2) + (corner.dimension == from.dimension ? 0 : 1e15);
                    if (far >= kind.Far) continue;
                    kind.Far = far;
                    kind.Nearest = new BlockPos(x, y, z, corner.dimension);
                }
            }
            finally { chunk.ReleaseBlockReadLock(); }
        }

        /// <summary>The lowest corner of a piece of land, from its number in the server's list.</summary>
        public static BlockPos CornerOf(ICoreServerAPI sapi, long piece)
        {
            long row = sapi.WorldManager.ChunkIndex3D(0, 0, 1), layer = sapi.WorldManager.ChunkIndex3D(0, 1, 0);
            const int size = GlobalConstants.ChunkSize;
            long y = piece / layer, rest = piece % layer;
            return new BlockPos((int)(rest % row) * size, (int)(y % GlobalConstants.DimensionSizeInChunks) * size, (int)(rest / row) * size, (int)(y / GlobalConstants.DimensionSizeInChunks));
        }
    }
}
