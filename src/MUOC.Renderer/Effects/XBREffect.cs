// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MUOC.Renderer
{
    public class XBREffect : Effect
    {
        public XBREffect(GraphicsDevice graphicsDevice) : base(graphicsDevice, Resources.GetXBRShader().ToArray())
        {
            MatrixTransform = Parameters["MatrixTransform"];
            TextureSize = Parameters["textureSize"];
        }

        public EffectParameter MatrixTransform { get; }
        public EffectParameter TextureSize { get; }
    }
}