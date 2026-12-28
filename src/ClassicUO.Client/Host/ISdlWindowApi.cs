// SPDX-License-Identifier: BSD-2-Clause

using System;
using static SDL3.SDL;

namespace ClassicUO.Host
{
    /// <summary>The SDL calls of <see cref="SdlHostWindow"/>, so that tests can record them and set the pixel density. Points
    /// are SDL's window units, pixels those of the back buffer.</summary>
    internal interface ISdlWindowApi
    {
        /// <returns>Zero when SDL refused; then <see cref="GetError"/>.</returns>
        IntPtr CreateWindow(string title, int pointWidth, int pointHeight, SDL_WindowFlags flags);
        void DestroyWindow(IntPtr window);
        void ShowWindow(IntPtr window);
        void HideWindow(IntPtr window);
        void MaximizeWindow(IntPtr window);
        void MinimizeWindow(IntPtr window);

        /// <summary>Waits until it is done.</summary>
        void RestoreWindow(IntPtr window);

        uint GetId(IntPtr window);
        SDL_WindowFlags GetFlags(IntPtr window);
        void GetPosition(IntPtr window, out int x, out int y);
        void GetSizeInPoints(IntPtr window, out int width, out int height);
        void GetSizeInPixels(IntPtr window, out int width, out int height);
        void SetSizeInPoints(IntPtr window, int width, int height);
        void GetMinimumSize(IntPtr window, out int width, out int height);
        void SetMinimumSize(IntPtr window, int width, int height);

        /// <summary>In points, or SDL's values for a centred window.</summary>
        void SetPosition(IntPtr window, int x, int y);
        float GetPixelDensity(IntPtr window);
        float GetDisplayScale(IntPtr window);
        void SetTitle(IntPtr window, string title);
        void SetResizable(IntPtr window, bool resizable);

        /// <summary>SDL's id of the display the window is on.</summary>
        uint GetDisplay(IntPtr window);
        bool TryGetDisplaySizeInPoints(uint display, out int width, out int height);

        /// <summary>Also over what the user set.</summary>
        void OverrideHint(string name, string value);

        /// <summary>Null when it is not set.</summary>
        string GetHint(string name);
        void DisableScreenSaver();
        void EnableScreenSaver();
        void HideCursor();
        void ShowCursor();
        void StartTextInput(IntPtr window);

        /// <summary>A message box, until the user closes it.</summary>
        /// <param name="window">Its parent, or zero.</param>
        void ShowError(string title, string text, IntPtr window);
        string GetError();
    }

    internal sealed unsafe class SdlWindowApi : ISdlWindowApi
    {
        public IntPtr CreateWindow(string title, int pointWidth, int pointHeight, SDL_WindowFlags flags) =>
            SDL_CreateWindow(title, pointWidth, pointHeight, flags);

        public void DestroyWindow(IntPtr window) => SDL_DestroyWindow(window);
        public void ShowWindow(IntPtr window) => SDL_ShowWindow(window);
        public void HideWindow(IntPtr window) => SDL_HideWindow(window);
        public void MaximizeWindow(IntPtr window) => SDL_MaximizeWindow(window);
        public void MinimizeWindow(IntPtr window) => SDL_MinimizeWindow(window);

        public void RestoreWindow(IntPtr window)
        {
            SDL_RestoreWindow(window);
            SDL_SyncWindow(window);
        }

        public uint GetId(IntPtr window) => SDL_GetWindowID(window);
        public SDL_WindowFlags GetFlags(IntPtr window) => SDL_GetWindowFlags(window);
        public void GetPosition(IntPtr window, out int x, out int y) => SDL_GetWindowPosition(window, out x, out y);
        public void GetSizeInPoints(IntPtr window, out int width, out int height) => SDL_GetWindowSize(window, out width, out height);
        public void GetSizeInPixels(IntPtr window, out int width, out int height) => SDL_GetWindowSizeInPixels(window, out width, out height);
        public void SetSizeInPoints(IntPtr window, int width, int height) => SDL_SetWindowSize(window, width, height);
        public void GetMinimumSize(IntPtr window, out int width, out int height) => SDL_GetWindowMinimumSize(window, out width, out height);
        public void SetMinimumSize(IntPtr window, int width, int height) => SDL_SetWindowMinimumSize(window, width, height);
        public void SetPosition(IntPtr window, int x, int y) => SDL_SetWindowPosition(window, x, y);
        public float GetPixelDensity(IntPtr window) => SDL_GetWindowPixelDensity(window);
        public float GetDisplayScale(IntPtr window) => SDL_GetWindowDisplayScale(window);
        public void SetTitle(IntPtr window, string title) => SDL_SetWindowTitle(window, title);
        public void SetResizable(IntPtr window, bool resizable) => SDL_SetWindowResizable(window, resizable);
        public uint GetDisplay(IntPtr window) => SDL_GetDisplayForWindow(window);

        public bool TryGetDisplaySizeInPoints(uint display, out int width, out int height)
        {
            var mode = (SDL_DisplayMode*)SDL_GetCurrentDisplayMode(display);
            (width, height) = mode == null ? (0, 0) : (mode->w, mode->h);

            return mode != null;
        }

        public void OverrideHint(string name, string value) => SDL_SetHintWithPriority(name, value, SDL_HintPriority.SDL_HINT_OVERRIDE);
        public string GetHint(string name) => SDL_GetHint(name);
        public void DisableScreenSaver() => SDL_DisableScreenSaver();
        public void EnableScreenSaver() => SDL_EnableScreenSaver();
        public void HideCursor() => SDL_HideCursor();
        public void ShowCursor() => SDL_ShowCursor();
        public void StartTextInput(IntPtr window) => SDL_StartTextInput(window);

        public void ShowError(string title, string text, IntPtr window)
        {
            if (!GpuDeviceLost.NobodyWatches) // the exception itself is told all the same
            {
                SDL_ShowSimpleMessageBox(SDL_MessageBoxFlags.SDL_MESSAGEBOX_ERROR, title, text, window);
            }
        }

        public string GetError() => SDL_GetError();
    }
}
