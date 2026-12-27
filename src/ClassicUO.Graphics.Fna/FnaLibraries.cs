// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace ClassicUO.Graphics.Fna
{
    /// <summary>The native libraries of FNA and of this project, by <see cref="NativeLibraries"/>. Goes with FNA.</summary>
    public static class FnaLibraries
    {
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
                NativeLibraries.Map(fna);
            }
            catch (InvalidOperationException)
            {
                // FNA's own resolver has the same names, but does not load SDL3 ahead of what links it
                NativeLibraries.LoadNeededFirst("FNA3D", fna);
            }
        }

        // not in Init: the tests and tools do not call that. An application's NativeAOT build runs this at start.
#pragma warning disable CA2255 // meant for applications; the resolver has to be there before the first import of this assembly
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void MapOwnImports() => NativeLibraries.Map(typeof(FnaLibraries).Assembly);

        internal static IntPtr LoadFna3d() => NativeLibraries.Load("FNA3D", typeof(FnaLibraries).Assembly);

        internal static bool TryLoadFna3d(out IntPtr library) => NativeLibraries.TryLoad("FNA3D", typeof(FnaLibraries).Assembly, out library);
    }
}
