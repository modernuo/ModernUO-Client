// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Graphics.Fna
{
    /// <summary>The device of FNA's Game and its GraphicsDeviceManager, which also own the window: a change of the back buffer
    /// may resize and centre it.</summary>
    internal sealed class FnaManagerDevice : FnaHostDevice
    {
        private readonly GraphicsDeviceManager _manager;

        /// <summary>Before the game runs: it creates the device with these settings.</summary>
        public FnaManagerDevice(GraphicsDeviceManager manager)
        {
            _manager = manager;
            _manager.PreparingDeviceSettings += (_, e) => e.GraphicsDeviceInformation.PresentationParameters.RenderTargetUsage = RenderTargetUsage.DiscardContents;
            _manager.PreferredDepthStencilFormat = DepthFormat.Depth24Stencil8;
        }

        internal override GraphicsDevice Native => _manager.GraphicsDevice;

        public override ulong PrepareWindow() => throw new InvalidOperationException("FNA's game makes its window itself");

        /// <summary>The game has made the device, on its own window: this applies the settings set since.</summary>
        public override void Create(IntPtr window, int width, int height)
        {
            if (Native.Adapter.IsProfileSupported(GraphicsProfile.HiDef))
            {
                _manager.GraphicsProfile = GraphicsProfile.HiDef;
            }

            _manager.ApplyChanges();
        }

        public override int WantedWidth => _manager.PreferredBackBufferWidth;
        public override int WantedHeight => _manager.PreferredBackBufferHeight;

        public override void WantSize(int width, int height)
        {
            _manager.PreferredBackBufferWidth = width;
            _manager.PreferredBackBufferHeight = height;
        }

        public override bool WantedVSync { get => _manager.SynchronizeWithVerticalRetrace; set => _manager.SynchronizeWithVerticalRetrace = value; }

        public override void ApplyChanges() => _manager.ApplyChanges();

        // FNA's adapters are the displays, in SDL's order
        public override int DisplayCount => GraphicsAdapter.Adapters.Count;
        public override string DisplayName(int index) => GraphicsAdapter.Adapters[index].DeviceName;
        public override bool IsOnDisplay(int index) => GraphicsAdapter.Adapters[index] == Native.Adapter;
        public override void ResetOnDisplay(int index) => Native.Reset(Settings, GraphicsAdapter.Adapters[index]);

        /// <summary>The device goes with the game.</summary>
        public override void Dispose()
        {
        }
    }
}
