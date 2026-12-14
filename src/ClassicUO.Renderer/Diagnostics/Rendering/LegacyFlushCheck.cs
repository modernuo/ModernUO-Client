#if CUO_DEVTOOLS
// Checks legacy_flush_lazy and legacy_small_flush (Batcher2D.LazyPass.cs): at every draw with the basic effect, the pass last
// applied must be the one the draw needs (the selected technique for quad, mesh and direct draws, HueInstancedTechnique for
// instance draws), applied by this batcher since its Begin, with the parameter values the effect holds now; and the streams
// the batcher bound last must be the ones the draw reads (quad: the quad vertex buffer alone; instance and resident: the
// corner buffer and that instance buffer; direct and mesh draws read their caller's buffers, so the streams are unknown
// until the batcher binds again). Effects applied outside the batcher are seen only through Begin. This is the state
// the eager path (both switches off) gives every draw; the summary prints the switch states, so a run with them off is the
// baseline. A small flush must draw with HueTechnique (the instanced pass's pixel shader). CUO_LEGACY_FLUSH_CHECK=1.
// Lifetime: TEMPORARY; delete with the legacy_flush_lazy and legacy_small_flush switches once they have been default on for a while.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer;

public sealed partial class UltimaBatcher2D
{
    internal static class LegacyFlushCheck
    {
        internal static bool On = Environment.GetEnvironmentVariable("CUO_LEGACY_FLUSH_CHECK") == "1";

        /// <summary>Tests: receives mismatch lines instead of the log.</summary>
        internal static Action<string> Sink;

        private const int MaxMismatchLines = 20;

        internal struct Snapshot
        {
            public object Owner, Technique;
            public Matrix Transform, World;
            public Vector2 Viewport;
            public float Brightlight, Radius, GeoCam, LandQ;
        }

        private static Snapshot _applied;
        private static EffectParameter _geoCam, _landQ;
        private static Effect _paramsOf;
        private static int _lines;
        private static long _frames;
        private static object _streamOwner;
        private static VertexBuffer _stream0, _stream1;

        internal const int Quad = 0, Instance = 1, Direct = 2;

        internal static long Draws, InstanceDraws, Mismatches, SmallFlushes, SmallFlushSprites, SmallFlushMismatches;

        internal static void Reset()
        {
            _applied = default;
            _streamOwner = null;
            _stream0 = _stream1 = null;
            _paramsOf = null;
            _geoCam = _landQ = null;
            _lines = 0;
            Draws = InstanceDraws = Mismatches = SmallFlushes = SmallFlushSprites = SmallFlushMismatches = 0;
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void Applied(UltimaBatcher2D batcher)
        {
            if (!On) return;
            _applied = Take(batcher);
        }

        // Begin: other effects may have been applied since the last End
        [Conditional("CUO_DEVTOOLS")]
        internal static void Invalidate(UltimaBatcher2D batcher)
        {
            if (!On) return;
            _applied.Owner = null;
            _streamOwner = null;
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void StreamsBound(UltimaBatcher2D batcher, VertexBuffer stream0, VertexBuffer stream1)
        {
            if (!On) return;
            _streamOwner = batcher;
            _stream0 = stream0;
            _stream1 = stream1;
        }

        /// <summary>Before a draw: <paramref name="kind"/> is <see cref="Quad"/>, <see cref="Instance"/> (with its instance
        /// buffer) or <see cref="Direct"/>.</summary>
        [Conditional("CUO_DEVTOOLS")]
        internal static void BeforeDraw(UltimaBatcher2D batcher, int kind, VertexBuffer instances)
        {
            if (!On || batcher._customEffect != null) return;
            Draws++;
            bool instanced = kind == Instance;
            if (instanced) InstanceDraws++;
            Snapshot now = Take(batcher);
            now.Technique = instanced ? batcher._basicUOEffect.InstancedTechnique : batcher._basicUOEffect.SelectedTechnique;
            string diff = Diff(in _applied, in now);
            string streams = kind == Direct ? null : instanced
                ? StreamDiff(_streamOwner, _stream0, _stream1, batcher, batcher._cornerBuffer, instances)
                : StreamDiff(_streamOwner, _stream0, _stream1, batcher, batcher._vertexBuffer, null);
            if (kind == Direct) _streamOwner = null;
            if (diff != null || streams != null)
                Mismatch($"{(kind == Quad ? "quad" : instanced ? "instance" : "direct")} draw: {diff}{(diff != null && streams != null ? "; " : "")}{streams}", batcher);
        }

        /// <summary>Null when the streams the batcher bound last are the expected ones; otherwise what differs.</summary>
        internal static string StreamDiff(object owner, object stream0, object stream1, object batcher, object expected0, object expected1)
        {
            if (!ReferenceEquals(owner, batcher)) return "streams not bound by this batcher since its Begin or the last direct draw";
            if (ReferenceEquals(stream0, expected0) && ReferenceEquals(stream1, expected1)) return null;
            return $"streams bound {stream0?.GetHashCode()}/{stream1?.GetHashCode()}, expected {expected0?.GetHashCode()}/{expected1?.GetHashCode()}";
        }

        [Conditional("CUO_DEVTOOLS")]
        internal static void SmallFlush(UltimaBatcher2D batcher, int count)
        {
            if (!On) return;
            SmallFlushes++;
            SmallFlushSprites += count;
            if (batcher._basicUOEffect.HueSelected && batcher._customEffect == null && !batcher._geoOn && batcher._numSprites == 0) return;
            SmallFlushMismatches++;
            Mismatch($"small flush of {count}: technique {batcher._basicUOEffect.SelectedTechnique?.Name}, custom effect {batcher._customEffect != null}, " +
                     $"geo {batcher._geoOn}, quads queued {batcher._numSprites}", batcher);
        }

        /// <summary>Null when a draw finds what it needs applied; otherwise what differs (allocates only then).</summary>
        internal static string Diff(in Snapshot applied, in Snapshot now)
        {
            if (applied.Owner == null) return "no pass applied since Begin";
            if (!ReferenceEquals(applied.Owner, now.Owner)) return "the last pass applied is another batcher's";
            bool technique = ReferenceEquals(applied.Technique, now.Technique);
            bool values = Same(in applied.Transform, in now.Transform) && Same(in applied.World, in now.World) &&
                          Same(in applied.Viewport, in now.Viewport) && Same(in applied.Brightlight, in now.Brightlight) &&
                          Same(in applied.Radius, in now.Radius) && Same(in applied.GeoCam, in now.GeoCam) && Same(in applied.LandQ, in now.LandQ);
            if (technique && values) return null;
            return $"applied technique {Name(applied.Technique)}, needs {Name(now.Technique)}" +
                   (values ? "" : $"; parameters changed since the apply: transform {Same(in applied.Transform, in now.Transform)}, " +
                                  $"world {applied.World.Translation}/{now.World.Translation}, viewport {applied.Viewport}/{now.Viewport}, " +
                                  $"brightlight {applied.Brightlight}/{now.Brightlight}, radius {applied.Radius}/{now.Radius}, " +
                                  $"geocam {applied.GeoCam}/{now.GeoCam}, landq {applied.LandQ}/{now.LandQ}");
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

        private static Snapshot Take(UltimaBatcher2D batcher)
        {
            var effect = batcher._basicUOEffect;
            if (!ReferenceEquals(_paramsOf, effect))
            {
                _paramsOf = effect;
                _geoCam = effect.Parameters["GeoCam"];
                _landQ = effect.Parameters["LandCameraQ"];
            }

            return new Snapshot
            {
                Owner = batcher,
                Technique = effect.CurrentTechnique,
                Transform = effect.MatrixTransform.GetValueMatrix(),
                World = effect.WorldMatrix.GetValueMatrix(),
                Viewport = effect.Viewport.GetValueVector2(),
                Brightlight = effect.Brighlight.GetValueSingle(),
                Radius = effect.CircleOfTransparencyRadius.GetValueSingle(),
                GeoCam = _geoCam?.GetValueSingle() ?? 0f,
                LandQ = _landQ?.GetValueSingle() ?? 0f
            };
        }

        private static bool Same<T>(in T a, in T b) where T : unmanaged =>
            MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in a, 1)).SequenceEqual(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in b, 1)));

        private static string Name(object technique) => technique is EffectTechnique t ? t.Name : technique?.ToString() ?? "none";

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
