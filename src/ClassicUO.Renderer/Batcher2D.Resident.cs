// SPDX-License-Identifier: BSD-2-Clause
using System;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer
{
    public sealed unsafe partial class UltimaBatcher2D
    {
        /// <summary>The caller must retain the ordinary item path whenever this is false.</summary>
        public bool CanDrawResidentInstances => InstancePathOn && !_worldOffsetActive;

        // Preparation happens before the world lists request instancing; apply the same guards to that request.
        public bool CanPrepareResidentInstances => !_worldOffsetActive &&
            ChoosePath(true, SupportsInstancing, _geoOn, _recordPass != null, _suppress, Capture != null) == PathKind.Instance;

        /// <summary>Draws a slice of a chunk's persistent instances, after all earlier transient sprites.</summary>
        public void DrawResidentInstances(DynamicVertexBuffer buffer, GfxTexture texture, int first, int count, int offsetX, int offsetY)
        {
            EnsureStarted();
            if (count == 0) return;
            if (!CanDrawResidentInstances) throw new InvalidOperationException("Resident sprites require the ordinary instanced world path.");
            if (buffer == null || buffer.IsDisposed || buffer.GraphicsDevice != GraphicsDevice ||
                buffer.VertexDeclaration != LegacySpriteInstance.VertexDeclaration) throw new ArgumentException("Invalid resident instance buffer.", nameof(buffer));
            if (texture == null || texture.IsDisposed || FnaBridge.Native(texture).GraphicsDevice != GraphicsDevice) throw new ArgumentException("Invalid resident texture.", nameof(texture));
            if (first < 0 || count < 0 || first > buffer.VertexCount - count) throw new ArgumentOutOfRangeException(nameof(count));
            if (Math.Abs((long)offsetX) > 1 << 24 || Math.Abs((long)offsetY) > 1 << 24) throw new ArgumentOutOfRangeException(nameof(offsetX));

            try
            {
                Flush();
                ApplyDeviceStates();
                _worldOffsetActive = true;
                _appliedWorldIdentity = false;
                DevWorld(Matrix.CreateTranslation(-offsetX, -offsetY, 0));
                _effectDirty = true;
                BeginInstancedPass();
                UsePage(texture);
                DevTexture(texture);
                DevIndices(_indexBuffer);
                _instanceBindings[0] = new VertexBufferBinding(_cornerBuffer, 0, 0);
                _instanceBindings[1] = new VertexBufferBinding(buffer, first, 1);
                DevStreams(_instanceBindings);
                if (CollectFrameStats) FrameStreamBinds++;
#if CUO_DEVTOOLS
                LegacyFlushCheck.BeforeDraw(this, LegacyFlushCheck.Instance, buffer);
#endif
                DevDrawInstanced(count);
                if (CollectFrameStats) FrameDrawCalls++;
            }
            finally
            {
                EndResidentPass();
            }
        }

        // After a resident draw: the identity world matrix (which asks for a new apply), then, with legacy_flush_lazy off or
        // when the instanced apply did not complete, the selected technique and its pass at once; with it on the instanced
        // pass stays applied (InstancedEnd). The quad stream and index buffer are bound again in both switch states, so no
        // chunk's instance buffer stays bound.
        private void EndResidentPass()
        {
            _worldOffsetActive = false;
            _appliedWorldIdentity = true;
            _effectDirty = true;
            _instanceBindings[1] = default;
            try
            {
                DevWorld(Matrix.Identity);

                if (InstancedEnd(LazyTechniqueRestore, ref _instancedApplied, ref _effectDirty))
                {
                    DevRestoreTechnique();
                    if (CollectFrameStats) FrameTechniqueSets++;
                    ApplyEffect();
                }
            }
            finally
            {
                BindQuadStream();
                DevIndices(_indexBuffer);
            }
        }
    }
}
