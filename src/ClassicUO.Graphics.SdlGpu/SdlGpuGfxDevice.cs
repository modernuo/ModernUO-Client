// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using static SDL3.SDL;

namespace ClassicUO.Graphics.SdlGpu
{
    /// <summary>
    /// The interface on SDL_GPU: Vulkan, Direct3D 12 and Metal.
    /// </summary>
    /// <remarks>
    /// <para>A frame is two command buffers, each made when it is first needed: the uploads (<see cref="SdlGpuUploads"/>) and the
    /// drawing. All uploads of a frame therefore run before all its draws. What <see cref="GfxDevice"/> promises holds all the
    /// same: a <see cref="GfxWrite.Discard"/> cycles, so the draws recorded before it keep their buffer and the next one binds
    /// the new one; an <see cref="GfxWrite.Append"/> writes what no recorded draw reads; and pixels that a draw of the frame
    /// sampled are not written again.</para>
    /// <para>A failed submit loses the drawing that was recorded; the uploads go with the next one. The next frame goes on;
    /// <see cref="FailedSubmits"/> counts them, and <see cref="SdlGpuHost"/> decides when they are a loss of the device. An error
    /// that names a lost device is one at once.</para>
    /// </remarks>
    public sealed unsafe partial class SdlGpuGfxDevice : GfxDevice
    {
        private struct Bound
        {
            public SdlGpuBuffer Buffer;
            public int Cycles;
        }

        private readonly ISdlGpuApi _api;
        private readonly IntPtr _device, _window;
        private readonly SdlGpuUploads _uploads;
        private SdlGpuTarget _backBuffer;
        private readonly SDL_GPUTextureFormat _depthFormat, _depthStencilFormat;
        private readonly bool _hasBgr565, _hasBgra5551, _hasR32F, _hasR32FTarget;
        private readonly HashSet<IntPtr> _textures = new(), _buffers = new(); // all that are not released
        private bool _disposed;

        /// <summary>What the back buffer of a frame is. Known at its first draw on it.</summary>
        private enum Way
        {
            Unknown,

            /// <summary>The window's texture.</summary>
            Window,

            /// <summary>The texture <see cref="_backBuffer"/>, which <see cref="Present"/> copies to the window's.</summary>
            Copy,

            /// <summary>The window gave no texture: the draws are left out.</summary>
            Dropped
        }

        // ---- the frame ----
        private IntPtr _commands;
        private bool _refused; // SDL gave no command buffer for this frame
        private bool _asked, _acquired; // the command buffer asked for the window's texture, and got it
        private Way _way;
        private IntPtr _windowTexture; // of this frame; zero before it is asked for, and when there is none
        private uint _windowWidth, _windowHeight;
        private readonly bool _alwaysCopies, _clearValues;
        private bool _reads; // see WillRead
        private bool _stale; // the last picture is not in _backBuffer: it went into the window's texture, or is gone
        private bool _gone = true; // it is nowhere: nothing drawn yet, a resize, or a clear that was left out. The window must not keep what it has
        private bool _written; // _windowTexture has a picture of this frame
        private int _uncleaned; // submits of drawing since SDL last let go of the finished ones
        private long _uploadedBefore; // by the frames before this one

        /// <param name="device">SDL's; its owner destroys it, after this object.</param>
        /// <param name="width">Of the back buffer: the window's texture where that has this size, or one that is copied to it.</param>
        /// <param name="window">Claimed for the device; zero: none, and no <see cref="Present"/>.</param>
        /// <param name="copies">Never draw into the window's texture.</param>
        /// <exception cref="InvalidOperationException">There is no memory. Nothing is left behind.</exception>
        internal SdlGpuGfxDevice(ISdlGpuApi api, IntPtr device, int width, int height, IntPtr window = default, bool copies = false) : base(true)
        {
            _alwaysCopies = copies || window == IntPtr.Zero;
            _clearValues = api.Driver(device) == "direct3d12";
            _api = api;
            _window = window;
            _device = device;
            const SDL_GPUTextureUsageFlags Sampled = SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER;
            _hasBgr565 = api.Supports(device, Format(GfxFormat.Bgr565), Sampled);
            _hasBgra5551 = api.Supports(device, Format(GfxFormat.Bgra5551), Sampled);
            _hasR32F = api.Supports(device, Format(GfxFormat.R32F), Sampled);
            _hasR32FTarget = api.Supports(device, Format(GfxFormat.R32F), Sampled | SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_COLOR_TARGET);

            // of each pair every chip has at least one
            _depthFormat = FirstDepth(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_D24_UNORM, SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_D32_FLOAT);
            _depthStencilFormat = FirstDepth(SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_D24_UNORM_S8_UINT, SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_D32_FLOAT_S8_UINT);

            _backBuffer = (SdlGpuTarget)CreateTargetCore(width, height, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, false)
                ?? throw new InvalidOperationException($"No back buffer: {TargetError}");

            if (IsLost)
            {
                throw new InvalidOperationException($"The device is lost: {LostReason}");
            }

            try
            {
                _uploads = new SdlGpuUploads(api, device) { Failing = reason => LoseIfNamed(reason) };
                CreateDrawing();
            }
            catch
            {
                DisposeDrawing();
                _uploads?.Dispose();
                _backBuffer.Dispose();

                throw;
            }
        }

        // ---- the loss ----

        private string _lostReason;

        public override bool IsLost => _lostReason != null;
        public override string LostReason => _lostReason;

        /// <summary>From here on no function of SDL_GPU is called, also none that releases: on a lost device one may wait for good.
        /// What is recorded is forgotten.</summary>
        internal void Lose(string reason)
        {
            if (IsLost || _disposed)
            {
                return;
            }

            _lostReason = string.IsNullOrEmpty(reason) ? "SDL gives no reason" : reason;
            _uploads?.Stop();
            _commands = _pass = _windowTexture = IntPtr.Zero;
            _asked = _acquired = _written = false;
            _changes |= Changes.Pass; // so that a draw asks for the pass, and finds none
            _kept.Clear();
        }

        public override void NoteLoss(string reason) => Lose(reason);

        /// <summary>SDL's text names a lost device. Vulkan's errors are in it by name. Direct3D 12's are Windows' own texts, in the
        /// language of the user, and only the code after them can be known: DXGI_ERROR_DEVICE_REMOVED, _HUNG, _RESET and
        /// DRIVER_INTERNAL_ERROR.</summary>
        internal static bool NamesLoss(string error)
        {
            const StringComparison Plain = StringComparison.OrdinalIgnoreCase;

            return error != null && (error.Contains("DEVICE_LOST", Plain) || error.Contains("0x887A0005", Plain) || error.Contains("0x887A0006", Plain)
                || error.Contains("0x887A0007", Plain) || error.Contains("0x887A0020", Plain));
        }

        // after a failure
        private bool LoseIfNamed(string reason)
        {
            if (!IsLost && NamesLoss(reason))
            {
                Lose(reason);
            }

            return IsLost;
        }

#if CUO_DEVTOOLS
        public override bool SimulateLoss()
        {
            Lose("simulated");

            return true;
        }
#endif

        private SDL_GPUTextureFormat FirstDepth(SDL_GPUTextureFormat wanted, SDL_GPUTextureFormat other) =>
            _api.Supports(_device, wanted, SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_DEPTH_STENCIL_TARGET) ? wanted : other;

        internal SdlGpuTarget Target => _target;

        /// <summary>SDL does not tell its limit. This is that of Direct3D 12 and of the desktop drivers for Vulkan; where it is
        /// smaller, making the texture fails.</summary>
        public override int MaxTextureSize => 16384;

        protected override bool SupportsCore(GfxFormat format, bool target) => format switch
        {
            GfxFormat.Rgba8 => true,
            GfxFormat.BackBuffer => target,
            GfxFormat.R32F => target ? _hasR32FTarget : _hasR32F,
            GfxFormat.Bgr565 => !target && _hasBgr565,
            GfxFormat.Bgra5551 => !target && _hasBgra5551,
            _ => false
        };

        public override Rectangle TargetBounds => (_target ?? _backBuffer).Bounds;
        protected override Rectangle BackBufferBounds => _backBuffer.Bounds;
        protected override GfxFormat BackBufferFormat => GfxFormat.Rgba8;
        protected override bool IsCurrent(GfxTarget target) => _target == target;

        // ---- resources ----

        internal static SDL_GPUTextureFormat Format(GfxFormat format) => format switch
        {
            GfxFormat.Rgba8 or GfxFormat.BackBuffer => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM,
            GfxFormat.Bgr565 => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B5G6R5_UNORM,
            GfxFormat.Bgra5551 => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B5G5R5A1_UNORM,
            GfxFormat.R32F => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R32_FLOAT,
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };

        private static IntPtr Handle(GfxTexture texture) => texture is SdlGpuTexture t ? t.Handle : ((SdlGpuTarget)texture).Handle;

        // With Direct3D 12 a target knows one value that it is cleared to fast, and the debug layer warns of others. These are the
        // values that most of the client's targets have.
        private const float ClearDepth = 1; // of GfxClear

        private IntPtr NewTexture(int width, int height, SDL_GPUTextureFormat format, SDL_GPUTextureUsageFlags usage)
        {
            if (IsLost)
            {
                return IntPtr.Zero;
            }

            var info = new SDL_GPUTextureCreateInfo
            {
                type = SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D, format = format, usage = usage, width = (uint)width, height = (uint)height,
                layer_count_or_depth = 1, num_levels = 1, sample_count = SDL_GPUSampleCount.SDL_GPU_SAMPLECOUNT_1
            };

            IntPtr texture = _clearValues && usage != SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER
                ? _api.CreateTarget(_device, info, default, ClearDepth) : _api.CreateTexture(_device, info);

            if (texture != IntPtr.Zero)
            {
                _textures.Add(texture);
            }

            return texture;
        }

        private void ReleaseTexture(IntPtr texture)
        {
            _textures.Remove(texture);
            _api.ReleaseTexture(_device, texture);
        }

        // SDL_DestroyGPUDevice does not: their memory would stay until the process ends
        private void ReleaseLeft()
        {
            foreach (IntPtr texture in _textures)
            {
                _api.ReleaseTexture(_device, texture);
            }

            foreach (IntPtr buffer in _buffers)
            {
                _api.ReleaseBuffer(_device, buffer);
            }

            _textures.Clear();
            _buffers.Clear();
        }

        /// <exception cref="InvalidOperationException">SDL cannot make it: no memory.</exception>
        protected override GfxTexture CreateTextureCore(int width, int height, GfxFormat format)
        {
            IntPtr handle = NewTexture(width, height, Format(format), SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER);

            if (handle == IntPtr.Zero && !LoseIfNamed(_api.Error))
            {
                throw new InvalidOperationException($"No texture of {width}x{height} {format}: {_api.Error}");
            }

            return new SdlGpuTexture(this, handle, width, height, format);
        }

        private const SDL_GPUTextureUsageFlags ColourTarget = SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER | SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_COLOR_TARGET;

        protected override GfxTarget CreateTargetCore(int width, int height, GfxFormat format, GfxDepthBuffer depth, bool preserve)
        {
            if (format == GfxFormat.BackBuffer)
            {
                format = GfxFormat.Rgba8;
            }

            IntPtr colour = NewTexture(width, height, Format(format), ColourTarget);

            if (colour == IntPtr.Zero && LoseIfNamed(_api.Error))
            {
                return new SdlGpuTarget(this, IntPtr.Zero, IntPtr.Zero, width, height, format, depth, preserve);
            }

            if (colour == IntPtr.Zero)
            {
                TargetError = $"no colour texture of {width}x{height} {format}: {_api.Error}";

                return null;
            }

            IntPtr depthTexture = IntPtr.Zero;

            if (depth != GfxDepthBuffer.None)
            {
                SDL_GPUTextureFormat depthFormat = depth == GfxDepthBuffer.DepthStencil ? _depthStencilFormat : _depthFormat;
                depthTexture = NewTexture(width, height, depthFormat, SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_DEPTH_STENCIL_TARGET);

                if (depthTexture == IntPtr.Zero && !LoseIfNamed(_api.Error))
                {
                    TargetError = $"no depth texture of {width}x{height} {depthFormat}: {_api.Error}";
                    ReleaseTexture(colour);

                    return null;
                }
            }

            return new SdlGpuTarget(this, colour, depthTexture, width, height, format, depth, preserve);
        }

        /// <exception cref="InvalidOperationException">SDL cannot make it: no memory.</exception>
        protected override GfxBuffer CreateBufferCore(GfxBufferKind kind, int bytes, bool dynamic)
        {
            var info = new SDL_GPUBufferCreateInfo
            {
                usage = kind == GfxBufferKind.Indices16 ? SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_INDEX : SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_VERTEX,
                size = (uint)Math.Max(bytes, 4) // SDL makes none smaller
            };
            IntPtr handle = IsLost ? IntPtr.Zero : _api.CreateBuffer(_device, info);

            if (handle == IntPtr.Zero && !LoseIfNamed(_api.Error))
            {
                throw new InvalidOperationException($"No buffer of {bytes} bytes: {_api.Error}");
            }

            if (handle != IntPtr.Zero)
            {
                _buffers.Add(handle);
            }

            return new SdlGpuBuffer(this, handle, kind, bytes, dynamic);
        }

        protected override void UpdateCore(GfxTexture texture, in Rectangle rect, ReadOnlySpan<byte> data) =>
            _uploads.Update(Handle(texture), PixelSize(texture.Format), rect, data);

        // A buffer that is not dynamic has its one write before the first draw, so nothing uses it yet.
        protected override bool WriteCore(GfxBuffer buffer, int offset, ReadOnlySpan<byte> data, GfxWrite mode)
        {
            var target = (SdlGpuBuffer)buffer;
            bool cycle = mode == GfxWrite.Discard && buffer.Dynamic;

            if (cycle)
            {
                target.Cycles++;
            }

            return _uploads.Write(target, offset, data, cycle);
        }

        // Once the device is disposed they are all released, and the native one may be gone. A lost one is left alone.

        internal void Release(IntPtr texture, IntPtr depth)
        {
            if (_disposed || IsLost)
            {
                return;
            }

            Unbind(texture);
            _uploads?.BeforeRelease(texture);
            ReleaseTexture(texture);

            if (depth != IntPtr.Zero)
            {
                ReleaseTexture(depth);
            }
        }

        internal void ReleaseBuffer(SdlGpuBuffer buffer)
        {
            if (!_disposed && !IsLost)
            {
                EndPassWith(buffer);
                _uploads.BeforeRelease(buffer);
                _buffers.Remove(buffer.Handle);
                _api.ReleaseBuffer(_device, buffer.Handle);
            }
        }

        // ---- the frame ----

        /// <summary>Of uploads and drawing, since the start: submits that failed, frames without a command buffer, and failures
        /// to get the window's texture.</summary>
        internal int FailedSubmits => _uploads.Failures;

        /// <summary>SDL's reason for the last of them.</summary>
        internal string SubmitError => _uploads.FailureReason;

        /// <summary>Times that an upload had to wait for the GPU because the ring was full, since the start.</summary>
        public int RingWaits => _uploads.Waits;

        /// <summary>Bytes of pixels and buffer data that the last frame uploaded: from one <see cref="Submit()"/> to the next.
        /// </summary>
        public long LastFrameUploadBytes { get; private set; }

        public override string WriteError => _uploads.FailureReason;

        /// <summary>See <see cref="GfxHost.SubmitReceiver"/>.</summary>
        internal ISubmitReceiver Receiver;

        /// <summary>Submits of the last frame, of uploads and of drawing, those of its read-backs too.</summary>
        public int LastFrameSubmits { get; private set; }

        /// <summary>See <see cref="GfxHost.FrameCopied"/>.</summary>
        internal bool LastFrameCopied { get; private set; }

        private int _submits; // of drawing, in this frame
        private int _uploadSubmitsBefore;

        /// <summary>The command buffer that draws, for whoever records something besides passes, with <see cref="EndPass"/>
        /// before. Zero when SDL gives none: the frame is lost.</summary>
        internal IntPtr Commands()
        {
            if (_commands == IntPtr.Zero && !_refused && !IsLost)
            {
                _commands = _api.AcquireCommands(_device);

                if (_commands == IntPtr.Zero)
                {
                    _refused = true;
                    _uploads.Failed();
                }

                ForgetUniforms();
            }

            return _commands;
        }

        /// <summary>Sends what was recorded to the GPU: the uploads, then the drawing. What is empty is left out.</summary>
        /// <returns>False: the drawing is lost.</returns>
        internal bool Submit() => Submit(false);

        private bool Submit(bool wait)
        {
            EndPass();
            _uploads.Submit(); // a failure costs contents for a frame, but the drawing must go: it may present

            if (IsLost)
            {
                return GiveUp();
            }

            if (!wait)
            {
                EndWay();
                LastFrameUploadBytes = _uploads.Bytes - _uploadedBefore;
                _uploadedBefore = _uploads.Bytes;
                LastFrameSubmits = _uploads.Submits - _uploadSubmitsBefore + _submits + (_commands == IntPtr.Zero ? 0 : 1);
                _uploadSubmitsBefore = _uploads.Submits;
                _submits = 0;
            }

            bool good = !_refused;
            _refused = false;
            IntPtr commands = _commands, fence = IntPtr.Zero;
            _commands = IntPtr.Zero;

            if (commands == IntPtr.Zero)
            {
                if (!good)
                {
                    _gone = true;
                    Receiver?.Submitted(false, IntPtr.Zero);
                }

                return good;
            }

            if (wait)
            {
                _submits++;
            }

            int uploaded = _uploads.Done(), proven = 0; // their fences are released after the submit

            while (proven < _kept.Count && _api.IsDone(_device, _kept[proven]))
            {
                proven++;
            }

            bool cleans = _asked || _window == IntPtr.Zero;
            _asked = _acquired = false;

            bool wanted = Receiver is { WantsFence: true };

            if (wait || wanted)
            {
                fence = _api.SubmitWithFence(commands);
                good = fence != IntPtr.Zero;
            }
            else
            {
                good = _api.Submit(commands);
            }

            bool sent = good;

            if (!good)
            {
                _gone = true;
                _uploads.Failed();
            }
            else
            {
                if (cleans)
                {
                    _uploads.Free(uploaded, false);
                    _uncleaned = 0;
                }

                if (wait)
                {
                    good = _api.Wait(_device, fence);
                    _uncleaned = 0;

                    if (!good)
                    {
                        LoseIfNamed(_api.Error);
                    }
                }

                if (!cleans && !IsLost)
                {
                    Clean(uploaded, wait);
                }
            }

            if (IsLost)
            {
                return GiveUp();
            }

            Receiver?.Submitted(sent, wanted ? fence : IntPtr.Zero);

            if (!wanted && fence != IntPtr.Zero)
            {
                if (good)
                {
                    _api.ReleaseFence(_device, fence);
                }
                else
                {
                    _kept.Add(fence);
                }
            }

            ReleaseKept(proven);

            return good;
        }

        // The end of a frame, or of a read-back, on a lost device. A fence is left to the device.
        private bool GiveUp()
        {
            EndWay();
            _refused = false;
            _gone = true;
            Receiver?.Submitted(false, IntPtr.Zero);

            return false;
        }

        // Fences whose wait failed, the oldest first. SDL gives a released one to the next submit, and this one may still get
        // its signal.
        private readonly List<IntPtr> _kept = new List<IntPtr>();

        private void ReleaseKept(int count)
        {
            // the wait returns at once, and in it SDL lets go of the command buffer
            while (count-- > 0 && _api.Wait(_device, _kept[0]))
            {
                _api.ReleaseFence(_device, _kept[0]);
                _kept.RemoveAt(0);
            }
        }

        // Vulkan lets go of finished command buffers, with their memory, only in a wait and, with a window, in the submit that
        // asked for its texture (SDL_gpu_vulkan.c, VULKAN_Submit: performCleanups). Frames that are not presented would
        // collect them. The wait for a fence that is done returns at once and lets go of all that are.
        private void Clean(int uploaded, bool waited)
        {
            const int Most = 8; // drawing alone has no fence of ours: wait for the GPU now and then

            if (uploaded > 0)
            {
                _uploads.Free(uploaded, true);
                _uncleaned = 0;
            }
            else if (!waited && ++_uncleaned >= Most)
            {
                _api.WaitIdle(_device);
                _uncleaned = 0;
            }
        }

        // ---- the window ----

        /// <summary>The window's texture, when this frame draws into it or copies to it; zero before that is known.</summary>
        internal IntPtr WindowTexture => _windowTexture;

        /// <summary>Stopwatch ticks that the current frame waited for the window's texture, until its <see cref="Present"/>.</summary>
        internal long WindowWait { get; private set; }

        /// <summary>See <see cref="GfxHost.WillRead"/>.</summary>
        internal bool WillRead()
        {
            _reads = true;

            return !_acquired && _way != Way.Dropped;
        }

        // At the first draw on the back buffer, so that the wait comes after the building of the frame.
        private void ChooseWay()
        {
            if (_alwaysCopies || _reads)
            {
                _way = Way.Copy;

                return;
            }

            long start = Stopwatch.GetTimestamp();
            _windowTexture = _windowTexture != IntPtr.Zero ? _windowTexture : AskWindow();
            WindowWait += Stopwatch.GetTimestamp() - start;

            // SDL makes the textures again when the window changes, so size and format can be others than the frame was made for
            _way = _windowTexture == IntPtr.Zero ? Way.Dropped
                : _windowWidth == (uint)_backBuffer.Width && _windowHeight == (uint)_backBuffer.Height && _pipelines.HasWindowFormat(_api.WindowFormat(_device, _window)) ? Way.Window
                : Way.Copy;

            _stale |= _way == Way.Window;
        }

        // The window's texture goes with the commands that have it, whoever ends them. No pass is open.
        private void EndWay()
        {
            if (_windowTexture != IntPtr.Zero && !_written)
            {
                // SDL shows it all the same, and its contents are undefined: the back buffer was resized after the draws, say
                var black = new SDL_GPUColorTargetInfo
                {
                    texture = _windowTexture, clear_color = new SDL_FColor { a = 1 }, load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_CLEAR, store_op = SDL_GPUStoreOp.SDL_GPU_STOREOP_STORE
                };
                IntPtr pass = _api.BeginRender(_commands, &black, null);

                if (pass != IntPtr.Zero)
                {
                    _api.EndRender(pass);
                }

                _gone |= _stale; // the picture was in the window alone
            }

            _written = false;
            _way = Way.Unknown;
            _windowTexture = IntPtr.Zero;
            _reads = false;
            WindowWait = 0;
        }

        // no pass is open
        private IntPtr AskWindow()
        {
            _asked = true;

            if (!_api.AcquireSwapchain(_commands, _window, out IntPtr texture, out _windowWidth, out _windowHeight))
            {
                _uploads.Failed();

                return IntPtr.Zero;
            }

            _acquired |= texture != IntPtr.Zero;

            return texture;
        }

        /// <summary>The window's texture, for the drawing command buffer of this frame, which must then be submitted and not be
        /// cancelled. Ends the pass. Waits while two frames are in flight. Late in the frame: what is recorded before it does
        /// not wait.</summary>
        /// <param name="width">May differ from that of the back buffer.</param>
        /// <returns>Zero when the window shows nothing, or on a failure, which is counted.</returns>
        internal IntPtr AcquireWindow(out uint width, out uint height)
        {
            EndPass();
            _windowTexture = Commands() == IntPtr.Zero ? IntPtr.Zero : AskWindow();
            (width, height) = _windowTexture == IntPtr.Zero ? (0, 0) : (_windowWidth, _windowHeight);

            return _windowTexture;
        }

        /// <summary>Submits the frame, which shows it. If it was not drawn into the window's texture, the back buffer is copied to
        /// that before, and keeps its picture.</summary>
        /// <param name="shown">The window gave a texture.</param>
        /// <returns>False: the drawing is lost.</returns>
        internal bool Present(out bool shown)
        {
            EndPass(); // a clear that waits may be all there is

            bool drawn = !_stale && !_gone;

            if (drawn && _windowTexture == IntPtr.Zero && _way is Way.Copy or Way.Unknown)
            {
                AcquireWindow(out _, out _);
            }

            // With nothing on the back buffer the window keeps its picture, unless that is out of date. After a resize in the
            // middle of the frame it gets what was drawn before, in the old size, which is no picture to stay either.
            shown = _windowTexture != IntPtr.Zero ? drawn || _written && _way == Way.Window : _way == Way.Unknown && _stale && !_gone && !_refused;

            LastFrameCopied = drawn && _windowTexture != IntPtr.Zero;

            if (LastFrameCopied)
            {
                _written = true;
                _api.Blit(_commands, new SDL_GPUBlitInfo
                {
                    source = new SDL_GPUBlitRegion { texture = _backBuffer.Handle, w = (uint)_backBuffer.Width, h = (uint)_backBuffer.Height },
                    destination = new SDL_GPUBlitRegion { texture = _windowTexture, w = _windowWidth, h = _windowHeight },
                    load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_DONT_CARE, filter = SDL_GPUFilter.SDL_GPU_FILTER_NEAREST
                });
            }

            return Submit();
        }

        /// <summary>The recorded commands have the window's texture.</summary>
        internal bool HoldsWindow => _acquired;

        internal Point BackBufferSize => new(_backBuffer.Width, _backBuffer.Height);

        /// <summary>Another back buffer, without a wait: SDL keeps the old one while the GPU draws with it. If it is current it
        /// stays so, with viewport and clip on all of it; what was drawn is gone, and a clear that waits is still done.</summary>
        /// <returns>False: there is no memory (<see cref="GfxDevice.TargetError"/>), and nothing changed.</returns>
        internal bool ResizeBackBuffer(int width, int height)
        {
            if (BackBufferSize == new Point(width, height))
            {
                return true;
            }

            var next = (SdlGpuTarget)CreateTargetCore(width, height, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, false);

            if (next == null)
            {
                return false;
            }

            SdlGpuTarget old = _backBuffer;
            _backBuffer = next;
            _stale = _gone = true;

            if (_way == Way.Window)
            {
                _way = Way.Copy; // the window's texture has the old size
            }

            if (_target == null)
            {
                MovePass();
            }

            old.Dispose();

            return true;
        }

        /// <summary>For the end, before the window is released: what is recorded is lost, but SDL allows no cancel once the
        /// command buffer has the window's texture. Its draws then run, so their uploads go before them.</summary>
        internal void EndCommands()
        {
            CloseRender();
            EndWay();

            if (_commands != IntPtr.Zero)
            {
                if (_acquired)
                {
                    _uploads.Submit();

                    if (IsLost)
                    {
                        return;
                    }

                    if (!_api.Submit(_commands))
                    {
                        _uploads.Failed(); // a loss that shows only here: the end then leaves the device alone
                    }
                }
                else
                {
                    _api.Cancel(_commands);
                }

                _commands = IntPtr.Zero;
                _asked = _acquired = false;
            }
        }

        // ---- the rest ----

        private bool _readFailed; // the last read gave zeros
        protected override bool ReadFailed => _readFailed;

        // Two submits like the end of a frame, and the wait; the pass opens again at the next draw. The contents are zeros when
        // nothing can be read.
        protected override void ReadPixelsCore(GfxTarget target, in Rectangle rect, Span<byte> into)
        {
            // The window's texture cannot be read, and the submit in here would show the picture before it is complete. A frame that
            // has not asked for it yet takes the copy.
            _reads |= _way == Way.Unknown;
            EndPass();

            if (IsLost || _acquired || target == null && (_stale || _way == Way.Dropped))
            {
                _readFailed = true;
                into.Clear();

                return;
            }

            var info = new SDL_GPUTransferBufferCreateInfo { usage = SDL_GPUTransferBufferUsage.SDL_GPU_TRANSFERBUFFERUSAGE_DOWNLOAD, size = (uint)into.Length };
            IntPtr memory = _api.CreateTransferBuffer(_device, info);
            byte* pixels = null;

            if (memory != IntPtr.Zero && Commands() != IntPtr.Zero)
            {
                IntPtr copy = _api.BeginCopy(_commands);
                var source = new SDL_GPUTextureRegion
                {
                    texture = ((SdlGpuTarget)target ?? _backBuffer).Handle, x = (uint)rect.X, y = (uint)rect.Y, w = (uint)rect.Width, h = (uint)rect.Height, d = 1
                };
                _api.DownloadFromTexture(copy, source, new SDL_GPUTextureTransferInfo { transfer_buffer = memory });
                _api.EndCopy(copy);

                // The wait is needed even if the GPU is done: only in it does SDL's Direct3D 12 driver put the rows together.
                if (Submit(true))
                {
                    pixels = _api.Map(_device, memory, false);
                }
            }

            _readFailed = pixels == null;

            if (pixels == null)
            {
                into.Clear();
            }
            else
            {
                new ReadOnlySpan<byte>(pixels, into.Length).CopyTo(into);
                _api.Unmap(_device, memory);
            }

            if (memory != IntPtr.Zero && !IsLost)
            {
                _api.ReleaseTransferBuffer(_device, memory);
            }
        }

        protected override void DisposeCore()
        {
            EndCommands();
            _target = null;

            if (IsLost)
            {
                _disposed = true;

                return;
            }

            DisposeDrawing();
            ReleaseKept(_kept.Count); // what cannot be waited for is left to the device: see SdlGpuUploads.Dispose
            _uploads.Dispose();
            _backBuffer.Dispose();
            ReleaseLeft();
            _disposed = true;
        }
    }
}
