// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using static SDL3.SDL;

namespace ClassicUO.Graphics.SdlGpu
{
    /// <summary>
    /// The host that draws with SDL_GPU on a window of ours: the device, presenting, the present mode, resizing. After the start
    /// of SDL's video. A frame is drawn into the window's texture. One that is read (<see cref="WillRead"/>), or whose window has
    /// another size or format by now, is drawn into a texture of ours and copied at its end.
    /// </summary>
    /// <remarks>
    /// <para>SDL makes the window's textures again by itself when the window changes. Two frames may be in flight, SDL's
    /// default.</para>
    /// <para>SDL_GPU does not tell that the device is lost: its functions fail, and the reason is a text. One that names the loss
    /// counts at once (<see cref="SdlGpuCalls"/>). Any other failure loses its frame. SDL keeps what a failed submit used, so
    /// they must not go on for good: <see cref="MostLostFrames"/> of them are a loss too, whatever the text, once they have gone
    /// on for <see cref="LostFor"/> ms. A display that is disturbed for a moment is over by then. Until then a lost frame takes
    /// as long as one with vsync, so that the client does not spin. On a lost device no function of SDL_GPU is called any more,
    /// also not at the end.</para>
    /// </remarks>
    public sealed class SdlGpuHost : GfxHost
    {
        // all that SdlGpuShaders has; the driver takes what it can use
        private const SDL_GPUShaderFormat Formats = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV | SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL
            | SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXBC | SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL;

        // those of Uo.Render, which has no others
        private const SDL_GPUShaderFormat WorldFormats = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV | SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL
            | SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL;

        private readonly SdlGpuCalls _api;
        private readonly string _driver;
        private readonly Action<string> _log;
        private readonly SavePicture _savePicture;
        private bool _vsync, _mailbox, _claimed, _saidVsync, _modeWaits, _resizeFailed, _asked, _disposed;
        private int _failures; // those that were looked at
        private bool _frameFailed; // the current frame, by one of them
        private int _lostFrames, _goodFrames; // the good ones since the last lost one
        private long _firstLost, _presented; // when

        /// <summary>So many lost frames are a lost device, if the last one is <see cref="LostFor"/> ms after the first one and there
        /// were never <see cref="GoodFrames"/> good ones between them.</summary>
        internal const int MostLostFrames = 3, GoodFrames = 100, LostFor = 2000;

        /// <summary>A lost frame takes at least so many ms.</summary>
        internal const int LostFrameTime = 16;

        private PresentModeKind? _refusedMode; // by SDL, though the window has it; until a mode is asked for again
        private IntPtr _window;
        private SdlGpuGfxDevice _device;
        private int _requestedWidth, _requestedHeight;
        private string _adapter;

        /// <summary>Writes a PNG of tightly packed RGBA rows, the top one first.</summary>
        public delegate void SavePicture(Stream stream, int width, int height, ReadOnlySpan<byte> pixels);

        /// <param name="driver">"vulkan", "direct3d12" or "metal". SDL's variable SDL_GPU_DRIVER does not change it.</param>
        /// <param name="mailbox">See <see cref="SetMailbox"/>.</param>
        /// <param name="log">Gets what goes wrong while it draws, the failed frames once; in dev builds also each pipeline that
        /// is built during play.</param>
        public SdlGpuHost(string driver, bool vsync, bool mailbox, Action<string> log, SavePicture savePicture) : this(new SdlGpuApi(), driver, vsync, mailbox, log, savePicture)
        {
        }

        internal SdlGpuHost(ISdlGpuApi api, string driver, bool vsync, bool mailbox, Action<string> log = null, SavePicture savePicture = null)
        {
            (_api, _driver, _vsync, _mailbox, _log, _savePicture) = (new SdlGpuCalls(api), driver, vsync, mailbox, log, savePicture);
            TellsLostFrames = true;
        }

        /// <summary>Whether SDL can make a device with this driver. It makes no window and leaves nothing behind.</summary>
        /// <param name="worldShaders">Also for the GPU renderer, whose shaders are in fewer formats.</param>
        public static bool TryProbe(string driver, bool worldShaders, out string reason) => TryProbe(new SdlGpuApi(), driver, worldShaders, out reason);

        internal static bool TryProbe(ISdlGpuApi api, string driver, bool worldShaders, out string reason)
        {
            reason = api.HasDevice(driver, worldShaders ? WorldFormats : Formats) ? null : $"no SDL_GPU device with {driver}: {api.Error}";
            api.ClearError(); // GpuDeviceLost reads it after each present

            return reason == null;
        }

        // ---- the start ----

        /// <summary>SDL's debug mode: its own checks and the driver's validation layers. Off, unless it is asked for: after a
        /// Direct3D 12 device in this mode NVIDIA's driver ends the process when a Vulkan device is destroyed.</summary>
        public bool DebugMode { get; init; }

        /// <summary>Every frame is drawn into a texture of ours and copied to the window, for a comparison. Otherwise only those
        /// that cannot be drawn into the window's texture.</summary>
        public bool AlwaysCopies { get; init; }

        /// <summary>The SDL_GPUDevice*; zero without one.</summary>
        public IntPtr Device { get; private set; }

        /// <inheritdoc/>
        /// <remarks>SDL_GPU needs no flag, also not on Vulkan and Metal.</remarks>
        public override ulong PrepareWindow()
        {
            CheckThread();

            return 0;
        }

        /// <inheritdoc/>
        /// <remarks>Makes the device with all it needs for a frame. A device that is lost meanwhile is refused too, and then
        /// <see cref="Dispose"/> leaves it alone.</remarks>
        public override void BindWindow(IntPtr window)
        {
            CheckThread();
            if (Device != IntPtr.Zero)
            {
                throw new InvalidOperationException("One device, on one window");
            }

            _asked = true;
            Device = _api.CreateDevice(_driver, Formats, DebugMode);

            if (Device == IntPtr.Zero)
            {
                throw new InvalidOperationException($"no SDL_GPU device with {_driver}: {_api.Error}");
            }

            if (_api.Driver(Device) is var given && given != _driver)
            {
                throw new InvalidOperationException($"SDL_GPU took {given} instead of {_driver}");
            }

            _adapter = _api.Adapter(Device); // the client names it also when a later step refuses
            _api.ClearError(); // a good start leaves texts too, such as a missing debug library: not the reason of what follows
            _claimed = _api.ClaimWindow(Device, window);

            if (!_claimed)
            {
                throw new InvalidOperationException($"SDL_GPU cannot draw on the window with {_driver}: {(_api.Error is { Length: > 0 } error ? error : "SDL gives no reason")}");
            }

            _window = window;
            PresentMode = PresentModeKind.Vsync; // what SDL claims a window with
            ApplyPresentMode();

            if (!_claimed)
            {
                throw new InvalidOperationException($"SDL_GPU cannot draw on the window with {_driver}: it lost the window when the present mode was set");
            }

            // The window's size now, so that a lack of memory for the back buffer is a refusal too, while another backend can
            // still start. CreateDevice may ask for another one.
            _api.WindowSize(window, out int width, out int height);

            try
            {
                _device = new SdlGpuGfxDevice(_api, Device, Math.Max(width, 1), Math.Max(height, 1), window, AlwaysCopies);
            }
            catch (NotSupportedException e)
            {
                throw new InvalidOperationException(e.Message, e);
            }

            if (_api.IsLost)
            {
                throw new InvalidOperationException($"SDL_GPU lost the device at the start with {_driver}: {_api.LostReason}");
            }

#if CUO_DEVTOOLS
            _device.Log = _log;
#endif
            _device.PipelineFailed = _log;
            _api.ClearError();
        }

        /// <inheritdoc/>
        /// <param name="program">Not used: this backend has its own.</param>
        /// <remarks>The device was made by <see cref="BindWindow"/>, with a back buffer of the window's size. If the size is
        /// another one by now, this is a <see cref="Resize"/>: without memory the old one stays.</remarks>
        public override GfxDevice CreateDevice(IntPtr window, int pixelWidth, int pixelHeight, byte[] program)
        {
            CheckThread();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelWidth);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelHeight);

            if (_device == null || window != _window || Gfx != null)
            {
                throw new InvalidOperationException("One device, on the window given to BindWindow");
            }

            (_requestedWidth, _requestedHeight) = (pixelWidth, pixelHeight);
            ResizeBackBuffer();
            Gfx = _device;

            return _device;
        }

        public override bool HasDevice => Gfx != null;

        // ---- the frame ----

        public override bool BeginFrame() => HasDevice && !_api.IsLost;

        public override bool WillRead()
        {
            CheckThread();

            return _device?.WillRead() ?? false;
        }

        public override long WindowWait => _device?.WindowWait ?? 0;

        /// <inheritdoc/>
        /// <remarks>The wait for the window's texture is at the first draw on the back buffer, or here for a copy. A window that
        /// shows nothing gives none, and what is drawn on the back buffer is left out. From one on the screen that is no failure, but nobody has seen
        /// the frame: SDL's Vulkan driver does it when the surface is lost.</remarks>
        public override void Present()
        {
            CheckThread();
            PresentFailed = FrameLost = false;

            if (_api.IsLost)
            {
                return;
            }

            _device.Present(out bool shown);
            LookAtFailures(); // before anything else is asked of the window
            bool lost = _frameFailed;
            _frameFailed = false;

            if (!lost && _lostFrames != 0 && ++_goodFrames >= GoodFrames)
            {
                _lostFrames = 0;
            }

            if (_device.WindowIsStuck)
            {
                ClaimAgain("a failed submit");
            }

            if (_modeWaits)
            {
                ApplyPresentMode();
            }

            if (_api.IsLost)
            {
                return;
            }

            FrameLost = lost;
            PresentFailed = lost || !shown && _api.WindowShows(_window);

            // nothing in it waited for the display
            if (lost && _presented + LostFrameTime - _api.Milliseconds is > 0 and var early)
            {
                _api.Pause((int)Math.Min(early, LostFrameTime));
            }

            _presented = _api.Milliseconds;
        }

        // Failures since the last look make the current frame a lost one, and enough of those a lost device. Before each use of
        // the window besides drawing, and at the end.
        private void LookAtFailures()
        {
            if (_api.IsLost || _failures == _api.Failures)
            {
                return;
            }

            if (_failures == 0)
            {
                _log?.Invoke($"SDL_GPU ({_driver}) lost a frame: {_api.FailureReason}; the next failures are not logged");
            }

            _failures = _api.Failures;

            if (_frameFailed)
            {
                return;
            }

            _frameFailed = true;
            _goodFrames = 0;
            long now = _api.Milliseconds;

            if (_lostFrames++ == 0)
            {
                _firstLost = now;
            }

            if (_lostFrames >= MostLostFrames && now - _firstLost >= LostFor)
            {
                _api.Lose($"{_lostFrames} frames were lost in {now - _firstLost} ms, the last one by: {_api.FailureReason}");
            }
        }

        // ---- for the GPU renderer ----

        public override IntPtr SdlGpuDevice => Device;
        public override string SdlGpuBackend => Device == IntPtr.Zero ? null : _driver;

        // an R8_UINT texture with sampler usage: SDL asserts there, which opens a box
        public override string GpuRendererRefusal => DebugMode ? "SDL's debug mode refuses the integer textures of the GPU renderer" : null;

        public override IntPtr SdlGpuTextureOf(GfxTarget target)
        {
            CheckThread();

            return _device != null && !_api.IsLost && _device.Owns(target) ? ((SdlGpuTarget)target).Handle : IntPtr.Zero;
        }

        public override bool SharesFrame => true;
        public override int FrameSubmits => _device?.LastFrameSubmits ?? 0;
        public override bool FrameCopied => _device is { LastFrameCopied: true };

        public override IntPtr FrameCommands()
        {
            CheckThread();
            _device.EndPass();

            return _device.Commands();
        }

        /// <exception cref="InvalidOperationException">There is a receiver already: both would release the fences.</exception>
        public override ISubmitReceiver SubmitReceiver
        {
            get => _device?.Receiver;
            set
            {
                CheckThread();

                if (_device == null)
                {
                    return;
                }

                _device.Receiver = value != null && _device.Receiver != null ? throw new InvalidOperationException("The submits have a receiver") : value;
            }
        }

        // ---- how it is presented ----

        public override bool VSync => _vsync;
        public override bool VSyncInForce => _claimed && PresentMode != PresentModeKind.Immediate;

        /// <inheritdoc/>
        /// <remarks>Applies at once. The device, the back buffer and what is recorded stay; SDL waits for the GPU while it makes
        /// the window's textures again.</remarks>
        public override void SetVSync(bool on)
        {
            CheckThread();
            if (_vsync != on)
            {
                _vsync = on;
                _refusedMode = null;
                ApplyPresentMode();
            }
        }

        /// <inheritdoc/>
        public override void SetMailbox(bool on, bool reset)
        {
            CheckThread();
            _mailbox = on;

            if (reset && _vsync)
            {
                _refusedMode = null;
                ApplyPresentMode();
            }
        }

        // FNA3D's choice (XNAToSDL_PresentMode). Only a change goes to SDL: its Vulkan driver makes the swapchain again each time.
        private void ApplyPresentMode()
        {
            LookAtFailures();

            if (!_claimed || _api.IsLost)
            {
                return;
            }

            // SDL makes the window's textures again, and the frame's commands may have one
            if (_device is { HoldsWindow: true })
            {
                _modeWaits = true;

                return;
            }

            _modeWaits = false;
            PresentModeKind wanted = !_vsync ? PresentModeKind.Immediate : _mailbox ? PresentModeKind.Mailbox : PresentModeKind.Vsync, mode = wanted;

            if (mode != PresentModeKind.Vsync && (mode == _refusedMode || !_api.SupportsPresentMode(Device, _window, Native(mode))))
            {
                mode = PresentModeKind.Vsync; // which every window has
            }

            if (mode != PresentMode)
            {
                if (!_api.SetPresentMode(Device, _window, Native(mode)))
                {
                    if (_api.IsLost)
                    {
                        _claimed = false;

                        return;
                    }

                    _refusedMode = mode;
                    _log?.Invoke($"SDL_GPU ({_driver}): present mode {mode} failed: {_api.Error}");
                    ClaimAgain("a failed present mode");

                    return;
                }

                PresentMode = mode;
            }

            if (wanted == PresentModeKind.Immediate && mode != wanted && _refusedMode == null && !_saidVsync)
            {
                _saidVsync = true;
                _log?.Invoke($"SDL_GPU ({_driver}): vsync off is not possible on this window");
            }
        }

        // After a failed change of the present mode SDL's Direct3D 12 driver has no swapchain for the window, and answers true when
        // the old mode is set (SDL_gpu_d3d12.c, D3D12_SetSwapchainParameters); its Vulkan driver has stored the new mode. After a
        // failed submit both may still use the window's texture (SdlGpuGfxDevice.WindowIsStuck). A new claim makes them whole,
        // with vsync. No command buffer has the window's texture here.
        private void ClaimAgain(string after)
        {
            _api.ReleaseWindow(Device, _window);
            _claimed = _api.ClaimWindow(Device, _window);
            PresentMode = PresentModeKind.Vsync;
            _device?.WindowIsClaimed();
            _modeWaits = _device != null; // the mode that was asked for, if it was not refused

            // without a device it is a refusal of the backend
            if (!_claimed && _device != null)
            {
                _api.Lose($"the window could not be claimed again after {after}: {_api.Error}");
            }
        }

        private static SDL_GPUPresentMode Native(PresentModeKind mode) => mode switch
        {
            PresentModeKind.Immediate => SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_IMMEDIATE,
            PresentModeKind.Mailbox => SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_MAILBOX,
            _ => SDL_GPUPresentMode.SDL_GPU_PRESENTMODE_VSYNC
        };

        // ---- the back buffer ----

        public override int BackBufferWidth => _device?.BackBufferSize.X ?? 0;
        public override int BackBufferHeight => _device?.BackBufferSize.Y ?? 0;
        public override int RequestedWidth => _requestedWidth;
        public override int RequestedHeight => _requestedHeight;

        /// <inheritdoc/>
        /// <remarks>Waits for nothing. Without memory the old back buffer stays, and its picture is scaled to the window.</remarks>
        public override void Resize(int pixelWidth, int pixelHeight)
        {
            CheckThread();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelWidth);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelHeight);
            (_requestedWidth, _requestedHeight) = (pixelWidth, pixelHeight);
            ApplyPresentMode(); // SetMailbox may wait for this

            if (ResizeBackBuffer())
            {
                RaiseReset();
            }
        }

        private bool ResizeBackBuffer()
        {
            if (_device.ResizeBackBuffer(_requestedWidth, _requestedHeight))
            {
                _resizeFailed = false;

                return true;
            }

            if (!_resizeFailed)
            {
                _resizeFailed = true; // the client compares RequestedWidth and BackBufferWidth, and asks again once a second
                _log?.Invoke($"SDL_GPU ({_driver}): the back buffer keeps its size: {_device.TargetError}");
            }

            return false;
        }

        public override bool KeepsBackBuffer => AlwaysCopies;

        public override bool SaveBackBuffer(string path)
        {
            int width = BackBufferWidth, height = BackBufferHeight;
            var pixels = new byte[width * height * 4];

            if (!Gfx.ReadPixels(null, new(0, 0, width, height), pixels))
            {
                if (_api.IsLost)
                {
                    return false; // told by the client
                }

                _log?.Invoke($"SDL_GPU ({_driver}): no screenshot, the back buffer cannot be read: {_api.Error}");

                return false;
            }

            using FileStream stream = File.Create(path);
            _savePicture(stream, width, height, pixels);

            return true;
        }

        // ---- displays: the device is not bound to one, and SDL follows the window ----

        public override int DisplayCount => _api.DisplayCount;
        public override string DisplayName(int index) => _api.DisplayName(index);
        public override DisplayMove CheckDisplay(int index, int count) => index < 0 || index >= count ? DisplayMove.Unknown : DisplayMove.Same;

        public override void MoveToDisplay(int index)
        {
        }

        // ---- names ----

        /// <summary>"SDL_GPU vulkan" and so on; null before a device was asked for: from then on the native driver has run, even
        /// if it gave none.</summary>
        public override string DriverName => _asked && !_disposed ? $"SDL_GPU {_driver}" : null;
        public override string AdapterName => Device == IntPtr.Zero ? null : _adapter;

        /// <inheritdoc/>
        /// <remarks>A lost device is left to the end of the process, and so is SDL's part of the window.</remarks>
        public override void Dispose()
        {
            CheckThread();
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Gfx = null;
            _device?.EndCommands(); // they may hold the window's texture
            LookAtFailures(); // that submit's too

            // From here on nothing happens on a lost device: SdlGpuCalls.
            // SDL waits for the GPU in here, so all that is released after it goes at once
            if (_claimed)
            {
                _claimed = false;
                _api.ReleaseWindow(Device, _window);
            }

            _device?.Dispose();
            _device = null;

            if (Device != IntPtr.Zero)
            {
                _api.DestroyDevice(Device);
                Device = IntPtr.Zero;
            }

            _api.ClearError(); // after a refusal another backend starts, and GpuDeviceLost reads the text after its presents
        }
    }
}
