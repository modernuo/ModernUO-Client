// SPDX-License-Identifier: BSD-2-Clause
using System;
using System.Runtime.InteropServices;
using ClassicUO.Game.GameObjects;
using ClassicUO.Graphics;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Uo.Buffers;

namespace ClassicUO.Game.Scenes
{
    internal sealed partial class LegacyItemCache
    {
        public const int RetainedInstanceCapacity = 128, RetainedEntryCapacity = 64;
        private const int RetainedRunCapacity = 32;
        private const int ExactIntegerLimit = 1 << 24;

        internal struct TextureRun
        {
            public GfxTexture Texture;
            public int First, Count;
        }

        // 44-byte records cannot fill a large byte class. Pool bytes and view complete records in place.
        private byte[] _instanceBytes = BufferPool.Rent<byte>(32 * LegacySpriteInstance.SIZE_IN_BYTES);
        public Span<LegacySpriteInstance> Instances => MemoryMarshal.Cast<byte, LegacySpriteInstance>(_instanceBytes);
        public TextureRun[] Runs = BufferPool.Rent<TextureRun>(16);
        public int InstanceCount { get; private set; }
        public int RunCount { get; private set; }
        public GfxBuffer Buffer { get; private set; }
        public int AtlasEpoch { get; private set; }
        private object _source;
        private int _sourceGeneration, _deviceGeneration;
        private GfxDevice _device;
        private bool _uploadDirty;
        private bool _texturesLive;
        private bool _texturesValidated;
        private int _left, _top, _right, _bottom;

        public void Reserve(int instances, int runs)
        {
            if (Instances.Length < instances)
            {
                byte[] next = BufferPool.Rent<byte>(checked(Math.Max(instances, Instances.Length * 2) * LegacySpriteInstance.SIZE_IN_BYTES));
                _instanceBytes.AsSpan(0, InstanceCount * LegacySpriteInstance.SIZE_IN_BYTES).CopyTo(next);
                BufferPool.Return(_instanceBytes);
                _instanceBytes = next;
            }
            Grow(ref Runs, RunCount, runs);
        }

        private static void Grow<T>(ref T[] array, int used, int needed)
        {
            if (array.Length >= needed) return;
            T[] next = BufferPool.Rent<T>(Math.Max(needed, array.Length * 2));
            Array.Copy(array, next, used);
            BufferPool.Return(array, System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<T>());
            array = next;
        }

        /// <summary>Build after ordinary preparation and eligibility checks, at an integer world-pixel anchor.
        /// Uses the Legacy selector and atlas resolver; a missing draw leaves no partial entry or run.</summary>
        public bool TryBuildItem(Item item, in ItemSpriteInput input, ItemSpriteExtract extract, ILegacySpriteSource source,
            bool hasAnims, int anchorX, int anchorY, float depth, bool rangeOn, int viewRange)
        {
            if (!Exact(anchorX) || !Exact(anchorY)) return false;
            if (!extract.Select(in input, hasAnims, anchorX, anchorY, depth) || extract.Selected.IsEmpty) return false;
            ReadOnlySpan<DynamicSprite> sprites = extract.Selected;
            Invalidate();
            Reserve(InstanceCount + sprites.Length, RunCount + sprites.Length);
            int first = InstanceCount;

            int oldRunCount = RunCount;
            int oldLastCount = RunCount == 0 ? 0 : Runs[RunCount - 1].Count;
            bool built = false;
            try
            {
                for (int i = 0; i < sprites.Length; i++)
                {
                    if (sprites[i].Kind != DynamicSpriteKind.Art || !ExactCorners(in sprites[i], source) ||
                        !LegacySpriteResolve.Resolve(source, in sprites[i], out LegacyDraw draw) ||
                        !TryBuild(in draw, out Instances[first + i]))
                    {
                        return false;
                    }
                    if (RunCount != 0 && ReferenceEquals(Runs[RunCount - 1].Texture, draw.Texture))
                    {
                        Runs[RunCount - 1].Count++;
                    }
                    else
                    {
                        Runs[RunCount++] = new TextureRun { Texture = draw.Texture, First = first + i, Count = 1 };
                    }
                }
                built = true;
            }
            finally
            {
                if (!built)
                {
                    Array.Clear(Runs, oldRunCount, RunCount - oldRunCount);
                    RunCount = oldRunCount;
                    if (RunCount != 0) Runs[RunCount - 1].Count = oldLastCount;
                }
            }

            for (int i = 0; i < sprites.Length; i++)
            {
                ref readonly LegacySpriteInstance instance = ref Instances[first + i];
                int left = (int)instance.DestinationX, top = (int)instance.DestinationY;
                int right = left + (int)instance.DestinationW, bottom = top + (int)instance.DestinationH;
                if (InstanceCount == 0 && i == 0)
                {
                    _left = left; _top = top; _right = right; _bottom = bottom;
                }
                else
                {
                    _left = Math.Min(_left, left); _top = Math.Min(_top, top);
                    _right = Math.Max(_right, right); _bottom = Math.Max(_bottom, bottom);
                }
            }

            InstanceCount += sprites.Length;
            _uploadDirty = true;
            ref Entry entry = ref Observe(item, (item.X & 7) * 8 + (item.Y & 7), 0, rangeOn, viewRange);
            entry.First = first;
            entry.Count = sprites.Length;
            entry.Sx = anchorX; entry.Sy = anchorY;
            entry.Left = anchorX - extract.ArtPickW - 5;
            entry.Top = anchorY - extract.ArtPickH - 5;
            entry.Right = anchorX + extract.ArtPickW + 44;
            entry.Bottom = anchorY + 44;
            entry.ArtGraphic = extract.ArtPickGraphic; entry.HasArtPick = extract.HasArtPick;
            entry.Light = extract.Light;
            entry.LightX = extract.LightX; entry.LightY = extract.LightY;
            return true;
        }

        private static bool ExactCorners(in DynamicSprite sprite, ILegacySpriteSource source)
        {
            // Resolve converts to Vector2: check integer corners first, including the placeholder's draw offset.
            Rectangle uv = source.Art(sprite.Id).UV;
            long x = sprite.X, y = sprite.Y;
            if ((sprite.Flags & DynamicSpriteFlags.MissingArt) != 0)
            {
                x -= (uv.Width >> 1) - 22;
                y -= uv.Height - 44;
            }
            return Exact(x) && Exact(y) && Exact(x + uv.Width) && Exact(y + uv.Height);
        }

        private static bool TryBuild(in LegacyDraw draw, out LegacySpriteInstance instance)
        {
            instance = default;
            GfxTexture texture = draw.Texture;
            if (texture == null || texture.IsDisposed || texture.Width <= 0 || texture.Height <= 0 ||
                draw.Mode != SpriteCaptureMode.Normal || draw.Rotated || draw.Flip ||
                !Exact(draw.Position.X) || !Exact(draw.Position.Y) ||
                !Exact((double)draw.Position.X + draw.Source.Width) || !Exact((double)draw.Position.Y + draw.Source.Height)) return false;

            float iw = 1f / texture.Width, ih = 1f / texture.Height;
            return LegacySpriteInstance.TryFromSprite(draw.Source.X * iw, draw.Source.Y * ih, draw.Source.Width * iw, draw.Source.Height * ih,
                draw.Position.X, draw.Position.Y, draw.Source.Width, draw.Source.Height, draw.Hue, 0, 0, 0, 1, draw.Depth, 0, out instance);
        }

        private static bool Exact(double value) => double.IsFinite(value) && value >= -ExactIntegerLimit &&
            value <= ExactIntegerLimit && value == Math.Truncate(value);

        // Addition of integer corners and subtraction of integer offsets is exact throughout this domain, in either order.
        public bool OffsetIsExact(int offsetX, int offsetY) =>
            Math.Abs((long)offsetX) <= ExactIntegerLimit && Math.Abs((long)offsetY) <= ExactIntegerLimit &&
            Math.Abs((long)_left - offsetX) <= ExactIntegerLimit && Math.Abs((long)_right - offsetX) <= ExactIntegerLimit &&
            Math.Abs((long)_top - offsetY) <= ExactIntegerLimit && Math.Abs((long)_bottom - offsetY) <= ExactIntegerLimit;

        public void SetSource(object source, int generation) =>
            SetSource(source, generation, Renderer.Animations.AtlasPageClock.FreedEpoch);

        public bool ValidateResources(object source, int generation) =>
            ValidateResources(source, generation, Renderer.Animations.AtlasPageClock.FreedEpoch);

        public void SetSource(object source, int generation, int atlasEpoch)
        {
            _source = source;
            _sourceGeneration = generation;
            AtlasEpoch = atlasEpoch;
            _texturesValidated = false; // resolving later sprites can retire a page used earlier in the build
        }

        public bool ValidateResources(object source, int generation, int atlasEpoch)
        {
            if (!ReferenceEquals(source, _source) || generation != _sourceGeneration)
            {
                Invalidate();
                return false;
            }
            if (!TexturesLive(atlasEpoch)) return false;
            return Valid && !Dirty;
        }

        private bool TexturesLive(int atlasEpoch)
        {
            // Atlas retirement publishes FreedEpoch on the render thread. Fragmented replay may visit this
            // chunk many times, but its texture runs need validation only once per resource epoch.
            if (!_texturesValidated || AtlasEpoch != atlasEpoch)
            {
                AtlasEpoch = atlasEpoch;
                _texturesValidated = true;
                _texturesLive = true;
                for (int i = 0; i < RunCount; i++)
                {
                    if (Runs[i].Texture == null || Runs[i].Texture.IsDisposed)
                    {
                        _texturesLive = false;
                        Invalidate();
                        break;
                    }
                }
            }
            return _texturesLive;
        }

        public GfxTexture TextureAt(int instance)
        {
            int low = 0, high = RunCount - 1;
            while (low <= high)
            {
                int mid = (low + high) >> 1;
                ref TextureRun run = ref Runs[mid];
                if (instance < run.First) high = mid - 1;
                else if (instance >= run.First + run.Count) low = mid + 1;
                else return run.Texture;
            }
            return null;
        }

        public bool ResourcesLive()
        {
            if (Buffer == null || Buffer.IsDisposed) return false;
            return TexturesLive(Renderer.Animations.AtlasPageClock.FreedEpoch);
        }

        /// <summary>A device generation change uploads the still-valid CPU mirror once. Asset changes require rebuilding it.</summary>
        public bool EnsureBuffer(GfxDevice device, int generation)
        {
            if (!Valid || Dirty || device == null) return false;
            if (InstanceCount == 0)
            {
                ReleaseBuffer();
                return true;
            }
            if (!ReferenceEquals(device, _device) || _deviceGeneration != generation || Buffer == null || Buffer.IsDisposed ||
                Buffer.Count < InstanceCount)
            {
                ReleaseBuffer();
                _device = device;
                _deviceGeneration = generation;
                Buffer = device.CreateBuffer(GfxBufferKind.SpriteInstances, Instances.Length * LegacySpriteInstance.SIZE_IN_BYTES, true);
                _uploadDirty = true;
            }
            if (_uploadDirty)
            {
                var upload = new BufferUpload(device, Buffer);
                LegacyItemUpload.Write(_instanceBytes, InstanceCount * LegacySpriteInstance.SIZE_IN_BYTES, ref upload);
                _uploadDirty = false;
                if (UltimaBatcher2D.CollectFrameStats)
                {
                    int bytes = InstanceCount * LegacySpriteInstance.SIZE_IN_BYTES;
                    FrameStats.Add(FrameCounter.LegResidentUploadBytes, bytes);
                    UltimaBatcher2D.FrameUploadCalls++;
                    UltimaBatcher2D.FrameUploadBytes += bytes;
                    UltimaBatcher2D.FrameInstanceBytes += bytes;
                }
            }
            return true;
        }

        private readonly struct BufferUpload : LegacyItemUpload.ITarget
        {
            private readonly GfxDevice _device;
            private readonly GfxBuffer _buffer;

            public BufferUpload(GfxDevice device, GfxBuffer buffer)
            {
                _device = device;
                _buffer = buffer;
            }

            public unsafe void Write(IntPtr data, int bytes)
            {
                _device.Write(_buffer, 0, new ReadOnlySpan<byte>((void*)data, bytes), GfxWrite.Discard);
                ClassicUO.Renderer.GpuSuspend.NoteBufferUpload();
            }
        }

        private void ReleaseBuffer()
        {
            Buffer?.Dispose();
            Buffer = null;
            _device = null;
        }

        private void BeginBuildStorage()
        {
            Array.Clear(Runs, 0, RunCount);
            InstanceCount = RunCount = 0;
            _uploadDirty = false;
            _source = null;
            _texturesLive = false;
            _texturesValidated = false;
            _left = _top = _right = _bottom = 0;
        }

        private void ResetStorage()
        {
            ReleaseBuffer();
            if (Instances.Length > RetainedInstanceCapacity)
            {
                BufferPool.Return(_instanceBytes);
                _instanceBytes = BufferPool.Rent<byte>(32 * LegacySpriteInstance.SIZE_IN_BYTES);
            }
            if (Runs.Length > RetainedRunCapacity)
            {
                BufferPool.Return(Runs, clearArray: true);
                Runs = BufferPool.Rent<TextureRun>(16);
            }
        }

        private void ReleaseStorage()
        {
            if (_instanceBytes.Length != 0) BufferPool.Return(_instanceBytes);
            if (Runs.Length != 0) BufferPool.Return(Runs, clearArray: true);
            _instanceBytes = Array.Empty<byte>();
            Runs = Array.Empty<TextureRun>();
        }
    }
}
