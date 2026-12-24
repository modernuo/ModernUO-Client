// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using SDL3;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>Real graphics devices run without other test classes beside them; leave them out with
    /// <c>--filter Category!=GpuDevice</c>.</summary>
    [CollectionDefinition(nameof(GpuDeviceCollection), DisableParallelization = true)]
    public sealed class GpuDeviceCollection { }

    /// <summary>The device on a window of ours, with real devices on windows that are never shown.</summary>
    [Collection(nameof(GpuDeviceCollection))]
    public sealed class FnaWindowDeviceTests
    {
        private sealed class DeviceFactAttribute : FactAttribute
        {
            private static readonly Lazy<string> _reason = new(Reason);

            public DeviceFactAttribute() => Skip = _reason.Value;

            // asked beforehand: outside Windows, an error that FNA throws through FNA3D ends the process
            private static string Reason()
            {
                if (OperatingSystem.IsMacOS())
                {
                    return "macOS makes windows on the main thread only, which the test host keeps";
                }

                if (!FnaDllMap.TryLoadFna3d(out _))
                {
                    return "the FNA3D native library is not next to the tests";
                }

                if (OperatingSystem.IsWindows())
                {
                    return FnaHost.FallbackDriver() == "D3D11" ? null : "no graphics driver that FNA3D can use";
                }

                return FnaHost.ProbeSdlGpu(out string reason) ? null : $"no display or no graphics driver: {reason}";
            }
        }

        // SDL wants its windows used on the thread that made them; the first one is also SDL's own
        private static readonly Lazy<BlockingCollection<Action>> _windowThread = new(() =>
        {
            var work = new BlockingCollection<Action>();
            new Thread(() =>
            {
                foreach (Action action in work.GetConsumingEnumerable()) action();
            }) { IsBackground = true, Name = "test windows" }.Start();

            return work;
        });

        // far above the slowest run seen (under 4 minutes, in the graphics driver): only a stuck thread takes longer
        private static readonly TimeSpan _limit = TimeSpan.FromMinutes(6);
        private static volatile bool _stuck;

        private static void OnWindowThread(Action test)
        {
            Assert.False(_stuck, "the window thread is still stuck in an earlier device test");
            ExceptionDispatchInfo failure = null;
            var done = new ManualResetEventSlim(); // not disposed: a stuck test may still set it
            _windowThread.Value.Add(() =>
            {
                try { test(); }
                catch (Exception e) { failure = ExceptionDispatchInfo.Capture(e); }
                finally { done.Set(); }
            });
            _stuck = !done.Wait(_limit);
            Assert.False(_stuck, $"the device test did not end within {_limit.TotalMinutes} minutes: stuck in SDL, FNA3D or the graphics driver?");
            failure?.Throw();
        }

        private static byte[] Shaders() => ClassicUO.Renderer.Resources.GetUOShader().ToArray();

        private sealed class Rig : IDisposable
        {
            public readonly IntPtr Window;
            public readonly FnaWindowDevice Device;
            public readonly FnaHost Host;
            public int Resets; // of FNA's device

            public Rig(bool vsync = false, Func<uint[]> displays = null)
            {
                FnaHost.StartPlatform();
                Device = displays == null ? new FnaWindowDevice() : new FnaWindowDevice(displays);
                Host = new FnaHost(Device, vsync, false);
                Window = SDL.SDL_CreateWindow("test", 320, 200, SDL.SDL_WindowFlags.SDL_WINDOW_HIDDEN | (SDL.SDL_WindowFlags)Host.PrepareWindow());
                Assert.NotEqual(IntPtr.Zero, Window);
                Assert.False(Host.HasDevice);
                Assert.False(Host.BeginFrame());
                Host.CreateDevice(Window, 320, 200, Shaders());
                Device.Native.DeviceReset += (_, _) => Resets++;
            }

            public (int, int, int, int) Place()
            {
                SDL.SDL_GetWindowSize(Window, out int w, out int h);
                SDL.SDL_GetWindowPosition(Window, out int x, out int y);

                return (x, y, w, h);
            }

            public void Dispose()
            {
                Host.Dispose();
                SDL.SDL_DestroyWindow(Window);
            }
        }

        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void Create_Resets_No_Second_Time() => OnWindowThread(() =>
        {
            using var rig = new Rig();

            Assert.True(rig.Host.HasDevice);
            Assert.Equal((320, 200), (rig.Host.BackBufferWidth, rig.Host.BackBufferHeight));
            Assert.Equal((320, 200), (rig.Host.RequestedWidth, rig.Host.RequestedHeight));
            Assert.NotNull(rig.Host.DriverName);
            Assert.Equal(0, rig.Resets);
            Assert.Equal(0, rig.Host.Gfx.Resets);

            rig.Device.ApplyChanges(); // the settings from before the device count as applied, not as FNA's manager has it
            Assert.True(rig.Host.BeginFrame());
            rig.Host.Present();
            Assert.Equal(0, rig.Resets);
        });

        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void Resize_Resets_The_Device_And_Never_Touches_The_Window() => OnWindowThread(() =>
        {
            using var rig = new Rig();
            var place = rig.Place();
            Rectangle seen = default;
            rig.Host.Reset += () => seen = rig.Host.Gfx.Viewport;

            rig.Host.Resize(641, 481);

            Assert.Equal(1, rig.Resets);
            Assert.Equal(new Rectangle(0, 0, 641, 481), seen);
            Assert.Equal((641, 481), (rig.Host.BackBufferWidth, rig.Host.BackBufferHeight));
            Assert.Equal(place, rig.Place());
        });

        // GraphicsDevice.Reset leaves FNA3D with the old viewport; every pass sets its own, but a draw between them does not
        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void A_Draw_After_A_Resize_Reaches_The_Whole_Back_Buffer() => OnWindowThread(() =>
        {
            using var rig = new Rig();
            GfxDevice gfx = rig.Host.Gfx;
            using var batcher = new UltimaBatcher2D(gfx);
            using GfxTexture red = gfx.CreateTexture(1, 1, GfxFormat.Rgba8);
            gfx.Update(red, new Rectangle(0, 0, 1, 1), new byte[] { 255, 0, 0, 255 });
            gfx.BeginPass(null, GfxLoad.Clear, GfxLoad.Clear, default);

            rig.Host.Resize(640, 400);
            batcher.Begin();
            batcher.Draw(red, new Rectangle(0, 0, 640, 400), new Vector3(0, 0, 1), 0f);
            batcher.End();
            var pixel = new byte[4];

            gfx.ReadPixels(null, new Rectangle(639, 399, 1, 1), pixel);

            Assert.Equal(new byte[] { 255, 0, 0 }, pixel.Take(3));
        });

        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void A_Failed_Reset_Keeps_The_Pending_Change() => OnWindowThread(() =>
        {
            using var rig = new Rig();
            bool fail = true;
            rig.Device.Native.DeviceResetting += (_, _) =>
            {
                if (fail)
                {
                    fail = false;

                    throw new InvalidOperationException("no reset");
                }
            };

            Assert.Throws<InvalidOperationException>(() => rig.Host.Resize(640, 400));
            Assert.Equal(0, rig.Resets);
            rig.Device.ApplyChanges();

            Assert.Equal(1, rig.Resets);
            Assert.Equal((640, 400), (rig.Host.BackBufferWidth, rig.Host.BackBufferHeight));
        });

        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void VSync_Change_Resets_Once() => OnWindowThread(() =>
        {
            using var rig = new Rig(vsync: false);
            Assert.False(rig.Host.VSyncInForce);

            rig.Host.SetVSync(false);
            Assert.Equal(0, rig.Resets);

            rig.Host.SetVSync(true);
            Assert.Equal(1, rig.Resets);
            Assert.True(rig.Host.VSyncInForce);
            Assert.Equal((320, 200), (rig.Host.BackBufferWidth, rig.Host.BackBufferHeight));

            rig.Host.SetMailbox(true, reset: true);
            Assert.Equal(2, rig.Resets);
        });

        [Theory]
        [InlineData(0, 200)]
        [InlineData(320, 0)]
        [InlineData(-1, 200)]
        public void Zero_Size_Is_Refused_Before_Fna(int width, int height)
        {
            var device = new FnaWindowDevice(); // no platform, no device: FNA is not reached

            Assert.Throws<ArgumentOutOfRangeException>(() => device.Create(1, width, height));
            Assert.False(device.Exists);

            device.WantSize(10, 20);
            Assert.Throws<ArgumentOutOfRangeException>(() => device.WantSize(width, height));
            Assert.Equal((10, 20), (device.WantedWidth, device.WantedHeight)); // nothing of the refused size is left for the next reset
        }

        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void Is_On_Display_Follows_The_Sdl_Display_Id() => OnWindowThread(() =>
        {
            const uint other = 0xfffffff0;
            uint[] displays = null;
            using var rig = new Rig(displays: () => displays);
            uint own = SDL.SDL_GetDisplayForWindow(rig.Window);

            displays = new[] { own, other };
            Assert.Equal(DisplayMove.Same, rig.Host.CheckDisplay(0, 2));
            Assert.Equal(DisplayMove.Moved, rig.Host.CheckDisplay(1, 2));
            Assert.Equal(DisplayMove.Unknown, rig.Host.CheckDisplay(0, 1));

            displays = new[] { other, own }; // the same display at another place in the list
            Assert.Equal(DisplayMove.Same, rig.Host.CheckDisplay(1, 2));

            rig.Host.MoveToDisplay(0);
            Assert.Equal(1, rig.Resets);
            Assert.Equal(DisplayMove.Same, rig.Host.CheckDisplay(0, 2));
            Assert.Equal(DisplayMove.Moved, rig.Host.CheckDisplay(1, 2));
        });

        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void Dispose_Ends_Fnas_Device() => OnWindowThread(() =>
        {
            var rig = new Rig();
            bool ended = false;
            rig.Device.Native.Disposing += (_, _) => ended = true;

            rig.Dispose();

            Assert.True(ended);
            Assert.False(rig.Host.HasDevice);
            Assert.Null(rig.Host.Gfx);
            Assert.Equal(IntPtr.Zero, rig.Host.SdlGpuDevice);
            Assert.Null(rig.Host.DriverName);
            Assert.Null(rig.Host.AdapterName);
        });

        // The game makes its window hidden and shows it only when it runs. One device at a time: OpenGL's belongs to the thread.
        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void Presentation_Values_Equal_The_Managers() => OnWindowThread(() =>
        {
            string[] theirs, ours;

            using (var game = new Microsoft.Xna.Framework.Game())
            {
                var manager = new GraphicsDeviceManager(game);
                using IDisposable device = manager; // before the window; a game that never ran does not do it
                using var host = new FnaHost(manager, true, false);
                manager.ApplyChanges(); // as the game's start: makes the device
                host.CreateDevice(game.Window.Handle, 0, 0, Shaders());
                theirs = Values(host, () => manager.GraphicsDevice.PresentationParameters, game.Window.Handle);
            }

            using (var rig = new Rig(vsync: true))
            {
                ours = Values(rig.Host, () => rig.Device.Native.PresentationParameters, rig.Window);
            }

            Assert.Equal(theirs, ours);

            foreach (string value in new[] { "DepthStencilFormat Depth24Stencil8", "RenderTargetUsage DiscardContents", "MultiSampleCount 0", "IsFullScreen False",
                "PresentationInterval One", "DeviceWindowHandle True" })
            {
                Assert.Contains("made: " + value, ours);
            }

            Assert.Contains("vsync off: PresentationInterval Immediate", ours);
            Assert.Contains("resized: BackBufferWidth 640", ours);
        });

        private static string[] Values(FnaHost host, Func<object> parameters, IntPtr window)
        {
            var values = new List<string>();
            Add("made", size: false); // the game's first size is always 800x480
            host.Resize(640, 400);
            Add("resized", size: true);
            host.SetVSync(false);
            Add("vsync off", size: true);
            values.Add($"{host.DriverName} {host.PresentMode}");
            values.AddRange(Enumerable.Range(0, host.DisplayCount).Select(host.DisplayName));

            return values.ToArray();

            void Add(string when, bool size)
            {
                object settings = parameters();

                foreach (var p in settings.GetType().GetProperties().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    object value = p.GetValue(settings);

                    if (size || p.Name is not ("BackBufferWidth" or "BackBufferHeight" or "Bounds"))
                    {
                        values.Add($"{when}: {p.Name} {(p.Name == "DeviceWindowHandle" ? window.Equals(value) : value)}");
                    }
                }
            }
        }
    }
}
