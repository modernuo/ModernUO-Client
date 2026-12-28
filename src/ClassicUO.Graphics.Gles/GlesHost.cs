// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using System.Runtime.InteropServices;

namespace ClassicUO.Graphics.Gles
{
    /// <summary>
    /// The host that draws with OpenGL ES 3.0 on a window of ours: the context, presenting, vsync. It draws the Compatibility
    /// renderer only. After the start of SDL's video. <see cref="TryProbe"/> first: it tells whether this PC can, before the
    /// real window is made.
    /// </summary>
    public sealed unsafe class GlesHost : GfxHost
    {
        private readonly IGlWindowSystem _system;
        private readonly Action<string> _log;
        private readonly SavePicture _savePicture;
        private bool _vsync, _vsyncInForce, _prepared, _swapFailed, _displayLost, _disposed;
        private IntPtr _window, _context;
        private GlesGfxDevice _device;
        private int _width, _height;
        private string _driver, _adapter, _lossNotices;

        /// <summary>Writes a PNG of tightly packed RGBA rows, the top one first.</summary>
        public delegate void SavePicture(Stream stream, int width, int height, ReadOnlySpan<byte> pixels);

        /// <param name="log">Gets what goes wrong while it draws; each kind once.</param>
        public GlesHost(bool vsync, Action<string> log, SavePicture savePicture) : this(new SdlGlWindowSystem(), vsync, log, savePicture)
        {
        }

        internal GlesHost(IGlWindowSystem system, bool vsync, Action<string> log, SavePicture savePicture = null) =>
            (_system, _vsync, _log, _savePicture) = (system, vsync, log, savePicture);

        /// <summary>
        /// Whether this PC can: a hidden window, its context, what they give, and our shaders. Leaves no window, no context and
        /// no attribute behind, whatever the answer.
        /// </summary>
        /// <param name="driver">Vendor, renderer and version as far as they are known; "" without a context.</param>
        public static bool TryProbe(out string driver, out string reason) => TryProbe(new SdlGlWindowSystem(), out driver, out reason);

        internal static bool TryProbe(IGlWindowSystem system, out string driver, out string reason)
        {
            const int size = 64;
            IntPtr window = IntPtr.Zero;
            var host = new GlesHost(system, false, null);

            try
            {
                host.PrepareWindow();
                window = system.CreateHiddenWindow(size, size);

                if (window == IntPtr.Zero)
                {
                    reason = $"no window for OpenGL ES: {system.Error}";

                    return false;
                }

                host.BindWindow(window);
                host.CreateDevice(window, size, size, null);
                reason = null;

                return true;
            }
            catch (Exception e) when (e is InvalidOperationException or NotSupportedException or EntryPointNotFoundException)
            {
                reason = e.Message;

                return false;
            }
            finally
            {
                driver = host._context == IntPtr.Zero && host._driver == null ? "" : $"{host._adapter}, {host._driver}";
                host.Dispose();

                if (window != IntPtr.Zero)
                {
                    system.DestroyWindow(window);
                }

                system.ClearError(); // GpuDeviceLost reads it after each present
            }
        }

        // ---- the start ----

        /// <inheritdoc/>
        public override ulong PrepareWindow()
        {
            CheckThread();
            _system.SetAttributes();
            _prepared = true;

            return 0x2; // SDL_WINDOW_OPENGL
        }

        /// <inheritdoc/>
        /// <remarks>Makes the context and looks at what the driver really gave.</remarks>
        public override void BindWindow(IntPtr window)
        {
            CheckThread();
            _context = _system.CreateContext(window, lossNotices: true);
            string refusal = null;

            if (_context == IntPtr.Zero)
            {
                refusal = _system.Error;
                _context = _system.CreateContext(window, lossNotices: false);
            }

            if (_context == IntPtr.Zero)
            {
                throw new InvalidOperationException($"no OpenGL ES 3.0 context: {_system.Error}");
            }

            _window = window;
            _driver = Text(0x1F02) ?? "unknown version";
            _adapter = $"{Text(0x1F00) ?? "unknown vendor"} {Text(0x1F01) ?? "unknown renderer"}";

            // a driver may give a context of another kind than the one asked for
            if (!_driver.StartsWith("OpenGL ES 3.", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"the driver gave \"{_driver}\" instead of OpenGL ES 3");
            }

            if (_system.DepthBits is < 24 || _system.StencilBits is < 8)
            {
                throw new InvalidOperationException($"the back buffer has {_system.DepthBits} bits of depth and {_system.StencilBits} of stencil, not 24 and 8");
            }

            if (_system.EncodesSrgb)
            {
                throw new InvalidOperationException("the back buffer is sRGB: every colour would be too light");
            }

            ApplyVSync();
            IntPtr resetStatus = FindLossNotices(refusal);

            // the device is made here, where a refusal still lets the client start with another backend
            try
            {
                _device = new GlesGfxDevice(GlApi.Load(_system.GetProc, resetStatus), GlesShaders.Load(), 1, 1, _log);
            }
            catch (Exception e) when (e is EntryPointNotFoundException or NotSupportedException)
            {
                throw new InvalidOperationException(e.Message, e);
            }
        }

        // the function that tells of a loss, or zero; and the words for the log
        private IntPtr FindLossNotices(string refusal)
        {
            string[] extensions = (Text(0x1F03) ?? "").Split(' ');
            // "OpenGL ES 3.2 ...": it is a part of that version, which need not name the extension
            string name = _driver.Length > 12 && _driver[12] is >= '2' and <= '9' ? "OpenGL ES 3.2"
                : Array.IndexOf(extensions, "GL_KHR_robustness") >= 0 ? "GL_KHR_robustness"
                : Array.IndexOf(extensions, "GL_EXT_robustness") >= 0 ? "GL_EXT_robustness" : null;
            // only with the version or the extension: some systems give an address for any name
            IntPtr status = name switch
            {
                null => IntPtr.Zero,
                "GL_KHR_robustness" => _system.GetProc("glGetGraphicsResetStatusKHR"),
                "GL_EXT_robustness" => _system.GetProc("glGetGraphicsResetStatusEXT"),
                _ => _system.GetProc("glGetGraphicsResetStatus")
            };
            _lossNotices = refusal != null ? $"none: the driver refused a context with them ({refusal})"
                : name == null ? "none: the driver has neither GL_KHR_robustness nor GL_EXT_robustness"
                : status == IntPtr.Zero ? $"none: the driver names {name} but has no function for it"
                : !LosesContext() ? "none: the driver made the context without them"
                : name;

            return _lossNotices == name ? status : IntPtr.Zero;
        }

        private bool LosesContext()
        {
            var getInteger = (delegate* unmanaged<uint, int*, void>)_system.GetProc("glGetIntegerv");
            int strategy = 0;

            if (getInteger != null)
            {
                getInteger(Gl.RESET_NOTIFICATION_STRATEGY, &strategy);
            }

            return strategy == (int)Gl.LOSE_CONTEXT_ON_RESET;
        }

        private string Text(uint name)
        {
            var getString = (delegate* unmanaged<uint, byte*>)_system.GetProc("glGetString");

            return getString == null ? null : Marshal.PtrToStringUTF8((IntPtr)getString(name));
        }

        /// <inheritdoc/>
        /// <param name="program">Not used: this backend has its own.</param>
        /// <remarks>The device was made by <see cref="BindWindow"/>; here it gets its size.</remarks>
        public override GfxDevice CreateDevice(IntPtr window, int pixelWidth, int pixelHeight, byte[] program)
        {
            CheckThread();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelWidth);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelHeight);

            if (_device == null || window != _window || Gfx != null)
            {
                throw new InvalidOperationException("One device, on the window given to BindWindow");
            }

            _device.ResizeBackBuffer(pixelWidth, pixelHeight);
            (_width, _height) = (pixelWidth, pixelHeight);
            Gfx = _device;

            return _device;
        }

        public override bool HasDevice => Gfx != null;

        // ---- a new context after a loss ----

        public override bool CanRecreate => true;

        /// <inheritdoc/>
        /// <remarks>The lost context is destroyed after that, which OpenGL allows, so its textures keep no memory. After EGL_CONTEXT_LOST
        /// it is destroyed before: EGL wants all contexts gone first. Its window is left alone.</remarks>
        public override bool Recreate(IntPtr window, bool otherDriver, Action made, Func<GfxHost, string> more, out string reason)
        {
            CheckThread();

            if (_device is not { IsLost: true })
            {
                throw new InvalidOperationException("There is no lost context");
            }

            if (_displayLost && _context != IntPtr.Zero)
            {
                _system.DestroyContext(_context); // nothing calls it any more, whether this try succeeds or not
                _context = IntPtr.Zero;
            }

            // all of the try is in this one, so there is nothing to take back here
            var next = new GlesHost(_system, _vsync, _log, _savePicture);
            bool taken = false;

            try
            {
                try
                {
                    next.BindWindow(window);
                }
                finally
                {
                    if (next._context != IntPtr.Zero)
                    {
                        made?.Invoke();
                    }
                }

                next.CreateDevice(window, _width, _height, null);
                next._device.MakeAllOf(_device);
                reason = more?.Invoke(next);
                next._device.CheckLost();
                reason ??= next._device.LostReason;

                if (reason == null)
                {
                    IntPtr lost = _context;
                    Take(next);
                    taken = true;

                    if (lost != IntPtr.Zero)
                    {
                        _system.DestroyContext(lost);
                    }
                }
            }
            catch (Exception e) when (e is InvalidOperationException or OutOfMemoryException)
            {
                reason = e.Message;
            }
            finally
            {
                if (!taken)
                {
                    next.Dispose();
                }

                _system.ClearError(); // GpuDeviceLost reads it after each present
            }

            if (!taken)
            {
                return false;
            }

            _log?.Invoke($"OpenGL ES: new context ({_adapter}, {_driver})");
            RaiseReset();

            return true;
        }

        private void Take(GlesHost next)
        {
            _device.Take(next._device);
            (_window, _context, _driver, _adapter, _lossNotices) = (next._window, next._context, next._driver, next._adapter, next._lossNotices);
            (_vsyncInForce, PresentMode) = (next._vsyncInForce, next.PresentMode);
            _swapFailed = _displayLost = PresentFailed = false;
        }

        // ---- the frame ----

        public override bool BeginFrame() => HasDevice && !_device.IsLost;

        /// <inheritdoc/>
        /// <remarks>Here a lost context is noticed: at once by the first swap that fails, otherwise by the first swap
        /// (or update without one) a second after the last question; with vsync by every swap, because the question also waits for the driver's thread to finish the swap. Without that
        /// wait one more frame is queued (as with FNA's OpenGL), so what the player does is seen one refresh later.
        /// The check for OpenGL errors before the swap can notice it first, when it is due. Until then the calls do nothing, which
        /// OpenGL promises for a lost context.</remarks>
        public override void Present()
        {
            CheckThread();
            bool failedBefore = PresentFailed;
            PresentFailed = false;

            if (_device.IsLost)
            {
                return;
            }

            _device.CheckErrorsWhenDue();

            if (_device.IsLost)
            {
                return;
            }

            string error = _system.Swap(_window) ? null : _system.Error;

            if (_vsyncInForce || error != null && !failedBefore)
            {
                _device.CheckLost(); // the status says why, and the first reason stays
            }
            else
            {
                _device.CheckLostWhenDue();
            }

            // EGL's own words, also of a context without notices. Any other failure may pass (a locked screen, a mode change)
            if (error != null && error.Contains("EGL_CONTEXT_LOST", StringComparison.Ordinal))
            {
                _displayLost = true;
                _device.Lose(error);
            }

            if (error == null || _device.IsLost)
            {
                return;
            }

            PresentFailed = true;

            if (!_swapFailed)
            {
                _swapFailed = true;
                _log?.Invoke($"OpenGL ES could not present: {error}; the next failures are not logged");
            }
        }

        /// <inheritdoc/>
        public override void CheckWithoutPresent()
        {
            CheckThread();
            _device?.CheckErrorsWhenDue();
            _device?.CheckLostWhenDue();
        }

        /// <inheritdoc/>
        public override void CheckNow()
        {
            CheckThread();
            _device?.CheckNow();
        }

        // ---- how it is presented ----

        public override bool VSync => _vsync;
        public override bool VSyncInForce => _vsyncInForce;

        /// <inheritdoc/>
        /// <remarks>Applies at once; nothing is reset.</remarks>
        public override void SetVSync(bool on)
        {
            CheckThread();

            if (_vsync != on)
            {
                _vsync = on;

                if (_context != IntPtr.Zero && _device is not { IsLost: true })
                {
                    ApplyVSync();
                }
            }
        }

        // a driver can refuse either, or be set to one of them by the user; what it says is what the frame cap goes by
        private void ApplyVSync()
        {
            bool set = _system.SetSwapInterval(_vsync ? 1 : 0);
            string error = set ? null : _system.Error;
            _vsyncInForce = _system.GetSwapInterval(out int interval) ? interval != 0 : set && _vsync;
            PresentMode = _vsyncInForce ? PresentModeKind.Vsync : PresentModeKind.Immediate;

            if (_vsyncInForce != _vsync)
            {
                _log?.Invoke($"OpenGL ES: vsync {(_vsync ? "on" : "off")} is not possible here ({error ?? "the driver keeps its own setting"})");
            }

            _system.ClearError();
        }

        /// <summary>Does nothing: OpenGL ES has no mailbox mode.</summary>
        public override void SetMailbox(bool on, bool reset)
        {
        }

        // ---- the back buffer: the driver's, which follows the window by itself ----

        public override int BackBufferWidth => _width;
        public override int BackBufferHeight => _height;
        public override int RequestedWidth => _width;
        public override int RequestedHeight => _height;

        public override void Resize(int pixelWidth, int pixelHeight)
        {
            CheckThread();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelWidth);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelHeight);
            _device.ResizeBackBuffer(pixelWidth, pixelHeight);
            (_width, _height) = (pixelWidth, pixelHeight);
            RaiseReset();
        }

        // eglSwapBuffers leaves it undefined
        public override bool KeepsBackBuffer => false;

        public override bool SaveBackBuffer(string path)
        {
            var pixels = new byte[_width * _height * 4];

            if (!Gfx.ReadPixels(null, new(0, 0, _width, _height), pixels))
            {
                return false;
            }

            using FileStream stream = File.Create(path);
            _savePicture(stream, _width, _height, pixels);

            return true;
        }

        // ---- displays: a context is not bound to one ----

        public override int DisplayCount => _system.DisplayCount;
        public override string DisplayName(int index) => _system.DisplayName(index);
        public override DisplayMove CheckDisplay(int index, int count) => index < 0 || index >= count ? DisplayMove.Unknown : DisplayMove.Same;

        public override void MoveToDisplay(int index)
        {
        }

        // ---- names ----

        /// <summary>"OpenGL ES 3.x ..." as the driver says it; null before there was a context and after <see cref="Dispose"/>.</summary>
        public override string DriverName => _disposed ? null : _driver;
        public override string AdapterName => _disposed ? null : _adapter;

        /// <summary>The robustness extension or the version that tells, or "none: " and why.</summary>
        public override string LossNotices => _lossNotices;

        /// <inheritdoc/>
        /// <remarks>The attributes too, or FNA's next window would get an OpenGL ES context.</remarks>
        public override void Dispose()
        {
            CheckThread();

            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Gfx = null;
            _device?.Dispose();
            _device = null;

            if (_context != IntPtr.Zero)
            {
                _system.DestroyContext(_context);
                _context = IntPtr.Zero;
            }

            if (_prepared)
            {
                _system.ResetAttributes();
            }
        }
    }
}
