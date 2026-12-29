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

        /// <summary>Test seam: makes the texture of a color when no device was set (controls take one at construction). Only a cache miss reads it.</summary>
        internal static System.Func<Color, GfxTexture> TextureWithoutDeviceForTests;

        public static void Initialize(GfxDevice device)
        {
            _device = device;
        }

        public static GfxTexture GetTexture(Color color)
        {
            if (_textures.TryGetValue(color, out GfxTexture texture))
            {
                return texture;
            }

            if (_device == null && TextureWithoutDeviceForTests != null)
            {
                texture = TextureWithoutDeviceForTests(color);
                _textures[color] = texture;

                return texture;
            }

            texture = _device.CreateTexture(1, 1, GfxFormat.Rgba8);
            _device.Update(texture, texture.Bounds, MemoryMarshal.AsBytes(new ReadOnlySpan<Color>(in color)));
            TextureUploads.Changed();
            _textures[color] = texture;

            return texture;
        }
    }
}