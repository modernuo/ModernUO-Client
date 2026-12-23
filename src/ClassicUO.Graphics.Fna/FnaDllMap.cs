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
        internal static readonly string Os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "osx" : "linux";

        private static IntPtr _sdl; // loaded ahead of a library that links it

        /// <summary>Before the first use of FNA. FNA sets its resolver itself only where code can be compiled at run time, which
        /// the client turns off in all its builds (PublishAot), but not the test host.</summary>
        public static void Init()
        {
            if (OperatingSystem.IsWindows())
            {
                return;
            }

            Assembly fna = typeof(Microsoft.Xna.Framework.Game).Assembly;

            if (RuntimeFeature.IsDynamicCodeCompiled)
            {
                // FNA's module initializer throws if there is a resolver already: run it first
                RuntimeHelpers.RunModuleConstructor(fna.ManifestModule.ModuleHandle);
            }

            try
            {
                Map(fna);
            }
            catch (InvalidOperationException)
            {
                // FNA's own resolver has the same names, but does not load SDL3 ahead of what links it
                LoadNeededFirst("FNA3D", fna, null);
            }
        }

        // not in Init: the tests and tools do not call that. An application's NativeAOT build runs this at start.
#pragma warning disable CA2255 // meant for applications; the resolver has to be there before the first import of this assembly
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void MapOwnImports() => Map(typeof(FnaDllMap).Assembly);

        internal static IntPtr LoadFna3d()
        {
            LoadNeededFirst("FNA3D", typeof(FnaDllMap).Assembly, null);

            return NativeLibrary.Load(FileName("FNA3D", Os), typeof(FnaDllMap).Assembly, null);
        }

        internal static bool TryLoadFna3d(out IntPtr library)
        {
            LoadNeededFirst("FNA3D", typeof(FnaDllMap).Assembly, null);

            return NativeLibrary.TryLoad(FileName("FNA3D", Os), typeof(FnaDllMap).Assembly, null, out library);
        }

        /// <returns>The file to load before <paramref name="library"/>, or null. FNA3D and FAudio link SDL3, and outside Windows
        /// their files do not say where it is: loaded first, it is found by its name.</returns>
        internal static string NeededFirst(string library, string os) =>
            os != "windows" && library is "FNA3D" or "FAudio" ? FileName("SDL3", os) : null;

        // a failure is left to the load that follows, which names what is missing
        private static void LoadNeededFirst(string library, Assembly assembly, DllImportSearchPath? path)
        {
            if (_sdl == IntPtr.Zero && NeededFirst(library, Os) is { } file)
            {
                NativeLibrary.TryLoad(file, assembly, path, out _sdl);
            }
        }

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

        /// <summary>Sets the resolver of an assembly with imports of these libraries. Once per assembly: a second one throws.</summary>
        public static void Map(Assembly assembly)
        {
            // Windows finds them by the names in the imports
            if (!OperatingSystem.IsWindows())
            {
                NativeLibrary.SetDllImportResolver(assembly, static (name, from, path) =>
                {
                    if (FileName(name, Os) is not { } file)
                    {
                        return IntPtr.Zero;
                    }

                    LoadNeededFirst(name, from, path);

                    return NativeLibrary.Load(file, from, path);
                });
            }
        }
    }
}
