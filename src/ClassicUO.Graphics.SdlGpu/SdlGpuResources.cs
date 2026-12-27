// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Graphics.SdlGpu
{
    // SDL keeps what recorded and running commands still need when a handle is released, so a resource may go right after its
    // last draw. A buffer that the open pass has bound ends the pass: see SdlGpuGfxDevice.EndPassWith.

    internal sealed class SdlGpuTexture : GfxTexture
    {
        public readonly IntPtr Handle;
        private readonly SdlGpuGfxDevice _device;
        private bool _disposed;

        public SdlGpuTexture(SdlGpuGfxDevice device, IntPtr handle, int width, int height, GfxFormat format) : base(width, height)
        {
            _device = device;
            Handle = handle;
            Format = format;
        }

        public override GfxFormat Format { get; }
        protected override bool IsReleased => _disposed;

        protected override void DisposeCore()
        {
            _disposed = true;
            _device.Release(Handle, IntPtr.Zero);
        }
    }

    internal sealed class SdlGpuTarget : GfxTarget
    {
        public IntPtr Handle; // another one after SdlGpuGfxDevice.LearnClear
        public readonly IntPtr DepthHandle;
        private readonly SdlGpuGfxDevice _device;
        private bool _disposed;

        /// <summary>For SdlGpuGfxDevice.LearnClear: what the texture was made for, the last clear, and how many times in a row that was
        /// the same other one.</summary>
        public SDL3.SDL.SDL_FColor ClearColour, LastClear;
        public int OtherClears;

        /// <param name="depthHandle">The texture of depth and stencil; zero if the target has neither.</param>
        public SdlGpuTarget(SdlGpuGfxDevice device, IntPtr handle, IntPtr depthHandle, int width, int height, GfxFormat format, GfxDepthBuffer depth, bool preserve)
            : base(width, height)
        {
            _device = device;
            Handle = handle;
            DepthHandle = depthHandle;
            Format = format;
            DepthBuffer = depth;
            Preserves = preserve;
        }

        public override GfxFormat Format { get; }
        public override GfxDepthBuffer DepthBuffer { get; }
        public override bool Preserves { get; }
        public override int SampleCount => 0;
        protected override bool IsReleased => _disposed;
        protected override bool IsCurrentTarget => _device.Target == this;

        protected override void DisposeCore()
        {
            _disposed = true;
            _device.Release(Handle, DepthHandle);
        }
    }

    internal sealed class SdlGpuBuffer : GfxBuffer
    {
        public readonly IntPtr Handle;
        private readonly SdlGpuGfxDevice _device;

        /// <summary>Goes up with each <see cref="GfxWrite.Discard"/>: SDL may then have put another buffer behind the handle,
        /// and a render pass keeps the one that was bound.</summary>
        public int Cycles;

        public SdlGpuBuffer(SdlGpuGfxDevice device, IntPtr handle, GfxBufferKind kind, int bytes, bool dynamic) : base(kind, bytes, dynamic)
        {
            _device = device;
            Handle = handle;
        }

        protected override void DisposeCore() => _device.ReleaseBuffer(this);
    }
}
