// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Graphics
{
    public enum GfxFormat : byte
    {
        Rgba8,
        Bgr565,
        Bgra5551,
        R32F,

        /// <summary>Targets only: the format and the sample count of the back buffer. A created target reports the format it got.</summary>
        BackBuffer
    }

    public enum GfxDepthBuffer : byte
    {
        None,

        /// <summary>24-bit depth, no stencil.</summary>
        Depth,

        /// <summary>24-bit depth and 8-bit stencil.</summary>
        DepthStencil
    }

    /// <summary>How a finished frame reaches the display.</summary>
    public enum PresentModeKind
    {
        /// <summary>Vsync off: no wait for the vblank (tearing possible).</summary>
        Immediate,
        /// <summary>Normal vsync (FIFO): Present queues the frame and blocks once the swapchain is full.</summary>
        Vsync,
        /// <summary>Vsync without the queue: Present does not block, the newest frame replaces a waiting one at each vblank.</summary>
        Mailbox
    }

    /// <summary>What a pass does with what the target held before.</summary>
    public enum GfxLoad : byte
    {
        /// <summary>The old contents stay. The target must preserve its contents, or already be the current one.</summary>
        Keep,

        /// <summary>Cleared to the values of the pass.</summary>
        Clear,

        /// <summary>The caller overwrites every pixel it reads later: the contents are undefined, not black.</summary>
        Discard
    }

    [Flags]
    public enum GfxClearParts : byte
    {
        Colour = 1,
        Depth = 2,
        Stencil = 4
    }

    public enum GfxClip : byte
    {
        None,
        Rect
    }

    public enum GfxBufferKind : byte
    {
        /// <summary>48-byte vertices: position, normal, texture coordinate and hue, a Vector3 each.</summary>
        QuadVertices,

        /// <summary>44-byte sprite instances: two Vector4, a Vector2 and four unnormalised bytes.</summary>
        SpriteInstances,

        Indices16
    }

    public enum GfxWrite : byte
    {
        /// <summary>The rest of the buffer becomes undefined; draws already issued keep the old contents.</summary>
        Discard,

        /// <summary>The range written is not used by any draw since the last <see cref="Discard"/>.</summary>
        Append
    }

    public enum GfxProgram : byte
    {
        Hue,

        /// <summary>Hue, writing the geometric depth (depth_model).</summary>
        HueGeo,

        /// <summary>Hue, for <see cref="GfxDevice.DrawInstanced"/>.</summary>
        HueInstanced,
        LandClip,
        LandSurface
    }

    /// <summary>The blend modes, as (source, destination) factors of colour and of alpha. All add unless noted.</summary>
    public enum GfxBlend : byte
    {
        /// <summary>Premultiplied alpha: colour and alpha (one, inverse source alpha).</summary>
        AlphaBlend,

        /// <summary>Colour and alpha (source alpha, one).</summary>
        Additive,

        /// <summary>Colour and alpha (one, zero).</summary>
        Opaque,

        /// <summary>Colour (zero, source colour), alpha (one, zero): the multiply effects and the darkness composite.</summary>
        Multiply,

        /// <summary>Colour (one, one), alpha (one, zero).</summary>
        Screen,

        /// <summary>Colour (destination colour, inverse source alpha), alpha (one, zero).</summary>
        ScreenLess,

        /// <summary>Colour (destination colour, source colour), alpha (one, zero).</summary>
        HalfTransparent,

        /// <summary>Colour (source colour, inverse source colour) with reverse subtract, alpha (one, zero).</summary>
        ShadowBlue,

        /// <summary>Colour and alpha (source alpha, inverse source alpha): the aura.</summary>
        NonPremultiplied,

        /// <summary>Colour (destination colour, one), alpha (one, zero): the alternative lights composite.</summary>
        AltLights,

        /// <summary>Colour (source alpha, one), alpha (one, one): a light into the bake atlas.</summary>
        LightBake,

        /// <summary>Colour and alpha (one, one): a baked light into the light target.</summary>
        BakedLight,

        /// <summary>No colour or alpha is written.</summary>
        NoColour
    }

    public enum GfxDepth : byte
    {
        /// <summary>No depth and no stencil.</summary>
        Off,

        /// <summary>Test less-or-equal and write.</summary>
        ReadWrite,

        /// <summary>Test less-or-equal, no write.</summary>
        Read,

        /// <summary>No depth; the stencil is set to the reference.</summary>
        StencilWrite,

        /// <summary>No depth; draws where the stencil differs from the reference, and leaves it.</summary>
        StencilNotEqual
    }

    public enum GfxSampler : byte
    {
        PointClamp,
        LinearClamp
    }
}
