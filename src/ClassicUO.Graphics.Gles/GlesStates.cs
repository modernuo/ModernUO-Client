// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Graphics.Gles
{
    /// <summary>The OpenGL ES values used by the device, with the names of the specification.</summary>
    internal static class Gl
    {
        public const uint
            ZERO = 0, ONE = 1, SRC_COLOR = 0x0300, ONE_MINUS_SRC_COLOR = 0x0301, SRC_ALPHA = 0x0302, ONE_MINUS_SRC_ALPHA = 0x0303, DST_COLOR = 0x0306,
            FUNC_ADD = 0x8006, FUNC_REVERSE_SUBTRACT = 0x800B,
            LEQUAL = 0x0203, NOTEQUAL = 0x0205, ALWAYS = 0x0207, KEEP = 0x1E00, REPLACE = 0x1E01,
            BLEND = 0x0BE2, CULL_FACE = 0x0B44, DEPTH_TEST = 0x0B71, DITHER = 0x0BD0, SCISSOR_TEST = 0x0C11, STENCIL_TEST = 0x0B90,
            BACK = 0x0405, CW = 0x0900, CCW = 0x0901,
            DEPTH_BUFFER_BIT = 0x0100, STENCIL_BUFFER_BIT = 0x0400, COLOR_BUFFER_BIT = 0x4000,
            TRIANGLES = 0x0004, UNSIGNED_BYTE = 0x1401, UNSIGNED_SHORT = 0x1403, FLOAT = 0x1406, UNSIGNED_SHORT_5_6_5 = 0x8363, UNSIGNED_SHORT_5_5_5_1 = 0x8034,
            RGB = 0x1907, RGBA = 0x1908, RGB565 = 0x8D62, RGB5_A1 = 0x8057, RGBA8 = 0x8058, DEPTH_COMPONENT24 = 0x81A6, DEPTH24_STENCIL8 = 0x88F0,
            ARRAY_BUFFER = 0x8892, ELEMENT_ARRAY_BUFFER = 0x8893, STREAM_DRAW = 0x88E0, STATIC_DRAW = 0x88E4,
            TEXTURE_2D = 0x0DE1, TEXTURE0 = 0x84C0, UNPACK_ALIGNMENT = 0x0CF5, PACK_ALIGNMENT = 0x0D05,
            TEXTURE_MAG_FILTER = 0x2800, TEXTURE_MIN_FILTER = 0x2801, TEXTURE_WRAP_S = 0x2802, TEXTURE_WRAP_T = 0x2803,
            NEAREST = 0x2600, LINEAR = 0x2601, CLAMP_TO_EDGE = 0x812F,
            READ_FRAMEBUFFER = 0x8CA8, DRAW_FRAMEBUFFER = 0x8CA9, RENDERBUFFER = 0x8D41, FRAMEBUFFER_COMPLETE = 0x8CD5,
            COLOR_ATTACHMENT0 = 0x8CE0, DEPTH_ATTACHMENT = 0x8D00, STENCIL_ATTACHMENT = 0x8D20, DEPTH_STENCIL_ATTACHMENT = 0x821A,
            COLOR = 0x1800, DEPTH = 0x1801, STENCIL = 0x1802, // the parts of the back buffer
            FRAGMENT_SHADER = 0x8B30, VERTEX_SHADER = 0x8B31, COMPILE_STATUS = 0x8B81, LINK_STATUS = 0x8B82,
            MAX_TEXTURE_SIZE = 0x0D33, MAX_RENDERBUFFER_SIZE = 0x84E8,
            OUT_OF_MEMORY = 0x0505, CONTEXT_LOST = 0x0507, RESET_NOTIFICATION_STRATEGY = 0x8256, LOSE_CONTEXT_ON_RESET = 0x8252;
    }

    /// <summary>What the closed sets of the interface are in OpenGL. GfxStateTableTests compares them with the states of the FNA
    /// backend.</summary>
    internal static class GlesStates
    {
        internal readonly record struct BlendValues(uint Source, uint Destination, uint AlphaSource, uint AlphaDestination, uint Equation = Gl.FUNC_ADD, bool Writes = true)
        {
            /// <summary>Whether the target's old colour is used; off is the same as (one, zero), and cheaper.</summary>
            public bool Enabled => Source != Gl.ONE || Destination != Gl.ZERO || AlphaSource != Gl.ONE || AlphaDestination != Gl.ZERO;
        }

        /// <param name="Function">The test on the stencil; the depth test is always less-or-equal.</param>
        internal readonly record struct DepthValues(bool Test, bool Write, bool Stencil, uint Function = Gl.ALWAYS, uint Pass = Gl.KEEP, uint StencilMask = 0);

        internal readonly record struct FormatValues(uint Internal, uint Format, uint Type, int Alignment);

        // in the order of GfxBlend
        private static readonly BlendValues[] _blends =
        {
            new(Gl.ONE, Gl.ONE_MINUS_SRC_ALPHA, Gl.ONE, Gl.ONE_MINUS_SRC_ALPHA), // AlphaBlend
            new(Gl.SRC_ALPHA, Gl.ONE, Gl.SRC_ALPHA, Gl.ONE), // Additive
            new(Gl.ONE, Gl.ZERO, Gl.ONE, Gl.ZERO), // Opaque
            new(Gl.ZERO, Gl.SRC_COLOR, Gl.ONE, Gl.ZERO), // Multiply
            new(Gl.ONE, Gl.ONE, Gl.ONE, Gl.ZERO), // Screen
            new(Gl.DST_COLOR, Gl.ONE_MINUS_SRC_ALPHA, Gl.ONE, Gl.ZERO), // ScreenLess
            new(Gl.DST_COLOR, Gl.SRC_COLOR, Gl.ONE, Gl.ZERO), // HalfTransparent
            new(Gl.SRC_COLOR, Gl.ONE_MINUS_SRC_COLOR, Gl.ONE, Gl.ZERO, Gl.FUNC_REVERSE_SUBTRACT), // ShadowBlue
            new(Gl.SRC_ALPHA, Gl.ONE_MINUS_SRC_ALPHA, Gl.SRC_ALPHA, Gl.ONE_MINUS_SRC_ALPHA), // NonPremultiplied
            new(Gl.DST_COLOR, Gl.ONE, Gl.ONE, Gl.ZERO), // AltLights
            new(Gl.SRC_ALPHA, Gl.ONE, Gl.ONE, Gl.ONE), // LightBake
            new(Gl.ONE, Gl.ONE, Gl.ONE, Gl.ONE), // BakedLight
            new(Gl.ONE, Gl.ZERO, Gl.ONE, Gl.ZERO, Writes: false) // NoColour
        };

        // in the order of GfxDepth
        private static readonly DepthValues[] _depths =
        {
            new(false, false, false), // Off
            new(true, true, false), // ReadWrite
            new(true, false, false), // Read
            new(false, false, true, Gl.ALWAYS, Gl.REPLACE, 0xFFFFFFFF), // StencilWrite
            new(false, false, true, Gl.NOTEQUAL) // StencilNotEqual
        };

        internal static ref readonly BlendValues Blend(GfxBlend blend) => ref _blends[(int)blend];

        internal static ref readonly DepthValues Depth(GfxDepth depth) => ref _depths[(int)depth];

        internal static uint Filter(GfxSampler sampler) => sampler == GfxSampler.PointClamp ? Gl.NEAREST : Gl.LINEAR;

        /// <summary>
        /// Rgba8 for both, and the 16-bit formats for textures. With 5_6_5 the first component, red, is in the top bits, which is
        /// where the interface has it. ES has alpha of 5_5_5_1 in the lowest bit and Bgra5551 in the top one: the device rotates
        /// each word on its way up. Rendering to R32F needs an extension.
        /// </summary>
        internal static bool Supports(GfxFormat format, bool target) =>
            format == GfxFormat.Rgba8 || (target ? format == GfxFormat.BackBuffer : format is GfxFormat.Bgr565 or GfxFormat.Bgra5551);

        internal static FormatValues Format(GfxFormat format)
        {
            switch (format)
            {
                case GfxFormat.Rgba8: return new FormatValues(Gl.RGBA8, Gl.RGBA, Gl.UNSIGNED_BYTE, 4);
                case GfxFormat.Bgr565: return new FormatValues(Gl.RGB565, Gl.RGB, Gl.UNSIGNED_SHORT_5_6_5, 2);
                case GfxFormat.Bgra5551: return new FormatValues(Gl.RGB5_A1, Gl.RGBA, Gl.UNSIGNED_SHORT_5_5_5_1, 2);
                default: throw new ArgumentOutOfRangeException(nameof(format));
            }
        }
    }
}
