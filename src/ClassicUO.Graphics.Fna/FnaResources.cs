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
        public override void Dispose() => _texture.Dispose();
    }

    internal sealed class FnaTarget : GfxTarget, IFnaTexture
    {
        public readonly RenderTarget2D Target;

        public FnaTarget(RenderTarget2D target) => Target = target;

        public Texture2D Native => Target;
        public override int Width => Target.Width;
        public override int Height => Target.Height;

        // FNA makes a colour target if it cannot render to the format asked for (Texture2D's constructor)
        public override GfxFormat Format => FnaStates.Format(Target.Format);

        public override GfxDepthBuffer DepthBuffer =>
            Target.DepthStencilFormat == DepthFormat.None ? GfxDepthBuffer.None
            : Target.DepthStencilFormat == DepthFormat.Depth24Stencil8 ? GfxDepthBuffer.DepthStencil
            : GfxDepthBuffer.Depth;

        public override bool Preserves => Target.RenderTargetUsage != RenderTargetUsage.DiscardContents;
        public override int SampleCount => Target.MultiSampleCount;
        public override bool IsDisposed => Target.IsDisposed;
        public override void Dispose() => Target.Dispose();
    }

    internal sealed class FnaBuffer : GfxBuffer
    {
        public readonly VertexBuffer Vertices;
        public readonly IndexBuffer Indices;
        public readonly bool Dynamic;

        /// <summary>Vertices, instances or indices.</summary>
        public readonly int Count;

        public FnaBuffer(GfxBufferKind kind, int bytes, int count, bool dynamic, VertexBuffer vertices, IndexBuffer indices)
        {
            Kind = kind;
            SizeInBytes = bytes;
            Count = count;
            Dynamic = dynamic;
            Vertices = vertices;
            Indices = indices;
        }

        public override GfxBufferKind Kind { get; }
        public override int SizeInBytes { get; }
        public override bool IsDisposed => Vertices?.IsDisposed ?? Indices.IsDisposed;

        public override void Dispose()
        {
            Vertices?.Dispose();
            Indices?.Dispose();
        }
    }
}
