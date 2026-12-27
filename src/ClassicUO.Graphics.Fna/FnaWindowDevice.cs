// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;
using SDL3;

namespace ClassicUO.Graphics.Fna
{
    /// <summary>A GraphicsDevice on a window of ours, without FNA's Game and manager. Nothing here changes the window. The
    /// displays are SDL's: FNA updates its adapters only in its own event loop.</summary>
    internal sealed partial class FnaWindowDevice : FnaHostDevice
    {
        [LibraryImport("FNA3D")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        private static partial uint FNA3D_PrepareWindowAttributes();

        private readonly Func<uint[]> _displays;
        private GraphicsDevice _device;
        private int _width, _height;
        private bool _vsync, _changed;
        private uint _display; // SDL's id of the one the device was made for or last moved to

        public FnaWindowDevice() : this(SdlDisplays)
        {
        }

        internal FnaWindowDevice(Func<uint[]> displays) => _displays = displays;

        internal override GraphicsDevice Native => _device;

        public override ulong PrepareWindow()
        {
            CheckPlatform();

            // FNA's callback throws through FNA3D when no driver starts, and NativeAOT ends the process there
            ulong flags = FnaErrorHook.Collect(static () => FNA3D_PrepareWindowAttributes(), out string error);

            return error == null ? flags : throw new NoSuitableGraphicsDeviceException(error);
        }

        public override void Create(IntPtr window, int width, int height)
        {
            WantSize(width, height);
            CheckPlatform();

            if (_device != null)
            {
                throw new InvalidOperationException("The device exists already");
            }

            var settings = new PresentationParameters
            {
                DeviceWindowHandle = window,
                IsFullScreen = false, // FNA's default is true
                BackBufferFormat = SurfaceFormat.Color,
                DepthStencilFormat = DepthFormat.Depth24Stencil8,
                RenderTargetUsage = RenderTargetUsage.DiscardContents,
                MultiSampleCount = 0
            };
            Want(settings);
            _display = SDL.SDL_GetDisplayForWindow(window);
            _device = new GraphicsDevice(GraphicsAdapter.DefaultAdapter, GraphicsProfile.HiDef, settings);
            // Reset changes FNA's viewport but not FNA3D's, whose SDL_GPU driver then cuts the new scissor to the old viewport.
            // First of the listeners, so none draws into the old one
            _device.DeviceReset += static (sender, _) =>
            {
                var device = (GraphicsDevice)sender;
                device.Viewport = new Viewport(device.PresentationParameters.Bounds);
                device.ScissorRectangle = device.PresentationParameters.Bounds;
            };
            _changed = false;
        }

        // before the platform's start there are no log callbacks and no video, and FNA would start it at a point nobody chose
        private static void CheckPlatform()
        {
            if (!FnaHost.PlatformStarted)
            {
                throw new InvalidOperationException($"{nameof(FnaHost)}.{nameof(FnaHost.StartPlatform)} comes first");
            }
        }

        private void Want(PresentationParameters settings)
        {
            settings.BackBufferWidth = _width;
            settings.BackBufferHeight = _height;
            settings.PresentationInterval = _vsync ? PresentInterval.One : PresentInterval.Immediate;
        }

        public override int WantedWidth => _width;
        public override int WantedHeight => _height;

        // FNA takes the window's size in points for a size that is not positive
        public override void WantSize(int width, int height)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
            (_width, _height, _changed) = (width, height, true);
        }

        public override bool WantedVSync
        {
            get => _vsync;
            set => (_vsync, _changed) = (value, true);
        }

        public override void ApplyChanges()
        {
            if (_device == null || !_changed)
            {
                return; // Create takes what is wanted
            }

            PresentationParameters settings = Settings.Clone();
            Want(settings);
            _device.Reset(settings);
            _changed = false; // only now: a reset that throws leaves the change to the next call
        }

        public override int DisplayCount => _displays().Length;
        public override string DisplayName(int index) => $@"\\.\DISPLAY{index + 1}"; // as FNA names its adapters
        public override bool IsOnDisplay(int index) => _displays()[index] == _display;

        public override void ResetOnDisplay(int index)
        {
            _display = _displays()[index];
            _device.Reset();
        }

        private static unsafe uint[] SdlDisplays()
        {
            IntPtr list = SDL.SDL_GetDisplays(out int count);

            if (list == IntPtr.Zero)
            {
                return [];
            }

            uint[] ids = new ReadOnlySpan<uint>((void*)list, count).ToArray();
            SDL.SDL_free(list);

            return ids;
        }

        public override void Dispose()
        {
            _device?.Dispose();
            _device = null;
        }
    }
}
