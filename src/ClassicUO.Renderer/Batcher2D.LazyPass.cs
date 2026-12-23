// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
using ClassicUO.Graphics;

namespace ClassicUO.Renderer
{
    // legacy_flush_lazy: whether an instance flush leaves HueInstanced as the program for the next one. The device now does that
    // for both states of the switch: it changes the program only when a draw needs another one. What is left of the switch is
    // its part in legacy_small_flush.
    // legacy_small_flush (default 0, off): an instance flush of at most that many sprites, while the last draw was not an
    // instance flush kept by legacy_flush_lazy and the selected program is Hue (the pixel shader of HueInstanced), goes up as
    // quads (LegacySpriteInstance.Expand, the vertex the instanced shader builds) and so changes no program.
    // CUO_LEGACY_FLUSH_CHECK=1 (LegacyFlushCheck) compares the program and the uniforms the device was given with what each draw needs.
    public sealed partial class UltimaBatcher2D
    {
        /// <summary>legacy_flush_lazy: set by the client.</summary>
        public bool LazyTechniqueRestore { get; set; }

        /// <summary>legacy_small_flush: instance flushes of at most this many sprites take the quad path (0: off). Set by the client.</summary>
        public int SmallFlushInstances { get; set; }

        // legacy_flush_lazy: the last flush drew instances (only ever set with the switch on)
        private bool _instancedApplied;

        // FrameStats: the instance flushes (and their sprites) that legacy_small_flush sent to the quad path
        public static int FrameSmallFlushes, FrameSmallFlushSprites;

        // the device's counters at the start of the frame
        private static long _frameApplies;
        private static int _framePrograms, _frameVertexBuffers;

        /// <summary>FrameStats: applies of a program with its uniforms, program changes and vertex buffer bindings this frame.</summary>
        public static int FramePassApplies => (int)(GfxCounters.Applies - _frameApplies);
        public static int FrameTechniqueSets => GfxCounters.Programs - _framePrograms;
        public static int FrameStreamBinds => GfxCounters.VertexBuffers - _frameVertexBuffers;

        /// <summary>Applies since start (DevBench reports them per plan entry).</summary>
        public static long EffectApplies => GfxCounters.Applies;

        /// <summary>
        /// legacy_small_flush: the pending instances go up as quads when there are at most <paramref name="threshold"/> of them,
        /// no quads are queued, the selected technique is applied (no technique switch is saved otherwise) and is HueTechnique,
        /// and nothing patches, records or drops the quads (geo, a recording, suppression).
        /// </summary>
        internal static bool TakesSmallFlush(int threshold, int instances, int quads, bool instancedApplied, bool hueSelected, bool geo, bool recording, bool suppressed)
        {
            return threshold > 0 && instances > 0 && instances <= threshold && quads == 0 && !instancedApplied &&
                   hueSelected && !geo && !recording && !suppressed;
        }

        // the states of a quad, mesh or direct draw
        private void ApplyNormalStates()
        {
            _instancedApplied = false;
            ApplyStates(_program);
        }

        private void ApplyInstancedStates()
        {
            _instancedApplied = LazyTechniqueRestore;
            ApplyStates(GfxProgram.HueInstanced);
        }

        // legacy_small_flush: moves the pending instances into the (empty) quad queue as the quads they expand to
        private void InstancesToQuads()
        {
            int count = _numInstances;
#if CUO_DEVTOOLS
            LegacyFlushCheck.SmallFlush(this, count);
#endif

            for (int i = 0; i < count; i++)
            {
                LegacySpriteInstance.Expand(in _instanceInfo[i], ref _vertexInfo[i]);
                _textureInfo[i] = _instanceTextures[i];
            }

            Array.Clear(_instanceTextures, 0, count);
            _numInstances = 0;
            _numSprites = count;

            if (CollectFrameStats)
            {
                FrameSmallFlushes++;
                FrameSmallFlushSprites += count;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool SmallFlushOn()
        {
            return TakesSmallFlush(Math.Min(SmallFlushInstances, _vertexInfo.Length), _numInstances, _numSprites, _instancedApplied,
                _program == GfxProgram.Hue, _geoOn, _recordPass != null, _suppress);
        }
    }
}
