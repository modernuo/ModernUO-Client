using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SDL3;

/// <summary>
/// Finds SDL3 on Linux and macOS, where its file has a name .NET does not try, for the imports of this assembly. .NET asks a
/// resolver only for the assembly it is set for: one with SDL3 imports of its own needs its own (NativeLibraries.Map).
/// </summary>
public static class SdlLibrary
{
    public static string FileName(bool macOS) => macOS ? "libSDL3.0.dylib" : "libSDL3.so.0";

    /// <summary>The file the resolver loads for an import of <paramref name="library"/>; null leaves it to .NET.</summary>
    internal static string FileFor(string library, bool macOS) => library == "SDL3" ? FileName(macOS) : null;

    // The runtime runs this before the first call into this assembly, an import included, and NativeAOT at start. So whoever
    // calls SDL first finds it mapped. Nobody else may set a resolver here: a second one throws.
#pragma warning disable CA2255 // meant for applications; the resolver has to be there before the first import
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void MapImports()
    {
        // Windows finds it by the name in the imports
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        NativeLibrary.SetDllImportResolver(typeof(SdlLibrary).Assembly, static (name, assembly, path) =>
            FileFor(name, OperatingSystem.IsMacOS()) is { } file ? NativeLibrary.Load(file, assembly, path) : IntPtr.Zero);
    }
}
