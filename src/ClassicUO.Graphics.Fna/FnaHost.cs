// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;

namespace ClassicUO.Graphics.Fna
{
    /// <summary>Where the window is, compared with the display the device was made or last reset for.</summary>
    public enum DisplayMove
    {
        Same,
        Moved,

        /// <summary>The backend does not know this display.</summary>
        Unknown
    }

    /// <summary>
    /// What the window and the loop need of the graphics backend besides <see cref="GfxDevice"/>: making the device, the size
    /// of the back buffer, how it is presented, resets, the names for the log, the screenshot, and what the GPU renderer
    /// shares. One object per device, no global state. The game (FNA's Game and GraphicsDeviceManager, until phase 2) owns the
    /// GraphicsDevice; this owns the <see cref="GfxDevice"/> on it. Game thread.
    /// </summary>
    public sealed partial class FnaHost : IDisposable
    {
        private readonly IFnaHostDevice _device;
        private bool _disposed;

        /// <summary>Before the game runs: it creates the device with these settings.</summary>
        public FnaHost(GraphicsDeviceManager manager, bool vsync, bool mailbox) : this(new FnaHostDevice(manager), vsync, mailbox)
        {
        }

        internal FnaHost(IFnaHostDevice device, bool vsync, bool mailbox)
        {
            _device = device;
            _device.Configure();
            _device.WantedVSync = vsync;
            _device.MailboxHint = mailbox;
        }

        /// <summary>Null before <see cref="CreateDevice"/> and after <see cref="Dispose"/>.</summary>
        public GfxDevice Gfx { get; private set; }

        /// <summary>The device exists; the sizes and names below are those of it.</summary>
        public bool HasDevice => _device.Exists;

        /// <summary>The device was reset: another size, present mode or display. <see cref="Gfx"/> already knows of it.</summary>
        public event Action Reset;

        /// <summary>When the game has made FNA's device, once.</summary>
        /// <param name="program">The compiled shaders.</param>
        public GfxDevice CreateDevice(byte[] program)
        {
            _device.UseBestProfile();
            _device.ApplyChanges();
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
            Reset?.Invoke();
        }

        // ---- the back buffer ----

        public int BackBufferWidth => _device.BackBufferWidth;
        public int BackBufferHeight => _device.BackBufferHeight;

        /// <summary>The size last given to <see cref="Resize"/>. The backend may size the back buffer itself when the window
        /// changes, so it can differ until the client has followed.</summary>
        public int RequestedWidth => _device.WantedWidth;
        public int RequestedHeight => _device.WantedHeight;

        public void Resize(int width, int height)
        {
            _device.WantedWidth = width;
            _device.WantedHeight = height;
            _device.ApplyChanges();
        }

        /// <summary>Writes the back buffer to a PNG file, as it will be presented. Waits for the GPU and allocates. When it
        /// cannot be read, no file is made.</summary>
        public void SaveBackBuffer(string path)
        {
            var bounds = new Rectangle(0, 0, BackBufferWidth, BackBufferHeight);

            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                throw new InvalidOperationException("The back buffer is empty");
            }

            var pixels = new byte[bounds.Width * bounds.Height * 4];
            Gfx.ReadPixels(null, bounds, pixels);

            using FileStream stream = File.Create(path);
            FnaImage.SavePng(stream, bounds.Width, bounds.Height, pixels);
        }

        // ---- displays ----

        /// <param name="index">The display the window is on, in SDL's order; negative if it is not in the list.</param>
        /// <param name="count">The length of that list: another one than the backend's means that it has not followed a change.</param>
        public DisplayMove CheckDisplay(int index, int count) =>
            index < 0 || index >= count || count != _device.DisplayCount ? DisplayMove.Unknown
            : _device.IsOnDisplay(index) ? DisplayMove.Same : DisplayMove.Moved;

        public int DisplayCount => _device.DisplayCount;
        public string DisplayName(int index) => _device.DisplayName(index);

        /// <summary>Resets the device for the display the window moved to.</summary>
        public void MoveToDisplay(int index) => _device.ResetOnDisplay(index);

        /// <summary>Releases the <see cref="GfxDevice"/>, after everything that draws with it and before the window. FNA's
        /// device goes with the game.</summary>
        public void Dispose()
        {
            if (_disposed || Gfx == null)
            {
                return;
            }

            _disposed = true;
            _device.ListenForReset(null);
            Gfx.Dispose();
            Gfx = null;
        }
    }
}
