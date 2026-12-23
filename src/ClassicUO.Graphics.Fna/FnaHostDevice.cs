// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SDL3;

namespace ClassicUO.Graphics.Fna
{
    /// <summary>The one way from <see cref="FnaHost"/> to FNA's device and its manager, so tests can do without them. Each
    /// member is one use of FNA, FNA3D or SDL and decides nothing.</summary>
    internal interface IFnaHostDevice
    {
        bool Exists { get; }

        /// <summary>The settings that never change, before the device is made.</summary>
        void Configure();

        // the settings of the next ApplyChanges
        int WantedWidth { get; set; }
        int WantedHeight { get; set; }
        bool WantedVSync { get; set; }

        /// <summary>Read by FNA3D when it makes or resets the device.</summary>
        bool MailboxHint { get; set; }

        /// <summary>Resets the device if a setting was set since the last call; makes it if there is none.</summary>
        void ApplyChanges();
        void ResetDevice();
        void UseBestProfile();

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

    internal sealed unsafe partial class FnaHostDevice : IFnaHostDevice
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

        private readonly GraphicsDeviceManager _manager;
        private GraphicsDevice _listened;
        private Action _reset;

        public FnaHostDevice(GraphicsDeviceManager manager) => _manager = manager;

        private GraphicsDevice Device => _manager.GraphicsDevice;
        private PresentationParameters Settings => Device.PresentationParameters;

        public bool Exists => Device != null;

        public void Configure()
        {
            _manager.PreparingDeviceSettings += (_, e) => e.GraphicsDeviceInformation.PresentationParameters.RenderTargetUsage = RenderTargetUsage.DiscardContents;
            _manager.PreferredDepthStencilFormat = DepthFormat.Depth24Stencil8;
        }

        public int WantedWidth { get => _manager.PreferredBackBufferWidth; set => _manager.PreferredBackBufferWidth = value; }
        public int WantedHeight { get => _manager.PreferredBackBufferHeight; set => _manager.PreferredBackBufferHeight = value; }
        public bool WantedVSync { get => _manager.SynchronizeWithVerticalRetrace; set => _manager.SynchronizeWithVerticalRetrace = value; }

        public bool MailboxHint
        {
            get => SDL.SDL_GetHintBoolean(FnaHost.MailboxHint, false);
            set => SDL.SDL_SetHint(FnaHost.MailboxHint, value ? "1" : "0");
        }

        public void ApplyChanges() => _manager.ApplyChanges();
        public void ResetDevice() => Device.Reset();

        public void UseBestProfile()
        {
            if (Device.Adapter.IsProfileSupported(GraphicsProfile.HiDef))
            {
                _manager.GraphicsProfile = GraphicsProfile.HiDef;
            }
        }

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
                _listened = Device;
                _listened.DeviceReset += OnReset;
            }
        }

        private void OnReset(object sender, EventArgs args) => _reset?.Invoke();

        public int BackBufferWidth => Settings.BackBufferWidth;
        public int BackBufferHeight => Settings.BackBufferHeight;
        public bool VSyncInForce => Settings.PresentationInterval is PresentInterval.One or PresentInterval.Default;

        // FNA's adapters are the displays, in SDL's order
        public int DisplayCount => GraphicsAdapter.Adapters.Count;
        public string DisplayName(int index) => GraphicsAdapter.Adapters[index].DeviceName;
        public bool IsOnDisplay(int index) => GraphicsAdapter.Adapters[index] == Device.Adapter;
        public void ResetOnDisplay(int index) => Device.Reset(Settings, GraphicsAdapter.Adapters[index]);

        public int Driver(out IntPtr sdlGpuDevice) => Driver(Device, out sdlGpuDevice);

        internal static int Driver(GraphicsDevice device, out IntPtr sdlGpuDevice)
        {
            SysRenderer sys = default;
            FNA3D_GetSysRendererEXT(FnaHost.GLDevice(device), &sys);
            sdlGpuDevice = sys.SdlGpuDevice;

            return sys.RendererType;
        }

        // FNA asks FNA3D the same per instanced draw and throws when the answer is no, but does not expose it
        public bool SupportsInstancing() => FNA3D_SupportsHardwareInstancing(FnaHost.GLDevice(Device)) != 0;

        public bool SupportsPresentMode(IntPtr sdlGpuDevice, PresentModeKind mode) => SDL.SDL_WindowSupportsGPUPresentMode(sdlGpuDevice, Settings.DeviceWindowHandle,
            mode == PresentModeKind.Mailbox ? SDL.SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_MAILBOX : SDL.SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_IMMEDIATE);

        public GfxDevice CreateGfx(byte[] effect, bool instancing) => new FnaGfxDevice(Device, effect, instancing);
    }
}
