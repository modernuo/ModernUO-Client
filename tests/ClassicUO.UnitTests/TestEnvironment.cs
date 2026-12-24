using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xunit;

namespace ClassicUO.UnitTests
{
    // Process-wide statics that tests share, made deterministic once for the whole run.
    internal static class TestEnvironment
    {
        // Linux and macOS: the tests' calls into FNA and SDL3-CS find the native libraries the way the client's do. Uo.Render
        // maps SDL3-CS when it is first used, which a test that calls SDL3-CS alone does not do
        [ModuleInitializer]
        internal static void MapNativeLibraries()
        {
            ClassicUO.Graphics.Fna.FnaDllMap.Init();
            RuntimeHelpers.RunModuleConstructor(typeof(Uo.Render.SdlLibrary).Module.ModuleHandle);
        }

        // The client gets a 1 ms system timer from SDL's native init; the test host does not, so on Windows every short
        // Thread.Sleep or timed wait rounds up to the 15.6 ms default tick and the timing-sensitive tests (DecodeBudgetTests,
        // FirstSightDecoderTests, ChunkLoadingTests) go flaky under load. The period lasts until the process exits.
        [ModuleInitializer]
        internal static void RaiseTimerResolution()
        {
            if (OperatingSystem.IsWindows())
            {
                _ = TimeBeginPeriod(1);
            }
        }

        [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
        private static extern uint TimeBeginPeriod(uint uPeriod);
    }

    // MusicStream and Mp3Decoder tests: the static OpenMemoryOverride hook and the global LiveInputAllocations count are
    // process-wide, so every test that opens a decoder runs in this collection, alone.
    [CollectionDefinition("Mp3DecoderGlobals", DisableParallelization = true)]
    public class Mp3DecoderGlobalsCollection { }
}
