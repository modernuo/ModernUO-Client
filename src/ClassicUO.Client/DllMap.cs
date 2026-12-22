extern alias sdl3core;

using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ClassicUO
{
    /// <summary>
    /// Linux and macOS: maps the names the bindings import ("SDL3") to the bundled files ("libSDL3.0.dylib"), which the
    /// runtime's own name probing doesn't find. A resolver serves one assembly, so each assembly with such imports gets one.
    /// </summary>
    internal static class DllMap
    {
        private static bool _done;

        internal static void Init()
        {
            if (!CUOEnviroment.IsUnix || _done)
            {
                return;
            }

            _done = true;

            Assembly fna = typeof(Microsoft.Xna.Framework.Graphics.ColorWriteChannels).Assembly;

            if (RuntimeFeature.IsDynamicCodeCompiled)
            {
                // JIT: FNA's module initializer sets its own resolver when FNA.dll.config is present, and throws if there is
                // one already. Run it first
                RuntimeHelpers.RunModuleConstructor(fna.ManifestModule.ModuleHandle);
            }

            Map(fna);
            Map(typeof(DllMap).Assembly);
            Map(typeof(Renderer.GpuInterop).Assembly);
            Map(typeof(global::Uo.Render.Renderer).Assembly);
            Map(typeof(sdl3core::SDL3.SDL).Assembly);
        }

        /// <summary>
        /// Loads a library for function pointers. NativeLibrary.Load by itself does not go through the resolvers set here.
        /// </summary>
        internal static IntPtr Open(string library, Assembly assembly)
        {
            IntPtr handle = CUOEnviroment.IsUnix ? Load(library, assembly, null) : IntPtr.Zero;

            return handle != IntPtr.Zero ? handle : NativeLibrary.Load(library, assembly, null);
        }

        /// <summary>The bundled file of an imported library, or the name itself when it isn't one of ours.</summary>
        internal static string FileName(string library, bool macOS) => library switch
        {
            "SDL3" => macOS ? "libSDL3.0.dylib" : "libSDL3.so.0",
            "FNA3D" => macOS ? "libFNA3D.0.dylib" : "libFNA3D.so.0",
            "FAudio" => macOS ? "libFAudio.0.dylib" : "libFAudio.so.0",
            _ => library
        };

        private static void Map(Assembly assembly)
        {
            try
            {
                NativeLibrary.SetDllImportResolver(assembly, Load);
            }
            catch (InvalidOperationException)
            {
                // the assembly has a resolver: FNA's own, which maps the same names
            }
        }

        private static IntPtr Load(string library, Assembly assembly, DllImportSearchPath? searchPath)
        {
            bool macOS = OperatingSystem.IsMacOS();
            string file = FileName(library, macOS);

            if (file == library)
            {
                return IntPtr.Zero; // not ours: the runtime's default lookup
            }

            if (library != "SDL3")
            {
                // FNA3D and FAudio link SDL3 by an rpath that only a NativeAOT cuo has; with SDL3 loaded they find it by name
                NativeLibrary.TryLoad(FileName("SDL3", macOS), assembly, searchPath, out _);
            }

            return NativeLibrary.Load(file, assembly, searchPath);
        }
    }
}
