// SPDX-License-Identifier: BSD-2-Clause

namespace ClassicUO.Graphics.Gles
{
    // OpenGL keeps what queued draws still need when a name is deleted, so a resource may go right after its last draw.

    internal sealed class GlesTexture : GfxTexture
    {
        public uint Id; // another one in a new context
        private readonly GlesGfxDevice _device;
        private bool _disposed;

        public GlesTexture(GlesGfxDevice device, uint id, int width, int height, GfxFormat format) : base(width, height)
        {
            _device = device;
            Id = id;
            Format = format;
        }

        public override GfxFormat Format { get; }
        protected override bool IsReleased => _disposed;

        protected override void DisposeCore()
        {
            _disposed = true;
            _device.DeleteTexture(this, Id);
        }
    }

    internal sealed class GlesTarget : GfxTarget
    {
        public uint Id, Framebuffer, Renderbuffer; // others in a new context
        private readonly GlesGfxDevice _device;
        private bool _disposed;

        /// <param name="renderbuffer">Depth and stencil; 0 if the target has neither.</param>
        public GlesTarget(GlesGfxDevice device, uint id, uint framebuffer, uint renderbuffer, int width, int height, GfxDepthBuffer depth, bool preserve)
            : base(width, height)
        {
            _device = device;
            Id = id;
            Framebuffer = framebuffer;
            Renderbuffer = renderbuffer;
            DepthBuffer = depth;
            Preserves = preserve;
        }

        public override GfxFormat Format => GfxFormat.Rgba8;
        public override GfxDepthBuffer DepthBuffer { get; }
        public override bool Preserves { get; }
        public override int SampleCount => 0;
        protected override bool IsReleased => _disposed;
        protected override bool IsCurrentTarget => _device.Target == this;

        protected override void DisposeCore()
        {
            _disposed = true;
            _device.DeleteTarget(this);
        }
    }

    internal sealed class GlesBuffer : GfxBuffer
    {
        public uint Id; // another one in a new context
        private readonly GlesGfxDevice _device;

        public GlesBuffer(GlesGfxDevice device, uint id, GfxBufferKind kind, int bytes, bool dynamic) : base(kind, bytes, dynamic)
        {
            _device = device;
            Id = id;
        }

        protected override void DisposeCore() => _device.DeleteBuffer(this);
    }
}
