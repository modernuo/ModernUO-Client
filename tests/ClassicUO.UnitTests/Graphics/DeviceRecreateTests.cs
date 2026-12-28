// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using ClassicUO.Graphics;
using ClassicUO.Graphics.SdlGpu;
using ClassicUO.Host;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Host;
using Microsoft.Xna.Framework;
using Xunit;
using static SDL3.SDL;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>device_recreate in the backend: the host, its device and all that it made go on with another native device. The losses are
    /// made up in <see cref="FakeSdlGpu"/>, as in <see cref="SdlGpuLostTests"/>.</summary>
    public sealed class DeviceRecreateTests
    {
        private const int Window = 5, Next = 6;
        private static readonly GfxClear Black = new(new Vector4(0, 0, 0, 1));

        private readonly FakeSdlGpu _gpu = new() { RecordsDraws = true };
        private readonly List<string> _log = new();

        private SdlGpuHost Start(string other = null, string driver = "vulkan")
        {
            var host = new SdlGpuHost(_gpu, driver, true, false, _log.Add, (stream, _, _, pixels) => stream.Write(pixels)) { OtherDriver = other };
            host.PrepareWindow();
            host.BindWindow(Window);
            host.CreateDevice(Window, 64, 32, null);
            host.EndStart();

            return host;
        }

        // "submit": one that SDL refused; "reset": the driver was reset, and SDL's text names it
        private void Lose(SdlGpuHost host, string how = "submit")
        {
            (_gpu.FailSubmits, _gpu.Reason) = (true, how == "reset" ? "vkQueueSubmit VK_ERROR_DEVICE_LOST" : "fake reason");
            Frame(host);
            Assert.True(host.Gfx.IsLost);
            Assert.True(_gpu.Lost);
        }

        private static void Frame(SdlGpuHost host)
        {
            host.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, Black);
            host.Present();
        }

        private static void Recreated(SdlGpuHost host, int window = Next, bool other = false, Func<GfxHost, string> more = null)
        {
            Assert.True(host.Recreate(window, other, null, more, out string reason), reason);
            Assert.Null(reason);
        }

        private void Draw(GfxDevice device, GfxTexture art, GfxBuffer quads, GfxBuffer indices, GfxTarget into = null)
        {
            device.BeginPass(into, GfxLoad.Clear, GfxLoad.Clear, Black);
            device.SetPipeline(GfxProgram.Hue, GfxBlend.AlphaBlend, GfxDepth.Off, 0);
            device.SetUniforms(new GfxUniforms { ViewportSize = new Vector2(64, 32) });
            for (int slot = 0; slot < 3; slot++) device.Bind(slot, art, GfxSampler.PointClamp);
            device.DrawIndexed(quads, indices, 0, 6);
        }

        [Theory]
        [InlineData("submit")]
        [InlineData("reset")]
        public void EveryLiveObject_GetsANewHandle(string how)
        {
            SdlGpuHost host = Start();
            GfxDevice device = host.Gfx;
            GfxTexture art = device.CreateTexture(4, 4, GfxFormat.Rgba8), map = device.CreateTexture(4, 4, GfxFormat.Bgr565);
            GfxTarget target = device.CreateTarget(16, 8, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            GfxBuffer quads = device.CreateBuffer(GfxBufferKind.QuadVertices, 48 * 4, true), indices = device.CreateBuffer(GfxBufferKind.Indices16, 12, false);
            Assert.False(art.HasContent || map.HasContent || target.HasContent || quads.HasContent || indices.HasContent);
            var pixels = new byte[64];
            device.Update(art, new Rectangle(0, 0, 4, 4), pixels);
            device.Update(map, new Rectangle(0, 0, 4, 4), new byte[32]);
            device.Write(quads, 0, new byte[48 * 4], GfxWrite.Discard);
            device.Write(indices, 0, new byte[12], GfxWrite.Discard);
            Draw(device, art, quads, indices, target);
            Assert.True(art.HasContent && map.HasContent && target.HasContent && quads.HasContent && indices.HasContent);
            Lose(host, how);
            Recreated(host);

            Assert.Same(device, host.Gfx);
            Assert.False(device.IsLost);
            Assert.Null(device.LostReason);
            Assert.Equal([art, map, target], device.LiveTextures.OrderBy(t => t.Width).ThenBy(t => t == map));
            Assert.Equal([indices, quads], device.LiveBuffers.OrderBy(b => b.SizeInBytes));
            Assert.DoesNotContain(device.LiveTextures, t => t.HasContent);
            Assert.DoesNotContain(device.LiveBuffers, b => b.HasContent);

            // all of it works, the static buffer takes its content once more
            device.Update(art, new Rectangle(0, 0, 4, 4), Enumerable.Repeat((byte)7, 64).ToArray());
            device.Update(map, new Rectangle(0, 0, 4, 4), new byte[32]);
            Assert.True(device.Write(quads, 0, new byte[48 * 4], GfxWrite.Discard));
            Assert.True(device.Write(indices, 0, Enumerable.Repeat((byte)3, 12).ToArray(), GfxWrite.Discard));
            Assert.Throws<InvalidOperationException>(() => device.Write(indices, 0, new byte[12], GfxWrite.Discard));
            Draw(device, art, quads, indices, target);
            Draw(device, target, quads, indices);
            _gpu.Shown = null;
            host.Present();
            _gpu.Finish();
            Assert.False(host.PresentFailed);
            Assert.NotNull(_gpu.Shown);
            Assert.Equal(3, _gpu.Draws[^1].Indices[0]);
            art.Dispose();
            quads.Dispose();
            host.Dispose();
            Assert.Empty(_gpu.Errors);
            Assert.Empty(_gpu.AfterLoss);
            Assert.Equal(0, _gpu.Alive); // the new device ends as any other
        }

        [Fact]
        public void ADisposedObject_IsNotMadeAgain()
        {
            SdlGpuHost host = Start();
            GfxTexture before = host.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8), after = host.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8);
            GfxTarget target = host.Gfx.CreateTarget(4, 4, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            GfxBuffer buffer = host.Gfx.CreateBuffer(GfxBufferKind.Indices16, 12, true);
            before.Dispose();
            Lose(host);
            after.Dispose(); // while there is no device
            target.Dispose();
            buffer.Dispose();
            Assert.Empty(host.Gfx.LiveTextures);
            Assert.Empty(host.Gfx.LiveBuffers);
            GfxTexture made = host.Gfx.CreateTexture(8, 8, GfxFormat.Rgba8); // this one has never had a handle
            Recreated(host);
            Assert.Same(made, Assert.Single(host.Gfx.LiveTextures));
            host.Gfx.Update(made, new Rectangle(0, 0, 1, 1), new byte[4]);
            host.Dispose();
            Assert.Empty(_gpu.Errors);
            Assert.Equal(0, _gpu.Alive);
        }

        [Fact]
        public void Losses_GoesUpOnce()
        {
            SdlGpuHost host = Start();
            int resets = 0;
            host.Reset += () => resets++;
            (int losses, int counted, int forgets) = (host.Gfx.Losses, host.Gfx.Resets, host.Gfx.Forgets);
            Assert.Equal(0, losses);
            Lose(host);
            Assert.Equal(0, host.Gfx.Losses);
            _gpu.NoDeviceWith.Add("vulkan");
            Assert.False(host.Recreate(Next, false, null, null, out _));
            Assert.Equal((0, counted, 0), (host.Gfx.Losses, host.Gfx.Resets, resets));
            _gpu.NoDeviceWith.Clear();
            Recreated(host);
            Assert.Equal((1, counted + 1, 1), (host.Gfx.Losses, host.Gfx.Resets, resets));
            Assert.NotEqual(forgets, host.Gfx.Forgets); // the batcher sets all its state again
            Frame(host);
            Assert.Equal(1, host.Gfx.Losses);
        }

        // GpuDeviceLost reads SDL's text after each present: the old one would be the next loss
        [Fact]
        public void TheTextOfTheLoss_IsGone()
        {
            SdlGpuHost host = Start();
            Lose(host, "reset");
            Assert.Contains("DEVICE_LOST", _gpu.Error);
            Recreated(host, more: _ =>
            {
                _gpu.HasDevice("none", 0); // leaves a text

                return null;
            });
            Assert.Empty(_gpu.Error);
        }

        [Theory]
        [InlineData("submit")]
        [InlineData("reset")]
        public void TheOldDevice_IsLeftAlone_WhenItCouldHang(string how)
        {
            SdlGpuHost host = Start();
            IntPtr old = host.Device;
            host.Gfx.CreateTexture(1024, 1024, GfxFormat.Rgba8);
            Lose(host, how);
            _gpu.Take();
            Recreated(host);
            Assert.NotEqual(old, host.Device);
            Assert.Contains(old, _gpu.Abandoned);
            Assert.Equal(Window, Assert.Single(_gpu.AbandonedWindows)); // still claimed
            Assert.Equal(Next, Assert.Single(_gpu.Windows).Key);
            Assert.DoesNotContain(_gpu.Take(), c => c.StartsWith("destroy") || c.StartsWith("release") || c == "idle");
            string line = Assert.Single(_log, l => l.Contains("new device"));
            Assert.Contains("vulkan (Card)", line);
            host.Dispose();
            Assert.DoesNotContain(_gpu.Take(), c => c == $"release window {Window}");
            Assert.Empty(_gpu.AfterLoss);
        }

        // the loss came with a pass, uploads and the window's texture open, and a clear that was not begun
        [Fact]
        public void TheRestOfTheLostFrame_DoesNotReachTheNewDevice()
        {
            SdlGpuHost host = Start();
            GfxDevice device = host.Gfx;
            GfxTexture art = device.CreateTexture(4, 4, GfxFormat.Rgba8);
            GfxTarget target = device.CreateTarget(16, 8, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            GfxBuffer quads = device.CreateBuffer(GfxBufferKind.QuadVertices, 48 * 4, true), indices = device.CreateBuffer(GfxBufferKind.Indices16, 12, true);
            device.Write(quads, 0, new byte[48 * 4], GfxWrite.Discard);
            device.Write(indices, 0, new byte[12], GfxWrite.Discard);
            Draw(device, art, quads, indices);
            device.Update(art, new Rectangle(0, 0, 4, 4), new byte[64]);
            device.BeginPass(target, GfxLoad.Clear, GfxLoad.Clear, Black);
            device.NoteLoss("the renderer's reason");
            _gpu.Lost = true;
            _gpu.Take();
            Recreated(host);
            Assert.DoesNotContain(_gpu.Take(), c => c.StartsWith("draw") || c == "swapchain");
            Frame(host);
            Frame(host);
            Assert.False(device.IsLost);
            Assert.False(host.PresentFailed);
            Assert.Empty(_gpu.Errors);
            Assert.Empty(_gpu.AfterLoss);
        }

        // ---- a try that fails ----

        [Theory]
        [InlineData("device")]
        [InlineData("claim")]
        [InlineData("format")]
        [InlineData("memory")]
        [InlineData("buffer")]
        [InlineData("back buffer")]
        [InlineData("more")]
        public void ARefusedDevice_IsLetGo_AndChangesNothing(string what)
        {
            SdlGpuHost host = Start();
            GfxTexture map = host.Gfx.CreateTexture(300, 4, GfxFormat.Bgr565);
            GfxTarget target = host.Gfx.CreateTarget(16, 8, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            GfxBuffer buffer = host.Gfx.CreateBuffer(GfxBufferKind.Indices16, 120_000, true);
            Lose(host);
            IntPtr old = host.Device;
            string lost = host.Gfx.LostReason;
            Refuse(true);
            Assert.False(host.Recreate(Next, false, null, what == "more" ? _ => "no world" : null, out string reason));
            Assert.False(string.IsNullOrEmpty(reason));
            if (what == "more") Assert.Equal("no world", reason);
            if (what == "format") Assert.Contains("Bgr565", reason);
            Assert.True(host.Gfx.IsLost);
            Assert.Equal((old, 0), (host.Device, host.Gfx.Losses));
            Assert.False(host.HoldsWindow); // so the window can go
            Assert.Empty(_gpu.Error); // GpuDeviceLost reads it

            if (what != "device")
            {
                Assert.Equal(0, _gpu.Alive); // the abandoned one is not among these
                Assert.Empty(_gpu.Windows);
            }

            Refuse(false);
            Recreated(host, Next + 1);
            Assert.Equal(1, host.Gfx.Losses);
            Assert.Equal(3, host.Gfx.LiveTextures.Count + host.Gfx.LiveBuffers.Count);
            Frame(host);
            host.Dispose();
            Assert.Empty(_gpu.Errors);
            Assert.Empty(_gpu.AfterLoss);

            void Refuse(bool refuse)
            {
                _gpu.Reason = "fake reason";
                if (what == "device") _gpu.FailDevice = refuse;
                if (what == "claim") _gpu.FailClaim = refuse;
                if (what == "memory") _gpu.NoMemoryFor = info => refuse && info.width == 300;
                if (what == "back buffer") _gpu.NoMemoryFor = info => refuse && info.width == 64;
                if (what == "buffer") _gpu.NoBufferFor = bytes => refuse && bytes == 120_000;

                if (what == "format")
                {
                    if (refuse) _gpu.Unsupported.Add(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B5G6R5_UNORM);
                    else _gpu.Unsupported.Clear();
                }
            }
        }

        // a format that nobody has a texture of is no reason to refuse
        [Fact]
        public void AFormatThatIsNotInUse_MayBeMissing()
        {
            SdlGpuHost host = Start();
            host.Gfx.CreateTexture(4, 4, GfxFormat.Bgr565).Dispose();
            Lose(host);
            _gpu.Unsupported.Add(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B5G6R5_UNORM);
            Recreated(host);
            Assert.False(host.Gfx.Supports(GfxFormat.Bgr565, false));
        }

        /// <summary>Direct3D 12, by its documentation: no other device while a removed one is held. The text names a loss, and the
        /// window was never claimed.</summary>
        [Fact]
        public void ADeviceThatIsRefusedAsLost_DoesNotHoldTheWindow()
        {
            SdlGpuHost host = Start("vulkan", "direct3d12");
            Lose(host, "reset");
            _gpu.NoDeviceWith.Add("direct3d12");
            _gpu.Reason = "D3D12CreateDevice (0x887A0005)";
            Assert.False(host.Recreate(Next, false, null, null, out string reason));
            Assert.Contains("0x887A0005", reason);
            Assert.False(host.HoldsWindow);
            _gpu.Reason = "fake reason";
            Recreated(host, other: true);
            Assert.Equal("vulkan", host.SdlGpuBackend);
            Assert.True(host.HasOtherDriver);
        }

        // lost again before it was ready: that one stays too, with its window
        [Theory]
        [InlineData(true)]
        [InlineData(false)] // the caller may have things on it, so it is not let go either
        public void ADeviceThatIsLostWhileItIsMade_KeepsItsWindow(bool named)
        {
            SdlGpuHost host = Start();
            Lose(host);
            Assert.False(host.Recreate(Next, false, null, next =>
            {
                if (named) next.Gfx.NoteLoss("the world's reason");
                else Lose((SdlGpuHost)next);

                return null;
            }, out string reason));
            Assert.Contains(named ? "the world's reason" : "a submit failed", reason);
            Assert.True(host.HoldsWindow);
            Assert.True(host.Gfx.IsLost);
            _gpu.Lost = true;
            Recreated(host, Next + 1);
            Assert.Equal([Window, Next], _gpu.AbandonedWindows);
            Assert.Empty(_gpu.AfterLoss);
        }

        [Fact]
        public void EachNativeDevice_IsTold_AlsoARefusedOne()
        {
            SdlGpuHost host = Start();
            int made = 0;
            Lose(host);
            _gpu.FailDevice = true;
            Assert.False(host.Recreate(Next, false, () => made++, null, out _));
            Assert.Equal(0, made);
            _gpu.FailDevice = false;
            Assert.False(host.Recreate(Next, false, () => made++, _ => "no world", out _));
            Assert.Equal(1, made);
            Assert.True(host.Recreate(Next, false, () => made++, null, out _));
            Assert.Equal(2, made);
        }

        // whatever ends a try: nothing of it is in the objects that stay, and at the end no old handle goes to the new device
        [Theory]
        [InlineData("pipeline", false)]
        [InlineData("texture", false)]
        [InlineData("buffer", false)]
        [InlineData("more", false)]
        [InlineData("buffer", true)]
        [InlineData("more", true)]
        public void AnExceptionInATry_LeavesTheDeviceLost(string where, bool ofTheProgram)
        {
            Exception thrown = ofTheProgram ? new NullReferenceException("a fault") : new OutOfMemoryException("no memory");
            SdlGpuHost host = Start();
            GfxTexture art = host.Gfx.CreateTexture(300, 4, GfxFormat.Rgba8);
            host.Gfx.Update(art, new Rectangle(0, 0, 1, 1), new byte[4]);
            GfxBuffer buffer = host.Gfx.CreateBuffer(GfxBufferKind.Indices16, 120_000, true);
            Lose(host);
            (IntPtr old, string lost, long memory) = (host.Device, host.Gfx.LostReason, host.MemoryHeld);
            if (where == "pipeline") _gpu.NoPipelineFor = _ => throw thrown;
            if (where == "texture") _gpu.NoMemoryFor = info => info.width == 300 ? throw thrown : false;
            if (where == "buffer") _gpu.NoBufferFor = bytes => bytes == 120_000 ? throw thrown : false;
            string reason = null;
            Exception seen = Xunit.Record.Exception(() => Assert.False(host.Recreate(Next, false, null, where == "more" ? _ => throw thrown : null, out reason)));
            Assert.Equal((ofTheProgram ? thrown : null, ofTheProgram ? null : "no memory"), (seen, reason));
            Assert.Equal((true, lost, old, memory, 0), (host.Gfx.IsLost, host.Gfx.LostReason, host.Device, host.MemoryHeld, host.Gfx.Losses));
            Assert.True(art.HasContent); // the list of contents changes with the device
            if (!ofTheProgram) Assert.Equal(0, _gpu.Alive);
            _gpu.Take();
            art.Dispose();
            buffer.Dispose();
            Frame(host);
            host.Dispose();
            Assert.Empty(_gpu.Take());
            Assert.Empty(_gpu.Errors);
        }

        [Fact]
        public void ARefusedDevice_DoesNotShowInTheOldOne()
        {
            SdlGpuHost host = Start();
            GfxTexture map = host.Gfx.CreateTexture(4, 4, GfxFormat.Bgr565);
            host.Gfx.Update(map, new Rectangle(0, 0, 4, 4), new byte[32]);
            Lose(host);
            string lost = host.Gfx.LostReason;
            _gpu.Unsupported.Add(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B5G6R5_UNORM);
            Assert.False(host.Recreate(Next, false, null, null, out _));
            Assert.True(host.Gfx.Supports(GfxFormat.Bgr565, false));
            Assert.True(map.HasContent);
            Assert.Equal(lost, host.Gfx.LostReason);
        }

        // while it is made only its caller sees it
        [Fact]
        public void TheNewDevice_IsTakenInOneStep()
        {
            SdlGpuHost host = Start();
            IntPtr old = host.Device;
            Lose(host);
            GfxHost seen = null;
            Recreated(host, more: next =>
            {
                seen = next;
                Assert.NotEqual(old, next.SdlGpuDevice);
                Assert.False(next.Gfx.IsLost);
                Assert.Equal((old, true, 0), (host.Device, host.Gfx.IsLost, host.Gfx.Losses));

                return null;
            });
            Assert.Equal(seen.SdlGpuDevice, host.Device);
            seen.Gfx.NoteLoss("the world's reason"); // what the world of the GPU renderer keeps
            Assert.Equal((true, "the world's reason"), (host.Gfx.IsLost, host.Gfx.LostReason));
        }

        [Fact]
        public void TheMemory_IsThatOfTheNativeDevice()
        {
            SdlGpuHost host = Start();
            long start = host.MemoryHeld;
            host.Gfx.CreateTexture(1024, 1024, GfxFormat.Rgba8);
            Assert.Equal(start + (4 << 20), host.MemoryHeld);
            Lose(host);
            host.Gfx.CreateTexture(1024, 1024, GfxFormat.Rgba8); // has none
            host.Gfx.CreateBuffer(GfxBufferKind.Indices16, 120_000, true);
            Assert.Equal(start + (4 << 20), host.MemoryHeld);
            Assert.False(host.Recreate(Next, false, null, next =>
            {
                next.Gfx.NoteLoss("test");

                return null;
            }, out string reason));
            Assert.Contains("keeps at least 16 MiB", reason); // the ring of uploads, and both textures
        }

        [Fact]
        public void TheMemory_OfARefusedDevice_IsWithoutWhatItDidNotMake()
        {
            SdlGpuHost host = Start();
            host.Gfx.CreateBuffer(GfxBufferKind.QuadVertices, 48 << 20, true);
            Lose(host);
            _gpu.NoBufferFor = bytes => bytes == 48 << 20;
            _gpu.Reason = "VK_ERROR_DEVICE_LOST";
            Assert.False(host.Recreate(Next, false, null, null, out string reason));
            Assert.Contains("keeps at least 8 MiB", reason);
        }

        // ---- the window ----

        [Fact]
        public void TheWindow_ChangesOnlyWithTheDevice()
        {
            var sdl = new RecordedSdl();
            SdlGpuHost host = null;
            using var game = new SdlGameHost(null, sdl, () => host = new SdlGpuHost(_gpu, "vulkan", true, false, _log.Add), false);
            host.CreateDevice(game.Window.Handle, 64, 32, null);
            Lose(host);
            sdl.Fails = true;
            Assert.False(game.RecreateGraphics(false, null, null, out string reason));
            Assert.Contains("the reason", reason);
            Assert.True(host.CanRecreate);
            sdl.Fails = false;
            _gpu.FailDevice = true;
            sdl.Calls.Clear();
            Assert.False(game.RecreateGraphics(false, null, null, out _));
            Assert.Equal(["create 800x480", "destroy 78"], sdl.Calls);
            Assert.Equal(RecordedSdl.Handle, game.Window.Handle);
            _gpu.FailDevice = false;
            sdl.Calls.Clear();
            Assert.False(game.RecreateGraphics(false, null, next =>
            {
                next.Gfx.NoteLoss("test");

                return null;
            }, out _));
            Assert.Equal(["create 800x480"], sdl.Calls); // the lost device has that window
            _gpu.Lost = true;
            Assert.True(game.RecreateGraphics(false, null, null, out _));
            Assert.Equal(80, game.Window.Handle);
            Assert.Equal(80, Assert.Single(_gpu.Windows).Key);
        }

        // ---- the drivers ----

        [Fact]
        public void TheOtherDriver_IsTakenWhenAskedFor_AndTheTwoChangePlaces()
        {
            SdlGpuHost host = Start("direct3d12");
            Lose(host);
            Recreated(host, 10);
            Assert.Equal("vulkan", host.SdlGpuBackend);
            Lose(host);
            _gpu.Formats = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL;
            Recreated(host, 11, other: true);
            Assert.Equal("direct3d12", host.SdlGpuBackend);
            Lose(host);
            _gpu.Formats = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV;
            Recreated(host, 12, other: true);
            Assert.Equal("vulkan", host.SdlGpuBackend);
        }

        [Fact]
        public void WithoutAnotherDriver_TheSameIsTakenAgain()
        {
            SdlGpuHost host = Start();
            Lose(host);
            Assert.False(host.HasOtherDriver);
            Recreated(host, other: true);
            Assert.Equal("vulkan", host.SdlGpuBackend);
        }

        // force_driver 2 is Vulkan alone; macOS and Linux have one driver
        [Theory]
        [InlineData(0, true, false, "direct3d12", "vulkan")]
        [InlineData(0, true, true, "vulkan", "direct3d12")]
        [InlineData(2, true, false, "vulkan", null)]
        [InlineData(2, true, true, "vulkan", null)]
        [InlineData(0, false, false, "vulkan", null)]
        public void TheOtherDriver_ComesFromTheStepsOfTheStart(int force, bool windows, bool gpuWorld, string first, string other)
        {
            BackendStep[] steps = RendererSelection.Steps(GraphicsBackend.SdlGpu, (byte)force, windows, false, gpuWorld);
            Assert.Equal(first, steps[0].Driver);
            Assert.Equal(other, RendererSelection.OtherDriver(steps, steps[0]));
            if (other != null) Assert.Equal(first, RendererSelection.OtherDriver(steps, steps[1]));
        }

        // ---- the batcher ----

        [Fact]
        public void TheBatcher_WritesItsIndicesAgain()
        {
            SdlGpuHost host = Start();
            var batcher = new UltimaBatcher2D(host.Gfx);
            GfxTexture art = host.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8);
            batcher.SetHueTables(art, art);
            Sprite();
            byte[] indices = _gpu.Draws[^1].Indices;
            Lose(host);
            Recreated(host);
            Sprite();
            Assert.Equal(indices, _gpu.Draws[^1].Indices);
            Sprite(); // and only once: a second write would throw
            Assert.Empty(_gpu.Errors);

            void Sprite()
            {
                host.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, Black);
                batcher.Begin();
                batcher.Draw(art, new Rectangle(0, 0, 8, 8), Vector3.UnitZ, 0f);
                batcher.End();
                host.Present();
                _gpu.Finish();
            }
        }
    }
}
