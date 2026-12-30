using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

// The home of this file is the pack "dimensions" of the author's shared mod code: change it there, then bring it here again.
namespace VintageDoctor;

/// <summary>
/// A net under <see cref="LightTurn"/>, for when two threads wrote light in one piece of land after all (another mod that doesn't ask, or the game's own threads among themselves).
/// What that leaves behind: the piece's list of brightnesses is one longer than its store has room for. Nothing shows until the piece is packed, 15 seconds after it was last used, or
/// until the next save: then the server stops ("Compressing light mismatch"), and the save is lost. In between, the next new brightness in that piece stops the server as well.
///
/// The guard looks at every piece of land that is in use, every few seconds and right before each save, and where the list doesn't fit the store it sets the list's length to what
/// fits. That is all there is to put right: the one brightness too many was written over the one before it, so a few blocks have the other writer's brightness (they had it before
/// the mending too) until light is worked out there again. Each find is written to the log with the place and the numbers.
/// One guard is enough for a server: the first mod that starts one does the work for all (some dimension mods have it too), and what it found can be read by any of them (<see cref="Finds"/>).
/// </summary>
public static class LightGuard
{
    static ICoreServerAPI of;
    static long listener;
    static FieldInfo layerField, countField, listField, bitsField;
    static Type lightType;
    /// <summary>The bits (upper half) and the list's length (lower half) of a piece's light, read in one go: this is asked of all loaded land.</summary>
    static System.Func<object, long> quick;
    /// <summary>Known to every mod that has a guard: who does the work, and what was found. Plain text in the game's shared store, as each mod has classes of its own.</summary>
    const string ByKey = "lightguard:by", FindsKey = "lightguard:finds";
    const int MostFinds = 20;
    /// <summary>In the text of a find that could not be mended.</summary>
    public const string CantMend = "in a way that can't be put right here";
    static bool atSave;
    static readonly HashSet<long> told = new HashSet<long>();

    /// <summary>Why the light of a piece of land can't be looked at in this version of the game, or null.</summary>
    public static string Problem { get; private set; }
    /// <summary>How many pieces were put right since the server started.</summary>
    public static int Mended { get; private set; }
    /// <summary>How many were found that could not be put right (a shape nobody has seen).</summary>
    public static int Left { get; private set; }
    /// <summary>The last find, as it was written to the log.</summary>
    public static string Last { get; private set; }
    /// <summary>Told of every find (main thread).</summary>
    public static event Action<string> Found;

    /// <summary>The longest look so far, in ms.</summary>
    public static double LongestMs { get; private set; }
    /// <summary>The last look, in ms. (The first one takes some 20 more: how light is read is put together then.)</summary>
    public static double LastMs { get; private set; }
    /// <summary>The mod whose guard does the work on this server, or null.</summary>
    public static string By(ICoreAPI api) => api.ObjectCache.TryGetValue(ByKey, out object by) ? by as string : null;
    /// <summary>What was found on this server, by whichever mod's guard, the newest last.</summary>
    public static IReadOnlyList<string> Finds(ICoreAPI api) => api.ObjectCache.TryGetValue(FindsKey, out object all) && all is List<string> list ? list : Array.Empty<string>();

    /// <summary>For a test that made such a piece on purpose: nobody is told of it afterwards.</summary>
    public static void ForgetFinds(ICoreAPI api) => api.ObjectCache.Remove(FindsKey);

    /// <summary>Looks every so often, and before each save. Does nothing where another mod's guard is at work already.</summary>
    public static void Start(ICoreServerAPI sapi, int everyMs = 5000)
    {
        if (ReferenceEquals(of, sapi) || By(sapi) is { } by && by != "vintagedoctor") return;
        Stop();
        sapi.ObjectCache[ByKey] = "vintagedoctor";
        LongestMs = 0;
        of = sapi;
        Problem = null; layerField = null; lightType = null; told.Clear();
        listener = sapi.Event.RegisterGameTickListener(_ => Look(sapi), Math.Max(1000, everyMs));
        sapi.Event.GameWorldSave += BeforeSave;
    }

    public static void Stop()
    {
        if (of == null) return;
        of.Event.UnregisterGameTickListener(listener);
        of.Event.GameWorldSave -= BeforeSave;
        of.ObjectCache.Remove(ByKey);
        of = null;
    }

    static void BeforeSave()
    {
        if (of == null) return;
        atSave = true;
        try { Look(of); } finally { atSave = false; }
    }

    /// <summary>One look at all land in use, on the main thread. How many pieces were put right.</summary>
    public static int Look(ICoreServerAPI sapi)
    {
        if (Problem != null) return 0;
        int before = Mended;
        try
        {
            // With the game's light thread at rest a single look is certain. If its turn doesn't come: look all the same, and believe only what is still so a moment later.
            // (Before a save the wait may be longer: what is missed now stops the server in the save.)
            if (!LightTurn.Write(sapi, () => Sweep(sapi, true), atSave ? 250 : 5)) Sweep(sapi, false);
        }
        catch (Exception e)
        {
            Problem = e.Message;
            sapi.Logger.Warning("[vintagedoctor] " + "the light of loaded land can't be looked at in this version ({0}); nothing is checked", e.Message);
        }
        return Mended - before;
    }

    /// <summary>The length of a piece's list of brightnesses, the bits its store has for each block, and the places the list has. Null: packed away, no light, or it can't be told.</summary>
    public static (int count, int bits, int places)? Read(IWorldChunk chunk)
    {
        object layer = Layer(chunk);
        if (layer == null || listField.GetValue(layer) is not int[] list) return null;
        return ((int)countField.GetValue(layer), (int)bitsField.GetValue(layer), list.Length);
    }

    /// <summary>How many bits the game's store has to have for a list of this length.</summary>
    public static int BitsFor(int count)
    {
        if (count == 0) return 0;
        int bits = 1;
        for (int rest = count - 1; (rest >>= 1) > 0;) bits++;
        return bits;
    }

    static object Layer(IWorldChunk chunk)
    {
        object light = chunk?.Lighting;
        if (light == null) return null;
        Know(light);
        return layerField.GetValue(light);
    }

    static void Know(object light)
    {
        if (light.GetType() != lightType)
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            FieldInfo layer = light.GetType().GetField("lightLayer", any) ?? throw new Exception("no light in a chunk's data");
            Type kind = layer.FieldType;
            countField = kind.GetField("paletteCount", any) ?? throw new Exception("no length of the list");
            listField = kind.GetField("palette", any) ?? throw new Exception("no list");
            bitsField = kind.GetField("bitsize", any) ?? throw new Exception("no size of the store");
            if (countField.FieldType != typeof(int) || bitsField.FieldType != typeof(int) || listField.FieldType != typeof(int[])) throw new Exception("the list is of another kind");
            ParameterExpression it = Expression.Parameter(typeof(object)), its = Expression.Variable(kind);
            quick = Expression.Lambda<System.Func<object, long>>(Expression.Block(new[] { its },
                Expression.Assign(its, Expression.Field(Expression.Convert(it, light.GetType()), layer)),
                Expression.Condition(Expression.ReferenceEqual(its, Expression.Constant(null, kind)), Expression.Constant(0L),
                    Expression.Or(Expression.LeftShift(Expression.Convert(Expression.Field(its, bitsField), typeof(long)), Expression.Constant(32)), Expression.Convert(Expression.Field(its, countField), typeof(long))))), it).Compile();
            layerField = layer;
            lightType = light.GetType();
        }
    }

    static void Sweep(ICoreServerAPI sapi, bool certain)
    {
        List<(long key, IWorldChunk chunk, object layer, int[] list, int count, int bits)> doubtful = null;
        long began = Stopwatch.GetTimestamp();
        foreach (KeyValuePair<long, IServerChunk> one in sapi.WorldManager.AllLoadedChunks)
        {
            object light = one.Value?.Lighting;
            if (light == null) continue;
            if (light.GetType() != lightType) Know(light);
            long both = quick(light);
            if (both >> 32 == 0 || both >> 32 == BitsFor((int)both)) continue;
            // (hardly ever: looked at closely)
            object layer = Layer(one.Value);
            if (layer == null || listField.GetValue(layer) is not int[] list) continue;
            int count = (int)countField.GetValue(layer), bits = (int)bitsField.GetValue(layer);
            if (bits == 0 || bits == BitsFor(count)) continue;
            if (certain) Mend(sapi, one.Key, one.Value, layer, list, count, bits);
            else (doubtful ??= new()).Add((one.Key, one.Value, layer, list, count, bits));
        }
        LastMs = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        LongestMs = Math.Max(LongestMs, LastMs);
        if (doubtful == null) return;
        // A writer in the middle of making the list longer looks the same for a few millionths of a second
        Thread.Sleep(2);
        foreach (var d in doubtful)
            if (ReferenceEquals(listField.GetValue(d.layer), d.list) && (int)countField.GetValue(d.layer) == d.count && (int)bitsField.GetValue(d.layer) == d.bits)
                Mend(sapi, d.key, d.chunk, d.layer, d.list, d.count, d.bits);
    }

    static void Mend(ICoreServerAPI sapi, long key, IWorldChunk chunk, object layer, int[] list, int count, int bits)
    {
        long perRow = sapi.WorldManager.ChunkIndex3D(0, 0, 1), perLevel = sapi.WorldManager.ChunkIndex3D(0, 1, 0);
        long cy = key / perLevel, cz = key % perLevel / perRow, cx = key % perRow;
        string where = $"chunk {cx}, {cy % 1024}, {cz}" + (cy >= 1024 ? $" of dimension {cy / 1024}" : "")
            + $" (blocks from {cx * 32}, {cy % 1024 * 32}, {cz * 32})";
        // The store has places for 2, 4, 8 ... brightnesses, and the list has to be longer than half of them and no longer than all.
        int fits = list.Length == 1 << bits ? (count > list.Length ? list.Length : list.Length / 2 + 1) : -1;
        if (fits < 1 || BitsFor(fits) != bits)
        {
            if (!told.Add(key)) return;
            Left++;
            Tell(sapi, $"light: the list of brightnesses of {where} doesn't fit its store ({count} for {bits} bits, {list.Length} places) " + CantMend + ". "
                + "The server will stop when this land is packed or saved (\"Compressing light mismatch\"). Two threads wrote light there at the same moment.");
            return;
        }
        countField.SetValue(layer, fits);
        chunk.MarkModified();
        Mended++;
        Tell(sapi, $"light: the list of brightnesses of {where} was {count} long for a store of {bits} bits ({list.Length} places); set to {fits}. Two threads wrote light there at the same moment "
            + "(a mod writing light itself while the game was lighting blocks there, most likely). Unmended, the server stops when this land is packed or saved (\"Compressing light mismatch: "
            + $"paletteCount {count}, databits {bits}\"). A few blocks there can have the wrong brightness until light is worked out again.");
    }

    static void Tell(ICoreServerAPI sapi, string what)
    {
        Last = what;
        if (!sapi.ObjectCache.TryGetValue(FindsKey, out object kept) || kept is not List<string> all) sapi.ObjectCache[FindsKey] = all = new List<string>();
        if (all.Count >= MostFinds) all.RemoveAt(0);
        all.Add(what);
        sapi.Logger.Warning("[vintagedoctor] " + what);
        try { Found?.Invoke(what); } catch (Exception e) { sapi.Logger.Warning("[vintagedoctor] " + "light: a listener threw: {0}", e.Message); }
    }
}
