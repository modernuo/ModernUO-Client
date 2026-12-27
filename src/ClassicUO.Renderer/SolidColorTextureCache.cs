// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Graphics;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace ClassicUO.Renderer
{
    public static class SolidColorTextureCache
    {
        private static readonly Dictionary<Color, GfxTexture> _textures = new Dictionary<Color, GfxTexture>();

        private static GfxDevice _device;

        /// <summary>Test seam: makes the texture of a color when no device was set (controls take one at construction). Only a cache miss reads it.</summary>
        internal static System.Func<Color, GfxTexture> TextureWithoutDeviceForTests;

        /// <param name="device">Null when it goes. The textures are of one device: another one gets its own.</param>
        public static void Initialize(GfxDevice device)
        {
            if (_device != device)
            {
                _textures.Clear();
            }

            _device = device;
        }

        /// <returns>While the device is lost (<see cref="GpuSuspend"/>), another colour for one that is not there. A frame in which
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
            _device.Update(texture, texture.Bounds, MemoryMarshal.AsBytes(new ReadOnlySpan<Color>(in color)));
            TextureUploads.Changed();
            _textures[color] = texture;

            return texture;
        }
    }
}