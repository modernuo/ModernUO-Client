// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using ClassicUO.Graphics.Gles;
using ClassicUO.UnitTests.TestSupport;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>A lost OpenGL ES context. Every loss is made up in the recorded OpenGL: a real one would take the graphics card
    /// from other programs. What the client does then: OwnWindowClientTests.TheClientCloses_WithSettingsSaved.</summary>
    public sealed class GlesLostTests
    {
        private const uint Guilty = 0x8253, Innocent = 0x8254;
        private static readonly GfxClear Black = new(new Vector4(0, 0, 0, 1));

        private readonly GlesHostTests.System_ _system = new();
        private readonly List<string> _log = new();
        private long _now; // of the host's clock, in ms

        private GlesHost Start(bool vsync = false)
        {
            var host = new GlesHost(_system, vsync, _log.Add, Images.SavePng);
            host.PrepareWindow();
            host.BindWindow(GlesHostTests.System_.Window);
            ((GlesGfxDevice)host.CreateDevice(GlesHostTests.System_.Window, 800, 480, null)).Milliseconds = () => _now;

            return host;
        }

        private int Swaps => _system.Calls.Count(c => c == "swap");

        // ---- the signs ----

        [Theory]
        [InlineData("GL_KHR_robustness", Guilty, "GUILTY")]
        [InlineData("GL_EXT_robustness", Innocent, "INNOCENT")]
        [InlineData("GL_KHR_robustness GL_EXT_robustness", 0x8255u, "UNKNOWN")]
        [InlineData("GL_KHR_robustness", 0x1234u, "0x1234")]
        [InlineData("OpenGL ES 3.2", Guilty, "GUILTY")] // a part of that version, without an extension
        public void ALostContext_IsNoticedAtPresent(string extensions, uint status, string told)
        {
            bool core = extensions == "OpenGL ES 3.2";
            _system.Extensions = core ? "" : extensions;
            _system.Version = core ? "OpenGL ES 3.2 test" : _system.Version;
            using GlesHost host = Start();
            Assert.Contains(core ? extensions : extensions.Split(' ')[0], host.LossNotices);
            host.Present();
            Assert.False(host.Gfx.IsLost);
            Assert.Null(host.Gfx.LostReason);

            Assert.True(host.BeginFrame());
            _system.Gl.ResetStatus = status;
            _now += 999;
            host.Present();
            Assert.False(host.Gfx.IsLost); // not asked again yet
            _now += 1;
            host.Present();
            Assert.True(host.Gfx.IsLost);
            Assert.Contains(told, host.Gfx.LostReason);
            Assert.False(host.BeginFrame());
            int swaps = Swaps;
            host.Present();
            Assert.Equal(swaps, Swaps);
            Assert.Empty(_system.Gl.AfterLoss);
        }

        // EGL says it of a context without notices too
        [Fact]
        public void ASwapThatNamesALostContext_IsALoss()
        {
            _system.Extensions = "";
            using GlesHost host = Start();
            _system.SwapFails = true;
            _system.Error = "unable to show color buffer in an OS-native window (call to eglSwapBuffers failed, reporting an error of EGL_CONTEXT_LOST)";
            host.Present();
            Assert.True(host.Gfx.IsLost);
            Assert.Contains("EGL_CONTEXT_LOST", host.Gfx.LostReason);
        }

        [Theory]
        [InlineData("")]
        [InlineData("GL_KHR_robustness")]
        public void AnotherFailedSwap_IsNoLoss(string extensions)
        {
            _system.Extensions = extensions;
            using GlesHost host = Start();
            _system.SwapFails = true;

            for (int i = 0; i < 100; i++)
            {
                host.Present();
            }

            Assert.False(host.Gfx.IsLost);
            Assert.True(host.BeginFrame());
            Assert.Contains("could not present: the reason", Assert.Single(_log));
        }

        // WGL gives no reason, so the context is asked: at once, but not again for every swap that fails (a locked screen)
        [Fact]
        public void TheFirstFailedSwap_AsksAtOnce()
        {
            using GlesHost host = Start();
            host.Present();
            _system.Gl.ResetChecks = 0;
            _system.SwapFails = true;

            for (int i = 0; i < 10; i++)
            {
                host.Present();
            }

            Assert.Equal(1, _system.Gl.ResetChecks);
            _system.SwapFails = false;
            host.Present();
            _system.SwapFails = true;
            _system.Gl.ResetStatus = Guilty;
            host.Present();
            Assert.True(host.Gfx.IsLost);
            Assert.False(host.PresentFailed);
        }

        // the check of the frame's end hears of it before the swap: the first one, then every few seconds
        [Fact]
        public void TheErrorOfALostContext_IsALoss()
        {
            _system.Extensions = "";
            using GlesHost host = Start();

            for (int i = 0; i < 10; i++)
            {
                _system.Gl.PendingErrors.Enqueue(Gl.CONTEXT_LOST); // it may never stop
            }

            host.Present();
            Assert.True(host.Gfx.IsLost);
            Assert.Contains("GL_CONTEXT_LOST", host.Gfx.LostReason);
            Assert.Equal(0, Swaps);
            Assert.Empty(_system.Gl.AfterLoss);
        }

#if CUO_DEVTOOLS
        // CUO_SIMULATE_DEVICE_LOST
        [Fact]
        public void ASimulatedLoss_IsALoss()
        {
            using GlesHost host = Start();
            Assert.True(host.Gfx.SimulateLoss());
            _system.Gl.Told = true;
            host.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8).Dispose();
            host.Present();
            Assert.Contains("simulated", host.Gfx.LostReason);
            Assert.Empty(_system.Gl.AfterLoss);
            Assert.False(new RecordingGfxDevice().SimulateLoss());
        }
#endif

        /// <summary>A lost context gives no framebuffer: that must not count as a lack of memory, which ends the client.</summary>
        [Theory]
        [InlineData("glGetError")]
        [InlineData("glRenderbufferStorage")]
        [InlineData("glCheckFramebufferStatus")]
        public void ATargetRefusedByALostContext_IsTheLoss_AndNoFailure(string where)
        {
            using GlesHost host = Start();
            _system.Gl.LostIn = where;
            _system.Gl.SilentLoss = where == "glRenderbufferStorage"; // then only the framebuffer's status shows that something is wrong
            _system.Gl.FailTargets = _system.Gl.SilentLoss;
            using GfxTarget target = host.Gfx.CreateTarget(64, 32, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            Assert.NotNull(target);
            Assert.Null(host.Gfx.TargetError);
            Assert.True(host.Gfx.IsLost);
            Assert.Empty(_system.Gl.AfterLoss);
        }

        [Fact]
        public void APictureOfALostContext_MakesNoFile()
        {
            string path = Path.Combine(Path.GetTempPath(), $"cuo-lost-{Environment.ProcessId}.png");
            using GlesHost host = Start();
            GfxTarget target = host.Gfx.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, true);
            _system.Gl.ResetStatus = Guilty; // not told yet: what was read is worth nothing
            host.SaveBackBuffer(path);
            Assert.True(host.Gfx.IsLost);
            Images.SaveTarget(host.Gfx, path, target);
            Assert.False(File.Exists(path));
            Assert.Empty(_system.Gl.AfterLoss);
        }

        // the reset status says nothing, or cannot be asked: the pending error is the only sign
        [Theory]
        [InlineData("")]
        [InlineData("GL_KHR_robustness")]
        public void AReadBack_WithALossInTheErrors_GivesNoPixels(string extensions)
        {
            _system.Extensions = extensions;
            using GlesHost host = Start();
            host.Present();
            _now += 16;
            _system.Gl.PendingErrors.Enqueue(Gl.CONTEXT_LOST);
            Assert.False(host.Gfx.ReadPixels(null, new Rectangle(0, 0, 1, 1), new byte[4]));
            Assert.True(host.Gfx.IsLost);
            Assert.DoesNotContain(_system.Gl.AfterLoss, c => !c.StartsWith("glGetGraphicsResetStatus", StringComparison.Ordinal)); // it may be asked why
        }

        // ---- the kind of context ----

        [Theory]
        [InlineData("given", "GL_KHR_robustness")]
        [InlineData("refused", "none: the driver refused a context with them (the reason)")]
        [InlineData("no extension", "none: the driver has neither")]
        [InlineData("another strategy", "none: the driver made the context without them")]
        [InlineData("no function", "none: the driver names GL_KHR_robustness but has no function for it")]
        public void TheContext_IsMadeWithNotices_OrANormalOne_AsInTheProbe(string driver, string told)
        {
            switch (driver)
            {
                case "refused": _system.NoticesRefused = true; break;
                case "no extension": _system.Extensions = "GL_KHR_robustness_not GL_other"; break;
                case "another strategy": _system.Strategy = 0x8261; break;
                case "no function": _system.Gl.Missing = "glGetGraphicsResetStatusKHR"; break;
            }

            Assert.True(GlesHost.TryProbe(_system, out _, out string reason), reason);
            bool[] probe = _system.AskedForNotices.ToArray();
            _system.AskedForNotices.Clear();
            Assert.Equal(driver == "refused" ? new[] { true, false } : new[] { true }, probe);

            using GlesHost host = Start();
            Assert.Equal(probe, _system.AskedForNotices);
            Assert.StartsWith(told, host.LossNotices);
            _system.Gl.ResetChecks = 0;
            host.Present();
            Assert.Equal(driver == "given" ? 1 : 0, _system.Gl.ResetChecks);
            Assert.False(host.Gfx.IsLost);
        }

        // SDL does not pass its own attribute on to EGL (3.4.22), so the host gives EGL's; SDL frees the list
        [Fact]
        public void ForEgl_TheListAsksForNotices()
        {
            IntPtr list = SdlGlWindowSystem.EglNotices();

            try
            {
                var got = new int[5];
                Marshal.Copy(list, got, 0, got.Length);
                // robust access: true; the strategy: lose the context; the end (EGL_EXT_create_context_robustness)
                Assert.Equal(new[] { 0x30BF, 1, 0x3138, 0x31BF, 0x3038 }, got);
            }
            finally
            {
                SDL3.SDL.SDL_free(list);
            }
        }

        // ---- without a present ----

        [Fact]
        public void UpdatesThatPresentNothing_AskAtTheSameTimesAsPresents()
        {
            using GlesHost host = Start();
            host.Present();
            int Asked(Action check)
            {
                int before = _system.Gl.Count;
                check();

                return _system.Gl.Count - before;
            }

            _now = 999;
            Assert.Equal(0, Asked(host.CheckWithoutPresent));
            _now = 1000;
            Assert.Equal(1, Asked(host.CheckWithoutPresent));
            Assert.Equal(0, Asked(host.CheckWithoutPresent));
            Assert.Equal(0, Asked(host.Present));
            _now = 4999;
            Assert.Equal(1, Asked(host.Present));
            _now = 5000;
            Assert.Equal(1, Asked(host.CheckWithoutPresent)); // the errors
            Assert.Equal(0, Asked(host.Present));
        }

        // ---- the cost ----

        [Fact]
        public void TheChecks_AreFewCallsASecond_InEveryBuild_AndAllocateNothing()
        {
            using GlesHost host = Start();
            _system.Gl.Record = false;
            _system.Calls.EnsureCapacity(100_000); // the test's own list
            host.Present();
            int calls = _system.Gl.Count, checks = _system.Gl.ResetChecks;

            // Each of them waits for the driver's thread, and in every frame they make NVIDIA's driver give it up
            for (int i = 0; i < 1000; i++)
            {
                _now += 10;
                host.Present();
            }

            Assert.Equal(10, _system.Gl.ResetChecks - checks); // once a second
            Assert.Equal(10 + 2, _system.Gl.Count - calls); // and glGetError every 5 s

            AllocationAssert.Zero(() =>
            {
                _now += 500;
                host.Present();
            }, operationsPerBatch: 20);
        }

        // the question also waits until the swap is done; without it a frame more is queued
        [Fact]
        public void WithVsync_EveryFrameAsksAfterItsSwap()
        {
            using GlesHost host = Start(vsync: true);
            Assert.True(host.VSyncInForce);
            host.Present();
            _system.Gl.ResetChecks = 0;

            for (int i = 0; i < 10; i++)
            {
                host.Present();
            }

            Assert.Equal(10, _system.Gl.ResetChecks);
            host.SetVSync(false);
            _system.Gl.ResetChecks = 0;

            for (int i = 0; i < 10; i++)
            {
                host.Present();
            }

            Assert.Equal(1, _system.Gl.ResetChecks); // by the clock again
        }

        // ---- after it ----

        /// <summary>Everything the device and the host offer, by name, so that a new function fails here until it is added.</summary>
        [Fact]
        public void NoGlCall_AfterTheLoss()
        {
            GlesHost host = Start();
            GfxDevice device = host.Gfx;
            GfxTexture art = device.CreateTexture(16, 16, GfxFormat.Rgba8), page = device.CreateTexture(16, 16, GfxFormat.Rgba8);
            GfxTarget target = device.CreateTarget(64, 32, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            GfxTarget other = device.CreateTarget(64, 32, GfxFormat.Rgba8, GfxDepthBuffer.Depth, true);
            GfxBuffer quads = device.CreateBuffer(GfxBufferKind.QuadVertices, 48 * 4, true), indices = device.CreateBuffer(GfxBufferKind.Indices16, 12, true);
            GfxBuffer instances = device.CreateBuffer(GfxBufferKind.SpriteInstances, 44 * 4, true);
            device.Write(indices, 0, new byte[12], GfxWrite.Discard);
            Draw(); // the state is known, as in the middle of the game
            _system.Gl.ResetStatus = Guilty;
            _now += 1000;
            host.Present();
            Assert.True(_system.Gl.Told);
            int swaps = Swaps;
            string path = Path.Combine(Path.GetTempPath(), $"cuo-lost-{Environment.ProcessId}-2.png");
            var rect = new Rectangle(0, 0, 4, 4);
            var pixels = new byte[64];

            var calls = new Dictionary<string, Action>
            {
                ["CreateTexture"] = () => device.CreateTexture(8, 8, GfxFormat.Bgr565).Dispose(),
                ["Update"] = () => device.Update(art, rect, pixels),
                ["CreateTarget"] = () => device.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true)?.Dispose(),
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
                    device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, Black);
                },
                ["Clear"] = () => device.Clear(GfxClearParts.Colour | GfxClearParts.Depth | GfxClearParts.Stencil, new GfxClear(Vector4.One, 0.5f, 3)),
                ["SetViewport"] = () => device.SetViewport(rect),
                ["SetScissor"] = () => device.SetScissor(GfxClip.Rect, rect),
                ["SetPipeline"] = () => device.SetPipeline(GfxProgram.Hue, GfxBlend.Additive, GfxDepth.StencilNotEqual, 2),
                ["SetUniforms"] = () => device.SetUniforms(new GfxUniforms { ViewportSize = new Vector2(3, 3) }),
                ["Bind"] = () => device.Bind(0, page, GfxSampler.LinearClamp),
                ["DrawIndexed"] = Draw,
                ["DrawInstanced"] = () =>
                {
                    device.SetPipeline(GfxProgram.HueInstanced, GfxBlend.AlphaBlend, GfxDepth.Off, 0);
                    device.DrawInstanced(instances, 0, 2);
                },
                ["ReadPixels"] = () =>
                {
                    Assert.False(device.ReadPixels(target, rect, pixels));
                    Assert.False(device.ReadPixels(null, rect, pixels));
                },
                ["ForgetState"] = () =>
                {
                    device.ForgetState();
                    Draw();
                },
                ["Supports"] = () => device.Supports(GfxFormat.Rgba8, true),
#if CUO_DEVTOOLS
                ["HeldTexture"] = () => device.HeldTexture(0),
                ["SimulateLoss"] = () => device.SimulateLoss(),
#endif
                ["PrepareLandClip"] = () => device.PrepareLandClip(),
                ["LostByFailure"] = () => device.LostByFailure(),
                ["Owns"] = () => device.Owns(target),
                ["Dispose"] = null // at the end
            };

            var hostCalls = new Dictionary<string, Action>
            {
                ["PrepareWindow"] = null, ["BindWindow"] = null, ["CreateDevice"] = null, ["Recreate"] = null, ["Dispose"] = null, // the start and the end
                ["EndStart"] = host.EndStart,
                ["BeginFrame"] = () => Assert.False(host.BeginFrame()),
                ["Present"] = host.Present,
                ["CheckWithoutPresent"] = host.CheckWithoutPresent,
                ["CheckNow"] = host.CheckNow,
                ["WillRead"] = () => host.WillRead(),
                ["SetVSync"] = () =>
                {
                    host.SetVSync(!host.VSync);
                    Assert.DoesNotContain(_system.Calls, c => c == "interval 1");
                },
                ["SetMailbox"] = () => host.SetMailbox(true, true),
                ["Resize"] = () => host.Resize(900, 500),
                ["SaveBackBuffer"] = () => host.SaveBackBuffer(path),
                ["DisplayName"] = () => host.DisplayName(0),
                ["CheckDisplay"] = () => host.CheckDisplay(1, 2),
                ["MoveToDisplay"] = () => host.MoveToDisplay(1),
                ["SdlGpuTextureOf"] = () => Assert.Equal(IntPtr.Zero, host.SdlGpuTextureOf(null)), // nothing for the GPU renderer
                ["FrameCommands"] = () => Assert.Equal(IntPtr.Zero, host.FrameCommands())
            };

            calls["NoteLoss"] = () => device.NoteLoss("again");
            Assert.Equal(PublicMethods(typeof(GfxDevice)), calls.Keys.Order());
            Assert.Equal(PublicMethods(typeof(GfxHost)), hostCalls.Keys.Order());

            var guilty = new List<string>();

            foreach ((string name, Action call) in calls.Concat(hostCalls))
            {
                call?.Invoke();

                if (_system.Gl.AfterLoss.Count != 0)
                {
                    guilty.Add($"{name}: {string.Join(", ", _system.Gl.AfterLoss)}");
                    _system.Gl.AfterLoss.Clear();
                }
            }

            Assert.True(guilty.Count == 0, string.Join(Environment.NewLine, guilty));

            // every owner lets go, before and after the device's end
            device.BeginPass(null, GfxLoad.Discard, GfxLoad.Discard, Black);

            foreach (IDisposable resource in new IDisposable[] { art, target, quads, indices, instances })
            {
                resource.Dispose();
            }

            string driver = host.DriverName;
            Assert.StartsWith("OpenGL ES", driver);
            host.Dispose();
            page.Dispose();
            other.Dispose();
            Assert.Empty(_system.Gl.AfterLoss);
            Assert.Equal(swaps, Swaps);
            Assert.False(File.Exists(path));
            Assert.Equal(new[] { "destroy context", "reset attributes" }, _system.Calls.TakeLast(2)); // SDL's, as the specification asks

            void Draw()
            {
                device.BeginPass(target, GfxLoad.Clear, GfxLoad.Clear, Black);
                device.SetPipeline(GfxProgram.Hue, GfxBlend.AlphaBlend, GfxDepth.Off, 0);
                device.SetUniforms(new GfxUniforms { ViewportSize = new Vector2(64, 32) });
                device.Bind(0, art, GfxSampler.PointClamp);
                device.Bind(1, page, GfxSampler.PointClamp);
                device.Bind(2, page, GfxSampler.PointClamp);
                device.DrawIndexed(quads, indices, 0, 6);
            }

            static IEnumerable<string> PublicMethods(Type type) => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName).Select(m => m.Name).Distinct().Order();
        }
    }
}
