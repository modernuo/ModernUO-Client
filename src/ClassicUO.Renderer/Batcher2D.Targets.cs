// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Graphics.Fna;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer
{
    // Draws of the render targets, which the client still makes with FNA (phase 1, task 5 changes their type).
    public sealed partial class UltimaBatcher2D
    {
        public void Draw(RenderTarget2D target, Rectangle destination, Vector3 color, float layerDepth) =>
            Draw(FnaBridge.Wrap(target), destination, color, layerDepth); // phase 1 bridge

        public void Draw(RenderTarget2D target, Vector2 position, Rectangle? source, Vector3 color, float layerDepth) =>
            Draw(FnaBridge.Wrap(target), position, source, color, layerDepth); // phase 1 bridge
    }
}
