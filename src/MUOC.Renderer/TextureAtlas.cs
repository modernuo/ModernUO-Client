// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using Microsoft.Xna.Framework;
using MUOC.Graphics;
using StbRectPackSharp;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace MUOC.Renderer
{
    /// <summary>atlas_lru: the pages an <see cref="AtlasPageLru"/> evicts from (a <see cref="TextureAtlas"/>; a fake in tests).</summary>
    public interface IAtlasPages
    {
        int TexturesCount { get; }

        GfxTexture GetPage(int index);

        void RemovePage(int index);
    }

    public class TextureAtlas : IDisposable, IAtlasPages
    {
        private readonly int _width,
            _height;
        private readonly GfxFormat _format;
        private readonly GfxDevice _device;
        private readonly List<GfxTexture> _textureList;
        private Packer _packer;
        private int _losses; // of the device, when the first page was made

        public TextureAtlas(GfxDevice device, int width, int height, GfxFormat format)
        {
            _device = device;
            int limit = device?.MaxTextureSize ?? int.MaxValue; // no device in tests
            _width = Math.Min(width, limit);
            _height = Math.Min(height, limit);
            _format = format;
            _losses = device?.Losses ?? 0;

            _textureList = new List<GfxTexture>();
        }

        public int TexturesCount => _textureList.Count;

        /// <summary>anim_atlas_lru / atlas_lru: new pages get an <see cref="Animations.AtlasPage"/> as their Tag.</summary>
        public bool TrackPages { get; set; }

        public long PageBytes => (long)_width * _height * 4;

        public GfxTexture GetPage(int index) => _textureList[index];

        private int _pageSerial;

        /// <summary>
        /// anim_atlas_lru / atlas_lru: frees a page that is not the open one (only the open page has a packer, so a freed page's space
        /// is never handed out again). Callers drop every reference to the texture first.
        /// </summary>
        public void RemovePage(int index)
        {
            if (index < 0 || index >= _textureList.Count - 1)
            {
                throw new ArgumentOutOfRangeException(nameof(index), $"page {index} of {_textureList.Count} can't be removed (the last page is open)");
            }

            GfxTexture texture = _textureList[index];
            _textureList.RemoveAt(index);
            texture.Dispose();
        }

        public GfxTexture AddSprite(
            ReadOnlySpan<uint> pixels,
            int width,
            int height,
            out Rectangle pr
        )
        {
            // a rect that can't fit an empty page would otherwise make a new page forever
            if (width <= 0 || height <= 0 || width > _width || height > _height || (long)width * height > pixels.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(width), $"sprite {width}x{height} ({pixels.Length} texels) can't go into a {_width}x{_height} atlas");
            }

            var index = _textureList.Count - 1;

            if (GpuSuspend.Active)
            {
                // lost GPU device: no upload. The sprite counts as loaded (nothing draws it) until ForgetLost; its size is right,
                // because controls keep it. FNA's lost device gets no new page: null, which every caller treats as not loaded
                GpuSuspend.NoteSkipped();

                if (index < 0 && _device is { IsLost: true })
                {
                    CreateNewTexture(); // holds nothing
                    index = 0;
                }

                pr = index >= 0 ? new Rectangle(0, 0, width, height) : Rectangle.Empty;

                return index >= 0 ? _textureList[index] : null;
            }

            if (index < 0)
            {
                index = 0;
                CreateNewTexture();
            }

            if (!_packer.PackRect(width, height, out pr))
            {
                CreateNewTexture();
                index = _textureList.Count - 1;

                if (!_packer.PackRect(width, height, out pr))
                {
                    throw new InvalidOperationException($"sprite {width}x{height} doesn't fit an empty {_width}x{_height} atlas page");
                }
            }

            GfxTexture texture = _textureList[index];

            _device.Update(texture, pr, MemoryMarshal.AsBytes(pixels.Slice(0, width * height)));
            TextureUploads.Changed();

            return texture;
        }

        /// <summary>After a new device: every page goes, once. True: the owner forgets its sprites, and each loads again on its next
        /// lookup. Before anything of the frame looks a sprite up.</summary>
        public bool ForgetLost()
        {
            if (_device == null || _losses == _device.Losses)
            {
                return false;
            }

            _losses = _device.Losses;

            foreach (GfxTexture page in _textureList)
            {
                PackSpriteMap.Unregister(page);
            }

            Dispose();
            Animations.AtlasPageClock.FreedEpoch++;
            TextureUploads.Changed();

            return true;
        }

        private void CreateNewTexture()
        {
            Utility.Logging.Log.Trace($"creating texture: {_width}x{_height} {_format}");
            GfxTexture texture = _device.CreateTexture(_width, _height, _format);

            if (TrackPages)
            {
                texture.Tag = new Animations.AtlasPage(_pageSerial++, Animations.AtlasPageClock.NowMs);
            }

            _textureList.Add(texture);

            _packer?.Dispose();
            _packer = new Packer(_width, _height);
        }

        /// <summary>
        /// The page edge of an atlas: <paramref name="size"/>, or in developer builds MUOC_ATLAS_PAGE (atlas_lru gates: small
        /// pages so eviction happens in a short scene), never below <paramref name="min"/> (the largest sprite it holds).
        /// </summary>
        public static int PageSize(int size, int min)
        {
#if MUOC_DEVTOOLS
            if (int.TryParse(Environment.GetEnvironmentVariable("MUOC_ATLAS_PAGE"), out int p) && p >= 512 && p <= 4096)
            {
                return Math.Max(p, min);
            }
#endif
            return size;
        }

        public void Dispose()
        {
            foreach (GfxTexture texture in _textureList)
            {
                if (!texture.IsDisposed)
                {
                    texture.Dispose();
                }
            }

            // an atlas that never opened a page has no packer
            _packer?.Dispose();
            _packer = null;
            _textureList.Clear();
        }
    }
}
