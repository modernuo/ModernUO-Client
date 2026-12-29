// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Graphics;
using Microsoft.Xna.Framework;

namespace MUOC.Renderer
{
    public struct SpriteInfo
    {
        public GfxTexture Texture;
        public Rectangle UV;
        public Point Center;

        public static readonly SpriteInfo Empty = new SpriteInfo { Texture = null };
    }
}
