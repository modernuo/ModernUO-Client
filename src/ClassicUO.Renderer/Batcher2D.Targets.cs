// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer
{
    // Render targets as textures: the client still makes them with FNA (phase 1, task 5 changes their type).
    public sealed partial class UltimaBatcher2D
    {
        private static GfxTexture Texture(RenderTarget2D target) => FnaBridge.Wrap(target); // phase 1 bridge

        public void Draw(RenderTarget2D target, Rectangle destination, Vector3 color, float layerDepth) =>
            Draw(Texture(target), destination, color, layerDepth);

        public void Draw(RenderTarget2D target, Vector2 position, Rectangle? source, Vector3 color, float layerDepth) =>
            Draw(Texture(target), position, source, color, layerDepth);

        public void SetLandClip(RenderTarget2D surface, float cameraQ, bool recording = false, bool colorOnly = false) =>
            SetLandClip(Texture(surface), cameraQ, recording, colorOnly);

        public void SubmitLandRecording(RecordedPass pass, RenderTarget2D surface, float cameraQ) =>
            SubmitLandRecording(pass, Texture(surface), cameraQ);

#if CUO_DEVTOOLS
        internal static partial class LandQueueCheck
        {
            [System.Diagnostics.Conditional("CUO_DEVTOOLS")]
            internal static void Begin(UltimaBatcher2D owner, bool active, RenderTarget2D surface, bool geo) => Begin(owner, active, Texture(surface), geo);
        }
#endif
    }
}
