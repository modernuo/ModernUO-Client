using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace Uo.Render;

/// <summary>
/// Finds SDL3 on Linux and macOS, where its file has a name .NET does not try, for the imports of this assembly and of
/// SDL3-CS (SDL3.Core), which only this project binds. FNA's copy of SDL3-CS is mapped by FnaDllMap.
/// </summary>
public static class SdlLibrary
{
    public static string FileName(bool macOS) => macOS ? "libSDL3.0.dylib" : "libSDL3.so.0";

    /// <summary>SDL3-CS belongs to the copy of this assembly in its own load context. Another copy that shares it (tests load
    /// some) finds it mapped, and a second resolver would throw.</summary>
    internal static bool OwnsSdl3Cs =>
        AssemblyLoadContext.GetLoadContext(typeof(SdlLibrary).Assembly) == AssemblyLoadContext.GetLoadContext(typeof(SDL3.SDL).Assembly);

#pragma warning disable CA2255 // meant for applications; the resolver has to be there before the first import
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void MapImports()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        DllImportResolver resolver = static (name, assembly, path) =>
            name == "SDL3" ? NativeLibrary.Load(FileName(OperatingSystem.IsMacOS()), assembly, path) : IntPtr.Zero;
        NativeLibrary.SetDllImportResolver(typeof(SdlLibrary).Assembly, resolver);

        if (OwnsSdl3Cs)
        {
            NativeLibrary.SetDllImportResolver(typeof(SDL3.SDL).Assembly, resolver);
        }
    }
}
