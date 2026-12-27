// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Reflection;
using System.Runtime.InteropServices;

namespace ClassicUO.Graphics
{
    /// <summary>
    /// Finds the native libraries on Linux and macOS, where the files have names .NET does not try. The names are those of
    /// FNA's own map (FNA.dll.config, external/FNA/app.config).
    /// </summary>
    /// <remarks>
    /// .NET asks a resolver only for the imports (DllImport, LibraryImport) of the assembly it is set for, and never for
    /// NativeLibrary.Load. So an assembly with such imports calls <see cref="Map"/> in a module initializer, and a load by name
    /// goes through <see cref="TryLoad"/>. SDL3's bindings (Uo.Sdl3) map themselves.
    /// </remarks>
    public static class NativeLibraries
    {
        public static readonly string Os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "osx" : "linux";

        private static IntPtr _sdl; // loaded ahead of a library that links it

        /// <summary>Loads a library by its name in the imports, next to the program first.</summary>
        public static bool TryLoad(string library, Assembly assembly, out IntPtr handle)
        {
            LoadNeededFirst(library, assembly, null);

            return NativeLibrary.TryLoad(FileName(library, Os) ?? library, assembly, null, out handle);
        }

        /// <exception cref="DllNotFoundException">It is not there, or something it links is not.</exception>
        public static IntPtr Load(string library, Assembly assembly)
        {
            LoadNeededFirst(library, assembly, null);

            return NativeLibrary.Load(FileName(library, Os) ?? library, assembly, null);
        }

        /// <returns>The file to load before <paramref name="library"/>, or null. FNA3D and FAudio link SDL3, and outside Windows
        /// their files do not say where it is: loaded first, it is found by its name.</returns>
        public static string NeededFirst(string library, string os) =>
            os != "windows" && library is "FNA3D" or "FAudio" ? FileName("SDL3", os) : null;

        /// <summary>For an assembly that has a resolver of its own. A failure is left to the load that follows, which names what
        /// is missing.</summary>
        public static void LoadNeededFirst(string library, Assembly assembly, DllImportSearchPath? path = null)
        {
            if (_sdl == IntPtr.Zero && NeededFirst(library, Os) is { } file)
            {
                NativeLibrary.TryLoad(file, assembly, path, out _sdl);
            }
        }

        /// <param name="os">As FNA's map names it; every Unix but macOS has the names of Linux.</param>
        /// <returns>Null for a library that has its own name everywhere.</returns>
        public static string FileName(string library, string os)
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
