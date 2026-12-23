// SPDX-License-Identifier: BSD-2-Clause

#if CUO_DEVTOOLS
using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Graphics.Fna
{
    // While parts of the client still use the GraphicsDevice next to FnaGfxDevice: before each draw, is what FNA holds what the
    // cache believes? If not, a ForgetState is missing and the draw would show wrong pixels without an error. By reference and
    // without allocations. It cannot see OpenGL's texture unit 0 after a raw upload (FnaGfxDevice sends slot 0 on every draw
    // for that) nor another effect's Apply. Goes away with the last such code (phase 1, task 8).
    public sealed partial class FnaGfxDevice
    {
        private int _sentSlots; // bit per slot bound since the last forget
        private RenderTarget2D _notedTarget;
        private Rectangle _notedViewport, _notedScissor;
        private bool _clipped;

        partial void NoteSlot(int slot) => _sentSlots |= 1 << slot;
        partial void NoteViewport() => _notedViewport = _device.Viewport.Bounds;
        partial void ForgetNotes() => _sentSlots = 0;

        // a pass or a clip begins: it is meant for the target and the viewport of now
        partial void NoteRegion()
        {
            _notedTarget = _device.Target;
            _notedScissor = _device.HeldScissor;
            _clipped = _rasterizer.ScissorTestEnable;
            NoteViewport();
        }

        partial void CheckHeldState(bool instanced)
        {
            Held(_device.Target == _notedTarget, "target");
            Held(_device.Viewport.Bounds == _notedViewport, "viewport");
            Held(!_clipped || _device.HeldScissor == _notedScissor, "scissor rectangle");
            Held(_device.HeldBlend == FnaStates.Blend(_blend), "blend");
            Held(_device.HeldDepthStencil == FnaStates.Depth(_depth, _stencilRef), "depth-stencil");
            Held(_device.HeldRasterizer == _rasterizer, "rasterizer");
            Held(_rasterizer.ScissorTestEnable == _clipped, "scissor test (changed in the bound rasterizer object)");

            for (int slot = 0; slot < TextureSlots; slot++)
            {
                if ((_sentSlots & 1 << slot) != 0)
                {
                    Held(_device.HeldTexture(slot) == ((IFnaTexture)Bound(slot))?.Native, "texture", slot);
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
