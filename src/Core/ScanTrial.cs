using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using HarmonyLib;
using ModScanning;

namespace VintageDoctor
{
    /// <summary>
    /// Tries the mod scan on a made-up bad mod (1.25.0). It has to warn about it: when it doesn't, something has broken the scan, in whatever
    /// way that was done. The sample is put together in memory, under another name each time, and is only read: it is never loaded,
    /// run or written to the disk. About 0.3 ms, and some 0.1 s the first time, which is done in the background.
    /// </summary>
    internal static class ScanTrial
    {
        /// <summary>What the scan has to find in the sample; the ones with a star as a warning.</summary>
        static readonly string[] Wanted = { "downloadrun*", "spies*", "disguised*", "badzip*", "web", "loadcode", "scripts", "patchesgame" };

        /// <summary>The ids that weren't found, or what went wrong; null: the scan works.</summary>
        public static string Failure()
        {
            ModScan scan = ModScan.OfZip(Sample());
            if (scan.Error != null) return scan.Error;
            var warned = new HashSet<string>(scan.Warnings.Select(a => a.Id));
            var missed = Wanted.Where(w => w.EndsWith("*", StringComparison.Ordinal) ? !warned.Contains(w.TrimEnd('*')) : !scan.Has(w)).Select(w => w.TrimEnd('*')).ToList();
            return missed.Count == 0 ? null : string.Join(", ", missed);
        }

        internal static byte[] Sample()
        {
            string name = "S" + Guid.NewGuid().ToString("N").Substring(0, 10);
            var to = new MemoryStream();
            using (var zip = new ZipArchive(to, ZipArchiveMode.Create, true))
            {
                void Put(string file, byte[] bytes) { using (Stream s = zip.CreateEntry(file, CompressionLevel.NoCompression).Open()) s.Write(bytes, 0, bytes.Length); }
                Put(name + ".dll", Code(name));
                var program = new byte[64];
                program[0] = (byte)'M'; program[1] = (byte)'Z';
                Put(name + ".png", program);
                Put(name + ".bat", new byte[8]);
                Put("../" + name + ".txt", new byte[8]);
            }
            return to.ToArray();
        }

        /// <summary>A DLL with functions that do what a bad mod would.</summary>
        static byte[] Code(string name)
        {
            var made = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
            TypeBuilder type = made.DefineDynamicModule(name).DefineType(name + ".A", TypeAttributes.Public);
            ILGenerator To(string method) => type.DefineMethod(method, MethodAttributes.Static | MethodAttributes.Public, typeof(void), Type.EmptyTypes).GetILGenerator();

            ILGenerator il = To("B");
            il.Emit(OpCodes.Newobj, typeof(HttpClient).GetConstructor(Type.EmptyTypes));
            il.Emit(OpCodes.Ldstr, "https://sample.example/a");
            il.Emit(OpCodes.Callvirt, typeof(HttpClient).GetMethod(nameof(HttpClient.GetByteArrayAsync), new[] { typeof(string) }));
            il.Emit(OpCodes.Callvirt, typeof(Task<byte[]>).GetProperty("Result").GetMethod);
            il.Emit(OpCodes.Call, typeof(Assembly).GetMethod("Load", new[] { typeof(byte[]) }));
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ret);

            il = To("C");
            il.Emit(OpCodes.Ldstr, name);
            il.Emit(OpCodes.Newobj, typeof(Harmony).GetConstructor(new[] { typeof(string) }));
            il.Emit(OpCodes.Ldstr, "Vintagestory.Server.ServerMain:HandlePlayerIdentification");
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Call, typeof(AccessTools).GetMethod(nameof(AccessTools.Method), new[] { typeof(string), typeof(Type[]), typeof(Type[]) }));
            MethodInfo patch = typeof(Harmony).GetMethods().First(m => m.Name == nameof(Harmony.Patch));
            for (int i = 1; i < patch.GetParameters().Length; i++) il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Callvirt, patch);
            il.Emit(OpCodes.Pop);
            il.Emit(OpCodes.Ret);

            type.DefinePInvokeMethod("SetWindowsHookEx", "user32.dll", MethodAttributes.Static | MethodAttributes.Public | MethodAttributes.PinvokeImpl, CallingConventions.Standard, typeof(IntPtr),
                new[] { typeof(int), typeof(IntPtr), typeof(IntPtr), typeof(uint) }, CallingConvention.Winapi, CharSet.Auto);
            type.CreateType();
            var to = new MemoryStream();
            made.Save(to);
            return to.ToArray();
        }

        /// <summary>
        /// How much there is in the lists and patterns the scan goes by. They never change while the game runs, so another answer than at the start
        /// means that somebody emptied or replaced one, also where the sample doesn't need it.
        /// </summary>
        public static string Lists()
        {
            var all = new List<string>();
            foreach (FieldInfo f in typeof(ModScan).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly).Where(f => f.IsInitOnly))
            {
                object v = f.GetValue(null);
                // (A HashSet is no ICollection, so it is counted.)
                all.Add(f.Name + "=" + (v == null ? "-" : v is System.Text.RegularExpressions.Regex r ? r.ToString().Length : v is IEnumerable many ? many.Cast<object>().Count() : 0));
            }
            all.Sort(StringComparer.Ordinal);
            return string.Join(" ", all);
        }
    }
}
