// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer
{
    // Only selected land/checker recordings and mesh submissions reach these instrumented variants.
    public sealed unsafe partial class UltimaBatcher2D
    {
        private void DrawRangeLand(PositionNormalTextureColor4[] vertices, Texture2D[] textures, int start, int count)
        {
            long t0 = CollectFrameStats ? Stopwatch.GetTimestamp() : 0;

            ApplyStates();
#if CUO_DEVTOOLS
            LandBatchCheck.BeginRange(textures, start, count);
#endif

            int arrayOffset = start;
            int remaining = count;

            while (remaining > 0)
            {
                ++FlushesDone;

                if (CollectFrameStats)
                {
                    FrameFlushes++;
                }

                int batchSize = Math.Min(remaining, MAX_SPRITES);

#if CUO_DEVTOOLS
                LandQueueCheck.Upload(this, vertices, textures, arrayOffset, batchSize);
#endif
                int baseOff = UpdateVertexBuffer(vertices, arrayOffset, batchSize);
#if CUO_DEVTOOLS
                LandBatchCheck.UploadRange(arrayOffset, baseOff, batchSize);
#endif
                int offset = 0;

                Texture2D curTexture = textures[arrayOffset];

                for (int i = 1; i < batchSize; ++i)
                {
                    Texture2D tex = textures[arrayOffset + i];

                    if (tex != curTexture)
                    {
                        ++TextureSwitches;
                        InternalDrawLand(curTexture, baseOff + offset, i - offset);
                        curTexture = tex;
                        offset = i;
                    }
                }

                InternalDrawLand(curTexture, baseOff + offset, batchSize - offset);

                remaining -= batchSize;
                arrayOffset += batchSize;
            }

#if CUO_DEVTOOLS
            LandBatchCheck.EndRange();
#endif
            if (CollectFrameStats)
            {
                FrameGpuTicks += Stopwatch.GetTimestamp() - t0;
            }
        }

        private void InternalDrawLand(Texture texture, int baseSprite, int batchSize)
        {
            if (CollectFrameStats)
            {
                FrameDrawCalls++;
            }

            UsePage(texture);
            GraphicsDevice.Textures[0] = texture;
#if CUO_DEVTOOLS
            LandBatchCheck.Bound(this, texture, "quad");
            LandQueueCheck.Bound(this);
#endif

            if (_customEffect != null)
            {
                foreach (EffectPass pass in _customEffect.CurrentTechnique.Passes)
                {
                    pass.Apply();
                    DrawLandQuad
                    (
                        texture,
                        PrimitiveType.TriangleList,
                        baseSprite << 2,
                        0,
                        batchSize << 2,
                        0,
                        batchSize << 1
                    );
                }

                _effectDirty = true;
            }
            else
            {
                DrawLandQuad
                (
                    texture,
                    PrimitiveType.TriangleList,
                    baseSprite << 2,
                    0,
                    batchSize << 2,
                    0,
                    batchSize << 1
                );
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private void DrawLandQuad(Texture texture, PrimitiveType primitiveType, int baseVertex, int minVertexIndex,
            int numVertices, int startIndex, int primitiveCount)
        {
#if CUO_DEVTOOLS
            LandBatchCheck.Draw(texture, primitiveType, baseVertex, minVertexIndex, numVertices, startIndex, primitiveCount);
#endif
            GraphicsDevice.DrawIndexedPrimitives(primitiveType, baseVertex, minVertexIndex, numVertices, startIndex, primitiveCount);
        }

        public void DrawDirectIndexedLand(Texture2D texture, int startIndex, int primitiveCount, int numVertices)
        {
            AbortRecordingIfActive();
            if (_deferWorld) return;

            long t0 = CollectFrameStats ? Stopwatch.GetTimestamp() : 0;

            UsePage(texture);
            GraphicsDevice.Textures[0] = texture;
            ApplyEffect();
#if CUO_DEVTOOLS
            LandBatchCheck.Mesh(texture, startIndex, primitiveCount, numVertices);
            LandBatchCheck.Bound(this, texture, "mesh");
            LandQueueCheck.MeshBound(this);
#endif

            if (_customEffect != null)
            {
                foreach (EffectPass pass in _customEffect.CurrentTechnique.Passes)
                {
                    pass.Apply();
                    GraphicsDevice.DrawIndexedPrimitives(
                        PrimitiveType.TriangleList,
                        0,
                        0,
                        numVertices,
                        startIndex,
                        primitiveCount
                    );
                }

                _effectDirty = true;
            }
            else
            {
                GraphicsDevice.DrawIndexedPrimitives(
                    PrimitiveType.TriangleList,
                    0,
                    0,
                    numVertices,
                    startIndex,
                    primitiveCount
                );
            }

            if (CollectFrameStats)
            {
                FrameDrawCalls++;
                FrameGpuTicks += Stopwatch.GetTimestamp() - t0;
            }
        }

        private void ReplayLand(List<RecordedSegment> segments, PositionNormalTextureColor4[] vertices, Texture2D[] textures, int fromSegment)
        {
            if (fromSegment >= segments.Count)
            {
                return;
            }

            BlendState blend = _blendState;
            DepthStencilState stencil = _stencil;
            SamplerState sampler = _sampler;
            Matrix transform = _transformMatrix;
            bool scissorEnabled = _rasterizerState.ScissorTestEnable;
            Rectangle scissor = GraphicsDevice.ScissorRectangle;
            Viewport viewport = GraphicsDevice.Viewport;
            float brightlight = _brightlight, radius = _circleRadius;

            try
            {
                for (int i = fromSegment; i < segments.Count; i++)
                {
                    RecordedSegment seg = segments[i];

                    _blendState = seg.Blend;
                    _stencil = seg.Stencil;
                    _sampler = seg.Sampler;
                    _transformMatrix = seg.Transform;
                    _rasterizerState.ScissorTestEnable = seg.ScissorEnabled;

                    if (!RecordedSegment.SameViewport(GraphicsDevice.Viewport, seg.Viewport))
                    {
                        GraphicsDevice.Viewport = seg.Viewport;
                    }

                    if (GraphicsDevice.ScissorRectangle != seg.Scissor)
                    {
                        GraphicsDevice.ScissorRectangle = seg.Scissor;
                    }

                    if (!float.IsNaN(seg.Brightlight))
                    {
                        SetBrightlight(seg.Brightlight);
                    }

                    if (!float.IsNaN(seg.CircleRadius))
                    {
                        SetCircleOfTransparencyRadius(seg.CircleRadius);
                    }

                    if (seg.AfterBegin)
                    {
                        _effectDirty = true;
                    }

                    DrawRangeLand(vertices, textures, seg.Start, seg.Count);
                }
            }
            finally
            {
                _blendState = blend;
                _stencil = stencil;
                _sampler = sampler;
                _transformMatrix = transform;
                _rasterizerState.ScissorTestEnable = scissorEnabled;

                if (!RecordedSegment.SameViewport(GraphicsDevice.Viewport, viewport))
                {
                    GraphicsDevice.Viewport = viewport;
                }

                if (GraphicsDevice.ScissorRectangle != scissor)
                {
                    GraphicsDevice.ScissorRectangle = scissor;
                }

                if (!float.IsNaN(brightlight))
                {
                    SetBrightlight(brightlight);
                }

                if (!float.IsNaN(radius))
                {
                    SetCircleOfTransparencyRadius(radius);
                }
                _effectDirty = true;
            }
        }

        private void SubmitLandBatchRecording(RecordedPass pass)
        {
            try
            {
                ReplayLand(_recSegments, _vertexInfo, _textureInfo, 0);
            }
            catch
            {
                DropLandBatch(pass);
                throw;
            }

            (pass.Vertices, _vertexInfo) = (_vertexInfo, pass.Vertices);
            (pass.Textures, _textureInfo) = (_textureInfo, pass.Textures);
            pass.Segments.Clear();
            pass.Segments.AddRange(_recSegments);
            pass.SpriteCount = _numSprites;
            pass.Valid = true;

            _recSegments.Clear();
            _numSprites = 0;
        }
#if CUO_DEVTOOLS
        private void FlushInstancesChecked()
        {
            if (_numInstances == 0)
            {
                return;
            }

            long t0 = CollectFrameStats ? Stopwatch.GetTimestamp() : 0;

            ApplyDeviceStates();
            GraphicsDevice.Indices = _indexBuffer;
            _basicUOEffect.ApplyInstanced();
            EffectApplies++;

            _instanceBindings[0] = new VertexBufferBinding(_cornerBuffer, 0, 0);

            int arrayOffset = 0;
            int remaining = _numInstances;

            while (remaining > 0)
            {
                ++FlushesDone;

                if (CollectFrameStats)
                {
                    FrameFlushes++;
                }

                int batchSize = Math.Min(remaining, MAX_SPRITES);
                LandQueueCheck.InstanceUpload(this, arrayOffset, batchSize);
                int baseOff = UpdateInstanceBuffer(arrayOffset, batchSize);
                ReadOnlySpan<Texture2D> textures = _instanceTextures.AsSpan(arrayOffset, batchSize);

                for (int start = 0; start < batchSize;)
                {
                    int end = RunEnd(textures, start);

                    if (start > 0)
                    {
                        ++TextureSwitches;
                    }

                    DrawInstancesChecked(textures[start], baseOff + start, end - start);
                    start = end;
                }

                remaining -= batchSize;
                arrayOffset += batchSize;
            }

            Array.Clear(_instanceTextures, 0, _numInstances);
            _numInstances = 0;

            _basicUOEffect.RestoreTechnique();
            _effectDirty = true;
            ApplyEffect();
            GraphicsDevice.SetVertexBuffer(_vertexBuffer);

            if (CollectFrameStats)
            {
                FrameGpuTicks += Stopwatch.GetTimestamp() - t0;
            }
        }

        private void DrawInstancesChecked(Texture2D texture, int firstInstance, int count)
        {
            if (CollectFrameStats)
            {
                FrameDrawCalls++;
            }

            UsePage(texture);
            GraphicsDevice.Textures[0] = texture;

            _instanceBindings[1] = new VertexBufferBinding(_instanceBuffer, firstInstance, 1);
            GraphicsDevice.SetVertexBuffers(_instanceBindings);
            LandBatchCheck.Bound(this, texture, "instance");
            LandQueueCheck.Bound(this);
            GraphicsDevice.DrawInstancedPrimitives(PrimitiveType.TriangleList, 0, 0, 4, 0, 2, count);
        }

        public void DrawResidentInstancesChecked(DynamicVertexBuffer buffer, Texture2D texture, int first, int count, int offsetX, int offsetY)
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
                LandQueueCheck.Flush(this);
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
                LandBatchCheck.Bound(this, texture, "instance");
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
#endif
    }
}
