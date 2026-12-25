// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.InteropServices;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using static SDL3.SDL;

namespace ClassicUO
{
    /// <summary>The window's size across logins (<c>window_size</c>) and across a change of the display scale.</summary>
    internal static class WindowSizing
    {
        /// <summary>What window_size holds: back-buffer pixels, the unit GameController.SetWindowSize takes. Not UI units
        /// (GameController.ClientBounds): those are smaller by the display scale, so the window shrank at every login.</summary>
        public static Point ToSave(in RenderGeometry geometry) => new Point(geometry.BackBufferWidth, geometry.BackBufferHeight);

        /// <summary>The size to ask for at login, at least the game window's minimum; SetWindowSize holds it to the display.</summary>
        public static Point ToOpen(Point saved, int minWidth, int minHeight)
            => new Point(Math.Max(minWidth, saved.X), Math.Max(minHeight, saved.Y));

        /// <summary>
        /// Scales the window's minimum size from one display scale to another and calls <paramref name="resize"/>, which asks
        /// for the scaled size. The minimum goes first: SDL raises every size it is given to the minimum the window has, so
        /// the login window, which is as large as its minimum, could not get smaller. A larger minimum makes the window grow
        /// from its top left corner, over the edge of the display or onto the next one, and the size asked for is then there
        /// already: so it is centred first, on the display it was on.
        /// </summary>
        public static void Rescale(IntPtr window, float from, float to, Action resize)
        {
            const uint CenteredOnDisplay = 0x2FFF0000; // SDL_WINDOWPOS_CENTERED_DISPLAY(0)
            int centered = (int)(CenteredOnDisplay | SDL_GetDisplayForWindow(window));

            SDL_GetWindowMinimumSize(window, out int minWidth, out int minHeight);
            SDL_SetWindowMinimumSize(window, (int)Math.Round(minWidth / from * to), (int)Math.Round(minHeight / from * to));
            SDL_SetWindowPosition(window, centered, centered);
            resize();
        }

        /// <summary>The DPI Windows has given the window, which can be ahead of SDL's display scale. Zero on other systems.</summary>
        public static uint SystemDpi(IntPtr window)
        {
            if (!OperatingSystem.IsWindows())
            {
                return 0;
            }

            IntPtr hwnd = SDL_GetPointerProperty(SDL_GetWindowProperties(window), SDL_PROP_WINDOW_WIN32_HWND_POINTER, IntPtr.Zero);

            return hwnd == IntPtr.Zero ? 0 : GetDpiForWindow(hwnd);
        }

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr window);
    }
}
