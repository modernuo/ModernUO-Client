// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Graphics;
using System;

namespace MUOC.Renderer
{
    public partial class FontResources
    {
        [FileEmbed.FileEmbed("fonts/regular_font.xnb")]
        public static partial ReadOnlySpan<byte> GetRegularFont();

        [FileEmbed.FileEmbed("fonts/bold_font.xnb")]
        public static partial ReadOnlySpan<byte> GetBoldFont();

        [FileEmbed.FileEmbed("fonts/map1_font.xnb")]
        public static partial ReadOnlySpan<byte> GetMap1Font();

        [FileEmbed.FileEmbed("fonts/map2_font.xnb")]
        public static partial ReadOnlySpan<byte> GetMap2Font();

        [FileEmbed.FileEmbed("fonts/map3_font.xnb")]
        public static partial ReadOnlySpan<byte> GetMap3Font();

        [FileEmbed.FileEmbed("fonts/map4_font.xnb")]
        public static partial ReadOnlySpan<byte> GetMap4Font();

        [FileEmbed.FileEmbed("fonts/map5_font.xnb")]
        public static partial ReadOnlySpan<byte> GetMap5Font();

        [FileEmbed.FileEmbed("fonts/map6_font.xnb")]
        public static partial ReadOnlySpan<byte> GetMap6Font();
    }

    public static class Fonts
    {
        private static GfxDevice _device;
        private static int _losses;
        private static bool _again; // on the device that the fonts are of

        public static void Initialize(GfxDevice device)
        {
            _again = device == _device;
            _device = device;
            _losses = device.Losses;
            Regular = Load(Regular, FontResources.GetRegularFont());
            Bold = Load(Bold, FontResources.GetBoldFont());
            Map1 = Load(Map1, FontResources.GetMap1Font());
            Map2 = Load(Map2, FontResources.GetMap2Font());
            Map3 = Load(Map3, FontResources.GetMap3Font());
            Map4 = Load(Map4, FontResources.GetMap4Font());
            Map5 = Load(Map5, FontResources.GetMap5Font());
            Map6 = Load(Map6, FontResources.GetMap6Font());
        }

        /// <summary>Once per frame before anything is drawn: after a new device the fonts are decoded again.</summary>
        public static void Tick()
        {
            if (_device != null && _losses != _device.Losses)
            {
                Initialize(_device);
            }
        }

        // the same font stays, since controls keep it
        private static SpriteFont Load(SpriteFont font, ReadOnlySpan<byte> resource)
        {
            SpriteFont loaded = SpriteFont.Create(_device, resource);

            if (!_again)
            {
                return loaded;
            }

            font.TakeTexture(loaded);

            return font;
        }

        public static SpriteFont Regular { get; private set; }
        public static SpriteFont Bold { get; private set; }
        public static SpriteFont Map1 { get; private set; }
        public static SpriteFont Map2 { get; private set; }
        public static SpriteFont Map3 { get; private set; }
        public static SpriteFont Map4 { get; private set; }
        public static SpriteFont Map5 { get; private set; }
        public static SpriteFont Map6 { get; private set; }
    }
}