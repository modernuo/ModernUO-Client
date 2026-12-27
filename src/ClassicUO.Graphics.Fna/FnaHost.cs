// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;

namespace ClassicUO.Graphics.Fna
{
    /// <summary>
    /// The host that draws with FNA, and what the GPU renderer shares with it. The GraphicsDevice is on a window of ours, or
    /// that of FNA's Game and GraphicsDeviceManager, which then own it.
    /// </summary>
    public sealed partial class FnaHost : GfxHost
    {
        private readonly IFnaHostDevice _device;
        private bool _disposed;

        /// <summary>For a window of ours, after <see cref="StartPlatform"/>; then <see cref="PrepareWindow"/>, the window,
        /// <see cref="CreateDevice"/>.</summary>
        public FnaHost(bool vsync, bool mailbox) : this(new FnaWindowDevice(), vsync, mailbox)
        {
        }

        /// <summary>For the window of FNA's game, before it runs: it creates the device with these settings.</summary>
        public FnaHost(GraphicsDeviceManager manager, bool vsync, bool mailbox) : this(new FnaManagerDevice(manager), vsync, mailbox)
        {
        }

        internal FnaHost(IFnaHostDevice device, bool vsync, bool mailbox)
        {
            _device = device;
            _device.WantedVSync = vsync;
            _device.MailboxHint = mailbox;
        }

        public override bool HasDevice => _device.Exists;

        /// <inheritdoc/>
        /// <remarks>Not for the window of FNA's game, which asks FNA3D itself.</remarks>
        public override ulong PrepareWindow()
        {
            CheckThread();

            return _device.PrepareWindow();
        }

        /// <inheritdoc/>
        /// <remarks>With FNA's game: when that has made its device, on its own window and in its own size.</remarks>
        public override GfxDevice CreateDevice(IntPtr window, int pixelWidth, int pixelHeight, byte[] program)
        {
            CheckThread();
            _device.Create(window, pixelWidth, pixelHeight);
            ReadDriver();
            Gfx = _device.CreateGfx(program, SupportsInstancing());
            _device.ListenForReset(OnReset);
            RefreshPresentMode();

            return Gfx;
        }

        private bool SupportsInstancing()
        {
            try
            {
                return _device.SupportsInstancing();
            }
            catch (Exception ex)
            {
                // a failed probe must not stop the start: the quad path is always available
                Log.Warn($"Legacy batcher: the instancing probe failed ({ex.GetType().Name}: {ex.Message})");

                return false;
            }
        }

        private void OnReset()
        {
            RefreshPresentMode();
            RaiseReset();
        }

        public override bool BeginFrame() => _device.Exists;

        public override void Present()
        {
            CheckThread();
            _device.Present();
        }


        // ---- the back buffer ----

        public override int BackBufferWidth => _device.BackBufferWidth;
        public override int BackBufferHeight => _device.BackBufferHeight;

        public override int RequestedWidth => _device.WantedWidth;
        public override int RequestedHeight => _device.WantedHeight;

        /// <inheritdoc/>
        /// <remarks>FNA's manager also gives its window that size.</remarks>
        public override void Resize(int pixelWidth, int pixelHeight)
        {
            CheckThread();
            _device.WantSize(pixelWidth, pixelHeight);
            _device.ApplyChanges();
        }

        public override bool SaveBackBuffer(string path)
        {
            var bounds = new Rectangle(0, 0, BackBufferWidth, BackBufferHeight);

            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                throw new InvalidOperationException("The back buffer is empty");
            }

            var pixels = new byte[bounds.Width * bounds.Height * 4];

            if (!Gfx.ReadPixels(null, bounds, pixels))
            {
                return false;
            }

            using FileStream stream = File.Create(path);
            Images.SavePng(stream, bounds.Width, bounds.Height, pixels);

            return true;
        }

        // ---- displays ----

        public override DisplayMove CheckDisplay(int index, int count) =>
            index < 0 || index >= count || count != _device.DisplayCount ? DisplayMove.Unknown
            : _device.IsOnDisplay(index) ? DisplayMove.Same : DisplayMove.Moved;

        public override int DisplayCount => _device.DisplayCount;
        public override string DisplayName(int index) => _device.DisplayName(index);

        public override void MoveToDisplay(int index)
        {
            CheckThread();
            _device.ResetOnDisplay(index);
        }

        /// <inheritdoc/>
        /// <remarks>The GraphicsDevice of FNA's game goes with the game.</remarks>
        public override void Dispose()
        {
            CheckThread();

            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (Gfx != null)
            {
                _device.ListenForReset(null);
                Gfx.Dispose();
                Gfx = null;
            }

            // also when the GfxDevice on it could not be made
            _device.Dispose();

            if (!_device.Exists) // that of FNA's game lives on
            {
                _sdlGpuDevice = IntPtr.Zero;
                _driverName = null;
            }
        }
    }
}
