// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using ClassicUO.Graphics.Gles;
using ClassicUO.Host;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Host;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>The host on a recorded window system and a recorded OpenGL. On this PC's driver: <see cref="EsDeviceTests"/>.</summary>
    public sealed unsafe class GlesHostTests
    {
        internal sealed class System_ : IGlWindowSystem
        {
            public const int Window = 5, Context = 6;
            public FakeGl Gl = new(); // of the context that is made next, and of the one that was made last
            public int NextContext = Context;
            public readonly List<IntPtr> Destroyed = new();
            public readonly List<string> Calls = new();
            public string Version = "OpenGL ES 3.0 test", Fails;
            public int? Depth = 24, Stencil = 8;
            public bool EncodesSrgb { get; set; }
            public int Interval;
            public int? Forced; // what the driver does, whatever it is told
            public bool IntervalRefused, SwapFails;
            public string Extensions = "GL_OES_other GL_KHR_robustness", Error = "the reason";
            public bool NoticesRefused;
            public Exception Throws; // out of CreateContext
            public int Strategy = (int)ClassicUO.Graphics.Gles.Gl.LOSE_CONTEXT_ON_RESET; // of a context that was asked to have notices
            public readonly List<bool> AskedForNotices = new();

            private bool Do(string call)
            {
                Calls.Add(call);

                return Fails != call;
            }

            public void SetAttributes() => Do("attributes");
            public void ResetAttributes() => Do("reset attributes");
            public IntPtr CreateHiddenWindow(int width, int height) => Do("window") ? Window : IntPtr.Zero;
            public void DestroyWindow(IntPtr window) => Do("destroy window");

            public IntPtr CreateContext(IntPtr window, bool lossNotices)
            {
                AskedForNotices.Add(lossNotices);

                if (Throws != null)
                {
                    throw Throws;
                }

                Gl.ResetStrategy = lossNotices ? Strategy : 0x8261; // NO_RESET_NOTIFICATION

                return Do("context") && !(lossNotices && NoticesRefused) ? NextContext : IntPtr.Zero;
            }

            public void DestroyContext(IntPtr context)
            {
                Destroyed.Add(context);
                Do("destroy context");
            }

            public IntPtr GetProc(string name)
            {
                (_version, _extensions) = (Version, Extensions);

                return name == "glGetString" ? (IntPtr)(delegate* unmanaged<uint, byte*>)&GetString : Gl.Find(name);
            }

            [ThreadStatic] private static string _version, _extensions;

            [UnmanagedCallersOnly]
            private static byte* GetString(uint name) => (byte*)Marshal.StringToCoTaskMemUTF8(name == 0x1F02 ? _version : name == 0x1F03 ? _extensions : name == 0x1F00 ? "Vendor" : "Card");

            public int? DepthBits => Depth;
            public int? StencilBits => Stencil;

            public bool SetSwapInterval(int interval)
            {
                Calls.Add($"interval {interval}");
                Interval = Forced ?? (IntervalRefused ? Interval : interval);

                return !IntervalRefused;
            }

            public bool GetSwapInterval(out int interval)
            {
                interval = Interval;

                return true;
            }

            public bool Swap(IntPtr window)
            {
                if (Gl.Record)
                {
                    Gl.Calls.Add("swap"); // among the draws and reads
                }

                return Do("swap") && !SwapFails;
            }
            string IGlWindowSystem.Error => Error;
            public void ClearError() => Cleared++;
            public int Cleared;
            public int DisplayCount => 2;
            public string DisplayName(int index) => $"display {index}";
        }

        private readonly System_ _system = new();
        private readonly List<string> _log = new();

        private GlesHost Start(bool vsync = false)
        {
            var host = new GlesHost(_system, vsync, _log.Add);
            Assert.Equal((ulong)SDL3.SDL.SDL_WindowFlags.SDL_WINDOW_OPENGL, host.PrepareWindow());
            host.BindWindow(System_.Window);
            host.CreateDevice(System_.Window, 800, 480, null);

            return host;
        }

        [Fact]
        public void TheProbe_MakesEverythingOnce_AndTakesItBack()
        {
            Assert.True(GlesHost.TryProbe(_system, out string driver, out string reason), reason);
            Assert.Equal("Vendor Card, OpenGL ES 3.0 test", driver);
            AssertNothingIsLeft();
        }

        [Theory]
        [InlineData("no window")]
        [InlineData("no context")]
        [InlineData("another version")]
        [InlineData("depth")]
        [InlineData("stencil")]
        [InlineData("sRGB")]
        [InlineData("a function")]
        [InlineData("a shader")]
        public void TheFailedAttempt_LeavesNoWindow(string what)
        {
            switch (what)
            {
                case "no window": _system.Fails = "window"; break;
                case "no context": _system.Fails = "context"; break;
                case "another version": _system.Version = "4.6 desktop"; break;
                case "depth": _system.Depth = 16; break;
                case "stencil": _system.Stencil = 0; break;
                case "sRGB": _system.EncodesSrgb = true; break;
                case "a function": _system.Gl.Missing = "glDrawElements"; break;
                case "a shader": _system.Gl.RefusesPrograms = true; break;
            }

            Assert.False(GlesHost.TryProbe(_system, out string driver, out string reason));
            Assert.False(string.IsNullOrWhiteSpace(reason));
            Assert.Equal(what is "no window" or "no context", driver == "");
            AssertNothingIsLeft();
        }

        [Theory]
        [InlineData(0xFF808080u, false)] // 128: kept as written
        [InlineData(0xFFBCBCBCu, true)] // 188: changed to sRGB
        [InlineData(0xFF000000u, false)] // nothing of a hidden window: not refused
        public void AnSrgbBackBuffer_IsToldByThePixel(uint pixel, bool encodes) => Assert.Equal(encodes, SdlGlWindowSystem.ReadsAsSrgb(pixel));

        private void AssertNothingIsLeft()
        {
            Assert.Equal(Made("window"), Made("destroy window"));
            Assert.Equal(Made("context"), Made("destroy context"));
            Assert.True(_system.Calls.LastIndexOf("attributes") < _system.Calls.IndexOf("reset attributes"));
            Assert.Equal(0, _system.Gl.Left);

            if (Made("context") == 1)
            {
                Assert.True(_system.Calls.IndexOf("destroy context") < _system.Calls.IndexOf("destroy window"));
            }

            int Made(string call) => _system.Fails == call ? 0 : _system.Calls.Count(c => c == call);
        }

        [Theory]
        [InlineData("window")]
        [InlineData("context")]
        [InlineData("device")] // the context is made, the device on it is not
        public void ARefusalAfterTheProbe_GoesOnWithFna_WithoutAnyHint(string refused)
        {
            var sdl = new RecordedSdl { FailuresLeft = refused == "window" ? 1 : 0 };
            _system.Fails = refused == "context" ? "context" : null;
            _system.Gl.Missing = refused == "device" ? "glDrawElements" : null;
            var fna = new FnaHost(new FakeFnaHostDevice(), false, false);
            var reasons = new List<string>();
            var host = new SdlGameHost(null, sdl, () => new GlesHost(_system, false, null), false, startAgain: (driver, reason) =>
            {
                Assert.Equal(refused == "device" ? "Vendor Card, OpenGL ES 3.0 test" : "", driver);
                reasons.Add(reason);
                sdl.Calls.Add("again");

                return fna;
            });

            Assert.Same(fna, host.Graphics);
            Assert.Contains(refused == "device" ? "glDrawElements" : "the reason", Assert.Single(reasons));
            Assert.Equal("reset attributes", _system.Calls[^1]);
            Assert.DoesNotContain(sdl.Calls, c => c.StartsWith("hint"));
            string[] made = sdl.Calls.Where(c => c.StartsWith("create") || c.StartsWith("destroy") || c == "again").ToArray();
            Assert.Equal(0, _system.Gl.Left);
            string[] expected = refused != "window" ? new[] { "create 800x480", "destroy 77", "again", "create 800x480" } : new[] { "create 800x480", "again", "create 800x480" };
            Assert.Equal(expected, made);
        }

        // no refusal, so nothing else is tried, but nobody has them any more
        [Fact]
        public void AnyOtherFailure_LeavesNoWindowAndNoHost()
        {
            var sdl = new RecordedSdl();
            _system.Throws = new ArgumentOutOfRangeException();
            Assert.Throws<ArgumentOutOfRangeException>(() => new SdlGameHost(null, sdl, () => new GlesHost(_system, false, null), false, startAgain: (_, _) => throw new InvalidOperationException("tried again")));
            Assert.Equal("reset attributes", _system.Calls[^1]);
            Assert.Equal(new[] { "create 800x480", "destroy 77" }, sdl.Calls.Where(c => c.StartsWith("create") || c.StartsWith("destroy")));
        }

        [Fact]
        public void ZeroSize_IsNotResized()
        {
            using GlesHost host = Start();
            int resets = 0;
            host.Reset += () => resets++;
            Assert.Throws<ArgumentOutOfRangeException>(() => host.Resize(0, 480));
            Assert.Throws<ArgumentOutOfRangeException>(() => host.Resize(800, 0));
            Assert.Equal((800, 480, 0), (host.BackBufferWidth, host.BackBufferHeight, resets));
            host.Resize(1000, 700);
            Assert.Equal((1000, 700, 1), (host.BackBufferWidth, host.BackBufferHeight, resets));
            Assert.Equal((1000, 700), (host.RequestedWidth, host.RequestedHeight));
            Assert.Equal(new Rectangle(0, 0, 1000, 700), host.Gfx.TargetBounds);
            host.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
            Assert.Equal(new Rectangle(0, 0, 1000, 700), host.Gfx.Viewport);
        }

        [Fact]
        public void VSync_On_Off_AndUnsupported()
        {
            using (GlesHost host = Start(vsync: true))
            {
                Assert.Equal((true, true, PresentModeKind.Vsync), (host.VSync, host.VSyncInForce, host.PresentMode));
                host.SetMailbox(true, true);
                Assert.Equal(PresentModeKind.Vsync, host.PresentMode);
                host.SetVSync(false);
                host.SetVSync(false);
                Assert.Equal((false, false, PresentModeKind.Immediate), (host.VSync, host.VSyncInForce, host.PresentMode));
                Assert.Equal(new[] { "interval 1", "interval 0" }, _system.Calls.Where(c => c.StartsWith("interval")));
                Assert.Empty(_log);

                _system.IntervalRefused = true;
                host.SetVSync(true);
                Assert.Equal((true, false, PresentModeKind.Immediate), (host.VSync, host.VSyncInForce, host.PresentMode));
                Assert.Contains("vsync on is not possible", Assert.Single(_log));
            }

            // the user forces it in the driver's own settings
            _log.Clear();
            (_system.IntervalRefused, _system.Forced) = (false, 1);
            using GlesHost forced = Start(vsync: false);
            Assert.Equal((false, true, PresentModeKind.Vsync), (forced.VSync, forced.VSyncInForce, forced.PresentMode));
            Assert.Contains("vsync off is not possible", Assert.Single(_log));
        }

        [Fact]
        public void Present_Swaps_AndLogsAFailureOnce()
        {
            using GlesHost host = Start();
            Assert.True(host.BeginFrame());
            host.Present();
            Assert.Empty(_log);
            _system.SwapFails = true;
            host.Present();
            host.Present();
            Assert.Contains("could not present: the reason", Assert.Single(_log));
            Assert.Equal(3, _system.Calls.Count(c => c == "swap"));
        }

        [Fact]
        public void AnotherDisplay_NeedsNoReset()
        {
            using GlesHost host = Start();
            Assert.Equal(DisplayMove.Same, host.CheckDisplay(1, 2));
            Assert.Equal(DisplayMove.Unknown, host.CheckDisplay(-1, 2));
        }

        // ---- the driver's limit ----

        [Fact]
        public void AWindowBiggerThanTheLimit_IsDrawnSmallerAndStretched()
        {
            var whole = new Rectangle(0, 0, 4096, 2304); // the full-size view: the UI's size
            RenderGeometry g = RenderGeometry.Compute(5120, 2880, 5120, 2880, 1f, whole, 4096);
            Assert.True(g.Limited);
            Assert.Equal((4096, 2304), (g.UiWidth, g.UiHeight)); // both axes by the same factor
            Assert.Equal((g.UiWidth, g.UiHeight), (g.WorldWidth, g.WorldHeight));
            Assert.Equal(g.BackBufferBounds, g.WorldOnScreen);
            Assert.False(g.IntegerScale); // so it is filtered
            Assert.Equal(new Point(4095, 2303), g.WindowToUi(5119, 2879)); // the mouse follows
            Assert.Equal(g, g.WithViewport(whole));

            var device = new RecordingGfxDevice { MaxSize = 4096 };
            using var targets = new RenderTargets();
            targets.EnsureSizes(device, g);
            Assert.Equal(4096, targets.UiRenderTarget.Width);
            Assert.Equal(4096, targets.WorldRenderTarget.Width);
        }

        [Fact]
        public void AWindowWithinTheLimit_IsAsBefore()
        {
            var viewport = new Rectangle(10, 20, 1900, 1000);

            foreach (float scale in new[] { 0.5f, 1f, 1.25f, 2f })
            {
                RenderGeometry a = RenderGeometry.Compute(2560, 1440, 2560, 1440, scale, viewport), b = RenderGeometry.Compute(2560, 1440, 2560, 1440, scale, viewport, 16384);
                Assert.False(b.Limited);
                Assert.Equal(new Point(RenderGeometry.UiUnits(2560, scale), RenderGeometry.UiUnits(1440, scale)), RenderGeometry.UiSize(2560, 1440, scale, 16384));
                Assert.Equal((a.UiWidth, a.UiHeight, a.ScaleX, a.ScaleY, a.WorldOnScreen, a.Viewport), (b.UiWidth, b.UiHeight, b.ScaleX, b.ScaleY, b.WorldOnScreen, b.Viewport));
            }
        }

        [Fact]
        public void AtlasPages_FitTheLimit()
        {
            var device = new RecordingGfxDevice { MaxSize = 2048 };
            using var atlas = new TextureAtlas(device, 4096, 4096, GfxFormat.Rgba8);
            GfxTexture page = atlas.AddSprite(new uint[64 * 64], 64, 64, out _);
            Assert.Equal((2048, 2048), (page.Width, page.Height));
            Assert.Equal(2048L * 2048 * 4, atlas.PageBytes);
        }
    }
}
