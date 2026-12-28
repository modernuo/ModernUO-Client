// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using ClassicUO.Game.Scenes;
using ClassicUO.Graphics;
using ClassicUO.Graphics.SdlGpu;
using Microsoft.Xna.Framework;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>A lost SDL_GPU device. Every loss is made up in <see cref="FakeSdlGpu"/>: a real one would take the graphics card
    /// from other programs. What the client does then: OwnWindowClientTests.Survives_WithTheConnectionOpen.</summary>
    public sealed class SdlGpuLostTests
    {
        private const int Window = 5;
        private const string VulkanText = "vkQueueSubmit VK_ERROR_DEVICE_LOST";

        // Windows' text comes in the language of the user
        private const string Direct3DText = "Failed to present! Error Code: Die Instanz des GPU-Geraets wurde angehalten. (0x887A0006)";

        private static readonly GfxClear Black = new(new Vector4(0, 0, 0, 1));

        private readonly FakeSdlGpu _gpu = new();
        private readonly List<string> _log = new();

        private SdlGpuHost Start(string driver = "vulkan", bool vsync = true)
        {
            var host = new SdlGpuHost(_gpu, driver, vsync, false, _log.Add, (stream, _, _, pixels) => stream.Write(pixels));
            host.PrepareWindow();
            host.BindWindow(Window);
            host.CreateDevice(Window, 64, 32, null);
            host.EndStart();

            return host;
        }

        private static void Frame(SdlGpuHost host)
        {
            host.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, Black);
            host.Present();
        }

        // from here on the fake writes every use down
        private void IsLost(SdlGpuHost host)
        {
            Assert.True(host.Gfx.IsLost);
            _gpu.Lost = true;
            _gpu.Take();
        }

        private string[] Used()
        {
            string[] used = [.. _gpu.Take(), .. _gpu.AfterLoss];
            _gpu.AfterLoss.Clear();

            return used;
        }

        // ---- the signs ----

        // Refused work is a loss, whatever the text. Failures of the window are one after 2000 ms of them, without a frame that was
        // shown between them.
        [Theory]
        [InlineData("vulkan", VulkanText)]
        [InlineData("vulkan", "the reason")]
        [InlineData("direct3d12", Direct3DText)]
        [InlineData("direct3d12", "")] // a failed present sets no text there
        public void AFailedSubmit_IsALossAtOnce(string driver, string text)
        {
            SdlGpuHost host = Start(driver);
            Frame(host);
            Assert.False(host.PresentFailed);
            int alive = _gpu.Alive;
            (_gpu.FailSubmits, _gpu.Reason) = (true, text);
            _gpu.Take();
            Frame(host);
            Assert.Contains(text.Length != 0 ? text : "SDL gives no reason", host.Gfx.LostReason);
            Assert.Empty(_gpu.AfterLoss);
            Assert.True(_gpu.Windows.ContainsKey(Window));

            for (int i = 0; i < 110; i++) // SDL keeps what a failed submit used: there is one
            {
                _gpu.FailSubmits = i % 2 == 0;
                Frame(host);
            }

            Assert.Single(_gpu.Take(), c => c.Contains("submit"));
            Assert.InRange(_gpu.Alive, 0, alive);
            IsLost(host);
            Assert.Empty(_log); // the client tells of it
            IsLeftAlone(host);
        }

        /// <summary>A sprite is uploaded once, and its atlas counts it as there from then on.</summary>
        [Fact]
        public void AnUploadThatFindsNoMemory_IsALoss()
        {
            SdlGpuHost host = Start();
            GfxTexture atlas = host.Gfx.CreateTexture(64, 64, GfxFormat.Rgba8);
            Frame(host);
            _gpu.FailMap = true;
            host.Gfx.Update(atlas, new Rectangle(0, 0, 1, 1), [0x11, 0x22, 0x33, 0x44]);
            Assert.True(host.Gfx.IsLost);
            host.Dispose();
            Assert.Empty(_gpu.AfterLoss);
        }

        private void IsLeftAlone(SdlGpuHost host)
        {
            Assert.False(host.BeginFrame());
            Assert.False(host.PresentFailed); // it is not drawn again
            host.Present();
            host.Dispose();
            Assert.Empty(Used());
        }

        // ---- the window may fail for a while ----

        // a pause between two tries counts for 100 ms
        [Theory]
        [InlineData(20, 100, false)]
        [InlineData(21, 100, true)]
        [InlineData(20, 60_000, false)]
        [InlineData(21, 60_000, true)]
        [InlineData(40, 50, false)]
        [InlineData(41, 50, true)]
        public void AWindowWithoutATexture_IsALoss_AfterTwoSecondsOfTries(int tries, int apart, bool lost)
        {
            SdlGpuHost host = Start();
            Frame(host);
            _gpu.FailSwapchain = true;

            for (int i = 1; i <= tries; i++)
            {
                Assert.False(host.Gfx.IsLost);
                _gpu.Milliseconds = 5000 + i * apart;
                _gpu.Take();
                Frame(host);
                Assert.Equal(i < tries || !lost, host.PresentFailed);
                Assert.Contains(_gpu.Take(), c => c.StartsWith("submit")); // the drawing goes all the same
            }

            Assert.Equal(lost, host.Gfx.IsLost);

            if (lost)
            {
                IsLost(host);
                Assert.Contains($"failed {tries} times in 2000 ms, the last time by: fake reason", host.Gfx.LostReason);
                IsLeftAlone(host);
            }
        }

        /// <summary>The window has moved to where its present mode does not exist: SDL refuses each new swapchain, until the window is
        /// claimed again. No loss, and vsync stays until a mode is asked for again.</summary>
        [Theory]
        [InlineData(false, 1)]
        [InlineData(false, 400)]
        [InlineData(true, 1)]
        public void AModeThatTheWindowLost_EndsInVsync(bool mailbox, int apart)
        {
            SdlGpuHost host = Start(vsync: false);
            if (mailbox) (_, _) = (host.VSync, Mailbox());
            Assert.NotEqual(PresentModeKind.Vsync, host.PresentMode);
            Frame(host);
            _gpu.LostMode = _gpu.Windows[Window];

            for (int i = 0; i < 3; i++)
            {
                Assert.NotEqual(PresentModeKind.Vsync, host.PresentMode);
                _gpu.Milliseconds += apart;
                Frame(host);
            }

            Assert.Equal((PresentModeKind.Vsync, true, false), (host.PresentMode, host.PresentFailed, host.Gfx.IsLost));
            _gpu.Take();

            for (int i = 0; i < 5; i++)
            {
                Frame(host);
                Assert.Equal((PresentModeKind.Vsync, false), (host.PresentMode, host.PresentFailed));
            }

            Assert.DoesNotContain(_gpu.Take(), c => c.StartsWith("claim") || c.StartsWith("present mode"));
            Assert.Single(_log, l => l.Contains("vsync from now on"));
            _gpu.LostMode = null;
            host.SetVSync(true);
            host.SetVSync(false);
            Assert.NotEqual(PresentModeKind.Vsync, host.PresentMode);
            host.Dispose();
            Assert.Empty(_gpu.Errors);

            bool Mailbox()
            {
                host.SetVSync(true);
                host.SetMailbox(true, true);

                return true;
            }
        }

        // the window fails with vsync as well: a series of its own, which ends in the loss
        [Fact]
        public void AWindowThatFailsWithVsyncToo_IsALoss()
        {
            SdlGpuHost host = Start(vsync: false);
            Frame(host);
            _gpu.FailSwapchain = true;
            _gpu.Take();
            int frames = 0;

            while (!host.Gfx.IsLost)
            {
                Assert.True(++frames < 1000);
                _gpu.Milliseconds += 100;
                Frame(host);
            }

            Assert.Equal(3 + 21, frames);
            Assert.Single(_gpu.Take(), c => c.StartsWith("claim"));
        }

        /// <summary>The window's picture went with its claim, so a present without drawing shows nothing and ends no failures.</summary>
        [Theory]
        [InlineData("vulkan")]
        [InlineData("direct3d12")]
        public void AWindowClaimedAgain_HasNoPicture(string driver)
        {
            SdlGpuHost host = Start(driver);
            Frame(host);
            _gpu.FailPresentMode = _gpu.FailClaim = true;
            host.SetVSync(false);
            host.Present();
            _gpu.FailClaim = false;
            host.Present(); // claims it
            host.Present();
            Assert.True(host.PresentFailed);
            Assert.Equal(2, typeof(SdlGpuHost).GetField("_windowFailures", Members)!.GetValue(host));
            Frame(host);
            Assert.False(host.PresentFailed);
            Assert.Equal(0, typeof(SdlGpuHost).GetField("_windowFailures", Members)!.GetValue(host));
        }

        [Theory]
        [InlineData("visible", 1)]
        [InlineData("minimised", 0)]
        [InlineData("fails", 0)]
        [InlineData("shown between", 0)]
        public void AVisibleWindowWithoutATexture_IsLoggedOnce(string what, int lines)
        {
            SdlGpuHost host = Start();
            Frame(host);
            (_gpu.NoTexture, _gpu.Minimised) = (what != "minimised", what == "minimised");
            Frames(5000);
            Assert.DoesNotContain(_log, l => l.Contains("given no texture"));

            if (what is "fails" or "shown between")
            {
                (_gpu.NoTexture, _gpu.FailSwapchain) = (false, what == "fails");
                Frame(host);
                (_gpu.NoTexture, _gpu.FailSwapchain) = (true, false);
                Frames(4900);
            }
            else
            {
                Frames(20_000);
            }

            Assert.Equal(lines, _log.Count(l => l.Contains("given no texture")));
            Assert.False(host.Gfx.IsLost);

            void Frames(int milliseconds)
            {
                Frame(host);

                for (long end = _gpu.Milliseconds + milliseconds; _gpu.Milliseconds + 16 < end;)
                {
                    Frame(host);
                }
            }
        }

        // One that nobody saw does not end them: neither one without a texture, nor one with nothing for the window
        [Theory]
        [InlineData("shown", false)]
        [InlineData("no texture", true)]
        [InlineData("nothing drawn", true)]
        public void AShownFrame_EndsTheFailures(string between, bool lost)
        {
            SdlGpuHost host = Start();
            Frame(host);

            for (int i = 0; i < 40; i++)
            {
                _gpu.FailSwapchain = true;
                _gpu.Milliseconds += 1500;
                Frame(host);
                _gpu.FailSwapchain = false;
                _gpu.NoTexture = between == "no texture";

                if (between == "nothing drawn")
                {
                    host.Present();
                }
                else
                {
                    Frame(host);
                }
            }

            Assert.Equal(lost, host.Gfx.IsLost);
        }

        /// <summary>A display that is disturbed for a moment, or a window that shows nothing: the client does not spin, and SDL collects
        /// nothing.</summary>
        [Theory]
        [InlineData("vulkan", "fails")]
        [InlineData("direct3d12", "fails")]
        [InlineData("vulkan", "no texture")]
        [InlineData("vulkan", "minimised")]
        public void FramesThatAreNotShown_ArePaced_AndNothingCollects(string driver, string what)
        {
            SdlGpuHost host = Start(driver);
            GfxTexture art = host.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8);
            var receiver = new WantsAFence(_gpu);
            host.SubmitReceiver = receiver;
            Frame(host);
            int alive = _gpu.Alive;
            (_gpu.FailSwapchain, _gpu.NoTexture, _gpu.Minimised) = (what == "fails", what == "no texture", what == "minimised");
            _gpu.Milliseconds = 10_000;
            int frames = 0;

            while (_gpu.Milliseconds < 11_900)
            {
                host.Gfx.Update(art, new Rectangle(0, 0, 4, 4), new byte[64]);
                Frame(host);
                Assert.Equal(what != "minimised", host.PresentFailed);
                Assert.InRange(_gpu.Alive, 0, alive + 3); // the uploads' fences
                Assert.True(++frames < 1000, "it spins");
            }

            Assert.InRange(frames, 100, 125); // 16 ms each
            Assert.Equal(frames + 1, receiver.Fences);
            Assert.Equal(what == "fails" ? 1 : 0, _log.Count);
            (_gpu.FailSwapchain, _gpu.NoTexture, _gpu.Minimised) = (false, false, false);
            _gpu.Pauses.Clear();
            Frame(host);
            Assert.Equal((false, false, PresentModeKind.Vsync), (host.PresentFailed, host.Gfx.IsLost, host.PresentMode));
            Assert.Empty(_gpu.Pauses); // a shown frame waits for the display, not here
            host.SubmitReceiver = null;
            art.Dispose();
            host.Dispose();
            Assert.Empty(_gpu.Errors);
        }

        private sealed class WantsAFence(FakeSdlGpu gpu) : ISubmitReceiver
        {
            public int Fences;
            public bool WantsFence => true;

            public void Submitted(IntPtr fence)
            {
                Fences++;
                gpu.Wait(1, fence);
                gpu.ReleaseFence(1, fence);
            }
        }

        /// <summary>Every call that can fail, one after the other in a session with all kinds of them, fails once. If the text names the
        /// loss, or if it is work that SDL refuses, nothing more reaches SDL_GPU from that call on, also inside the function that made
        /// it, up to the end. Otherwise the device is not lost, and a window that failed is shown again.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void WhicheverCallFails_ItIsTheLast_OrNoLoss(bool named)
        {
            var seen = new HashSet<string>();
            var wrong = new List<string>();

            for (int call = 1;; call++)
            {
                var gpu = new FakeSdlGpu { LosesAt = call, InFlight = 2 };
                if (named) gpu.Reason = VulkanText;
                SdlGpuHost host = null;
                GfxDevice made = null;
                string thrown = null;
                bool started = false;

                try
                {
                    Session(gpu, out host, device => made = device, () => started = true);
                }
                catch (InvalidOperationException e)
                {
                    thrown = e.Message;
                }

                if (gpu.LostAt == null)
                {
                    Assert.Null(thrown);
                    break; // all of them had their turn
                }

                bool loss = named || FakeSdlGpu.Work.Contains(gpu.LostAt), window = gpu.LostAt is "AcquireSwapchain" or "ClaimWindow" or "SetPresentMode";
                bool good = made == null ? thrown != null || window && !loss : made.IsLost == loss && (thrown == null || !loss && !window);
                good &= loss || !window || made == null || gpu.Shown != null && !host.PresentFailed;
                host.Dispose();
                seen.Add(gpu.LostAt);

                // before the end of the start the backend can still be given up for another one: AStartThatIsGivenUp_LetsGo_UnlessTheLossIsNamed
                bool letsGo = loss && !named && !started;

                if (!good || !letsGo && gpu.AfterLoss.Count != 0 || letsGo && gpu.Alive != 0 || gpu.Errors.Count != 0)
                {
                    wrong.Add($"{call} {gpu.LostAt}: lost {made?.IsLost}, {thrown}; then {string.Join(", ", gpu.AfterLoss.Take(4))}; {string.Join(", ", gpu.Errors)}");
                }
            }

            Assert.True(wrong.Count == 0, $"{wrong.Count}:{Environment.NewLine}{string.Join(Environment.NewLine, wrong.Take(20))}");
            Assert.Equal(["AcquireCommands", "AcquireSwapchain", "Cancel", "ClaimWindow", "CreateBuffer", "CreateDevice", "CreatePipeline", "CreateSampler",
                "CreateShader", "CreateTexture", "CreateTransferBuffer", "IsDone", "Map", "ReleaseWindow", "Send", "SetPresentMode", "Wait", "WaitIdle"],
                seen.Order(StringComparer.Ordinal));

            static void Session(FakeSdlGpu gpu, out SdlGpuHost host, Action<GfxDevice> made, Action started)
            {
                host = new SdlGpuHost(gpu, "vulkan", false, false);
                host.PrepareWindow();
                host.BindWindow(Window);
                GfxDevice device = host.CreateDevice(Window, 64, 32, null);
                made(device);
                GfxTexture art = device.CreateTexture(64, 64, GfxFormat.Rgba8);
                GfxTarget target = Target(), last = Target();
                GfxBuffer quads = device.CreateBuffer(GfxBufferKind.QuadVertices, 48 * 4, true), indices = device.CreateBuffer(GfxBufferKind.Indices16, 12, true);
                var pixels = new byte[64 * 64 * 4];

                if (!device.IsLost) // as after MakeGraphics
                {
                    host.EndStart();
                    started();
                }

                for (int i = 0; i < 12; i++)
                {
                    device.Update(art, new Rectangle(0, 0, 64, 64), pixels);
                    device.Write(quads, 0, new byte[48 * 4], GfxWrite.Discard);
                    device.Write(indices, 0, new byte[12], GfxWrite.Discard);

                    if (i % 4 == 1)
                    {
                        device.ReadPixels(target, new Rectangle(0, 0, 4, 4), new byte[64]);
                    }

                    foreach (GfxTarget into in new[] { target, null })
                    {
                        device.BeginPass(into, GfxLoad.Clear, GfxLoad.Clear, Black);
                        device.SetPipeline(GfxProgram.Hue, GfxBlend.AlphaBlend, GfxDepth.Off, 0);
                        device.SetUniforms(new GfxUniforms { ViewportSize = new Vector2(64, 32) });
                        device.Bind(0, art, GfxSampler.PointClamp);
                        device.Bind(1, art, GfxSampler.PointClamp);
                        device.Bind(2, art, GfxSampler.PointClamp);
                        device.DrawIndexed(quads, indices, 0, 6);
                    }

                    if (i == 5)
                    {
                        host.SetVSync(true);
                        host.Resize(90, 50);
                        gpu.WindowPixels = (90, 50);
                    }

                    host.Present();
                }

                device.PrepareLandClip();

                for (int i = 0; i < 20; i++) // nothing for the window, and no upload whose fence tells when the GPU is done
                {
                    device.BeginPass(target, GfxLoad.Clear, GfxLoad.Clear, Black);
                    host.Present();
                }

                Frame(host);
                if (host.PresentFailed) Frame(host); // the next one is shown
                device.BeginPass(last, GfxLoad.Clear, GfxLoad.Clear, Black);
                host.FrameCommands(); // cancelled at the end

                foreach (IDisposable resource in new IDisposable[] { art, target, quads, indices })
                {
                    resource.Dispose();
                }

                host.Dispose();

                GfxTarget Target() => device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true) ?? throw new InvalidOperationException(device.TargetError);
            }
        }

        // SDL's Vulkan driver answers "not done" to a question that failed too: only the text it sets makes the difference
        [Fact]
        public void AFenceThatIsNotDone_IsNoLoss()
        {
            SdlGpuHost host = Start();
            _gpu.InFlight = 100;
            _gpu.NoMemoryFor = _ => true;
            Assert.Throws<InvalidOperationException>(() => host.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8)); // its text stays
            _gpu.NoMemoryFor = _ => false;
            Assert.False(host.Gfx.LostByFailure());

            for (int i = 0; i < 5; i++)
            {
                host.Gfx.Update(host.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8), new Rectangle(0, 0, 4, 4), new byte[64]);
                Frame(host);
                Assert.False(host.Gfx.IsLost);
            }

            _gpu.FailQueries = true;
            host.Gfx.Update(host.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8), new Rectangle(0, 0, 4, 4), new byte[64]);
            Frame(host);
            Assert.True(host.Gfx.IsLost);
            host.Dispose();
            Assert.Empty(_gpu.AfterLoss);
        }

        [Theory]
        [InlineData(VulkanText, true)]
        [InlineData(Direct3DText, true)]
        [InlineData("Could not create texture! Error Code: (0x887a0005)", true)]
        [InlineData("Failed to create the swapchain! Error Code: The parameter is incorrect. (0x887A0001)", false)]
        [InlineData("vkQueuePresentKHR VK_ERROR_SURFACE_LOST_KHR", false)]
        [InlineData("vkAllocateMemory VK_ERROR_OUT_OF_DEVICE_MEMORY", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void OnlyALostDevice_IsNamedByItsText(string text, bool loss) => Assert.Equal(loss, SdlGpuCalls.NamesLoss(Encoding.UTF8.GetBytes(text ?? "")));

        /// <summary>A lost device makes nothing: that must not count as a lack of memory, which ends the client.</summary>
        [Fact]
        public void AResourceRefusedByALostDevice_IsTheLoss_AndNoFailure()
        {
            foreach (string what in new[] { "texture", "target", "depth", "buffer" })
            {
                var gpu = new FakeSdlGpu("direct3d12") { Reason = Direct3DText };
                var host = new SdlGpuHost(gpu, "direct3d12", true, false);
                host.PrepareWindow();
                host.BindWindow(Window);
                GfxDevice device = host.CreateDevice(Window, 64, 32, null);
                gpu.NoMemoryFor = info => what != "depth" || (info.usage & SDL3.SDL.SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_DEPTH_STENCIL_TARGET) != 0;
                gpu.NoBufferFor = _ => true;

                using (IDisposable made = what switch
                       {
                           "texture" => device.CreateTexture(8, 8, GfxFormat.Rgba8),
                           "buffer" => device.CreateBuffer(GfxBufferKind.Indices16, 12, true),
                           _ => device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true)
                       })
                {
                    Assert.NotNull(made);
                    Assert.True(device.IsLost, what);
                    Assert.Equal(IntPtr.Zero, host.SdlGpuTextureOf(made as GfxTarget));
                }
            }
        }

        // ---- the window ----

        // after a present mode that SDL refused; the window is asked for no texture until the claim goes well
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AWindowThatCannotBeClaimedAgain_IsTriedAgain_ForTwoSeconds(bool recovers)
        {
            SdlGpuHost host = Start("direct3d12");
            Frame(host);
            _gpu.FailPresentMode = _gpu.FailClaim = true;
            _gpu.Milliseconds = 10_000;
            host.SetVSync(false);
            Assert.Equal((false, false), (host.Gfx.IsLost, host.VSyncInForce));
            host.Present(); // with nothing for the window, whose picture went with its claim
            Assert.True(host.PresentFailed);
            int frames = 0;

            while (!host.Gfx.IsLost && _gpu.Milliseconds < (recovers ? 11_900 : 20_000))
            {
                Assert.True(++frames < 1000, "it spins");
                _gpu.Take();
                Frame(host);
                string[] calls = [.. _gpu.Take()];
                Assert.DoesNotContain("swapchain", calls);
                Assert.Contains(calls, c => c.StartsWith("submit"));
                Assert.Single(calls, "claim 5");
                Assert.Equal(!host.Gfx.IsLost, host.PresentFailed);
            }

            Assert.Single(_log, l => l.Contains("could not show a frame"));

            if (recovers)
            {
                _gpu.FailClaim = false;
                Frame(host); // claims it
                Frame(host);
                Assert.Equal((false, true, PresentModeKind.Vsync), (host.PresentFailed, host.VSyncInForce, host.PresentMode)); // the refused mode waits for a change
                host.Dispose();
                Assert.Empty(_gpu.Errors);

                return;
            }

            Assert.InRange(_gpu.Milliseconds, 12_000, 12_016);
            IsLost(host);
            Assert.Contains(_gpu.Reason, host.Gfx.LostReason);
            Assert.False(host.VSyncInForce);
            IsLeftAlone(host);
        }

        // the last submit, of a frame that nobody presents any more, is the first to fail
        [Fact]
        public void ALossFoundAtTheEnd_LeavesTheDeviceAlone()
        {
            SdlGpuHost host = Start();
            Frame(host);
            host.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, Black);
            host.FrameCommands(); // the window's texture is in the commands, so they cannot be cancelled
            (_gpu.FailSubmits, _gpu.Reason) = (true, VulkanText);
            _gpu.Take();
            host.Dispose();
            Assert.StartsWith("failed submit", Assert.Single(_gpu.Take(), c => c.Contains("submit")));
            Assert.Equal(1, _gpu.Windows.Count);
        }

        // before the device is there, it is a refusal like any other, and another backend starts
        [Fact]
        public void AWindowLostAtTheStart_IsARefusal()
        {
            (_gpu.FailPresentMode, _gpu.Claims) = (true, 1);
            var host = new SdlGpuHost(_gpu, "direct3d12", false, false);
            host.PrepareWindow();
            Assert.Contains("lost the window", Assert.Throws<InvalidOperationException>(() => host.BindWindow(Window)).Message);
            host.Dispose();
            Assert.Equal(0, _gpu.Alive);
            Assert.Empty(_gpu.Errors);
        }

        /// <summary>The backend is given up over whatever fails while it starts, the batcher included. What SDL refused without naming a
        /// loss leaves nothing behind; after a named loss nothing is called, and the window is not to be destroyed.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStartThatIsGivenUp_LetsGo_UnlessTheLossIsNamed(bool named)
        {
            var seen = new HashSet<string>();

            for (int call = 1;; call++)
            {
                var gpu = new FakeSdlGpu { LosesAt = call };
                if (named) gpu.Reason = VulkanText;
                var host = new SdlGpuHost(gpu, "vulkan", true, false);
                bool refused = false;

                try
                {
                    host.PrepareWindow();
                    host.BindWindow(Window);
                    host.CreateDevice(Window, 64, 32, null);
                    _ = new ClassicUO.Renderer.UltimaBatcher2D(host.Gfx);
                    refused = host.Gfx.IsLost;
                }
                catch (InvalidOperationException)
                {
                    refused = true;
                }

                if (gpu.LostAt == null)
                {
                    break;
                }

                seen.Add(gpu.LostAt);
                Assert.True(refused, gpu.LostAt);
                bool device = gpu.Alive != 0, claimed = gpu.Windows.Count != 0;
                if (!named) gpu.Lost = false; // it still works
                host.Dispose();
                Assert.Empty(gpu.AfterLoss);
                Assert.Empty(gpu.Errors);
                Assert.Equal((gpu.LostAt, named && device, named && claimed, named && claimed), (gpu.LostAt, gpu.Alive != 0, gpu.Windows.Count != 0, host.HoldsWindow));
            }

            Assert.Contains("Map", seen);
            Assert.Contains("AcquireCommands", seen);
            Assert.Contains("CreateBuffer", seen);
        }

        /// <summary>A start is given up, over refused work that names no loss or over something else, and then one thing of the
        /// letting go fails too: nothing follows it, and the window is not to be destroyed.</summary>
        [Theory]
        [InlineData("vulkan", true)]
        [InlineData("vulkan", false)]
        [InlineData("direct3d12", true)]
        [InlineData("direct3d12", false)]
        public void LettingGo_EndsAtItsFirstFailure(string driver, bool work)
        {
            var seen = new HashSet<string>();

            for (int call = 1;; call++)
            {
                var gpu = new FakeSdlGpu();
                var host = new SdlGpuHost(gpu, driver, true, false);
                host.PrepareWindow();
                host.BindWindow(Window);
                host.CreateDevice(Window, 64, 32, null);
                Assert.NotEqual(IntPtr.Zero, host.FrameCommands()); // open, to be cancelled

                if (work)
                {
                    gpu.FailMap = true;
                    _ = new ClassicUO.Renderer.UltimaBatcher2D(host.Gfx);
                    Assert.True(host.Gfx.IsLost);
                }

                (gpu.Lost, gpu.LosesAt) = (false, call);
                host.Dispose();

                if (gpu.LostAt == null)
                {
                    break;
                }

                seen.Add(gpu.LostAt);
                Assert.Empty(gpu.AfterLoss);
                Assert.Equal((gpu.LostAt, true, true), (gpu.LostAt, gpu.Alive != 0, host.HoldsWindow));
            }

            Assert.Superset(new HashSet<string> { "Cancel", "ReleaseWindow" }, seen);
            Assert.Equal(work, seen.Contains("WaitIdle"));
        }

#if CUO_DEVTOOLS
        // CUO_SIMULATE_DEVICE_LOST
        [Fact]
        public void ASimulatedLoss_IsALoss()
        {
            SdlGpuHost host = Start();
            Assert.True(host.Gfx.SimulateLoss());
            IsLost(host);
            Frame(host);
            Assert.Equal("simulated", host.Gfx.LostReason);
            Assert.Empty(Used());
        }
#endif

        // ---- after it ----

        /// <summary>Everything the device and the host offer, by name, so that a new function fails here until it is added. The loss
        /// comes in the middle of a frame, with a pass, uploads and the window's texture open.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void NoDeviceCall_AfterTheLoss(bool inAFrame)
        {
            SdlGpuHost host = Start();
            GfxDevice device = host.Gfx;
            GfxTexture art = device.CreateTexture(16, 16, GfxFormat.Rgba8), page = device.CreateTexture(16, 16, GfxFormat.Rgba8);
            GfxTarget target = device.CreateTarget(64, 32, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            GfxTarget other = device.CreateTarget(64, 32, GfxFormat.Rgba8, GfxDepthBuffer.Depth, true);
            GfxBuffer quads = device.CreateBuffer(GfxBufferKind.QuadVertices, 48 * 4, true), indices = device.CreateBuffer(GfxBufferKind.Indices16, 12, true);
            GfxBuffer instances = device.CreateBuffer(GfxBufferKind.SpriteInstances, 44 * 4, true);
            var pixels = new byte[64];
            _gpu.InFlight = 2; // fences that are not done
            device.Write(quads, 0, new byte[48 * 4], GfxWrite.Discard);
            device.Write(indices, 0, new byte[12], GfxWrite.Discard);
            device.Write(instances, 0, new byte[44 * 4], GfxWrite.Discard);
            Draw(null);
            host.Present();
            device.Write(quads, 0, pixels, GfxWrite.Discard);
            Draw(target);
            Draw(null);

            if (!inAFrame)
            {
                host.Present();
            }

            device.NoteLoss("the renderer's reason");
            Assert.Equal("the renderer's reason", device.LostReason);
            IsLost(host);
            string path = Path.Combine(Path.GetTempPath(), $"cuo-lost-sdlgpu-{Environment.ProcessId}.png");
            var rect = new Rectangle(0, 0, 4, 4);

            var calls = new Dictionary<string, Action>
            {
                ["CreateTexture"] = () => device.CreateTexture(8, 8, GfxFormat.Rgba8).Dispose(),
                ["Update"] = () => device.Update(art, rect, pixels),
                ["CreateTarget"] = () => device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true).Dispose(),
                ["CreateBuffer"] = () =>
                {
                    GfxBuffer buffer = device.CreateBuffer(GfxBufferKind.Indices16, 12, false);
                    device.Write(buffer, 0, new byte[12], GfxWrite.Discard);
                    buffer.Dispose();
                },
                ["Write"] = () =>
                {
                    device.Write(quads, 0, pixels, GfxWrite.Discard);
                    device.Write(quads, 64, pixels, GfxWrite.Append);
                },
                ["BeginPass"] = () =>
                {
                    device.BeginPass(target, GfxLoad.Clear, GfxLoad.Clear, Black);
                    device.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, Black);
                    device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, Black);
                },
                ["Clear"] = () => device.Clear(GfxClearParts.Colour | GfxClearParts.Depth | GfxClearParts.Stencil, new GfxClear(Vector4.One, 0.5f, 3)),
                ["SetViewport"] = () => device.SetViewport(rect),
                ["SetScissor"] = () => device.SetScissor(GfxClip.Rect, rect),
                ["SetPipeline"] = () => device.SetPipeline(GfxProgram.Hue, GfxBlend.Additive, GfxDepth.StencilNotEqual, 2),
                ["SetUniforms"] = () => device.SetUniforms(new GfxUniforms { ViewportSize = new Vector2(3, 3) }),
                ["Bind"] = () => device.Bind(0, page, GfxSampler.LinearClamp),
                ["DrawIndexed"] = () => Draw(target),
                ["DrawInstanced"] = () =>
                {
                    State(target);
                    device.SetPipeline(GfxProgram.HueInstanced, GfxBlend.AlphaBlend, GfxDepth.Off, 0);
                    device.DrawInstanced(instances, 0, 1);
                },
                ["ReadPixels"] = () => Assert.False(device.ReadPixels(target, rect, pixels)),
                ["ForgetState"] = device.ForgetState,
                ["PrepareLandClip"] = () => device.PrepareLandClip(),
                ["Supports"] = () => device.Supports(GfxFormat.Bgr565, false),
                ["Owns"] = () => device.Owns(target),
                ["LostByFailure"] = () => Assert.True(device.LostByFailure()),
                ["NoteLoss"] = () => device.NoteLoss("again"),
#if CUO_DEVTOOLS
                ["HeldTexture"] = () => device.HeldTexture(0),
                ["SimulateLoss"] = () => device.SimulateLoss(),
#endif
                ["Dispose"] = null // below
            };

            var hostCalls = new Dictionary<string, Action>
            {
                ["PrepareWindow"] = () => host.PrepareWindow(),
                ["BindWindow"] = null, // once
                ["CreateDevice"] = null,
                ["EndStart"] = () => host.EndStart(),
                ["Recreate"] = null, // DeviceRecreateTests
                ["Dispose"] = null, // below
                ["BeginFrame"] = () => Assert.False(host.BeginFrame()),
                ["WillRead"] = () => host.WillRead(),
                ["Present"] = host.Present,
                ["SetVSync"] = () =>
                {
                    host.SetVSync(false);
                    host.SetVSync(true);
                },
                ["SetMailbox"] = () => host.SetMailbox(true, true),
                ["Resize"] = () => host.Resize(90, 50),
                ["SaveBackBuffer"] = () => Assert.False(host.SaveBackBuffer(path)),
                ["DisplayName"] = () => host.DisplayName(0),
                ["CheckNow"] = host.CheckNow, ["CheckWithoutPresent"] = host.CheckWithoutPresent, ["CheckDisplay"] = () => host.CheckDisplay(1, 2),
                ["MoveToDisplay"] = () => host.MoveToDisplay(1),
                ["SdlGpuTextureOf"] = () => Assert.Equal(IntPtr.Zero, host.SdlGpuTextureOf(target)),
                ["FrameCommands"] = () => Assert.Equal(IntPtr.Zero, host.FrameCommands())
            };

            Assert.Equal(PublicMethods(typeof(GfxDevice)), calls.Keys.Order());
            Assert.Equal(PublicMethods(typeof(GfxHost)), hostCalls.Keys.Order());
            var guilty = new List<string>();

            foreach ((string name, Action call) in calls.Concat(hostCalls))
            {
                call?.Invoke();

                if (Used() is { Length: > 0 } used)
                {
                    guilty.Add($"{name}: {string.Join(", ", used)}");
                }
            }

            Assert.True(guilty.Count == 0, string.Join(Environment.NewLine, guilty));

            // every owner lets go, before and after the device's end
            device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, Black);

            foreach (IDisposable resource in new IDisposable[] { art, target, quads, indices, instances })
            {
                resource.Dispose();
            }

            Assert.Equal("the renderer's reason", device.LostReason);
            host.Dispose();
            page.Dispose();
            other.Dispose();
            Assert.Empty(Used()); // SDL's device and its claim stay until the process ends
            Assert.False(File.Exists(path));
            Assert.Empty(_gpu.Errors);

            void State(GfxTarget into)
            {
                device.BeginPass(into, GfxLoad.Clear, GfxLoad.Clear, Black);
                device.SetPipeline(GfxProgram.Hue, GfxBlend.AlphaBlend, GfxDepth.Off, 0);
                device.SetUniforms(new GfxUniforms { ViewportSize = new Vector2(64, 32) });
                device.Bind(0, art, GfxSampler.PointClamp);
                device.Bind(1, page, GfxSampler.PointClamp);
                device.Bind(2, page, GfxSampler.PointClamp);
            }

            void Draw(GfxTarget into)
            {
                State(into);
                device.DrawIndexed(quads, indices, 0, 6);
            }

            static IEnumerable<string> PublicMethods(Type type) => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName).Select(m => m.Name).Distinct().Order();
        }

        /// <summary>The world is prepared, and asking for the frame's commands shows the loss: it must not record.</summary>
        [Fact]
        public void TheGpuWorld_StopsWhenItsCommandsShowTheLoss()
        {
            const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            SdlGpuHost host = Start();
            var renderer = (GpuWorldRenderer)typeof(GpuWorldRenderer).GetConstructors(Fields)[0].Invoke([host, null]);
            typeof(GpuWorldRenderer).GetField("_world", Fields)!.SetValue(renderer, RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer)));
            _gpu.FailAcquire = true;
            Assert.False(host.Gfx.IsLost);
            Assert.Equal(false, typeof(GpuWorldRenderer).GetMethod("TakeFrameCommands", Fields)!.Invoke(renderer, null));
            Assert.True(host.Gfx.IsLost);
            Assert.Empty(_gpu.AfterLoss);
        }

        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static void Set(object owner, string field, object value) => owner.GetType().GetField(field, Members)!.SetValue(owner, value);

        // The world's renderer on no device: SDL refuses each call with it, and leaves another text than this one if it is called again.
        private static Uo.Render.Renderer NativeRenderer(SdlGpuHost host)
        {
            var native = (Uo.Render.Renderer)RuntimeHelpers.GetUninitializedObject(typeof(Uo.Render.Renderer));
            native.SharesFrame = true;
            Set(native, "_fences", new IntPtr[2]);

            if (host != null)
            {
                Set(native, "_losesDevice", new Action<string>(reason =>
                {
                    host.Gfx.NoteLoss(reason);
                    SDL3.SDL.SDL_SetError("the last call");
                }));
            }

            return native;
        }

        /// <summary>The world calls SDL_GPU past the host. What is refused there makes the host's device lost as well, and nothing is
        /// called after it.</summary>
        [Theory]
        [InlineData("the frame's map")]
        [InlineData("the hues")]
        [InlineData("a fence")]
        [InlineData("a page")]
        [InlineData("the end")]
        public void WorkOfTheWorld_ThatIsRefused_IsALoss(string what)
        {
            SdlGpuHost host = Start();
            Uo.Render.Renderer native = NativeRenderer(host);
            var pages = (PageResidency)RuntimeHelpers.GetUninitializedObject(typeof(PageResidency));

            Assert.Throws<GpuFenceException>(() =>
            {
                switch (what)
                {
                    case "the frame's map": Call("MapForFrame", (IntPtr)1); break;
                    case "the hues": Call("UploadHues", null, (IntPtr)1, (IntPtr)1, 1, 128u); break;
                    case "a fence": Call("CopyFinished", (IntPtr)1); break;

                    case "a page":
                        Set(pages, "_slots", new StagingSlots(1));
                        Set(pages, "_staging", new IntPtr[1]);
                        Set(pages, "_slotState", new byte[1]);
                        Set(pages, "_queue", new int[1]);
                        Set(pages, "_requested", new long[1]);
                        Set(pages, "LogicalCount", 1);
                        Set(pages, "_qCount", 1);
                        FieldInfo state = typeof(PageResidency).GetField("_state", Members)!;
                        var states = Array.CreateInstance(state.FieldType.GetElementType()!, 1);
                        states.SetValue(Enum.Parse(state.FieldType.GetElementType()!, "Queued"), 0);
                        state.SetValue(pages, states);
                        Set(pages, "_owner", native);
                        pages.StartLoads(0);
                        break;

                    case "the end":
                        var world = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
                        Set(world, "Renderer", native);
                        Set(world, "Pages", pages);
                        Set(world, "Workers", new WorkerPool(1));
                        Set(world, "_ownsWorkers", true);
                        Set(world, "_ownsRenderer", true);
                        world.Dispose();
                        break;
                }
            });

            Assert.Equal((true, true), (host.Gfx.IsLost, native.DeviceIsLost));
            Assert.Contains("device", host.Gfx.LostReason); // SDL's text
            Assert.Equal("the last call", SDL3.SDL.SDL_GetError());
            Assert.Equal(false, typeof(PageResidency).GetField("_disposed", Members)!.GetValue(pages));
            SDL3.SDL.SDL_ClearError();

            void Call(string name, params object[] with) => typeof(Uo.Render.Renderer).GetMethod(name, Members)!.Invoke(native, BindingFlags.DoNotWrapExceptions, null, with, null);
        }

        // FNA's: nobody is told, and the caller goes on
        [Fact]
        public void WorkOfTheWorld_OnAnotherDevice_IsNoLoss()
        {
            Uo.Render.Renderer native = NativeRenderer(null);
            Assert.Equal(false, typeof(Uo.Render.Renderer).GetMethod("CopyFinished", Members)!.Invoke(native, [(IntPtr)1]));
            typeof(Uo.Render.Renderer).GetMethod("Refused", Members)!.Invoke(native, ["a map"]);
            Assert.False(native.DeviceIsLost);
            SDL3.SDL.SDL_ClearError();
        }

        // it is told of the frame's submit, and looks for its fences there: the host is in the middle of it
        [Fact]
        public void AFenceOfTheWorld_ThatFailsInsideTheSubmit_IsALoss()
        {
            SdlGpuHost host = Start();
            Uo.Render.Renderer native = NativeRenderer(host);
            MethodInfo finished = typeof(Uo.Render.Renderer).GetMethod("CopyFinished", Members)!;
            var copies = new CopyRetirement(fence => (bool)finished.Invoke(native, BindingFlags.DoNotWrapExceptions, null, [fence], null)!, _ => Assert.Fail("released"));
            Set(native, "_copies", copies);
            var world = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
            Set(world, "Renderer", native);
            var renderer = (GpuWorldRenderer)typeof(GpuWorldRenderer).GetConstructors(Members)[0].Invoke([host, null]);
            Set(renderer, "_world", world);
            host.SubmitReceiver = renderer;
            copies.Staged = true;
            Frame(host);
            Assert.Equal(1, copies.PendingFences);
            IsLost(host);
            IsLeftAlone(host);
            SDL3.SDL.SDL_ClearError();
        }

        // The world's own calls to SDL_GPU go past the host. The one here has no parts, so any use of it throws.
        [Fact]
        public void TheGpuWorld_IsLeftAlone_AfterTheLoss()
        {
            const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            SdlGpuHost host = Start();
            GfxTarget target = host.Gfx.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            var renderer = (GpuWorldRenderer)typeof(GpuWorldRenderer).GetConstructors(Fields)[0].Invoke([host, null]);
            FieldInfo world = typeof(GpuWorldRenderer).GetField("_world", Fields)!;
            object lost = RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
            using var workers = new WorkerPool(1);
            typeof(WorldRenderer).GetField("Renderer", Fields)!.SetValue(lost, RuntimeHelpers.GetUninitializedObject(typeof(Uo.Render.Renderer)));
            typeof(WorldRenderer).GetField("Workers", Fields)!.SetValue(lost, workers);
            typeof(WorldRenderer).GetField("_ownsWorkers", Fields)!.SetValue(lost, true);
            world.SetValue(renderer, lost);
            host.Gfx.NoteLoss("test");
            IsLost(host);

            Assert.False(renderer.Render<OrdinarySubmission>(target, default, false));
            Assert.False(renderer.Render<OrdinarySubmission>(target, default, false, streamOnly: true));
            Assert.False(renderer.TryEnsureFacet(0, out string error));
            Assert.Null(error); // or the client would end with "could not start"
            renderer.Dispose();
            Assert.Null(world.GetValue(renderer));
            Assert.All((Thread[])typeof(WorkerPool).GetField("_threads", Fields)!.GetValue(workers), t => Assert.False(t.IsAlive)); // and the pack's files are closed
            Assert.Empty(Used());
        }
    }
}
