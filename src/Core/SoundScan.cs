using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;

namespace VintageDoctor
{
    /// <summary>A sound or music file a mod brings, with what its first bytes say it is.</summary>
    public sealed class SoundFile
    {
        /// <summary>The mod (asset domain) the file is under, and its path there as the game names it ("sounds/creature/dog/bark.ogg", lower case).</summary>
        public string Domain, Path;
        public long Bytes;
        /// <summary>Under music/ rather than sounds/.</summary>
        public bool Music;
        /// <summary>What the file is, from how it begins (<see cref="SoundHeader"/>); null when it wasn't looked into.</summary>
        public string Kind;
        public int Channels, Rate;

        public string Key => Domain + ":" + Path;
        public string Extension { get { int dot = Path.LastIndexOf('.'); return dot > Path.LastIndexOf('/') ? Path.Substring(dot) : ""; } }
    }

    /// <summary>
    /// What a sound file is, told from its first bytes. The game plays one kind only: Vorbis sound in an Ogg file
    /// (OggDecoder.OggToWav, which notes "This Ogg bitstream does not contain Vorbis audio data." to itself and tells
    /// nobody). Opus and FLAC also come in Ogg files with the same ending, and a renamed MP3 or WAV has it too.
    /// </summary>
    public static class SoundHeader
    {
        public const string Vorbis = "vorbis", Opus = "opus", Flac = "flac", Speex = "speex", OtherOgg = "ogg", Wav = "wav", Mp3 = "mp3", Mp4 = "mp4", Unknown = "unknown", Empty = "empty";
        /// <summary>How much of a file is enough to tell.</summary>
        public const int Needed = 64;

        public static string Read(byte[] b, int n, out int channels, out int rate)
        {
            channels = 0; rate = 0;
            if (b == null || n <= 0) return Empty;
            if (Has(b, n, 0, "OggS"))
            {
                // An Ogg page: 27 bytes, then one byte for each piece that follows (their count is byte 26), then the first packet.
                if (n < 28) return OtherOgg;
                int at = 27 + b[26];
                if (at < n && b[at] == 0x01 && Has(b, n, at + 1, "vorbis"))
                {
                    if (n >= at + 16)
                    {
                        channels = b[at + 11];
                        rate = b[at + 12] | b[at + 13] << 8 | b[at + 14] << 16 | b[at + 15] << 24;
                    }
                    return Vorbis;
                }
                if (Has(b, n, at, "OpusHead")) { if (n > at + 9) channels = b[at + 9]; rate = 48000; return Opus; }
                if (at < n && b[at] == 0x7F && Has(b, n, at + 1, "FLAC")) return Flac;
                if (Has(b, n, at, "Speex")) return Speex;
                return OtherOgg;
            }
            if (Has(b, n, 0, "RIFF") && Has(b, n, 8, "WAVE")) return Wav;
            if (Has(b, n, 0, "fLaC")) return Flac;
            if (Has(b, n, 0, "ID3") || (n >= 2 && b[0] == 0xFF && (b[1] & 0xE0) == 0xE0)) return Mp3;
            if (Has(b, n, 4, "ftyp")) return Mp4;
            return Unknown;
        }

        static bool Has(byte[] b, int n, int at, string text)
        {
            if (at < 0 || at + text.Length > n) return false;
            for (int i = 0; i < text.Length; i++) if (b[at + i] != (byte)text[i]) return false;
            return true;
        }
    }

    /// <summary>The sound and music files in a mod's zip or folder. A zip is read once and remembered until the file changes.</summary>
    public static class SoundFiles
    {
        static readonly ConcurrentDictionary<string, List<SoundFile>> known = new ConcurrentDictionary<string, List<SoundFile>>(StringComparer.Ordinal);
        /// <summary>No more than this many of one mod's files are looked into.</summary>
        public const int Most = 8000;
        /// <summary>The endings sound files have. Only .ogg is one the game looks for.</summary>
        public static readonly string[] SoundEndings = { ".ogg", ".oga", ".opus", ".wav", ".mp3", ".flac", ".m4a", ".aac", ".wma", ".aiff", ".aif" };

        public static List<SoundFile> Of(ModFile f)
        {
            if (f == null || string.IsNullOrEmpty(f.Path)) return new List<SoundFile>();
            if (f.Kind == "folder") return ReadFolder(f.Path);
            if (f.Kind != "zip") return new List<SoundFile>();
            return known.GetOrAdd(f.Path + "|" + f.Bytes + "|" + f.Modified.Ticks, _ => ReadZip(f));
        }

        /// <summary>Whether a file of a mod ("assets/mymod/sounds/a/b.ogg") is one of its sounds or its music, and where.</summary>
        public static bool IsSound(string name, out string domain, out string path, out bool music)
        {
            domain = path = null; music = false;
            if (name == null || !name.StartsWith("assets/", StringComparison.OrdinalIgnoreCase)) return false;
            int slash = name.IndexOf('/', 7);
            if (slash < 0 || slash == name.Length - 1 || name.EndsWith("/", StringComparison.Ordinal)) return false;
            string rest = name.Substring(slash + 1).ToLowerInvariant();
            bool sounds = rest.StartsWith("sounds/", StringComparison.Ordinal);
            music = rest.StartsWith("music/", StringComparison.Ordinal);
            if (!sounds && !music) return false;
            if (!SoundEndings.Any(e => rest.EndsWith(e, StringComparison.Ordinal))) return false;
            domain = name.Substring(7, slash - 7).ToLowerInvariant();
            path = rest;
            return true;
        }

        static List<SoundFile> ReadZip(ModFile f)
        {
            var list = new List<SoundFile>();
            try
            {
                using ZipArchive zip = ZipFile.OpenRead(f.Path);
                string prefix = f.NestedFolder == null ? "" : f.NestedFolder + "/";
                var head = new byte[SoundHeader.Needed];
                foreach (ZipArchiveEntry e in zip.Entries)
                {
                    string n = e.FullName.Replace('\\', '/');
                    if (prefix.Length > 0) { if (!n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue; n = n.Substring(prefix.Length); }
                    if (!IsSound(n, out string domain, out string path, out bool music)) continue;
                    var s = new SoundFile { Domain = domain, Path = path, Bytes = e.Length, Music = music };
                    if (list.Count < Most)
                    {
                        try { using Stream stream = e.Open(); s.Kind = SoundHeader.Read(head, Fill(stream, head), out s.Channels, out s.Rate); }
                        catch { }
                    }
                    list.Add(s);
                }
            }
            catch { }
            return list;
        }

        static List<SoundFile> ReadFolder(string folder)
        {
            var list = new List<SoundFile>();
            try
            {
                string assets = System.IO.Path.Combine(folder, "assets");
                if (!Directory.Exists(assets)) return list;
                var head = new byte[SoundHeader.Needed];
                foreach (string file in Directory.EnumerateFiles(assets, "*", SearchOption.AllDirectories))
                {
                    string n = "assets/" + System.IO.Path.GetRelativePath(assets, file).Replace('\\', '/');
                    if (!IsSound(n, out string domain, out string path, out bool music)) continue;
                    var s = new SoundFile { Domain = domain, Path = path, Music = music };
                    try
                    {
                        s.Bytes = new FileInfo(file).Length;
                        if (list.Count < Most) { using FileStream stream = File.OpenRead(file); s.Kind = SoundHeader.Read(head, Fill(stream, head), out s.Channels, out s.Rate); }
                    }
                    catch { }
                    list.Add(s);
                    if (list.Count >= Most * 4) break;
                }
            }
            catch { }
            return list;
        }

        static int Fill(Stream stream, byte[] into)
        {
            int got = 0;
            while (got < into.Length)
            {
                int n = stream.Read(into, got, into.Length - got);
                if (n <= 0) break;
                got += n;
            }
            return got;
        }
    }

    /// <summary>The things of one kind and one mod that name the same sound.</summary>
    public sealed class SoundUse
    {
        /// <summary>"block", "item" or "creature".</summary>
        public string Kind;
        /// <summary>The mod (asset domain) the things are of.</summary>
        public string ThingDomain;
        /// <summary>The sound as the game holds it: "mymod:sounds/block/thud", without the ending.</summary>
        public string Sound;
        /// <summary>The first few that name it, each with what the sound is for: "mymod:crate (place)".</summary>
        public List<string> Things = new List<string>();
        /// <summary>How many name it.</summary>
        public int Count;
    }

    /// <summary>Where the sound check gets what the game has: its sound files, its sets of sounds, and what names a sound.</summary>
    public sealed class SoundSource
    {
        /// <summary>Every sound file the game has here, "mymod:sounds/block/thud.ogg".</summary>
        public HashSet<string> Files = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>The game's sounds/soundconfig.json as it is after the mods' patches; null when the game has none here.</summary>
        public string Config;
        public List<SoundUse> Uses = new List<SoundUse>();
        /// <summary>The loaded mods' own sound files, by the mod that brings them.</summary>
        public List<(string mod, List<SoundFile> files)> ModFiles = new List<(string, List<SoundFile>)>();
        /// <summary>Whether a name (an asset domain) is a loaded mod's and not the game's.</summary>
        public System.Func<string, bool> IsMod = d => !ModSnapshot.IsGameMod(d);
        /// <summary>The mod that brings the files under a name: the name itself for most mods, another for a mod that keeps its files under a name of its own choosing.</summary>
        public System.Func<string, string> ModOf = d => d;

        public const int MostThings = 4;

        /// <summary>
        /// From the running game, on either side: the sounds are files both sides have. What creatures do of their own
        /// accord (their tasks) only the server knows, with the sounds they make at it: on a player's game there are
        /// none of those here. <paramref name="onlyTasks"/>: only those.
        /// </summary>
        public static SoundSource Of(ICoreAPI api, IEnumerable<ModFile> loaded, ModSnapshot mods, bool onlyTasks = false)
        {
            var src = new SoundSource();
            foreach (AssetLocation l in api.Assets.GetLocations("sounds/"))
                if (l.Path.EndsWith(".ogg", StringComparison.Ordinal)) src.Files.Add(l.Domain + ":" + l.Path);
            try { src.Config = api.Assets.TryGet(new AssetLocation("game", "sounds/soundconfig.json"))?.ToText(); } catch { }
            // Most mods keep their files under their own id; one that doesn't is known by the names its file has folders for.
            var bringer = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (ModFile f in loaded ?? Enumerable.Empty<ModFile>())
            {
                foreach (string d in f.Domains)
                    if (!ModSnapshot.IsGameMod(d) && !string.Equals(d, f.ModId, StringComparison.OrdinalIgnoreCase) && (mods == null || mods.Get(d) == null) && !bringer.ContainsKey(d)) bringer[d] = f.ModId;
                List<SoundFile> files = SoundFiles.Of(f);
                if (files.Count > 0) src.ModFiles.Add((f.ModId, files));
                // A loaded mod's sounds are the game's too, whatever this side keeps of them.
                foreach (SoundFile s in files) if (!s.Music && s.Path.EndsWith(".ogg", StringComparison.Ordinal)) src.Files.Add(s.Key);
            }
            src.IsMod = d => !ModSnapshot.IsGameMod(d) && (mods == null || mods.Get(d) != null || bringer.ContainsKey(d));
            src.ModOf = d => bringer.TryGetValue(d, out string id) ? id : d;

            // (Tens of thousands of blocks name a few hundred sounds between them: nothing is put together until a name is new.)
            var uses = new Dictionary<(string kind, string domain, AssetLocation sound), SoundUse>();
            void Named(string kind, AssetLocation thing, string slot, AssetLocation sound)
            {
                if (sound == null || thing == null || string.IsNullOrEmpty(sound.Path)) return;
                var key = (kind, thing.Domain, sound);
                if (!uses.TryGetValue(key, out SoundUse u)) uses[key] = u = new SoundUse { Kind = kind, ThingDomain = thing.Domain, Sound = sound.Domain + ":" + sound.Path };
                u.Count++;
                if (u.Things.Count < MostThings) u.Things.Add(thing.Domain + ":" + thing.Path + " (" + slot + ")");
            }
            void Held(string kind, CollectibleObject c)
            {
                HeldSounds h = c.HeldSounds;
                if (h == null) return;
                Named(kind, c.Code, "idle", h.Idle.Location);
                Named(kind, c.Code, "equip", h.Equip.Location);
                Named(kind, c.Code, "unequip", h.Unequip.Location);
                Named(kind, c.Code, "attack", h.Attack.Location);
                Named(kind, c.Code, "pick up", h.InvPickup.Location);
                Named(kind, c.Code, "put down", h.InvPlace.Location);
            }
            void OfBlock(Block b, BlockSounds s, string with)
            {
                Named("block", b.Code, "walk" + with, s.Walk.Location);
                Named("block", b.Code, "inside" + with, s.Inside.Location);
                Named("block", b.Code, "break" + with, s.Break.Location);
                Named("block", b.Code, "place" + with, s.Place.Location);
                Named("block", b.Code, "hit" + with, s.Hit.Location);
                Named("block", b.Code, "ambient" + with, s.Ambient);
            }
            foreach (EntityProperties e in api.World.EntityTypes)
            {
                if (e?.Code == null || e.Server?.BehaviorsAsJsonObj == null) continue;
                try
                {
                    foreach (JsonObject behavior in e.Server.BehaviorsAsJsonObj)
                        foreach (var (slot, sound) in TaskSounds(behavior, e.Code.Domain, TaskKind)) Named("creature", e.Code, slot, sound);
                }
                catch { }
            }
            if (onlyTasks) { src.Uses = uses.Values.ToList(); return src; }
            foreach (Block b in api.World.Blocks)
            {
                if (b?.Code == null) continue;
                try
                {
                    if (b.Sounds != null)
                    {
                        OfBlock(b, b.Sounds, "");
                        if (b.Sounds.ByTool != null)
                            foreach (var kv in b.Sounds.ByTool) if (kv.Value != null) OfBlock(b, kv.Value, ", " + kv.Key.ToString().ToLowerInvariant());
                    }
                    Held("block", b);
                }
                catch { }
            }
            foreach (Item i in api.World.Items)
            {
                if (i?.Code == null) continue;
                try { Held("item", i); } catch { }
            }
            foreach (EntityProperties e in api.World.EntityTypes)
            {
                if (e?.Code == null || e.Sounds == null) continue;
                try { foreach (var kv in e.Sounds) Named("creature", e.Code, kv.Key, kv.Value.Location); } catch { }
            }
            src.Uses = uses.Values.ToList();
            return src;
        }

        /// <summary>How a kind of creature task takes a sound named without a mod in front of it.</summary>
        public enum TaskSoundRule
        {
            /// <summary>Not a task the game knows, or one that isn't built on either of the game's own: not for the doctor to judge.</summary>
            Unknown,
            /// <summary>The older tasks (AiTaskBase): a sound of the creature's own mod.</summary>
            Creatures,
            /// <summary>The newer ones (AiTaskBaseR, "wander-r" and so on): a sound of the game's.</summary>
            Games
        }

        /// <summary>
        /// The sounds a creature makes at its tasks ("sound" and "finishSound" of each entry of the taskai behaviour's
        /// aitasks), as the game would look for them, each with what it is for. Tasks that are switched off make none.
        /// </summary>
        public static IEnumerable<(string slot, AssetLocation sound)> TaskSounds(JsonObject behavior, string domain, System.Func<string, TaskSoundRule> ruleOf)
        {
            if (behavior == null || behavior["code"].AsString() != "taskai" || !behavior["aitasks"].IsArray()) yield break;
            foreach (JsonObject task in behavior["aitasks"].AsArray())
            {
                string code = task?["code"].AsString();
                if (string.IsNullOrEmpty(code) || !task["enabled"].AsBool(true)) continue;
                TaskSoundRule rule = ruleOf(code);
                if (rule == TaskSoundRule.Unknown) continue;
                foreach (string which in new[] { "sound", "finishSound" })
                {
                    string named = task[which].AsString();
                    if (string.IsNullOrWhiteSpace(named)) continue;
                    yield return (code + " " + which, AssetLocation.Create(named, rule == TaskSoundRule.Creatures ? domain : "game").WithPathPrefixOnce("sounds/"));
                }
            }
        }

        static System.Collections.IDictionary taskTypes;

        /// <summary>Which of the game's two kinds of task a code stands for, from the game's own list of tasks (which mods add theirs to).</summary>
        public static TaskSoundRule TaskKind(string code)
        {
            try
            {
                taskTypes ??= AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == "VSEssentials")
                    .Select(a => a.GetType("Vintagestory.GameContent.AiTaskRegistry", false)?.GetField("TaskTypes")?.GetValue(null) as System.Collections.IDictionary).FirstOrDefault(d => d != null);
                for (Type t = taskTypes?[code] as Type; t != null; t = t.BaseType)
                {
                    if (t.FullName == "Vintagestory.API.Common.AiTaskBaseR") return TaskSoundRule.Games;
                    if (t.FullName == "Vintagestory.API.Common.AiTaskBase") return TaskSoundRule.Creatures;
                }
            }
            catch { }
            return TaskSoundRule.Unknown;
        }
    }

    /// <summary>
    /// What is wrong with the sounds the mods bring and name. The game says little about sounds: a name that leads to
    /// no file is a warning only when the sound is about to play ("Audio File not found"), a file it can't read is
    /// passed over in silence, and a stereo file used for something with a place in the world is noted each time it
    /// plays. This looks at all of it beforehand.
    ///
    /// How the game finds a sound (ClientMain.ResolveSoundPath, PlaySoundAt): the name is first looked up among the sets
    /// in sounds/soundconfig.json (a set is one name for several files, one of which is picked); a name ending in *
    /// is any file that begins so; otherwise ".ogg" is put at its end and that file must be there. In a mod's own
    /// block, item and creature files a name without a mod in front is one of that mod's own sounds.
    /// </summary>
    public sealed class SoundScan
    {
        public sealed class Missing
        {
            /// <summary>The mod to tell: the one whose block, item or creature names the sound; the sound's own mod when it is the game's thing.</summary>
            public string Mod;
            public string Sound;
            /// <summary>"nofile"; "nobegin" (a name ending in *, and nothing begins so); "set" (a set of sounds with a file that isn't there).</summary>
            public string Why;
            /// <summary>What may be meant. "kind": the file is there with another ending (<see cref="Hint"/>); "game": the game has the sound under its own name; "nomod": the sound is of a mod that isn't installed.</summary>
            public string HintKind, Hint;
            public List<string> Things = new List<string>();
            public int Uses;
            /// <summary>"block", "item", "creature": what kind of thing names it (the first).</summary>
            public string Kind;
        }

        public sealed class Unplayable
        {
            public string Mod, Domain, Path;
            /// <summary>What the file is (<see cref="SoundHeader"/>), or its ending without the dot for a file that isn't named .ogg.</summary>
            public string Kind;
            /// <summary>The file is named .ogg (and is something else inside).</summary>
            public bool NamedOgg;
            public bool Music;
        }

        public sealed class Stereo
        {
            public string Mod, Domain, Path;
            /// <summary>"block", "item", "creature": what kind of thing names it (the first).</summary>
            public string Kind;
            public List<string> Things = new List<string>();
            public int Uses;
        }

        public sealed class Long
        {
            public string Mod, Domain, Path;
            public long Bytes;
        }

        public readonly List<Missing> Missings = new List<Missing>();
        public readonly List<Unplayable> Unplayables = new List<Unplayable>();
        public readonly List<Stereo> Stereos = new List<Stereo>();
        public readonly List<Long> Longs = new List<Long>();

        /// <summary>Sound names in use by blocks, items and creatures; how many of them could be judged here.</summary>
        public int Named, Judged;
        /// <summary>Sound files the game has here: its own, and the mods'.</summary>
        public int GameFiles, ModFilesHere;
        /// <summary>The mods' sound and music files that were looked into.</summary>
        public int Looked;
        /// <summary>Sets of sounds in soundconfig.json.</summary>
        public int Sets;
        /// <summary>The game's own sounds are on this side (a server may have none).</summary>
        public bool GameSoundsHere;
        /// <summary>soundconfig.json was there and could be read.</summary>
        public bool ConfigRead;

        /// <summary>A sound file this big is called long (the game unpacks a sound whole and keeps it).</summary>
        public const long LongBytes = 2 * 1024 * 1024;

        public bool Clean => Missings.Count == 0 && Unplayables.Count == 0 && Stereos.Count == 0;

        public static SoundScan Read(SoundSource src)
        {
            var scan = new SoundScan();
            // The game's own sounds are here when there are sounds under the game's name that no mod brought. A mod can
            // bring a sound under that name too (assets/game/sounds/...), and on a server, which has none of the game's
            // sound files, one such file used to count as "the game's sounds are here" (1.13.1): every sound of the
            // game's that a mod's block named was then looked for, not found, and told to that mod. Seen on a server
            // with 50 mods: 16 of them "named" sounds of the game's "that aren't there", game:sounds/block/planks with 23,000 blocks.
            var brought = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (_, files) in src.ModFiles) foreach (SoundFile f in files) brought.Add(f.Key);
            foreach (string f in src.Files) { if (f.StartsWith("game:", StringComparison.Ordinal) && !brought.Contains(f)) scan.GameFiles++; else scan.ModFilesHere++; }
            scan.GameSoundsHere = scan.GameFiles > 0;

            // ---- the sets of sounds
            var sets = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            if (src.Config != null)
            {
                try
                {
                    JObject o = JObject.Parse(src.Config);
                    scan.ConfigRead = true;
                    if (o.Properties().FirstOrDefault(p => string.Equals(p.Name, "soundsets", StringComparison.OrdinalIgnoreCase))?.Value is JObject all)
                        foreach (JProperty p in all.Properties())
                        {
                            var members = new List<string>();
                            if (p.Value is JArray a) foreach (JToken t in a) if (t.Type == JTokenType.String) members.Add(Name((string)t));
                            sets[Name(p.Name)] = members;
                        }
                }
                catch { }
            }
            scan.Sets = sets.Count;

            // ---- the mods' own files: what each is
            var facts = new Dictionary<string, (SoundFile file, string mod)>(StringComparer.Ordinal);
            var otherEndings = new Dictionary<string, string>(StringComparer.Ordinal);   // "mymod:sounds/a/b" -> ".wav"
            foreach (var (mod, files) in src.ModFiles)
                foreach (SoundFile f in files)
                {
                    string ending = f.Extension;
                    bool ogg = ending == ".ogg";
                    if (ogg) facts[f.Key] = (f, mod);
                    else otherEndings[f.Key.Substring(0, f.Key.Length - ending.Length)] = ending;
                    if (f.Kind != null) scan.Looked++;
                    if (!ogg) scan.Unplayables.Add(new Unplayable { Mod = mod, Domain = f.Domain, Path = f.Path, Kind = ending.TrimStart('.'), Music = f.Music });
                    else if (f.Kind != null && f.Kind != SoundHeader.Vorbis) scan.Unplayables.Add(new Unplayable { Mod = mod, Domain = f.Domain, Path = f.Path, Kind = f.Kind, NamedOgg = true, Music = f.Music });
                    else if (!f.Music && f.Bytes >= LongBytes) scan.Longs.Add(new Long { Mod = mod, Domain = f.Domain, Path = f.Path, Bytes = f.Bytes });
                }

            // ---- the names in use
            var byName = new Dictionary<string, List<SoundUse>>(StringComparer.Ordinal);
            foreach (SoundUse u in src.Uses)
            {
                if (string.IsNullOrEmpty(u?.Sound)) continue;
                if (!byName.TryGetValue(u.Sound, out List<SoundUse> list)) byName[u.Sound] = list = new List<SoundUse>();
                list.Add(u);
            }
            scan.Named = byName.Count;
            var stereo = new Dictionary<string, Stereo>(StringComparer.Ordinal);
            foreach (var kv in byName.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                string sound = kv.Key;
                int colon = sound.IndexOf(':');
                if (colon <= 0) continue;
                string domain = sound.Substring(0, colon), path = sound.Substring(colon + 1);
                if (!path.StartsWith("sounds/", StringComparison.Ordinal)) continue;   // not where the game keeps sounds: not for this check to judge
                bool games = ModSnapshot.IsGameMod(domain);
                // The game's own things naming the game's own sounds are the game's business; and its sounds can only be looked for where they are.
                List<SoundUse> uses = games ? kv.Value.Where(u => src.IsMod(u.ThingDomain)).ToList() : kv.Value;
                if (uses.Count == 0 || (games && !scan.GameSoundsHere)) continue;
                scan.Judged++;

                var found = new List<string>();
                string why = null, hintKind = null, hint = null;
                if (sets.TryGetValue(sound, out List<string> members) && members.Count > 0)
                {
                    string gone = members.FirstOrDefault(m => !src.Files.Contains(WithEnding(m)));
                    // A set of the game's own on a side without the game's sounds can't be judged.
                    if (gone != null && !(ModSnapshot.IsGameMod(DomainOf(gone)) && !scan.GameSoundsHere)) { why = "set"; hint = gone; }
                    found.AddRange(members.Select(WithEnding).Where(src.Files.Contains));
                }
                else if (path.Length > 1 && path[path.Length - 1] == '*')
                {
                    string begins = sound.Substring(0, sound.Length - 1);
                    found.AddRange(src.Files.Where(f => f.StartsWith(begins, StringComparison.Ordinal)));
                    if (found.Count == 0) why = "nobegin";
                }
                else if (src.Files.Contains(WithEnding(sound))) found.Add(WithEnding(sound));
                else
                {
                    // Without the list of sets (a side that hasn't the game's sound files) a name that several numbered files begin with is taken for a set.
                    if (!scan.ConfigRead && src.Files.Any(f => f.StartsWith(sound, StringComparison.Ordinal) && f.Length > sound.Length && char.IsDigit(f[sound.Length]))) continue;
                    why = "nofile";
                    if (otherEndings.TryGetValue(sound, out string ending)) { hintKind = "kind"; hint = ending; }
                    else if (!games && !src.IsMod(domain)) { hintKind = "nomod"; hint = domain; }
                    else if (!games && (src.Files.Contains("game:" + WithEnding(path)) || sets.ContainsKey("game:" + path))) { hintKind = "game"; hint = "game:" + (path.StartsWith("sounds/", StringComparison.Ordinal) ? path.Substring(7) : path); }
                }

                if (why != null)
                {
                    SoundUse first = uses.OrderByDescending(u => src.IsMod(u.ThingDomain)).ThenByDescending(u => u.Count).First();
                    var m = new Missing { Mod = src.ModOf(src.IsMod(first.ThingDomain) ? first.ThingDomain : domain), Sound = sound, Why = why, HintKind = hintKind, Hint = hint, Uses = uses.Sum(u => u.Count), Kind = first.Kind };
                    // The mod's own things first: the card is under its name, so it begins with what that mod names.
                    foreach (SoundUse u in uses.OrderByDescending(u => u == first).ThenByDescending(u => u.Kind == first.Kind)) foreach (string t in u.Things) if (m.Things.Count < SoundSource.MostThings) m.Things.Add(t);
                    scan.Missings.Add(m);
                    continue;
                }
                // Every use here is of something with a place in the world: a stereo file is heard the same from everywhere.
                foreach (string file in found)
                {
                    if (!facts.TryGetValue(file, out var fact) || fact.file.Kind != SoundHeader.Vorbis || fact.file.Channels != 2) continue;
                    if (!stereo.TryGetValue(file, out Stereo s)) stereo[file] = s = new Stereo { Mod = fact.mod, Domain = fact.file.Domain, Path = fact.file.Path, Kind = uses[0].Kind };
                    s.Uses += uses.Sum(u => u.Count);
                    foreach (SoundUse u in uses.OrderByDescending(u => u.Kind == s.Kind)) foreach (string t in u.Things) if (s.Things.Count < SoundSource.MostThings) s.Things.Add(t);
                }
            }
            scan.Stereos.AddRange(stereo.Values.OrderBy(s => s.Mod, StringComparer.Ordinal).ThenBy(s => s.Path, StringComparer.Ordinal));
            return scan;
        }

        /// <summary>A name from soundconfig.json as the game holds it: the game's unless it says whose, and under sounds/.</summary>
        static string Name(string written)
        {
            written = (written ?? "").Trim().ToLowerInvariant();
            int colon = written.IndexOf(':');
            return (colon > 0 ? written.Substring(0, colon) : "game") + ":sounds/" + (colon > 0 ? written.Substring(colon + 1) : written);
        }

        static string DomainOf(string name)
        {
            int colon = name.IndexOf(':');
            return colon > 0 ? name.Substring(0, colon) : "game";
        }

        /// <summary>The game puts ".ogg" at the end of a name unless it is there already.</summary>
        static string WithEnding(string name) => name.EndsWith(".ogg", StringComparison.Ordinal) ? name : name + ".ogg";
    }
}
