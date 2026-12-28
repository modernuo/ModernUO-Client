// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Gles;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>device_recreate with OpenGL ES: the host, its device and all that it made go on in another context. As
    /// <see cref="DeviceRecreateTests"/> for SDL_GPU. The losses are made up, also on this PC's driver.</summary>
    [Collection(nameof(GpuDeviceCollection))]
    public sealed class GlesRecreateTests
    {
        private const int Window = GlesHostTests.System_.Window, Next = 15, Context = GlesHostTests.System_.Context, NewContext = 16;
        private static readonly GfxClear Black = new(new Vector4(0, 0, 0, 1));

        private readonly GlesHostTests.System_ _system = new();
        private readonly List<string> _log = new();
        private long _now = 1_000_000;

        private GlesHost Start(bool vsync = false)
        {
            var host = new GlesHost(_system, vsync, _log.Add);
            host.PrepareWindow();
            host.BindWindow(Window);
            ((GlesGfxDevice)host.CreateDevice(Window, 64, 32, null)).Milliseconds = () => _now;

            return host;
        }

        /// <returns>The OpenGL of the lost context.</returns>
        private FakeGl Lose(GlesHost host)
        {
            FakeGl lost = _system.Gl;
            lost.ResetStatus = 0x8254;
            _now += 60_000; // without vsync the host asks only now and then
            host.Present();
            Assert.True(host.Gfx.IsLost);
            Assert.True(lost.Told);
            NewGl();

            return lost;
        }

        // the next context has none of the objects of the last one
        private void NewGl()
        {
            _system.Gl = new FakeGl();
            _system.NextContext = _system.NextContext == Context ? NewContext : _system.NextContext + 1;
        }

        private static void Recreated(GlesHost host, int window = Next)
        {
            Assert.True(host.Recreate(window, false, null, null, out string reason), reason);
            Assert.Null(reason);
        }

        private static void Draw(GfxDevice device, GfxTexture art, GfxBuffer quads, GfxBuffer indices, GfxTarget into = null)
        {
            device.BeginPass(into, GfxLoad.Clear, GfxLoad.Clear, Black);
            device.SetPipeline(GfxProgram.Hue, GfxBlend.AlphaBlend, GfxDepth.Off, 0);
            device.SetUniforms(new GfxUniforms { ViewportSize = new Vector2(64, 32) });
            for (int slot = 0; slot < 3; slot++) device.Bind(slot, art, GfxSampler.PointClamp);
            device.DrawIndexed(quads, indices, 0, 6);
        }

        [Fact]
        public void EveryLiveObject_GoesOnInTheNewContext()
        {
            GlesHost host = Start();
            GfxDevice device = host.Gfx;
            device.CreateTexture(9, 9, GfxFormat.Rgba8).Dispose();
            GfxTexture gone = device.CreateTexture(5, 5, GfxFormat.Rgba8); // so that the names are others afterwards
            GfxBuffer goneToo = device.CreateBuffer(GfxBufferKind.Indices16, 6, true);
            GfxTexture art = device.CreateTexture(4, 4, GfxFormat.Rgba8), map = device.CreateTexture(6, 6, GfxFormat.Bgr565);
            GfxTarget target = device.CreateTarget(16, 8, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            GfxTarget plain = device.CreateTarget(12, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, false);
            GfxBuffer quads = device.CreateBuffer(GfxBufferKind.QuadVertices, 48 * 4, true), indices = device.CreateBuffer(GfxBufferKind.Indices16, 12, false);
            gone.Dispose();
            goneToo.Dispose();
            device.Update(art, new Rectangle(0, 0, 4, 4), new byte[64]);
            device.Write(quads, 0, new byte[48 * 4], GfxWrite.Discard);
            device.Write(indices, 0, new byte[12], GfxWrite.Discard);
            Draw(device, art, quads, indices, target);
            (uint name, uint bufferName) = (((GlesTexture)art).Id, ((GlesBuffer)indices).Id);
            FakeGl lost = Lose(host);
            Recreated(host);
            FakeGl gl = _system.Gl;

            Assert.Same(device, host.Gfx);
            Assert.False(device.IsLost);
            Assert.Null(device.LostReason);
            Assert.NotEqual(name, ((GlesTexture)art).Id);
            Assert.NotEqual(bufferName, ((GlesBuffer)indices).Id);
            Assert.Equal(new GfxTexture[] { art, map, plain, target }, device.LiveTextures.OrderBy(t => t.Width));
            Assert.Equal(new[] { indices, quads }, device.LiveBuffers.OrderBy(b => b.SizeInBytes));
            Assert.DoesNotContain(device.LiveTextures, t => t.HasContent);
            Assert.DoesNotContain(device.LiveBuffers, b => b.HasContent);
            Assert.Equal(new[] { (4, 4), (6, 6), (12, 8), (16, 8) }, gl.Textures.Values.Select(t => (t.Width, t.Height)).Order());
            Assert.Equal((Gl.DEPTH24_STENCIL8, 16, 8), Assert.Single(gl.Renderbuffers).Value);

            // all of it works, the static buffer takes its content once more
            device.Update(art, new Rectangle(0, 0, 4, 4), new byte[64]);
            device.Update(map, new Rectangle(0, 0, 6, 6), new byte[72]);
            Assert.True(device.Write(quads, 0, new byte[48 * 4], GfxWrite.Discard));
            Assert.True(device.Write(indices, 0, new byte[12], GfxWrite.Discard));
            Assert.Throws<InvalidOperationException>(() => device.Write(indices, 0, new byte[12], GfxWrite.Discard));
            Draw(device, art, quads, indices, target);
            Draw(device, target, quads, indices);
            FakeGl.Draw first = gl.Draws[^2], second = gl.Draws[^1];
            Assert.Equal((4, 4), Size(first.Textures[0]));
            Assert.Equal((16, 8), Size(gl.Framebuffers[first.Framebuffer].Colour));
            Assert.Equal((16, 8), Size(second.Textures[0]));
            Assert.Equal(0u, second.Framebuffer);
            Assert.Equal(new Rectangle(0, 0, 64, 32), second.Viewport);
            Assert.Equal(12, gl.Buffers[second.ElementBuffer].Data.Length);
            int swaps = Swaps;
            host.Present();
            Assert.Equal(swaps + 1, Swaps);

            foreach (IDisposable d in new IDisposable[] { art, map, plain, quads, indices }) d.Dispose();
            Assert.Same(target, Assert.Single(device.LiveTextures));
            Assert.Empty(device.LiveBuffers);
            host.Dispose();
            Assert.Empty(gl.Errors);
            Assert.Empty(lost.Errors);
            Assert.Empty(lost.AfterLoss);

            (int, int) Size(uint id) => (gl.Textures[id].Width, gl.Textures[id].Height);
        }

        private int Swaps => _system.Calls.Count(c => c == "swap");

        [Fact]
        public void ADisposedObject_IsNotMadeAgain_AndOneMadeInBetweenIs()
        {
            GlesHost host = Start();
            GfxTexture after = host.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8);
            GfxTarget target = host.Gfx.CreateTarget(4, 4, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            GfxBuffer buffer = host.Gfx.CreateBuffer(GfxBufferKind.Indices16, 12, true);
            FakeGl lost = Lose(host);
            after.Dispose(); // while there is no context
            target.Dispose();
            buffer.Dispose();
            Assert.Empty(host.Gfx.LiveTextures);
            Assert.Empty(host.Gfx.LiveBuffers);
            GfxTexture made = host.Gfx.CreateTexture(8, 8, GfxFormat.Rgba8);
            GfxTarget madeTarget = host.Gfx.CreateTarget(7, 7, GfxFormat.Rgba8, GfxDepthBuffer.Depth, true);
            GfxBuffer madeBuffer = host.Gfx.CreateBuffer(GfxBufferKind.Indices16, 12, true);
            Recreated(host);
            Assert.Equal(new[] { madeTarget, made }, host.Gfx.LiveTextures.OrderBy(t => t.Width));
            Assert.Same(madeBuffer, Assert.Single(host.Gfx.LiveBuffers));
            host.Gfx.Update(made, new Rectangle(0, 0, 1, 1), new byte[4]);
            host.Gfx.BeginPass(madeTarget, GfxLoad.Clear, GfxLoad.Clear, Black);
            Assert.NotEqual(0u, _system.Gl.DrawFramebuffer);
            host.Dispose();
            Assert.Empty(_system.Gl.Errors);
            Assert.Empty(lost.AfterLoss);
        }

        [Fact]
        public void TheLostContext_IsDestroyed_AfterTheNewOneWasMade()
        {
            GlesHost host = Start(vsync: true);
            Lose(host);
            _system.Calls.Clear();
            (_system.Forced, _system.Cleared) = (0, 0); // the new one has no vsync
            int resets = 0, made = 0;
            host.Reset += () => resets++;
            (int losses, int counted, int forgets) = (host.Gfx.Losses, host.Gfx.Resets, host.Gfx.Forgets);
            Assert.True(host.CanRecreate);
            Assert.True(host.Recreate(Next, false, () => made++, null, out _));
            Assert.Equal((IntPtr)Context, Assert.Single(_system.Destroyed));
            Assert.True(_system.Calls.IndexOf("context") < _system.Calls.IndexOf("destroy context"));
            Assert.DoesNotContain("destroy window", _system.Calls);
            Assert.True(_system.Cleared > 0); // GpuDeviceLost would take the text for the next loss
            Assert.Equal((0, 1, 1, 1, 1), (losses, host.Gfx.Losses, host.Gfx.Resets - counted, resets, made));
            Assert.NotEqual(forgets, host.Gfx.Forgets); // the batcher sets all its state again
            Assert.True(host.VSync);
            Assert.False(host.VSyncInForce);
            Assert.Equal(PresentModeKind.Immediate, host.PresentMode);
            Assert.Contains(_log, l => l.Contains("new context") && l.Contains("Card"));
            Assert.Equal(0, host.MemoryHeld);
            host.Dispose();
            Assert.Equal(new IntPtr[] { Context, NewContext }, _system.Destroyed);
        }

        // the loss came with a pass on a target open, and a clear that was not begun
        [Fact]
        public void TheRestOfTheLostFrame_DoesNotReachTheNewContext()
        {
            GlesHost host = Start();
            GfxTarget target = host.Gfx.CreateTarget(16, 8, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            host.Gfx.BeginPass(target, GfxLoad.Discard, GfxLoad.Discard, Black);
            host.Gfx.SetScissor(GfxClip.Rect, new Rectangle(1, 1, 2, 2));
            Lose(host);
            host.Resize(80, 40); // the window can change in between
            Recreated(host);
            Assert.Equal(new Rectangle(0, 0, 80, 40), host.Gfx.TargetBounds);
            Assert.Equal(new Rectangle(0, 0, 80, 40), host.Gfx.Viewport);
            target.Dispose(); // it is not current any more
            host.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, Black);
            Assert.Equal(0u, _system.Gl.DrawFramebuffer);
            host.Dispose();
            Assert.Empty(_system.Gl.Errors);
        }

        public static TheoryData<string> Refusals => new() { "no context", "another version", "no shader", "too large", "no texture", "no depth", "no buffer of the device", "no live buffer", "lost in between", "the caller", "lost in the caller" };

        [Theory]
        [MemberData(nameof(Refusals))]
        public void AfterAFailure_AllIsAsBefore_AndTheNextTryWorks(string how)
        {
            GlesHost host = Start();
            GfxTexture art = host.Gfx.CreateTexture(200, 4, GfxFormat.Rgba8);
            GfxTarget target = host.Gfx.CreateTarget(16, 8, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
            GfxBuffer buffer = host.Gfx.CreateBuffer(GfxBufferKind.QuadVertices, 48 * 4, true);
            FakeGl lost = Lose(host), gl = _system.Gl;
            string why = host.Gfx.LostReason, version = _system.Version;
            (int losses, int resets) = (host.Gfx.Losses, host.Gfx.Resets);
            (uint, uint, uint) names = (((GlesTexture)art).Id, ((GlesTarget)target).Framebuffer, ((GlesBuffer)buffer).Id);
            Func<GfxHost, string> more = null;
            int raised = 0, made = 0;
            host.Reset += () => raised++;

            switch (how)
            {
                case "no context": _system.Fails = "context"; break;
                case "another version": _system.Version = "4.6.0 desktop"; break;
                case "no shader": gl.RefusedShader = "main"; break;
                case "too large": gl.MaxTexture = 128; break;
                case "no texture": gl.NoMemoryIn = "glTexStorage2D"; break;
                case "no depth": gl.NoMemoryIn = "glRenderbufferStorage"; break;
                case "no buffer of the device": gl.NoMemoryIn = "glBufferData"; break;
                case "no live buffer": (gl.NoMemoryIn, gl.NoMemoryInCall) = ("glBufferData", 3); break; // after the two for the corners
                case "lost in between": gl.LostIn = "glTexStorage2D"; break;
                case "the caller": more = _ => "no room"; break;
                case "lost in the caller":
                    more = _ =>
                    {
                        gl.ResetStatus = 0x8255;

                        return null;
                    };
                    break;
            }

            Assert.False(host.Recreate(Next, false, () => made++, more, out string reason));
            Assert.False(string.IsNullOrEmpty(reason));
            Assert.Equal(how == "no context" ? 0 : 1, made);
            Assert.False(host.HoldsWindow); // the caller may destroy it
            Assert.Equal(how == "no context" ? [] : new IntPtr[] { NewContext }, _system.Destroyed);
            Assert.True(host.Gfx.IsLost);
            Assert.Equal(why, host.Gfx.LostReason);
            Assert.Equal((losses, resets, 0), (host.Gfx.Losses, host.Gfx.Resets, raised));
            Assert.Equal(names, (((GlesTexture)art).Id, ((GlesTarget)target).Framebuffer, ((GlesBuffer)buffer).Id));
            Assert.Equal(2, host.Gfx.LiveTextures.Count);
            int calls = gl.Count;
            host.Present();
            host.Gfx.Update(art, new Rectangle(0, 0, 1, 1), new byte[4]);
            Assert.Equal(calls, gl.Count); // the refused context is gone too

            (_system.Fails, _system.Version) = (null, version);
            NewGl();
            Recreated(host);
            Assert.False(host.Gfx.IsLost);
            Assert.Equal(losses + 1, host.Gfx.Losses);
            host.Gfx.Update(art, new Rectangle(0, 0, 1, 1), new byte[4]);
            host.Dispose();
            Assert.Empty(_system.Gl.Errors);
            Assert.Empty(lost.AfterLoss);
        }

        [Fact]
        public void ItCanBeLostAgain()
        {
            GlesHost host = Start();
            GfxTexture art = host.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8);

            for (int i = 1; i <= 5; i++)
            {
                Lose(host);
                Recreated(host, Next + i);
                Assert.Equal(i, host.Gfx.Losses);
                host.Gfx.Update(art, new Rectangle(0, 0, 4, 4), new byte[64]);
                Assert.True(host.BeginFrame());
                host.Present();
                Assert.Empty(_system.Gl.Errors);
            }

            Assert.Equal(new IntPtr[] { Context, 16, 17, 18, 19 }, _system.Destroyed);
        }

        // EGL wants every context gone before a new one is made, also when GL told of the loss at the same time
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AfterEglsLoss_TheOldContextGoesFirst_AndOnlyOnce(bool glToo)
        {
            GlesHost host = Start();
            GfxTexture art = host.Gfx.CreateTexture(4, 4, GfxFormat.Rgba8);
            FakeGl lost = _system.Gl;
            (_system.SwapFails, _system.Error) = (true, "eglSwapBuffers failed, reporting an error of EGL_CONTEXT_LOST");

            if (glToo)
            {
                (lost.LostIn, lost.SilentLoss) = ("glGetGraphicsResetStatus", true); // not before the swap
                lost.LostIn += "KHR";
            }

            host.Present();
            Assert.True(host.Gfx.IsLost);
            Assert.Contains(glToo ? "GUILTY" : "EGL_CONTEXT_LOST", host.Gfx.LostReason);
            NewGl();
            _system.SwapFails = false;
            _system.Calls.Clear();
            _system.Fails = "context";
            Assert.False(host.Recreate(Next, false, null, null, out _));
            Assert.Equal((IntPtr)Context, Assert.Single(_system.Destroyed));
            Assert.True(_system.Calls.IndexOf("destroy context") < _system.Calls.IndexOf("context"));
            Assert.NotNull(host.DriverName); // for the client's log line
            _system.Fails = null;
            Recreated(host);
            Assert.Single(_system.Destroyed);
            host.Gfx.Update(art, new Rectangle(0, 0, 4, 4), new byte[64]);
            Lose(host);
            Recreated(host, Next + 1); // an ordinary loss after it: the new one first again
            Assert.Equal(new IntPtr[] { Context, NewContext }, _system.Destroyed);
            host.Dispose();
            Assert.Null(host.DriverName);
            Assert.Equal(3, _system.Destroyed.Count);
            Assert.Empty(_system.Gl.Errors);
        }

        // GpuDeviceLost.Report: the client found the loss in SDL's error text, so it survives and wants a new device
        [Fact]
        public void ALossTheClientFound_CanBeRecoveredFrom()
        {
            GlesHost host = Start();
            FakeGl lost = _system.Gl;
            host.Gfx.NoteLoss("the client's words");
            host.Gfx.NoteLoss("a second one");
            lost.Told = true;
            Assert.True(host.Gfx.IsLost);
            Assert.Equal("the client's words", host.Gfx.LostReason);
            host.Present();
            NewGl();
            Recreated(host);
            Assert.False(host.Gfx.IsLost);
            host.Dispose();
            Assert.Empty(lost.AfterLoss);
        }

        // a gump that is opened later would not fit
        [Fact]
        public void ANewContextWithSmallTextures_IsRefusedByTheClient()
        {
            GlesHost host = Start();
            Lose(host);
            _system.Gl.MaxTexture = 2048;
            Assert.False(host.Recreate(Next, false, null, GameController.TooSmall, out string reason));
            Assert.Contains("2048", reason);
            NewGl();
            Assert.True(host.Recreate(Next, false, null, GameController.TooSmall, out reason), reason);
            host.Dispose();
        }

        // the check that waits without vsync does not wait for the lost context's time
        [Fact]
        public void ALossRightAfterTheNewContext_IsNoticedAtOnce()
        {
            GlesHost host = Start();
            host.Present(); // the next check is in some seconds
            host.Gfx.NoteLoss("made up");
            NewGl();
            Recreated(host);
            (_system.Gl.ResetStatus, _system.Gl.SilentLoss) = (0x8254, true); // no time has passed, and glGetError does not tell
            host.Present();
            Assert.True(host.Gfx.IsLost);
        }

        [Fact]
        public void WithoutALoss_ItIsAMistake()
        {
            using GlesHost host = Start();
            Assert.Throws<InvalidOperationException>(() => host.Recreate(Next, false, null, null, out _));
            Assert.Empty(_system.Destroyed);
        }

        // three contexts of the driver one after another: what is uploaded and drawn in each comes back
        [EsFact, Trait("Category", "GpuDevice")]
        public void OnThisPcsDriver_EachContextDrawsAgain() => GpuDevice.OnWindowThread(() =>
        {
            Assert.True(SDL3.SDL.SDL_InitSubSystem(SDL3.SDL.SDL_InitFlags.SDL_INIT_VIDEO), SDL3.SDL.SDL_GetError()); // without it the attributes do not count
            var system = new SdlGlWindowSystem();
            var windows = new List<IntPtr>();
            using var host = new GlesHost(system, false, _log.Add);
            GfxTexture art = null;
            GfxTarget target = null;

            try
            {
                for (byte turn = 0; turn < 3; turn++)
                {
                    host.PrepareWindow();
                    windows.Add(system.CreateHiddenWindow(64, 48));

                    if (turn == 0)
                    {
                        host.BindWindow(windows[0]);
                        host.CreateDevice(windows[0], 64, 48, null);
                        art = host.Gfx.CreateTexture(8, 8, GfxFormat.Rgba8);
                        target = host.Gfx.CreateTarget(16, 16, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, true);
                    }
                    else
                    {
                        ((GlesGfxDevice)host.Gfx).Lose("made up");
                        Assert.True(host.Recreate(windows[turn], false, null, null, out string reason), reason);
                    }

                    byte[] wanted = Enumerable.Range(0, 256).Select(i => (byte)(i * (turn + 3))).ToArray(), got = new byte[256];
                    host.Gfx.Update(art, new Rectangle(0, 0, 8, 8), wanted);
                    float red = (turn + 1) * 51 / 255f;
                    host.Gfx.BeginPass(target, GfxLoad.Clear, GfxLoad.Clear, new GfxClear(new Vector4(red, 0, 1, 1)));
                    Assert.True(host.Gfx.ReadPixels(target, new Rectangle(4, 4, 8, 8), got));
                    Assert.All(Enumerable.Range(0, 64), i => Assert.Equal((byte)((turn + 1) * 51), got[i * 4]));
                    host.Gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, Black);
                    host.Present();
                    Assert.False(host.Gfx.IsLost);
                }

                Assert.DoesNotContain(_log, l => l.Contains("error"));
            }
            finally
            {
                host.Dispose();
                windows.ForEach(system.DestroyWindow);
                SDL3.SDL.SDL_QuitSubSystem(SDL3.SDL.SDL_InitFlags.SDL_INIT_VIDEO);
            }
        });
    }
}
