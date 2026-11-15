// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MUOC.Renderer
{
    public struct SpriteInfo
    {
        public Texture2D Texture;
        public Rectangle UV;
        public Point Center;

        public static readonly SpriteInfo Empty = new SpriteInfo { Texture = null };
    }
}
