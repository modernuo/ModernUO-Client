// SPDX-License-Identifier: BSD-2-Clause
using System;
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
            ChoosePath(true, SupportsInstancing, _geoOn, _customEffect != null, _recordPass != null, _suppress, Capture != null) == PathKind.Instance;

        /// <summary>Draws a slice of a chunk's persistent instances, after all earlier transient sprites.</summary>
        public void DrawResidentInstances(DynamicVertexBuffer buffer, Texture2D texture, int first, int count, int offsetX, int offsetY)
        {
            EnsureStarted();
            if (count == 0) return;
            if (!CanDrawResidentInstances) throw new InvalidOperationException("Resident sprites require the ordinary instanced world path.");
            if (buffer == null || buffer.IsDisposed || buffer.GraphicsDevice != GraphicsDevice ||
                buffer.VertexDeclaration != LegacySpriteInstance.VertexDeclaration) throw new ArgumentException("Invalid resident instance buffer.", nameof(buffer));
            if (texture == null || texture.IsDisposed || texture.GraphicsDevice != GraphicsDevice) throw new ArgumentException("Invalid resident texture.", nameof(texture));
            if (first < 0 || count < 0 || first > buffer.VertexCount - count) throw new ArgumentOutOfRangeException(nameof(count));
            if (Math.Abs((long)offsetX) > 1 << 24 || Math.Abs((long)offsetY) > 1 << 24) throw new ArgumentOutOfRangeException(nameof(offsetX));

            try
            {
                Flush();
                ApplyDeviceStates();
                _worldOffsetActive = true;
                _appliedWorldIdentity = false;
                _basicUOEffect.WorldMatrix.SetValue(Matrix.CreateTranslation(-offsetX, -offsetY, 0));
                _basicUOEffect.ApplyInstanced();
                EffectApplies++;
                UsePage(texture);
                GraphicsDevice.Textures[0] = texture;
                GraphicsDevice.Indices = _indexBuffer;
                _instanceBindings[0] = new VertexBufferBinding(_cornerBuffer, 0, 0);
                _instanceBindings[1] = new VertexBufferBinding(buffer, first, 1);
                GraphicsDevice.SetVertexBuffers(_instanceBindings);
#if CUO_DEVTOOLS
                LandBatchCheck.Bound(this, texture, "instance");
#endif
                GraphicsDevice.DrawInstancedPrimitives(PrimitiveType.TriangleList, 0, 0, 4, 0, 2, count);
                if (CollectFrameStats) FrameDrawCalls++;
            }
            finally
            {
                _worldOffsetActive = false;
                _appliedWorldIdentity = true;
                _effectDirty = true;
                _instanceBindings[1] = default;
                try
                {
                    _basicUOEffect.WorldMatrix.SetValue(Matrix.Identity);
                    _basicUOEffect.RestoreTechnique();
                    ApplyEffect();
                }
                finally
                {
                    GraphicsDevice.SetVertexBuffer(_vertexBuffer);
                    GraphicsDevice.Indices = _indexBuffer;
                }
            }
        }
    }
}
