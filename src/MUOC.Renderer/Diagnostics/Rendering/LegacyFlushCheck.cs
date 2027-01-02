#if MUOC_DEVTOOLS
// Checks legacy_flush_lazy and legacy_small_flush (Batcher2D.LazyPass.cs) and the batcher's own "changed" flags
// (Batcher2D.Device.cs): before every draw the device must have been given the program the draw needs (the selected one for
// quad, mesh and direct draws, HueInstanced for instance draws) and the uniforms the batcher holds now. Only the device
// can change the native state behind that (FnaTypesTests); the draws name their buffers themselves. The summary prints the switch
// states. A small flush must draw with Hue (the pixel shader of HueInstanced). MUOC_LEGACY_FLUSH_CHECK=1.
// Lifetime: TEMPORARY; delete with the legacy_flush_lazy and legacy_small_flush switches once they have been default on for a while.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using MUOC.Graphics;
using MUOC.Utility.Logging;

namespace MUOC.Renderer;

public sealed partial class UltimaBatcher2D
{
    internal static class LegacyFlushCheck
    {
        internal static bool On = Environment.GetEnvironmentVariable("MUOC_LEGACY_FLUSH_CHECK") == "1";

        /// <summary>Tests: receives mismatch lines instead of the log.</summary>
        internal static Action<string> Sink;

        private const int MaxMismatchLines = 20;

        private static int _lines;
        private static long _frames;

        internal static long Draws, InstanceDraws, Mismatches, SmallFlushes, SmallFlushSprites, SmallFlushMismatches;

        internal static void Reset()
        {
            _lines = 0;
            Draws = InstanceDraws = Mismatches = SmallFlushes = SmallFlushSprites = SmallFlushMismatches = 0;
        }

        [Conditional("MUOC_DEVTOOLS")]
        internal static void BeforeDraw(UltimaBatcher2D batcher, bool instanced)
        {
            if (!On) return;
            Draws++;
            if (instanced) InstanceDraws++;
            string diff = Diff(batcher.Gfx.HeldProgram, batcher.Gfx.HeldUniforms, instanced ? GfxProgram.HueInstanced : batcher._program, in batcher._uniforms);
            if (diff != null) Mismatch($"{(instanced ? "instance" : "quad")} draw: {diff}", batcher);
        }

        [Conditional("MUOC_DEVTOOLS")]
        internal static void SmallFlush(UltimaBatcher2D batcher, int count)
        {
            if (!On) return;
            SmallFlushes++;
            SmallFlushSprites += count;
            if (batcher._program == GfxProgram.Hue && !batcher._geoOn && batcher._numSprites == 0) return;
            SmallFlushMismatches++;
            Mismatch($"small flush of {count}: program {batcher._program}, geo {batcher._geoOn}, quads queued {batcher._numSprites}", batcher);
        }

        /// <summary>Null when a draw finds what it needs set; otherwise what differs (allocates only then).</summary>
        internal static string Diff(GfxProgram setProgram, in GfxUniforms set, GfxProgram program, in GfxUniforms now)
        {
            bool values = Same(in set, in now);
            if (setProgram == program && values) return null;
            return $"set program {setProgram}, needs {program}" +
                   (values ? "" : $"; uniforms changed since they were set: transform {Same(in set.MatrixTransform, in now.MatrixTransform)}, " +
                                  $"world {set.WorldMatrix.Translation}/{now.WorldMatrix.Translation}, viewport {set.ViewportSize}/{now.ViewportSize}, " +
                                  $"brightlight {set.Brightlight}/{now.Brightlight}, radius {set.CircleOfTransparencyRadius}/{now.CircleOfTransparencyRadius}, centre {set.CircleOfTransparencyCentre}/{now.CircleOfTransparencyCentre}, " +
                                  $"geocam {set.GeoCam}/{now.GeoCam}, landq {set.LandCameraQ}/{now.LandCameraQ}");
        }

        /// <summary>Once per world frame from the client: the summary every 300 frames (no clock read: the replay clock audit).</summary>
        internal static void Summary(bool lazy, int smallFlush)
        {
            if (!On) return;
            if (++_frames % 300 != 1) return;
            Log.Info($"[legacy-flush-check] legacy_flush_lazy {(lazy ? "on" : "off")}, legacy_small_flush {smallFlush}: {Draws} draws checked " +
                     $"({InstanceDraws} instance), {Mismatches} mismatches; {SmallFlushes} small flushes ({SmallFlushSprites} sprites), " +
                     $"{SmallFlushMismatches} of them mismatched");
        }

        private static bool Same<T>(in T a, in T b) where T : unmanaged =>
            MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in a, 1)).SequenceEqual(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in b, 1)));

        private static void Mismatch(string text, UltimaBatcher2D batcher)
        {
            Mismatches++;
            if (_lines >= MaxMismatchLines) return;
            _lines++;
            string line = $"[legacy-flush-check] lazy {batcher.LazyTechniqueRestore} small {batcher.SmallFlushInstances}: {text}";
            if (Sink != null) Sink(line);
            else Log.Warn(line);
        }
    }
}
#endif
