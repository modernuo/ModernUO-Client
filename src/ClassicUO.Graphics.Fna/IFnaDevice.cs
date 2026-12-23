// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Graphics.Fna
{
    [Flags]
    internal enum FnaUniforms : byte
    {
        MatrixTransform = 1,
        WorldMatrix = 2,
        ViewportSize = 4,
        Brightlight = 8,
        CircleOfTransparencyRadius = 16,
        GeoCam = 32,
        LandCameraQ = 64,
        All = 127
    }

    /// <summary>
    /// The one way from <see cref="FnaGfxDevice"/> to FNA, so tests can count and order the calls. Each member is one FNA call
    /// (or property) and decides nothing.
    /// </summary>
    internal interface IFnaDevice : IDisposable
    {
        /// <summary>The device was reset (GraphicsDevice.DeviceReset).</summary>
        event Action Reset;

        bool BackBufferPreserves { get; }
        SurfaceFormat BackBufferFormat { get; }
        int BackBufferSampleCount { get; }
        Rectangle BackBufferBounds { get; }

        /// <summary>The bound target, null for the back buffer: FNA's own knowledge, also right after code that bound one itself.</summary>
        RenderTarget2D Target { get; }
        Viewport Viewport { get; }

        Texture2D CreateTexture(int width, int height, SurfaceFormat format);

        /// <summary>Why the last <see cref="CreateTarget"/> gave null.</summary>
        string AllocationError { get; }

        /// <summary>Null when a part of it could not be made (FNA itself returns a target without native handles).</summary>
        RenderTarget2D CreateTarget(int width, int height, SurfaceFormat format, DepthFormat depth, int samples, RenderTargetUsage usage);
        VertexBuffer CreateVertexBuffer(VertexDeclaration declaration, int vertices, bool dynamic);
        IndexBuffer CreateIndexBuffer(int indices, bool dynamic);
        void WriteTexture(Texture2D texture, in Rectangle rect, IntPtr data, int bytes);
        void WriteVertices(VertexBuffer buffer, int offset, IntPtr data, int bytes, SetDataOptions options);
        void WriteIndices(IndexBuffer buffer, int offset, IntPtr data, int bytes, SetDataOptions options);

        void SetTarget(RenderTarget2D target);
        void Clear(ClearOptions parts, in Vector4 colour, float depth, int stencil);
        void SetViewport(in Rectangle rect);
        void SetScissor(in Rectangle rect);
        void SetRasterizer(RasterizerState state);
        void SetBlend(BlendState state);
        void SetDepthStencil(DepthStencilState state);
        void SetTexture(int slot, Texture2D texture);
        void SetSampler(int slot, SamplerState state);

        void SetTechnique(GfxProgram program);
        void SetUniforms(in GfxUniforms uniforms, FnaUniforms changed);
        void ApplyPass();

        void SetIndices(IndexBuffer buffer);
        void SetVertices(VertexBuffer buffer);
        void SetVertices(VertexBufferBinding[] buffers);
        void Draw(int vertices, int firstIndex, int triangles);
        void DrawInstanced(int instances);

        void ReadTarget(RenderTarget2D target, in Rectangle rect, IntPtr into, int bytes);
        /// <summary>FNA3D's OpenGL driver counts y of <see cref="ReadBackBuffer"/> from the bottom; the rows it gives start with the
        /// top one, as on the other drivers.</summary>
        bool ReadsBackBufferFromBottom { get; }
        void ReadBackBuffer(in Rectangle rect, IntPtr into, int bytes);

#if CUO_DEVTOOLS
        // what FNA holds, for the check before a draw (FnaStateCheck.cs)
        BlendState HeldBlend { get; }
        DepthStencilState HeldDepthStencil { get; }
        RasterizerState HeldRasterizer { get; }
        Rectangle HeldScissor { get; }
        Texture HeldTexture(int slot);
        SamplerState HeldSampler(int slot);
        IndexBuffer HeldIndices { get; }
        int HeldStreams { get; }
        VertexBufferBinding HeldStream(int stream);
#endif
    }
}
