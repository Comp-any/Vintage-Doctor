using System;
using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

// The home of this file is the pack "dimensions" of the author's shared mod code: change it there, then bring it here again.
namespace VintageDoctor;

/// <summary>
/// Whoever writes light into a piece of land himself (chunk.Lighting, FullRelight) does it through here. The game works out the light of placed and taken blocks on a thread of its
/// own, and nothing keeps two writers apart. When both give the same piece a brightness it hasn't had yet, both take the same place in its list of brightnesses and both count it.
/// Most times that only leaves a few blocks with the other writer's brightness. When the place was the last one the store has room for (the 2nd, 4th, 8th ... 64th), the list is one
/// longer than the store, and the server stops when the piece is packed, 15 seconds later or at the next save, which is lost too
/// ("Compressing light mismatch: paletteCount 65, databits 6", seen 30 December 2026).
///
/// So: the game's light thread takes its work from a queue, one piece at a time, and takes each piece under a lock. <see cref="Write"/> waits until the queue is empty and the last
/// piece is done (a piece of work that does nothing is put at the end; once it has been taken, all before it is done), then holds that lock while the caller writes: the thread can't
/// take new work until the caller is finished, whoever asks for it meanwhile. Blocks the caller sets inside are lit afterwards.
/// </summary>
public static class LightTurn
{
    static ICoreServerAPI of;
    static object queue, gate, nothing;
    static PropertyInfo count;
    static MethodInfo enqueue;
    static FieldInfo version;
    static int seen = -1;
    static bool known;

    /// <summary>Why the queue can't be looked at in this version of the game, or null.</summary>
    public static string Problem { get; private set; }
    /// <summary>How often the turn did not come within the time given.</summary>
    public static int Late { get; private set; }
    /// <summary>How often the game's thread had to be waited for (the other times it was resting and the turn cost nothing).</summary>
    public static int Waited { get; private set; }

    /// <summary>
    /// Runs write while nobody else writes light: the game's light thread has finished what it had and can't begin anything until write returns. On the main thread. True: write was run.
    /// False: the light thread was busy for the whole time given; nothing was written, ask again at a later tick (don't wait long, wait often: a long wait holds the whole server).
    /// write may set blocks; their light is worked out after it returns. Keep it short (the light of a column, not of a region): whoever sets a block on another thread waits as long.
    /// Costs nothing when no light was changed since the last time, otherwise some 10 ms. If the game's queue can't be found (see Problem), write is run without any waiting.
    /// </summary>
    public static bool Write(ICoreServerAPI sapi, Action write, int maxMs = 30)
    {
        if (!Find(sapi)) { write(); return true; }
        // Inside another Write of ours: the turn is ours already
        if (Monitor.IsEntered(gate)) { write(); return true; }
        Stopwatch watch = null;
        // What the queue's counter of changes has to show once everything that waits now has been taken and nothing else has come
        int expect = 0;
        bool asked = false;
        while (true)
        {
            lock (gate)
            {
                int waiting = Waiting;
                bool resting;
                if (version == null) resting = asked && waiting == 0;                  // can't tell who else came: as good as it gets
                else
                {
                    int now = (int)version.GetValue(queue);
                    // Nothing was put in or taken out since the thread was last seen resting; or all that waited when we asked has been taken, our own piece last
                    resting = waiting == 0 && ((known && now == seen) || (asked && now == expect));
                    if (resting) { seen = now; known = true; }
                }
                if (resting)
                {
                    write();
                    return true;
                }
                if (waiting == 0 || !asked)
                {
                    // (empty, and yet not as we left it: somebody else's work came after ours and may still be worked on. Ask again.)
                    enqueue.Invoke(queue, new[] { nothing });
                    asked = true;
                    if (version != null) expect = (int)version.GetValue(queue) + Waiting;
                    if (watch == null) { watch = Stopwatch.StartNew(); Waited++; }
                }
            }
            if (watch.ElapsedMilliseconds >= maxMs) { Late++; return false; }
            Thread.Sleep(1);
        }
    }

    /// <summary>
    /// The older way: true when the game's light thread is done, and then the caller writes. It only holds as long as nobody sets a block before the writing is over, the caller
    /// included, and nothing keeps another thread from doing so. Use <see cref="Write"/>.
    /// </summary>
    public static bool Mine(ICoreServerAPI sapi, int maxMs = 30) => Write(sapi, () => { }, maxMs);

    /// <summary>How many pieces of work wait for the light thread.</summary>
    static int Waiting => (int)count.GetValue(queue);

    static bool Find(ICoreServerAPI sapi)
    {
        if (ReferenceEquals(of, sapi)) return Problem == null;
        of = sapi;
        seen = -1;
        known = false;
        Problem = null;
        try
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            object map = sapi.World.GetType().GetField("WorldMap", any)?.GetValue(sapi.World) ?? throw new Exception("no map");
            queue = map.GetType().GetField("LightingTasks", any)?.GetValue(map) ?? throw new Exception("no queue");
            gate = map.GetType().GetField("LightingTasksLock", any)?.GetValue(map) ?? throw new Exception("no lock");
            if (queue is not ICollection) throw new Exception("the queue is of another kind");
            count = queue.GetType().GetProperty("Count") ?? throw new Exception("no count");
            enqueue = queue.GetType().GetMethod("Enqueue") ?? throw new Exception("no way in");
            version = queue.GetType().GetField("_version", any);          // without it every turn is waited for
            var task = queue.GetType().GetGenericArguments()[0];
            nothing = Activator.CreateInstance(task);
            // A place outside the world: the light thread takes the task and passes over it.
            (task.GetField("pos", any) ?? throw new Exception("no place")).SetValue(nothing, new BlockPos(-1, -1, -1, 0));
        }
        catch (Exception e)
        {
            Problem = e.Message;
            sapi.Logger.Warning("[vintagedoctor] " + "the game's light thread can't be looked at in this version ({0}); light is written without waiting for it", e.Message);
        }
        return Problem == null;
    }
}
