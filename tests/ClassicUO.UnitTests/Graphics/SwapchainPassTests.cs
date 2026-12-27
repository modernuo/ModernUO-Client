// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClassicUO.Graphics;
using ClassicUO.Graphics.SdlGpu;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using Xunit;
using static SDL3.SDL;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>The back buffer of <see cref="SdlGpuHost"/> is the window's texture, or, where that cannot be, a texture that is
    /// copied to it. On this PC's drivers: <see cref="SdlGpuDriverTests"/>.</summary>
    public sealed class SwapchainPassTests : IDisposable
    {
        private const int Window = 5;
        private static readonly Vector4 Red = new(1, 0, 0, 1);
        private readonly FakeSdlGpu _gpu = new();
        private readonly List<string> _log = new();
        private SdlGpuHost _host;
        private SdlGpuGfxDevice _device;
        private GfxBuffer _vertices, _indices;

        public void Dispose()
        {
            _host?.Dispose();
            Assert.Empty(_gpu.Errors);
            Assert.Equal(0, _gpu.Alive);
        }

        private void Start(bool copies = false, string driver = "vulkan", bool vsync = true)
        {
            _host = new SdlGpuHost(_gpu, driver, vsync, false, _log.Add, (stream, _, _, pixels) => stream.Write(pixels)) { AlwaysCopies = copies };
            _host.BindWindow(Window);
            _device = (SdlGpuGfxDevice)_host.CreateDevice(Window, 64, 32, null);
            _vertices = _device.CreateBuffer(GfxBufferKind.QuadVertices, 192, true);
            _indices = _device.CreateBuffer(GfxBufferKind.Indices16, 12, false);
            Frame(default); // with the first uploads
            _gpu.Take();
        }

        private void Pass(GfxTarget target, in Vector4 colour) => _device.BeginPass(target, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(colour));

        private void Draw(GfxBlend blend = GfxBlend.AlphaBlend, GfxDepth depth = GfxDepth.Off)
        {
            _device.SetPipeline(GfxProgram.Hue, blend, depth, 0);
            _device.SetUniforms(default);
            for (int slot = 0; slot < 3; slot++) _device.Bind(slot, null, GfxSampler.PointClamp);
            _device.DrawIndexed(_vertices, _indices, 0, 6);
        }

        private void Frame(in Vector4 colour)
        {
            Assert.True(_host.BeginFrame());
            Pass(null, colour);
            Draw();
            _host.Present();
        }

        private string[] Kinds() => _gpu.Take().Select(c => c.StartsWith("pass") || c.StartsWith("submit") || c == "draw" ? c.Split(" texture")[0] : c.Split(' ')[0].Split(':')[0])
            .Where(c => c is "acquire" or "draw" or "end" or "swapchain" or "blit" || c.StartsWith("pass") || c.StartsWith("submit")).ToArray();

        // ---- the ways ----

        [Theory]
        [InlineData("vulkan")]
        [InlineData("direct3d12")]
        public void SameSize_DrawsStraight(string driver)
        {
            Start(driver: driver);
            GfxTarget target = _device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            _gpu.Take();
            Pass(target, default);
            Draw();
            Pass(null, Red);
            Assert.DoesNotContain("swapchain", _gpu.Take()); // nothing is drawn on it yet, so nothing waits
            Draw();
            Draw();
            _host.Present();

            Assert.Equal(new[] { "swapchain", "pass:window CLEAR", "draw", "draw", "end", "submit:drawing, present" }, Kinds());
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, _gpu.Shown[^4..]);
            Assert.False(_host.PresentFailed);
            Assert.False(_host.KeepsBackBuffer);
        }

        [Fact]
        public void AnotherSize_TakesTheCopy()
        {
            Start();
            _gpu.WindowPixels = (100, 50); // SDL follows the window before the client does
            Frame(Red);
            Assert.Equal(new[] { "acquire", "swapchain", "pass:texture1 CLEAR", "draw", "end", "blit", "submit:drawing, present" }, Kinds());
            Assert.Equal(100 * 50 * 4, _gpu.Shown.Length);

            _host.Resize(100, 50);
            _gpu.Take();
            Frame(Red);
            Assert.DoesNotContain("blit", Kinds());
        }

        [Fact]
        public void AScreenshotFrame_TakesTheCopy()
        {
            string folder = Directory.CreateTempSubdirectory().FullName, path = Path.Combine(folder, "shot");
            Start();
            _host.WillRead();
            Pass(null, Red);
            Draw();
            Assert.True(_host.SaveBackBuffer(path));
            Draw(); // the read has ended the pass and sent the drawing; the window's texture comes after it
            _host.Present();
            Assert.Equal(_gpu.Shown, File.ReadAllBytes(path));
            Assert.Single(_gpu.Take(), c => c.StartsWith("blit"));

            Frame(Red); // for that frame only
            Assert.DoesNotContain("blit", Kinds());
            Directory.Delete(folder, true);
        }

        // the window's texture cannot be read, and a submit would show the picture as it is
        [Fact]
        public void AReadThatWasNotAnnounced_Fails_AndTheFrameIsShown()
        {
            Start();
            GfxTarget target = _device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            var pixels = new byte[4];
            Pass(null, Red);
            Draw();
            Assert.False(_device.ReadPixels(null, new Rectangle(0, 0, 1, 1), pixels));
            Assert.False(_device.ReadPixels(target, new Rectangle(0, 0, 1, 1), pixels));
            Assert.DoesNotContain(_gpu.Take(), c => c.StartsWith("submit"));
            Draw();
            _host.Present();
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, _gpu.Shown[..4]);
            Assert.False(_device.ReadPixels(null, new Rectangle(0, 0, 1, 1), pixels)); // nor the frame before it
            Assert.True(_device.ReadPixels(target, new Rectangle(0, 0, 1, 1), pixels));

            // before the first draw there is nothing to lose: the frame takes the copy
            Pass(null, Red);
            Assert.True(_device.ReadPixels(null, new Rectangle(0, 0, 1, 1), pixels));
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, pixels);
            _host.Present();
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, _gpu.Shown[..4]);
        }

        [Fact]
        public void TheSwitch_CopiesEveryFrame()
        {
            Start(copies: true);
            Frame(Red);
            Assert.Equal(new[] { "acquire", "pass:texture1 CLEAR", "draw", "end", "swapchain", "blit", "submit:drawing, present" }, Kinds());
            Assert.True(_host.KeepsBackBuffer);
        }

        [Theory]
        [InlineData(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B8G8R8A8_UNORM)]
        [InlineData(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM)]
        public void TheWindowsFormat_HasItsPipelinesAtTheStart(SDL_GPUTextureFormat format)
        {
            _gpu.Window = format;
            Start();
            _log.Clear();
            int pipelines = _gpu.Pipelines.Count;

            foreach (GfxBlend blend in new[] { GfxBlend.AlphaBlend, GfxBlend.Opaque, GfxBlend.Multiply, GfxBlend.AltLights })
            {
                Pass(null, Red);
                Draw(blend);
            }

            _host.Present();
            Assert.Equal(pipelines, _gpu.Pipelines.Count);
            Assert.Contains("draw", Kinds()); // the fake checks that each pipeline has the format of the pass
            Assert.Empty(_log);
        }

        [Fact]
        public void AnotherFormatDuringPlay_TakesTheCopy()
        {
            Start();
            int pipelines = _gpu.Pipelines.Count;
            _gpu.Window = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R16G16B16A16_FLOAT;
            Frame(Red);
            Assert.Contains("blit", Kinds());
            Assert.Equal(pipelines, _gpu.Pipelines.Count);
            _gpu.Window = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B8G8R8A8_UNORM;
            Frame(Red);
            Assert.DoesNotContain("blit", Kinds());
        }

        [Fact]
        public void AFormatWithoutPipelines_AtTheStart_TakesTheCopy()
        {
            _gpu.Window = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R10G10B10A2_UNORM;
            Start();
            Frame(Red);
            Assert.Contains("blit", Kinds());
        }

        [Theory]
        [InlineData(true)] // minimised
        [InlineData(false)] // SDL fails
        public void ADroppedFrame_DrawsNothing_AndShowsNothing(bool minimised)
        {
            Start();
            Frame(Red);
            byte[] shown = _gpu.Shown;
            _gpu.Take();
            (_gpu.Minimised, _gpu.FailSwapchain) = (minimised, !minimised);
            GfxTarget target = _device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            Pass(target, Red);
            Draw();
            Pass(null, default);
            Draw();
            Draw();
            _host.Present();

            string[] calls = Kinds();
            Assert.Single(calls, "swapchain"); // one question a frame
            Assert.Single(calls, "draw"); // that on the target, which later frames may need
            Assert.DoesNotContain(calls, c => c == "blit" || c.Contains("window") || c.Contains("present"));
            Assert.Same(shown, _gpu.Shown);
            Assert.Equal(!minimised, _host.PresentFailed);

            (_gpu.Minimised, _gpu.FailSwapchain) = (false, false);
            Frame(new Vector4(0, 0, 1, 1));
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, _gpu.Shown[..4]);
            Assert.False(_host.PresentFailed);
        }

        [Fact]
        public void AScreenshotOfAMinimisedWindow_HasThePicture()
        {
            Start();
            _gpu.Minimised = true;
            _host.WillRead();
            Pass(null, Red);
            Draw();
            var pixel = new byte[4];
            Assert.True(_device.ReadPixels(null, new Rectangle(0, 0, 1, 1), pixel));
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, pixel);
            _host.Present();
        }

        [Fact]
        public void AFrameWithoutCommands_IsLost_AndTheNextIsShown()
        {
            Start();
            _gpu.FailAcquire = true;
            Frame(Red);
            Assert.True(_host.PresentFailed);
            _gpu.FailAcquire = false;
            Frame(Red);
            Assert.False(_host.PresentFailed);
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, _gpu.Shown[..4]);
        }

        // ---- the same picture ----

        [Fact]
        public void BothWays_GiveTheSamePicture()
        {
            byte[] straight = Picture(false);
            _host.Dispose();
            Assert.Equal(straight, Picture(true));

            byte[] Picture(bool copies)
            {
                Start(copies);
                Pass(null, new Vector4(0.25f, 0.5f, 0.75f, 1));
                Draw();
                _device.Clear(GfxClearParts.Depth, default); // the pass ends and begins again
                Draw();
                _host.Present();

                return _gpu.Shown;
            }
        }

        [Fact]
        public void APassThatEnds_GoesOnInTheWindow()
        {
            Start();
            Pass(null, Red);
            Draw();
            _device.Clear(GfxClearParts.Depth, default);
            Draw();
            Assert.NotEqual(IntPtr.Zero, _host.FrameCommands()); // the GPU renderer, which shares the command buffer
            _device.ForgetState();
            _device.SetScissor(GfxClip.None, default);
            Draw();
            _host.Present();
            Assert.Equal(new[] { "acquire", "swapchain", "pass:window CLEAR", "draw", "end", "pass:window LOAD", "draw", "end", "pass:window LOAD", "draw", "end", "submit:drawing, present" }, Kinds());
        }

        // GameScene says "the back buffer" to leave a target; its contents then go, so there is nothing to clear and to wait for
        [Fact]
        public void AClearThatNobodySees_IsLeftOut()
        {
            Start();
            GfxTarget target = _device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            _gpu.Take();
            _device.BeginPass(null, GfxLoad.Discard, GfxLoad.Clear, new GfxClear(Vector4.Zero));
            Pass(target, Red);
            Draw();
            Assert.Equal(new[] { "acquire", "pass:texture4 CLEAR", "draw" }, Kinds());
            Frame(Red);
        }

        // SDL's Direct3D 12 driver loses the device when a later command buffer draws into the texture of an earlier one
        [Fact]
        public void ASubmitWithoutAPresent_EndsTheUseOfTheWindowsTexture()
        {
            Start();

            for (int i = 0; i < 3; i++)
            {
                Pass(null, Red);
                Draw();
                Assert.True(_device.Submit());
                Assert.Equal(IntPtr.Zero, _device.WindowTexture);
            }

            Assert.Equal(3, _gpu.Take().Count(c => c == "swapchain"));
        }

        // ---- changes between and in frames ----

        [Fact]
        public void AResizeInTheMiddle_GoesOnInTheNewBackBuffer()
        {
            Start();
            Pass(null, Red);
            Draw();
            _host.Resize(100, 50);
            Pass(null, Red);
            Draw();
            _host.Present();
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, _gpu.Shown[^4..]);
        }

        // the new back buffer has no picture: neither way may show its bytes
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AResizeAfterTheLastDraw_ShowsNoUndrawnTexture(bool copies)
        {
            Start(copies);
            Pass(null, Red);
            Draw();
            _host.Resize(128, 64);
            _gpu.Take();
            _host.Present();
            Assert.DoesNotContain("blit", Kinds());
            Assert.DoesNotContain((byte)0xCD, _gpu.Shown);
            Assert.True(_host.PresentFailed); // so the client draws it again

            _gpu.WindowPixels = (128, 64);
            Frame(Red);
            Assert.False(_host.PresentFailed);
            Assert.Equal(128 * 64 * 4, _gpu.Shown.Length);
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, _gpu.Shown[^4..]);
        }

        // SDL shows the texture that the frame has got, also when nothing was written into it
        [Theory]
        [InlineData(false, false)] // another size
        [InlineData(true, false)] // a format without pipelines
        [InlineData(false, true)] // the end of the host instead of the present
        public void AWindowTextureWithoutAPicture_IsBlack(bool format, bool ends)
        {
            Start();

            if (format)
            {
                _gpu.Window = SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R16G16B16A16_FLOAT;
            }
            else
            {
                _gpu.WindowPixels = (128, 64);
            }

            Pass(null, Red);
            Draw();
            _host.Resize(128, 64);
            _gpu.Take();

            if (ends)
            {
                _host.Dispose();
                _gpu.Finish();
            }
            else
            {
                _host.Present();
                Assert.True(_host.PresentFailed); // it is drawn again
            }

            Assert.DoesNotContain("blit", Kinds());
            Assert.Equal(new byte[] { 0, 0, 0, 255 }, _gpu.Shown[..4]);
            Assert.Equal(new byte[] { 0, 0, 0, 255 }, _gpu.Shown[^4..]);
        }

        [Fact]
        public void APresentBeforeAnyDraw_ShowsNothing()
        {
            _host = new SdlGpuHost(_gpu, "vulkan", true, false, _log.Add, (stream, _, _, pixels) => stream.Write(pixels));
            _host.BindWindow(Window);
            _host.CreateDevice(Window, 64, 32, null);
            _host.Present();
            Assert.Null(_gpu.Shown);
            Assert.True(_host.PresentFailed);
        }

        // that is no picture either
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AClearOfDepthAlone_ShowsNoUndrawnTexture(bool copies)
        {
            Start(copies);
            _host.WillRead();
            Frame(Red);
            _host.Resize(128, 64);
            _gpu.WindowPixels = (128, 64);
            _device.BeginPass(null, GfxLoad.Discard, GfxLoad.Clear, new GfxClear(Vector4.Zero));
            _host.Present();
            Assert.DoesNotContain((byte)0xCD, _gpu.Shown);
            Assert.True(_host.PresentFailed);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void APassThatDiscardsTheColour_AndDrawsNone_EndsThePicture(bool copies)
        {
            Start(copies);
            Pass(null, Red);
            Draw();

            if (copies)
            {
                _host.Present();
            }

            _device.BeginPass(null, GfxLoad.Discard, GfxLoad.Clear, default);
            _host.Present();
            Assert.DoesNotContain((byte)0xCD, _gpu.Shown);
            Assert.True(_host.PresentFailed);
        }

        private enum Step { Nothing, DepthAlone, Clear, DiscardAndDraw, ClearAndDraw, DrawAndDepth }

        // Every two passes on the back buffer after a picture, with and without somebody who takes the frame's commands after
        // each: what counts as shown is a picture, and the window never gets contents that nobody made. The fake's are 0xCD, and
        // its draws leave no pixels.
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)] // every frame is copied
        [InlineData(false, true)] // this one is, for a read
        public void EveryOrderOfPasses_ShowsAPictureOrNone(bool copies, bool reads)
        {
            Start(copies);
            Step[] steps = Enum.GetValues<Step>();

            foreach (Step first in steps)
            foreach (Step second in steps)
            foreach (bool taken in new[] { false, true })
            {
                Frame(Red);
                if (reads) _host.WillRead();
                bool picture = true, waited = copies || reads, unknown = false;
                Do(first, taken);
                Do(second, true);
                _host.Present();
                string name = $"{first}, {second}, {(taken ? "taken" : "")}";
                Assert.True(picture != _host.PresentFailed, name);
                if (!unknown || !picture) Assert.False(_gpu.Shown.Contains((byte)0xCD), name);

                void Do(Step step, bool opens)
                {
                    bool clears = step is Step.Clear or Step.ClearAndDraw or Step.DrawAndDepth, draws = step >= Step.DiscardAndDraw;
                    _device.BeginPass(null, clears ? GfxLoad.Clear : GfxLoad.Discard, step == Step.DepthAlone ? GfxLoad.Clear : GfxLoad.Discard, new GfxClear(Red));
                    if (draws) Draw();
                    if (step == Step.DrawAndDepth) _device.Clear(GfxClearParts.Depth, default); // loads the colour
                    if (opens && taken) _host.FrameCommands();

                    if (draws || clears)
                    {
                        picture = draws || opens || waited; // else the clear would have to wait for the window, and is left out
                        unknown = !clears;
                        waited |= draws || opens;
                    }
                    else if (step == Step.DepthAlone && opens) // else it is left out: nobody sees it
                    {
                        (picture, waited) = (false, true);
                    }
                }
            }
        }

        // a frame that was left out because the window showed nothing, too
        [Fact]
        public void ADroppedFrame_EndsThePictureBeforeIt()
        {
            Start();
            _host.WillRead();
            Frame(Red); // in the back buffer
            _gpu.Minimised = true;
            Frame(new Vector4(0, 1, 0, 1));
            _gpu.Minimised = false;
            _gpu.Take();
            _host.Present();
            Assert.DoesNotContain("blit", Kinds());
            Assert.True(_host.PresentFailed);
        }

        [Fact]
        public void ALostSubmit_EndsThePicture()
        {
            Start(copies: true);
            _gpu.FailSubmits = true;
            Frame(Red);
            _gpu.FailSubmits = false;
            _gpu.Take();
            _host.Present();
            Assert.DoesNotContain("blit", Kinds());
            Assert.True(_host.PresentFailed);
        }

        [Fact]
        public void AWindowTextureTakenDirectly_IsBlack()
        {
            Start();
            Frame(Red);
            Assert.NotEqual(IntPtr.Zero, _device.AcquireWindow(out _, out _));
            Assert.True(_device.Submit());
            _gpu.Finish();
            Assert.Equal(new byte[] { 0, 0, 0, 255 }, _gpu.Shown[..4]);
        }

        [Fact]
        public void AResizeBetweenFrames_WithoutADraw_IsNotShown()
        {
            Start();
            Frame(Red);
            _host.Resize(128, 64);
            _host.Present();
            Assert.True(_host.PresentFailed);
            Assert.DoesNotContain((byte)0xCD, _gpu.Shown);
        }

        // SDL's window has the picture as long as nothing is drawn
        [Fact]
        public void APresentWithoutADraw_KeepsThePicture()
        {
            Start();
            Frame(Red);
            _gpu.Take();
            _host.Present();
            Assert.False(_host.PresentFailed);
            Assert.DoesNotContain("swapchain", Kinds());
        }

        // a clear counts without a draw
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AClearAlone_IsInTheAnnouncedRead(bool copies)
        {
            Start(copies);
            GfxTarget target = _device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            var pixel = new byte[4];
            _host.WillRead();
            Frame(Red);
            _host.WillRead();
            Pass(null, new Vector4(0, 1, 0, 1));
            _device.BeginPass(target, GfxLoad.Keep, GfxLoad.Discard, default);
            Assert.True(_device.ReadPixels(null, new Rectangle(0, 0, 1, 1), pixel));
            Assert.Equal(new byte[] { 0, 255, 0, 255 }, pixel);
            _host.Present();
            Assert.Equal(pixel, _gpu.Shown[..4]);
        }

        // not announced, the clear is left out, and then nobody gets the picture before it
        [Fact]
        public void AClearAlone_ThatWasLeftOut_GivesNoOlderPicture()
        {
            Start();
            GfxTarget target = _device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            _host.WillRead();
            Frame(Red);
            _gpu.Take();
            Pass(null, new Vector4(0, 1, 0, 1));
            _device.BeginPass(target, GfxLoad.Keep, GfxLoad.Discard, default);
            Assert.False(_device.ReadPixels(null, new Rectangle(0, 0, 1, 1), new byte[4]));
            _host.Present();
            Assert.DoesNotContain("blit", Kinds());
            Assert.True(_host.PresentFailed);
        }

        [Fact]
        public void AClearAlone_AfterADraw_IsShown()
        {
            Start();
            GfxTarget target = _device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            Pass(null, Red);
            Draw();
            Pass(null, new Vector4(0, 1, 0, 1)); // the frame has the window's texture, so nothing waits
            _device.BeginPass(target, GfxLoad.Keep, GfxLoad.Discard, default);
            _host.Present();
            Assert.Equal(new byte[] { 0, 255, 0, 255 }, _gpu.Shown[..4]);
        }

        // SDL shows a frame that has the window's texture and forbids its cancel, so its draws need their uploads
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheEndInTheMiddleOfAFrame_SendsTheUploadsOfItsDraws(bool copies)
        {
            Start(copies);
            var data = new byte[192];
            Array.Fill(data, (byte)0x37);
            _device.Write(_vertices, 0, data, GfxWrite.Discard);
            Pass(null, Red);
            Draw();
            _gpu.Draw(_device.Pass()); // notes what it reads
            _gpu.Take();
            _host.Dispose();
            _gpu.Finish();
            List<string> calls = _gpu.Take();

            if (copies)
            {
                Assert.Contains("cancel", calls); // nothing is acquired
                Assert.Empty(_gpu.Draws);

                return;
            }

            Assert.DoesNotContain((byte)0xCD, Assert.Single(_gpu.Draws).Vertices);
            Assert.Equal((byte)0x37, _gpu.Draws[0].Vertices[0]);
        }

        [Fact]
        public void TheEndInTheMiddleOfAFrame_SubmitsAlsoWhenTheUploadsFail()
        {
            Start();
            _device.Write(_vertices, 0, new byte[192], GfxWrite.Discard);
            Pass(null, Red);
            Draw();
            _gpu.FailSubmits = true;
            _host.Dispose(); // the fake checks that nothing with the window's texture is cancelled
        }

        // SDL makes the window's textures again, and this one is in the commands
        [Fact]
        public void AnotherPresentMode_WaitsForTheFrameThatHasTheWindow()
        {
            Start();
            Pass(null, Red);
            Draw();
            _host.SetVSync(false);
            Assert.DoesNotContain(_gpu.Take(), c => c.StartsWith("present mode"));
            _host.Present();
            Assert.Equal("present mode IMMEDIATE", _gpu.Take()[^1]);
            Assert.Equal(PresentModeKind.Immediate, _host.PresentMode);
            Frame(Red);
        }

        [Fact]
        public void TheWait_IsCounted_UntilThePresent()
        {
            Start();
            Assert.Equal(0, _host.WindowWait);
            Pass(null, Red);
            Assert.Equal(0, _host.WindowWait);
            Draw();
            Assert.True(_host.WindowWait > 0);
            _host.Present();
            Assert.Equal(0, _host.WindowWait);
        }

        [Fact]
        public void SteadyFrames_AllocateNothing()
        {
            var host = new SdlGpuHost(new SilentSdlGpu(), "vulkan", true, false);
            host.BindWindow(Window);
            GfxDevice device = host.CreateDevice(Window, 64, 32, null);
            GfxBuffer vertices = device.CreateBuffer(GfxBufferKind.QuadVertices, 192, true), indices = device.CreateBuffer(GfxBufferKind.Indices16, 12, false);
            AllocationAssert.Zero(() =>
            {
                device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);
                device.SetPipeline(GfxProgram.Hue, GfxBlend.Opaque, GfxDepth.Off, 0);
                device.SetUniforms(default);
                for (int slot = 0; slot < 3; slot++) device.Bind(slot, null, GfxSampler.PointClamp);
                device.DrawIndexed(vertices, indices, 0, 6);
                host.Present();
            }, operationsPerBatch: 20);
        }

        // ---- the clear values ----

        [Fact]
        public void OnDirect3D12_TargetsAreMadeForTheClearsOfTheClient()
        {
            Start(driver: "direct3d12");
            GfxTarget target = _device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            Pass(target, Vector4.Zero);
            Draw();
            Frame(Vector4.Zero);
            Assert.Equal(0, _gpu.OtherClears);
            Assert.NotEmpty(_gpu.ClearValues);
        }

        [Fact]
        public void OnVulkan_ThereAreNoClearValues()
        {
            Start();
            Assert.Empty(_gpu.ClearValues);
        }

        // the light target: its colour is that of the hour
        [Fact]
        public void ATargetThatKeepsAnotherClearColour_IsMadeForIt()
        {
            Start(driver: "direct3d12");
            GfxTarget target = _device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            var night = new Vector4(0.25f, 0.25f, 0.25f, 1);

            for (int i = 0; i < 30; i++) Night(night);

            int warnings = _gpu.OtherClears;
            Assert.InRange(warnings, 1, 10);

            for (int i = 0; i < 30; i++) Night(night);

            Assert.Equal(warnings, _gpu.OtherClears);
            var pixel = new byte[4];
            Assert.True(_device.ReadPixels(target, new Rectangle(0, 0, 1, 1), pixel));
            Assert.Equal(new byte[] { 63, 63, 63, 255 }, pixel);
            _gpu.Take();

            for (int i = 0; i < 30; i++) Night(new Vector4(i / 30f, 0, 0, 1)); // a colour that moves makes no textures

            Assert.DoesNotContain(_gpu.Take(), c => c.StartsWith("create"));

            _gpu.NoMemoryFor = _ => true; // the old one does it too, and is asked once
            for (int i = 0; i < 30; i++) Night(Red);
            Assert.Equal(0, _host.Gfx.CreateTarget(4, 4, GfxFormat.Rgba8, GfxDepthBuffer.None, true)?.Width ?? 0);

            void Night(in Vector4 colour)
            {
                Pass(target, colour);
                Draw();
                Pass(null, default);
                _device.Bind(0, target, GfxSampler.PointClamp); // the texture of today, not the one before
                Draw();
                _host.Present();
            }
        }
    }
}
