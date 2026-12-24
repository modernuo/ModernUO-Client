// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;
using SDL3;

namespace ClassicUO.Graphics.Fna
{
    /// <summary>The one way from <see cref="FnaHost"/> to FNA's device and who makes it, so tests can do without them.</summary>
    internal interface IFnaHostDevice : IDisposable
    {
        bool Exists { get; }

        /// <returns>The SDL flags of the window.</returns>
        ulong PrepareWindow();

        /// <summary>With the settings below.</summary>
        void Create(IntPtr window, int width, int height);

        // the settings of the next ApplyChanges
        int WantedWidth { get; }
        int WantedHeight { get; }

        /// <exception cref="ArgumentOutOfRangeException">A size is not positive.</exception>
        void WantSize(int width, int height);
        bool WantedVSync { get; set; }

        /// <summary>Read by FNA3D when it makes or resets the device.</summary>
        bool MailboxHint { get; set; }

        /// <summary>Resets the device if a setting was set since the last call.</summary>
        void ApplyChanges();
        void ResetDevice();
        void Present();

        /// <summary>One listener; null for none.</summary>
        void ListenForReset(Action reset);

        // the settings of the device
        int BackBufferWidth { get; }
        int BackBufferHeight { get; }
        bool VSyncInForce { get; }

        int DisplayCount { get; }
        string DisplayName(int index);
        bool IsOnDisplay(int index);
        void ResetOnDisplay(int index);

        /// <returns>FNA3D_SysRendererTypeEXT.</returns>
        /// <param name="sdlGpuDevice">Valid only for that driver.</param>
        int Driver(out IntPtr sdlGpuDevice);
        bool SupportsInstancing();
        bool SupportsPresentMode(IntPtr sdlGpuDevice, PresentModeKind mode);
        GfxDevice CreateGfx(byte[] effect, bool instancing);
    }

    /// <summary>What does not depend on who makes FNA's device.</summary>
    internal abstract unsafe partial class FnaHostDevice : IFnaHostDevice
    {
        [StructLayout(LayoutKind.Explicit, Size = 72)]
        private struct SysRenderer
        {
            [FieldOffset(0)] public uint Version;
            [FieldOffset(4)] public int RendererType;
            [FieldOffset(8)] public IntPtr SdlGpuDevice;
        }

        [LibraryImport("FNA3D")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        private static partial void FNA3D_GetSysRendererEXT(IntPtr device, SysRenderer* sysrenderer);

        [LibraryImport("FNA3D")]
        [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
        private static partial byte FNA3D_SupportsHardwareInstancing(IntPtr device);

        private GraphicsDevice _listened;
        private Action _reset;

        /// <summary>Null when there is none.</summary>
        internal abstract GraphicsDevice Native { get; }
        protected PresentationParameters Settings => Native.PresentationParameters;

        public bool Exists => Native != null;

        public abstract ulong PrepareWindow();
        public abstract void Create(IntPtr window, int width, int height);
        public abstract int WantedWidth { get; }
        public abstract int WantedHeight { get; }
        public abstract void WantSize(int width, int height);
        public abstract bool WantedVSync { get; set; }

        public bool MailboxHint
        {
            get => SDL.SDL_GetHintBoolean(FnaHost.MailboxHint, false);
            set => SDL.SDL_SetHint(FnaHost.MailboxHint, value ? "1" : "0");
        }

        public abstract void ApplyChanges();
        public void ResetDevice() => Native.Reset();
        public void Present() => Native.Present();

        public void ListenForReset(Action reset)
        {
            if (_listened != null)
            {
                _listened.DeviceReset -= OnReset;
                _listened = null;
            }

            _reset = reset;

            if (reset != null)
            {
                _listened = Native;
                _listened.DeviceReset += OnReset;
            }
        }

        private void OnReset(object sender, EventArgs args) => _reset?.Invoke();

        public int BackBufferWidth => Settings.BackBufferWidth;
        public int BackBufferHeight => Settings.BackBufferHeight;
        public bool VSyncInForce => Settings.PresentationInterval is PresentInterval.One or PresentInterval.Default;

        public abstract int DisplayCount { get; }
        public abstract string DisplayName(int index);
        public abstract bool IsOnDisplay(int index);
        public abstract void ResetOnDisplay(int index);

        public int Driver(out IntPtr sdlGpuDevice) => Driver(Native, out sdlGpuDevice);

        internal static int Driver(GraphicsDevice device, out IntPtr sdlGpuDevice)
        {
            SysRenderer sys = default;
            FNA3D_GetSysRendererEXT(FnaHost.GLDevice(device), &sys);
            sdlGpuDevice = sys.SdlGpuDevice;

            return sys.RendererType;
        }

        // FNA asks FNA3D the same per instanced draw and throws when the answer is no, but does not expose it
        public bool SupportsInstancing() => FNA3D_SupportsHardwareInstancing(FnaHost.GLDevice(Native)) != 0;

        public bool SupportsPresentMode(IntPtr sdlGpuDevice, PresentModeKind mode) => SDL.SDL_WindowSupportsGPUPresentMode(sdlGpuDevice, Settings.DeviceWindowHandle,
            mode == PresentModeKind.Mailbox ? SDL.SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_MAILBOX : SDL.SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_IMMEDIATE);

        public GfxDevice CreateGfx(byte[] effect, bool instancing) => new FnaGfxDevice(Native, effect, instancing);

        public abstract void Dispose();
    }
}
