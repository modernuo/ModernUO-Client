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
        // Linux and macOS: the tests' calls into FNA find the native libraries the way the client's do. Uo.Sdl3 maps SDL3 by
        // itself.
        [ModuleInitializer]
        internal static void MapNativeLibraries()
        {
            ClassicUO.Graphics.Fna.FnaLibraries.Init();
        }

        // No test may open a message window on the screen of whoever sits there, also not one that fails: it would wait for a
        // click, and the client ends the process after it. This runs in the child processes too.
        [ModuleInitializer]
        internal static void OpenNoMessageBox()
        {
            CUOEnviroment.NoMessageBox = true;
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
