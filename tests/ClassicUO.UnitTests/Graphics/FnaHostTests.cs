// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    public sealed class FnaHostTests
    {
        private readonly FakeFnaHostDevice _fna = new();

        private FnaHost Started(bool vsync = true, bool mailbox = false)
        {
            var host = new FnaHost(_fna, vsync, mailbox);
            host.CreateDevice(5, 800, 480, new byte[3]);
            _fna.Take();

            return host;
        }

        [Fact]
        public void A_Frame_Begins_Only_With_A_Device()
        {
            GfxHost host = new FnaHost(_fna, true, false);
            Assert.Equal(2ul, host.PrepareWindow());
            Assert.False(host.BeginFrame());

            host.CreateDevice(5, 800, 480, new byte[3]);
            _fna.Take();

            Assert.True(host.BeginFrame());
            host.Present();
            Assert.Equal(new[] { "present" }, _fna.Take());
        }

        [Fact]
        public void The_Mailbox_Hint_Is_Set_Before_The_Device_Is_Made_Which_Reads_It()
        {
            var host = new FnaHost(_fna, false, true);

            Assert.True(_fna.MailboxHint);
            Assert.False(_fna.WantedVSync);
            Assert.False(host.HasDevice);
            Assert.Null(host.Gfx);

            Assert.Same(_fna.Recording, host.CreateDevice(5, 800, 480, new byte[3]));

            Assert.True(host.HasDevice);
            // the backend hears of a reset before the host does, because it is made first
            Assert.Equal(new[] { "create 5 800x480", "gfx 3 True", "listen" }, _fna.Take());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Dispose_Hands_Out_No_Freed_Device(bool deviceOfTheGame)
        {
            _fna.OutlivesHost = deviceOfTheGame;
            FnaHost host = Started();
            string logged = FnaLog.Adapter;

            try
            {
                FnaLog.Adapter = "logged";

                host.Dispose();

                Assert.Equal(deviceOfTheGame ? _fna.GpuDevice : IntPtr.Zero, host.SdlGpuDevice);
                Assert.Equal(deviceOfTheGame ? "SDLGPU" : null, host.DriverName);

                if (!deviceOfTheGame) // the fake's pointer must not reach SDL
                {
                    Assert.Null(host.SdlGpuBackend);
                    Assert.Null(host.SdlGpuAdapterName);
                    Assert.Null(host.SdlGpuShaderFormats);
                    Assert.Null(host.AdapterName); // nor the name FNA3D logged for it
                }
            }
            finally
            {
                FnaLog.Adapter = logged;
            }
        }

        [Fact]
        public void A_Failed_Instancing_Probe_Means_No_Instancing()
        {
            _fna.InstancingThrows = true;
            var host = new FnaHost(_fna, true, false);
            host.CreateDevice(5, 800, 480, new byte[3]);

            Assert.Contains("gfx 3 False", _fna.Take());
        }

        [Fact]
        public void A_Resize_Resets_The_Device_Once_And_Only_If_The_Size_Is_Set()
        {
            FnaHost host = Started();
            int resets = 0;
            host.Reset += () => resets++;

            host.Resize(1024, 768);

            Assert.Equal(new[] { "apply" }, _fna.Take());
            Assert.Equal((1024, 768, 1024, 768, 1), (host.BackBufferWidth, host.BackBufferHeight, host.RequestedWidth, host.RequestedHeight, resets));
        }

        [Fact]
        public void VSync_Resets_The_Device_When_It_Changes()
        {
            FnaHost host = Started(vsync: true);
            Assert.Equal(PresentModeKind.Vsync, host.PresentMode);

            host.SetVSync(true);
            Assert.Empty(_fna.Take());

            host.SetVSync(false);
            Assert.Equal(new[] { "apply" }, _fna.Take());
            Assert.False(host.VSync);
            Assert.False(host.VSyncInForce);
            Assert.Equal(PresentModeKind.Immediate, host.PresentMode);
        }

        [Fact]
        public void Mailbox_Resets_The_Device_Only_With_VSync_And_Only_If_Asked()
        {
            FnaHost host = Started(vsync: true);

            host.SetMailbox(true, reset: false); // the device is lost: a reset would wait on it
            Assert.True(_fna.MailboxHint);
            Assert.Empty(_fna.Take());
            Assert.Equal(PresentModeKind.Vsync, host.PresentMode);

            host.SetMailbox(true, reset: true);
            Assert.Equal(new[] { "reset" }, _fna.Take());
            Assert.Equal(PresentModeKind.Mailbox, host.PresentMode);

            host.SetVSync(false);
            _fna.Take();
            host.SetMailbox(false, reset: true);
            Assert.Empty(_fna.Take());
        }

        [Fact]
        public void The_Present_Mode_Is_Current_When_The_Reset_Is_Told()
        {
            FnaHost host = Started(vsync: true);
            PresentModeKind seen = default;
            host.Reset += () => seen = host.PresentMode;

            host.SetMailbox(true, reset: true);

            Assert.Equal(PresentModeKind.Mailbox, seen);
        }

        [Theory]
        [InlineData(0, 2, (int)DisplayMove.Same)]
        [InlineData(1, 2, (int)DisplayMove.Moved)]
        [InlineData(1, 3, (int)DisplayMove.Unknown)]
        [InlineData(-1, 2, (int)DisplayMove.Unknown)]
        [InlineData(2, 2, (int)DisplayMove.Unknown)]
        public void A_Move_To_Another_Display_Resets_The_Device(int index, int count, int expected)
        {
            FnaHost host = Started();
            int resets = 0;
            host.Reset += () => resets++;

            Assert.Equal((DisplayMove)expected, host.CheckDisplay(index, count));
            Assert.Empty(_fna.Take());

            if (expected == (int)DisplayMove.Moved)
            {
                Assert.Equal("two", host.DisplayName(index));
                host.MoveToDisplay(index);
                Assert.Equal(new[] { "reset on 1" }, _fna.Take());
                Assert.Equal(1, resets);
                Assert.Equal(DisplayMove.Same, host.CheckDisplay(index, count));
            }
        }

        [Theory]
        [InlineData(FnaHost.SdlGpuDriver, "SDLGPU", 7)]
        [InlineData(2, "D3D11", 0)]
        [InlineData(0, "OpenGL", 0)]
        [InlineData(9, "type 9", 0)]
        public void The_SDL_GPU_Device_Is_There_Only_On_That_Driver(int type, string name, int device)
        {
            _fna.Type = type; // the union of the native struct holds another pointer on the other drivers

            FnaHost host = Started();

            Assert.Equal(name, host.DriverName);
            Assert.Equal((IntPtr)device, host.SdlGpuDevice);
        }

        // FNA3D's choice (XNAToSDL_PresentMode) by driver: SDL_GPU honours the hint where the window supports mailbox, else vsync;
        // D3D11/OpenGL (Legacy fallback) have no mailbox.
        [Theory]
        // SDL_GPU, vsync on
        [InlineData(true, true, true, true, true, (int)PresentModeKind.Mailbox)]
        [InlineData(true, true, true, false, true, (int)PresentModeKind.Vsync)]
        [InlineData(true, true, false, true, true, (int)PresentModeKind.Vsync)]
        // SDL_GPU, vsync off: immediate where supported, else vsync
        [InlineData(false, true, true, true, true, (int)PresentModeKind.Immediate)]
        [InlineData(false, true, false, false, false, (int)PresentModeKind.Vsync)]
        // D3D11/OpenGL: the hint and SDL_GPU support do not apply
        [InlineData(true, false, true, true, true, (int)PresentModeKind.Vsync)]
        [InlineData(false, false, true, true, false, (int)PresentModeKind.Immediate)]
        public void PresentModeFollowsFna3dChoice(bool vsync, bool sdlGpu, bool hint, bool mailboxSupported, bool immediateSupported, int expected)
            => Assert.Equal((PresentModeKind)expected, FnaHost.ChoosePresentMode(vsync, sdlGpu, hint, mailboxSupported, immediateSupported));

        [Fact]
        public void Without_The_SDL_GPU_Driver_There_Is_No_Mailbox()
        {
            _fna.Type = 2;

            Assert.Equal(PresentModeKind.Vsync, Started(vsync: true, mailbox: true).PresentMode);
        }

        [Fact]
        public void Dispose_Ends_The_Device_Once()
        {
            FnaHost host = Started();
            int resets = 0;
            host.Reset += () => resets++;

            host.Dispose();
            host.Dispose();

            Assert.Equal(new[] { "listen off", "dispose" }, _fna.Take());
            Assert.Equal(1, _fna.Recording.Disposals);
            Assert.Null(host.Gfx);
            _fna.ResetDevice();
            Assert.Equal(0, resets);
        }

        [Fact]
        public void Dispose_Without_A_Device_Does_Nothing()
        {
            var host = new FnaHost(_fna, true, false);
            host.Dispose();
            host.Dispose();

            Assert.Equal(new[] { "dispose" }, _fna.Take());
            Assert.Equal(0, _fna.Recording.Disposals);
        }

        [Fact]
        public void The_Screenshot_Is_The_Png_Of_The_Whole_Back_Buffer()
        {
            FnaHost host = Started();
            host.Resize(3, 2);
            _fna.Recording.BackBuffer = new Rectangle(0, 0, 3, 2);
            byte[] pixels = new byte[24];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i * 10 + 1);
            _fna.Recording.BackBufferPixels = pixels;
            using MemoryStream expected = new();
            string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

            try
            {
                host.SaveBackBuffer(path);

                FnaImage.SavePng(expected, 3, 2, pixels);
                Assert.Equal(expected.ToArray(), File.ReadAllBytes(path));
                Assert.Contains("read:null@0,0,3,2", _fna.Recording.Calls);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void A_Screenshot_That_Cannot_Be_Read_Leaves_No_File(bool empty)
        {
            FnaHost host = Started();
            if (empty) host.Resize(0, 0);
            else _fna.Recording.BackBuffer = new Rectangle(0, 0, 1, 1); // smaller than asked for: the read throws
            string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

            try
            {
                Assert.ThrowsAny<Exception>(() => host.SaveBackBuffer(path));
                Assert.False(File.Exists(path));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void A_Target_Of_Another_Backend_Has_No_SDL_GPU_Texture()
        {
            Assert.Equal(IntPtr.Zero, FnaHost.SdlGpuTexture(_fna.Recording.CreateTarget(8, 8, GfxFormat.Rgba8, GfxDepthBuffer.None, false)));
            Assert.Equal(IntPtr.Zero, FnaHost.SdlGpuTexture(null));
        }
    }
}
