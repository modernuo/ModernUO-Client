// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Factor = Microsoft.Xna.Framework.Graphics.Blend;

namespace MUOC.Graphics.Fna
{
    /// <summary>
    /// The FNA objects behind the closed sets. GfxStateTableTests compares each with the object the client uses. A new
    /// BlendState's alpha factors are (one, zero) unless set; that is what the client's own states have, so keep it.
    /// </summary>
    internal static class FnaStates
    {
        private static readonly BlendState[] _blends = MakeBlends();
        private static readonly DepthStencilState _off = new DepthStencilState
        {
            StencilEnable = false,
            DepthBufferEnable = false,
            StencilFunction = CompareFunction.NotEqual,
            ReferenceStencil = -1,
            StencilMask = -1,
            StencilFail = StencilOperation.Keep,
            StencilDepthBufferFail = StencilOperation.Keep,
            StencilPass = StencilOperation.Keep
        };

        // FNA has the reference in the state object: one per reference, made together on the first use of the stencil
        private static DepthStencilState[] _write, _notEqual;

        internal static readonly VertexDeclaration QuadVertex = new VertexDeclaration
        (
            new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
            new VertexElement(12, VertexElementFormat.Vector3, VertexElementUsage.Normal, 0),
            new VertexElement(24, VertexElementFormat.Vector3, VertexElementUsage.TextureCoordinate, 0),
            new VertexElement(36, VertexElementFormat.Vector3, VertexElementUsage.TextureCoordinate, 1)
        );

        // usage indices 2 and up: the shader's quad input already uses TEXCOORD0 and TEXCOORD1
        internal static readonly VertexDeclaration SpriteInstance = new VertexDeclaration
        (
            44,
            new VertexElement(0, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 2),
            new VertexElement(16, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 3),
            new VertexElement(32, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 4),
            new VertexElement(40, VertexElementFormat.Byte4, VertexElementUsage.TextureCoordinate, 5)
        );

        internal static readonly VertexDeclaration Corner = new VertexDeclaration
        (
            new VertexElement(0, VertexElementFormat.Vector2, VertexElementUsage.Position, 0)
        );

        private static readonly Vector2[] _corners = { new(0, 0), new(1, 0), new(0, 1), new(1, 1) };

        /// <summary>The quad every sprite instance is drawn as.</summary>
        internal static ReadOnlySpan<Vector2> Corners => _corners;

        internal static ReadOnlySpan<short> CornerIndices => [0, 1, 2, 1, 3, 2];

        internal static BlendState Blend(GfxBlend blend) => _blends[(int)blend];

        internal static bool UsesStencil(GfxDepth depth) => depth >= GfxDepth.StencilWrite;

        internal static DepthStencilState Depth(GfxDepth depth, int stencilRef)
        {
            switch (depth)
            {
                case GfxDepth.Off: return _off;
                case GfxDepth.ReadWrite: return DepthStencilState.Default;
                case GfxDepth.Read: return DepthStencilState.DepthRead;
                case GfxDepth.StencilWrite: return (_write ??= MakeStencil(CompareFunction.Always, StencilOperation.Replace, -1))[stencilRef];
                case GfxDepth.StencilNotEqual: return (_notEqual ??= MakeStencil(CompareFunction.NotEqual, StencilOperation.Keep, 0))[stencilRef];
                default: throw new ArgumentOutOfRangeException(nameof(depth));
            }
        }

        internal static SamplerState Sampler(GfxSampler sampler) =>
            sampler == GfxSampler.PointClamp ? SamplerState.PointClamp : SamplerState.LinearClamp;

        /// <summary>One per device: the backend turns its scissor test on and off.</summary>
        internal static RasterizerState NewRasterizer() => new RasterizerState
        {
            CullMode = CullMode.CullCounterClockwiseFace,
            FillMode = FillMode.Solid,
            DepthBias = 0,
            MultiSampleAntiAlias = true,
            ScissorTestEnable = true,
            SlopeScaleDepthBias = 0
        };

        internal static SurfaceFormat Format(GfxFormat format)
        {
            switch (format)
            {
                case GfxFormat.Rgba8: return SurfaceFormat.Color;
                case GfxFormat.Bgr565: return SurfaceFormat.Bgr565;
                case GfxFormat.Bgra5551: return SurfaceFormat.Bgra5551;
                case GfxFormat.R32F: return SurfaceFormat.Single;
                default: throw new ArgumentException("Only a target can have the format of the back buffer", nameof(format));
            }
        }

        internal static GfxFormat Format(SurfaceFormat format)
        {
            switch (format)
            {
                case SurfaceFormat.Color: return GfxFormat.Rgba8;
                case SurfaceFormat.Bgr565: return GfxFormat.Bgr565;
                case SurfaceFormat.Bgra5551: return GfxFormat.Bgra5551;
                case SurfaceFormat.Single: return GfxFormat.R32F;
                default: return GfxFormat.BackBuffer;
            }
        }

        private static BlendState[] MakeBlends()
        {
            var blends = new BlendState[(int)GfxBlend.NoColour + 1];
            blends[(int)GfxBlend.AlphaBlend] = BlendState.AlphaBlend;
            blends[(int)GfxBlend.Additive] = BlendState.Additive;
            blends[(int)GfxBlend.Opaque] = BlendState.Opaque;
            blends[(int)GfxBlend.NonPremultiplied] = BlendState.NonPremultiplied;
            blends[(int)GfxBlend.Multiply] = Colour(Factor.Zero, Factor.SourceColor);
            blends[(int)GfxBlend.Screen] = Colour(Factor.One, Factor.One);
            blends[(int)GfxBlend.ScreenLess] = Colour(Factor.DestinationColor, Factor.InverseSourceAlpha);
            blends[(int)GfxBlend.HalfTransparent] = Colour(Factor.DestinationColor, Factor.SourceColor);
            blends[(int)GfxBlend.ShadowBlue] = Colour(Factor.SourceColor, Factor.InverseSourceColor);
            blends[(int)GfxBlend.ShadowBlue].ColorBlendFunction = BlendFunction.ReverseSubtract;
            blends[(int)GfxBlend.AltLights] = Colour(Factor.DestinationColor, Factor.One);
            blends[(int)GfxBlend.LightBake] = Colour(Factor.SourceAlpha, Factor.One);
            blends[(int)GfxBlend.LightBake].AlphaDestinationBlend = Factor.One;
            blends[(int)GfxBlend.BakedLight] = Colour(Factor.One, Factor.One);
            blends[(int)GfxBlend.BakedLight].AlphaDestinationBlend = Factor.One;
            blends[(int)GfxBlend.NoColour] = new BlendState { ColorWriteChannels = ColorWriteChannels.None };

            return blends;
        }

        private static BlendState Colour(Factor source, Factor destination) => new BlendState
        {
            ColorSourceBlend = source,
            ColorDestinationBlend = destination
        };

        private static DepthStencilState[] MakeStencil(CompareFunction function, StencilOperation pass, int writeMask)
        {
            var states = new DepthStencilState[256];

            for (int r = 0; r < states.Length; r++)
            {
                states[r] = new DepthStencilState
                {
                    DepthBufferEnable = false,
                    StencilEnable = true,
                    StencilFunction = function,
                    StencilPass = pass,
                    StencilFail = StencilOperation.Keep,
                    ReferenceStencil = r,
                    StencilMask = -1,
                    StencilWriteMask = writeMask
                };
            }

            return states;
        }
    }
}
