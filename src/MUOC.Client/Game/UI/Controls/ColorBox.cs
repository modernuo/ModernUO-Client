// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using MUOC.Game.Scenes;
using MUOC.Renderer;
using Microsoft.Xna.Framework;

namespace MUOC.Game.UI.Controls
{
    internal class ColorBox : Control
    {
        public ColorBox(int width, int height, ushort hue)
        {
            CanMove = false;

            Width = width;
            Height = height;
            Hue = hue;

            WantUpdateSize = false;
        }

        public ushort Hue { get;  set; }

        public override bool AddToRenderLists(RenderLists renderLists, int x, int y, ref float layerDepthRef)
        {
            float layerDepth = layerDepthRef;
            Vector3 hueVector = ShaderHueTranslator.GetHueVector(Hue);

            renderLists.AddGumpNoAtlas
            (
                (batcher) =>
                {
                    batcher.Draw
                    (
                        SolidColorTextureCache.GetTexture(Color.White),
                        new Rectangle
                        (
                            x,
                            y,
                            Width,
                            Height
                        ),
                        hueVector,
                        layerDepth
                    );

                    return true;
                }
            );

            return true;
        }
    }
}