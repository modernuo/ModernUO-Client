// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Assets;
using MUOC.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace MUOC.Renderer.MultiMaps
{
    public sealed class MultiMap
    {
        private readonly GfxDevice _device;
        private readonly MultiMapLoader _multiMapLoader;

        public MultiMap(MultiMapLoader multiMapLodaer, GfxDevice device)
        {
            _multiMapLoader = multiMapLodaer;
            _device = device;
        }

        public SpriteInfo GetMap(int? facet, int width, int height, int startX, int startY, int endX, int endY)
        {
            var multiMapInfo = facet.HasValue && _multiMapLoader.HasFacet(facet.Value) ?
                _multiMapLoader.LoadFacet(facet.Value, width, height, startX, startY, endX, endY) :
                _multiMapLoader.LoadMap(width, height, startX, startY, endX, endY);

            if (multiMapInfo.Pixels.IsEmpty)
                return default;

            if (GpuSuspend.Active)
            {
                // lost GPU device: the map gump opens without its texture (nothing is drawn)
                GpuSuspend.NoteSkipped();

                return default;
            }

            var texture = _device.CreateTexture(multiMapInfo.Width, multiMapInfo.Height, GfxFormat.Rgba8);
            _device.Update(texture, texture.Bounds, MemoryMarshal.AsBytes(multiMapInfo.Pixels));
            TextureUploads.Changed();

            return new SpriteInfo()
            {
                Texture = texture,
                UV = new Microsoft.Xna.Framework.Rectangle(0, 0, multiMapInfo.Width, multiMapInfo.Height),
                Center = Microsoft.Xna.Framework.Point.Zero
            };
        }
    }
}
