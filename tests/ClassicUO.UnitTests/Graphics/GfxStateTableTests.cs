// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    // Every value of the closed sets is the state object the client uses today, field by field. The expected side is always the
    // client's own object (or the FNA preset it names), never a copy of its values.
    public sealed class GfxStateTableTests
    {
        private static readonly GameScene Scene = MakeScene();

        private static GameScene MakeScene()
        {
            var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
            GC.SuppressFinalize(scene);
            scene.EnsureOcclusionStates();
            scene.EnsureLightBakeBlends();

            return scene;
        }

        private static readonly (GfxBlend Value, string Source, BlendState State)[] Blends =
        {
            (GfxBlend.AlphaBlend, "batcher default, UI, aura", BlendState.AlphaBlend),
            (GfxBlend.Additive, "lights, lightning, world map", BlendState.Additive),
            (GfxBlend.Opaque, "composite, UI cache, land surface", BlendState.Opaque),
            (GfxBlend.Multiply, "effect Multiply", GameEffect.BlendStateOf(GraphicEffectBlendMode.Multiply)),
            (GfxBlend.Multiply, "darkness", GameScene.LightCompositeBlends.Darkness),
            (GfxBlend.Screen, "effect Screen", GameEffect.BlendStateOf(GraphicEffectBlendMode.Screen)),
            (GfxBlend.Screen, "effect ScreenMore", GameEffect.BlendStateOf(GraphicEffectBlendMode.ScreenMore)),
            (GfxBlend.ScreenLess, "effect ScreenLess", GameEffect.BlendStateOf(GraphicEffectBlendMode.ScreenLess)),
            (GfxBlend.HalfTransparent, "effect NormalHalfTransparent", GameEffect.BlendStateOf(GraphicEffectBlendMode.NormalHalfTransparent)),
            (GfxBlend.ShadowBlue, "effect ShadowBlue", GameEffect.BlendStateOf(GraphicEffectBlendMode.ShadowBlue)),
            (GfxBlend.NonPremultiplied, "aura", Aura._blend.Value),
            (GfxBlend.AltLights, "alternative lights", GameScene.LightCompositeBlends.AltLights),
            (GfxBlend.LightBake, "light bake", Scene._lkBakeBlend),
            (GfxBlend.BakedLight, "baked light draw", Scene._lkDrawBlend),
            (GfxBlend.NoColour, "light occluders", Scene._noColorBlend)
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
            Same(UltimaBatcher2D.NewStencilOff(), FnaStates.Depth(GfxDepth.Off, 0), "batcher default");
            Same(DepthStencilState.Default, FnaStates.Depth(GfxDepth.ReadWrite, 0), "world");
            Same(DepthStencilState.DepthRead, FnaStates.Depth(GfxDepth.Read, 0), "effects");

            for (int r = 1; r < 256; r++)
            {
                Same(Scene._occWrite[r], FnaStates.Depth(GfxDepth.StencilWrite, r), "occluders " + r);
                Same(Scene._occTest[r], FnaStates.Depth(GfxDepth.StencilNotEqual, r), "masked light " + r);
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

        [Fact]
        public void The_Rasterizer_Is_The_Batchers() => Same(UltimaBatcher2D.NewRasterizerState(), FnaStates.NewRasterizer(), "batcher");

        [Fact]
        public void Vertex_Layouts_Are_The_Batchers()
        {
            Same(UltimaBatcher2D.PositionNormalTextureColor4.VertexDeclaration, FnaStates.QuadVertex);
            Same(LegacySpriteInstance.VertexDeclaration, FnaStates.SpriteInstance);

            static void Same(VertexDeclaration expected, VertexDeclaration actual)
            {
                Assert.Equal(expected.VertexStride, actual.VertexStride);
                Assert.Equal(expected.GetVertexElements(), actual.GetVertexElements());
            }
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
