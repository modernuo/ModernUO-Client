// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ClassicUO.Graphics.Fna
{
    /// <summary>
    /// Finds the native libraries on Linux and macOS, where the files have names .NET does not try. The names are those of
    /// FNA's own map (FNA.dll.config, external/FNA/app.config).
    /// </summary>
    /// <remarks>
    /// .NET asks a resolver only for the imports (DllImport, LibraryImport) of the assembly it is set for, and never for
    /// NativeLibrary.Load. So this project has its own next to FNA's, and loads by name through <see cref="LoadFna3d"/>.
    /// </remarks>
    public static class FnaDllMap
    {
        private static readonly string Os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "osx" : "linux";

        /// <summary>Before the first use of FNA. FNA sets its resolver itself only where code can be compiled at run time, which
        /// the client turns off in all its builds (PublishAot).</summary>
        public static void Init() => Map(typeof(Microsoft.Xna.Framework.Game).Assembly);

        // not in Init: the tests and tools do not call that. An application's NativeAOT build runs this at start.
#pragma warning disable CA2255 // meant for applications; the resolver has to be there before the first import of this assembly
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void MapOwnImports() => Map(typeof(FnaDllMap).Assembly);

        internal static IntPtr LoadFna3d() => NativeLibrary.Load(FileName("FNA3D", Os), typeof(FnaDllMap).Assembly, null);

        internal static bool TryLoadFna3d(out IntPtr library) =>
            NativeLibrary.TryLoad(FileName("FNA3D", Os), typeof(FnaDllMap).Assembly, null, out library);

        /// <param name="os">As FNA's map names it; every Unix but macOS has the names of Linux.</param>
        /// <returns>Null for a library that has its own name everywhere.</returns>
        internal static string FileName(string library, string os)
        {
            (string Windows, string Mac, string Linux) names = library switch
            {
                "SDL3" => ("SDL3.dll", "libSDL3.0.dylib", "libSDL3.so.0"),
                "FNA3D" => ("FNA3D.dll", "libFNA3D.0.dylib", "libFNA3D.so.0"),
                "FAudio" => ("FAudio.dll", "libFAudio.0.dylib", "libFAudio.so.0"),
                "dav1dfile" => ("dav1dfile.dll", "libdav1dfile.1.dylib", "libdav1dfile.so.0"),
                "SDL2" => ("SDL2.dll", "libSDL2-2.0.0.dylib", "libSDL2-2.0.so.0"),
                _ => default
            };

            return os == "windows" ? names.Windows : os == "osx" ? names.Mac : names.Linux;
        }

        private static void Map(Assembly assembly)
        {
            // Windows finds them by the names in the imports
            if (!OperatingSystem.IsWindows())
            {
                NativeLibrary.SetDllImportResolver(assembly, static (name, from, path) =>
                    FileName(name, Os) is { } file ? NativeLibrary.Load(file, from, path) : IntPtr.Zero);
            }
        }
    }
}
