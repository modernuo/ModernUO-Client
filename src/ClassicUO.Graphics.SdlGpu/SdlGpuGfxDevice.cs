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
    /// <para>Whatever SDL refuses makes the device lost: see <see cref="SdlGpuCalls"/>. Only the window may give no texture. The
    /// frame is then submitted all the same, so what it drew into targets is there; only nobody saw it.</para>
    /// </remarks>
    public sealed unsafe partial class SdlGpuGfxDevice : GfxDevice
    {
        private struct Bound
        {
            public SdlGpuBuffer Buffer;
            public int Cycles;
            public IntPtr Handle;
            public uint Offset;
        }

        // of the native device: Take puts others here after a loss
        private SdlGpuCalls _api;
        private IntPtr _device, _window;
        private SdlGpuUploads _uploads;
        private SdlGpuTarget _backBuffer;
        private SDL_GPUTextureFormat _depthFormat, _depthStencilFormat;
        private bool _hasBgr565, _hasBgra5551, _hasR32F, _hasR32FTarget, _clearValues;

        // all that are not disposed, without those that the device made for itself
        private readonly HashSet<GfxTexture> _textures = new();
        private readonly HashSet<GfxBuffer> _buffers = new();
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
        private bool _asked, _acquired; // the command buffer asked for the window's texture, and got it
        private Way _way;
        private IntPtr _windowTexture; // of this frame; zero before it is asked for, and when there is none
        private uint _windowWidth, _windowHeight;
        private readonly bool _alwaysCopies;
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
        /// <exception cref="InvalidOperationException">There is no memory: nothing is left behind. Or the device is lost, and all is.</exception>
        internal SdlGpuGfxDevice(SdlGpuCalls api, IntPtr device, int width, int height, IntPtr window = default, bool copies = false) : base(true)
        {
            _alwaysCopies = copies || window == IntPtr.Zero;

            try
            {
                api.Losing = Forget;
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

                _backBuffer = NewBackBuffer(width, height) ?? throw new InvalidOperationException($"No back buffer: {TargetError}");

                if (IsLost)
                {
                    throw new InvalidOperationException($"The device is lost: {LostReason}");
                }

                _uploads = new SdlGpuUploads(api, device);
                CreateDrawing();
            }
            catch
            {
                DisposeDrawing();
                _uploads?.Dispose();
                _backBuffer?.Dispose();

                throw;
            }
        }

        private SdlGpuTarget NewBackBuffer(int width, int height)
        {
            var target = (SdlGpuTarget)CreateTargetCore(width, height, GfxFormat.Rgba8, GfxDepthBuffer.DepthStencil, false);
            _textures.Remove(target);

            return target;
        }

        // ---- a new native device after a loss ----

        public override IReadOnlyCollection<GfxTexture> LiveTextures => _textures;
        public override IReadOnlyCollection<GfxBuffer> LiveBuffers => _buffers;

        // of the object whose place this one's native device is to take, in the order of its lists
        private (IntPtr Handle, IntPtr Depth)[] _nextTextures;
        private SdlGpuBuffer[] _nextBuffers;
        private long _nextBytes;

        /// <summary>Before <paramref name="lost"/> takes the native device of this object (<see cref="Take"/>): makes all that is alive
        /// there. Nothing changes there.</summary>
        /// <exception cref="InvalidOperationException">There is no memory, a format is missing, or this device is lost.</exception>
        internal void MakeAllOf(SdlGpuGfxDevice lost)
        {
            _nextTextures = new (IntPtr, IntPtr)[lost._textures.Count];
            _nextBuffers = new SdlGpuBuffer[lost._buffers.Count];
            int i = 0;

            foreach (GfxTexture texture in lost._textures)
            {
                if (!Supports(texture.Format, texture is GfxTarget))
                {
                    throw new InvalidOperationException($"It has no textures of format {texture.Format}, which are in use");
                }

                ref (IntPtr Handle, IntPtr Depth) next = ref _nextTextures[i++];

                if (texture is not GfxTarget target)
                {
                    next.Handle = NewPicture(texture.Width, texture.Height, texture.Format);
                }
                else if (!NewTarget(target.Width, target.Height, target.Format, target.DepthBuffer, out next.Handle, out next.Depth))
                {
                    throw new InvalidOperationException(TargetError);
                }

                _nextBytes += next.Handle == IntPtr.Zero ? 0 : SizeOf(texture);
            }

            i = 0;

            foreach (GfxBuffer buffer in lost._buffers)
            {
                SdlGpuBuffer next = _nextBuffers[i++] = MakeBuffer(buffer.Kind, buffer.SizeInBytes, buffer.Dynamic);
                _nextBytes += next.Handle == IntPtr.Zero || next.Block != null ? 0 : buffer.SizeInBytes;
            }

            if (IsLost)
            {
                throw new InvalidOperationException($"The device is lost: {LostReason}");
            }
        }

        /// <summary>From here on this object, which is lost, has the native device of <paramref name="next"/> with all that was made there.
        /// All or nothing: it can only fail before the first change. <paramref name="next"/> is not used any more, nor disposed.</summary>
        internal void Take(SdlGpuGfxDevice next)
        {
            Action forget = Forget;
            (_api, _device, _window, _uploads, _pipelines, _samplers) = (next._api, next._device, next._window, next._uploads, next._pipelines, next._samplers);
            (_backBuffer, _dummy, _corners) = (next._backBuffer, next._dummy, next._corners);
            (_blocks, _freeBlock, _bufferEpoch, _retiredSlots) = (next._blocks, next._freeBlock, next._bufferEpoch, false);
            _lostBlockBytes = 0;
            _backBuffer.Device = _dummy.Device = _corners.Device = this;
            (_depthFormat, _depthStencilFormat, _clearValues) = (next._depthFormat, next._depthStencilFormat, next._clearValues);
            (_hasBgr565, _hasBgra5551, _hasR32F, _hasR32FTarget) = (next._hasBgr565, next._hasBgra5551, next._hasR32F, next._hasR32FTarget);
            Receiver = next.Receiver;
            _api.Losing = forget;
            int i = 0;

            foreach (GfxTexture texture in _textures)
            {
                (IntPtr handle, IntPtr depth) = next._nextTextures[i++];

                if (texture is SdlGpuTarget target)
                {
                    (target.Handle, target.DepthHandle) = (handle, depth);
                }
                else
                {
                    ((SdlGpuTexture)texture).Handle = handle;
                }

                Empty(texture);
            }

            i = 0;

            foreach (GfxBuffer buffer in _buffers)
            {
                SdlGpuBuffer made = next._nextBuffers[i++], current = (SdlGpuBuffer)buffer;
                (current.Handle, current.Block, current.Offset, current.Touched) = (made.Handle, made.Block, made.Offset, -1);
                Empty(buffer);
            }

            // Forget has dropped what was recorded; the rest of an unfinished frame goes here
            _colour = default;
            _depth = default;
            _way = Way.Unknown;
            _reads = _stale = false;
            _gone = _hasWindow = true;
            _uncleaned = _submits = _uploadSubmitsBefore = 0;
            _uploadedBefore = next._uploadedBefore;
            WindowWait = 0;
            WindowError = null;
            WindowGaveNothing = false;
            SetTarget(null, GfxLoad.Discard, GfxLoad.Discard, default);
            ForgetState();
            Losses++;
            Resets++;
        }

        /// <summary>Bytes of what the native device holds for this object, for the log. SDL's own part and the copies of a buffer
        /// that is written while the GPU reads it are not in it. What was made on a lost device has none.</summary>
        internal long MemoryHeld()
        {
            long bytes = SdlGpuUploads.RingSize + SizeOf(_backBuffer) + _nextBytes + (long)_blocks.Count * BlockBytes + _lostBlockBytes;

            foreach (GfxTexture texture in _textures)
            {
                bytes += Handle(texture) == IntPtr.Zero ? 0 : SizeOf(texture);
            }

            foreach (GfxBuffer buffer in _buffers)
            {
                var native = (SdlGpuBuffer)buffer;
                bytes += native.Handle == IntPtr.Zero || native.Block != null ? 0 : buffer.SizeInBytes;
            }

            return bytes;
        }

        private static long SizeOf(GfxTexture texture) =>
            (long)texture.Width * texture.Height * (PixelSize(texture.Format) + (texture is GfxTarget { DepthBuffer: not GfxDepthBuffer.None } ? 4 : 0));

        internal SdlGpuGfxDevice(ISdlGpuApi api, IntPtr device, int width, int height) : this(new SdlGpuCalls(api), device, width, height)
        {
        }

        // ---- the loss: SdlGpuCalls notices it, and lets no call through any more ----

        public override bool IsLost => _api.IsLost;
        public override string LostReason => _api.LostReason;

        // What is recorded, also by a function that is still running: it finds no pass and no command buffer.
        private void Forget()
        {
            _uploads?.Forget();
            _lostBlockBytes += (long)_blocks.Count * BlockBytes;
            _blocks.Clear();
            _freeBlock = null;
            _retiredSlots = false;
            _commands = _pass = _windowTexture = IntPtr.Zero;
            _asked = _acquired = _written = false;
            _changes |= Changes.Pass; // so that a draw asks for the pass, and finds none
        }

        public override void NoteLoss(string reason)
        {
            if (!_disposed)
            {
                _api.Lose(reason);
            }
        }

        public override bool LostByFailure() => _api.Failed();

#if CUO_DEVTOOLS
        public override bool SimulateLoss()
        {
            NoteLoss("simulated");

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
            var info = new SDL_GPUTextureCreateInfo
            {
                type = SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D, format = format, usage = usage, width = (uint)width, height = (uint)height,
                layer_count_or_depth = 1, num_levels = 1, sample_count = SDL_GPUSampleCount.SDL_GPU_SAMPLECOUNT_1
            };

            IntPtr texture = _clearValues && usage != SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER
                ? _api.CreateTarget(_device, info, default, ClearDepth) : _api.CreateTexture(_device, info);

            return texture;
        }

        private void ReleaseTextures(IntPtr texture, IntPtr depth)
        {
            _api.ReleaseTexture(_device, texture);

            if (depth != IntPtr.Zero)
            {
                _api.ReleaseTexture(_device, depth);
            }
        }

        // SDL_DestroyGPUDevice does not: their memory would stay until the process ends
        private void ReleaseLeft()
        {
            foreach (GfxTexture texture in _textures)
            {
                ReleaseTextures(Handle(texture), texture is SdlGpuTarget target ? target.DepthHandle : IntPtr.Zero);
            }

            foreach (GfxBuffer buffer in _buffers)
            {
                if (((SdlGpuBuffer)buffer).Block == null) _api.ReleaseBuffer(_device, ((SdlGpuBuffer)buffer).Handle);
            }

            foreach (SmallBlock block in _blocks) _api.ReleaseBuffer(_device, block.Handle);
            _blocks.Clear();

            _textures.Clear();
            _buffers.Clear();
        }

        /// <exception cref="InvalidOperationException">SDL cannot make it: no memory.</exception>
        protected override GfxTexture CreateTextureCore(int width, int height, GfxFormat format)
        {
            var texture = new SdlGpuTexture(this, NewPicture(width, height, format), width, height, format);
            _textures.Add(texture);

            return texture;
        }

        private IntPtr NewPicture(int width, int height, GfxFormat format)
        {
            IntPtr handle = NewTexture(width, height, Format(format), SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER);

            if (handle == IntPtr.Zero && !IsLost)
            {
                throw new InvalidOperationException($"No texture of {width}x{height} {format}: {_api.Error}");
            }

            return handle;
        }

        private const SDL_GPUTextureUsageFlags ColourTarget = SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER | SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_COLOR_TARGET;

        protected override GfxTarget CreateTargetCore(int width, int height, GfxFormat format, GfxDepthBuffer depth, bool preserve)
        {
            if (format == GfxFormat.BackBuffer)
            {
                format = GfxFormat.Rgba8;
            }

            if (!NewTarget(width, height, format, depth, out IntPtr colour, out IntPtr depthTexture))
            {
                return null;
            }

            var target = new SdlGpuTarget(this, colour, depthTexture, width, height, format, depth, preserve);
            _textures.Add(target);

            return target;
        }

        // False: no memory, and nothing is left (TargetError). On a lost device there is no failure, and zero.
        private bool NewTarget(int width, int height, GfxFormat format, GfxDepthBuffer depth, out IntPtr colour, out IntPtr depthTexture)
        {
            colour = NewTexture(width, height, Format(format), ColourTarget);
            depthTexture = IntPtr.Zero;

            if (colour == IntPtr.Zero)
            {
                TargetError = IsLost ? null : $"no colour texture of {width}x{height} {format}: {_api.Error}";

                return IsLost;
            }

            if (depth != GfxDepthBuffer.None)
            {
                SDL_GPUTextureFormat depthFormat = depth == GfxDepthBuffer.DepthStencil ? _depthStencilFormat : _depthFormat;
                depthTexture = NewTexture(width, height, depthFormat, SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_DEPTH_STENCIL_TARGET);

                if (depthTexture == IntPtr.Zero && !IsLost)
                {
                    TargetError = $"no depth texture of {width}x{height} {depthFormat}: {_api.Error}";
                    ReleaseTextures(colour, IntPtr.Zero);

                    return false;
                }
            }

            return true;
        }

        /// <exception cref="InvalidOperationException">SDL cannot make it: no memory.</exception>
        protected override GfxBuffer CreateBufferCore(GfxBufferKind kind, int bytes, bool dynamic)
        {
            SdlGpuBuffer buffer = MakeBuffer(kind, bytes, dynamic);
            _buffers.Add(buffer);

            return buffer;
        }

        private IntPtr NewBuffer(GfxBufferKind kind, int bytes, bool mayRefuse = false)
        {
            var info = new SDL_GPUBufferCreateInfo
            {
                usage = kind == GfxBufferKind.Indices16 ? SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_INDEX : SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_VERTEX,
                size = (uint)Math.Max(bytes, 4) // SDL makes none smaller
            };
            IntPtr handle = _api.CreateBuffer(_device, info);

            if (handle == IntPtr.Zero && !IsLost)
            {
                _writeError = $"No buffer of {bytes} bytes: {_api.Error}";
                if (mayRefuse) return handle;
                throw new InvalidOperationException(_writeError);
            }

            return handle;
        }

        protected override void UpdateCore(GfxTexture texture, in Rectangle rect, ReadOnlySpan<byte> data) =>
            _uploads.Update(Handle(texture), PixelSize(texture.Format), rect, data);

        // A buffer that is not dynamic has its one write before the first draw, so nothing uses it yet.
        protected override bool WriteCore(GfxBuffer buffer, int offset, ReadOnlySpan<byte> data, GfxWrite mode)
        {
            var target = (SdlGpuBuffer)buffer;
            bool cycle = mode == GfxWrite.Discard && buffer.Dynamic;

            if (target.Block != null)
            {
                if (cycle && target.Touched == _bufferEpoch)
                {
                    _uploads.BeforeRelease(target);
                    SmallBlock old = target.Block;
                    uint oldOffset = target.Offset;
                    if (!AssignSlot(target, mayRefuse: true)) return false;
                    if (!IsLost) RetireSlot(old, oldOffset, buffer.SizeInBytes);
                }
                target.Touched = _bufferEpoch;
                _writeError = null;
                cycle = false;
            }

            if (cycle)
            {
                target.Cycles++;
            }

            _uploads.Write(target, offset, data, cycle);

            return true; // refused is lost
        }

        // Once the device is disposed they are all released, and the native one may be gone. A lost one is left alone.

        internal void Release(GfxTexture owner, IntPtr texture, IntPtr depth)
        {
            _textures.Remove(owner);

            if (_disposed || IsLost)
            {
                return;
            }

            Unbind(texture);
            ReleaseTextures(texture, depth);
        }

        internal void ReleaseBuffer(SdlGpuBuffer buffer)
        {
            _buffers.Remove(buffer);

            if (!_disposed && !IsLost)
            {
                EndPassWith(buffer);
                _uploads.BeforeRelease(buffer);
                if (buffer.Block != null) RetireSlot(buffer.Block, buffer.Offset, buffer.SizeInBytes);
                else _api.ReleaseBuffer(_device, buffer.Handle);
            }
        }

        // ---- the frame ----

        /// <summary>Times that an upload had to wait for the GPU because the ring was full, since the start.</summary>
        public int RingWaits => _uploads.Waits;

        /// <summary>Bytes of pixels and buffer data that the last frame uploaded: from one <see cref="Submit()"/> to the next.
        /// </summary>
        public long LastFrameUploadBytes { get; private set; }

        /// <summary>See <see cref="GfxHost.SubmitReceiver"/>.</summary>
        internal ISubmitReceiver Receiver;

        /// <summary>Submits of the last frame, of uploads and of drawing, those of its read-backs too.</summary>
        public int LastFrameSubmits { get; private set; }

        /// <summary>See <see cref="GfxHost.FrameCopied"/>.</summary>
        internal bool LastFrameCopied { get; private set; }

        private int _submits; // of drawing, in this frame
        private int _uploadSubmitsBefore;

        /// <summary>The command buffer that draws, for whoever records something besides passes, with <see cref="EndPass"/>
        /// before. Zero when SDL gives none: the device is lost.</summary>
        internal IntPtr Commands()
        {
            if (_commands == IntPtr.Zero)
            {
                _commands = _api.AcquireCommands(_device);
                ForgetUniforms();
            }

            return _commands;
        }

        /// <summary>Sends what was recorded to the GPU: the uploads, then the drawing. What is empty is left out.</summary>
        /// <returns>False: the device is lost.</returns>
        internal bool Submit() => Submit(false);

        private bool Submit(bool wait)
        {
            EndPass();
            _uploads.Submit();

            if (!wait)
            {
                EndWay();
                LastFrameUploadBytes = _uploads.Bytes - _uploadedBefore;
                _uploadedBefore = _uploads.Bytes;
                LastFrameSubmits = _uploads.Submits - _uploadSubmitsBefore + _submits + (_commands == IntPtr.Zero ? 0 : 1);
                _uploadSubmitsBefore = _uploads.Submits;
                _submits = 0;
            }

            IntPtr commands = _commands, fence = IntPtr.Zero;
            _commands = IntPtr.Zero;

            if (commands == IntPtr.Zero)
            {
                SubmittedSlots();
                return !IsLost;
            }

            if (wait)
            {
                _submits++;
            }

            int uploaded = _uploads.Done(); // their fences are released after the submit
            bool cleans = _asked || _window == IntPtr.Zero, wanted = Receiver is { WantsFence: true };
            _asked = _acquired = false;

            if (wait || wanted)
            {
                fence = _api.SubmitWithFence(commands);
            }
            else
            {
                _api.Submit(commands);
            }

            if (cleans)
            {
                _uploads.Free(uploaded, false);
                _uncleaned = 0;
            }

            if (wait)
            {
                _api.Wait(_device, fence);
                _uncleaned = 0;
            }

            if (!cleans)
            {
                Clean(uploaded, wait);
            }

            if (IsLost)
            {
                return false; // the fence is left to the device
            }

            SubmittedSlots();
            Receiver?.Submitted(wanted ? fence : IntPtr.Zero);

            if (!wanted && fence != IntPtr.Zero)
            {
                _api.ReleaseFence(_device, fence);
            }

            return !IsLost;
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
            if (!HasWindow)
            {
                return IntPtr.Zero;
            }

            _asked = true;

            if (!_api.AcquireSwapchain(_commands, _window, out IntPtr texture, out _windowWidth, out _windowHeight))
            {
                WindowError = _api.Error;

                return IntPtr.Zero;
            }

            _acquired |= texture != IntPtr.Zero;
            WindowGaveNothing = texture == IntPtr.Zero;

            return texture;
        }

        /// <summary>The window's texture, for the drawing command buffer of this frame, which must then be submitted and not be
        /// cancelled. Ends the pass. Waits while two frames are in flight. Late in the frame: what is recorded before it does
        /// not wait.</summary>
        /// <param name="width">May differ from that of the back buffer.</param>
        /// <returns>Zero when the window shows nothing, or on a failure (<see cref="WindowError"/>).</returns>
        internal IntPtr AcquireWindow(out uint width, out uint height)
        {
            EndPass();
            _windowTexture = Commands() == IntPtr.Zero ? IntPtr.Zero : AskWindow();
            (width, height) = _windowTexture == IntPtr.Zero ? (0, 0) : (_windowWidth, _windowHeight);

            return _windowTexture;
        }

        /// <summary>Submits the frame, which shows it. If it was not drawn into the window's texture, the back buffer is copied to
        /// that before, and keeps its picture.</summary>
        /// <param name="shown">The window has the picture of this frame, or keeps its own because there is none.</param>
        /// <returns>False: the device is lost.</returns>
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
            shown = _windowTexture != IntPtr.Zero ? drawn || _written && _way == Way.Window : _way == Way.Unknown && _stale && !_gone;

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

        private bool _hasWindow = true;

        /// <summary>The window is claimed. Otherwise it is not asked for a texture. Each claim begins without a picture: what was
        /// drawn into the window alone went with the claim before.</summary>
        internal bool HasWindow
        {
            get => _hasWindow;
            set
            {
                _hasWindow = value;
                _gone |= _stale;
            }
        }

        /// <summary>The window was asked for its texture in this frame, and gave none without an error. <see cref="SdlGpuHost"/> takes
        /// it back after each frame.</summary>
        internal bool WindowGaveNothing { get; set; }

        /// <summary>Why the window's texture could not be had, perhaps empty; null without a failure. <see cref="SdlGpuHost"/> takes it
        /// back after each frame.</summary>
        internal string WindowError { get; set; }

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

            SdlGpuTarget next = NewBackBuffer(width, height);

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

            _uploads.Submit();

            if (_commands != IntPtr.Zero)
            {
                if (_acquired)
                {
                    _api.Submit(_commands);
                }
                else
                {
                    _api.Cancel(_commands);
                }

                _commands = IntPtr.Zero;
                _asked = _acquired = false;
            }
            SubmittedSlots();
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

            if (memory != IntPtr.Zero)
            {
                _api.ReleaseTransferBuffer(_device, memory);
            }
        }

        protected override void DisposeCore()
        {
            EndCommands();
            _target = null;
            DisposeDrawing();
            _uploads.Dispose();
            _backBuffer.Dispose();
            ReleaseLeft();
            _disposed = true;
        }
    }
}
