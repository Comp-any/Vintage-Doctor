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
    }

    /// <summary>
    /// Reads a mod's zip, folder or DLL and lists what its code is able to do. It can't say what the author meant, and
    /// someone who wants to hide something can get past it: finding nothing isn't proof that a mod is safe.
    /// </summary>
    internal sealed class ModScan
    {
        /// <summary>Raised when the scan finds other things than before, so that remembered answers are thrown away.</summary>
        public const int Version = 1;

        /// <summary>Every id an ability can have.</summary>
        public static readonly string[] Ids =
        {
            "remotecommands", "downloadrun", "closesothers", "sendslogin", "hiddenrisk", "spies", "disguised", "oneplayerrights", "hidescrash",   // warnings
            "partcommands", "web", "server", "programs", "loadcode", "packed", "native", "login", "secrets", "userfolders", "closes", "rights", "oneplayer", "readscode", "crashlogs", "hidden", "hidetool", "scripts"
        };

        public readonly List<ModAbility> Abilities = new List<ModAbility>();
        /// <summary>Files that look like code and couldn't be read, and why.</summary>
        public readonly List<string> Unread = new List<string>();
        public int CodeFiles;
        /// <summary>Every function outside the mod that its code names, "Type.Member" (only filled when a test tool asks for it).</summary>
        public static HashSet<string> Uses = null;
        /// <summary>The file itself couldn't be opened.</summary>
        public string Error;

        public bool Has(string id) => Abilities.Any(a => a.Id == id);
        public ModAbility Get(string id) => Abilities.FirstOrDefault(a => a.Id == id);
        public IEnumerable<ModAbility> Warnings => Abilities.Where(a => a.Warn);
        /// <summary>What this version can do that an earlier one couldn't.</summary>
        public List<ModAbility> NewSince(ModScan earlier) => Abilities.Where(a => earlier == null || !earlier.Has(a.Id)).ToList();

        void Add(string id, bool warn, string seen)
        {
            ModAbility a = Get(id);
            if (a == null) Abilities.Add(a = new ModAbility { Id = id });
            a.Warn |= warn;
            if (!string.IsNullOrEmpty(seen) && a.Seen.Count < 12 && !a.Seen.Contains(seen)) a.Seen.Add(seen);
        }

        // ---------------------------------------------------------------- files

        const long MostBytes = 48L * 1024 * 1024;
        const int MostFiles = 20000;

        /// <summary>Scans a mod's .zip, .dll or .cs file, or its folder. Never throws.</summary>
        public static ModScan Of(string path)
        {
            var scan = new ModScan();
            try
            {
                if (Directory.Exists(path))
                {
                    foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Take(MostFiles))
                    {
                        string f = file;
                        scan.OneFile(Path.GetRelativePath(path, f).Replace('\\', '/'), new FileInfo(f).Length, () => File.OpenRead(f));
                    }
                }
                else if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                {
                    scan.OneFile(Path.GetFileName(path), new FileInfo(path).Length, () => File.OpenRead(path));
                }
                else
                {
                    using (ZipArchive zip = ZipFile.OpenRead(path))
                        foreach (ZipArchiveEntry e in zip.Entries.Take(MostFiles))
                            if (!e.FullName.EndsWith("/", StringComparison.Ordinal)) scan.OneFile(e.FullName, e.Length, e.Open);
                }
                scan.Combine();
            }
            catch (Exception e) { scan.Error = e.Message; }
            return scan;
        }

        /// <summary>Scans one DLL's bytes (for tests).</summary>
        public static ModScan OfDll(byte[] dll, string name)
        {
            var scan = new ModScan();
            scan.Dll(dll, name, 0);
            scan.Combine();
            return scan;
        }

        static readonly HashSet<string> ScriptEndings = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".exe", ".bat", ".cmd", ".ps1", ".vbs", ".sh", ".msi", ".scr", ".jar" };
        static readonly HashSet<string> NativeEndings = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".dll", ".so", ".dylib" };

        void OneFile(string name, long length, System.Func<Stream> open)
        {
            string ending = Path.GetExtension(name);
            if (ScriptEndings.Contains(ending)) Add("scripts", false, name);
            if (ending.Equals(".cs", StringComparison.OrdinalIgnoreCase))
            {
                if (length > 0 && length < 4 * 1024 * 1024)
                    using (var r = new StreamReader(open())) { CodeFiles++; Source(r.ReadToEnd(), name); }
                return;
            }
            if (length < 64) return;
            var head = new byte[4];
            using (Stream s = open()) if (Fill(s, head) < 4) return;
            bool windows = head[0] == 'M' && head[1] == 'Z', linux = head[0] == 0x7F && head[1] == 'E' && head[2] == 'L' && head[3] == 'F';
            bool code = NativeEndings.Contains(ending) || name.IndexOf(".so.", StringComparison.OrdinalIgnoreCase) > 0;
            if (!windows)
            {
                if (linux && code) Add("native", false, name);
                else if (linux && !ScriptEndings.Contains(ending) && ending.Length > 0) Add("disguised", true, name);
                return;
            }
            if (!code && !ScriptEndings.Contains(ending)) Add("disguised", true, name);
            if (length > MostBytes) { Unread.Add(name + ": too large"); return; }
            var bytes = new byte[length];
            using (Stream s = open()) if (Fill(s, bytes) < bytes.Length) { Unread.Add(name + ": shorter than it says"); return; }
            Dll(bytes, name, 0);
        }

        static int Fill(Stream s, byte[] into)
        {
            int at = 0, n;
            while (at < into.Length && (n = s.Read(into, at, into.Length - at)) > 0) at += n;
            return at;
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
        }

        sealed class Method
        {
            public string Name, TypeName;
            public List<Step> Steps = new List<Step>();
            public HashSet<MethodDefinitionHandle> Calls = new HashSet<MethodDefinitionHandle>();
        }

        static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)).GroupBy(o => o.Value).ToDictionary(g => g.Key, g => g.First());

        void Dll(byte[] bytes, string file, int depth)
        {
            try
            {
                using (var pe = new PEReader(ImmutableArray.Create(bytes)))
                {
                    if (!pe.HasMetadata) { Add("native", false, file); return; }
                    CodeFiles++;
                    MetadataReader md = pe.GetMetadataReader();
                    Dictionary<MethodDefinitionHandle, Method> methods = ReadMethods(pe, md);
                    Look(md, methods, file);
                    Hidden(md, methods, file);
                    if (depth < 2) Resources(pe, md, file, depth);
                }
            }
            catch (BadImageFormatException)
            {
                // The game may still be able to load it: tools that hide code break these tables on purpose.
                Unread.Add(file + ": its tables are broken");
                Unclear(file + ": can't be read the normal way");
            }
            catch (Exception e) { Unread.Add(file + ": " + e.GetType().Name); }
        }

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
                try { il = pe.GetMethodBody(d.RelativeVirtualAddress).GetILBytes(); } catch (BadImageFormatException) { broken++; continue; }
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
                    case OperandType.InlineSwitch: at += 4 + 4 * BitConverter.ToInt32(il, at); break;
                    default:
                        s.Number = BitConverter.ToInt32(il, at);
                        at += 4;
                        if (op.OperandType == OperandType.InlineString) s.Text = md.GetUserString(MetadataTokens.UserStringHandle(s.Number & 0xFFFFFF));
                        else if (op.OperandType == OperandType.InlineMethod || op.OperandType == OperandType.InlineField || op.OperandType == OperandType.InlineTok || op.OperandType == OperandType.InlineType)
                            Name(md, MetadataTokens.EntityHandle(s.Number), s, m, moved);
                        break;
                }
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
            "WriteProcessMemory", "ReadProcessMemory", "CreateRemoteThread", "VirtualAllocEx", "NtWriteVirtualMemory", "QueueUserAPC", "SetWindowsHookEx", "SetWindowsHookExA", "SetWindowsHookExW"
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

        void Look(MetadataReader md, Dictionary<MethodDefinitionHandle, Method> methods, string file)
        {
            var hosts = new List<string>();
            bool web = false;
            var closing = new HashSet<MethodDefinitionHandle>();
            var reading = new HashSet<MethodDefinitionHandle>();
            var breaking = new HashSet<MethodDefinitionHandle>();
            foreach (var kv in methods)
            {
                Method m = kv.Value;
                bool namesPlayer = false, asksPlayer = false;
                string number = null;
                for (int i = 0; i < m.Steps.Count; i++)
                {
                    Step s = m.Steps[i];
                    if (s.Text != null)
                    {
                        foreach (Match a in Address.Matches(s.Text)) hosts.Add(a.Groups[1].Value.ToLowerInvariant());
                        if (Secrets.IsMatch(s.Text)) Add("secrets", false, At(m) + ": " + Cut(s.Text));
                        if (CrashFiles.IsMatch(s.Text)) Add("crashlogs", false, At(m) + ": " + Cut(s.Text));
                        if (LoginNames.Contains(s.Text)) Add("login", false, At(m));
                        if (PlayerNumber.IsMatch(s.Text) && s.Text.Any(char.IsDigit) && s.Text.Any(char.IsUpper) && s.Text.Any(char.IsLower)) { namesPlayer = true; number = s.Text; }
                        continue;
                    }
                    if (s.Member == null || s.Type == null || !s.Own.IsNil) continue;
                    string type = s.Type, member = s.Member;
                    Uses?.Add(type + "." + member);
                    if (member == "get_PlayerUID") asksPlayer = true;
                    if (type.EndsWith("." + "Crash~Reporter".Replace("~", ""), StringComparison.Ordinal)) Add("crashlogs", false, At(m));
                    if (member == "GetILAsByteArray" || (member == "ReadMethodBody" && type.EndsWith(".PatchProcessor", StringComparison.Ordinal)) || type == "System.Reflection.PortableExecutable.PEReader"
                        || (Under(type, "Mono.Cecil.") && (member == "ReadAssembly" || member == "ReadModule"))) { Add("readscode", false, At(m)); reading.Add(kv.Key); }
                    if (type == "System.Runtime.InteropServices.Marshal" && member.StartsWith("Write", StringComparison.Ordinal)) breaking.Add(kv.Key);
                    if (type == "System.Net.HttpListener" || type == "System.Net.Sockets.TcpListener") Add("server", false, At(m));
                    else if (Under(type, "System.Net.Http.HttpClient") || Under(type, "System.Net.Http.HttpMessageInvoker") || type == "System.Net.WebClient" || type == "System.Net.WebRequest" || type == "System.Net.HttpWebRequest"
                        || Under(type, "System.Net.Sockets.") || Under(type, "System.Net.WebSockets.Client") || Under(type, "Vintagestory.Common.VSWebClient")) web = true;
                    else if (type == "System.Diagnostics.Process" && member == "Start") Add("programs", false, At(m));
                    else if (type == "System.Reflection.Assembly" && (member == "LoadFrom" || member == "LoadFile" || member == "UnsafeLoadFrom" || (member == "Load" && s.FirstParameter == "System.Byte[]"))) Add("loadcode", false, At(m));
                    else if (Under(type, "System.Runtime.Loader.AssemblyLoadContext") && member.StartsWith("LoadFrom", StringComparison.Ordinal)) Add("loadcode", false, At(m));
                    else if (Under(type, "Microsoft.CodeAnalysis.") && member == "Emit") Add("loadcode", false, At(m));
                    else if (type == "System.Environment" && (member == "Exit" || member == "FailFast")) { Add("closes", false, At(m)); closing.Add(kv.Key); }
                    else if (type == "System.Diagnostics.Process" && member == "Kill") { Add("closes", false, At(m)); closing.Add(kv.Key); }
                    else if (type == "System.Environment" && member == "GetFolderPath" && i > 0 && UserFolder(Number(m.Steps[i - 1])) is string folder) Add("userfolders", false, At(m) + ": " + folder);
                    else if ((type.EndsWith(".IPermissionManager", StringComparison.Ordinal) && (member == "SetRole" || member == "GrantPrivilege" || member == "AddPrivilegeToGroup"))
                        || (type.EndsWith(".IServerPlayer", StringComparison.Ordinal) && member == "SetRole") || (type.EndsWith(".IPlayerRole", StringComparison.Ordinal) && member == "GrantPrivilege")) Add("rights", false, At(m));
                    else if (type.EndsWith("ClientSettings", StringComparison.Ordinal) && (member == "get_Sessionkey" || member == "get_SessionSignature" || member == "get_MpToken")) Add("login", false, At(m));
                }
                if (namesPlayer && asksPlayer)
                {
                    Add("oneplayer", false, At(m) + ": " + number);
                    if (Reaches(methods, kv.Key, 3, s => s.Member == "SetRole" || s.Member == "GrantPrivilege" || s.Member == "InjectConsole")) Add("oneplayerrights", true, At(m) + ": " + number);
                }
            }
            if (web)
            {
                Add("web", false, null);
                foreach (string h in hosts.Distinct()) Add("web", false, h);
                fileWeb.Add(file);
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
            Commands(methods);
        }

        readonly HashSet<string> fileWeb = new HashSet<string>(StringComparer.Ordinal);

        static string UserFolder(int number)
        {
            // The game's own folders are found through the game; its data folder is in ApplicationData, so that one says nothing.
            switch (number)
            {
                case (int)Environment.SpecialFolder.LocalApplicationData: return "LocalAppData";
                case (int)Environment.SpecialFolder.Desktop: case (int)Environment.SpecialFolder.DesktopDirectory: return "Desktop";
                case (int)Environment.SpecialFolder.Personal: return "Documents";
                case (int)Environment.SpecialFolder.Startup: return "Startup";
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
            foreach (MethodDefinitionHandle handler in handlers)
                foreach (MethodDefinitionHandle h in Within(methods, handler, 3))
                {
                    if (!methods.TryGetValue(h, out Method m)) continue;
                    for (int i = 0; i < m.Steps.Count; i++)
                    {
                        Step s = m.Steps[i];
                        if (!s.Own.IsNil || s.Type == null) continue;
                        bool chat = s.Member == "SendChatMessage" && s.Type.EndsWith(".ICoreClientAPI", StringComparison.Ordinal);
                        bool console = s.Member == "InjectConsole" && s.Type.EndsWith(".ICoreServerAPI", StringComparison.Ordinal);
                        if (!chat && !console) continue;
                        int from = FirstArgument(m.Steps, i);
                        switch (from < 0 ? "part" : TextFrom(m.Steps, from, 0))
                        {
                            case "whole": Add("remotecommands", true, At(m)); break;
                            case "part": Add("partcommands", false, At(m)); break;
                        }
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
        void Resources(PEReader pe, MetadataReader md, string file, int depth)
        {
            if (pe.PEHeaders.CorHeader == null || pe.PEHeaders.CorHeader.ResourcesDirectory.Size == 0) return;
            foreach (ManifestResourceHandle h in md.ManifestResources)
            {
                ManifestResource r = md.GetManifestResource(h);
                if (!r.Implementation.IsNil) continue;
                string name = md.GetString(r.Name);
                byte[] data;
                try
                {
                    PEMemoryBlock block = pe.GetSectionData(pe.PEHeaders.CorHeader.ResourcesDirectory.RelativeVirtualAddress);
                    BlobReader reader = block.GetReader((int)r.Offset, block.Length - (int)r.Offset);
                    int length = reader.ReadInt32();
                    if (length < 64 || length > MostBytes || length > reader.RemainingBytes) continue;
                    data = reader.ReadBytes(length);
                }
                catch (Exception) { continue; }
                byte[] code = data[0] == 'M' && data[1] == 'Z' ? data : Squeezed(data);
                if (code != null)
                {
                    Add("packed", false, name);
                    Dll(code, file + "/" + name, depth + 1);
                }
            }
        }

        static byte[] Squeezed(byte[] data)
        {
            foreach (bool gzip in new[] { data[0] == 0x1F && data[1] == 0x8B, false })
            {
                try
                {
                    using (var from = new MemoryStream(data))
                    using (Stream open = gzip ? (Stream)new GZipStream(from, CompressionMode.Decompress) : new DeflateStream(from, CompressionMode.Decompress))
                    {
                        var head = new byte[2];
                        if (Fill(open, head) < 2 || head[0] != 'M' || head[1] != 'Z') continue;
                        using (var all = new MemoryStream())
                        {
                            all.Write(head, 0, 2);
                            var some = new byte[81920];
                            int n;
                            while ((n = open.Read(some, 0, some.Length)) > 0 && all.Length < MostBytes) all.Write(some, 0, n);
                            return all.ToArray();
                        }
                    }
                }
                catch (InvalidDataException) { }
                catch (IOException) { }
            }
            return null;
        }

        // ---------------------------------------------------------------- mods that come as source text

        static readonly (string id, Regex text)[] InSource =
        {
            ("web", new Regex(@"\b(HttpClient|WebClient|HttpWebRequest|TcpClient|UdpClient|ClientWebSocket)\b")),
            ("programs", new Regex(@"\bProcess\s*\.\s*Start\b")),
            ("loadcode", new Regex(@"\bAssembly\s*\.\s*(LoadFrom|LoadFile|UnsafeLoadFrom)\b")),
            ("closes", new Regex(@"\bEnvironment\s*\.\s*(Exit|FailFast)\b")),
            ("native", new Regex(@"\[\s*DllImport\b")),
            ("rights", new Regex(@"\.\s*(SetRole|GrantPrivilege)\s*\(")),
            ("secrets", Secrets)
        };

        void Source(string text, string file)
        {
            foreach (var (id, seen) in InSource) if (seen.IsMatch(text)) Add(id, false, file);
            if (Has("web")) foreach (Match a in Address.Matches(text)) Add("web", false, a.Groups[1].Value.ToLowerInvariant());
        }

        // ---------------------------------------------------------------- things that are only odd together

        void Combine()
        {
            bool web = Has("web");
            string Where(params string[] ids) => string.Join("; ", ids.Select(Get).Where(a => a != null && a.Seen.Count > 0).Select(a => a.Seen[0]).Distinct());
            if (web && Has("loadcode")) Add("downloadrun", true, Where("loadcode"));
            if (web && (Has("login") || Has("secrets"))) Add("sendslogin", true, Where("login", "secrets"));
            if (Has("crashlogs") && Has("closes")) Add("hidescrash", true, Where("crashlogs", "closes"));
            // Hiding is a caution by itself: some authors only want to stop copying. With something risky it isn't.
            // (A tool's mark alone doesn't count: some of them are also used for other things, and leave every name readable.)
            if (unreadableCode && (Has("loadcode") || Has("programs") || Has("login") || Has("secrets") || Has("spies") || Has("closes") || Has("remotecommands") || Has("rights") || Has("readscode") || Has("crashlogs")))
                Add("hiddenrisk", true, Where("loadcode", "programs", "login", "secrets", "spies", "closes", "remotecommands", "rights", "readscode", "crashlogs"));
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
