// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ClassicUO.Graphics;
using ClassicUO.Graphics.SdlGpu;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using Xunit;
using static SDL3.SDL;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary><see cref="SdlGpuHost"/> on <see cref="FakeSdlGpu"/>. On this PC's drivers: <see cref="SdlGpuDriverTests"/>.</summary>
    public sealed class SdlGpuHostTests : IDisposable
    {
        private const int Window = 5;
        private readonly FakeSdlGpu _gpu = new();
        private readonly List<string> _log = new();
        private SdlGpuHost _host;

        public void Dispose()
        {
            _host?.Dispose();
            Assert.Empty(_gpu.Errors);
            Assert.Equal(0, _gpu.Alive);
        }

        private SdlGpuHost Make(string driver = "vulkan", bool vsync = true, bool mailbox = false, bool copies = false) => _host = new SdlGpuHost(_gpu, driver, vsync, mailbox, _log.Add,
            (stream, _, _, pixels) => stream.Write(pixels)) { AlwaysCopies = copies };

        private SdlGpuHost Start(string driver = "vulkan", bool vsync = true, bool mailbox = false, bool copies = false)
        {
            Make(driver, vsync, mailbox, copies);
            _host.PrepareWindow();
            _host.BindWindow(Window);
            _host.CreateDevice(Window, 64, 32, null);

            return _host;
        }

        private void Frame(in Vector4 colour = default)
        {
            Assert.True(_host.BeginFrame());
            _host.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(colour));
            _host.Present();
        }

        private string[] Modes() => _gpu.Take().Where(c => c.StartsWith("present mode")).ToArray();

        // ---- the start ----

        [Theory]
        [InlineData("vulkan")]
        [InlineData("direct3d12")]
        [InlineData("metal")]
        public void TheDriver_IsAnArgument_NotAVariable(string driver)
        {
            Start(driver);

            Assert.Equal(new[] { $"device {driver}", $"claim {Window}" }, _gpu.Take().Take(2));
            Assert.Equal($"SDL_GPU {driver}", _host.DriverName);
            Assert.Equal("Card", _host.AdapterName);
            Assert.NotEqual(IntPtr.Zero, _host.Device);
            const SDL_GPUShaderFormat Ours = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV | SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL | SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXBC | SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL;
            Assert.Equal(Ours, _gpu.Asked);
            Assert.False(_gpu.Debug); // in a Debug build too
        }

        // without a flag SDL makes every window on macOS for OpenGL, and loads that
        [Theory]
        [InlineData("vulkan", (SDL_WindowFlags)0)]
        [InlineData("direct3d12", (SDL_WindowFlags)0)]
        [InlineData("metal", SDL_WindowFlags.SDL_WINDOW_METAL)]
        public void TheWindow_IsMadeForMetal_OnlyWithMetal(string driver, SDL_WindowFlags flags) => Assert.Equal((ulong)flags, Make(driver).PrepareWindow());

        [Theory]
        [InlineData("no device")]
        [InlineData("another driver")]
        [InlineData("no window")]
        [InlineData("no shaders")]
        [InlineData("no memory")]
        [InlineData("no pipeline")]
        public void ARefusal_IsToldByBindWindow_AndLeavesNothing(string what)
        {
            switch (what)
            {
                case "no device": _gpu.FailDevice = true; break;
                case "another driver": _gpu.GivesDriver = "vulkan"; break;
                case "no window": _gpu.FailClaim = true; break;
                case "no shaders": _gpu.Formats = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_METALLIB; _gpu.NoPipelineFor = _ => true; break;
                case "no memory": _gpu.FailTransferBuffers = true; break;
                case "no pipeline": _gpu.NoPipelineFor = _ => true; break;
            }

            Make("direct3d12");
            var error = Assert.Throws<InvalidOperationException>(() => _host.BindWindow(Window));
            Assert.False(string.IsNullOrWhiteSpace(error.Message));
            Assert.False(_host.HasDevice);
            // the client names both in its refusal
            Assert.Equal(what is "no device" or "another driver" ? null : "Card", _host.AdapterName);
            int cleared = _gpu.ErrorsCleared;
            _host.Dispose();
            Assert.True(_gpu.ErrorsCleared > cleared); // the next backend's presents would take SDL's text for theirs
            Assert.Equal(0, _gpu.Alive);
            Assert.Empty(_gpu.Windows);
        }

        [Fact]
        public void TheProbe_AsksForWhatIsDrawnWith()
        {
            _gpu.Formats = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXBC; // a chip without shader model 6
            Assert.True(SdlGpuHost.TryProbe(_gpu, "direct3d12", false, out string reason), reason);
            Assert.Null(reason);
            Assert.False(SdlGpuHost.TryProbe(_gpu, "direct3d12", true, out reason));
            Assert.Contains("direct3d12", reason);
            Assert.Contains(_gpu.Reason, reason);
            Assert.Equal(0, _gpu.Alive);
        }

        [Fact]
        public void TheProbe_OnMetal_AsksForItsShaders()
        {
            _gpu.Formats = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL; // all that Metal takes, but for METALLIB
            Assert.True(SdlGpuHost.TryProbe(_gpu, "metal", true, out string reason), reason);
        }

        // while the client can still start with another backend
        [Fact]
        public void TheFullBackBuffer_IsMadeByBindWindow()
        {
            _gpu.WindowPixels = (100, 50);
            _gpu.NoMemoryFor = info => info.width == 100;
            Make();
            Assert.Throws<InvalidOperationException>(() => _host.BindWindow(Window));
        }

        [Fact]
        public void AnotherSizeAtTheStart_WithoutMemory_KeepsThatOfTheWindow()
        {
            _gpu.NoMemoryFor = info => info.width == 100;
            Make();
            _host.BindWindow(Window);
            Assert.NotNull(_host.CreateDevice(Window, 100, 50, null));
            Assert.Equal((64, 32, 100, 50), (_host.BackBufferWidth, _host.BackBufferHeight, _host.RequestedWidth, _host.RequestedHeight));
            Assert.Single(_log);
            Frame();
        }

        // ---- presenting ----

        [Fact]
        public void AFrame_IsDrawn_ThenAcquiresTheWindowLate_ThenIsCopied()
        {
            Start(copies: true);
            _gpu.WindowPixels = (100, 50); // another size than the back buffer: scaled with the nearest filter
            _gpu.Take();
            Frame(new Vector4(1, 0, 0, 1));

            // the copy and the submit in full, but the texture's number; of the others the kind
            Assert.Equal(new[] { "acquire", "pass", "end", "swapchain", "blit:texture 64x32 to 100x50 NEAREST", "submit:drawing, present" },
                _gpu.Take().Select(c => c.StartsWith("blit") || c.StartsWith("submit") ? Regex.Replace(c, @"texture\d+", "texture") : c.Split(' ')[0].Split(':')[0]));
            Assert.Equal(100 * 50 * 4, _gpu.Shown.Length);
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, _gpu.Shown[^4..]);
            Assert.True(_host.KeepsBackBuffer);
        }

        [Theory]
        [InlineData(false, false, SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_IMMEDIATE, PresentModeKind.Immediate)]
        [InlineData(false, true, SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_IMMEDIATE, PresentModeKind.Immediate)]
        [InlineData(true, false, SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_VSYNC, PresentModeKind.Vsync)]
        [InlineData(true, true, SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_MAILBOX, PresentModeKind.Mailbox)]
        public void PresentMode_IsTheOneSet(bool vsync, bool mailbox, SDL_GPUPresentMode mode, PresentModeKind kind)
        {
            Start(vsync: vsync, mailbox: mailbox);
            Assert.Equal((mode, kind, vsync, vsync), (_gpu.Windows[Window], _host.PresentMode, _host.VSync, _host.VSyncInForce));

            // the same through the options, from the other setting
            _host.SetVSync(!vsync);
            _host.SetMailbox(!mailbox, true);
            Assert.NotEqual(mode, _gpu.Windows[Window]);
            _host.SetMailbox(mailbox, true);
            _host.SetVSync(vsync);
            Assert.Equal((mode, kind), (_gpu.Windows[Window], _host.PresentMode));
            Assert.Empty(_log);
        }

        [Fact]
        public void PresentMode_IsSentOnlyWhenItChanges()
        {
            Start();
            Assert.Empty(Modes()); // SDL claims a window with vsync
            _host.SetVSync(true);
            _host.SetMailbox(false, true);
            _host.Resize(80, 40);
            Assert.Empty(Modes());
            _host.SetMailbox(true, false); // waits for the next reset
            Assert.Empty(Modes());
            Assert.Equal(PresentModeKind.Vsync, _host.PresentMode);
            _host.Resize(90, 40);
            Assert.Equal(new[] { "present mode MAILBOX" }, Modes());
            _host.SetVSync(false);
            _gpu.Take();
            _host.SetMailbox(false, true); // no matter without vsync
            Assert.Empty(Modes());
        }

        [Fact]
        public void Mailbox_Unsupported_IsVsync()
        {
            _gpu.NoPresentMode.Add(SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_MAILBOX);
            Start(mailbox: true);
            Assert.Equal(PresentModeKind.Vsync, _host.PresentMode);
            Assert.True(_host.VSyncInForce);
        }

        [Fact]
        public void Immediate_Unsupported_IsVsync_AndIsSaid()
        {
            _gpu.NoPresentMode.Add(SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_IMMEDIATE);
            Start(vsync: false);
            Assert.Equal((PresentModeKind.Vsync, false, true), (_host.PresentMode, _host.VSync, _host.VSyncInForce));
            _host.Resize(80, 40);
            Assert.Single(_log);
        }

        [Fact]
        public void ARefusedPresentMode_LeavesTheOldOne()
        {
            Start();
            _gpu.FailPresentMode = true;
            _host.SetVSync(false);
            Assert.Equal((PresentModeKind.Vsync, false, true), (_host.PresentMode, _host.VSync, _host.VSyncInForce));
            Assert.Contains(_gpu.Reason, Assert.Single(_log));
            Frame();
        }

        // SDL's Direct3D 12 driver then has no swapchain, though it answers true to the old mode, and its Vulkan driver has stored
        // the new mode
        [Fact]
        public void AFailedPresentMode_ClaimsTheWindowAgain_AndIsAskedForAgainOnlyByThePlayer()
        {
            Start(mailbox: true);
            _gpu.FailPresentMode = true;
            _gpu.Take();
            _host.SetVSync(false);
            Assert.Equal(new[] { "present mode IMMEDIATE", $"release window {Window}", $"claim {Window}" }, _gpu.Take());
            Assert.Equal((SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_VSYNC, PresentModeKind.Vsync), (_gpu.Windows[Window], _host.PresentMode));
            _host.Resize(80, 40);
            _host.Resize(90, 40);
            Assert.Empty(Modes());
            Assert.Single(_log);
            Frame(new Vector4(0, 0, 1, 1));
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, _gpu.Shown[..4]);

            _host.SetVSync(true);
            Assert.Equal(new[] { "present mode MAILBOX" }, Modes());
            Assert.Equal(2, _log.Count);
            _gpu.FailPresentMode = false;
            _host.SetVSync(false);
            Assert.Equal(new[] { "present mode IMMEDIATE" }, Modes());
            Assert.Equal(PresentModeKind.Immediate, _host.PresentMode);
        }

        // SDL itself waits when it makes the swapchain again; we add no wait and no new texture, and lose no drawing
        [Fact]
        public void ChangingVsync_DoesNotStopTheGpu()
        {
            Start();
            Frame();
            _host.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(new Vector4(0, 1, 0, 1)));
            _gpu.Take();
            _host.SetVSync(false);
            Assert.Equal(new[] { "present mode IMMEDIATE" }, _gpu.Take());
            _host.Present();
            Assert.Equal(new byte[] { 0, 255, 0, 255 }, _gpu.Shown[..4]);
        }

        [Fact]
        public void NoSwapchainTexture_DropsTheFrame_WithoutAnError()
        {
            Start();
            _gpu.Minimised = true;
            _gpu.InFlight = 1;
            GfxBuffer buffer = _host.Gfx.CreateBuffer(GfxBufferKind.QuadVertices, 480, true);
            _gpu.MostUncleaned = 0;

            for (int i = 0; i < 100; i++)
            {
                _host.Gfx.Write(buffer, 0, new byte[480], GfxWrite.Discard);
                Frame(new Vector4(0, 0, 1, 1));
            }

            Assert.DoesNotContain(_gpu.Take(), c => c.StartsWith("blit") || c.Contains("present") || c == "wait" || c == "idle");
            Assert.Null(_gpu.Shown);
            Assert.Empty(_log);
            Assert.InRange(_gpu.MostUncleaned, 1, 6);

            _gpu.Minimised = false;
            _gpu.InFlight = 0;
            Frame(new Vector4(0, 0, 1, 1));
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, _gpu.Shown[..4]);
        }

        // SDL's Vulkan driver gives none, and no error, when the surface is lost
        [Fact]
        public void AVisibleWindowWithoutATexture_HasNotShownTheFrame()
        {
            Start();
            _gpu.NoTexture = true;
            Frame(new Vector4(0, 0, 1, 1));
            Assert.True(_host.PresentFailed);
            _gpu.NoTexture = false;
            _gpu.Minimised = true;
            Frame(new Vector4(0, 0, 1, 1));
            Assert.False(_host.PresentFailed);
            _gpu.Minimised = false;
            Frame(new Vector4(0, 0, 1, 1));
            Assert.False(_host.PresentFailed);
            Assert.Empty(_log);
        }

        [Fact]
        public void AFailedFrame_IsSaidOnce_AndTheNextOnesGoOn()
        {
            Start();
            _gpu.FailSwapchain = true;
            Frame();
            Frame();
            Assert.Contains(_gpu.Reason, Assert.Single(_log));
            Assert.Null(_gpu.Shown);
            _gpu.FailSwapchain = false;
            Frame();
            Assert.NotNull(_gpu.Shown);
        }

        // ---- without the window: loading, or drawing into targets only ----

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void SubmitsThatNeverAskForTheWindow_CollectNoMemory(bool uploads)
        {
            Start();
            var device = (SdlGpuGfxDevice)_host.Gfx;
            GfxBuffer buffer = device.CreateBuffer(GfxBufferKind.QuadVertices, 480, true);
            GfxTarget target = device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            _gpu.InFlight = 1;
            _gpu.MostUncleaned = 0;

            for (int i = 0; i < 200; i++)
            {
                if (uploads) device.Write(buffer, 0, new byte[480], GfxWrite.Discard);
                device.BeginPass(target, GfxLoad.Clear, GfxLoad.Discard, default);
                Assert.True(device.Submit());
            }

            Assert.InRange(_gpu.MostUncleaned, 1, 12);
            var pixels = new byte[8 * 8 * 4];
            device.Write(buffer, 0, new byte[480], GfxWrite.Discard);
            Assert.True(device.ReadPixels(target, target.Bounds, pixels)); // the errors are looked at in Dispose
            Frame();
        }

        // ---- resizing ----

        [Fact]
        public void Resize_KeepsDrawing_WithoutAWait()
        {
            Start();
            int resets = 0;
            _host.Reset += () => resets++;
            _gpu.InFlight = 2;
            Frame();
            Frame();
            _gpu.Take();
            _host.Resize(100, 50);
            List<string> calls = _gpu.Take();
            Assert.DoesNotContain(calls, c => c == "wait" || c == "idle" || c.StartsWith("submit"));
            Assert.Equal(2, calls.Count(c => c.StartsWith("create:") && c.Contains("100x50")));
            Assert.Equal(2, calls.Count(c => c.StartsWith("release:")));
            Assert.Equal((100, 50, 100, 50, 1), (_host.BackBufferWidth, _host.BackBufferHeight, _host.RequestedWidth, _host.RequestedHeight, resets));
            Assert.Equal((new Rectangle(0, 0, 100, 50), new Rectangle(0, 0, 100, 50)), (_host.Gfx.TargetBounds, _host.Gfx.Viewport));

            Frame(new Vector4(1, 1, 0, 1));
            _gpu.Finish();
            Assert.Equal(new byte[] { 255, 255, 0, 255 }, _gpu.Shown[^4..]);
            var pixels = new byte[100 * 50 * 4];
            Assert.True(_host.Gfx.ReadPixels(null, new Rectangle(0, 0, 100, 50), pixels));
            Assert.Equal(new byte[] { 255, 255, 0, 255 }, pixels[^4..]);
        }

        [Fact]
        public void Resize_InAPass_GoesOnInTheNewBackBuffer()
        {
            Start();
            var device = (SdlGpuGfxDevice)_host.Gfx;
            device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(new Vector4(1, 0, 1, 1)));
            _host.Resize(20, 10); // the clear still waits
            _host.Present();
            Assert.Equal(new byte[] { 255, 0, 255, 255 }, _gpu.Shown[..4]);

            device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
            device.Pass();
            _host.Resize(30, 10); // the open pass ends
            _gpu.Take();
            device.Pass();
            Assert.Contains(_gpu.Take(), c => c.StartsWith("pass:") && c.Contains("DONT_CARE") && c.Contains("DONT_CARE/DONT_CARE"));
            _host.Present();

            // a target that is current stays it
            GfxTarget target = device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            device.BeginPass(target, GfxLoad.Clear, GfxLoad.Discard, default);
            _host.Resize(40, 10);
            Assert.Equal((target.Bounds, target.Bounds), (device.TargetBounds, device.Viewport));
        }

        [Fact]
        public void AResizeWithoutMemory_KeepsTheOldBackBuffer()
        {
            Start();
            _gpu.NoMemoryFor = info => info.width == 100;
            _host.Resize(100, 50);
            _host.Resize(100, 50);
            Assert.Equal((64, 32, 100, 50), (_host.BackBufferWidth, _host.BackBufferHeight, _host.RequestedWidth, _host.RequestedHeight));
            Assert.Single(_log);
            Frame();
            _gpu.NoMemoryFor = _ => false;
            _host.Resize(100, 50);
            Assert.Equal(100, _host.BackBufferWidth);
        }

        [Theory]
        [InlineData(0, 32)]
        [InlineData(64, 0)]
        [InlineData(-1, 32)]
        public void ZeroSize_IsNotResized(int width, int height)
        {
            Start();
            _host.Reset += () => Assert.Fail("a reset");
            _gpu.Take();
            Assert.Throws<ArgumentOutOfRangeException>(() => _host.Resize(width, height));
            Assert.Empty(_gpu.Take());
            Assert.Equal((64, 32, 64, 32), (_host.BackBufferWidth, _host.BackBufferHeight, _host.RequestedWidth, _host.RequestedHeight));
            Frame();
        }

        [Fact]
        public void AnotherDisplay_NeedsNoReset()
        {
            Start();
            _host.Reset += () => Assert.Fail("a reset");
            _gpu.Take();
            Assert.Equal((2, "display 1"), (_host.DisplayCount, _host.DisplayName(1)));
            Assert.Equal(DisplayMove.Same, _host.CheckDisplay(0, 2));
            Assert.Equal(DisplayMove.Same, _host.CheckDisplay(1, 2));
            Assert.Equal(DisplayMove.Unknown, _host.CheckDisplay(-1, 2));
            _host.MoveToDisplay(1);
            Assert.Empty(_gpu.Take());
        }

        // ---- the end ----

        [Fact]
        public void Dispose_ReleasesTheWindowFirst()
        {
            Start(copies: true);
            _gpu.InFlight = 2;
            Frame();
            Frame();
            _host.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default); // recorded, and never sent
            ((SdlGpuGfxDevice)_host.Gfx).Pass();
            _gpu.Take();
            _host.Dispose();
            _host.Dispose();

            string[] calls = _gpu.Take().Where(c => c is "cancel" or "destroy device" || c.StartsWith("release")).ToArray();
            Assert.Equal(new[] { "cancel", $"release window {Window}" }, calls[..2]);
            Assert.StartsWith("release:", calls[2]);
            Assert.Equal("destroy device", calls[^1]);
            Assert.Single(calls, "destroy device");
            Assert.False(_host.HasDevice);
            Assert.Null(_host.DriverName);
        }

        // SDL refuses to cancel such a command buffer (SDL_gpu.c, SDL_CancelGPUCommandBuffer)
        [Fact]
        public void Dispose_SubmitsWhatHasTheWindowsTexture()
        {
            Start();
            var device = (SdlGpuGfxDevice)_host.Gfx;
            Assert.NotEqual(IntPtr.Zero, device.AcquireWindow(out uint width, out uint height));
            Assert.Equal((64u, 32u), (width, height));
            _gpu.Take();
            _host.Dispose();
            Assert.Equal(new[] { "pass:window CLEAR", "end", "submit:drawing, present", $"release window {Window}" }, _gpu.Take().Take(4));
        }

        // ---- the screenshot ----

        [Fact]
        public void SaveBackBuffer_WritesWhatIsShown()
        {
            string folder = Directory.CreateTempSubdirectory().FullName;
            string before = Path.Combine(folder, "before"), after = Path.Combine(folder, "after"), none = Path.Combine(folder, "none");
            Start(copies: true);
            _host.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(new Vector4(1, 0, 1, 1)));
            _host.SaveBackBuffer(before);
            _host.Present();
            _host.SaveBackBuffer(after);
            Assert.Equal(64 * 32 * 4, _gpu.Shown.Length);
            Assert.Equal(_gpu.Shown, File.ReadAllBytes(before));
            Assert.Equal(_gpu.Shown, File.ReadAllBytes(after));

            _gpu.FailTransferBuffers = true;
            _host.SaveBackBuffer(none);
            Assert.False(File.Exists(none));
            Assert.Single(_log);
            Directory.Delete(folder, true);
        }

#if CUO_DEVTOOLS
        [Fact]
        public void APipelineBuiltDuringPlay_IsInTheLog()
        {
            Start();
            GfxDevice device = _host.Gfx;
            GfxBuffer vertices = device.CreateBuffer(GfxBufferKind.QuadVertices, 192, true), indices = device.CreateBuffer(GfxBufferKind.Indices16, 12, false);
            device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
            device.SetPipeline(GfxProgram.Hue, GfxBlend.LightBake, GfxDepth.Read, 0);
            device.SetUniforms(default);
            for (int slot = 0; slot < 3; slot++) device.Bind(slot, null, GfxSampler.PointClamp);
            device.DrawIndexed(vertices, indices, 0, 6);
            Assert.Contains("LightBake", Assert.Single(_log));
            _host.Present();
        }
#endif

        [Fact]
        public void SteadyFrames_AllocateNothing()
        {
            var host = new SdlGpuHost(new SilentSdlGpu(), "vulkan", true, false);
            host.BindWindow(Window);
            GfxDevice device = host.CreateDevice(Window, 64, 32, null);
            AllocationAssert.Zero(() =>
            {
                device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
                host.Present();
            }, operationsPerBatch: 20);
        }
    }
}
