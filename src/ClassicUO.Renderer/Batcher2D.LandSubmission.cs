// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Diagnostics;
using ClassicUO.Graphics;
using Microsoft.Xna.Framework;

namespace ClassicUO.Renderer
{
    // Only selected land/checker recordings and mesh submissions reach these instrumented variants.
    public sealed unsafe partial class UltimaBatcher2D
    {
        private void DrawRangeLand(PositionNormalTextureColor4[] vertices, GfxTexture[] textures, int start, int count)
        {
            long t0 = CollectFrameStats ? Stopwatch.GetTimestamp() : 0;

            ApplyNormalStates();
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

                GfxTexture curTexture = textures[arrayOffset];

                for (int i = 1; i < batchSize; ++i)
                {
                    GfxTexture tex = textures[arrayOffset + i];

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

        private void InternalDrawLand(GfxTexture texture, int baseSprite, int batchSize)
        {
            if (CollectFrameStats)
            {
                FrameDrawCalls++;
            }

            BindTexture(texture);
#if CUO_DEVTOOLS
            LandBatchCheck.Bound(this, texture, "quad");
            LandQueueCheck.Bound(this);
#endif

            DrawLandQuad(texture, baseSprite * 6, batchSize * 6);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private void DrawLandQuad(GfxTexture texture, int firstIndex, int indexCount)
        {
#if CUO_DEVTOOLS
            LandBatchCheck.Draw(texture, firstIndex, indexCount);
            LegacyFlushCheck.BeforeDraw(this, false);
#endif
            Gfx.DrawIndexed(_vertexBuffer, _indexBuffer, firstIndex, indexCount);
        }

        public void DrawDirectIndexedLand(GfxBuffer vertices, GfxBuffer indices, GfxTexture texture, int firstIndex, int indexCount)
        {
            AbortRecordingIfActive();
            if (_deferWorld) return;

            long t0 = CollectFrameStats ? Stopwatch.GetTimestamp() : 0;

            PrepareDirect(texture);
#if CUO_DEVTOOLS
            LandBatchCheck.Mesh(texture, firstIndex, indexCount, vertices);
            LandBatchCheck.Bound(this, texture, "mesh");
            LandQueueCheck.MeshBound(this);
            LegacyFlushCheck.BeforeDraw(this, false);
#endif

            Gfx.DrawIndexed(vertices, indices, firstIndex, indexCount);

            if (CollectFrameStats)
            {
                FrameDrawCalls++;
                FrameGpuTicks += Stopwatch.GetTimestamp() - t0;
            }
        }

        private void ReplayLand(List<RecordedSegment> segments, PositionNormalTextureColor4[] vertices, GfxTexture[] textures, int fromSegment)
        {
            if (fromSegment >= segments.Count)
            {
                return;
            }

            ReplayStates before = SaveStates();
            _clipDirty = true; // the pass this is drawn into has dropped it

            try
            {
                for (int i = fromSegment; i < segments.Count; i++)
                {
                    RecordedSegment seg = segments[i];
                    SetStates(seg);
                    DrawRangeLand(vertices, textures, seg.Start, seg.Count);
                }
            }
            finally
            {
                RestoreStates(before);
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

            ApplyInstancedStates();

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
                ReadOnlySpan<GfxTexture> textures = _instanceTextures.AsSpan(arrayOffset, batchSize);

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

            if (CollectFrameStats)
            {
                FrameGpuTicks += Stopwatch.GetTimestamp() - t0;
            }
        }

        private void DrawInstancesChecked(GfxTexture texture, int firstInstance, int count)
        {
            if (CollectFrameStats)
            {
                FrameDrawCalls++;
            }

            BindTexture(texture);
            LandBatchCheck.Bound(this, texture, "instance");
            LandQueueCheck.Bound(this);
            LegacyFlushCheck.BeforeDraw(this, true);
            Gfx.DrawInstanced(_instanceBuffer, firstInstance, count);
        }

        public void DrawResidentInstancesChecked(GfxBuffer buffer, GfxTexture texture, int first, int count, int offsetX, int offsetY)
        {
            EnsureStarted();
            if (count == 0) return;
            CheckResident(buffer, texture, first, count, offsetX, offsetY);

            try
            {
                LandQueueCheck.Flush(this);
                BeginResident(offsetX, offsetY);
                BindTexture(texture);
                LandBatchCheck.Bound(this, texture, "instance");
                LegacyFlushCheck.BeforeDraw(this, true);
                Gfx.DrawInstanced(buffer, first, count);
                if (CollectFrameStats) FrameDrawCalls++;
            }
            finally
            {
                EndResident();
            }
        }
#endif
    }
}
