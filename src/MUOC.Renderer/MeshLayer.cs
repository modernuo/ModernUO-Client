// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using System.Runtime.InteropServices;
using BitOperations = System.Numerics.BitOperations;
using System.Runtime.CompilerServices;
using MUOC.Graphics;
using Microsoft.Xna.Framework;
using static MUOC.Renderer.UltimaBatcher2D;

namespace MUOC.Renderer
{
    public struct TextureRun
    {
        public GfxTexture Texture;
        public int Start;
        public int Count;

        /// <summary>Which of the layer's vertex buffers it draws from (<see cref="MeshLayer.VerticesOf"/>): its indices count
        /// from the start of that buffer, which begins with sprite Part * <see cref="MeshLayer.SpritesPerBuffer"/>.</summary>
        public int Part;
    }

    /// <summary>
    /// A GPU-buffered layer of sprites (vertices + textures + visibility) with
    /// per-frame index buffer filtering. Sprites must be added in texture-sorted
    /// order (via bucket-insert in the caller) so that draw call batching is optimal.
    /// </summary>
    public sealed class MeshLayer
    {
        private const int INITIAL_CAPACITY = 64;

        /// <summary>
        /// What 16-bit indices can draw from one buffer without the index 65535, which always ends a strip in WebGL2. The sprites
        /// above it go into further buffers.
        /// </summary>
        public const int SpritesPerBuffer = 65535 / 4;

        // Sprite data (parallel arrays, must be in texture-sorted order)
        public PositionNormalTextureColor4[] Vertices = new PositionNormalTextureColor4[INITIAL_CAPACITY];
        public GfxTexture[] Textures = new GfxTexture[INITIAL_CAPACITY];
        public int Count;

        // GPU vertex buffer
        public GfxBuffer VertexBuffer;

        // those for the sprites from SpritesPerBuffer on, null in all but absurdly full chunks. They are not pooled.
        private GfxBuffer[] _moreVertices;

        // Per-frame visibility filtering
        private short[] _visibleIndexData = new short[INITIAL_CAPACITY * 6];
        public int VisibleSpriteCount;
        public TextureRun[] VisibleRuns = new TextureRun[16];
        public int VisibleRunCount;
        private bool _visibilityDirty = true;

        // where VisibleIndices are in a batcher's MeshIndexBuffer; default: nowhere, since they were built anew
        private MeshIndexRange _indexRange;
        private bool _alphaDirty;

        // mesh_vis_bits: this frame's visibility as one bit per sprite (ResetVisibility clears (Count + 63) / 64 words;
        // BuildVisibleIndices compares words and walks set bits)
        private ulong[] _visBits = new ulong[INITIAL_CAPACITY / 64];
        private ulong[] _prevVisBits = new ulong[INITIAL_CAPACITY / 64];

        // Sprite alpha tracking. ResetAlpha defers its reset to CommitAlpha, which runs after the frame's SetVisible calls:
        // a sprite written again with the alpha it already holds is not a change, so a standing frame (Full CoT writes the
        // circle flag on every eligible sprite) re-uploads nothing. _alphaDirtyIndices: sprites whose alpha may differ from
        // 1 as of the last commit; _alphaWrittenIndices: this frame's first writes (one each, _alphaWrittenBits). Both lists
        // hold no duplicates.
        private int[] _alphaDirtyIndices = new int[16];
        private int _alphaDirtyCount;
        private int[] _alphaWrittenIndices = new int[16];
        private int _alphaWrittenCount;
        private ulong[] _alphaWrittenBits = new ulong[INITIAL_CAPACITY / 64];
        private bool _alphaResetPending;

        // mesh_hue_on_change: per sprite, the key (caller's hue epoch and object hue) its vertex hue was last set from; 0 =
        // unknown (built, or set without a key, like the highlight). The caller skips SetHue while the key matches.
        private long[] _hueKeys = new long[INITIAL_CAPACITY];

        /// <summary>Managed bytes held by this layer's arrays ([gcs] pools line).</summary>
        public long HeldBytes =>
            (long)Vertices.Length * PositionNormalTextureColor4.SIZE_IN_BYTES + (long)Textures.Length * IntPtr.Size
            + _visibleIndexData.Length * sizeof(short) + _hueKeys.Length * sizeof(long)
            + (_visBits.Length + _prevVisBits.Length + _alphaWrittenBits.Length) * sizeof(ulong)
            + (_alphaDirtyIndices.Length + _alphaWrittenIndices.Length) * sizeof(int)
            + VisibleRuns.Length * Unsafe.SizeOf<TextureRun>();

        /// <summary>Bytes of this layer's GPU vertex buffer ([gcs] pools line).</summary>
        public long GpuBytes
        {
            get
            {
                long bytes = VertexBuffer == null || VertexBuffer.IsDisposed ? 0 : VertexBuffer.SizeInBytes;

                if (_moreVertices != null)
                {
                    foreach (GfxBuffer buffer in _moreVertices)
                    {
                        bytes += buffer.SizeInBytes;
                    }
                }

                return bytes;
            }
        }

        /// <summary>The vertex buffer a run draws from.</summary>
        public GfxBuffer VerticesOf(in TextureRun run) => run.Part == 0 ? VertexBuffer : _moreVertices[run.Part - 1];

        private void DisposeMoreVertices()
        {
            if (_moreVertices == null)
                return;

            foreach (GfxBuffer buffer in _moreVertices)
                buffer.Dispose();

            _moreVertices = null;
        }

        /// <summary>
        /// Ensures internal arrays can hold at least <paramref name="minCapacity"/> sprites.
        /// </summary>
        public void EnsureCapacity(int minCapacity)
        {
            if (minCapacity <= Vertices.Length)
                return;

            int newSize = Vertices.Length;
            while (newSize < minCapacity)
                newSize *= 2;

            Array.Resize(ref Vertices, newSize);
            Array.Resize(ref Textures, newSize);
            Array.Resize(ref _hueKeys, newSize);
            Array.Resize(ref _visBits, (newSize + 63) >> 6);
            Array.Resize(ref _alphaWrittenBits, (newSize + 63) >> 6);
        }

        /// <summary>
        /// <see cref="EnsureCapacity(int)"/> for a layer just <see cref="Reset"/> (its sprites are discarded, not copied): the
        /// arrays and the vertex buffer are exchanged for a <paramref name="pool"/> set of the same size EnsureCapacity would
        /// grow to, and the old set goes to the pool. Without a pool it grows in place.
        /// </summary>
        public void EnsureCapacity(int minCapacity, MeshLayerPool pool)
        {
            if (minCapacity <= Vertices.Length)
                return;

            if (pool == null)
            {
                EnsureCapacity(minCapacity);

                return;
            }

            int newSize = Vertices.Length;
            while (newSize < minCapacity)
                newSize *= 2;

            Exchange(pool, newSize);
        }

        /// <summary>
        /// <see cref="SoftReset()"/>, then a layer above <paramref name="keepCapacity"/> sprites hands its arrays and vertex buffer
        /// to <paramref name="pool"/> for a set of <paramref name="keepCapacity"/> (meshlayer-growth: a pooled chunk no longer
        /// keeps the arrays of the busiest chunk it ever held).
        /// </summary>
        public void SoftReset(MeshLayerPool pool, int keepCapacity)
        {
            SoftReset();

            if (pool != null && Vertices.Length > keepCapacity)
            {
                Exchange(pool, keepCapacity);
            }
        }

        // swaps this layer's set (arrays and vertex buffer) with a pooled set of exactly `size` sprites, or a new one
        private void Exchange(MeshLayerPool pool, int size)
        {
            DisposeMoreVertices();
            MeshLayerPool.Set set = pool.Take(size) ?? MeshLayerPool.Set.Create(size);

            (Vertices, set.Vertices) = (set.Vertices, Vertices);
            (Textures, set.Textures) = (set.Textures, Textures);
            (_hueKeys, set.HueKeys) = (set.HueKeys, _hueKeys);
            (_visBits, set.VisBits) = (set.VisBits, _visBits);
            (_prevVisBits, set.PrevVisBits) = (set.PrevVisBits, _prevVisBits);
            (_visibleIndexData, set.IndexData) = (set.IndexData, _visibleIndexData);
            (VertexBuffer, set.VertexBuffer) = (set.VertexBuffer, VertexBuffer);

            if (_alphaWrittenBits.Length < _visBits.Length)
                _alphaWrittenBits = new ulong[_visBits.Length];

            // the new arrays hold no sprites this layer knows of: the next BuildVisibleIndices rebuilds
            _visibilityDirty = true;
            _indexRange = default;
            _alphaDirty = false;
            ClearAlphaTracking();

            pool.Return(set);
        }

        /// <summary>
        /// Resets all visibility bits. Called each frame before AddTileToRenderList marks visible sprites.
        /// </summary>
        public void ResetVisibility()
        {
            int words = (Count + 63) >> 6;
            ulong[] bits = _visBits;

            for (int w = 0; w < words; w++)
            {
                bits[w] = 0;
            }
        }

        /// <summary>Sprite <paramref name="index"/>'s quad bounds in the layer's (world-offset) coordinates.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void QuadBounds(int index, out float minX, out float minY, out float maxX, out float maxY)
        {
            ref var v = ref Vertices[index];
            minX = Math.Min(Math.Min(v.Position0.X, v.Position1.X), Math.Min(v.Position2.X, v.Position3.X));
            maxX = Math.Max(Math.Max(v.Position0.X, v.Position1.X), Math.Max(v.Position2.X, v.Position3.X));
            minY = Math.Min(Math.Min(v.Position0.Y, v.Position1.Y), Math.Min(v.Position2.Y, v.Position3.Y));
            maxY = Math.Max(Math.Max(v.Position0.Y, v.Position1.Y), Math.Max(v.Position2.Y, v.Position3.Y));
        }

        /// <summary>
        /// Marks a sprite as visible this frame and updates its vertex alpha.
        /// AlphaHue=0 means "not yet processed" → treat as fully opaque.
        /// AlphaHue=255 means fully opaque. Any other value is a fade in progress.
        /// </summary>
        public void SetVisible(int index, byte alphaHue, bool circletrans = false)
        {
            _visBits[index >> 6] |= 1UL << index;

            float alpha;
            if (circletrans)
            {
                // Alpha > 1.0 signals the shader to apply circle of transparency
                alpha = (alphaHue == 0 ? 1f : alphaHue / 255f) + 1f;
            }
            else if (alphaHue != 0 && alphaHue != 0xFF)
            {
                alpha = alphaHue / 255f;
            }
            else
            {
                return;
            }

            ref var v = ref Vertices[index];

            if (v.Hue0.Z != alpha || v.Hue1.Z != alpha || v.Hue2.Z != alpha || v.Hue3.Z != alpha)
            {
                v.Hue0.Z = alpha;
                v.Hue1.Z = alpha;
                v.Hue2.Z = alpha;
                v.Hue3.Z = alpha;
                MarkVertexDirty();
            }

            ref ulong word = ref _alphaWrittenBits[index >> 6];
            ulong bit = 1UL << index;

            if ((word & bit) == 0)
            {
                word |= bit;
                Append(ref _alphaWrittenIndices, ref _alphaWrittenCount, index);
            }
        }

        private static void Append(ref int[] list, ref int count, int index)
        {
            if (count >= list.Length)
                Array.Resize(ref list, list.Length * 2);
            list[count++] = index;
        }

        /// <summary>Whether sprite <paramref name="index"/> was marked visible since the last <see cref="ResetVisibility"/>.</summary>
        public bool IsVisible(int index) => (_visBits[index >> 6] & (1UL << index)) != 0;

        /// <summary>
        /// Starts a frame's alphas: every sprite SetVisible modified goes back to fully opaque unless this frame's SetVisible
        /// writes it again. The reset is applied by <see cref="CommitAlpha"/> (or the next ResetAlpha or
        /// <see cref="FlushAlphaChanges"/>), so the vertices hold the same values at every upload as an immediate reset.
        /// </summary>
        public void ResetAlpha()
        {
            if (_alphaResetPending)
            {
                CommitAlpha();
            }
            else
            {
                // writes made without a pending reset (after a commit) join the tracked sprites; they are disjoint from them
                for (int i = 0; i < _alphaWrittenCount; i++)
                    Append(ref _alphaDirtyIndices, ref _alphaDirtyCount, _alphaWrittenIndices[i]);
                _alphaWrittenCount = 0;
            }

            Array.Clear(_alphaWrittenBits, 0, Math.Min(_alphaWrittenBits.Length, (Count + 63) >> 6));
            _alphaResetPending = _alphaDirtyCount != 0;
        }

        /// <summary>
        /// Applies the pending <see cref="ResetAlpha"/>: sprites tracked before it and not written since go to alpha 1. The
        /// vertex buffer is marked for upload only when a value changes. Call after the frame's SetVisible calls; earlier is
        /// also correct, but then rewritten sprites count as changes. Layers are no longer re-uploaded every frame, so every
        /// vertex write after the build must call MarkVertexDirty or the GPU copy stays stale.
        /// </summary>
        public void CommitAlpha()
        {
            if (!_alphaResetPending)
                return;

            _alphaResetPending = false;
            ulong[] bits = _alphaWrittenBits;

            for (int i = 0; i < _alphaDirtyCount; i++)
            {
                int index = _alphaDirtyIndices[i];

                if ((bits[index >> 6] & (1UL << index)) != 0)
                    continue;

                ref var v = ref Vertices[index];

                if (v.Hue0.Z != 1f || v.Hue1.Z != 1f || v.Hue2.Z != 1f || v.Hue3.Z != 1f)
                {
                    v.Hue0.Z = 1f;
                    v.Hue1.Z = 1f;
                    v.Hue2.Z = 1f;
                    v.Hue3.Z = 1f;
                    MarkVertexDirty();
                }
            }

            (_alphaDirtyIndices, _alphaWrittenIndices) = (_alphaWrittenIndices, _alphaDirtyIndices);
            _alphaDirtyCount = _alphaWrittenCount;
            _alphaWrittenCount = 0;
        }

        /// <summary>Bytes the next <see cref="FlushAlphaChanges"/> uploads, given a vertex buffer (0 when nothing changed).</summary>
        internal int PendingAlphaBytes => _alphaDirty && Count != 0 ? Count * PositionNormalTextureColor4.SIZE_IN_BYTES : 0;

        /// <summary>Tests without a device: what <see cref="FlushAlphaChanges"/> does, without the upload.</summary>
        internal int TakeAlphaUploadForTests()
        {
            CommitAlpha();
            int bytes = PendingAlphaBytes;
            _alphaDirty = false;
            return bytes;
        }

        private void ClearAlphaTracking()
        {
            _alphaDirtyCount = 0;
            _alphaWrittenCount = 0;
            _alphaResetPending = false;
            Array.Clear(_alphaWrittenBits);
        }

        /// <summary>
        /// Sets the hue (X=hue index, Y=shader type) on a meshed sprite, preserving alpha (Z).
        /// Used per-frame to apply out-of-range color or sync with runtime hue changes.
        /// </summary>
        public void SetHue(int index, float hueX, float hueY)
        {
            _hueKeys[index] = 0;
            WriteHue(index, hueX, hueY);
        }

        /// <summary>
        /// <see cref="SetHue(int, float, float)"/> that records the key the hue was computed from (<see cref="HueKey"/>).
        /// </summary>
        public void SetHue(int index, float hueX, float hueY, long key)
        {
            _hueKeys[index] = key;
            WriteHue(index, hueX, hueY);
        }

        /// <summary>The key of the sprite's last keyed <see cref="SetHue(int, float, float, long)"/>; 0 if none since.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public long HueKeyAt(int index) => _hueKeys[index];

        /// <summary>A key for <see cref="SetHue(int, float, float, long)"/>: never 0 for an epoch other than 0.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long HueKey(int epoch, ushort graphic, ushort hue) => ((long)(uint)epoch << 32) | ((long)graphic << 16) | hue;

        /// <summary>This frame's visible index data (6 per visible sprite).</summary>
        public ReadOnlySpan<short> VisibleIndices => _visibleIndexData.AsSpan(0, VisibleSpriteCount * 6);

        /// <summary>For the checkers: the sprite that the <paramref name="quad"/>th visible quad draws.</summary>
        /// <param name="run">Its place in <see cref="VisibleRuns"/>, carried from quad to quad: 0 for the first.</param>
        public int VisibleSprite(int quad, ref int run)
        {
            while (run < VisibleRunCount && quad >= VisibleRuns[run].Start + VisibleRuns[run].Count)
                run++;

            return (ushort)_visibleIndexData[quad * 6] / 4 + (run < VisibleRunCount ? VisibleRuns[run].Part * SpritesPerBuffer : 0);
        }

        /// <summary>The sprite's current vertex hue (X = hue index, Y = shader type).</summary>
        public void GetHue(int index, out float hueX, out float hueY)
        {
            ref var v = ref Vertices[index];
            hueX = v.Hue0.X;
            hueY = v.Hue0.Y;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void WriteHue(int index, float hueX, float hueY)
        {
            ref var v = ref Vertices[index];
            if (v.Hue0.X == hueX && v.Hue0.Y == hueY)
                return;

            float alpha = v.Hue0.Z;
            var h = new Vector3(hueX, hueY, alpha);
            v.Hue0 = v.Hue1 = v.Hue2 = v.Hue3 = h;

            MarkVertexDirty();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void MarkVertexDirty()
        {
            _alphaDirty = true;
        }

        /// <summary>
        /// Writes a quad at a specific index from a texture atlas source rectangle.
        /// Does not modify Count — caller is responsible for setting Count after all writes.
        /// </summary>
        public void WriteQuadAt(int index, GfxTexture texture, Rectangle sourceRect, int posX, int posY,
            Vector3 hue, float depth, float uvInset = 0f)
        {
            ref var vertex = ref Vertices[index];

            float sourceX = (sourceRect.X + uvInset) / (float)texture.Width;
            float sourceY = (sourceRect.Y + uvInset) / (float)texture.Height;
            float sourceW = (sourceRect.Width - uvInset * 2f) / (float)texture.Width;
            float sourceH = (sourceRect.Height - uvInset * 2f) / (float)texture.Height;

            vertex.Position0.X = posX;
            vertex.Position0.Y = posY;
            vertex.Position1.X = posX + sourceRect.Width;
            vertex.Position1.Y = posY;
            vertex.Position2.X = posX;
            vertex.Position2.Y = posY + sourceRect.Height;
            vertex.Position3.X = posX + sourceRect.Width;
            vertex.Position3.Y = posY + sourceRect.Height;

            vertex.Position0.Z = vertex.Position1.Z = vertex.Position2.Z = vertex.Position3.Z = depth;

            vertex.TextureCoordinate0 = new Vector3(sourceX, sourceY, 0);
            vertex.TextureCoordinate1 = new Vector3(sourceW + sourceX, sourceY, 0);
            vertex.TextureCoordinate2 = new Vector3(sourceX, sourceH + sourceY, 0);
            vertex.TextureCoordinate3 = new Vector3(sourceW + sourceX, sourceH + sourceY, 0);

            vertex.Normal0 = vertex.Normal1 = vertex.Normal2 = vertex.Normal3 = new Vector3(0, 0, 1);
            vertex.Hue0 = vertex.Hue1 = vertex.Hue2 = vertex.Hue3 = hue;

            Textures[index] = texture;
        }

        /// <summary>
        /// Uploads all vertex data to the GPU buffer. Creates or resizes as needed.
        /// </summary>
        public void UploadVertexBuffer(GfxDevice gfx)
        {
            DisposeMoreVertices();

            if (Count == 0)
                return;

            int requiredBytes = Math.Min(Count, SpritesPerBuffer) * PositionNormalTextureColor4.SIZE_IN_BYTES;
            if (VertexBuffer == null || VertexBuffer.IsDisposed || VertexBuffer.SizeInBytes < requiredBytes)
            {
                VertexBuffer?.Dispose();
                VertexBuffer = gfx.CreateBuffer(GfxBufferKind.QuadVertices, requiredBytes, true);
            }

            if (Count > SpritesPerBuffer)
            {
                _moreVertices = new GfxBuffer[(Count - 1) / SpritesPerBuffer];

                for (int part = 1; part <= _moreVertices.Length; part++)
                    _moreVertices[part - 1] = gfx.CreateBuffer(GfxBufferKind.QuadVertices, SpritesIn(part) * PositionNormalTextureColor4.SIZE_IN_BYTES, true);
            }

            _alphaDirty |= !WriteVertices(gfx); // refused: FlushAlphaChanges writes them
            GpuSuspend.NoteBufferUpload();

            if (UltimaBatcher2D.CollectFrameStats)
            {
                UltimaBatcher2D.FrameMeshBuildBytes += Count * PositionNormalTextureColor4.SIZE_IN_BYTES;
            }
        }

        /// <summary>
        /// Builds per-frame index data from the visibility bits. Sprites are already
        /// in texture-sorted order, so the visible subset preserves texture grouping for
        /// optimal draw call batching. Skips rebuild if visibility is unchanged.
        /// </summary>
        public bool BuildVisibleIndices()
        {
            if (Count == 0)
            {
                VisibleSpriteCount = 0;
                VisibleRunCount = 0;
                return false;
            }

            int words = (Count + 63) >> 6;
            ulong[] bits = _visBits;

            if (!_visibilityDirty && bits.AsSpan(0, words).SequenceEqual(_prevVisBits.AsSpan(0, words)))
                return VisibleSpriteCount > 0;

            if (_prevVisBits.Length < bits.Length)
                _prevVisBits = new ulong[bits.Length];
            bits.AsSpan(0, words).CopyTo(_prevVisBits);
            _visibilityDirty = false;
            _indexRange = default;

            VisibleSpriteCount = 0;
            VisibleRunCount = 0;

            int maxIndices = Count * 6;
            if (_visibleIndexData.Length < maxIndices)
                _visibleIndexData = new short[maxIndices];

            short[] indexData = _visibleIndexData;
            GfxTexture[] textures = Textures;
            GfxTexture curTexture = null;
            int runStart = 0;
            int indexPos = 0;
            int part = 0;
            int partStart = 0;

            for (int w = 0; w < words; w++)
            {
                ulong word = bits[w];

                while (word != 0)
                {
                    int i = (w << 6) + BitOperations.TrailingZeroCount(word);
                    word &= word - 1;

                    var tex = textures[i];
                    if (tex != curTexture || i - partStart >= SpritesPerBuffer)
                    {
                        if (curTexture != null && VisibleSpriteCount > runStart)
                            AddRun(curTexture, runStart, part);
                        curTexture = tex;
                        runStart = VisibleSpriteCount;
                        part = i / SpritesPerBuffer;
                        partStart = part * SpritesPerBuffer;
                    }

                    short baseVertex = (short)((i - partStart) * 4);
                    indexData[indexPos++] = baseVertex;
                    indexData[indexPos++] = (short)(baseVertex + 1);
                    indexData[indexPos++] = (short)(baseVertex + 2);
                    indexData[indexPos++] = (short)(baseVertex + 1);
                    indexData[indexPos++] = (short)(baseVertex + 3);
                    indexData[indexPos++] = (short)(baseVertex + 2);

                    VisibleSpriteCount++;
                }
            }

            if (curTexture != null && VisibleSpriteCount > runStart)
                AddRun(curTexture, runStart, part);

            return VisibleSpriteCount > 0;
        }

        private void AddRun(GfxTexture texture, int runStart, int part)
        {
            if (VisibleRunCount >= VisibleRuns.Length)
                Array.Resize(ref VisibleRuns, VisibleRuns.Length * 2);

            VisibleRuns[VisibleRunCount++] = new TextureRun
            {
                Texture = texture,
                Start = runStart,
                Count = VisibleSpriteCount - runStart,
                Part = part
            };
        }


        /// <summary>Puts <see cref="VisibleIndices"/> into <paramref name="indices"/>, unless they are there. Call it before each
        /// draw of the layer: another layer's write may have emptied the buffer since.</summary>
        /// <returns>False: the device refused them, so there is nothing to draw with.</returns>
        public bool PlaceVisibleIndices(MeshIndexBuffer indices) => VisibleSpriteCount == 0 || indices.Place(VisibleIndices, ref _indexRange);

        /// <summary>The place of <see cref="VisibleIndices"/> in the buffer of the last <see cref="PlaceVisibleIndices"/>. The runs
        /// count from it.</summary>
        public int FirstIndex => _indexRange.Start;

        /// <summary>
        /// Re-uploads vertex data when alpha/hue has been modified.
        /// Uses full buffer Discard to avoid partial-update driver bugs on Intel GPUs.
        /// </summary>
        /// <returns>False: the device refused the write. The vertices may never have been there; the next call writes them.</returns>
        public bool FlushAlphaChanges(GfxDevice gfx)
        {
            CommitAlpha();

            if (!_alphaDirty || Count == 0 || VertexBuffer == null || VertexBuffer.IsDisposed)
                return true;

            _alphaDirty = !WriteVertices(gfx);
            GpuSuspend.NoteBufferUpload();

            if (UltimaBatcher2D.CollectFrameStats)
            {
                UltimaBatcher2D.FrameMeshAlphaBytes += Count * PositionNormalTextureColor4.SIZE_IN_BYTES;
            }

            return !_alphaDirty;
        }

        private bool WriteVertices(GfxDevice gfx)
        {
            bool taken = WritePart(gfx, VertexBuffer, 0);

            for (int part = 1; part * SpritesPerBuffer < Count; part++)
                taken &= WritePart(gfx, _moreVertices[part - 1], part);

            return taken;
        }

        private bool WritePart(GfxDevice gfx, GfxBuffer buffer, int part) => gfx.Write(buffer, 0,
            MemoryMarshal.AsBytes(new ReadOnlySpan<PositionNormalTextureColor4>(Vertices, part * SpritesPerBuffer, SpritesIn(part))), GfxWrite.Discard);

        private int SpritesIn(int part) => Math.Min(Count - part * SpritesPerBuffer, SpritesPerBuffer);

        public void Reset()
        {
            Array.Clear(_hueKeys);
            Count = 0;
            VisibleSpriteCount = 0;
            VisibleRunCount = 0;
            _visibilityDirty = true;
            _indexRange = default;
            _alphaDirty = false;
            ClearAlphaTracking();
        }

        /// <summary>
        /// Resets all state for reuse from a pool. Keeps GPU buffer and arrays allocated.
        /// </summary>
        public void SoftReset()
        {
            Array.Clear(_hueKeys);
            Count = 0;
            VisibleSpriteCount = 0;
            VisibleRunCount = 0;
            _visibilityDirty = true;
            _indexRange = default;
            _alphaDirty = false;
            ClearAlphaTracking();

            // Clear texture references so they can be GC'd if atlas rebuilds
            if (Textures.Length > 0)
                Array.Clear(Textures, 0, Textures.Length);
        }

        public void Dispose()
        {
            VertexBuffer?.Dispose();
            VertexBuffer = null;
            DisposeMoreVertices();
        }
    }
}
