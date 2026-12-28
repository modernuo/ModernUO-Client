// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Runtime.CompilerServices;
using MUOC.Game.Data;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.Game.Scenes;
using MUOC.Graphics;
using MUOC.Graphics.Fna;
using MUOC.Graphics.Gles;
using MUOC.Graphics.SdlGpu;
using MUOC.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Xunit;
using static SDL3.SDL;

namespace MUOC.UnitTests.Graphics
{
    // Every value of the closed sets, field by field. The expected side is the state object the client drew with while it used
    // FNA's own (its definitions, moved here when the batcher took the values), or the FNA preset it named.
    public sealed class GfxStateTableTests
    {
        private static BlendState Colour(Blend source, Blend destination, BlendFunction function = BlendFunction.Add) =>
            new() { ColorSourceBlend = source, ColorDestinationBlend = destination, ColorBlendFunction = function };

        private static BlendState Both(Blend source, Blend destination, Blend alphaSource, Blend alphaDestination) => new()
        {
            ColorSourceBlend = source, ColorDestinationBlend = destination, AlphaSourceBlend = alphaSource, AlphaDestinationBlend = alphaDestination
        };

        private static DepthStencilState StencilOff() => new()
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

        private static DepthStencilState Occluders(int r) => new()
        {
            DepthBufferEnable = false,
            StencilEnable = true,
            StencilFunction = CompareFunction.Always,
            StencilPass = StencilOperation.Replace,
            ReferenceStencil = r,
            StencilMask = -1,
            StencilWriteMask = -1
        };

        private static DepthStencilState MaskedLight(int r) => new()
        {
            DepthBufferEnable = false,
            StencilEnable = true,
            StencilFunction = CompareFunction.NotEqual,
            StencilPass = StencilOperation.Keep,
            StencilFail = StencilOperation.Keep,
            ReferenceStencil = r,
            StencilMask = -1,
            StencilWriteMask = 0
        };

        private static readonly (GfxBlend Value, string Source, BlendState State)[] Blends =
        {
            (GfxBlend.AlphaBlend, "batcher default, UI, aura", BlendState.AlphaBlend),
            (GfxBlend.Additive, "lights, lightning, world map", BlendState.Additive),
            (GfxBlend.Opaque, "composite, UI cache, land surface", BlendState.Opaque),
            (GfxBlend.Multiply, "effect Multiply", Colour(Blend.Zero, Blend.SourceColor)),
            (GfxBlend.Multiply, "darkness", Colour(Blend.Zero, Blend.SourceColor)),
            (GfxBlend.Screen, "effect Screen", Colour(Blend.One, Blend.One)),
            (GfxBlend.Screen, "effect ScreenMore", Colour(Blend.One, Blend.One)),
            (GfxBlend.ScreenLess, "effect ScreenLess", Colour(Blend.DestinationColor, Blend.InverseSourceAlpha)),
            (GfxBlend.HalfTransparent, "effect NormalHalfTransparent", Colour(Blend.DestinationColor, Blend.SourceColor)),
            (GfxBlend.ShadowBlue, "effect ShadowBlue", Colour(Blend.SourceColor, Blend.InverseSourceColor, BlendFunction.ReverseSubtract)),
            (GfxBlend.NonPremultiplied, "aura", Both(Blend.SourceAlpha, Blend.InverseSourceAlpha, Blend.SourceAlpha, Blend.InverseSourceAlpha)),
            (GfxBlend.AltLights, "alternative lights", Colour(Blend.DestinationColor, Blend.One)),
            (GfxBlend.LightBake, "light bake", Both(Blend.SourceAlpha, Blend.One, Blend.One, Blend.One)),
            (GfxBlend.BakedLight, "baked light draw", Both(Blend.One, Blend.One, Blend.One, Blend.One)),
            (GfxBlend.NoColour, "light occluders", new BlendState { ColorWriteChannels = ColorWriteChannels.None })
        };

        private static (string Name, object Value)[] Fields(object state) =>
            state.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(p => p.DeclaringType == state.GetType())
                .Select(p => (p.Name, p.GetValue(state))).ToArray();

        private static void Same(object expected, object actual, string source)
        {
            Assert.Equal(expected.GetType(), actual.GetType());
            (string, object)[] fields = Fields(expected);
            Assert.True(fields.Length >= 6, "the comparison must see the state's fields");

            foreach (((string name, object value), (_, object other)) in fields.Zip(Fields(actual)))
            {
                Assert.True(Equals(value, other), $"{source}: {name} is {other}, the client uses {value}");
            }
        }

        [Fact]
        public void Every_Blend_Is_The_Clients()
        {
            foreach ((GfxBlend value, string source, BlendState state) in Blends)
            {
                Same(state, FnaStates.Blend(value), source);
            }

            Assert.Equal(Enum.GetValues<GfxBlend>(), Blends.Select(b => b.Value).Distinct().Order());
        }

        [Fact]
        public void No_Two_Blends_Are_Equal() =>
            NoneEqual(Enum.GetValues<GfxBlend>().Select(b => (b.ToString(), (object)FnaStates.Blend(b))));

        [Fact]
        public void Every_Depth_Is_The_Clients()
        {
            Same(StencilOff(), FnaStates.Depth(GfxDepth.Off, 0), "batcher default");
            Same(DepthStencilState.Default, FnaStates.Depth(GfxDepth.ReadWrite, 0), "world");
            Same(DepthStencilState.DepthRead, FnaStates.Depth(GfxDepth.Read, 0), "effects");

            for (int r = 1; r < 256; r++)
            {
                Same(Occluders(r), FnaStates.Depth(GfxDepth.StencilWrite, r), "occluders " + r);
                Same(MaskedLight(r), FnaStates.Depth(GfxDepth.StencilNotEqual, r), "masked light " + r);
            }

            Assert.Equal(5, Enum.GetValues<GfxDepth>().Length);
        }

        [Fact]
        public void No_Two_Depths_Are_Equal() =>
            NoneEqual(Enum.GetValues<GfxDepth>().Select(d => (d.ToString(), (object)FnaStates.Depth(d, 1))));

        [Fact]
        public void Every_Sampler_Is_The_Clients()
        {
            Same(SamplerState.PointClamp, FnaStates.Sampler(GfxSampler.PointClamp), "batcher default");
            Same(SamplerState.LinearClamp, FnaStates.Sampler(GfxSampler.LinearClamp), "fractional composite");
            Assert.Equal(2, Enum.GetValues<GfxSampler>().Length);
        }

        // the OpenGL backend's values are those that FNA3D's OpenGL driver has for the same states
        [Fact]
        public void Every_Blend_Of_OpenGL_Is_The_Clients()
        {
            foreach ((GfxBlend value, string source, BlendState state) in Blends)
            {
                GlesStates.BlendValues blend = GlesStates.Blend(value);
                Assert.True(state.ColorWriteChannels == (blend.Writes ? ColorWriteChannels.All : ColorWriteChannels.None), source);
                Assert.Equal((Factor(state.ColorSourceBlend), Factor(state.ColorDestinationBlend)), (blend.Source, blend.Destination));
                Assert.Equal((Factor(state.AlphaSourceBlend), Factor(state.AlphaDestinationBlend)), (blend.AlphaSource, blend.AlphaDestination));
                Assert.Equal(state.ColorBlendFunction == BlendFunction.ReverseSubtract ? 0x800Bu : 0x8006u, blend.Equation);
                Assert.True(state.ColorBlendFunction is BlendFunction.Add or BlendFunction.ReverseSubtract && state.AlphaBlendFunction == BlendFunction.Add, source);
                Assert.Equal((state.ColorSourceBlend, state.ColorDestinationBlend, state.AlphaSourceBlend, state.AlphaDestinationBlend) != (Blend.One, Blend.Zero, Blend.One, Blend.Zero), blend.Enabled);
            }

            // XNAToGL_BlendMode
            static uint Factor(Blend blend) => blend switch
            {
                Blend.One => 1, Blend.Zero => 0, Blend.SourceColor => 0x0300, Blend.InverseSourceColor => 0x0301, Blend.SourceAlpha => 0x0302,
                Blend.InverseSourceAlpha => 0x0303, Blend.DestinationColor => 0x0306, _ => throw new ArgumentOutOfRangeException(nameof(blend))
            };
        }

        [Fact]
        public void Every_Depth_And_Sampler_Of_OpenGL_Is_The_Clients()
        {
            foreach (GfxDepth value in Enum.GetValues<GfxDepth>())
            {
                DepthStencilState state = FnaStates.Depth(value, 9);
                GlesStates.DepthValues depth = GlesStates.Depth(value);
                Assert.Equal((state.DepthBufferEnable, state.StencilEnable), (depth.Test, depth.Stencil));

                if (depth.Test)
                {
                    Assert.Equal((CompareFunction.LessEqual, state.DepthBufferWriteEnable), (state.DepthBufferFunction, depth.Write)); // the device sets less-or-equal
                }

                if (depth.Stencil)
                {
                    Assert.Equal(state.StencilFunction == CompareFunction.Always ? 0x0207u : 0x0205u, depth.Function);
                    Assert.Equal(state.StencilPass == StencilOperation.Replace ? 0x1E01u : 0x1E00u, depth.Pass);
                    Assert.Equal((uint)state.StencilWriteMask, depth.StencilMask);
                    Assert.Equal((StencilOperation.Keep, StencilOperation.Keep, -1), (state.StencilFail, state.StencilDepthBufferFail, state.StencilMask));
                }
            }

            Assert.Equal((0x2600u, 0x2601u), (GlesStates.Filter(GfxSampler.PointClamp), GlesStates.Filter(GfxSampler.LinearClamp)));
        }

        [Fact]
        public void Every_Blend_And_Depth_Of_SdlGpu_Is_The_Clients()
        {
            foreach (GfxBlend value in Enum.GetValues<GfxBlend>())
            {
                BlendState state = FnaStates.Blend(value);
                SDL_GPUColorTargetBlendState blend = SdlGpuPipelines.Blend(value);
                bool writes = state.ColorWriteChannels != ColorWriteChannels.None;
                Assert.Equal(!writes, (bool)blend.enable_color_write_mask);
                if (!writes) Assert.Equal((SDL_GPUColorComponentFlags)0, blend.color_write_mask);
                bool blends = (state.ColorSourceBlend, state.ColorDestinationBlend, state.AlphaSourceBlend, state.AlphaDestinationBlend) != (Blend.One, Blend.Zero, Blend.One, Blend.Zero);
                Assert.Equal(blends, (bool)blend.enable_blend);

                if (blends)
                {
                    Assert.Equal((state.ColorSourceBlend.ToString(), state.ColorDestinationBlend.ToString()), (Name(blend.src_color_blendfactor), Name(blend.dst_color_blendfactor)));
                    Assert.Equal((state.AlphaSourceBlend.ToString(), state.AlphaDestinationBlend.ToString()), (Name(blend.src_alpha_blendfactor), Name(blend.dst_alpha_blendfactor)));
                    Assert.Equal(state.ColorBlendFunction == BlendFunction.ReverseSubtract ? SDL_GPUBlendOp.SDL_GPU_BLENDOP_REVERSE_SUBTRACT : SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD, blend.color_blend_op);
                    Assert.Equal(SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD, blend.alpha_blend_op);
                }
            }

            foreach (GfxDepth value in Enum.GetValues<GfxDepth>())
            {
                DepthStencilState state = FnaStates.Depth(value, 9);
                SDL_GPUDepthStencilState depth = SdlGpuPipelines.Depth(value, GfxDepthBuffer.DepthStencil);
                Assert.Equal((state.DepthBufferEnable, state.StencilEnable), ((bool)depth.enable_depth_test, (bool)depth.enable_stencil_test));
                Assert.Equal(state.DepthBufferEnable && state.DepthBufferWriteEnable, (bool)depth.enable_depth_write);
                if (state.DepthBufferEnable) Assert.Equal(SDL_GPUCompareOp.SDL_GPU_COMPAREOP_LESS_OR_EQUAL, depth.compare_op);

                if (state.StencilEnable)
                {
                    SDL_GPUStencilOpState front = depth.front_stencil_state;
                    Assert.Equal(state.StencilFunction == CompareFunction.Always ? SDL_GPUCompareOp.SDL_GPU_COMPAREOP_ALWAYS : SDL_GPUCompareOp.SDL_GPU_COMPAREOP_NOT_EQUAL, front.compare_op);
                    Assert.Equal(state.StencilPass == StencilOperation.Replace ? SDL_GPUStencilOp.SDL_GPU_STENCILOP_REPLACE : SDL_GPUStencilOp.SDL_GPU_STENCILOP_KEEP, front.pass_op);
                    Assert.Equal((SDL_GPUStencilOp.SDL_GPU_STENCILOP_KEEP, SDL_GPUStencilOp.SDL_GPU_STENCILOP_KEEP), (front.fail_op, front.depth_fail_op));
                    Assert.Equal((255, (byte)state.StencilWriteMask), (depth.compare_mask, depth.write_mask));
                    Assert.Equal(front, depth.back_stencil_state);
                }
            }

            static string Name(SDL_GPUBlendFactor factor) => factor switch
            {
                SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE => "One", SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ZERO => "Zero",
                SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_SRC_COLOR => "SourceColor", SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_COLOR => "InverseSourceColor",
                SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_SRC_ALPHA => "SourceAlpha", SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_ALPHA => "InverseSourceAlpha",
                SDL_GPUBlendFactor.SDL_GPU_BLENDFACTOR_DST_COLOR => "DestinationColor", _ => factor.ToString()
            };
        }

        [Fact]
        public void The_Rasterizer_Is_The_Batchers() => Same(new RasterizerState
        {
            CullMode = CullMode.CullCounterClockwiseFace,
            FillMode = FillMode.Solid,
            DepthBias = 0,
            MultiSampleAntiAlias = true,
            ScissorTestEnable = true,
            SlopeScaleDepthBias = 0
        }, FnaStates.NewRasterizer(), "batcher");

        [Fact]
        public void Vertex_Layouts_Are_The_Batchers()
        {
            Same<UltimaBatcher2D.PositionNormalTextureColor4>(FnaStates.QuadVertex, 4, "Position0", "Normal0", "TextureCoordinate0", "Hue0");
            Assert.Equal(48, (int)Marshal.OffsetOf<UltimaBatcher2D.PositionNormalTextureColor4>("Position1"));
            Same<LegacySpriteInstance>(FnaStates.SpriteInstance, 1, "SourceX", "DestinationX", "Depth", "HueIndexLow");

            // the element of each field, and the elements fill the struct
            static void Same<T>(VertexDeclaration layout, int vertices, params string[] fields)
            {
                VertexElement[] elements = layout.GetVertexElements();
                Assert.Equal(Marshal.SizeOf<T>(), layout.VertexStride * vertices);
                Assert.Equal(fields.Select(f => (int)Marshal.OffsetOf<T>(f)), elements.Select(e => e.Offset));
                Assert.Equal(elements.Skip(1).Select(e => e.Offset).Append(layout.VertexStride), elements.Select(e => e.Offset + Size(e.VertexElementFormat)));
            }

            static int Size(VertexElementFormat format) => format switch
            {
                VertexElementFormat.Vector2 => 8,
                VertexElementFormat.Vector3 => 12,
                VertexElementFormat.Vector4 => 16,
                VertexElementFormat.Byte4 => 4,
                _ => throw new ArgumentOutOfRangeException(nameof(format))
            };
        }

        [Fact]
        public void The_Instanced_Quad_Is_The_Batchers()
        {
            Assert.Equal(Enumerable.Range(0, 4).Select(i => new Vector2(UltimaBatcher2D._cornerOffsetX[i], UltimaBatcher2D._cornerOffsetY[i])), FnaStates.Corners.ToArray());
            Assert.Equal(UltimaBatcher2D.GenerateIndexArray().Take(6), FnaStates.CornerIndices.ToArray());
        }

        private static void NoneEqual(IEnumerable<(string Name, object State)> states)
        {
            var seen = new Dictionary<string, string>();

            foreach ((string name, object state) in states)
            {
                string key = string.Join(";", Fields(state).Select(f => $"{f.Name}={f.Value}"));
                Assert.True(seen.TryAdd(key, name), $"{name} equals {seen.GetValueOrDefault(key)}");
            }
        }
    }
}
