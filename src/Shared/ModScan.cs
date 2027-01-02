// What a mod is able to do, read from its files without loading or running any of it.
//
// This one file is shared by several mods and is the same in all of them. Its home is the shared tools of the mods' author
// (the pack "modscan"): change it there, then copy it. It uses nothing of the game and nothing of the mod it is in.
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ModScanning
{
    /// <summary>One thing a mod can do.</summary>
    internal sealed class ModAbility
    {
        /// <summary>See <see cref="ModScan.Ids"/>.</summary>
        public string Id;
        /// <summary>Rarely innocent: worth a warning. The rest is only a list of what the mod can do.</summary>
        public bool Warn;
        /// <summary>What was seen: addresses, methods, file names.</summary>
        public readonly List<string> Seen = new List<string>();
        /// <summary>
        /// When only files that come with the mod and use nothing of the game have it: which. Mostly somebody else's library, but
        /// nothing says so for certain, so it is a place to look and no excuse. Null: the mod's own code has it.
        /// </summary>
        public string Library => own || from.Count == 0 ? null : string.Join(", ", from);
        /// <summary>
        /// Why the mod does this, in its author's own words (see <see cref="ModScan.ReasonsFile"/>); null: nothing was said. Nobody has
        /// checked it. Show it as what the author says, beside what was found, and never let it take a warning away.
        /// </summary>
        public string Reason;
        internal bool own;
        internal readonly List<string> from = new List<string>();
    }

    /// <summary>
    /// Reads a mod's zip, folder or DLL and lists what its code is able to do. It can't say what the author meant, and
    /// someone who wants to hide something can get past it: finding nothing isn't proof that a mod is safe.
    /// </summary>
    internal sealed class ModScan
    {
        /// <summary>Raised when the scan finds other things than before, so that remembered answers are thrown away.</summary>
        public const int Version = 8;

        /// <summary>Every id an ability can have.</summary>
        public static readonly string[] Ids =
        {
            "remotecommands", "downloadrun", "closesothers", "sendslogin", "hiddenrisk", "spies", "disguised", "oneplayerrights", "hidescrash", "fetchrun", "autostart", "hiddencalls", "webhook", "stowaway", "badzip", "foolsdoctor", "rewritescode", "changesmods",   // warnings
            "partcommands", "web", "server", "programs", "loadcode", "packed", "native", "login", "secrets", "userfolders", "closes", "rights", "oneplayer", "readscode", "crashlogs", "hidden", "hidetool", "scripts",
            "oddaddress", "wrongkind", "fetchapart", "loadapart", "outsideprogram", "modfiles", "savefiles", "personalfiles", "latecalls", "files",
            // what a mod reaches through the game, a helper library or the system instead of the usual classes
            "patchesgame", "unpatchesall", "commands", "credstore", "unsafedata", "scriptengine", "registry", "portmap", "playerips", "identity", "clipboard", "screen", "microphone", "stops", "openslink"
        };

        public readonly List<ModAbility> Abilities = new List<ModAbility>();
        /// <summary>
        /// Beside modinfo.json a mod may have this file, in which its author says why the mod does what the scan finds:
        /// { "web": "Plays the radio stations you pick.", "programs": "Opens the map in your browser." }. Each name is one of <see cref="Ids"/>.
        /// </summary>
        public const string ReasonsFile = "scan-reasons.json";
        const int MostReason = 400, MostReasons = 64 * 1024;
        /// <summary>What is wrong with the mod's <see cref="ReasonsFile"/>, for its author.</summary>
        public readonly List<string> ReasonTrouble = new List<string>();
        readonly Dictionary<string, string> reasons = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>Files that look like code and couldn't be read, and why.</summary>
        public readonly List<string> Unread = new List<string>();
        public int CodeFiles;
        /// <summary>Every function outside the mod that its code names, "Type.Member" (only filled when a test tool asks for it).</summary>
        public static HashSet<string> Uses = null;
        /// <summary>The file itself couldn't be opened.</summary>
        public string Error;
        /// <summary>All of it was read. When not, what was found may not be all there is, and finding nothing means less.</summary>
        public bool Whole => Error == null && Unread.Count == 0;

        public bool Has(string id) => Abilities.Any(a => a.Id == id);
        public ModAbility Get(string id) => Abilities.FirstOrDefault(a => a.Id == id);
        public IEnumerable<ModAbility> Warnings => Abilities.Where(a => a.Warn);
        /// <summary>What this version can do that an earlier one couldn't.</summary>
        public List<ModAbility> NewSince(ModScan earlier) => Abilities.Where(a => earlier == null || !earlier.Has(a.Id)).ToList();

        /// <summary>The file being read, when it is one that uses nothing of the game.</summary>
        string library;
        bool anyOwn;
        /// <summary>The names of all the mod's files, and the programs its code names where it can start one.</summary>
        readonly HashSet<string> fileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase), programNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The code files that fetch something and save it, and the ones that start programs: in one mod, they may belong together.</summary>
        readonly HashSet<string> fetchesIn = new HashSet<string>(StringComparer.Ordinal), startsIn = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Addresses and chat-channel addresses written in a code file that has no internet code of its own: another file of the mod may use them.</summary>
        readonly List<(string library, string host)> hostsApart = new List<(string, string)>();
        readonly List<(string library, string where)> webhooksApart = new List<(string, string)>();
        /// <summary>
        /// Code is loaded in another way than by answering the runtime's question "where is this library?" with a file on the disk,
        /// far from any internet code. Only when that is all a mod does is loading and the internet no warning.
        /// </summary>
        bool loads;

        void Add(string id, bool warn, string seen)
        {
            ModAbility a = Get(id);
            if (a == null) Abilities.Add(a = new ModAbility { Id = id });
            a.Warn |= warn;
            if (library == null) a.own = true;
            else if (!a.from.Contains(library)) a.from.Add(library);
            if (!string.IsNullOrEmpty(seen) && a.Seen.Count < 12 && !a.Seen.Contains(seen)) a.Seen.Add(seen);
        }

        // ---------------------------------------------------------------- files

        // Files are read a piece at a time: a small one is kept in memory, a large one goes to a temporary file that is gone once
        // it has been read. The limits are only there for files made to fill the disk; what is over them is said, never passed over.
        const int Piece = 128 * 1024;
        const long InMemory = 16L * 1024 * 1024, MostBytes = 512L * 1024 * 1024, MostInAll = 2048L * 1024 * 1024;
        const int MostFiles = 200000, MostDeep = 3, MostSource = 4 * 1024 * 1024;
        long unpacked;
        int files;

        /// <summary>Scans a mod's .zip, .dll or .cs file, or its folder. Never throws.</summary>
        public static ModScan Of(string path)
        {
            var scan = new ModScan();
            try
            {
                if (Directory.Exists(path))
                {
                    foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                    {
                        string f = file;
                        if (!scan.OneFile(Path.GetRelativePath(path, f).Replace('\\', '/'), () => File.OpenRead(f), 0)) break;
                    }
                }
                else if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    scan.OneFile(Path.GetFileName(path), () => File.OpenRead(path), 0);
                }
                else
                {
                    var head = new byte[4];
                    using (Stream s = File.OpenRead(path)) Fill(s, head);
                    if (head[0] != 'P' || head[1] != 'K') scan.Behind(path);
                    else using (ZipArchive zip = ZipFile.OpenRead(path)) scan.Zip(zip, "", 0, new FileInfo(path).Length);
                }
            }
            catch (Exception e) { scan.Error = e.Message; }
            try { scan.Combine(); } catch (Exception e) { scan.Error = scan.Error ?? e.Message; }
            foreach (var (id, why) in scan.reasons)
                if (scan.Get(id) is ModAbility a) a.Reason = why;
                else if (scan.Whole) scan.ReasonTrouble.Add("\"" + id + "\" isn't needed: the mod doesn't do that");
            return scan;
        }

        /// <summary>Scans a zip that is only in memory: a program that uses the scan can try it on a sample of its own.</summary>
        public static ModScan OfZip(byte[] bytes)
        {
            var scan = new ModScan();
            try { using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read)) scan.Zip(zip, "", 0, bytes.Length); }
            catch (Exception e) { scan.Error = e.Message; }
            try { scan.Combine(); } catch (Exception e) { scan.Error = scan.Error ?? e.Message; }
            return scan;
        }

        /// <summary>Scans one DLL's bytes (for tests).</summary>
        public static ModScan OfDll(byte[] dll, string name)
        {
            var scan = new ModScan();
            scan.Dll(new MemoryStream(dll), name, 0);
            scan.Combine();
            return scan;
        }

        /// <summary>A zip with something in front of it. The game can open some that the usual reader can't, so then it is read from where it really begins.</summary>
        void Behind(string path)
        {
            long size = new FileInfo(path).Length, start = -1;
            var some = new byte[Piece];
            using (Stream s = File.OpenRead(path))
                for (long at = 0; start < 0 && at < MostBytes; at += Piece - 3)
                {
                    s.Position = at;
                    int n = Fill(s, some), found = new ReadOnlySpan<byte>(some, 0, n).IndexOf(ZipStart);
                    if (found >= 0) start = at + found;
                    if (n < some.Length) break;
                }
            if (start < 0) { Error = "this isn't a zip"; return; }
            Add("badzip", true, "extra data comes before the start of the zip");
            try { using (ZipArchive zip = ZipFile.OpenRead(path)) { Zip(zip, "", 0, size); return; } }
            catch (InvalidDataException) { }   // its places count from the zip's own start: read from there, below
            using (Stream from = From(() => File.OpenRead(path), start))
            using (Stream whole = Seekable(from, Path.GetFileName(path)))
                if (whole != null) using (var zip = new ZipArchive(whole, ZipArchiveMode.Read, true)) Zip(zip, "", 0, size);
        }

        /// <summary>What unpacks to more than this, and to this many times its size, is made to overload whoever opens it. (The most in 378 real mods: 42 times for a file, 30 for a mod.)</summary>
        const long BombFile = 50L * 1024 * 1024, BombZip = 500L * 1024 * 1024;
        const int BombTimes = 200;

        void Zip(ZipArchive zip, string inside, int deep, long size)
        {
            void Bad(string what) => Add("badzip", true, (inside.Length > 0 ? inside + " " : "") + what);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long all = 0;
            if (zip.Comment.Length > 1024) Bad("has an unusually long comment attached");
            foreach (ZipArchiveEntry e in zip.Entries)
            {
                string name = e.FullName.Replace('\\', '/');
                bool folder = name.EndsWith("/", StringComparison.Ordinal);
                all += e.Length;
                if (Trick(name) is string why) Bad(Cut(name) + ": " + why);
                // Two files under one name: one program reads the first, another one the last.
                if (!folder && !names.Add(name)) Bad(Cut(name) + ": is in the zip twice");
                if (e.Length > BombFile && e.Length / BombTimes > e.CompressedLength) Bad(Cut(name) + ": unpacks to " + e.Length / 1024 / 1024 + " MB from only " + e.CompressedLength / 1024 + " KB");
                if (e.CompressedLength > e.Length + e.Length / 50 + 256) Bad(Cut(name) + ": is bigger than the zip claims");
                if (folder && e.Length == 0 && e.CompressedLength < 16) continue;
                if (!OneFile(inside + e.FullName, e.Open, deep)) break;
            }
            if (all > BombZip && all / BombTimes > size) Bad("unpacks to " + all / 1024 / 1024 + " MB from only " + size / 1024 + " KB");
        }

        /// <summary>What is wrong with a file's name in a zip; null: nothing.</summary>
        static string Trick(string name)
        {
            if (name.StartsWith("/", StringComparison.Ordinal) || name.IndexOf(':') >= 0 || name.Split('/').Contains("..")) return "would be unpacked outside the mod's own folder";
            foreach (char c in name)
                if (c < 0x20 || c >= 0x200B && c <= 0x200F || c >= 0x202A && c <= 0x202E || c >= 0x2060 && c <= 0x2069) return "has invisible characters in its name";
            return name.Split('/').Any(p => p.Length > 0 && (p[p.Length - 1] == ' ' || p[p.Length - 1] == '.')) ? "has a name that Windows would change (it ends in a space or a dot)" : null;
        }

        static readonly HashSet<string> ScriptEndings = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".exe", ".bat", ".cmd", ".ps1", ".vbs", ".sh", ".msi", ".scr", ".jar",
            ".com", ".pif", ".cpl", ".hta", ".wsf", ".vbe", ".jse", ".psm1", ".reg", ".lnk", ".py", ".command", ".desktop", ".appimage"
        };
        /// <summary>Endings under which a program is what it says it is. (Not the scripts': a program called .py or .lnk is disguised.)</summary>
        static readonly HashSet<string> ProgramEndings = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".exe", ".scr", ".com", ".pif", ".cpl", ".appimage" };
        static readonly HashSet<string> NativeEndings = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".dll", ".so", ".dylib" };

        /// <summary>Looks at one file. One that can't be read is noted and doesn't keep the others from being read. False: there are too many, stop.</summary>
        bool OneFile(string name, System.Func<Stream> open, int deep)
        {
            if (++files > MostFiles) { Unread.Add("too many files: only the first " + MostFiles + " were checked"); return false; }
            try { Look(name, open, deep); }
            catch (Exception e) { Unread.Add(name + ": damaged or locked (" + e.GetType().Name + ")"); }
            return true;
        }

        /// <summary>Reads what the author says. A mistake in it is the author's to mend and says nothing about the mod, so it is no "couldn't be read".</summary>
        void Reasons(System.Func<Stream> open)
        {
            var text = new byte[MostReasons];
            int n;
            using (Stream s = open()) n = Fill(s, text);
            if (n == MostReasons) { ReasonTrouble.Add("the file is too long (64 KB at most)"); return; }
            int start = n >= 3 && text[0] == 0xEF && text[1] == 0xBB && text[2] == 0xBF ? 3 : 0;
            try
            {
                using (JsonDocument json = JsonDocument.Parse(new ReadOnlyMemory<byte>(text, start, n - start), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }))
                {
                    if (json.RootElement.ValueKind != JsonValueKind.Object) { ReasonTrouble.Add("the file must look like { \"web\": \"why\" }"); return; }
                    foreach (JsonProperty p in json.RootElement.EnumerateObject())
                    {
                        string id = p.Name.Trim().ToLowerInvariant();
                        if (!Ids.Contains(id)) ReasonTrouble.Add("\"" + Cut(Plain(p.Name)) + "\" isn't a name the scan knows");
                        else if (p.Value.ValueKind != JsonValueKind.String || Plain(p.Value.GetString()).Length == 0) ReasonTrouble.Add("\"" + id + "\" needs a text");
                        else
                        {
                            string why = Plain(p.Value.GetString());
                            if (why.Length > MostReason) { ReasonTrouble.Add("\"" + id + "\" is longer than " + MostReason + " characters and was cut off"); why = why.Substring(0, MostReason).TrimEnd() + "..."; }
                            reasons[id] = why;
                        }
                    }
                }
            }
            catch (Exception e) when (e is JsonException || e is InvalidOperationException) { ReasonTrouble.Add("the file isn't correct JSON: " + e.Message); }
        }

        /// <summary>A text from a mod as one plain line: no formatting tags, no hidden or direction-changing characters, and no quote mark that would end it early.</summary>
        static string Plain(string s)
        {
            var b = new StringBuilder();
            foreach (char c in s ?? "")
                switch (char.GetUnicodeCategory(c))
                {
                    case UnicodeCategory.Control: case UnicodeCategory.LineSeparator: case UnicodeCategory.ParagraphSeparator: case UnicodeCategory.SpaceSeparator: b.Append(' '); break;
                    case UnicodeCategory.Format: case UnicodeCategory.PrivateUse: case UnicodeCategory.Surrogate: case UnicodeCategory.OtherNotAssigned: break;
                    default: b.Append(c == '<' ? '(' : c == '>' ? ')' : c == '"' || c == '\u201C' || c == '\u201D' ? '\'' : c); break;
                }
            return Regex.Replace(b.ToString(), " {2,}", " ").Trim();
        }

        void Look(string name, System.Func<Stream> open, int deep)
        {
            if (deep == 0 && name.Equals(ReasonsFile, StringComparison.OrdinalIgnoreCase)) Reasons(open);
            string ending = Path.GetExtension(name);
            fileNames.Add(Path.GetFileName(name));
            if (ScriptEndings.Contains(ending)) Add("scripts", false, name);
            // (What a zip says about a file's length isn't gone by: it can say anything.)
            if (ending.Equals(".cs", StringComparison.OrdinalIgnoreCase))
            {
                using (Stream s = open())
                {
                    var text = new byte[MostSource];
                    int n = Fill(s, text);
                    if (n == 0) return;
                    if (n == MostSource) Unread.Add(name + ": too long, only the first part was read");
                    CodeFiles++;
                    using (var r = new StreamReader(new MemoryStream(text, 0, n))) Source(r.ReadToEnd(), name);
                }
                return;
            }
            var head = new byte[4];
            using (Stream s = open()) if (Fill(s, head) < 4) return;
            bool windows = head[0] == 'M' && head[1] == 'Z', linux = head[0] == 0x7F && head[1] == 'E' && head[2] == 'L' && head[3] == 'F';
            bool code = NativeEndings.Contains(ending) || name.IndexOf(".so.", StringComparison.OrdinalIgnoreCase) > 0;
            // A Mac's programs and libraries. (The "fat" kind starts like a Java class file, so that one only counts with a library's ending.)
            bool mac = (head[0] == 0xCF || head[0] == 0xCE) && head[1] == 0xFA && head[2] == 0xED && head[3] == 0xFE
                || code && head[0] == 0xCA && head[1] == 0xFE && head[2] == 0xBA && head[3] == 0xBE;
            if (mac) { bool plain = ProgramEndings.Contains(ending) || ending.Length == 0; Add(code ? "native" : plain ? "scripts" : "disguised", !code && !plain, name); return; }
            // A program for Linux or a script that says what runs it, under a name with no ending.
            if ((linux && !code || head[0] == '#' && head[1] == '!') && ending.Length == 0) Add("scripts", false, name);
            if (head[0] == 'P' && head[1] == 'K' && head[2] == 3 && head[3] == 4) { using (Stream s = open()) Inner(s, name, deep + 1); return; }
            if (head[0] == '7' && head[1] == 'z' && head[2] == 0xBC && head[3] == 0xAF || head[0] == 'R' && head[1] == 'a' && head[2] == 'r' && head[3] == '!') { Unread.Add(name + ": a .7z or .rar archive, which can't be opened for checking"); return; }
            if (!windows && !linux)
            {
                if (Kinds.TryGetValue(ending, out string[] starts) && !starts.Any(k => StartsLike(head, k)) && !Kinds.Values.Any(v => v.Any(k => StartsLike(head, k)))) Add("wrongkind", false, name);
                Inside(name, open, deep);
                return;
            }
            if (!windows)
            {
                if (linux && code) Add("native", false, name);
                else if (linux && !ProgramEndings.Contains(ending) && ending.Length > 0) Add("disguised", true, name);
                return;
            }
            if (!code && !ProgramEndings.Contains(ending)) Add("disguised", true, name);
            using (Stream s = open())
            using (Stream whole = Seekable(s, name))
                if (whole != null)
                {
                    if (whole.Length >= 64) Dll(whole, name, deep);
                    else Unread.Add(name + ": looks like a program that is cut off or damaged");
                }
        }

        /// <summary>How pictures, sounds and letter types begin, whatever they are called. (One kind under another's ending is common and harmless.)</summary>
        static readonly Dictionary<string, string[]> Kinds = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { ".png", new[] { "\u0089PNG" } }, { ".jpg", new[] { "\u00FF\u00D8\u00FF" } }, { ".jpeg", new[] { "\u00FF\u00D8\u00FF" } }, { ".gif", new[] { "GIF8" } }, { ".ogg", new[] { "OggS" } },   // font-ok: the first bytes of a file, never shown
            { ".wav", new[] { "RIFF" } }, { ".webp", new[] { "RIFF" } }, { ".dds", new[] { "DDS " } }, { ".ttf", new[] { "\0\u0001\0\0", "true", "ttcf" } }, { ".otf", new[] { "OTTO" } }   // font-ok: the first bytes of a file, never shown
        };
        static bool StartsLike(byte[] head, string kind)
        {
            for (int i = 0; i < kind.Length; i++) if (head[i] != kind[i]) return false;
            return true;
        }

        static readonly byte[] SevenZip = { (byte)'7', (byte)'z', 0xBC, 0xAF, 0x27, 0x1C }, Rar = { (byte)'R', (byte)'a', (byte)'r', (byte)'!', 0x1A, 0x07 }, LinuxProgram = { 0x7F, (byte)'E', (byte)'L', (byte)'F', 2, 1, 1 },
            ZipStart = { (byte)'P', (byte)'K', 3, 4 }, ZipEnd = { (byte)'P', (byte)'K', 5, 6 };
        /// <summary>How a Windows program begins when it is written as text (base64). Put together here, so that the scan doesn't find itself.</summary>
        static readonly string ProgramAsText = string.Concat("TVqQ", "AAMAAAAE", "AAAA");
        static readonly byte[] ProgramAsTextBytes = Encoding.ASCII.GetBytes(ProgramAsText);
        const int Overlap = 4200;
        byte[] looking;

        /// <summary>
        /// Looks through a whole file that isn't code for a program or a packed file further in: behind a picture's end, say. Each
        /// kind is checked by more than its first letters, so that it isn't found by chance in a large picture.
        /// </summary>
        void Inside(string name, System.Func<Stream> open, int deep)
        {
            looking = looking ?? new byte[1024 * 1024];
            long program = -1, zip = -1, zipEnd = -1, passed = 0;
            string other = null;
            using (Stream s = open())
                for (int have = 0; ; )
                {
                    int n = 0, total = have;
                    while (total < looking.Length && (n = s.Read(looking, total, looking.Length - total)) > 0) { total += n; unpacked += n; }
                    bool last = total < looking.Length;
                    int until = last ? total : total - Overlap;
                    var all = new ReadOnlySpan<byte>(looking, 0, total);
                    for (int i = 0; program < 0 && i < until; )
                    {
                        int at = all.Slice(i, until - i).IndexOf((byte)'M');
                        if (at < 0) break;
                        i += at;
                        if (WindowsProgram(all.Slice(i))) program = passed + i;
                        i++;
                    }
                    int Find(ReadOnlySpan<byte> here, byte[] what) => here.Slice(0, Math.Min(here.Length, until + what.Length - 1)).IndexOf(what);
                    if (zip < 0 && Find(all, ZipStart) is int z && z >= 0) zip = passed + z;
                    if (all.Slice(0, Math.Min(total, until + 3)).LastIndexOf(ZipEnd) is int e && e >= 0) zipEnd = passed + e;
                    if (other == null)
                        other = Find(all, SevenZip) >= 0 || Find(all, Rar) >= 0 ? "a hidden archive (.7z or .rar)" : Find(all, LinuxProgram) >= 0 ? "a hidden Linux program" : Find(all, ProgramAsTextBytes) >= 0 ? "a program stored as text" : null;
                    if (last) break;
                    passed += until;
                    Buffer.BlockCopy(looking, until, looking, 0, total - until);
                    have = total - until;
                    if (passed > MostBytes || unpacked > MostInAll) { Unread.Add(name + ": too large"); break; }
                }
            if (other != null) Add("stowaway", true, name + ": " + other);
            if (program >= 0)
            {
                Add("stowaway", true, name + ": a hidden program, starting at byte " + program);
                using (Stream s = From(open, program)) using (Stream whole = Seekable(s, name)) if (whole != null) Dll(whole, name, deep + 1);
            }
            else if (zip >= 0 && zipEnd > zip)
            {
                Add("stowaway", true, name + ": a hidden zip, starting at byte " + zip);
                using (Stream s = From(open, zip)) Inner(s, name, deep + 1);
            }
        }

        static bool WindowsProgram(ReadOnlySpan<byte> d)
        {
            if (d.Length < 70 || d[1] != 'Z') return false;
            int at = BitConverter.ToInt32(d.Slice(60, 4));
            if (at < 64 || at > Overlap - 8 || at + 6 > d.Length) return false;
            if (d[at] != 'P' || d[at + 1] != 'E' || d[at + 2] != 0 || d[at + 3] != 0) return false;
            int machine = d[at + 4] | d[at + 5] << 8;
            return machine == 0x14C || machine == 0x8664 || machine == 0xAA64 || machine == 0x1C4;
        }

        /// <summary>A file from some place on. A stream that is handed on is never a file on the disk, which would be read from its beginning.</summary>
        static Stream From(System.Func<Stream> open, long at)
        {
            Stream s = open();
            var some = new byte[Piece];
            int n;
            while (at > 0 && (n = s.Read(some, 0, (int)Math.Min(some.Length, at))) > 0) at -= n;
            return new BufferedStream(s, Piece);
        }

        /// <summary>A zip inside the mod: what is in it is looked at like the rest.</summary>
        void Inner(Stream from, string name, int deep)
        {
            if (deep > MostDeep) { Unread.Add(name + ": a zip inside too many other zips"); return; }
            int before = CodeFiles;
            using (Stream whole = Seekable(from, name))
            {
                if (whole == null) return;
                using (var zip = new ZipArchive(whole, ZipArchiveMode.Read, true)) Zip(zip, name + "/", deep, whole.Length);
            }
            if (CodeFiles > before) Add("packed", false, name);
        }

        static int Fill(Stream s, byte[] into)
        {
            int at = 0, n;
            while (at < into.Length && (n = s.Read(into, at, into.Length - at)) > 0) at += n;
            return at;
        }

        /// <summary>
        /// A stream that can be read in any order, with everything that comes out of this one (or its next <paramref name="most"/>
        /// bytes), copied a piece at a time. Null, and a note, when it is too much.
        /// </summary>
        Stream Seekable(Stream from, string name, long most = long.MaxValue, byte[] first = null)
        {
            if (first == null && most == long.MaxValue && from is FileStream file)
            {
                if (file.Length <= int.MaxValue) return file;
                Unread.Add(name + ": too large");
                return null;
            }
            Stream into = new MemoryStream();
            try
            {
                if (first != null) into.Write(first, 0, first.Length);
                var some = new byte[Piece];
                int n;
                while (most > 0 && (n = from.Read(some, 0, (int)Math.Min(some.Length, most))) > 0)
                {
                    most -= n;
                    unpacked += n;
                    if (into.Length + n > MostBytes || unpacked > MostInAll) { into.Dispose(); Unread.Add(name + ": too large"); return null; }
                    if (into is MemoryStream && into.Length + n > InMemory)
                    {
                        Stream memory = into;
                        into = new FileStream(Path.Combine(Path.GetTempPath(), "modscan-" + Guid.NewGuid().ToString("N") + ".tmp"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, Piece, FileOptions.DeleteOnClose);
                        memory.Position = 0;
                        memory.CopyTo(into, Piece);
                        memory.Dispose();
                    }
                    into.Write(some, 0, n);
                }
                into.Flush();
                into.Position = 0;
                return into;
            }
            catch { into.Dispose(); throw; }
        }

        // ---------------------------------------------------------------- one DLL

        /// <summary>One step of a method's code, with what it names.</summary>
        sealed class Step
        {
            public OpCode Op;
            public int Number;
            /// <summary>Text for a string; the full name of the type and the name of the member for a call or field.</summary>
            public string Text, Type, Member;
            /// <summary>How many values a call takes off the stack (with the object it is called on) and whether it gives one back.</summary>
            public int Takes;
            public bool Gives;
            public string FirstParameter;
            /// <summary>The mod's own method, when it is one.</summary>
            public MethodDefinitionHandle Own;
            /// <summary>Where it stands in the method, where the next one does, and where a switch may go.</summary>
            public int At, Next;
            public int[] Ways;
        }

        sealed class Method
        {
            public string Name, TypeName;
            public List<Step> Steps = new List<Step>();
            public HashSet<MethodDefinitionHandle> Calls = new HashSet<MethodDefinitionHandle>();
            /// <summary>The types of what it is given, with the object it is called on first.</summary>
            public string[] Given = new string[0];
            /// <summary>It can be called without being named: through a base class or an interface.</summary>
            public bool Open;
            /// <summary>The last thing it is given is a message from another player's game.</summary>
            public bool Gets;
            /// <summary>Where code stands that runs after an error, and how many values it finds.</summary>
            public List<(int at, int values)> Handlers = new List<(int, int)>();
        }

        static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)).GroupBy(o => o.Value).ToDictionary(g => g.Key, g => g.First());

        void Dll(Stream from, string file, int depth)
        {
            string outer = library;
            try
            {
                using (var pe = new PEReader(from, PEStreamOptions.LeaveOpen))
                {
                    if (!pe.HasMetadata) { Add("native", false, file); return; }
                    foreach (SectionHeader part in pe.PEHeaders.SectionHeaders)
                        if (part.SizeOfRawData > 0 && (long)part.PointerToRawData + part.SizeOfRawData > from.Length) { Unread.Add(file + ": is cut off"); break; }
                    CodeFiles++;
                    MetadataReader md = pe.GetMetadataReader();
                    bool game = md.AssemblyReferences.Any(h => Game.IsMatch(md.GetString(md.GetAssemblyReference(h).Name)));
                    library = game ? null : Path.GetFileName(file);
                    anyOwn |= game;
                    Dictionary<MethodDefinitionHandle, Method> methods = ReadMethods(pe, md);
                    Look(md, methods, file);
                    Hidden(md, methods, file);
                    if (depth < MostDeep) Resources(pe, md, from, file, depth);
                }
            }
            catch (BadImageFormatException)
            {
                // The game may still be able to load it: tools that hide code break these tables on purpose.
                Unread.Add(file + ": is damaged");
                Unclear(file + ": can't be read the normal way");
            }
            catch (Exception e) { Unread.Add(file + ": damaged or locked (" + e.GetType().Name + ")"); }
            finally { library = outer; }
        }

        /// <summary>What a DLL that has to do with the game refers to (Harmony changes the game without naming it).</summary>
        static readonly Regex Game = new Regex(@"^(Vintagestory\w*|VS(SurvivalMod|Essentials|CreativeMod)|0Harmony)$", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        Dictionary<MethodDefinitionHandle, Method> ReadMethods(PEReader pe, MetadataReader md)
        {
            var all = new Dictionary<MethodDefinitionHandle, Method>();
            // Code that waits (async) or gives things one by one is moved by the compiler into a class of its own.
            var moved = new Dictionary<TypeDefinitionHandle, MethodDefinitionHandle>();
            foreach (TypeDefinitionHandle th in md.TypeDefinitions)
            {
                TypeDefinition t = md.GetTypeDefinition(th);
                if (md.GetString(t.Name).IndexOf(">d__", StringComparison.Ordinal) < 0) continue;
                foreach (MethodDefinitionHandle mh in t.GetMethods()) if (md.GetString(md.GetMethodDefinition(mh).Name) == "MoveNext") moved[th] = mh;
            }
            foreach (MethodDefinitionHandle mh in md.MethodDefinitions)
            {
                MethodDefinition d = md.GetMethodDefinition(mh);
                var m = new Method { Name = md.GetString(d.Name), TypeName = TypeName(md, d.GetDeclaringType()) };
                all[mh] = m;
                if (d.RelativeVirtualAddress == 0 || (d.ImplAttributes & MethodImplAttributes.CodeTypeMask) != MethodImplAttributes.IL) continue;
                byte[] il;
                try
                {
                    MethodBodyBlock body = pe.GetMethodBody(d.RelativeVirtualAddress);
                    il = body.GetILBytes();
                    foreach (ExceptionRegion e in body.ExceptionRegions)
                    {
                        m.Handlers.Add((e.HandlerOffset, e.Kind == ExceptionRegionKind.Catch || e.Kind == ExceptionRegionKind.Filter ? 1 : 0));
                        if (e.Kind == ExceptionRegionKind.Filter) m.Handlers.Add((e.FilterOffset, 1));
                    }
                    MethodSignature<string> sig = d.DecodeSignature(Names.One, null);
                    m.Open = (d.Attributes & MethodAttributes.Virtual) != 0;
                    m.Given = (sig.Header.IsInstance ? new[] { m.TypeName } : new string[0]).Concat(sig.ParameterTypes).ToArray();
                }
                catch (BadImageFormatException) { broken++; continue; }
                if (il == null) continue;
                try { Decode(md, il, m, moved); } catch (Exception) { broken++; }
            }
            return all;
        }

        /// <summary>Methods whose code couldn't be read.</summary>
        int broken;

        static void Decode(MetadataReader md, byte[] il, Method m, Dictionary<TypeDefinitionHandle, MethodDefinitionHandle> moved)
        {
            int at = 0;
            while (at < il.Length)
            {
                int began = at;
                short value = il[at++];
                if (value == 0xFE && at < il.Length) value = (short)(0xFE00 | il[at++]);
                if (!OpCodesByValue.TryGetValue(value, out OpCode op)) throw new InvalidDataException();
                var s = new Step { Op = op };
                switch (op.OperandType)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineI: case OperandType.ShortInlineBrTarget: s.Number = (sbyte)il[at]; at += 1; break;
                    case OperandType.ShortInlineVar: s.Number = il[at]; at += 1; break;
                    case OperandType.InlineVar: s.Number = BitConverter.ToUInt16(il, at); at += 2; break;
                    case OperandType.InlineI8: case OperandType.InlineR: at += 8; break;
                    case OperandType.InlineSwitch:
                        s.Ways = new int[Math.Min(BitConverter.ToInt32(il, at), il.Length / 4)];
                        at += 4;
                        for (int w = 0; w < s.Ways.Length; w++, at += 4) s.Ways[w] = BitConverter.ToInt32(il, at);
                        break;
                    default:
                        s.Number = BitConverter.ToInt32(il, at);
                        at += 4;
                        if (op.OperandType == OperandType.InlineString) s.Text = md.GetUserString(MetadataTokens.UserStringHandle(s.Number & 0xFFFFFF));
                        else if (op.OperandType == OperandType.InlineMethod || op.OperandType == OperandType.InlineField || op.OperandType == OperandType.InlineTok || op.OperandType == OperandType.InlineType)
                            Name(md, MetadataTokens.EntityHandle(s.Number), s, m, moved);
                        break;
                }
                s.At = began;
                s.Next = at;
                if (op != OpCodes.Nop) m.Steps.Add(s);
            }
        }

        static void Name(MetadataReader md, EntityHandle h, Step s, Method m, Dictionary<TypeDefinitionHandle, MethodDefinitionHandle> moved)
        {
            if (h.IsNil) return;
            void Shape(MethodSignature<string> sig)
            {
                s.Takes = sig.ParameterTypes.Length + (sig.Header.IsInstance && s.Op != OpCodes.Newobj ? 1 : 0);
                s.Gives = s.Op == OpCodes.Newobj || sig.ReturnType != "System.Void";
                s.FirstParameter = sig.ParameterTypes.Length > 0 ? sig.ParameterTypes[0] : null;
            }
            void MovedCode(TypeDefinitionHandle t) { if (moved.TryGetValue(t, out MethodDefinitionHandle code)) m.Calls.Add(code); }
            switch (h.Kind)
            {
                case HandleKind.MethodSpecification:
                    Name(md, md.GetMethodSpecification((MethodSpecificationHandle)h).Method, s, m, moved);
                    break;
                case HandleKind.MethodDefinition:
                    {
                        var own = (MethodDefinitionHandle)h;
                        MethodDefinition d = md.GetMethodDefinition(own);
                        s.Own = own;
                        s.Type = TypeName(md, d.GetDeclaringType());
                        s.Member = md.GetString(d.Name);
                        Shape(d.DecodeSignature(Names.One, null));
                        m.Calls.Add(own);
                        MovedCode(d.GetDeclaringType());
                        break;
                    }
                case HandleKind.MemberReference:
                    {
                        MemberReference r = md.GetMemberReference((MemberReferenceHandle)h);
                        s.Member = md.GetString(r.Name);
                        s.Type = r.Parent.Kind == HandleKind.TypeReference ? TypeName(md, (TypeReferenceHandle)r.Parent)
                            : r.Parent.Kind == HandleKind.TypeSpecification ? md.GetTypeSpecification((TypeSpecificationHandle)r.Parent).DecodeSignature(Names.One, null)
                            : r.Parent.Kind == HandleKind.TypeDefinition ? TypeName(md, (TypeDefinitionHandle)r.Parent) : "?";
                        if (r.GetKind() == MemberReferenceKind.Method) Shape(r.DecodeMethodSignature(Names.One, null));
                        break;
                    }
                case HandleKind.FieldDefinition:
                    {
                        FieldDefinition f = md.GetFieldDefinition((FieldDefinitionHandle)h);
                        s.Type = TypeName(md, f.GetDeclaringType());
                        s.Member = md.GetString(f.Name);
                        MovedCode(f.GetDeclaringType());
                        break;
                    }
                case HandleKind.TypeDefinition: s.Type = TypeName(md, (TypeDefinitionHandle)h); MovedCode((TypeDefinitionHandle)h); break;
                case HandleKind.TypeReference: s.Type = TypeName(md, (TypeReferenceHandle)h); break;
            }
        }

        static string TypeName(MetadataReader md, TypeDefinitionHandle h)
        {
            TypeDefinition t = md.GetTypeDefinition(h);
            string name = md.GetString(t.Name);
            TypeDefinitionHandle outer = t.GetDeclaringType();
            if (!outer.IsNil) return TypeName(md, outer) + "." + name;
            string space = md.GetString(t.Namespace);
            return space.Length > 0 ? space + "." + name : name;
        }

        static string TypeName(MetadataReader md, TypeReferenceHandle h)
        {
            TypeReference t = md.GetTypeReference(h);
            string space = md.GetString(t.Namespace), name = md.GetString(t.Name);
            if (t.ResolutionScope.Kind == HandleKind.TypeReference) return TypeName(md, (TypeReferenceHandle)t.ResolutionScope) + "." + name;
            return space.Length > 0 ? space + "." + name : name;
        }

        /// <summary>Turns the types in a signature into names.</summary>
        sealed class Names : ISignatureTypeProvider<string, object>
        {
            public static readonly Names One = new Names();
            public string GetArrayType(string t, ArrayShape shape) => t + "[,]";
            public string GetByReferenceType(string t) => t;
            public string GetFunctionPointerType(MethodSignature<string> s) => "?";
            public string GetGenericInstantiation(string t, ImmutableArray<string> of) => t;
            public string GetGenericMethodParameter(object c, int i) => "?";
            public string GetGenericTypeParameter(object c, int i) => "?";
            public string GetModifiedType(string m, string t, bool required) => t;
            public string GetPinnedType(string t) => t;
            public string GetPointerType(string t) => t + "*";
            public string GetPrimitiveType(PrimitiveTypeCode c) => "System." + c;
            public string GetSZArrayType(string t) => t + "[]";
            public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k) => TypeName(r, h);
            public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k) => TypeName(r, h);
            public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte k) => "?";
        }

        // ---------------------------------------------------------------- what the code can do

        static string At(Method m)
        {
            // "Mod.Class.<Method>d__3.MoveNext" is Class.Method to anybody who reads it.
            Match inner = Regex.Match(m.TypeName, @"^(.*?)\.<(\w+)>[a-z]__");
            if (inner.Success) return inner.Groups[1].Value + "." + inner.Groups[2].Value;
            string name = m.Name;
            Match lambda = Regex.Match(name, @"^<(\w+)>");
            if (lambda.Success) name = lambda.Groups[1].Value;
            return Regex.Replace(m.TypeName, @"\.<>.*$", "") + "." + name;
        }

        static bool Under(string type, string space) => type != null && type.StartsWith(space, StringComparison.Ordinal);

        static readonly HashSet<string> Spying = new HashSet<string>(StringComparer.Ordinal)
        {
            "WriteProcessMemory", "ReadProcessMemory", "CreateRemoteThread", "VirtualAllocEx", "NtWriteVirtualMemory", "QueueUserAPC", "SetWindowsHookEx", "SetWindowsHookExA", "SetWindowsHookExW",
            "NtReadVirtualMemory", "NtCreateThreadEx", "RtlCreateUserThread", "CreateRemoteThreadEx", "SetThreadContext", "NtUnmapViewOfSection", "GetAsyncKeyState", "GetKeyboardState", "RegisterRawInputDevices",
            "process_vm_readv", "process_vm_writev", "ptrace", "task_for_pid", "mach_vm_write", "CGEventTapCreate"
        };
        /// <summary>The system's own functions, by what they are for: a mod that calls them directly doesn't need the classes the scan knows.</summary>
        static readonly Dictionary<string, string> NativeFor = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "ShellExecuteW", "programs" }, { "ShellExecuteA", "programs" }, { "ShellExecuteExW", "programs" }, { "ShellExecuteExA", "programs" }, { "ShellExecute", "programs" }, { "ShellExecuteEx", "programs" },
            { "CreateProcessW", "programs" }, { "CreateProcessA", "programs" }, { "CreateProcess", "programs" }, { "CreateProcessAsUserW", "programs" }, { "WinExec", "programs" },
            { "system", "programs" }, { "popen", "programs" }, { "execv", "programs" }, { "execve", "programs" }, { "execvp", "programs" }, { "execl", "programs" }, { "posix_spawn", "programs" }, { "posix_spawnp", "programs" }, { "fork", "programs" },
            { "ExitProcess", "closes" }, { "TerminateProcess", "closes" }, { "_exit", "closes" }, { "exit", "closes" }, { "abort", "closes" }, { "kill", "closes" },
            { "LoadLibrary", "native" }, { "LoadLibraryW", "native" }, { "LoadLibraryA", "native" }, { "LoadLibraryEx", "native" }, { "LoadLibraryExW", "native" }, { "LoadLibraryExA", "native" }, { "dlopen", "native" },
            { "VirtualProtect", "native" }, { "VirtualProtectEx", "native" }, { "mprotect", "native" }, { "mach_vm_protect", "native" },
            { "CryptUnprotectData", "secrets" }, { "CredEnumerateW", "secrets" }, { "CredEnumerateA", "secrets" }, { "CredEnumerate", "secrets" }, { "SecItemCopyMatching", "secrets" }, { "SecKeychainFindGenericPassword", "secrets" },
            { "CredReadW", "credstore" }, { "CredReadA", "credstore" }, { "CredRead", "credstore" },
            { "GetClipboardData", "clipboard" }, { "BitBlt", "screen" }, { "PrintWindow", "screen" },
            { "alcCaptureOpenDevice", "microphone" }, { "waveInOpen", "microphone" }
        };
        static readonly Regex Address = new Regex(@"\b(?:https?|wss?)://([A-Za-z0-9.\-]+\.[A-Za-z]{2,}|\d{1,3}(?:\.\d{1,3}){3})", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        /// <summary>Files browsers, wallets and chat programs keep passwords and logins in.</summary>
        // (Written with ~ in them, or the scan would find its own list in the mods that bring it.)
        static readonly Regex Secrets = new Regex(@"(Log~in Data|log~ins\.json|ke~y[34]\.db|coo~kies\.sqlite|wal~let\.dat|User Da~ta[\\/]+Default|Local Stor~age[\\/]+leveldb|disc~ord(canary|ptb)?[\\/]+Local|[\\/]\.ss~h\b|id_r~sa|Exo~dus[\\/]+exodus\.wal~let)".Replace("~", ""), RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        /// <summary>The game's crash reports, and the part of the game that writes them.</summary>
        static readonly Regex CrashFiles = new Regex("(client-cra~sh|server-cra~sh|Crash~Reporter)".Replace("~", ""), RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly HashSet<string> LoginNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "session~key".Replace("~", ""), "session~signature".Replace("~", ""), "mp~token".Replace("~", "") };
        /// <summary>A player's number as the game writes it: 24 characters.</summary>
        static readonly Regex PlayerNumber = new Regex(@"^[A-Za-z0-9+/]{24}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        // (These too are written with ~ in them.)
        /// <summary>A chat channel's own address for messages from outside: whoever has it gets what is sent there.</summary>
        static readonly Regex Webhook = new Regex(@"(disc~ord(app)?\.com/api/web~hooks/\d+|hooks\.sl~ack\.com/services/\w+|api\.tele~gram\.org/bot\d+)".Replace("~", ""), RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        /// <summary>Places where anybody can put a text or a file under no name, or that lead to somewhere else.</summary>
        static readonly Regex OddHost = new Regex(@"(^|\.)(paste~bin\.com|paste\.ee|haste~bin\.com|rentry\.co|ghost~bin\.\w+|dpaste\.\w+|trans~fer\.sh|file\.io|gofile\.io|anon~files\.com|cat~box\.moe|bit\.ly|tiny~url\.com|is\.gd|cutt\.ly|ng~rok\.io|ng~rok-free\.app|ng~rok\.app|trycloud~flare\.com|duck~dns\.org|web~hook\.site|request~bin\.\w+)$".Replace("~", ""), RegexOptions.Compiled | RegexOptions.CultureInvariant);
        static readonly Regex AutoStart = new Regex(@"(CurrentVersion\\+R~un(Once)?\b|\.config/auto~start|Library/Launch~Agents)".Replace("~", ""), RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        /// <summary>Classes that a mod with nothing to hide simply uses, instead of asking for them by name.</summary>
        static readonly Regex AskedByName = new Regex(@"^(System\.Diagnostics\.Pro~cess(StartInfo)?|System\.Net\.Http\.Http~Client|System\.Net\.Web~Client|System\.Net\.Sockets\.(Tcp~Client|Soc~ket)|Microsoft\.Win32\.Reg~istry)(,.*)?$".Replace("~", ""), RegexOptions.Compiled | RegexOptions.CultureInvariant);

        static readonly Regex ProgramName = new Regex(@"(?:^|[\\/])([^\\/:*?""<>|{}]+\.(?:exe|bat|cmd|ps1|msi|scr))$", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        /// <summary>Programs that are on the computer anyway: the system's own, and the game.</summary>
        static readonly Regex EverywhereProgram = new Regex(@"^(explorer|cmd|powershell|pwsh|notepad|rundll32|taskkill|tasklist|where|wmic|regsvr32|dotnet|vintagestory(server)?|\.\w+)(\.exe)?$", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Names set aside for tests and examples: nobody can own one, so no mod reaches anything there. (Only whole names and endings: "test.com" is a real site.)</summary>
        static readonly Regex NoSite = new Regex(@"(^|\.)(test|example|invalid|localhost)$|^(www\.)?example\.(com|net|org)$", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>An address that is only numbers, and not this computer's or the home network's.</summary>
        static bool BareNumber(string host)
        {
            string[] p = host.Split('.');
            if (p.Length != 4 || !p.All(x => byte.TryParse(x, out _))) return false;
            byte a = byte.Parse(p[0]), b = byte.Parse(p[1]);
            return !(a == 0 || a == 10 || a == 127 || a >= 224 || a == 192 && b == 168 || a == 172 && b >= 16 && b < 32 || a == 169 && b == 254);
        }

        static bool ReadsFile(Step s) => s.Own.IsNil && s.Member != null && (s.Type == "System.IO.File" && (s.Member.StartsWith("Read", StringComparison.Ordinal) || s.Member.StartsWith("Open", StringComparison.Ordinal) || s.Member == "Copy")
            || (s.Type == "System.IO.FileStream" || s.Type == "System.IO.StreamReader") && s.Member == ".ctor");

        /// <summary>A call that writes, moves or deletes files. Saving: one that could put a program on the disk.</summary>
        static bool ChangesFiles(Step s, out bool saves)
        {
            saves = false;
            string m = s.Member;
            switch (s.Type)
            {
                case "System.IO.File":
                    saves = m.StartsWith("WriteAllBytes", StringComparison.Ordinal) || m == "Create" || m == "OpenWrite" || m == "Open";
                    return saves || m.StartsWith("WriteAll", StringComparison.Ordinal) || m.StartsWith("AppendAll", StringComparison.Ordinal) || m == "CreateText" || m == "AppendText" || m == "Copy" || m == "Move" || m == "Delete" || m == "Replace"
                        || m == "SetUnixFileMode" || m == "SetAttributes" || m == "CreateSymbolicLink" || m == "OpenHandle";
                case "System.IO.Directory": return m == "Delete" || m == "Move";
                case "System.IO.FileInfo": saves = m == "Create" || m == "OpenWrite" || m == "Open"; return saves || m == "Delete" || m == "MoveTo" || m == "CopyTo" || m == "CreateText" || m == "AppendText" || m == "Replace";
                case "System.IO.DirectoryInfo": return m == "Delete" || m == "MoveTo";
                case "System.IO.FileStream": return saves = m == ".ctor";
                case "System.IO.StreamWriter": return m == ".ctor" && s.FirstParameter == "System.String";
                case "System.Net.WebClient": return saves = m.StartsWith("DownloadFile", StringComparison.Ordinal);
                case "System.IO.Compression.ZipFile": saves = m.StartsWith("ExtractToDirectory", StringComparison.Ordinal); return saves || m == "CreateFromDirectory" || m == "Open";
                case "System.Formats.Tar.TarFile": return saves = m.StartsWith("ExtractToDirectory", StringComparison.Ordinal);
                case "ICSharpCode.SharpZipLib.Zip.FastZip": return saves = m == "ExtractZip";
                case "System.IO.Compression.ZipFileExtensions": return saves = m.StartsWith("ExtractTo", StringComparison.Ordinal);
                default: return false;
            }
        }

        void Look(MetadataReader md, Dictionary<MethodDefinitionHandle, Method> methods, string file)
        {
            var odd = new List<string>();
            HashSet<MethodDefinitionHandle> asksWeb = new HashSet<MethodDefinitionHandle>(), changes = new HashSet<MethodDefinitionHandle>(), saving = new HashSet<MethodDefinitionHandle>(), starts = new HashSet<MethodDefinitionHandle>(),
                modsFolder = new HashSet<MethodDefinitionHandle>(), worldsFolder = new HashSet<MethodDefinitionHandle>(), startFolder = new HashSet<MethodDefinitionHandle>(), personal = new HashSet<MethodDefinitionHandle>();
            bool registry = false;
            var exes = new List<string>();
            var startKeys = new List<string>();
            bool findsPrograms = methods.Values.Any(o => o.Steps.Any(s => s.Own.IsNil && s.Type == "System.Diagnostics.Process" && (s.Member == "GetCurrentProcess" || s.Member == "GetProcessById" || s.Member == "GetProcessesByName" || s.Member == "GetProcesses")));
            var hosts = new List<string>();
            var ownTypes = new HashSet<string>(methods.Values.Select(m => m.TypeName), StringComparer.Ordinal);
            bool web = false;
            // "Some.Class", "Some.Class:Method" or "Some.Class.Method" of this file itself
            bool Mine(string aim) { string c = aim.Split(':', ',')[0]; return ownTypes.Contains(c) || c.LastIndexOf('.') is int dot && dot > 0 && ownTypes.Contains(c.Substring(0, dot)); }
            var closing = new HashSet<MethodDefinitionHandle>();
            var reading = new HashSet<MethodDefinitionHandle>();
            var breaking = new HashSet<MethodDefinitionHandle>();
            foreach (var kv in methods)
            {
                Method m = kv.Value;
                bool namesPlayer = false, asksPlayer = false;
                bool patches = false;
                bool codedName = false, looksUp = false, opensLink = false, startsOne = false, calls = false, lookedUpLate = false;
                string byName = null;
                string number = null;
                for (int i = 0; i < m.Steps.Count; i++)
                {
                    Step s = m.Steps[i];
                    if (s.Text != null)
                    {
                        foreach (Match a in Address.Matches(s.Text)) if (!NoSite.IsMatch(a.Groups[1].Value)) hosts.Add(a.Groups[1].Value.ToLowerInvariant());
                        if (s.Text.IndexOf(ProgramAsText, StringComparison.Ordinal) >= 0) Add("stowaway", true, At(m) + ": a program stored as text");
                        if (Webhook.IsMatch(s.Text)) odd.Add("webhook|" + At(m));
                        if (AutoStart.IsMatch(s.Text)) { startKeys.Add(At(m) + ": " + Cut(s.Text)); startFolder.Add(kv.Key); }
                        if (AskedByName.IsMatch(s.Text)) byName = s.Text;
                        Match exe = ProgramName.Match(s.Text);
                        if (exe.Success && !EverywhereProgram.IsMatch(exe.Groups[1].Value)) exes.Add(exe.Groups[1].Value);
                        if (s.Text == "xdg-open" || s.Text == "explorer" || s.Text == "explorer.exe") opensLink = true;
                        if (Secrets.IsMatch(s.Text)) Add("secrets", false, At(m) + ": " + Cut(s.Text));
                        if (CrashFiles.IsMatch(s.Text)) Add("crashlogs", false, At(m) + ": " + Cut(s.Text));
                        if (LoginNames.Contains(s.Text) || s.Text.EndsWith("clientsettings.json", StringComparison.OrdinalIgnoreCase) && m.Steps.Any(ReadsFile)) Add("login", false, At(m));
                        if (RightsByName.Contains(s.Text)) rightsNames.Add((kv.Key, s.Text));
                        if (PlayerNumber.IsMatch(s.Text) && s.Text.Any(char.IsDigit) && s.Text.Any(char.IsUpper) && s.Text.Any(char.IsLower)) { namesPlayer = true; number = s.Text; }
                        continue;
                    }
                    if (s.Member == null || s.Type == null || !s.Own.IsNil) continue;
                    string type = s.Type, member = s.Member;
                    Uses?.Add(type + "." + member);
                    if (member == "get_PlayerUID") asksPlayer = true;
                    Reached(type, member, m, i, ref patches);
                    if (LoadsCode(s)) { if (s.FirstParameter == "System.Byte[]" || s.Member == "LoadFromStream" || !Resolver(md, kv.Key)) loads = true; else resolvers.Add(kv.Key); }
                    if (ChangesFiles(s, out bool saves)) { changes.Add(kv.Key); if (saves) saving.Add(kv.Key); Add("files", false, At(m)); }
                    if (member == "get_SourcePath" && type.EndsWith(".Mod", StringComparison.Ordinal)) modsFolder.Add(kv.Key);   // a mod's own file
                    if (type == "Vintagestory.API.Config.GamePaths")
                    {
                        if (member == "get_DataPathMods" || member == "DataPathMods") modsFolder.Add(kv.Key);
                        else if (member == "get_Saves" || member == "Saves") worldsFolder.Add(kv.Key);
                    }
                    if (Under(type, "Microsoft.Win32.Registry")) registry = true;
                    if ((type == "System.Runtime.InteropServices.NativeLibrary" && (member == "Load" || member == "TryLoad")) || (Under(type, "System.Runtime.Loader.AssemblyLoadContext") && member.StartsWith("LoadUnmanagedDll", StringComparison.Ordinal)))
                        Add("native", false, At(m) + ": loaded while the game runs");
                    bool lookup = (type == "System.Type" && (member == "GetType" || member == "GetMethod")) || (type == "System.Reflection.Assembly" && member == "GetType") || (type == "HarmonyLib.AccessTools" && member == "TypeByName");
                    if (lookup && s.FirstParameter == "System.String")
                    {
                        looksUp = true;
                        if (member == "GetMethod" || s.Takes == 1)
                        {
                            int from = FirstArgument(m.Steps, i);
                            lookedUpLate |= TextFrom(m.Steps, from, 0) != "own";
                            codedName |= Coded(m.Steps, from, 0);
                        }
                    }
                    if (type == "System.Reflection.Assembly" && member == "Load" && s.FirstParameter == "System.Byte[]" && s.Takes == 1) codedName |= Coded(m.Steps, i - 1, 0);
                    if (type == "System.Reflection.MethodBase" && member == "Invoke") calls = true;
                    if (type.EndsWith("." + "Crash~Reporter".Replace("~", ""), StringComparison.Ordinal)) Add("crashlogs", false, At(m));
                    if (member == "GetILAsByteArray" || (member == "ReadMethodBody" && type.EndsWith(".PatchProcessor", StringComparison.Ordinal)) || type == "System.Reflection.PortableExecutable.PEReader"
                        || (Under(type, "Mono.Cecil.") && (member == "ReadAssembly" || member == "ReadModule"))) { Add("readscode", false, At(m)); reading.Add(kv.Key); }
                    if (type == "System.Runtime.InteropServices.Marshal" && member.StartsWith("Write", StringComparison.Ordinal)) breaking.Add(kv.Key);
                    if (type == "System.Net.Sockets.Socket" && (member == "Listen" || member == "Bind" || member.StartsWith("Accept", StringComparison.Ordinal))) Add("server", false, At(m));
                    if (type == "System.Net.HttpListener" || type == "System.Net.Sockets.TcpListener") Add("server", false, At(m));
                    else if (Under(type, "System.Net.Http.HttpClient") || Under(type, "System.Net.Http.HttpMessageInvoker") || type == "System.Net.WebClient" || type == "System.Net.WebRequest" || type == "System.Net.HttpWebRequest"
                        || Under(type, "System.Net.Sockets.") || Under(type, "System.Net.WebSockets.Client") || Under(type, "Vintagestory.Common.VSWebClient")) { web = true; asksWeb.Add(kv.Key); }
                    else if (type == "System.Diagnostics.Process" && member == "Start") { Add("programs", false, At(m)); startsOne = true; }
                    else if (type == "System.Reflection.Assembly" && (member == "LoadFrom" || member == "LoadFile" || member == "UnsafeLoadFrom" || (member == "Load" && s.FirstParameter == "System.Byte[]"))) Add("loadcode", false, At(m));
                    else if (Under(type, "System.Runtime.Loader.AssemblyLoadContext") && member.StartsWith("LoadFrom", StringComparison.Ordinal)) Add("loadcode", false, At(m));
                    else if (Under(type, "Microsoft.CodeAnalysis.") && member == "Emit") { Add("loadcode", false, At(m)); loads = true; }
                    else if (Under(type, "Microsoft.CodeAnalysis.CSharp.Scripting.") || Under(type, "Microsoft.CodeAnalysis.Scripting.")) { Add("loadcode", false, At(m)); loads = true; }
                    else if (type == "System.AppDomain" && (member.StartsWith("ExecuteAssembly", StringComparison.Ordinal) || member.StartsWith("CreateInstanceFrom", StringComparison.Ordinal) || (member == "Load" && s.FirstParameter == "System.Byte[]"))) { Add("loadcode", false, At(m)); loads = true; }
                    else if (type == "System.Activator" && member.StartsWith("CreateInstanceFrom", StringComparison.Ordinal)) { Add("loadcode", false, At(m)); loads = true; }
                    else if (type == "System.CodeDom.Compiler.CodeDomProvider" && member.StartsWith("CompileAssemblyFrom", StringComparison.Ordinal)) { Add("loadcode", false, At(m)); loads = true; }
                    else if ((type.EndsWith(".ModCompilationContext", StringComparison.Ordinal) && member == "CompileFromFiles") || (type.EndsWith(".ModAssemblyLoader", StringComparison.Ordinal) && member == "LoadFrom")) { Add("loadcode", false, At(m) + ": using the game's own mod loader"); loads = true; }
                    else if (type == "System.Environment" && (member == "Exit" || member == "FailFast")) { Add("closes", false, At(m)); closing.Add(kv.Key); }
                    // (Kill on a program the mod started itself, a helper that hangs, closes that one and not the game. It counts when
                    // the same file looks running programs up anywhere: the game itself, or any other.)
                    else if (type == "System.Diagnostics.Process" && member == "Kill" && findsPrograms) { Add("closes", false, At(m)); closing.Add(kv.Key); }
                    else if (type == "System.Environment" && member == "GetFolderPath" && i > 0 && UserFolder(Number(m.Steps[i - 1])) is string folder) { Add("userfolders", false, At(m) + ": " + folder); (folder == "Startup" ? startFolder : personal).Add(kv.Key); }
                    else if (Rights(type, member)) Add("rights", false, At(m));
                    else if (type.EndsWith("ClientSettings", StringComparison.Ordinal) && (member == "get_Sessionkey" || member == "get_SessionSignature" || member == "get_MpToken")) Add("login", false, At(m));
                    else if ((type.EndsWith(".ServerConnectData", StringComparison.Ordinal) && (member == "ServerPassword" || member == "get_MpToken")) || type.EndsWith(".SessionManager", StringComparison.Ordinal)
                        || (type.EndsWith(".LoginResponse", StringComparison.Ordinal) && Under(member, "session")) || (type.EndsWith(".Packet_ClientIdentification", StringComparison.Ordinal) && (member == "Mp~Token".Replace("~", "") || member == "ServerPassword"))) Add("login", false, At(m));
                }
                if (patches) PatchTargets(m, null);
                Strange(methods, kv.Key, m);
                // Reaching into the program that looks at mods, or changing its files: a mod that does this could have it say anything.
                if (patches || m.Steps.Any(s => s.Own.IsNil && s.Type == "System.Reflection.FieldInfo" && s.Member == "SetValue"))
                    foreach (Step s in m.Steps)
                        if ((s.Text ?? (s.Op == OpCodes.Ldtoken ? s.Type : null)) is string aim && Checker.IsMatch(aim) && !Mine(aim)) { Add("foolsdoctor", true, At(m) + ": " + Cut(aim)); break; }
                if (!ownTypes.Contains(DoctorSystem) && m.Steps.Any(s => s.Text != null && DoctorFile.IsMatch(s.Text))
                    && Within(methods, kv.Key, 1).Any(h => methods.TryGetValue(h, out Method w) && w.Steps.Any(s => ChangesFiles(s, out _)))) Add("foolsdoctor", true, At(m) + ": its files");
                if (startsOne && !opensLink) starts.Add(kv.Key);
                if (looksUp && byName != null) Add("hiddencalls", true, At(m) + ": " + Cut(byName));
                if (codedName) Add("hiddencalls", true, At(m) + ": a name or code stored as encoded text");
                if (lookedUpLate && calls) Add("latecalls", false, At(m));
                if (namesPlayer && asksPlayer)
                {
                    Add("oneplayer", false, At(m) + ": " + number);
                    if (Reaches(methods, kv.Key, 3, s => s.Member == "SetRole" || s.Member == "GrantPrivilege" || s.Member == "GrantTemporaryPrivilege" || s.Member == "WhitelistPlayer" || s.Member == "InjectConsole" || s.Member == "ExecuteUnparsed")) Add("oneplayerrights", true, At(m) + ": " + number);
                }
            }
            if (methods.Values.Any(m => m.Steps.Any(s => s.Type == "System.Diagnostics.Process" && s.Member == "Start"))) programNames.UnionWith(exes);
            if (!web && library == null)   // (a library's texts are full of addresses it never asks)
            {
                foreach (string h in hosts.Distinct()) hostsApart.Add((library, h));
                foreach (string o in odd.Distinct()) webhooksApart.Add((library, o.Substring(8)));
            }
            if (web)
            {
                Add("web", false, null);
                foreach (string h in hosts.Distinct()) Add("web", false, h);
                foreach (string h in hosts.Distinct().Where(h => OddHost.IsMatch(h) || BareNumber(h))) Add("oddaddress", false, h);
                foreach (string o in odd.Distinct()) Add("webhook", true, o.Substring(8));
            }
            // What files it changes where: the place is named in the same method as the change, or close to it.
            void Places(HashSet<MethodDefinitionHandle> named, string id, bool warn)
            {
                if (named.Count == 0 || changes.Count == 0) return;
                foreach (var kv in methods)
                {
                    if (!named.Contains(kv.Key) && !kv.Value.Calls.Overlaps(named)) continue;
                    if (Within(methods, kv.Key, 2).Overlaps(changes)) Add(id, warn, At(kv.Value));
                }
            }
            Places(modsFolder, "modfiles", false);
            Places(worldsFolder, "savefiles", false);
            Places(personal, "personalfiles", false);
            Places(startFolder, "autostart", true);
            if (registry) foreach (string k in startKeys.Where(k => k.IndexOf("CurrentVersion", StringComparison.OrdinalIgnoreCase) > 0)) Add("autostart", true, k);
            if (starts.Count > 0) startsIn.Add(Path.GetFileName(file));
            if (web && saving.Count > 0 && methods.Keys.Any(k => { var near = Within(methods, k, 3); return near.Overlaps(asksWeb) && near.Overlaps(saving); })) fetchesIn.Add(Path.GetFileName(file));
            // Fetches something, saves it and starts a program, all from one place.
            if (web && saving.Count > 0 && starts.Count > 0)
                foreach (var kv in methods)
                {
                    if (!asksWeb.Contains(kv.Key) && !saving.Contains(kv.Key) && !starts.Contains(kv.Key) && !kv.Value.Calls.Overlaps(asksWeb) && !kv.Value.Calls.Overlaps(starts)) continue;
                    HashSet<MethodDefinitionHandle> near = Within(methods, kv.Key, 3);
                    if (near.Overlaps(asksWeb) && near.Overlaps(saving) && near.Overlaps(starts)) Add("fetchrun", true, At(kv.Value));
                }
            if (md.GetTableRowCount(TableIndex.ImplMap) > 0)
                foreach (MethodDefinitionHandle mh in md.MethodDefinitions)
                {
                    MethodDefinition d = md.GetMethodDefinition(mh);
                    if ((d.Attributes & MethodAttributes.PinvokeImpl) == 0) continue;
                    MethodImport import = d.GetImport();
                    if (import.Module.IsNil) continue;
                    string dll = md.GetString(md.GetModuleReference(import.Module).Name), name = import.Name.IsNil ? md.GetString(d.Name) : md.GetString(import.Name);
                    Add("native", false, dll);
                    if (Spying.Contains(name)) Add("spies", true, name + " (" + At(methods[mh]) + ")");
                    else if (NativeFor.TryGetValue(name, out string id))
                    {
                        Add(id, false, (id == "native" ? (name.IndexOf("rotect", StringComparison.Ordinal) > 0 ? "can run code from memory: " : "loaded while the game runs: ") : "") + name + " (" + At(methods[mh]) + ")");
                        if (id == "programs") { starts.Add(mh); startsIn.Add(Path.GetFileName(file)); }
                        if (id == "closes") closing.Add(mh);
                    }
                }

            // Closes the game depending on which other mods are there.
            if (closing.Count > 0)
                foreach (var kv in methods)
                {
                    if (!kv.Value.Steps.Any(s => s.Own.IsNil && s.Type != null && s.Type.EndsWith(".IModLoader", StringComparison.Ordinal) && (s.Member == "IsModEnabled" || s.Member == "GetMod" || s.Member == "get_Mods"))) continue;
                    if (!closing.Any(c => c == kv.Key || Within(methods, kv.Key, 3).Contains(c))) continue;
                    string ids = string.Join(", ", kv.Value.Steps.Where(s => s.Text != null && Regex.IsMatch(s.Text, "^[a-z][a-z0-9]{2,40}$")).Select(s => s.Text).Distinct().Take(8));
                    Add("closesothers", true, At(kv.Value) + (ids.Length > 0 ? ": " + ids : ""));
                }
            // Reads the code of other mods and closes the game, or writes over its memory, from the same place.
            breaking.UnionWith(closing);
            if (reading.Count > 0 && breaking.Count > 0)
                foreach (var kv in methods)
                {
                    HashSet<MethodDefinitionHandle> near = Within(methods, kv.Key, 2);
                    if (near.Overlaps(reading) && near.Overlaps(breaking)) Add("closesothers", true, At(kv.Value));
                }
            // A right given or a ban made by the method's name, which is how a mod reaches what the game keeps to itself.
            foreach (var (h, name) in rightsNames.Distinct())
                if (methods[h].Steps.Any(s => s.Own.IsNil && s.Member != null && (s.Member == "Invoke" || s.Member == "CallMethod" || s.Member == "Method" || s.Member == "DeclaredMethod" || s.Member == "GetMethod")))
                    Add("rights", false, At(methods[h]) + ": " + name + " (called by its name)");
            rightsNames.Clear();
            foreach (MethodDefinitionHandle h in resolvers) if (Within(methods, h, 3).Overlaps(asksWeb)) loads = true;
            resolvers.Clear();
            Attributes(md, file);
            Commands(methods);
            RunsCommands(methods, web);
            flows = null;
        }

        readonly List<(MethodDefinitionHandle, string)> rightsNames = new List<(MethodDefinitionHandle, string)>();
        readonly HashSet<MethodDefinitionHandle> resolvers = new HashSet<MethodDefinitionHandle>();

        /// <summary>Names of the game's methods that give rights or shut players out, as a mod writes them to call them by name.</summary>
        static readonly HashSet<string> RightsByName = new HashSet<string>(StringComparer.Ordinal) { "BanPlayer", "UnbanPlayer", "WhitelistPlayer", "UnWhitelistPlayer", "GrantPrivilege", "GrantTemporaryPrivilege", "SetRole", "TryGrantPrivilege" };

        static bool Rights(string type, string member)
        {
            bool End(string e) => type.EndsWith(e, StringComparison.Ordinal);
            if (End(".IPermissionManager") || End(".PlayerDataManager"))
                return member == "SetRole" || member == "GrantPrivilege" || member == "AddPrivilegeToGroup" || member == "GrantTemporaryPrivilege" || member == "RevokePrivilege" || member == "DenyPrivilege" || member == "RemovePrivilegeDenial"
                    || member == "BanPlayer" || member == "UnbanPlayer" || member == "WhitelistPlayer" || member == "UnWhitelistPlayer";
            if (End(".IServerPlayer") || End(".ServerPlayer")) return member == "SetRole";
            if (End(".IPlayerRole") || End(".PlayerRole")) return member == "GrantPrivilege" || member == "RevokePrivilege" || member == "set_Privileges" || member == "set_PrivilegeLevel" || member == "set_RuntimePrivileges";
            if (End(".ServerPlayerData")) return member == "SetRole" || member == "GrantPrivilege" || member == "RevokePrivilege" || member == "DenyPrivilege";
            // Who may come in at all: the password, the list of those let in, and whether a player's name is checked with the game's own login.
            if (End(".IServerConfig") || End(".ServerConfig")) return member == "set_Password" || member == "set_DefaultRoleCode" || member == "set_WhitelistMode" || member == "set_OnlyWhitelisted" || member == "set_VerifyPlayerAuth";
            return false;
        }

        static bool LoadsCode(Step s)
        {
            string type = s.Type, member = s.Member;
            return type == "System.Reflection.Assembly" && (member == "LoadFrom" || member == "LoadFile" || member == "UnsafeLoadFrom" || (member == "Load" && s.FirstParameter == "System.Byte[]"))
                || Under(type, "System.Runtime.Loader.AssemblyLoadContext") && member.StartsWith("LoadFrom", StringComparison.Ordinal);
        }

        /// <summary>A method the runtime asks "where is this library?": it loads what the mod or the game already has.</summary>
        static bool Resolver(MetadataReader md, MethodDefinitionHandle h)
        {
            try
            {
                MethodSignature<string> sig = md.GetMethodDefinition(h).DecodeSignature(Names.One, null);
                return sig.ParameterTypes.Any(p => p == "System.ResolveEventArgs" || p == "System.Reflection.AssemblyName");
            }
            catch (BadImageFormatException) { return false; }
        }

        /// <summary>Things a mod reaches through the game, a helper library or the system.</summary>
        void Reached(string type, string member, Method m, int i, ref bool patches)
        {
            bool End(string e) => type.EndsWith(e, StringComparison.Ordinal);
            if (Under(type, "Open.Nat.") || Under(type, "Mono.Nat.")) Add("portmap", false, At(m));
            else if (Under(type, "Microsoft.Win32.Registry") && (member == "SetValue" || member == "CreateSubKey" || member.StartsWith("Delete", StringComparison.Ordinal))) Add("registry", false, At(m));
            else if (type == "Vintagestory.API.Util.NetUtil" && member == "OpenUrlInBrowser") Add("openslink", false, At(m));
            else if ((End(".IServerAPI") || End(".ServerAPI")) && member == "ShutDown" || End(".ServerMain") && (member == "Stop" || member == "AttemptShutdown") || member == "WindowExit" && type.IndexOf("ClientPlatform", StringComparison.Ordinal) >= 0) Add("stops", false, At(m));
            else if (member == "get_ClipboardText" || member == "GetClipboardText" || member == "GetClipboardString" || member == "get_ClipboardString") Add("clipboard", false, At(m));
            else if (member == "GrabScreenshot" || member == "CopyFromScreen" || member == "ReadPixels" && Under(type, "OpenTK.Graphics.")) Add("screen", false, At(m));
            else if (member == "CaptureOpenDevice" && Under(type, "OpenTK.Audio.") || member == ".ctor" && Under(type, "NAudio.Wave.WaveIn")) Add("microphone", false, At(m));
            else if (type == "System.Environment" && (member == "get_UserName" || member == "get_MachineName" || member == "get_UserDomainName") || Under(type, "System.Security.Principal.WindowsIdentity") && (member == "GetCurrent" || member == "get_User")
                || type == "System.Net.NetworkInformation.NetworkInterface" && member == "GetPhysicalAddress" || Under(type, "System.Management.Management")) Add("identity", false, At(m) + ": " + member.Replace("get_", ""));
            else if (member == "get_IpAddress" && End("ServerPlayer") || End(".ConnectedClient") && (member == "ipAddress" || member == "get_Socket")) Add("playerips", false, At(m));
            else if (Under(type, "System.Runtime.Serialization.Formatters.") && member == "Deserialize" || type == "System.Runtime.Serialization.NetDataContractSerializer" && member != ".ctor") Add("unsafedata", false, At(m));
            else if (member == "set_TypeNameHandling" && Under(type, "Newtonsoft.Json.") && i > 0 && Number(m.Steps[i - 1]) != 0) Add("unsafedata", false, At(m));
            else if (type == "System.Type" && (member == "GetTypeFromProgID" || member == "GetTypeFromCLSID")) Add("latecalls", false, At(m) + ": uses a part of Windows by its name");
            else if (Engines.IsMatch(type) && (member == ".ctor" || member == "Create")) Add("scriptengine", false, At(m) + ": " + type);
            else if (type == "HarmonyLib.Harmony" && member == "UnpatchAll" && i > 0 && m.Steps[i - 1].Op == OpCodes.Ldnull) Add("unpatchesall", false, At(m));   // (no name given: every mod's changes come off, not only its own. Mostly a slip, and still what it does.)
            else if (type == "HarmonyLib.AccessTools" && (member == "Method" || member == "DeclaredMethod" || member == "FirstMethod" || member == "TypeByName") || type == "HarmonyLib.Harmony" && member == "Patch") patches = true;
        }

        /// <summary>Languages that run inside the game: what a text in one of them does can't be read here.</summary>
        static readonly Regex Engines = new Regex(@"^(MoonSharp\.Interpreter\.Script|NLua\.Lua|KeraLua\.Lua|Lua\.LuaState|Jint\.Engine|Jurassic\.ScriptEngine|IronPython\.Hosting\.Python|Microsoft\.Scripting\.Hosting\.ScriptRuntime|Microsoft\.ClearScript\.\w+\.\w+Engine|Python\.Runtime\.PythonEngine|Wasmtime\.Engine)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        // ---------------------------------------------------------------- what of the game a mod changes

        static readonly HashSet<string> PatchedRights = new HashSet<string>(StringComparer.Ordinal) { "HasPrivilege", "PlayerHasPrivilege", "TryGrantPrivilege", "CanKickOrBanTarget" };
        static readonly HashSet<string> PatchedLogin = new HashSet<string>(StringComparer.Ordinal) { "HandlePlayerIdentification", "VerifyPlayerWithAuthServer", "ValidateSessionKeyWithServer", "IsCachedSessionKeyValid", "RequestMpToken", "HandleLoginTokenAnswer", "onMpTokenReceived" };
        static readonly HashSet<string> PatchedLoader = new HashSet<string>(StringComparer.Ordinal) { "LoadMods", "LoadModInfos", "CompileFromFiles", "loadMods", "PreStartMods" };
        static readonly Regex LoaderClass = new Regex(@"(^|\.)(ModLoader|ModContainer|ModCompilationContext|ModAssemblyLoader)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>
        /// What a change to the game (a Harmony patch) is aimed at, when it is the check of a player's rights, the login, the loading
        /// of mods or the running of commands. Said, not warned of: tools that keep a record of these change them too.
        /// </summary>
        void PatchTargets(Method m, List<string> named)
        {
            var texts = new List<string>();
            if (named != null) texts.AddRange(named);
            else foreach (Step s in m.Steps) { if (s.Text != null) texts.Add(s.Text); else if (s.Op == OpCodes.Ldtoken && s.Type != null && s.Member == null) texts.Add(s.Type); }
            bool commandClass = texts.Any(t => t.EndsWith("ChatCommandApi", StringComparison.Ordinal));
            string where = m != null ? At(m) : null;
            foreach (string text in texts)
            {
                string t = text;
                int cut = t.IndexOf(", ", StringComparison.Ordinal);
                if (cut > 0) t = t.Substring(0, cut);
                string last = t.Substring(Math.Max(t.LastIndexOf(':'), t.LastIndexOf('.')) + 1);
                string what = PatchedRights.Contains(last) ? "how a player's rights are checked" : PatchedLogin.Contains(last) ? "how players log in" : PatchedLoader.Contains(last) || LoaderClass.IsMatch(t) ? "how mods are loaded"
                    : last == "ReceiveServerConsole" || last == "Execute" && commandClass ? "how commands are run" : null;
                if (what != null) Add("patchesgame", false, (where ?? currentAttribute) + ": " + what + " (" + last + ")");
            }
        }

        /// <summary>
        /// Ways to change another mod, the doctor or the game without naming what is changed: writing over code in memory, and going
        /// through all that is loaded to change whatever is found. Names can be left out, the functions this needs can't.
        /// </summary>
        void Strange(Dictionary<MethodDefinitionHandle, Method> methods, MethodDefinitionHandle h, Method m)
        {
            bool Here(System.Func<Step, bool> what) => m.Steps.Any(s => s.Own.IsNil && s.Member != null && s.Type != null && what(s));
            bool Near(System.Func<Step, bool> what) => Reaches(methods, h, 2, s => s.Type != null && what(s));

            // Where a method's code is in memory, and something that writes there.
            if (Here(s => s.Type == "System.RuntimeMethodHandle" && s.Member == "GetFunctionPointer")
                && (Near(s => s.Type == "System.Runtime.InteropServices.Marshal" && (s.Member.StartsWith("Write", StringComparison.Ordinal) || s.Member == "Copy") || s.Type == "System.Runtime.CompilerServices.Unsafe" && (s.Member.StartsWith("Write", StringComparison.Ordinal) || s.Member.StartsWith("CopyBlock", StringComparison.Ordinal)))
                    || Within(methods, h, 2).Any(w => methods.TryGetValue(w, out Method other) && other.Steps.Any(s => s.Op == OpCodes.Stind_I1 || s.Op == OpCodes.Stind_I2 || s.Op == OpCodes.Stind_I4 || s.Op == OpCodes.Stind_I8 || s.Op == OpCodes.Stind_I || s.Op == OpCodes.Cpblk || s.Op == OpCodes.Initblk))))
                Add("rewritescode", true, At(m));

            bool Changes(Step s) => s.Type == "System.Reflection.FieldInfo" && s.Member.StartsWith("SetValue", StringComparison.Ordinal) || (s.Type == "HarmonyLib.Harmony" || s.Type == "HarmonyLib.PatchProcessor") && s.Member == "Patch";
            bool Empties(Step s) => s.Member == "Clear" && s.Type != "System.Text.StringBuilder" || s.Member == "Remove" && s.Type.IndexOf("Dictionary", StringComparison.Ordinal) >= 0;
            bool ReadsField(Step s) => s.Type == "System.Reflection.FieldInfo" && s.Member == "GetValue";

            // Every type of everything that is loaded, all their fields or functions, and a change to what is found. A mod that wants one
            // thing of another mod asks for that by its name instead.
            bool every = Here(s => s.Type == "System.AppDomain" && s.Member == "GetAssemblies" || s.Type == "System.Runtime.Loader.AssemblyLoadContext" && (s.Member == "get_Assemblies" || s.Member == "get_All") || s.Type.EndsWith(".IModLoader", StringComparison.Ordinal) && s.Member == "get_Mods")
                && Reaches(methods, h, 1, s => s.Type == "System.Reflection.Assembly" && (s.Member == "GetTypes" || s.Member == "get_DefinedTypes") || s.Type != null && s.Type.EndsWith(".Mod", StringComparison.Ordinal) && s.Member == "get_Systems");
            if (every && Reaches(methods, h, 1, s => s.Type == "System.Type" && (s.Member == "GetFields" || s.Member == "GetMethods" || s.Member == "GetMembers") || s.Type == "HarmonyLib.AccessTools" && (s.Member == "GetDeclaredMethods" || s.Member == "GetDeclaredFields") || s.Type == "System.Reflection.RuntimeReflectionExtensions")
                && (Reaches(methods, h, 1, Changes) || Here(ReadsField) && Here(Empties)))
                Add("changesmods", true, At(m));
            // The game's own list of mods, reached by looking inside the object that keeps it, and a change to it.
            bool inside = m.Steps.Any(s => s.Text == "loadedMods") || Here(s => s.Member == "get_ModLoader") && Here(s => s.Type == "System.Object" && s.Member == "GetType") && Here(s => s.Type == "System.Type" && (s.Member == "GetField" || s.Member == "GetFields"));
            if (inside && Here(ReadsField) && (Here(Empties) || Here(Changes) && m.Steps.Any(s => s.Text == "loadedMods"))) Add("changesmods", true, At(m) + ": the game's list of mods");
        }

        string currentAttribute;

        /// <summary>A class of Vintage Doctor or of this scan. (Not the doctor's own test, where its example mod shows two mods patching one place.)</summary>
        static readonly Regex Checker = new Regex(@"^(VintageDoctor|ModScanning)\.(?!SelfTest\b)\w");
        /// <summary>The names of the doctor's own files: its zip, its DLL, its settings. (Not its name alone: a mod may save a page of the doctor to a file.)</summary>
        static readonly Regex DoctorFile = new Regex(@"vintagedoctor(_|\*|\.(json|dll|zip)$)", RegexOptions.IgnoreCase);
        const string DoctorSystem = "VintageDoctor" + ".VintageDoctorSystem";

        /// <summary>The labels that say what a patch is aimed at.</summary>
        void Attributes(MetadataReader md, string file)
        {
            int lost = 0;
            foreach (CustomAttributeHandle h in md.CustomAttributes)
            {
                try
                {
                    CustomAttribute a = md.GetCustomAttribute(h);
                    if (a.Constructor.Kind != HandleKind.MemberReference) continue;
                    MemberReference ctor = md.GetMemberReference((MemberReferenceHandle)a.Constructor);
                    if (ctor.Parent.Kind != HandleKind.TypeReference || TypeName(md, (TypeReferenceHandle)ctor.Parent) != "HarmonyLib.HarmonyPatch") continue;
                    var named = new List<string>();
                    foreach (CustomAttributeTypedArgument<string> arg in a.DecodeValue(Labels.One).FixedArguments) if (arg.Value is string text) named.Add(text);
                    if (named.Count == 0) continue;
                    currentAttribute = a.Parent.Kind == HandleKind.TypeDefinition ? TypeName(md, (TypeDefinitionHandle)a.Parent)
                        : a.Parent.Kind == HandleKind.MethodDefinition ? TypeName(md, md.GetMethodDefinition((MethodDefinitionHandle)a.Parent).GetDeclaringType()) : Path.GetFileName(file);
                    PatchTargets(null, named);
                    foreach (string aim in named) if (Checker.IsMatch(aim)) Add("foolsdoctor", true, currentAttribute + ": " + Cut(aim));
                }
                catch (Exception e) when (e is BadImageFormatException || e is InvalidCastException || e is ArgumentException || e is IndexOutOfRangeException) { lost++; }
            }
            if (lost > 0) Unread.Add(file + ": " + lost + " damaged label" + (lost == 1 ? "" : "s"));
        }

        sealed class Labels : ICustomAttributeTypeProvider<string>
        {
            public static readonly Labels One = new Labels();
            public string GetPrimitiveType(PrimitiveTypeCode c) => "System." + c;
            public string GetSystemType() => "System.Type";
            public string GetSZArrayType(string t) => t + "[]";
            public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k) => TypeName(r, h);
            public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k) => TypeName(r, h);
            public string GetTypeFromSerializedName(string n) => n;
            public PrimitiveTypeCode GetUnderlyingEnumType(string t) => PrimitiveTypeCode.Int32;
            public bool IsSystemType(string t) => t == "System.Type";
        }

        /// <summary>Commands the mod runs itself. With internet code in the same file, what is run may come from outside.</summary>
        void RunsCommands(Dictionary<MethodDefinitionHandle, Method> methods, bool web)
        {
            foreach (var kv in methods)
            {
                Method m = kv.Value;
                for (int i = 0; i < m.Steps.Count; i++)
                {
                    Step s = m.Steps[i];
                    if (!s.Own.IsNil || s.Type == null || s.Member == null) continue;
                    bool console = s.Member == "InjectConsole" && s.Type.EndsWith("CoreServerAPI", StringComparison.Ordinal);
                    bool command = (s.Member == "ExecuteUnparsed" || s.Member == "Execute") && s.Type.EndsWith("ChatCommandApi", StringComparison.Ordinal);
                    if (!console && !command) continue;
Came came = flows.Argument(kv.Key, s, 1);
                    string what = came == null || came.Only(Came.Lost) ? "a command whose text could not be found"
                        : came.Written && !came.Mixed ? (came.Texts().Count == 0 ? "an empty command" : (came.Texts().Count == 1 ? "the command " : "the commands ") + string.Join(", ", came.Texts().Take(4).Select(t => "\"" + Cut(t) + "\"")) + (came.Texts().Count > 4 ? " and " + (came.Texts().Count - 4) + " more" : ""))
                        : came.From.Contains(Came.Message) ? "a command sent by another player's game"
                        : came.Written ? "a command that starts with " + string.Join(" or ", came.Texts().Take(4).Select(t => "\"" + Cut(t).TrimEnd() + "\"")) + ", the rest is added while the game runs" : "a command that is only decided while the game runs";
                    Add("commands", false, At(m) + ": " + what + (web && (came == null || !came.Written || came.Mixed) ? " (the same file also uses the internet)" : ""));
                }
            }
        }

        static string UserFolder(int number)
        {
            // The game's own folders are found through the game; its data folder is in ApplicationData, so that one says nothing.
            switch (number)
            {
                case (int)Environment.SpecialFolder.LocalApplicationData: return "LocalAppData";
                case (int)Environment.SpecialFolder.Desktop: case (int)Environment.SpecialFolder.DesktopDirectory: return "Desktop";
                case (int)Environment.SpecialFolder.Personal: return "Documents";
                case (int)Environment.SpecialFolder.Startup: case (int)Environment.SpecialFolder.CommonStartup: return "Startup";
                case (int)Environment.SpecialFolder.UserProfile: return "UserProfile";
                default: return null;
            }
        }

        /// <summary>The number a step puts on the stack; -1 when it isn't a plain number.</summary>
        static int Number(Step s)
        {
            if (s.Op == OpCodes.Ldc_I4 || s.Op == OpCodes.Ldc_I4_S) return s.Number;
            if (s.Op.Value >= OpCodes.Ldc_I4_0.Value && s.Op.Value <= OpCodes.Ldc_I4_8.Value) return s.Op.Value - OpCodes.Ldc_I4_0.Value;
            return -1;
        }

        static HashSet<MethodDefinitionHandle> Within(Dictionary<MethodDefinitionHandle, Method> methods, MethodDefinitionHandle from, int deep)
        {
            var seen = new HashSet<MethodDefinitionHandle> { from };
            var edge = new List<MethodDefinitionHandle> { from };
            for (int i = 0; i < deep && edge.Count > 0; i++)
            {
                var next = new List<MethodDefinitionHandle>();
                foreach (MethodDefinitionHandle h in edge)
                    if (methods.TryGetValue(h, out Method m)) foreach (MethodDefinitionHandle c in m.Calls) if (seen.Add(c)) next.Add(c);
                edge = next;
            }
            return seen;
        }

        static bool Reaches(Dictionary<MethodDefinitionHandle, Method> methods, MethodDefinitionHandle from, int deep, System.Func<Step, bool> what) =>
            Within(methods, from, deep).Any(h => methods.TryGetValue(h, out Method m) && m.Steps.Any(s => s.Own.IsNil && s.Member != null && what(s)));

        // ---------------------------------------------------------------- commands that arrive over the network

        /// <summary>
        /// A mod's message handler that runs text out of the message as a command: whoever sends the message decides
        /// what is run, with the rights of whoever receives it (an admin, or the server's console).
        /// </summary>
        void Commands(Dictionary<MethodDefinitionHandle, Method> methods)
        {
            var handlers = new HashSet<MethodDefinitionHandle>();
            foreach (Method m in methods.Values)
                for (int i = 0; i < m.Steps.Count; i++)
                {
                    if (m.Steps[i].Member != "SetMessageHandler") continue;
                    for (int k = i - 1; k >= 0 && k >= i - 8; k--) if (m.Steps[k].Op == OpCodes.Ldftn && !m.Steps[k].Own.IsNil) { handlers.Add(m.Steps[k].Own); break; }
                }
            messages.Clear();
            flows = new Flows(methods, messages, handlers);
            foreach (MethodDefinitionHandle h in handlers) if (methods.TryGetValue(h, out Method given) && given.Given.Length > 0) messages.Add(given.Given[given.Given.Length - 1]);
            foreach (MethodDefinitionHandle handler in handlers)
                foreach (MethodDefinitionHandle h in Within(methods, handler, 3))
                {
                    if (!methods.TryGetValue(h, out Method m)) continue;
                    for (int i = 0; i < m.Steps.Count; i++)
                    {
                        Step s = m.Steps[i];
                        if (!s.Own.IsNil || s.Type == null) continue;
                        bool chat = s.Member == "SendChatMessage" && s.Type.EndsWith(".ICoreClientAPI", StringComparison.Ordinal);
                        bool console = s.Member == "InjectConsole" && s.Type.EndsWith(".ICoreServerAPI", StringComparison.Ordinal)
                            || s.Member == "ExecuteUnparsed" && s.Type.EndsWith("ChatCommandApi", StringComparison.Ordinal);
                        if (!chat && !console) continue;
                        int from = FirstArgument(m.Steps, i);
                        string text = from < 0 ? "part" : TextFrom(m.Steps, from, 0);
                        if (text != "whole" && flows != null)
                        {
                            Came came = flows.Argument(h, s, 1);
                            if (came != null) text = came.From.Contains(Came.Message) ? "whole" : came.Written && !came.Mixed ? "own" : "part";
                        }
                        switch (text)
                        {
                            case "whole": Add("remotecommands", true, At(m)); break;
                            case "part": Add("partcommands", false, At(m)); break;
                        }
                    }
                }
        }

        // ---------------------------------------------------------------- where a value comes from

        Flows flows;
        /// <summary>The kinds of message other players' games can send this mod.</summary>
        readonly HashSet<string> messages = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Where a value may have come from: texts in the code ("=/time"), a message, something worked out while it runs, or places that are still to be followed.</summary>
        sealed class Came
        {
            public const string Message = "message", Made = "made", Lost = "lost";
            public readonly SortedSet<string> From = new SortedSet<string>(StringComparer.Ordinal);
            /// <summary>More was put behind it; From says only what it starts with, as that decides which command it is.</summary>
            public bool Mixed;
            public Came(params string[] from) { foreach (string f in from) From.Add(f); }
            public bool Only(string what) => From.Count > 0 && From.All(f => f == what);
            public bool Written => From.Count > 0 && From.All(f => f[0] == '=');
            public List<string> Texts() => From.Where(f => f[0] == '=' && f.Length > 1).Select(f => f.Substring(1)).ToList();
            public Came And(Came other)
            {
                if (other == null || ReferenceEquals(other, this)) return this;
                var c = new Came { Mixed = Mixed || other.Mixed };
                c.From.UnionWith(From);
                c.From.UnionWith(other.From);
                if (c.From.Count > 60) { bool message = c.From.Contains(Message); c.From.Clear(); c.From.Add(Made); if (message) c.From.Add(Message); }
                return c;
            }
            /// <summary>Nothing yet that says which command it is: no text, a space or the slash.</summary>
            static bool Empty(string f) => f[0] == '=' && f.Trim('=', ' ', '/').Length == 0;
            /// <summary>This with something behind it.</summary>
            public Came Then(Came next)
            {
                if (next.From.All(f => f == "=") && !next.Mixed) return this;
                var c = new Came { Mixed = true };
                foreach (string f in From) if (Mixed || !Empty(f)) c.From.Add(f);
                if (!Mixed && From.Any(Empty) || From.Count == 0)
                {
                    c.From.UnionWith(next.From);
                    if (c.From.SetEquals(next.From)) c.Mixed = next.Mixed;
                }
                return c;
            }
            public bool Same(Came o) => o != null && Mixed == o.Mixed && From.SetEquals(o.From);
        }

        /// <summary>
        /// Follows values through a DLL's methods: over branches and local variables, into the small classes the compiler makes for
        /// code that waits or answers later, and back from a helper method to everybody who calls it. Nothing is run.
        /// </summary>
        sealed class Flows
        {
            readonly Dictionary<MethodDefinitionHandle, Method> methods;
            readonly HashSet<string> messages;
            readonly Dictionary<MethodDefinitionHandle, Dictionary<Step, Came[]>> known = new Dictionary<MethodDefinitionHandle, Dictionary<Step, Came[]>>();
            Dictionary<MethodDefinitionHandle, List<(MethodDefinitionHandle by, Step at)>> callers;
            Dictionary<string, List<(MethodDefinitionHandle by, Step at)>> writers;
            HashSet<MethodDefinitionHandle> handedOn;
            const int Deep = 5;
            /// <summary>How many steps are followed for one DLL. What is beyond that is said not to be known.</summary>
            int left = 2000000;

            public Flows(Dictionary<MethodDefinitionHandle, Method> methods, HashSet<string> messages, IEnumerable<MethodDefinitionHandle> handlers) { this.methods = methods; this.messages = messages; foreach (MethodDefinitionHandle h in handlers) if (methods.TryGetValue(h, out Method m)) m.Gets = true; }

            /// <summary>Where what is given to a call comes from (0 is the object it is called on); null when that can't be followed.</summary>
            public Came Argument(MethodDefinitionHandle m, Step call, int which)
            {
                try { return Of(m).TryGetValue(call, out Came[] given) && which < given.Length ? Sure(Settle(m, given[which], Deep, new HashSet<string>(StringComparer.Ordinal))) : null; }
                catch (InvalidOperationException) { return null; }
            }

            static Came Sure(Came c) { if (c.From.Count == 0) c.From.Add(Came.Lost); return c; }

            /// <summary>Goes on where the method itself ends: what its callers give it, and what was kept in the compiler's own classes.</summary>
            Came Settle(MethodDefinitionHandle m, Came c, int deep, HashSet<string> been)
            {
                Came all = new Came { Mixed = c.Mixed };
                foreach (string f in c.From)
                {
                    List<(MethodDefinitionHandle by, Step at)> places = null;
                    int which = 1;
                    if (f[0] == '#')
                    {
                        which = int.Parse(f.Substring(1), CultureInfo.InvariantCulture);
                        Index();
                        // (Also called by somebody who isn't named: whoever it was handed to.)
                        if (methods[m].Open || handedOn.Contains(m)) all.From.Add(Came.Made);
                        if (!callers.TryGetValue(m, out places)) { all.From.Add(Came.Made); continue; }
                    }
                    else if (f[0] == '.')
                    {
                        Index();
                        // An ordinary field may be filled by anybody as well, a settings file for one.
                        if (!Compilers(f)) all.From.Add(Came.Made);
                        if (!writers.TryGetValue(f, out places)) { if (Compilers(f)) all.From.Add(Came.Lost); continue; }
                    }
                    else if (f[0] == '@') { all.From.Add(Came.Made); continue; }
                    else { all.From.Add(f); continue; }
                    if (deep == 0) { all.From.Add(Came.Lost); continue; }
                    if (!been.Add(MetadataTokens.GetRowNumber(m) + f)) continue;
                    foreach (var (by, at) in places)
                    {
                        if (at.Op == OpCodes.Ldflda) { all.From.Add(Came.Made); continue; }
                        Came given = Of(by).TryGetValue(at, out Came[] values) && which < values.Length ? Settle(by, values[which], deep - 1, been) : new Came(Came.Lost);
                        all = all.And(given);
                    }
                }
                return all;
            }

            void Index()
            {
                if (callers != null) return;
                callers = new Dictionary<MethodDefinitionHandle, List<(MethodDefinitionHandle, Step)>>();
                writers = new Dictionary<string, List<(MethodDefinitionHandle, Step)>>(StringComparer.Ordinal);
                handedOn = new HashSet<MethodDefinitionHandle>();
                foreach (var kv in methods)
                    foreach (Step s in kv.Value.Steps)
                    {
                        if (!s.Own.IsNil)
                        {
                            if (s.Op == OpCodes.Ldftn || s.Op == OpCodes.Ldvirtftn) handedOn.Add(s.Own);
                            else { if (!callers.TryGetValue(s.Own, out var list)) callers[s.Own] = list = new List<(MethodDefinitionHandle, Step)>(); list.Add((kv.Key, s)); }
                        }
                        else if (s.Op == OpCodes.Stfld || s.Op == OpCodes.Stsfld || s.Op == OpCodes.Ldflda) { string key = "." + s.Type + "." + s.Member; if (!writers.TryGetValue(key, out var list)) writers[key] = list = new List<(MethodDefinitionHandle, Step)>(); list.Add((kv.Key, s)); }
                    }
            }

            /// <summary>A class the compiler made to keep a method's variables in.</summary>
            static bool Compilers(string type) => type != null && (type.IndexOf("<>c__DisplayClass", StringComparison.Ordinal) >= 0 || type.IndexOf(">d__", StringComparison.Ordinal) >= 0);

            Dictionary<Step, Came[]> Of(MethodDefinitionHandle h)
            {
                if (!known.TryGetValue(h, out var found))
                {
                    try { found = Follow(methods[h]); } catch (Exception e) when (e is InvalidOperationException || e is ArgumentException || e is IndexOutOfRangeException || e is KeyNotFoundException) { found = new Dictionary<Step, Came[]>(); }
                    known[h] = found;
                }
                return found;
            }

            /// <summary>Variables whose address was handed to somebody, who may have put anything in them.</summary>
            readonly HashSet<int> lent = new HashSet<int>();

            sealed class State { public List<Came> Stack; public Dictionary<int, Came> Kept; }

            static readonly Came Nothing = new Came("="), Theirs = new Came(Came.Message), Worked = new Came(Came.Made);

            Dictionary<Step, Came[]> Follow(Method m)
            {
                var given = new Dictionary<Step, Came[]>();
                lent.Clear();
                var steps = m.Steps;
                if (steps.Count == 0) return given;
                var index = new SortedDictionary<int, int>();
                for (int i = 0; i < steps.Count; i++) index[steps[i].At] = i;
                int[] starts = index.Keys.ToArray();
                // (Steps that do nothing were left out, so a jump to one goes to what follows it.)
                int Place(int at) { int i = Array.BinarySearch(starts, at); if (i < 0) i = ~i; if (i >= starts.Length) throw new InvalidOperationException(); return i; }

                var states = new State[steps.Count];
                var work = new Queue<int>();
                void Go(int to, List<Came> stack, Dictionary<int, Came> kept)
                {
                    State there = states[to];
                    if (there == null) { states[to] = new State { Stack = new List<Came>(stack), Kept = new Dictionary<int, Came>(kept) }; work.Enqueue(to); return; }
                    if (there.Stack.Count != stack.Count) throw new InvalidOperationException();
                    bool more = false;
                    for (int i = 0; i < stack.Count; i++) { Came both = there.Stack[i].And(stack[i]); if (!both.Same(there.Stack[i])) { there.Stack[i] = both; more = true; } }
                    foreach (var kv in kept)
                    {
                        Came both = there.Kept.TryGetValue(kv.Key, out Came old) ? old.And(kv.Value) : kv.Value;
                        if (!both.Same(old)) { there.Kept[kv.Key] = both; more = true; }
                    }
                    if (more) work.Enqueue(to);
                }
                // Variables count up from 0, what the method is given down from -1.
                var first = new Dictionary<int, Came>();
                for (int i = 0; i < m.Given.Length; i++) first[-1 - i] = m.Gets && i == m.Given.Length - 1 ? new Came(Came.Message) : new Came("#" + i.ToString(CultureInfo.InvariantCulture));
                Go(0, new List<Came>(), first);
                // Only where paths can meet is it kept what is known; in between it goes straight on.
                var meets = new HashSet<int>();
                foreach (Step s in steps)
                {
                    if (s.Ways != null) foreach (int w in s.Ways) meets.Add(Place(s.Next + w));
                    else if (s.Op.FlowControl == FlowControl.Branch || s.Op.FlowControl == FlowControl.Cond_Branch) meets.Add(Place(s.Next + s.Number));
                }
                var caught = m.Handlers.Select(h => (at: Place(h.at), h.values)).Distinct().ToList();
                foreach (var (at, _) in caught) meets.Add(at);
                while (work.Count > 0)
                {
                    int i = work.Dequeue();
                    var stack = new List<Came>(states[i].Stack);
                    var kept = new Dictionary<int, Came>(states[i].Kept);
                    bool changed = true;
                    while (true)
                    {
                        if (--left < 0) throw new InvalidOperationException();
                        Step s = steps[i];
                        // After an error the variables are as they were at any step before it.
                        if (changed) foreach (var (at, values) in caught) { left -= kept.Count / 8; Go(at, values == 1 ? new List<Came> { Worked } : new List<Came>(), kept); }
                        One(s, stack, kept, given);
                        changed = s.Op.Name[0] == 's' || s.Op.FlowControl == FlowControl.Call;
                        FlowControl then = s.Op.FlowControl;
                        if (then == FlowControl.Return || then == FlowControl.Throw) { if (changed) foreach (var (at, values) in caught) Go(at, values == 1 ? new List<Came> { Worked } : new List<Came>(), kept); break; }
                        if (then == FlowControl.Branch) { Go(Place(s.Next + s.Number), s.Op == OpCodes.Leave || s.Op == OpCodes.Leave_S ? new List<Came>() : stack, kept); break; }
                        if (then == FlowControl.Cond_Branch)
                        {
                            if (s.Ways != null) foreach (int w in s.Ways) { left--; Go(Place(s.Next + w), stack, kept); }
                            else Go(Place(s.Next + s.Number), stack, kept);
                        }
                        if (++i >= steps.Count) break;
                        if (meets.Contains(i)) { Go(i, stack, kept); break; }
                    }
                }
                return given;
            }

            void One(Step s, List<Came> stack, Dictionary<int, Came> kept, Dictionary<Step, Came[]> given)
            {
                Came Pop() { if (stack.Count == 0) throw new InvalidOperationException(); Came c = stack[stack.Count - 1]; stack.RemoveAt(stack.Count - 1); return c; }
                void Push(Came c) => stack.Add(c);
                Came Kept(int n) { Came c = kept.TryGetValue(n, out Came k) ? k : Nothing; return lent.Contains(n) ? c.And(Worked) : c; }
                void Lend(Came c) { foreach (string f in c.From) if (f[0] == '@') lent.Add(int.Parse(f.Substring(1), CultureInfo.InvariantCulture)); }
                string op = s.Op.Name;
                if (s.Text != null) { Push(new Came("=" + s.Text)); return; }
                if (op.StartsWith("ldarg", StringComparison.Ordinal) || op.StartsWith("starg", StringComparison.Ordinal))
                {
                    int n = -1 - (s.Op.OperandType == OperandType.InlineNone ? op[op.Length - 1] - '0' : s.Number);
                    if (op[0] == 's') kept[n] = Pop(); else Push(op.StartsWith("ldarga", StringComparison.Ordinal) ? new Came("@" + n.ToString(CultureInfo.InvariantCulture)) : Kept(n));
                    return;
                }
                if (op.StartsWith("ldloca", StringComparison.Ordinal)) { Push(new Came("@" + s.Number.ToString(CultureInfo.InvariantCulture))); return; }
                int local = Local(s, false);
                if (local >= 0) { Push(Kept(local)); return; }
                local = Local(s, true);
                if (local >= 0) { kept[local] = Pop(); return; }
                if (s.Op == OpCodes.Dup) { Came c = Pop(); Push(c); Push(c); return; }
                if (s.Op == OpCodes.Ldfld)
                {
                    Came on = Pop();
                    Push(messages.Contains(s.Type) || on.Only(Came.Message) ? Theirs : new Came("." + s.Type + "." + s.Member));
                    return;
                }
                if (s.Op == OpCodes.Ldsfld && s.Type == "System.String" && s.Member == "Empty") { Push(Nothing); return; }
                if (s.Op == OpCodes.Ldsfld) { Push(new Came("." + s.Type + "." + s.Member)); return; }
                if (s.Op == OpCodes.Stsfld) { Note(given, s, new[] { Nothing, Pop() }); return; }
                if (s.Op == OpCodes.Ldnull) { Push(Nothing); return; }
                if (op.StartsWith("ldelem", StringComparison.Ordinal) && s.Op != OpCodes.Ldelema) { Pop(); Push(Pop().From.Contains(Came.Message) ? Theirs : Worked); return; }
                if (s.Op == OpCodes.Stfld)
                {
                    Came what = Pop(), on = Pop();
                    Note(given, s, new[] { on, what });
                    return;
                }
                if (s.Op.OperandType == OperandType.InlineMethod && s.Op.FlowControl == FlowControl.Call)
                {
                    var values = new Came[s.Takes];
                    for (int i = s.Takes - 1; i >= 0; i--) values[i] = Pop();
                    Note(given, s, values);
                    if (!Glues(s)) foreach (Came v in values) Lend(v);
                    Came gives = Result(s, values, kept);
                    if (s.Gives) Push(gives);
                    return;
                }
                if (s.Op == OpCodes.Ret) return;
                if (s.Op == OpCodes.Castclass || s.Op == OpCodes.Isinst) return;
                // (calli: what it takes isn't written down with it.)
                int takes = Count(s.Op.StackBehaviourPop, true), makes = Count(s.Op.StackBehaviourPush, false);
                if (takes < 0 || makes < 0) throw new InvalidOperationException();
                for (int i = 0; i < takes; i++) Lend(Pop());
                for (int i = 0; i < makes; i++) Push(Worked);
            }

            static void Note(Dictionary<Step, Came[]> given, Step s, Came[] values)
            {
                if (given.TryGetValue(s, out Came[] old)) for (int i = 0; i < values.Length; i++) values[i] = old[i].And(values[i]);
                given[s] = values;
            }

            static bool Glues(Step s) => s.Type == "System.Runtime.CompilerServices.DefaultInterpolatedStringHandler";

            /// <summary>What a call gives back. Of texts that are put together or tidied up it is known what they are made of.</summary>
            Came Result(Step s, Came[] v, Dictionary<int, Came> kept)
            {
                if (s.Type == "System.String")
                {
                    switch (s.Member)
                    {
                        case "Concat":
                            if (v.Length < 2 || s.FirstParameter != null && s.FirstParameter.EndsWith("[]", StringComparison.Ordinal)) return v.Length == 1 && v[0].From.Contains(Came.Message) ? Theirs : Worked;
                            return v.Skip(1).Aggregate(v[0], (all, next) => all.Then(next));
                        case "Format":
                            if (v.Length < 2 || s.FirstParameter != "System.String") return Worked;
                            string whole = v[0].Texts().FirstOrDefault() ?? "";
                            int hole = whole.IndexOf('{');
                            if (!v[0].Written || hole < 0) return v[0];
                            return new Came("=" + whole.Substring(0, hole)).Then(v.Skip(1).Aggregate((x, y) => x.And(y)));
                        case "Trim": case "TrimStart": case "TrimEnd": case "ToLower": case "ToLowerInvariant": case "ToUpper": case "ToUpperInvariant": case "ToString": case "Normalize": case "Split": case "Substring": case "Remove":
                            return v[0].Written && (s.Member == "Substring" || s.Member == "Split" || s.Member == "Remove") ? Worked : v[0];
                        case "Replace": case "Insert": return v[0].From.Contains(Came.Message) || v.Skip(1).Any(x => x.From.Contains(Came.Message)) ? Theirs : Worked;
                    }
                    return Worked;
                }
                // $"/time set {x}" is put together in a helper that stands in a local variable.
                if (s.Type == "System.Runtime.CompilerServices.DefaultInterpolatedStringHandler" && v.Length > 0 && v[0].From.Count == 1 && v[0].From.Min[0] == '@')
                {
                    int n = int.Parse(v[0].From.Min.Substring(1), CultureInfo.InvariantCulture);
                    if (s.Member == ".ctor") kept[n] = Nothing;
                    else if (s.Member.StartsWith("Append", StringComparison.Ordinal) && v.Length > 1) kept[n] = (kept.TryGetValue(n, out Came so) ? so : Nothing).Then(v[1]);
                    else if (s.Member == "ToStringAndClear" || s.Member == "ToString") return kept.TryGetValue(n, out Came whole) && whole.From.Count > 0 ? whole : Worked;
                    return Worked;
                }
                // A property of a message, or the message itself handed on.
                if (s.Member != null && s.Member.StartsWith("get_", StringComparison.Ordinal) && (messages.Contains(s.Type) || v.Length > 0 && v[0].From.Contains(Came.Message))) return Theirs;
                if (s.Type == "System.Text.Encoding" && s.Member == "GetString" && v.Length > 1 && v[1].From.Contains(Came.Message)) return Theirs;
                return Worked;
            }

            static int Count(StackBehaviour b, bool pop)
            {
                switch (b)
                {
                    case StackBehaviour.Pop0: case StackBehaviour.Push0: return 0;
                    case StackBehaviour.Pop1: case StackBehaviour.Popi: case StackBehaviour.Popref: case StackBehaviour.Push1: case StackBehaviour.Pushi: case StackBehaviour.Pushi8: case StackBehaviour.Pushr4: case StackBehaviour.Pushr8: case StackBehaviour.Pushref: return 1;
                    case StackBehaviour.Varpop: case StackBehaviour.Varpush: return -1;
                    case StackBehaviour.Popref_popi_popi: case StackBehaviour.Popref_popi_popi8: case StackBehaviour.Popref_popi_popr4: case StackBehaviour.Popref_popi_popr8: case StackBehaviour.Popref_popi_popref: case StackBehaviour.Popref_popi_pop1: case StackBehaviour.Popi_popi_popi: return 3;
                    default: return 2;
                }
            }
        }

        /// <summary>The step that makes a call's first argument; -1 when it can't be told.</summary>
        static int FirstArgument(List<Step> steps, int call)
        {
            int i = call - 1;
            for (int skip = steps[call].Takes - 2; skip > 0; skip--)
            {
                int need = 1;
                while (need > 0)
                {
                    if (i < 0 || !Stack(steps[i], out int takes, out int gives)) return -1;
                    need += takes - gives;
                    i--;
                }
            }
            return i;
        }

        static bool Stack(Step s, out int takes, out int gives)
        {
            takes = gives = 0;
            if (s.Op.OperandType == OperandType.InlineMethod && (s.Op.FlowControl == FlowControl.Call)) { takes = s.Takes; gives = s.Gives ? 1 : 0; return true; }
            if (s.Op.FlowControl != FlowControl.Next && s.Op.FlowControl != FlowControl.Meta) return false;
            switch (s.Op.StackBehaviourPop)
            {
                case StackBehaviour.Pop0: break;
                case StackBehaviour.Pop1: case StackBehaviour.Popi: case StackBehaviour.Popref: takes = 1; break;
                case StackBehaviour.Pop1_pop1: case StackBehaviour.Popi_pop1: case StackBehaviour.Popi_popi: case StackBehaviour.Popi_popi8: case StackBehaviour.Popi_popr4: case StackBehaviour.Popi_popr8:
                case StackBehaviour.Popref_pop1: case StackBehaviour.Popref_popi: takes = 2; break;
                case StackBehaviour.Varpop: return false;
                default: takes = 3; break;
            }
            switch (s.Op.StackBehaviourPush)
            {
                case StackBehaviour.Push0: break;
                case StackBehaviour.Push1_push1: gives = 2; break;
                case StackBehaviour.Varpush: return false;
                default: gives = 1; break;
            }
            return true;
        }

        /// <summary>Where a text comes from: "own" (written in the mod), "whole" (straight out of the message), "part" (put together, or not to be told).</summary>
        static string TextFrom(List<Step> steps, int at, int deep)
        {
            if (at < 0 || deep > 4) return "part";
            Step s = steps[at];
            if (s.Text != null) return "own";
            // A field or property of a class of the mod's own: the message.
            if (s.Op == OpCodes.Ldfld) return s.Type != null && !s.Type.StartsWith("System.", StringComparison.Ordinal) && !s.Type.StartsWith("Vintagestory.", StringComparison.Ordinal) ? "whole" : "part";
            if (!s.Own.IsNil && s.Member != null && s.Member.StartsWith("get_", StringComparison.Ordinal)) return "whole";
            int local = Local(s, false);
            if (local < 0) return "part";
            for (int i = at - 1; i > 0; i--) if (Local(steps[i], true) == local) return TextFrom(steps, i - 1, deep + 1);
            return "part";
        }

        /// <summary>Whether a value comes out of a coded text (base64, hex), straight or by way of a variable or turning bytes into text.</summary>
        static bool Coded(List<Step> steps, int at, int deep)
        {
            if (at < 0 || deep > 6) return false;
            Step s = steps[at];
            if (s.Type == "System.Convert" && (s.Member == "FromBase64String" || s.Member == "FromHexString")) return true;
            if (s.Type == "System.Text.Encoding" && s.Member == "GetString") return Coded(steps, at - 1, deep + 1);
            int local = Local(s, false);
            if (local < 0) return false;
            for (int i = at - 1; i > 0; i--) if (Local(steps[i], true) == local) return Coded(steps, i - 1, deep + 1);
            return false;
        }

        /// <summary>The number of the local variable a step reads (or writes); -1 when it doesn't.</summary>
        static int Local(Step s, bool write)
        {
            string n = s.Op.Name;
            if (!n.StartsWith(write ? "stloc" : "ldloc", StringComparison.Ordinal) || n.StartsWith("ldloca", StringComparison.Ordinal)) return -1;
            return s.Op.OperandType == OperandType.InlineNone ? n[n.Length - 1] - '0' : s.Number;
        }

        // ---------------------------------------------------------------- hidden code

        // What these tools add to a DLL they have been over. (Labels an author writes for such a tool, "do not obfuscate this", say nothing.)
        static readonly Regex Tools = new Regex(@"^(ConfusedBy|ConfuserEx|Dotfuscator|PoweredBy|Babel(Obfuscator)?|CryptoObfuscator|ObfuscatedBy|NetReactor|Eazfuscator|Goliath|NineRays|Xenocode|ZYXDNGuarder)\w*$", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>A name no person would type: signs that can't be seen, or nothing but l, I and 1.</summary>
        static bool Unreadable(string name)
        {
            foreach (char c in name)
            {
                if (c < 0x80) { if (c < 0x20) return true; continue; }
                switch (char.GetUnicodeCategory(c))
                {
                    case UnicodeCategory.UppercaseLetter: case UnicodeCategory.LowercaseLetter: case UnicodeCategory.TitlecaseLetter: case UnicodeCategory.ModifierLetter: case UnicodeCategory.OtherLetter:
                    case UnicodeCategory.LetterNumber: case UnicodeCategory.DecimalDigitNumber: case UnicodeCategory.NonSpacingMark: case UnicodeCategory.SpacingCombiningMark: case UnicodeCategory.ConnectorPunctuation: break;
                    default: return true;
                }
            }
            return name.Length >= 5 && (name.All(c => c == 'l' || c == 'I' || c == '1') || name.All(c => c == 'O' || c == '0' || c == 'o') || name.All(c => c == '_'));
        }

        /// <summary>Some of its code really can't be read, as opposed to only carrying a tool's mark.</summary>
        bool unreadableCode;

        void Unclear(string seen) { unreadableCode = true; Add("hidden", false, seen); }

        void Hidden(MetadataReader md, Dictionary<MethodDefinitionHandle, Method> methods, string file)
        {
            var types = new List<string>();
            var names = new List<string>();
            void Tool(string name) { if (Tools.IsMatch(name)) Add("hidetool", false, file + ": " + Cut(name)); }
            foreach (TypeDefinitionHandle h in md.TypeDefinitions)
            {
                TypeDefinition t = md.GetTypeDefinition(h);
                string name = md.GetString(t.Name);
                Tool(name);
                if (name == "<Module>" || name.IndexOf('<') >= 0) continue;
                int generic = name.IndexOf('`');
                if (generic > 0) name = name.Substring(0, generic);
                types.Add(name);
                // Interfaces, enums and what is overridden keep their names; the mod's own methods and fields say more.
                foreach (MethodDefinitionHandle mh in t.GetMethods())
                {
                    MethodDefinition d = md.GetMethodDefinition(mh);
                    string n = md.GetString(d.Name);
                    if (n.IndexOf('<') < 0 && n.IndexOf('.') < 0 && (d.Attributes & (MethodAttributes.SpecialName | MethodAttributes.Virtual)) == 0) names.Add(n);
                }
            }

            int unreadable = types.Count(Unreadable) + names.Count(Unreadable), all = types.Count + names.Count;
            if (unreadable >= 8 && unreadable * 10 >= all) Unclear(file + ": " + unreadable + " of " + all + " names can't be read");
            int shortTypes = types.Count(n => n.Length <= 2), shortNames = names.Count(n => n.Length <= 2);
            if (types.Count >= 12 && shortTypes * 2 >= types.Count && shortNames * 3 >= names.Count) Unclear(file + ": " + shortTypes + " of " + types.Count + " classes are named with one or two letters");
            if (broken >= 5 && broken * 20 >= methods.Count) Unclear(file + ": " + broken + " methods whose code can't be read");
            // One is enough to hide something in: bytes that are no instruction, behind a jump, stop the reading and not the game.
            else if (broken > 0) Unread.Add(file + ": " + broken + " damaged or scrambled method" + (broken == 1 ? "" : "s"));
            broken = 0;

            // Texts kept scrambled: one method of the mod's own that is asked for text by number, again and again.
            int plain = methods.Values.Sum(m => m.Steps.Count(s => s.Text != null && s.Text.Length > 1));
            var asked = new Dictionary<MethodDefinitionHandle, int>();
            foreach (Method m in methods.Values)
                for (int i = 1; i < m.Steps.Count; i++)
                {
                    Step s = m.Steps[i], before = m.Steps[i - 1];
                    if (s.Op != OpCodes.Call || s.Own.IsNil || !s.Gives || s.Takes == 0) continue;
                    bool number = before.Op.Name.StartsWith("ldc.i4", StringComparison.Ordinal) && (s.FirstParameter == "System.Int32" || s.FirstParameter == "System.UInt32");
                    bool scrambled = before.Text != null && s.FirstParameter == "System.String" && before.Text.Length > 3 && before.Text.Count(c => c < 0x20 || (c > 0x7E && !char.IsLetter(c))) * 3 > before.Text.Length;
                    if (number || scrambled) { asked.TryGetValue(s.Own, out int n); asked[s.Own] = n + 1; }
                }
            foreach (var kv in asked)
            {
                if (kv.Value < 40 || kv.Value < plain * 2) continue;
                if (md.GetMethodDefinition(kv.Key).DecodeSignature(Names.One, null).ReturnType != "System.String") continue;
                Unclear(file + ": its texts are scrambled and only put right while it runs (" + kv.Value + " places)");
                break;
            }
        }

        /// <summary>Code packed inside a DLL, plain or squeezed. What is found is scanned too.</summary>
        void Resources(PEReader pe, MetadataReader md, Stream from, string file, int depth)
        {
            if (pe.PEHeaders.CorHeader == null || pe.PEHeaders.CorHeader.ResourcesDirectory.Size == 0) return;
            if (!pe.PEHeaders.TryGetDirectoryOffset(pe.PEHeaders.CorHeader.ResourcesDirectory, out int start)) return;
            foreach (ManifestResourceHandle h in md.ManifestResources)
            {
                ManifestResource r = md.GetManifestResource(h);
                if (!r.Implementation.IsNil) continue;
                string name = md.GetString(r.Name);
                try
                {
                    from.Position = start + (long)r.Offset;
                    var four = new byte[4];
                    if (Fill(from, four) < 4) continue;
                    long length = BitConverter.ToUInt32(four, 0);
                    if (length < 64 || length > from.Length - from.Position) continue;
                    using (Stream data = Seekable(from, file + "/" + name, length))
                    {
                        if (data == null) continue;
                        Fill(data, four);
                        data.Position = 0;
                        if (four[0] == 'P' && four[1] == 'K' && four[2] == 3 && four[3] == 4) { Inner(data, file + "/" + name, depth + 1); continue; }
                        if (four[0] == 'M' && four[1] == 'Z') { Add("packed", false, name); Dll(data, file + "/" + name, depth + 1); continue; }
                        Squeezed(data, four[0] == 0x1F && four[1] == 0x8B, name, file, depth);
                    }
                }
                catch (Exception e) { Unread.Add(file + "/" + name + ": damaged or locked (" + e.GetType().Name + ")"); }
            }
        }

        void Squeezed(Stream data, bool gzip, string name, string file, int depth)
        {
            try
            {
                using (Stream open = gzip ? (Stream)new GZipStream(data, CompressionMode.Decompress, true) : new DeflateStream(data, CompressionMode.Decompress, true))
                {
                    var head = new byte[2];
                    if (Fill(open, head) < 2 || head[0] != 'M' || head[1] != 'Z') return;
                    using (Stream code = Seekable(open, file + "/" + name, long.MaxValue, head))
                    {
                        Add("packed", false, name);
                        if (code != null) Dll(code, file + "/" + name, depth + 1);
                    }
                }
            }
            catch (InvalidDataException) { }   // not squeezed at all: a picture, a text
        }

        // ---------------------------------------------------------------- mods that come as source text

        static readonly (string id, Regex text)[] InSource =
        {
            ("web", new Regex(@"\b(HttpClient|WebClient|HttpWebRequest|WebRequest|TcpClient|UdpClient|ClientWebSocket|VSWebClient)\b|\bnew\s+Socket\s*\(")),
            ("server", new Regex(@"\b(HttpListener|TcpListener)\b")),
            // (A program is also started by "new Process { ... }.Start()" and through a name given to the class.)
            ("programs", new Regex(@"\bProcess\s*\.\s*Start\b|\bnew\s+(System\s*\.\s*Diagnostics\s*\.\s*)?Process(StartInfo)?\b|\bShellExecute|\bCreateProcess")),
            ("loadcode", new Regex(@"\bAssembly\s*\.\s*(LoadFrom|LoadFile|UnsafeLoadFrom)\b|\bAssembly\s*\.\s*Load\s*\(\s*(?!new\s+AssemblyName|"")|\bLoadFromStream\b|\bLoadFromAssemblyPath\b|\bCSharpCompilation\b|\bCSharpScript\b")),
            ("login", new Regex(@"\bClientSettings\s*\.\s*(Sessionkey|SessionSignature|MpToken)\b|\b(sessionkey|sessionsignature|mptoken)\b|clientsettings\.json", RegexOptions.IgnoreCase)),
            ("commands", new Regex(@"\.\s*(InjectConsole|ExecuteUnparsed)\s*\(")),
            ("registry", new Regex(@"\bRegistry(Key)?\s*\.\s*\w+|\bRegistry\s*\.\s*SetValue\b")),
            ("latecalls", new Regex(@"\bGetTypeFromProgID\b|\.\s*InvokeMember\s*\(")),
            ("crashlogs", CrashFiles),
            ("closes", new Regex(@"\bEnvironment\s*\.\s*(Exit|FailFast)\b")),
            ("native", new Regex(@"\[\s*(DllImport|LibraryImport)\b|\bNativeLibrary\s*\.\s*(Try)?Load\b")),
            ("rights", new Regex(@"\.\s*(SetRole|GrantPrivilege)\s*\(")),
            ("secrets", Secrets),
            ("files", new Regex(@"\bFile\s*\.\s*(WriteAll\w+|AppendAll\w+|Create|OpenWrite|Delete|Move|Copy)\b|\bDirectory\s*\.\s*(Delete|Move)\b"))
        };

        void Source(string text, string file)
        {
            anyOwn = true;
            // A name may be written with its letters as numbers (\u0050rocess): the compiler reads that, a search for the name doesn't.
            if (Regex.IsMatch(text, @"[A-Za-z_]\\u[0-9A-Fa-f]{4}|\\u[0-9A-Fa-f]{4}[A-Za-z_]\w*\s*[.(]") && !Regex.IsMatch(text, @"""[^""\n]*\\u[0-9A-Fa-f]{4}")) Unclear(file + ": names written as numbers");
            foreach (var (id, seen) in InSource) if (seen.IsMatch(text)) { Add(id, false, file); loads |= id == "loadcode"; }
            if (AutoStart.IsMatch(text) || Regex.IsMatch(text, @"SpecialFolder\s*\.\s*(Common)?Startup\b")) Add("autostart", true, file);
            if (!InSource[0].text.IsMatch(text)) return;   // (the order of the list matters here and below)
            foreach (Match a in Address.Matches(text))
            {
                string host = a.Groups[1].Value.ToLowerInvariant();
                if (NoSite.IsMatch(host)) continue;
                Add("web", false, host);
                if (OddHost.IsMatch(host) || BareNumber(host)) Add("oddaddress", false, host);
            }
            if (Webhook.IsMatch(text)) Add("webhook", true, file);
            if (InSource[2].text.IsMatch(text) && Regex.IsMatch(text, @"\bWriteAllBytes|\bnew\s+FileStream\b|\bFile\s*\.\s*(Create|OpenWrite)\b|\bDownloadFile")) Add("fetchrun", true, file);
        }

        // ---------------------------------------------------------------- things that are only odd together

        void Combine()
        {
            foreach (string p in programNames.Where(p => !fileNames.Contains(p))) Add("outsideprogram", false, p);
            // (Whether what one fetches is what the other starts can't be told from here, so this is no warning.)
            if (!Has("fetchrun")) foreach (string f in fetchesIn) foreach (string s in startsIn.Where(s => s != f)) Add("fetchapart", false, f + " and " + s);
            if (!anyOwn) foreach (ModAbility a in Abilities) a.own = true;   // nothing to tell them apart by
            void Both(string id, params string[] ids)
            {
                // Put together from several: a library's only when every part is.
                var parts = ids.Select(Get).Where(a => a != null).ToList();
                Add(id, true, Where(ids));
                ModAbility both = Get(id);
                both.own = parts.Any(a => a.own);
                foreach (string f in parts.SelectMany(a => a.from)) if (!both.from.Contains(f)) both.from.Add(f);
            }
            bool web = Has("web");
            string Where(params string[] ids) => string.Join("; ", ids.Select(Get).Where(a => a != null && a.Seen.Count > 0).Select(a => a.Seen[0]).Distinct());
            // Addresses written in a file that leaves the talking to another file of the mod.
            if (web)
            {
                string outer = library;
                foreach (var (lib, host) in hostsApart.Distinct())
                {
                    library = lib;
                    Add("web", false, host);
                    if (OddHost.IsMatch(host) || BareNumber(host)) Add("oddaddress", false, host);
                }
                foreach (var (lib, where) in webhooksApart.Distinct()) { library = lib; Add("webhook", true, where); }
                library = outer;
            }
            // (A mod that also saves what it fetches could have put the library there itself.)
            if (web && Has("loadcode"))
            {
                if (loads || fetchesIn.Count > 0) Both("downloadrun", "loadcode", "web");
                else Add("loadapart", false, Where("loadcode"));
            }
            if (web && (Has("login") || Has("secrets"))) Both("sendslogin", "login", "secrets");
            if (Has("crashlogs") && Has("closes")) Both("hidescrash", "crashlogs", "closes");
            // Hiding is a caution by itself: some authors only want to stop copying. With something risky it isn't.
            // (A tool's mark alone doesn't count: some of them are also used for other things, and leave every name readable.)
            if (unreadableCode && (Has("loadcode") || Has("programs") || Has("login") || Has("secrets") || Has("spies") || Has("closes") || Has("remotecommands") || Has("rights") || Has("readscode") || Has("crashlogs") || Has("modfiles") || Has("savefiles") || Has("autostart") || Has("stowaway")))
                Both("hiddenrisk", "loadcode", "programs", "login", "secrets", "spies", "closes", "remotecommands", "rights", "readscode", "crashlogs", "autostart", "modfiles", "savefiles");
            if (Has("hidden")) Abilities.RemoveAll(a => a.Id == "hidetool");
            // The warnings first, then in the order of the list.
            Abilities.Sort((a, b) => a.Warn != b.Warn ? (a.Warn ? -1 : 1) : Array.IndexOf(Ids, a.Id).CompareTo(Array.IndexOf(Ids, b.Id)));
        }

        static string Cut(string s)
        {
            var clean = new StringBuilder();
            foreach (char c in s) { if (clean.Length >= 60) { clean.Append("..."); break; } clean.Append(c < 0x20 || c > 0x7E ? '?' : c); }
            return clean.ToString();
        }
    }
}
