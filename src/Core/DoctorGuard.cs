using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Common;

namespace VintageDoctor
{
    /// <summary>
    /// Looks whether a mod has changed the doctor itself while the game runs (1.25.0), or the parts of .NET and Harmony it looks at mods
    /// with. All mods run in one program with the same rights, so this can't be prevented, and a mod made for it can get past this look
    /// too: finding nothing proves nothing. What is sure is a look from outside the game, before the mod has ever run.
    /// </summary>
    internal static class DoctorGuard
    {
        static readonly Assembly Own = typeof(DoctorGuard).Assembly;
        static readonly string[] Tools = { "System.Reflection.Metadata", "System.Reflection.PortableExecutable", "System.IO.Compression", "System.Security.Cryptography" };

        /// <summary>Each changed function, and the code that changed it.</summary>
        public static List<(Assembly by, string owner, string place)> Look()
        {
            var found = new List<(Assembly, string, string)>();
            foreach (MethodBase method in Harmony.GetAllPatchedMethods().ToList())
            {
                Type type = method?.DeclaringType;
                if (type == null || !Matters(type, method.Name)) continue;
                Patches all = Harmony.GetPatchInfo(method);
                if (all == null) continue;
                foreach (Patch p in all.Prefixes.Concat(all.Postfixes).Concat(all.Transpilers).Concat(all.Finalizers))
                {
                    Assembly by = p.PatchMethod?.DeclaringType?.Assembly;
                    if (by == Own && (p.owner ?? "").StartsWith("vintagedoctor", StringComparison.Ordinal)) continue;
                    found.Add((by, p.owner, type.FullName + "." + method.Name));
                }
            }
            return found;
        }

        // ---------------------------------------------------------------- the list of mods, and their files

        /// <summary>A mod as it was when the game started, before nearly every other mod had run.</summary>
        internal sealed class Started
        {
            public string Id, Name, Version, Path, When;
            public long Bytes;
            public DateTime Written, Made;
            /// <summary>It is one file, and that could be looked at.</summary>
            public bool File;
        }

        /// <summary>Code of every mod this program has run, this time or in a world before: known, so nothing that hides.</summary>
        static readonly HashSet<Assembly> ever = new HashSet<Assembly>();

        /// <summary>Takes note of the mods there are. Costs one look at each file's size and dates; nothing is read.</summary>
        public static List<Started> Note(ModSnapshot mods, string when)
        {
            lock (ever) foreach (ModEntry m in mods.Mods) foreach (Assembly a in m.Assemblies) ever.Add(a);
            return mods.UserMods.Select(m => Of(m.Id, m.Name, m.Version, m.SourcePath, when)).ToList();
        }

        internal static Started Of(string id, string name, string version, string path, string when)
        {
            var s = new Started { Id = id, Name = name, Version = version, Path = path, When = when };
            try
            {
                var f = string.IsNullOrEmpty(path) ? null : new FileInfo(path);
                if (f != null && f.Exists) { s.File = true; s.Bytes = f.Length; s.Written = f.LastWriteTimeUtc; s.Made = f.CreationTimeUtc; }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { s.File = false; }   // the scan says of the same file that it can't be read
            return s;
        }

        /// <summary>The mod's file now: 's' the same, 'c' changed, 'g' gone. (A folder is somebody's own work in progress and always the same.)</summary>
        public static char Now(Started s)
        {
            if (!s.File) return 's';
            Started now = Of(s.Id, s.Name, s.Version, s.Path, s.When);
            return !now.File ? 'g' : now.Bytes != s.Bytes || now.Written != s.Written || now.Made != s.Made ? 'c' : 's';
        }

        /// <summary>Mods that were there when the game started and aren't on its list any more. They still run: the game can't take a mod out.</summary>
        public static List<Started> Missing(IEnumerable<Started> started, IEnumerable<string> onList)
        {
            var there = new HashSet<string>(onList, StringComparer.OrdinalIgnoreCase);
            return started.Where(s => !there.Contains(s.Id)).GroupBy(s => s.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        }

        /// <summary>Files in the Mods folder that the game says it didn't load, and whose code is running: it left the list before the doctor could look.</summary>
        public static List<ModFile> Unlisted(FolderScan folder, IEnumerable<ModSnapshot> sides)
        {
            var found = new List<ModFile>();
            if (folder == null) return found;
            var listed = new HashSet<string>(sides.SelectMany(s => s.Mods).Select(m => m.Id), StringComparer.OrdinalIgnoreCase);
            var open = folder.Files.Where(f => !f.Loaded && f.ReadError == null && !string.IsNullOrEmpty(f.ModId) && !listed.Contains(f.ModId)).ToList();
            if (open.Count == 0) return found;
            var running = AppDomain.CurrentDomain.GetAssemblies();
            foreach (ModFile f in open)
            {
                var names = new HashSet<string>((f.Kind == "dll" ? new[] { f.Name } : f.Dlls.ToArray()).Select(Path.GetFileNameWithoutExtension), StringComparer.OrdinalIgnoreCase);
                foreach (Assembly a in running.Where(a => !a.IsDynamic && names.Contains(a.GetName().Name)))
                {
                    lock (ever) if (ever.Contains(a)) continue;
                    // (A library that many mods bring isn't a mod.)
                    if (HasSystem(a)) { found.Add(f); break; }
                }
            }
            return found;
        }

        static bool HasSystem(Assembly a)
        {
            Type[] types;
            try { types = a.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types; }
            return types.Any(t => t != null && !t.IsAbstract && typeof(ModSystem).IsAssignableFrom(t));
        }

        static bool Matters(Type type, string name)
        {
            // (The example mod shows on the doctor's own test how two mods patch one place.)
            if (type.Assembly == Own) { while (type.DeclaringType != null) type = type.DeclaringType; return type != typeof(SelfTest); }
            // Of Harmony only what this look itself asks: some good mods mend other parts of it, such as UnpatchAll.
            if (type == typeof(Harmony)) return name == nameof(Harmony.GetAllPatchedMethods) || name == nameof(Harmony.GetPatchInfo);
            return type.Namespace != null && Tools.Any(t => type.Namespace == t || type.Namespace.StartsWith(t + ".", StringComparison.Ordinal));
        }
    }
}
