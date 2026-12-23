// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Graphics.Fna
{
    internal sealed class FnaDevice : IFnaDevice
    {
        private readonly GraphicsDevice _device;
        private readonly Effect _effect;
        private readonly EffectTechnique[] _techniques;
        private readonly EffectParameter _matrixTransform, _worldMatrix, _viewport, _brightlight, _radius, _geoCam, _landCameraQ;
        private readonly RenderTargetBinding[] _targets = new RenderTargetBinding[4];
        private EffectPass _pass;

        public FnaDevice(GraphicsDevice device, byte[] effect)
        {
            _device = device;
            ReadsBackBufferFromBottom = FnaHostDevice.Driver(device, out _) == FnaHost.OpenGlDriver;
            _effect = new Effect(device, effect);
            _techniques = new EffectTechnique[(int)GfxProgram.LandSurface + 1];
            _techniques[(int)GfxProgram.Hue] = _effect.Techniques["HueTechnique"];
            _techniques[(int)GfxProgram.HueGeo] = _effect.Techniques["HueGeoTechnique"];
            _techniques[(int)GfxProgram.HueInstanced] = _effect.Techniques["HueInstancedTechnique"];
            _techniques[(int)GfxProgram.LandClip] = _effect.Techniques["HueLandClipTechnique"];
            _techniques[(int)GfxProgram.LandSurface] = _effect.Techniques["LandSurfaceTechnique"];
            _matrixTransform = _effect.Parameters["MatrixTransform"];
            _worldMatrix = _effect.Parameters["WorldMatrix"];
            _viewport = _effect.Parameters["Viewport"];
            _brightlight = _effect.Parameters["Brightlight"];
            _radius = _effect.Parameters["CircleOfTransparencyRadius"];
            _geoCam = _effect.Parameters["GeoCam"];
            _landCameraQ = _effect.Parameters["LandCameraQ"];
            _device.DeviceReset += OnDeviceReset;
        }

        public event Action Reset;

        private void OnDeviceReset(object sender, EventArgs args) => Reset?.Invoke();

        public bool BackBufferPreserves => _device.PresentationParameters.RenderTargetUsage != RenderTargetUsage.DiscardContents;
        public SurfaceFormat BackBufferFormat => _device.PresentationParameters.BackBufferFormat;
        public int BackBufferSampleCount => _device.PresentationParameters.MultiSampleCount;
        public Rectangle BackBufferBounds => _device.PresentationParameters.Bounds;

        public RenderTarget2D Target
        {
            get
            {
                if (_device.GetRenderTargetsNoAllocEXT(null) == 0)
                {
                    return null;
                }

                _device.GetRenderTargetsNoAllocEXT(_targets);
                var target = (RenderTarget2D)_targets[0].RenderTarget;
                Array.Clear(_targets);

                return target;
            }
        }

        public Viewport Viewport => _device.Viewport;

        public Texture2D CreateTexture(int width, int height, SurfaceFormat format) => new Texture2D(_device, width, height, false, format);

        // FNA3D logs an error for a part it cannot make and returns no handle, and FNA keeps that. FNA's error callback would
        // throw through native code; the scope turns the errors of an allocation into a result. A lost device is not one.
        public RenderTarget2D CreateTarget(int width, int height, SurfaceFormat format, DepthFormat depth, int samples, RenderTargetUsage usage)
        {
            AllocationError = null;
#if CUO_DEVTOOLS
            NativeAttachmentFault.Parameters(ref depth, ref samples);
#endif
            using var allocation = FnaResourceAllocation.Begin();
            var target = new RenderTarget2D(_device, width, height, false, format, depth, samples, usage);

            if (FnaResourceAllocation.Error == null && target.Format == format &&
                Complete(NativeTexture(target), NativeDepth(target), NativeMultisample(target), target.DepthStencilFormat, target.MultiSampleCount))
            {
                return target;
            }

            AllocationError = FnaResourceAllocation.Error ?? $"incomplete target ({target.Format} for {format})";
            target.Dispose();

            return null;
        }

        public string AllocationError { get; private set; }

        internal static bool Complete(IntPtr colour, IntPtr depth, IntPtr multisample, DepthFormat format, int samples) =>
            colour != IntPtr.Zero && (format == DepthFormat.None || depth != IntPtr.Zero) && (samples == 0 || multisample != IntPtr.Zero);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "texture")]
        private static extern ref IntPtr NativeTexture(Texture texture);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "glDepthStencilBuffer")]
        private static extern ref IntPtr NativeDepth(RenderTarget2D target);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "glColorBuffer")]
        private static extern ref IntPtr NativeMultisample(RenderTarget2D target);

        public VertexBuffer CreateVertexBuffer(VertexDeclaration declaration, int vertices, bool dynamic) => dynamic
            ? new DynamicVertexBuffer(_device, declaration, vertices, BufferUsage.WriteOnly)
            : new VertexBuffer(_device, declaration, vertices, BufferUsage.WriteOnly);

        public IndexBuffer CreateIndexBuffer(int indices, bool dynamic) => dynamic
            ? new DynamicIndexBuffer(_device, IndexElementSize.SixteenBits, indices, BufferUsage.WriteOnly)
            : new IndexBuffer(_device, IndexElementSize.SixteenBits, indices, BufferUsage.WriteOnly);

        public void WriteTexture(Texture2D texture, in Rectangle rect, IntPtr data, int bytes) => texture.SetDataPointerEXT(0, rect, data, bytes);
        public void WriteVertices(VertexBuffer buffer, int offset, IntPtr data, int bytes, SetDataOptions options) => buffer.SetDataPointerEXT(offset, data, bytes, options);
        public void WriteIndices(IndexBuffer buffer, int offset, IntPtr data, int bytes, SetDataOptions options) => buffer.SetDataPointerEXT(offset, data, bytes, options);

        public void SetTarget(RenderTarget2D target) => _device.SetRenderTarget(target);
        public void Clear(ClearOptions parts, in Vector4 colour, float depth, int stencil) => _device.Clear(parts, colour, depth, stencil);
        public void SetViewport(in Rectangle rect) => _device.Viewport = new Viewport(rect);
        public void SetScissor(in Rectangle rect) => _device.ScissorRectangle = rect;
        public void SetRasterizer(RasterizerState state) => _device.RasterizerState = state;
        public void SetBlend(BlendState state) => _device.BlendState = state;
        public void SetDepthStencil(DepthStencilState state) => _device.DepthStencilState = state;
        public void SetTexture(int slot, Texture2D texture) => _device.Textures[slot] = texture;
        public void SetSampler(int slot, SamplerState state) => _device.SamplerStates[slot] = state;

        public void SetTechnique(GfxProgram program)
        {
            EffectTechnique technique = _techniques[(int)program];
            _effect.CurrentTechnique = technique;
            _pass = technique.Passes[0];
        }

        public void SetUniforms(in GfxUniforms uniforms, FnaUniforms changed)
        {
            if ((changed & FnaUniforms.MatrixTransform) != 0) _matrixTransform.SetValue(uniforms.MatrixTransform);
            if ((changed & FnaUniforms.WorldMatrix) != 0) _worldMatrix.SetValue(uniforms.WorldMatrix);
            if ((changed & FnaUniforms.ViewportSize) != 0) _viewport.SetValue(uniforms.ViewportSize);
            if ((changed & FnaUniforms.Brightlight) != 0) _brightlight.SetValue(uniforms.Brightlight);
            if ((changed & FnaUniforms.CircleOfTransparencyRadius) != 0) _radius.SetValue(uniforms.CircleOfTransparencyRadius);
            if ((changed & FnaUniforms.GeoCam) != 0) _geoCam.SetValue(uniforms.GeoCam);
            if ((changed & FnaUniforms.LandCameraQ) != 0) _landCameraQ.SetValue(uniforms.LandCameraQ);
        }

        public void ApplyPass() => _pass.Apply();

        public void SetIndices(IndexBuffer buffer) => _device.Indices = buffer;
        public void SetVertices(VertexBuffer buffer) => _device.SetVertexBuffer(buffer);
        public void SetVertices(VertexBufferBinding[] buffers) => _device.SetVertexBuffers(buffers);

        public void Draw(int vertices, int firstIndex, int triangles) =>
            _device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, vertices, firstIndex, triangles);

        public void DrawInstanced(int instances) =>
            _device.DrawInstancedPrimitives(PrimitiveType.TriangleList, 0, 0, 4, 0, 2, instances);

        public void ReadTarget(RenderTarget2D target, in Rectangle rect, IntPtr into, int bytes) => target.GetDataPointerEXT(0, rect, into, bytes);

        public bool ReadsBackBufferFromBottom { get; }

        // GetBackBufferData makes the same call but takes only an array
        public unsafe void ReadBackBuffer(in Rectangle rect, IntPtr into, int bytes)
        {
            ObjectDisposedException.ThrowIf(_device.IsDisposed, _device);
            BackBuffer.Read(FnaHost.GLDevice(_device), rect.X, rect.Y, rect.Width, rect.Height, into, bytes);
        }

        // through FNA's assembly, whose DllMap finds the library on Linux and macOS (as in FnaImage)
        private static unsafe class BackBuffer
        {
            public static readonly delegate* unmanaged[Cdecl]<IntPtr, int, int, int, int, IntPtr, int, void> Read =
                (delegate* unmanaged[Cdecl]<IntPtr, int, int, int, int, IntPtr, int, void>)NativeLibrary.GetExport(
                    NativeLibrary.Load("FNA3D", typeof(GraphicsDevice).Assembly, null), "FNA3D_ReadBackbuffer");
        }

#if CUO_DEVTOOLS
        public BlendState HeldBlend => _device.BlendState;
        public DepthStencilState HeldDepthStencil => _device.DepthStencilState;
        public RasterizerState HeldRasterizer => _device.RasterizerState;
        public Rectangle HeldScissor => _device.ScissorRectangle;
        public Texture HeldTexture(int slot) => _device.Textures[slot];
        public SamplerState HeldSampler(int slot) => _device.SamplerStates[slot];
        public IndexBuffer HeldIndices => _device.Indices;
        public int HeldStreams => StreamCount(_device);
        public VertexBufferBinding HeldStream(int stream) => Streams(_device)[stream];

        // GetVertexBuffers makes an array per call
        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "vertexBufferCount")]
        private static extern ref int StreamCount(GraphicsDevice device);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "vertexBufferBindings")]
        private static extern ref VertexBufferBinding[] Streams(GraphicsDevice device);
#endif

        public void Dispose()
        {
            _device.DeviceReset -= OnDeviceReset;
            _effect.Dispose();
        }
    }
}
