// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Linq;
using System.Text.Json;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Ecs;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Game.Scenes;
using ClassicUO.UnitTests.Ecs;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Uo.Pack;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection(nameof(DepthModelSwitchCollection))]
public sealed class GpuShadowSourceTests
{
    // Uses the real resolver and Legacy quad. A lost switch, mirrored crop, truncated half-pixel,
    // or edge UVs changes the sampled source texel and fails this coverage comparison.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ShadowSourceMatchesLegacyInsetPointSamples(bool indexed, bool mirror)
    {
        var previous = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = JsonSerializer.Deserialize<Settings>("{\"gpu_shadow_source_parity\":true}");
            var instance = Resolve(indexed, mirror);
            Assert.Equal(100, instance.X);
            Assert.Equal(200, instance.Y);
            Assert.Equal(9, instance.Width);
            Assert.Equal(11, instance.Height);
            Assert.Equal(indexed ? 0x1234u : 0u, instance.Corners & 0xFFFFu);

            var quad = new UltimaBatcher2D.PositionNormalTextureColor4();
            UltimaBatcher2D.BuildShadowQuad(ref quad, new Vector2(100, 200), new Rectangle(20, 30, 9, 11), 128, 128, mirror, 201.78f);
            int checkedPixels = 0;
            for (int y = 195; y < 211; y++)
            for (int x = 99; x < 117; x++)
            {
                float v = (y + .5f - quad.Position0.Y) / (quad.Position2.Y - quad.Position0.Y);
                float left = quad.Position0.X + (quad.Position2.X - quad.Position0.X) * v;
                float u = (x + .5f - left) / (quad.Position1.X - quad.Position0.X);
                if (u < 0 || u >= 1 || v < 0 || v >= 1) continue;
                float legacyU = quad.TextureCoordinate0.X + (quad.TextureCoordinate1.X - quad.TextureCoordinate0.X) * u;
                float legacyV = quad.TextureCoordinate0.Y + (quad.TextureCoordinate2.Y - quad.TextureCoordinate0.Y) * v;
                int sx = (int)MathF.Floor(legacyU * 128) - 20;
                int sy = (int)MathF.Floor(legacyV * 128) - 30;
                // New VSMain's packed crop, followed by PSMain's point load and crop rejection.
                int packedW = (int)(instance.PageHue >> 16 & 4095);
                int packedH = (int)((instance.PageHue >> 28) | (instance.Corners >> 16 & 255) << 4);
                int dx = (int)((instance.Corners >> 24) | (instance.Light >> 16 & 15) << 8);
                int dy = (int)(instance.Light >> 20);
                float tc = mirror ? 1 - u : u;
                int gx = (int)MathF.Floor(.5f + tc * (instance.Width - 1)) - dx;
                int gy = (int)MathF.Floor(.5f + v * (instance.Height - 1)) - dy;
                bool expected = sx >= 1 && sx < 8 && sy >= 3 && sy < 8;
                bool actual = gx >= 0 && gx < packedW && gy >= 0 && gy < packedH;
                Assert.Equal(expected, actual);
                if (actual) { Assert.Equal(sx - 1, gx); Assert.Equal(sy - 3, gy); }
                checkedPixels++;
            }
            Assert.True(checkedPixels > 30);
        }
        finally { Settings.GlobalSettings = previous; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DefaultOffRetainsTrimmedShadowAndItsDepth(bool indexed)
    {
        var previous = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = JsonSerializer.Deserialize<Settings>("{}");
            var instance = Resolve(indexed, false);
            Assert.Equal(102, instance.X);
            Assert.Equal(204, instance.Y);
            Assert.Equal(7, instance.Width);
            Assert.Equal(5, instance.Height);
            Assert.Equal(0u, instance.PageHue >> 16);
            Assert.Equal(2614822u, instance.Depth);
        }
        finally { Settings.GlobalSettings = previous; }
    }

    [Fact]
    public void SwitchingInvalidatesRecordedMobileShadowsInBothDirections()
    {
        var previous = Settings.GlobalSettings;
        try
        {
            var (animations, tables) = DynamicSpriteTests.AnimFixture(5);
            var entity = DynamicSpriteTests.MobileCase(new WorldMirror(), "plain");
            var extract = new MobileSpriteExtract(animations);
            var cache = new MobileFrameCache { SelectValid = true };
            foreach (bool enabled in new[] { false, true, false })
            {
                Settings.GlobalSettings = new Settings { GpuShadowSourceParity = enabled };
                for (int replay = 0; replay < 2; replay++)
                {
                    var row = EcsRead.Row(entity);
                    extract.Begin(in tables, 0, 0);
                    extract.Emit(entity, row, in row.Get<AnimationState>(), in row.Get<MobileRenderState>(), 600, 400, 201.28f, cache);
                    var shadows = extract.Instances.ToArray().Where(s => s.Mode == HueMode.Shadow).ToArray();
                    Assert.NotEmpty(shadows);
                    Assert.All(shadows, s => Assert.Equal(enabled, s.PageHue >> 16 != 0));
                    Assert.True(cache.EmitValid);
                }
            }
        }
        finally { Settings.GlobalSettings = previous; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResolvingWarmShadowsDoesNotAllocate(bool enabled)
    {
        var previous = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings { GpuShadowSourceParity = enabled };
            var instance = new SpriteInstance { Whf = SpriteInstance.PackWhf(7, 5, 0), Mode = HueMode.Shadow };
            for (int i = 0; i < 100; i++)
            {
                var copy = instance;
                GpuShadowSource.Apply(ref copy, 100, 200, 9, 11, 1, 3);
            }
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                var copy = instance;
                GpuShadowSource.Apply(ref copy, 100, 200, 9, 11, 1, 3);
            }
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        finally { Settings.GlobalSettings = previous; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArtShadowUsesTheSameSourceLayoutAndRetainsAlpha(bool enabled)
    {
        var previous = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings { GpuShadowSourceParity = enabled };
            var sprites = new SpriteEntry[0x4001];
            sprites[0x4000] = new SpriteEntry { Page = 1, X = 100, Y = 200, OrigW = 9, OrigH = 11, TrimX = 1, TrimY = 3, W = 7, H = 5 };
            var tables = new GpuSpriteTables(sprites, Array.Empty<AnimFrameEntry>(), null, 3000, 10, false);
            var sprite = new DynamicSprite { Kind = DynamicSpriteKind.Art, X = 100, Y = 200,
                Hue = new Vector3(0, ShaderHueTranslator.SHADER_SHADOW, .6f), Depth = 201.78f, ObjX = 100, Rank = 7 };
            var buffer = new SpriteInstance[1];
            int count = 0;
            GpuSpriteResolve.Resolve(in tables, in sprite, 0, 0, ref buffer, ref count);
            Assert.Equal(1, count);
            Assert.Equal(enabled ? 100 : 101, buffer[0].X);
            Assert.Equal(enabled ? 9 : 7, buffer[0].Width);
            Assert.Equal(enabled, buffer[0].PageHue >> 16 != 0);
            Assert.Equal(153, buffer[0].Alpha);
            Assert.Equal(2614822u, buffer[0].Depth);
        }
        finally { Settings.GlobalSettings = previous; }
    }

    [Fact]
    public void LargeCropRetainsAllTwelveBitsAndTheIndexedPalette()
    {
        var old = new SpriteInstance { Whf = SpriteInstance.PackWhf(4094, 2048, SpriteInstance.FlagIndexed),
            PageHue = 7, Corners = 0x1234, Mode = HueMode.Shadow };
        var next = GpuShadowSource.Create(in old, -1, -3, 4095, 4095, 1, 2047);
        Assert.Equal(4094u, next.PageHue >> 16 & 4095);
        Assert.Equal(2048u, (next.PageHue >> 28) | (next.Corners >> 16 & 255) << 4);
        Assert.Equal(1u, (next.Corners >> 24) | (next.Light >> 16 & 15) << 8);
        Assert.Equal(2047u, next.Light >> 20);
        Assert.Equal(0x1234u, next.Corners & 65535);
        Assert.Equal(7, next.Page);
        Assert.Equal(HueMode.Shadow, next.Mode);
        var rejected = GpuShadowSource.Create(in old, 0, 0, 4096, 4095, 1, 2047);
        Assert.Equal(old.Whf, rejected.Whf);
        Assert.Equal(old.PageHue, rejected.PageHue);
    }

#if CUO_DEVTOOLS
    [Fact]
    public void CheckerDistinguishesUnchangedAndChangedSourceMappings()
    {
        var old = new SpriteInstance { Whf = SpriteInstance.PackWhf(7, 5, 0), Mode = HueMode.Shadow };
        var next = GpuShadowSource.Create(in old, 100, 200, 9, 11, 1, 3);
        Assert.False(ClassicUO.Rendering.Diagnostics.GpuShadowSourceCheck.Different(in old, in old));
        Assert.True(ClassicUO.Rendering.Diagnostics.GpuShadowSourceCheck.Different(in old, in next));
    }
#endif

    private static SpriteInstance Resolve(bool indexed, bool mirror)
    {
        var frames = new[] { new AnimFrameEntry { Sprite = new SpriteEntry
        {
            Page = 1, X = 100, Y = 200, OrigW = 9, OrigH = 11, TrimX = 1, TrimY = 3, W = 7, H = 5
        } } };
        var tables = new GpuSpriteTables(Array.Empty<SpriteEntry>(), frames, new uint[] { 0x1234 }, 3000, 10, indexed);
        var sprite = new DynamicSprite
        {
            Kind = DynamicSpriteKind.Animation, X = 100, Y = 200, SrcH = 11, ObjX = 100, Rank = 7,
            Depth = 201.78f, Hue = new Vector3(0, ShaderHueTranslator.SHADER_SHADOW, 1),
            Flags = mirror ? DynamicSpriteFlags.Flip : 0
        };
        var buffer = new SpriteInstance[1];
        int count = 0;
        GpuSpriteResolve.Resolve(in tables, in sprite, 0, 0, ref buffer, ref count);
        Assert.Equal(1, count);
        return buffer[0];
    }
}
