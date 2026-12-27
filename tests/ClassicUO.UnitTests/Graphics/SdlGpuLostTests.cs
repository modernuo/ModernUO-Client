// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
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

        [Theory]
        [InlineData("vulkan", "the reason", SdlGpuHost.MostLostFrames)]
        [InlineData("direct3d12", "", SdlGpuHost.MostLostFrames)]
        [InlineData("vulkan", VulkanText, 1)]
        [InlineData("direct3d12", Direct3DText, 1)]
        public void AFailedSubmit_IsALoss_WhateverTheText(string driver, string text, int frames)
        {
            SdlGpuHost host = Start(driver);
            Frame(host);
            Assert.Equal((false, false), (host.PresentFailed, host.FrameLost));
            (_gpu.FailSubmits, _gpu.Reason) = (true, text);

            for (int i = 1; i < frames; i++)
            {
                Frame(host);
                Assert.Equal((true, true, false), (host.PresentFailed, host.FrameLost, host.Gfx.IsLost));
                Assert.Null(host.Gfx.LostReason);
                Assert.True(host.BeginFrame());
            }

            Frame(host);
            IsLost(host);
            Assert.Contains(text, host.Gfx.LostReason);
            Assert.False(host.BeginFrame());
            Assert.Equal((false, false), (host.PresentFailed, host.FrameLost)); // it is not drawn again
            host.Present();
            host.Dispose();
            Assert.Empty(Used());
        }

        [Fact]
        public void AFailedAcquire_IsALoss_ButAMissingTextureIsNot()
        {
            SdlGpuHost host = Start();
            _gpu.NoTexture = true;

            for (int i = 0; i < 50; i++)
            {
                Frame(host);
                Assert.Equal((true, false), (host.PresentFailed, host.FrameLost)); // the targets have what was drawn
            }

            (_gpu.NoTexture, _gpu.Minimised) = (false, true);

            for (int i = 0; i < 50; i++)
            {
                Frame(host);
            }

            Assert.False(host.Gfx.IsLost);
            (_gpu.Minimised, _gpu.FailSwapchain) = (false, true);

            for (int i = 0; i < SdlGpuHost.MostLostFrames; i++)
            {
                Assert.False(host.Gfx.IsLost);
                Frame(host);
            }

            IsLost(host);
            Assert.Contains(_gpu.Reason, host.Gfx.LostReason);
            Assert.Contains("lost a frame", Assert.Single(_log)); // the client logs the loss
        }

        // SDL gives no command buffer: neither the uploads nor the drawing have one
        [Fact]
        public void NoCommandBuffer_IsALostFrame_CountedOnce()
        {
            SdlGpuHost host = Start();
            GfxTexture art = host.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8);
            _gpu.FailAcquire = true;

            for (int i = 0; i < SdlGpuHost.MostLostFrames; i++)
            {
                Assert.False(host.Gfx.IsLost);
                host.Gfx.Update(art, new Rectangle(0, 0, 4, 4), new byte[64]);
                Frame(host);
            }

            Assert.True(host.Gfx.IsLost);
        }

        // SDL keeps something of each lost frame, so what matters is how many there are, not that they follow each other
        [Theory]
        [InlineData(SdlGpuHost.GoodFrames, false)]
        [InlineData(SdlGpuHost.GoodFrames - 1, true)]
        public void LostFrames_AreForgotten_AfterManyGoodOnes(int good, bool lost)
        {
            SdlGpuHost host = Start();

            for (int i = 0; i < SdlGpuHost.MostLostFrames; i++)
            {
                for (int j = 0; j < good; j++)
                {
                    Frame(host);
                }

                _gpu.FailSubmits = true;
                Frame(host);
                _gpu.FailSubmits = false;
            }

            Assert.Equal(lost, host.Gfx.IsLost);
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
        public void OnlyALostDevice_IsNamedByItsText(string text, bool loss) => Assert.Equal(loss, SdlGpuGfxDevice.NamesLoss(text));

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

        [Fact]
        public void AWindowThatCannotBeClaimedAgain_IsALoss()
        {
            SdlGpuHost host = Start("direct3d12");
            _gpu.FailPresentMode = _gpu.FailClaim = true;
            host.SetVSync(false);
            IsLost(host);
            Assert.Contains(_gpu.Reason, host.Gfx.LostReason);
            Assert.False(host.VSyncInForce);
            host.Present();
            host.Dispose();
            Assert.Empty(Used());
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
                ["CheckDisplay"] = () => host.CheckDisplay(1, 2),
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

        // The world's own calls to SDL_GPU go past the host. The one here has no parts, so any use of it throws.
        [Fact]
        public void TheGpuWorld_IsLeftAlone_AfterTheLoss()
        {
            const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            SdlGpuHost host = Start();
            GfxTarget target = host.Gfx.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            var renderer = (GpuWorldRenderer)typeof(GpuWorldRenderer).GetConstructors(Fields)[0].Invoke([host, null]);
            FieldInfo world = typeof(GpuWorldRenderer).GetField("_world", Fields)!;
            world.SetValue(renderer, RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer)));
            host.Gfx.NoteLoss("test");
            IsLost(host);

            Assert.False(renderer.Render<OrdinarySubmission>(target, default, false));
            Assert.False(renderer.Render<OrdinarySubmission>(target, default, false, streamOnly: true));
            Assert.False(renderer.TryEnsureFacet(0, out string error));
            Assert.Null(error); // or the client would end with "could not start"
            renderer.Dispose();
            Assert.Null(world.GetValue(renderer));
            Assert.Empty(Used());
        }
    }
}
