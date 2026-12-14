// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer
{
    // legacy_flush_lazy (default off): an instance flush leaves HueInstancedTechnique applied, and the next ApplyEffect that
    // needs the selected technique (a quad, mesh or direct draw) puts it back; an instance flush that follows another keeps
    // the technique and, with no parameter change since, skips its pass apply. The quad vertex buffer is bound again by the
    // draws that use it (ApplyStates) instead of after every instance flush. Off: every instance flush applies the instanced
    // pass, then restores the technique, applies the pass again and binds the quad stream, as before.
    // legacy_small_flush (default 0, off): an instance flush of at most that many sprites, drawn while the selected technique
    // is applied and is HueTechnique (the instanced pass's pixel shader), goes up as quads (LegacySpriteInstance.Expand, the
    // vertex the instanced shader builds) and so switches no technique.
    // CUO_LEGACY_FLUSH_CHECK=1 (LegacyFlushCheck) compares the applied technique and committed parameters with what each draw needs.
    public sealed partial class UltimaBatcher2D
    {
        /// <summary>legacy_flush_lazy: set by the client.</summary>
        public bool LazyTechniqueRestore { get; set; }

        /// <summary>legacy_small_flush: instance flushes of at most this many sprites take the quad path (0: off). Set by the client.</summary>
        public int SmallFlushInstances { get; set; }

        // legacy_flush_lazy: the basic effect's last applied pass is the instanced one (only ever set with the switch on)
        private bool _instancedApplied;

        // FrameStats (CollectFrameStats): basic effect pass applies, technique sets around instance draws, vertex stream binds by
        // the batcher, and the instance flushes (and their sprites) that legacy_small_flush sent to the quad path
        public static int FramePassApplies, FrameTechniqueSets, FrameStreamBinds, FrameSmallFlushes, FrameSmallFlushSprites;

        /// <summary>Whether an instance flush must apply the instanced pass: always with the switch off; on, unless it is
        /// still applied with the current parameters.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool NeedsInstancedApply(bool lazy, bool instancedApplied, bool effectDirty)
        {
            return !lazy || !instancedApplied || effectDirty;
        }

        /// <summary>Whether a draw with the selected technique must apply its pass, and whether it must set the technique back first.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool NeedsNormalApply(bool effectDirty, bool instancedApplied)
        {
            return effectDirty || instancedApplied;
        }

        /// <summary>Before an instance draw: whether to apply the instanced pass; with the switch on, it is then the applied one.</summary>
        internal static bool InstancedBegin(bool lazy, ref bool instancedApplied, ref bool effectDirty)
        {
            if (!NeedsInstancedApply(lazy, instancedApplied, effectDirty))
            {
                return false;
            }

            if (lazy)
            {
                instancedApplied = true;
                effectDirty = false;
            }

            return true;
        }

        /// <summary>After an instance draw: whether to set the selected technique back now (the caller then applies its pass,
        /// which <paramref name="effectDirty"/> asks for). With the switch on and the instanced pass applied, it stays.</summary>
        internal static bool InstancedEnd(bool lazy, ref bool instancedApplied, ref bool effectDirty)
        {
            if (lazy && instancedApplied)
            {
                return false;
            }

            instancedApplied = false;
            effectDirty = true;

            return true;
        }

        /// <summary>Before a draw with the selected technique: whether to apply its pass, and in <paramref name="restore"/>
        /// whether to set the technique back first (the deferred restore of legacy_flush_lazy).</summary>
        internal static bool NormalBegin(ref bool instancedApplied, ref bool effectDirty, out bool restore)
        {
            restore = instancedApplied;

            if (!NeedsNormalApply(effectDirty, instancedApplied))
            {
                return false;
            }

            instancedApplied = false;
            effectDirty = false;

            return true;
        }

        /// <summary>
        /// legacy_small_flush: the pending instances go up as quads when there are at most <paramref name="threshold"/> of them,
        /// no quads are queued, the selected technique is applied (no technique switch is saved otherwise) and is HueTechnique,
        /// and nothing patches, records, drops or redraws the quads (geo, a custom effect, a recording, suppression).
        /// </summary>
        internal static bool TakesSmallFlush(int threshold, int instances, int quads, bool instancedApplied, bool hueSelected, bool geo, bool customEffect, bool recording, bool suppressed)
        {
            return threshold > 0 && instances > 0 && instances <= threshold && quads == 0 && !instancedApplied &&
                   hueSelected && !geo && !customEffect && !recording && !suppressed;
        }

        // Before an instance draw: binds HueInstancedTechnique with the current parameters unless legacy_flush_lazy finds it applied.
        private void BeginInstancedPass()
        {
            if (!InstancedBegin(LazyTechniqueRestore, ref _instancedApplied, ref _effectDirty))
            {
                return;
            }

            _basicUOEffect.ApplyInstanced();
            EffectApplies++;

            if (CollectFrameStats)
            {
                FramePassApplies++;
                FrameTechniqueSets++;
            }
#if CUO_DEVTOOLS
            LegacyFlushCheck.Applied(this);
#endif
        }

        // After an instance flush. Off: the selected technique, its pass and the quad stream are bound again at once. On: they stay
        // as they are until a draw needs them (ApplyEffect, ApplyStates).
        private void EndInstancedPass()
        {
            if (!InstancedEnd(LazyTechniqueRestore, ref _instancedApplied, ref _effectDirty))
            {
                return;
            }

            _basicUOEffect.RestoreTechnique();

            if (CollectFrameStats)
            {
                FrameTechniqueSets++;
            }

            ApplyEffect();
            BindQuadStream();
        }

        // ApplyEffect's slow part: legacy_flush_lazy's deferred technique restore, then the pass
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ApplyNormalPass()
        {
            NormalBegin(ref _instancedApplied, ref _effectDirty, out bool restore);

            if (restore)
            {
                _basicUOEffect.RestoreTechnique();

                if (CollectFrameStats)
                {
                    FrameTechniqueSets++;
                }
            }

            _basicUOEffect.Pass.Apply();
            EffectApplies++;

            if (CollectFrameStats)
            {
                FramePassApplies++;
            }
#if CUO_DEVTOOLS
            LegacyFlushCheck.Applied(this);
#endif
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void BindQuadStream()
        {
            GraphicsDevice.SetVertexBuffer(_vertexBuffer);

            if (CollectFrameStats)
            {
                FrameStreamBinds++;
            }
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
                _basicUOEffect.HueSelected, _geoOn, _customEffect != null, _recordPass != null, _suppress);
        }
    }
}
