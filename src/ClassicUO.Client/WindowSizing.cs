// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;

namespace ClassicUO
{
    /// <summary>The window's size across logins (<c>window_size</c>).</summary>
    internal static class WindowSizing
    {
        /// <summary>What window_size holds: back-buffer pixels, the unit GameController.SetWindowSize takes. Not UI units
        /// (GameController.ClientBounds): those are smaller by the display scale, so the window shrank at every login.</summary>
        public static Point ToSave(in RenderGeometry geometry) => new Point(geometry.BackBufferWidth, geometry.BackBufferHeight);

        /// <summary>The size to ask for at login, at least the game window's minimum; SetWindowSize holds it to the display.</summary>
        public static Point ToOpen(Point saved, int minWidth, int minHeight)
            => new Point(Math.Max(minWidth, saved.X), Math.Max(minHeight, saved.Y));
    }
}
