// SPDX-License-Identifier: BSD-2-Clause

#if CUO_DEVTOOLS
using System;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Graphics.Fna
{
    // While parts of the client still use the GraphicsDevice next to FnaGfxDevice: before each draw, is what FNA holds what the
    // cache believes? If not, a ForgetState is missing and the draw would show wrong pixels without an error. By reference and
    // without allocations. It cannot see OpenGL's texture unit 0 after a raw upload (FnaGfxDevice sends slot 0 on every draw
    // for that) nor another effect's Apply. Goes away with the last such code (phase 1, task 8).
    public sealed partial class FnaGfxDevice
    {
        partial void CheckHeldState(bool instanced)
        {
            Held(_device.HeldBlend == FnaStates.Blend(_blend), "blend");
            Held(_device.HeldDepthStencil == FnaStates.Depth(_depth, _stencilRef), "depth-stencil");
            Held(_device.HeldRasterizer == _rasterizer, "rasterizer");
            Held(_rasterizer.ScissorTestEnable == _clipped, "scissor test (changed in the bound rasterizer object)");

            for (int slot = 0; slot < TextureSlots; slot++)
            {
                if ((_sentSlots & 1 << slot) != 0)
                {
                    GfxTexture bound = Bound(slot);
                    Held(_device.HeldTexture(slot) == (bound is { IsDisposed: false } ? ((IFnaTexture)bound).Native : null), "texture", slot);
                    Held(_device.HeldSampler(slot) == FnaStates.Sampler(_samplers[slot]), "sampler", slot);
                }
            }

            Held(_device.HeldIndices == (instanced ? _cornerIndices : _indices.Indices), "index buffer");
            Held(_device.HeldStreams == (instanced ? 2 : 1), "number of vertex buffers");
            VertexBufferBinding first = _device.HeldStream(0);
            Held(first.VertexBuffer == (instanced ? _corners : _vertices.Vertices) && first.VertexOffset == 0, "vertex buffer");

            if (instanced)
            {
                VertexBufferBinding second = _device.HeldStream(1);
                Held(second.VertexBuffer == _instances.Vertices && second.VertexOffset == _firstInstance, "instance buffer");
            }
        }

        private static void Held(bool same, string state, int slot = -1)
        {
            if (!same)
            {
                throw new InvalidOperationException($"FNA's {state}{(slot < 0 ? "" : $" {slot}")} was changed next to the device: a ForgetState is missing");
            }
        }
    }
}
#endif
