// SPDX-License-Identifier: BSD-2-Clause
using ClassicUO.Renderer;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;

namespace ClassicUO
{
    // The client's render geometry (RenderGeometry): recomputed only when one of its inputs changed (window or back buffer
    // size, display or screen scale, window mode, the game viewport). RefreshGeometry runs at the start of every Update and
    // Draw and from the window and display-scale events; everything else reads Geometry.
    internal unsafe partial class GameController
    {
        private RenderGeometry _geometry;
        private int _windowX, _windowY;
        private bool _loggedLimit;

        /// <summary>The render geometry as of the last <see cref="RefreshGeometry"/>.</summary>
        public RenderGeometry Geometry => _geometry;

        /// <summary>Recomputes <see cref="Geometry"/> if the window, back buffer, scale or game viewport changed.</summary>
        public void RefreshGeometry()
        {
            if (Window == null || GraphicsHost?.HasDevice != true)
            {
                return; // a controller from CreateForTests
            }

            Rectangle window = Window.ClientBounds;
            int backWidth = GraphicsHost.BackBufferWidth, backHeight = GraphicsHost.BackBufferHeight;
            float scale = DpiScale;
            int maxTarget = Gfx?.MaxTextureSize ?? int.MaxValue;
            // as the geometry keeps it, or a view above the limit would differ every time
            Rectangle viewport = RenderGeometry.ClampToTarget(Scene?.Camera.Bounds ?? Rectangle.Empty, maxTarget);

            _windowX = window.X;
            _windowY = window.Y;

            if (window.Width == _geometry.WindowWidth && window.Height == _geometry.WindowHeight && backWidth == _geometry.BackBufferWidth
                && backHeight == _geometry.BackBufferHeight && scale == _geometry.Scale && viewport == _geometry.Viewport)
            {
                return;
            }

            _geometry = RenderGeometry.Compute(window.Width, window.Height, backWidth, backHeight, scale, viewport, maxTarget);

            if (_geometry.Limited && !_loggedLimit)
            {
                _loggedLimit = true;
                Log.Warn($"window {backWidth}x{backHeight}: larger than this driver's largest texture ({_geometry.MaxTarget}); the picture is drawn at {_geometry.UiWidth}x{_geometry.UiHeight} and stretched");
            }
        }

        /// <summary>Test seam: sets the geometry a controller from CreateForTests reports.</summary>
        internal void SetGeometryForTests(RenderGeometry geometry) => _geometry = geometry;
    }
}
