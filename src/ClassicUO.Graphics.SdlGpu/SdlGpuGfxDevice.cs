// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;
using static SDL3.SDL;

namespace ClassicUO.Graphics.SdlGpu
{
    /// <summary>
    /// The interface on SDL_GPU: Vulkan, Direct3D 12 and Metal. It does not draw yet: passes, pipelines and draws are missing.
    /// </summary>
    /// <remarks>
    /// <para>A frame is two command buffers, each made when it is first needed: the uploads (<see cref="SdlGpuUploads"/>) and the
    /// drawing. All uploads of a frame therefore run before all its draws. What <see cref="GfxDevice"/> promises holds all the
    /// same: a <see cref="GfxWrite.Discard"/> cycles, so the draws recorded before it keep their buffer and the next one binds
    /// the new one; an <see cref="GfxWrite.Append"/> writes what no recorded draw reads; and pixels that a draw of the frame
    /// sampled are not written again.</para>
    /// <para>A failed submit loses what was recorded. The next frame goes on; <see cref="FailedSubmits"/> counts them.</para>
    /// </remarks>
    public sealed unsafe class SdlGpuGfxDevice : GfxDevice
    {
        private struct Bound
        {
            public SdlGpuBuffer Buffer;
            public int Cycles;
        }

        private readonly ISdlGpuApi _api;
        private readonly IntPtr _device;
        private readonly SdlGpuUploads _uploads;
        private readonly SdlGpuTarget _backBuffer;
        private readonly SDL_GPUTextureFormat _depthFormat, _depthStencilFormat;
        private readonly bool _hasBgr565, _hasBgra5551, _hasR32F, _hasR32FTarget;
        private bool _disposed;

        // ---- the frame ----
        private IntPtr _commands;
        private bool _refused; // SDL gave no command buffer for this frame
        private long _uploadedBefore; // by the frames before this one

        // ---- the pass ----
        private SdlGpuTarget _target;                  // null: the back buffer
        private SDL_GPUColorTargetInfo _colour;        // how the pass begins, or begins again
        private SDL_GPUDepthStencilTargetInfo _depth;  // without a texture: none
        private IntPtr _pass;                          // zero: not open
        private readonly Bound[] _vertices = new Bound[2]; // what the open pass has
        private Bound _indices;

        /// <param name="device">SDL's; its owner destroys it, after this object.</param>
        /// <param name="width">Of the back buffer, a texture that is copied to the window.</param>
        /// <exception cref="InvalidOperationException">There is no memory. Nothing is left behind.</exception>
        internal SdlGpuGfxDevice(ISdlGpuApi api, IntPtr device, int width, int height) : base(true)
        {
            _api = api;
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

            try
            {
                _uploads = new SdlGpuUploads(api, device);
            }
            catch
            {
                _backBuffer.Dispose();

                throw;
            }
        }

        private SDL_GPUTextureFormat FirstDepth(SDL_GPUTextureFormat wanted, SDL_GPUTextureFormat other) =>
            _api.Supports(_device, wanted, SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_DEPTH_STENCIL_TARGET) ? wanted : other;

        internal SdlGpuTarget Target => _target;

        /// <summary>SDL does not tell its limit. This is that of Direct3D 12 and of the desktop drivers for Vulkan; where it is
        /// smaller, making the texture fails.</summary>
        public override int MaxTextureSize => 16384;

        public override bool Supports(GfxFormat format, bool target) => format switch
        {
            GfxFormat.Rgba8 => true,
            GfxFormat.BackBuffer => target,
            GfxFormat.R32F => target ? _hasR32FTarget : _hasR32F,
            GfxFormat.Bgr565 => !target && _hasBgr565,
            GfxFormat.Bgra5551 => !target && _hasBgra5551,
            _ => false
        };

        public override Rectangle TargetBounds => (_target ?? _backBuffer).Bounds;
        public override Rectangle Viewport => TargetBounds; // until there is one to set
        protected override Rectangle BackBufferBounds => _backBuffer.Bounds;
        protected override GfxFormat BackBufferFormat => GfxFormat.Rgba8;
        protected override bool IsCurrent(GfxTarget target) => _target == target;

        // ---- resources ----

        private static SDL_GPUTextureFormat Format(GfxFormat format) => format switch
        {
            GfxFormat.Rgba8 or GfxFormat.BackBuffer => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM,
            GfxFormat.Bgr565 => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B5G6R5_UNORM,
            GfxFormat.Bgra5551 => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_B5G5R5A1_UNORM,
            GfxFormat.R32F => SDL_GPUTextureFormat.SDL_GPU_TEXTUREFORMAT_R32_FLOAT,
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };

        private static IntPtr Handle(GfxTexture texture) => texture is SdlGpuTexture t ? t.Handle : ((SdlGpuTarget)texture).Handle;

        private IntPtr NewTexture(int width, int height, SDL_GPUTextureFormat format, SDL_GPUTextureUsageFlags usage)
        {
            var info = new SDL_GPUTextureCreateInfo
            {
                type = SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D, format = format, usage = usage, width = (uint)width, height = (uint)height,
                layer_count_or_depth = 1, num_levels = 1, sample_count = SDL_GPUSampleCount.SDL_GPU_SAMPLECOUNT_1
            };

            return _api.CreateTexture(_device, info);
        }

        /// <exception cref="InvalidOperationException">SDL cannot make it: no memory, or the device is lost.</exception>
        protected override GfxTexture CreateTextureCore(int width, int height, GfxFormat format)
        {
            IntPtr handle = NewTexture(width, height, Format(format), SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER);

            if (handle == IntPtr.Zero)
            {
                throw new InvalidOperationException($"No texture of {width}x{height} {format}: {_api.Error}");
            }

            return new SdlGpuTexture(this, handle, width, height, format);
        }

        protected override GfxTarget CreateTargetCore(int width, int height, GfxFormat format, GfxDepthBuffer depth, bool preserve)
        {
            if (format == GfxFormat.BackBuffer)
            {
                format = GfxFormat.Rgba8;
            }

            IntPtr colour = NewTexture(width, height, Format(format), SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_SAMPLER | SDL_GPUTextureUsageFlags.SDL_GPU_TEXTUREUSAGE_COLOR_TARGET);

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

                if (depthTexture == IntPtr.Zero)
                {
                    TargetError = $"no depth texture of {width}x{height} {depthFormat}: {_api.Error}";
                    _api.ReleaseTexture(_device, colour);

                    return null;
                }
            }

            return new SdlGpuTarget(this, colour, depthTexture, width, height, format, depth, preserve);
        }

        /// <exception cref="InvalidOperationException">SDL cannot make it: no memory, or the device is lost.</exception>
        protected override GfxBuffer CreateBufferCore(GfxBufferKind kind, int bytes, bool dynamic)
        {
            var info = new SDL_GPUBufferCreateInfo
            {
                usage = kind == GfxBufferKind.Indices16 ? SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_INDEX : SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_VERTEX,
                size = (uint)Math.Max(bytes, 4) // SDL makes none smaller
            };
            IntPtr handle = _api.CreateBuffer(_device, info);

            if (handle == IntPtr.Zero)
            {
                throw new InvalidOperationException($"No buffer of {bytes} bytes: {_api.Error}");
            }

            return new SdlGpuBuffer(this, handle, kind, bytes, dynamic);
        }

        protected override void UpdateCore(GfxTexture texture, in Rectangle rect, ReadOnlySpan<byte> data) =>
            _uploads.Update(Handle(texture), PixelSize(texture.Format), rect, data);

        // A buffer that is not dynamic has its one write before the first draw, so nothing uses it yet.
        protected override void WriteCore(GfxBuffer buffer, int offset, ReadOnlySpan<byte> data, GfxWrite mode)
        {
            var target = (SdlGpuBuffer)buffer;
            bool cycle = mode == GfxWrite.Discard && buffer.Dynamic;

            if (cycle)
            {
                target.Cycles++;
            }

            _uploads.Write(target.Handle, offset, data, cycle);
        }

        // Once the device is disposed the native one may be gone, and took them all with it.

        internal void Release(IntPtr texture, IntPtr depth)
        {
            if (_disposed)
            {
                return;
            }

            _api.ReleaseTexture(_device, texture);

            if (depth != IntPtr.Zero)
            {
                _api.ReleaseTexture(_device, depth);
            }
        }

        internal void ReleaseBuffer(IntPtr buffer)
        {
            if (!_disposed)
            {
                _uploads.BeforeRelease(buffer);
                _api.ReleaseBuffer(_device, buffer);
            }
        }

        // ---- the frame ----

        /// <summary>Of uploads and drawing, since the start: submits that failed, and frames without a command buffer.</summary>
        internal int FailedSubmits => _uploads.Failures;

        /// <summary>SDL's reason for the last of them.</summary>
        internal string SubmitError => _uploads.FailureReason;

        /// <summary>Times that an upload had to wait for the GPU because the ring was full, since the start.</summary>
        public int RingWaits => _uploads.Waits;

        /// <summary>Bytes of pixels and buffer data that the last frame uploaded: from one <see cref="Submit()"/> to the next.
        /// </summary>
        public long LastFrameUploadBytes { get; private set; }

        /// <summary>After each submit of drawing, also one that <see cref="GfxDevice.ReadPixels"/> makes: its fence, or zero when
        /// it failed. For one receiver, which releases the fence, and not before it is done.</summary>
        public event Action<IntPtr> Submitted;

        /// <summary>The command buffer that draws, for whoever records something besides passes, with <see cref="EndPass"/>
        /// before. Zero when SDL gives none: the frame is lost.</summary>
        internal IntPtr Commands()
        {
            if (_commands == IntPtr.Zero && !_refused)
            {
                _commands = _api.AcquireCommands(_device);

                if (_commands == IntPtr.Zero)
                {
                    _refused = true;
                    _uploads.Failed();
                }
            }

            return _commands;
        }

        /// <summary>Sends what was recorded to the GPU: the uploads, then the drawing. What is empty is left out.</summary>
        /// <returns>False: the drawing is lost.</returns>
        internal bool Submit() => Submit(false);

        private bool Submit(bool wait)
        {
            EndPass();
            _uploads.Submit(); // a failure costs contents, but the drawing must go: it may present

            if (!wait)
            {
                LastFrameUploadBytes = _uploads.Bytes - _uploadedBefore;
                _uploadedBefore = _uploads.Bytes;
            }

            bool good = !_refused;
            _refused = false;
            IntPtr commands = _commands, fence = IntPtr.Zero;
            _commands = IntPtr.Zero;

            if (commands == IntPtr.Zero)
            {
                if (!good)
                {
                    Submitted?.Invoke(IntPtr.Zero);
                }

                return good;
            }

            int uploaded = _uploads.Done(); // their fences are released after the submit

            if (wait || Submitted != null)
            {
                fence = _api.SubmitWithFence(commands);
                good = fence != IntPtr.Zero;
            }
            else
            {
                good = _api.Submit(commands);
            }

            if (!good)
            {
                _uploads.Failed();
            }
            else
            {
                _uploads.Free(uploaded);

                if (wait)
                {
                    good = _api.Wait(_device, fence);
                }
            }

            if (Submitted != null)
            {
                Submitted(fence);
            }
            else if (fence != IntPtr.Zero)
            {
                _api.ReleaseFence(_device, fence);
            }

            return good;
        }

        // ---- the pass ----

        /// <summary>Makes the target (null: the back buffer) current. The pass opens at the first <see cref="Pass"/>, with these
        /// load operations; if something ends it before the next call here, it opens again and loads what was there, so the
        /// store operations must keep it.</summary>
        internal void SetPass(SdlGpuTarget target, in SDL_GPUColorTargetInfo colour, in SDL_GPUDepthStencilTargetInfo depth)
        {
            EndPass();
            _target = target;
            _colour = colour;
            _depth = depth;
        }

        /// <summary>The open render pass; zero when SDL gives no command buffer.</summary>
        internal IntPtr Pass()
        {
            if (_pass == IntPtr.Zero)
            {
                OpenPass();
            }

            return _pass;
        }

        private void OpenPass()
        {
            IntPtr commands = Commands();

            if (commands == IntPtr.Zero)
            {
                return;
            }

            fixed (SDL_GPUColorTargetInfo* colour = &_colour)
            fixed (SDL_GPUDepthStencilTargetInfo* depth = &_depth)
            {
                _pass = _api.BeginRender(commands, colour, depth->texture == IntPtr.Zero ? null : depth);
            }

            // a new pass has nothing bound
            Array.Clear(_vertices);
            _indices = default;

            _colour.load_op = _depth.load_op = _depth.stencil_load_op = SDL_GPULoadOp.SDL_GPU_LOADOP_LOAD;
            _colour.cycle = _depth.cycle = false;
        }

        /// <summary>SDL allows no copy, no foreign pass and no submit while one is open. It forgets all state with it.</summary>
        internal void EndPass()
        {
            if (_pass != IntPtr.Zero)
            {
                _api.EndRender(_pass);
                _pass = IntPtr.Zero;
            }
        }

        /// <summary>For the open pass, before a draw. Again after a <see cref="GfxWrite.Discard"/>: the pass keeps the memory
        /// that the buffer had when it was bound.</summary>
        internal void BindVertices(int slot, SdlGpuBuffer buffer)
        {
            ref Bound bound = ref _vertices[slot];

            if (_pass != IntPtr.Zero && (bound.Buffer != buffer || bound.Cycles != buffer.Cycles))
            {
                (bound.Buffer, bound.Cycles) = (buffer, buffer.Cycles);
                _api.BindVertexBuffer(_pass, (uint)slot, new SDL_GPUBufferBinding { buffer = buffer.Handle });
                GfxCounters.VertexBuffers++;
            }
        }

        internal void BindIndices(SdlGpuBuffer buffer)
        {
            if (_pass != IntPtr.Zero && (_indices.Buffer != buffer || _indices.Cycles != buffer.Cycles))
            {
                (_indices.Buffer, _indices.Cycles) = (buffer, buffer.Cycles);
                _api.BindIndexBuffer(_pass, new SDL_GPUBufferBinding { buffer = buffer.Handle });
            }
        }

        // ---- the rest ----

        // Two submits like the end of a frame, and the wait; the pass opens again at the next draw. The contents are zeros when
        // nothing can be read.
        protected override void ReadPixelsCore(GfxTarget target, in Rectangle rect, Span<byte> into)
        {
            EndPass();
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

        // whoever recorded into the command buffer ended the pass before
        protected override void ForgetStateCore() => EndPass();

        public override void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            EndPass();

            if (_commands != IntPtr.Zero)
            {
                _api.Cancel(_commands);
                _commands = IntPtr.Zero;
            }

            _uploads.Dispose();
            _target = null;
            _backBuffer.Dispose();
            _disposed = true;
        }

        // ---- not there yet ----

        private static NotSupportedException Missing() => new("The SDL_GPU backend does not draw yet");

        protected override void BeginPassCore(GfxTarget target, GfxLoad colour, GfxLoad depthStencil, in GfxClear clear, bool current) => throw Missing();
        protected override void ClearCore(GfxClearParts parts, in GfxClear clear) => throw Missing();
        protected override void SetViewportCore(in Rectangle rect) => throw Missing();
        protected override void SetScissorCore(GfxClip clip, in Rectangle rect) => throw Missing();
        protected override void SetPipelineCore(GfxProgram program, GfxBlend blend, GfxDepth depth, int stencilRef, bool known) => throw Missing();
        protected override void SetUniformsCore(in GfxUniforms uniforms, bool known) => throw Missing();
        protected override void BindCore(int slot, GfxTexture texture, GfxSampler sampler, bool sameTexture, bool known) => throw Missing();
        protected override void DrawIndexedCore(GfxBuffer vertices, GfxBuffer indices, int firstIndex, int indexCount) => throw Missing();
        protected override void DrawInstancedCore(GfxBuffer instances, int firstInstance, int count) => throw Missing();
    }
}
