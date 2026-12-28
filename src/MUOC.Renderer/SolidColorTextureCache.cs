// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Graphics;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace MUOC.Renderer
{
    public static class SolidColorTextureCache
    {
        private static readonly Dictionary<Color, GfxTexture> _textures = new Dictionary<Color, GfxTexture>();

        private static GfxDevice _device;
        private static int _losses;

        /// <summary>Test seam: makes the texture of a color when no device was set (controls take one at construction). Only a cache miss reads it.</summary>
        internal static System.Func<Color, GfxTexture> TextureWithoutDeviceForTests;

        /// <param name="device">Null when it goes. The textures are of one device: another one gets its own.</param>
        public static void Initialize(GfxDevice device)
        {
            if (_device != device)
            {
                _textures.Clear();
                _losses = device?.Losses ?? 0;
            }

            _device = device;
        }

        /// <summary>Once per frame before anything is drawn: after a new device every texture gets its colour again. They stay,
        /// since callers keep them.</summary>
        public static void Tick()
        {
            if (_device == null || _losses == _device.Losses)
            {
                return;
            }

            _losses = _device.Losses;

            foreach ((Color color, GfxTexture texture) in _textures)
            {
                if (!texture.IsDisposed)
                {
                    Fill(texture, color);
                }
            }
        }

        private static void Fill(GfxTexture texture, Color color)
        {
            _device.Update(texture, texture.Bounds, MemoryMarshal.AsBytes(new ReadOnlySpan<Color>(in color)));
            TextureUploads.Changed();
        }

        /// <returns>While FNA's device is lost (<see cref="GpuSuspend"/>), another colour for one that is not there. A frame in which
        /// the loss is noticed is still drawn to its end, but not shown. Null only when there is none at all.</returns>
        public static GfxTexture GetTexture(Color color)
        {
            if (_textures.TryGetValue(color, out GfxTexture texture) && !texture.IsDisposed)
            {
                return texture;
            }

            if (_device == null && TextureWithoutDeviceForTests != null)
            {
                texture = TextureWithoutDeviceForTests(color);
                _textures[color] = texture;

                return texture;
            }

            if (GpuSuspend.Active)
            {
                GpuSuspend.NoteSkipped();

                if (_device is { IsLost: true })
                {
                    return _textures[color] = _device.CreateTexture(1, 1, GfxFormat.Rgba8); // holds nothing until Tick
                }

                foreach (GfxTexture other in _textures.Values)
                {
                    if (!other.IsDisposed)
                    {
                        return other; // not kept for this colour
                    }
                }

                return null;
            }

            texture = _device.CreateTexture(1, 1, GfxFormat.Rgba8);
            Fill(texture, color);
            _textures[color] = texture;

            return texture;
        }
    }
}