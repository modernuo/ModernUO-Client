// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Assets;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace MUOC.Renderer.MultiMaps
{
    public sealed class MultiMap
    {
        private readonly GraphicsDevice _device;
        private readonly MultiMapLoader _multiMapLoader;

        public MultiMap(MultiMapLoader multiMapLodaer, GraphicsDevice device)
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

            var texture = new Texture2D(_device, multiMapInfo.Width, multiMapInfo.Height, false, SurfaceFormat.Color);
            unsafe
            {
                fixed (uint* ptr = multiMapInfo.Pixels)
                {
                    texture.SetDataPointerEXT(0, null, (IntPtr)ptr, sizeof(uint) * multiMapInfo.Width * multiMapInfo.Height);
                    TextureUploads.Changed();
                }
            }

            return new SpriteInfo()
            {
                Texture = texture,
                UV = new Microsoft.Xna.Framework.Rectangle(0, 0, multiMapInfo.Width, multiMapInfo.Height),
                Center = Microsoft.Xna.Framework.Point.Zero
            };
        }
    }
}
