// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Host;
using static SDL3.SDL;

namespace ClassicUO.UnitTests.Host
{
    /// <summary>SDL's window calls written down, with any pixel density.</summary>
    internal sealed class RecordedSdl : ISdlWindowApi
    {
        public const int Handle = 77;
        public List<string> Calls = new();
        public float Density = 1, Content = 1;
        public bool HasHighDpi = true, Fails;
        public int FailuresLeft; // the first windows are refused
        public SDL_WindowFlags Asked, Flags, NextFlags; // of the first window, and of those after it
        public (int W, int H) Minimum;
        private int _windows;
        public (int W, int H) Points;
        public (int X, int Y) Place = (100, 50);
        public uint Display = 3;

        public IntPtr CreateWindow(string title, int pointWidth, int pointHeight, SDL_WindowFlags flags)
        {
            Calls.Add($"create {pointWidth}x{pointHeight}");
            Asked = flags;

            if (_windows != 0)
            {
                NextFlags = flags;

                return Fails ? IntPtr.Zero : Handle + _windows++;
            }

            Flags = HasHighDpi ? flags : flags & ~SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY;
            Points = (pointWidth, pointHeight);

            return Fails || FailuresLeft-- > 0 ? IntPtr.Zero : Handle + _windows++;
        }

        public void DestroyWindow(IntPtr window) => Calls.Add($"destroy {window}");
        public void ShowWindow(IntPtr window) => Calls.Add("show" + Of(window));
        public void HideWindow(IntPtr window) => Calls.Add("hide" + Of(window));
        public void MaximizeWindow(IntPtr window) => Calls.Add("maximise" + Of(window));
        public void MinimizeWindow(IntPtr window) => Calls.Add("minimise" + Of(window));

        public void RestoreWindow(IntPtr window)
        {
            Calls.Add("restore" + Of(window));
            if (Normal is { } normal) (Place, Points) = normal;
        }

        /// <summary>Where a maximised window goes when it is restored.</summary>
        public ((int X, int Y) Place, (int W, int H) Points)? Normal;

        // the first window has no name in Calls
        private static string Of(IntPtr window) => window == Handle ? "" : $" {window}";

        public SDL_WindowFlags GetFlags(IntPtr window) => window == Handle ? Flags : NextFlags;
        public void GetMinimumSize(IntPtr window, out int width, out int height) => (width, height) = Minimum;
        public void SetMinimumSize(IntPtr window, int width, int height) => Calls.Add($"minimum {width}x{height}{Of(window)}");
        public void GetPosition(IntPtr window, out int x, out int y) => (x, y) = Place;
        public void GetSizeInPoints(IntPtr window, out int width, out int height) => (width, height) = Points;

        // as SDL on Wayland, where the fractional densities are: half away from zero
        public void GetSizeInPixels(IntPtr window, out int width, out int height) => (width, height) = (Pixels(Points.W), Pixels(Points.H));

        private int Pixels(int points) => (int)Math.Round((double)points * Density, MidpointRounding.AwayFromZero);

        public void SetSizeInPoints(IntPtr window, int width, int height)
        {
            Calls.Add($"size {width}x{height}{Of(window)}");
            Points = (width, height);
            Display = 9; // a larger window can lie mostly on the next display
        }

        public void SetPosition(IntPtr window, int x, int y) => Calls.Add($"position {x:x} {y:x}{Of(window)}");
        public uint GetDisplay(IntPtr window) => Display;

        public bool TryGetDisplaySizeInPoints(uint display, out int width, out int height)
        {
            (width, height) = (1512, 982);

            return true;
        }

        public void SetTitle(IntPtr window, string title) => Calls.Add($"title {title}");

        public void SetResizable(IntPtr window, bool resizable)
        {
            Calls.Add($"resizable {resizable}");
            Flags = resizable ? Flags | SDL_WindowFlags.SDL_WINDOW_RESIZABLE : Flags & ~SDL_WindowFlags.SDL_WINDOW_RESIZABLE;
        }

        public void OverrideHint(string name, string value) => Calls.Add($"hint {name} {value ?? "none"}");
        public string Hint;
        public string GetHint(string name) => Hint;
        public int IdsAsked;

        public uint GetId(IntPtr window)
        {
            IdsAsked++;

            return (uint)window;
        }
        public void DisableScreenSaver() => Calls.Add("no screensaver");
        public void HideCursor() => Calls.Add("no cursor");
        public void EnableScreenSaver() => Calls.Add("screensaver");
        public void ShowCursor() => Calls.Add("cursor");
        public void StartTextInput(IntPtr window) => Calls.Add($"text input {window}");
        public void ShowError(string title, string text, IntPtr window) => Calls.Add($"error {window} {title}: {text}");
        // measured, as SDL does it, from the rounded pixels; the display scale is the exact one, as on Wayland
        public float GetPixelDensity(IntPtr window) => Points.W > 0 ? Pixels(Points.W) / (float)Points.W : Density;
        public float GetDisplayScale(IntPtr window) => Density * Content;
        public string GetError() => "the reason";
    }
}
