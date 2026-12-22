// SPDX-License-Identifier: BSD-2-Clause

using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Graphics.Fna
{
    internal interface IFnaTexture
    {
        Texture2D Native { get; }
    }

    internal sealed class FnaTexture : GfxTexture, IFnaTexture
    {
        private readonly Texture2D _texture;

        public FnaTexture(Texture2D texture) => _texture = texture;

        public Texture2D Native => _texture;
        public override int Width => _texture.Width;
        public override int Height => _texture.Height;
        public override GfxFormat Format => FnaStates.Format(_texture.Format);
        public override bool IsDisposed => _texture.IsDisposed;
        protected override void DisposeCore() => _texture.Dispose();
    }

    internal sealed class FnaTarget : GfxTarget, IFnaTexture
    {
        public readonly RenderTarget2D Target;
        private readonly IFnaDevice _device;

        public FnaTarget(IFnaDevice device, RenderTarget2D target)
        {
            _device = device;
            Target = target;
        }

        public Texture2D Native => Target;
        public override int Width => Target.Width;
        public override int Height => Target.Height;
        public override GfxFormat Format => FnaStates.Format(Target.Format);

        public override GfxDepthBuffer DepthBuffer =>
            Target.DepthStencilFormat == DepthFormat.None ? GfxDepthBuffer.None
            : Target.DepthStencilFormat == DepthFormat.Depth24Stencil8 ? GfxDepthBuffer.DepthStencil
            : GfxDepthBuffer.Depth;

        public override bool Preserves => Target.RenderTargetUsage != RenderTargetUsage.DiscardContents;
        public override int SampleCount => Target.MultiSampleCount;
        public override bool IsDisposed => Target.IsDisposed;
        protected override bool IsCurrentTarget => _device.Target == Target;
        protected override void DisposeCore() => Target.Dispose();
    }

    internal sealed class FnaBuffer : GfxBuffer
    {
        public readonly VertexBuffer Vertices;
        public readonly IndexBuffer Indices;

        public FnaBuffer(GfxBufferKind kind, int bytes, bool dynamic, VertexBuffer vertices, IndexBuffer indices) : base(kind, bytes, dynamic)
        {
            Vertices = vertices;
            Indices = indices;
        }

        protected override void DisposeCore()
        {
            Vertices?.Dispose();
            Indices?.Dispose();
        }
    }
}
