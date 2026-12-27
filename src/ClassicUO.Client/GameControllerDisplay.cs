// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Configuration;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using System;
using static SDL3.SDL;

namespace ClassicUO
{
    internal unsafe partial class GameController
    {
        private string _displayChoice = "default";

        private static DisplayInfo[] GetDisplays(out int primaryIndex)
        {
            primaryIndex = 0;
            IntPtr list = SDL_GetDisplays(out int count);

            if (list == IntPtr.Zero || count <= 0)
            {
                return Array.Empty<DisplayInfo>();
            }

            uint primary = SDL_GetPrimaryDisplay();
            var displays = new DisplayInfo[count];

            try
            {
                for (int i = 0; i < count; i++)
                {
                    uint id = ((uint*)list)[i];
                    Rectangle usable = SDL_GetDisplayUsableBounds(id, out SDL_Rect r) ? new Rectangle(r.x, r.y, r.w, r.h) : Rectangle.Empty;
                    displays[i] = new DisplayInfo(id, SDL_GetDisplayName(id), usable);

                    if (id == primary)
                    {
                        primaryIndex = i;
                    }
                }
            }
            finally
            {
                SDL_free(list);
            }

            return displays;
        }

        /// <summary>
        /// At startup: the monitor from window_display (-display) if set, else window_position on whatever monitor holds it
        /// (negative coordinates included), else where FNA opened the window (WindowPlacement).
        /// </summary>
        public void SetWindowPositionBySettings()
        {
            if (!SDL_GetWindowBordersSize(Window.Handle, out int top, out int left, out _, out _))
            {
                top = 0;
                left = 0;
            }

            DisplayInfo[] displays = GetDisplays(out int primary);

            if (displays.Length == 0)
            {
                return;
            }

            string choice = Settings.GlobalSettings.WindowDisplay;
            Point? saved = Settings.GlobalSettings.WindowPosition;
            int chosen = WindowPlacement.ResolveDisplay(choice, displays, primary, out bool fellBack);
            Point position;

            if (chosen >= 0)
            {
                SDL_GetWindowSize(Window.Handle, out int width, out int height);
                position = WindowPlacement.PlaceOnDisplay(saved, left, top, width, height, displays[chosen]);
                _displayChoice = fellBack ? $"window_display \"{choice}\" matches no display: primary" : $"window_display \"{choice}\"";
            }
            else if (saved.HasValue)
            {
                position = WindowPlacement.PlaceSaved(saved.Value, left, top, displays, primary);
                _displayChoice = "window_position";
            }
            else
            {
                return;
            }

            SDL_SetWindowPosition(Window.Handle, position.X, position.Y);
            SDL_SyncWindow(Window.Handle);
        }

        // one startup line: the display the window is on and the adapter and driver drawing it
        private void LogDisplayAndAdapter()
        {
            DisplayInfo[] displays = GetDisplays(out _);
            uint id = SDL_GetDisplayForWindow(Window.Handle);
            int index = Array.FindIndex(displays, d => d.Id == id);
            string name = index >= 0 ? displays[index].Name : "unknown";
            Rectangle usable = index >= 0 ? displays[index].Usable : Rectangle.Empty;

            string sdlDriver = FnaGraphicsHost?.SdlGpuBackend; // the name of our own host says it already
            string adapter = GraphicsHost.AdapterName;
            string driver = sdlDriver != null ? $"FNA3D SDLGPU {sdlDriver}" : RendererSelection.LibraryText(GraphicsHost.DriverName);

            Log.Info($"[display] display {index} \"{name}\" (id {id}, usable {usable.Width}x{usable.Height} at {usable.X},{usable.Y}; " +
                     $"{displays.Length} displays; by {_displayChoice}), adapter \"{adapter ?? "unknown"}\" ({driver}; " +
                     $"FNA3D_PREFER_LOW_POWER={(SDL_GetHintBoolean("FNA3D_PREFER_LOW_POWER", false) ? 1 : 0)})");
        }
    }
}
