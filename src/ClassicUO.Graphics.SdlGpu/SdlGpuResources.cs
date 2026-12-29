// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Graphics.SdlGpu
{
    // SDL keeps what recorded and running commands still need when a handle is released, so a resource may go right after its
    // last draw. A buffer that the open pass has bound ends the pass: see SdlGpuGfxDevice.EndPassWith.

    internal sealed class SdlGpuTexture : GfxTexture
    {
        public IntPtr Handle; // another one on a new device
        public SdlGpuGfxDevice Device; // another object only while a new native device is made
        private bool _disposed;

        public SdlGpuTexture(SdlGpuGfxDevice device, IntPtr handle, int width, int height, GfxFormat format) : base(width, height)
        {
            Device = device;
            Handle = handle;
            Format = format;
        }

        public override GfxFormat Format { get; }
        protected override bool IsReleased => _disposed;

        protected override void DisposeCore()
        {
            _disposed = true;
            Device.Release(this, Handle, IntPtr.Zero);
        }
    }

    internal sealed class SdlGpuTarget : GfxTarget
    {
        public IntPtr Handle, DepthHandle;
        public SdlGpuGfxDevice Device; // another object only while a new native device is made
        private bool _disposed;

        /// <param name="depthHandle">The texture of depth and stencil; zero if the target has neither.</param>
        public SdlGpuTarget(SdlGpuGfxDevice device, IntPtr handle, IntPtr depthHandle, int width, int height, GfxFormat format, GfxDepthBuffer depth, bool preserve)
            : base(width, height)
        {
            Device = device;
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
        protected override bool IsCurrentTarget => Device.Target == this;

        protected override void DisposeCore()
        {
            _disposed = true;
            Device.Release(this, Handle, DepthHandle);
        }
    }

    internal sealed class SdlGpuBuffer : GfxBuffer
    {
        public IntPtr Handle;
        public SdlGpuGfxDevice.SmallBlock Block;
        public uint Offset;
        public long Touched = -1;
        public SdlGpuGfxDevice Device; // another object only while a new native device is made

        /// <summary>Goes up with each dedicated-buffer <see cref="GfxWrite.Discard"/>: SDL may have put another buffer behind the handle,
        /// and a render pass keeps the one that was bound.</summary>
        public int Cycles;

        public SdlGpuBuffer(SdlGpuGfxDevice device, IntPtr handle, GfxBufferKind kind, int bytes, bool dynamic) : base(kind, bytes, dynamic)
        {
            Device = device;
            Handle = handle;
        }

        protected override void DisposeCore() => Device.ReleaseBuffer(this);
    }
}
