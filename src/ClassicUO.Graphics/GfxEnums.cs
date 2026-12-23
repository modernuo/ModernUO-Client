// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Graphics
{
    /// <summary>The 16-bit formats are one little-endian number per pixel; a backend whose API has another order converts.</summary>
    public enum GfxFormat : byte
    {
        /// <summary>Four bytes: red, green, blue, alpha.</summary>
        Rgba8,

        /// <summary>16 bits: blue in the lowest five, then six of green, red in the top five.</summary>
        Bgr565,

        /// <summary>16 bits: blue in the lowest five, then green, then red, alpha in the top one.</summary>
        Bgra5551,

        /// <summary>One little-endian 32-bit float, red.</summary>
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
        /// <summary>The old contents stay. The target must preserve its contents; the back buffer does not.</summary>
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

        /// <summary>44-byte sprite instances: two Vector4, a Vector2 and four unnormalised bytes. Each is drawn as the corners
        /// (0,0), (1,0), (0,1), (1,1) with the indices 0 1 2, 1 3 2; the program makes the vertices from the two.</summary>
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

    /// <summary>
    /// The programs, one technique each of src/ClassicUO.Renderer/shaders/IsometricWorld.fx. That file is their definition: what
    /// a vertex and an instance mean, the hue modes and which pixels are dropped. Another backend translates it.
    /// </summary>
    public enum GfxProgram : byte
    {
        /// <summary>HueTechnique: the art of slot 0, recoloured with the hue tables of slots 1 and 2.</summary>
        Hue,

        /// <summary>HueGeoTechnique: Hue, writing the geometric depth (depth_model).</summary>
        HueGeo,

        /// <summary>HueInstancedTechnique: Hue, for <see cref="GfxDevice.DrawInstanced"/>.</summary>
        HueInstanced,

        /// <summary>HueLandClipTechnique: Hue, without the marked pixels that are behind the land surface of slot 3.</summary>
        LandClip,

        /// <summary>LandSurfaceTechnique: draws that land surface, the tile sum of the nearest land, into an R32F target.</summary>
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
