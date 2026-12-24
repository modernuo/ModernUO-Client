// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Host;
using Microsoft.Xna.Framework;
using Xunit;
using static SDL3.SDL;

namespace ClassicUO.UnitTests.Host
{
    /// <summary>What our window asks of SDL, on a recorded SDL, which can have any pixel density. The real one is in <see
    /// cref="WindowParityTests"/>.</summary>
    public sealed class SdlHostWindowTests
    {
        private const int Handle = 77, Centred = 0x2FFF0000;

        private sealed class Sdl : ISdlWindowApi
        {
            public readonly List<string> Calls = new();
            public float Density = 1;
            public bool HasHighDpi = true, Fails;
            public SDL_WindowFlags Asked, Flags;
            public (int W, int H) Points;
            public (int X, int Y) Place = (100, 50);
            public uint Display = 3;

            public IntPtr CreateWindow(string title, int pointWidth, int pointHeight, SDL_WindowFlags flags)
            {
                Calls.Add($"create {pointWidth}x{pointHeight}");
                Asked = flags;
                Flags = HasHighDpi ? flags : flags & ~SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY;
                Points = (pointWidth, pointHeight);

                return Fails ? IntPtr.Zero : Handle;
            }

            public void DestroyWindow(IntPtr window) => Calls.Add($"destroy {window}");
            public void ShowWindow(IntPtr window) => Calls.Add("show");
            public SDL_WindowFlags GetFlags(IntPtr window) => Flags;
            public void GetPosition(IntPtr window, out int x, out int y) => (x, y) = Place;
            public void GetSizeInPoints(IntPtr window, out int width, out int height) => (width, height) = Points;

            // as SDL on Wayland, where the fractional densities are: half away from zero
            public void GetSizeInPixels(IntPtr window, out int width, out int height) => (width, height) = (Pixels(Points.W), Pixels(Points.H));

            private int Pixels(int points) => (int)Math.Round((double)points * Density, MidpointRounding.AwayFromZero);

            public void SetSizeInPoints(IntPtr window, int width, int height)
            {
                Calls.Add($"size {width}x{height}");
                Points = (width, height);
                Display = 9; // a larger window can lie mostly on the next display
            }

            public void SetPosition(IntPtr window, int x, int y) => Calls.Add($"position {x:x} {y:x}");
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

            public void OverrideHint(string name, string value) => Calls.Add($"hint {name} {value}");
            public void DisableScreenSaver() => Calls.Add("no screensaver");
            public void HideCursor() => Calls.Add("no cursor");
            public string GetError() => "the reason";
        }

        private static (SdlHostWindow, Sdl) Create(float density = 1, bool highDpi = false)
        {
            var sdl = new Sdl { Density = density };
            var window = new SdlHostWindow(sdl, 0, highDpi);
            sdl.Calls.Clear();

            return (window, sdl);
        }

        [Fact]
        public void Created_Hidden_800x480_With_The_Driver_Flags()
        {
            var sdl = new Sdl();

            var window = new SdlHostWindow(sdl, (ulong)SDL_WindowFlags.SDL_WINDOW_OPENGL, false);

            Assert.Equal(new[] { "create 800x480", "no screensaver", "no cursor" }, sdl.Calls);
            Assert.Equal(SDL_WindowFlags.SDL_WINDOW_HIDDEN | SDL_WindowFlags.SDL_WINDOW_INPUT_FOCUS | SDL_WindowFlags.SDL_WINDOW_MOUSE_FOCUS
                | SDL_WindowFlags.SDL_WINDOW_OPENGL, sdl.Asked);
            Assert.Equal(Handle, window.Handle);
        }

        [Fact]
        public void A_Refused_Window_Throws_With_Sdls_Reason()
        {
            var error = Assert.Throws<InvalidOperationException>(() => new SdlHostWindow(new Sdl { Fails = true }, 0, false));

            Assert.EndsWith("the reason", error.Message);
        }

        // the last case cannot happen with our SDL, which keeps the flag on every display: it only shows that HighDpi is read from
        // the window's flags and is not the constructor's argument
        [Theory]
        [InlineData(false, true, false)]
        [InlineData(true, true, true)]
        [InlineData(true, false, false)]
        public void High_Dpi_Is_Turned_Off_When_The_Window_Did_Not_Get_It(bool wanted, bool possible, bool expected)
        {
            var sdl = new Sdl { HasHighDpi = possible };

            var window = new SdlHostWindow(sdl, 0, wanted);

            Assert.Equal(wanted, (sdl.Asked & SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY) != 0);
            Assert.Equal(expected, window.HighDpi);
        }

        [Theory]
        [InlineData(1f, 1600, 900, "size 1600x900")]
        [InlineData(2f, 1602, 900, "size 801x450")]
        [InlineData(2f, 1603, 901, "size 801x450")] // cut off, as FNA does
        [InlineData(1.5f, 1500, 900, "size 1000x600")]
        [InlineData(1.25f, 1251, 900, "size 1000x720")] // 1001 points as pixels, on a window of 800: one point lost
        public void Request_Size_Converts_Pixels_To_Points_And_Centres(float density, int width, int height, string size)
        {
            var (window, sdl) = Create(density, highDpi: true);

            window.RequestSize(width, height);

            // on the display it was on before
            Assert.Equal(new[] { size, $"position {Centred | 3:x} {Centred | 3:x}" }, sdl.Calls);
        }

        [Theory]
        [InlineData(1f, 800, 480)]
        [InlineData(2f, 1600, 960)]
        [InlineData(1.5f, 1200, 720)]
        [InlineData(1.25f, 1000, 600)]
        public void Request_Of_The_Same_Size_Leaves_The_Window_Alone(float density, int width, int height)
        {
            var (window, sdl) = Create(density, highDpi: true);

            window.RequestSize(width, height);

            Assert.Empty(sdl.Calls);
        }

        // 1001 points are 1502 pixels at 1.5 and 1251 at 1.25: the window's own size must not change it by a rounding error
        [Theory]
        [InlineData(1.25f)]
        [InlineData(1.5f)]
        public void The_Windows_Own_Odd_Size_Leaves_It_Alone(float density)
        {
            var (window, sdl) = Create(density, highDpi: true);

            for (int points = 640; points < 3000; points++)
            {
                sdl.Points = (points, points - 160);
                window.GetBackBufferSize(out int width, out int height);
                window.RequestSize(width, height);
            }

            Assert.Empty(sdl.Calls);
        }

        [Fact]
        public void Request_Size_Without_A_Size_To_Compare_Takes_Pixels_As_Points()
        {
            var (window, sdl) = Create();
            sdl.Points = (0, 0);

            window.RequestSize(1000, 700);

            Assert.Equal("size 1000x700", sdl.Calls[0]);
        }

        [Fact]
        public void Request_Size_While_Fullscreen_Does_Nothing()
        {
            var (window, sdl) = Create();
            sdl.Flags |= SDL_WindowFlags.SDL_WINDOW_FULLSCREEN;

            window.RequestSize(1000, 700);

            Assert.Empty(sdl.Calls);
        }

        [Fact]
        public void Back_Buffer_Size_Is_In_Pixels_At_Scale_2()
        {
            var (window, _) = Create(2, highDpi: true);

            window.GetBackBufferSize(out int width, out int height);

            Assert.Equal((1600, 960), (width, height));
            Assert.Equal(new Rectangle(100, 50, 800, 480), window.ClientBounds); // points
        }

        [Fact]
        public void Client_Bounds_In_Fullscreen_Are_Those_Of_The_Display()
        {
            var (window, sdl) = Create();
            sdl.Flags |= SDL_WindowFlags.SDL_WINDOW_FULLSCREEN;

            Assert.Equal(new Rectangle(0, 0, 1512, 982), window.ClientBounds);
        }

        // FNA drops a resize without the focus or on a window that the user cannot resize
        [Theory]
        [InlineData(SDL_WindowFlags.SDL_WINDOW_RESIZABLE | SDL_WindowFlags.SDL_WINDOW_INPUT_FOCUS)]
        [InlineData(SDL_WindowFlags.SDL_WINDOW_RESIZABLE)]
        [InlineData((SDL_WindowFlags)0)]
        public void Every_Resize_Is_Passed_On_With_The_New_Size(SDL_WindowFlags flags)
        {
            var (window, sdl) = Create(2, highDpi: true);
            var seen = new List<(int, int)>();
            window.ClientSizeChanged += () =>
            {
                window.GetBackBufferSize(out int width, out int height);
                seen.Add((width, height));
            };
            sdl.Flags = flags;
            sdl.Points = (901, 561);

            window.Resized();

            Assert.Equal(new[] { (1802, 1122) }, seen);
            Assert.Empty(sdl.Calls);
        }

        [Fact]
        public void The_Title_Is_Set_When_It_Changes()
        {
            var (window, sdl) = Create();

            window.Title = "one";
            window.Title = "one";
            window.Title = "";

            Assert.Equal(new[] { "title one", "title " }, sdl.Calls);
            Assert.Equal("", window.Title);
            Assert.Throws<ArgumentNullException>(() => window.Title = null);
        }

        [Fact]
        public void Resizable_Is_What_Sdl_Says()
        {
            var (window, sdl) = Create();
            Assert.False(window.AllowUserResizing);

            window.AllowUserResizing = true;
            Assert.True(window.AllowUserResizing);

            window.AllowUserResizing = false;
            Assert.False(window.AllowUserResizing);
            Assert.Equal(new[] { "resizable True", "resizable False" }, sdl.Calls);
        }

        [Fact]
        public void Destroyed_Once_And_Not_Minimised_On_The_Way()
        {
            var (window, sdl) = Create();
            window.Show();

            window.Dispose();
            window.Dispose();

            Assert.Equal(new[] { "show", $"hint {SDL_HINT_VIDEO_MINIMIZE_ON_FOCUS_LOSS} 0", $"destroy {Handle}" }, sdl.Calls);
            Assert.Equal(IntPtr.Zero, window.Handle);
        }
    }
}
