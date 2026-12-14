// SPDX-License-Identifier: BSD-2-Clause

using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer
{
    /// <summary>
    /// Tests only: receives the device and basic-effect calls of the batcher's flush, instance, resident, world-offset,
    /// direct-draw and replay paths in order, instead of FNA (legacy_flush_lazy's recorded-call tests). Production leaves
    /// <see cref="UltimaBatcher2D.DeviceSeam"/> null: each call site then costs one null test.
    /// </summary>
    internal interface IBatcherDeviceSeam
    {
        bool HueSelected { get; }
        void States(BlendState blend, DepthStencilState stencil, RasterizerState rasterizer, SamplerState sampler);
        void Parameter(string name);
        void Indices(IndexBuffer buffer);
        void Stream(VertexBuffer buffer);
        void Streams(VertexBufferBinding[] bindings);
        void Texture(Texture texture);
        void ApplyPass();
        void ApplyInstanced();
        void RestoreTechnique();
        void CustomPass(EffectPass pass);
        void BufferData(VertexBuffer buffer, int offsetBytes, int bytes, SetDataOptions hint);
        void DrawIndexed(int baseVertex, int numVertices, int startIndex, int primitiveCount);
        void DrawInstanced(int instances);
    }

    public sealed partial class UltimaBatcher2D
    {
        internal IBatcherDeviceSeam DeviceSeam;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void DevStates()
        {
            if (DeviceSeam != null)
            {
                DeviceSeam.States(_blendState, _stencil, _rasterizerState, _sampler);

                return;
            }

            GraphicsDevice.BlendState = _blendState;
            GraphicsDevice.DepthStencilState = _stencil;
            GraphicsDevice.RasterizerState = _rasterizerState;
            GraphicsDevice.SamplerStates[0] = _sampler;
            GraphicsDevice.SamplerStates[1] = SamplerState.PointClamp;
            GraphicsDevice.SamplerStates[2] = SamplerState.PointClamp;
            GraphicsDevice.SamplerStates[3] = SamplerState.PointClamp;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void DevIndices(IndexBuffer buffer)
        {
            if (DeviceSeam != null) DeviceSeam.Indices(buffer);
            else GraphicsDevice.Indices = buffer;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void DevStream(VertexBuffer buffer)
        {
            if (DeviceSeam != null) DeviceSeam.Stream(buffer);
            else GraphicsDevice.SetVertexBuffer(buffer);
#if CUO_DEVTOOLS
            LegacyFlushCheck.StreamsBound(this, buffer, null);
#endif
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void DevStreams(VertexBufferBinding[] bindings)
        {
            if (DeviceSeam != null) DeviceSeam.Streams(bindings);
            else GraphicsDevice.SetVertexBuffers(bindings);
#if CUO_DEVTOOLS
            LegacyFlushCheck.StreamsBound(this, bindings.Length > 0 ? bindings[0].VertexBuffer : null, bindings.Length > 1 ? bindings[1].VertexBuffer : null);
#endif
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void DevTexture(Texture texture)
        {
            if (DeviceSeam != null) DeviceSeam.Texture(texture);
            else GraphicsDevice.Textures[0] = texture;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void DevDrawIndexed(int baseVertex, int numVertices, int startIndex, int primitiveCount)
        {
            if (DeviceSeam != null) DeviceSeam.DrawIndexed(baseVertex, numVertices, startIndex, primitiveCount);
            else GraphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, baseVertex, 0, numVertices, startIndex, primitiveCount);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void DevDrawInstanced(int instances)
        {
            if (DeviceSeam != null) DeviceSeam.DrawInstanced(instances);
            else GraphicsDevice.DrawInstancedPrimitives(PrimitiveType.TriangleList, 0, 0, 4, 0, 2, instances);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void DevCustomPass(EffectPass pass)
        {
            if (DeviceSeam != null) DeviceSeam.CustomPass(pass);
            else pass.Apply();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void DevApplyPass()
        {
            if (DeviceSeam != null) DeviceSeam.ApplyPass();
            else _basicUOEffect.Pass.Apply();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void DevApplyInstanced()
        {
            if (DeviceSeam != null) DeviceSeam.ApplyInstanced();
            else _basicUOEffect.ApplyInstanced();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void DevRestoreTechnique()
        {
            if (DeviceSeam != null) DeviceSeam.RestoreTechnique();
            else _basicUOEffect.RestoreTechnique();
        }

        private bool DevHueSelected => DeviceSeam?.HueSelected ?? _basicUOEffect.HueSelected;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void DevWorld(in Matrix value)
        {
            if (DeviceSeam != null) DeviceSeam.Parameter("WorldMatrix");
            else _basicUOEffect.WorldMatrix.SetValue(value);
        }

        private void DevProjection(Vector2 viewport, in Matrix transform)
        {
            if (DeviceSeam != null)
            {
                DeviceSeam.Parameter("Viewport");
                DeviceSeam.Parameter("MatrixTransform");

                return;
            }

            _basicUOEffect.Viewport.SetValue(viewport);
            _basicUOEffect.MatrixTransform.SetValue(transform);
        }

        private void DevBrightlight(float value)
        {
            if (DeviceSeam != null) DeviceSeam.Parameter("Brightlight");
            else _basicUOEffect.Brighlight.SetValue(value);
        }

        private void DevRadius(float value)
        {
            if (DeviceSeam != null) DeviceSeam.Parameter("CircleOfTransparencyRadius");
            else _basicUOEffect.CircleOfTransparencyRadius.SetValue(value);
        }
    }
}
