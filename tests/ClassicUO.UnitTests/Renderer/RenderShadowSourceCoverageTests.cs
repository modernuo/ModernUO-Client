using System;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Game.Scenes;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection(nameof(DepthModelSwitchCollection))]
public class RenderShadowSourceCoverageTests
{
    [Theory]
    [InlineData(false, false, false)] [InlineData(false, false, true)]
    [InlineData(false, true, false)] [InlineData(false, true, true)]
    [InlineData(true, false, false)] [InlineData(true, false, true)]
    [InlineData(true, true, false)] [InlineData(true, true, true)]
    public void FullAndTrimmedOddArtMatchesLegacyPointSamplesWithoutMetadata(bool trimmed, bool indexed, bool mirror)
    {
        var previous = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings { GpuShadowSourceParity = true, RenderMetadata = true };
            var sp = new SpriteEntry { Page = 1, X = 20, Y = 30, OrigW = 9, OrigH = 11,
                W = (ushort)(trimmed ? 5 : 9), H = (ushort)(trimmed ? 7 : 11), TrimX = (short)(trimmed ? 1 : 0), TrimY = (short)(trimmed ? 3 : 0) };
            var frames = new[] { new AnimFrameEntry { Sprite = sp } };
            var tables = new GpuSpriteTables(Array.Empty<SpriteEntry>(), frames, new uint[] { 0x1234 }, 3000, 10, indexed);
            var sprite = new DynamicSprite { Kind = DynamicSpriteKind.Animation, X = 100, Y = 200, SrcH = 11,
                Hue = new Vector3(0, ShaderHueTranslator.SHADER_SHADOW, 1), Flags = mirror ? DynamicSpriteFlags.Flip : 0 };
            var output = new SpriteInstance[1]; int count = 0;
            GpuSpriteResolve.Resolve(in tables, in sprite, 0, 0, ref output, ref count);
            Assert.Equal(1, count);
            var gpu = output[0];
            var quad = new UltimaBatcher2D.PositionNormalTextureColor4();
            UltimaBatcher2D.BuildShadowQuad(ref quad, new Vector2(100, 200), new Rectangle(20, 30, 9, 11), 128, 128, mirror, 0);
            int covered = 0, oldMappingDefects = 0;
            for (int y = 193; y < 212; y++)
            for (int x = 98; x < 117; x++)
            {
                float v = (y + .5f - quad.Position0.Y) / (quad.Position2.Y - quad.Position0.Y);
                float left = quad.Position0.X + (quad.Position2.X - quad.Position0.X) * v;
                float u = (x + .5f - left) / 9;
                if (u < 0 || u >= 1 || v < 0 || v >= 1) continue;
                int lx = (int)MathF.Floor((quad.TextureCoordinate0.X + (quad.TextureCoordinate1.X - quad.TextureCoordinate0.X) * u) * 128) - 20;
                int ly = (int)MathF.Floor((quad.TextureCoordinate0.Y + (quad.TextureCoordinate2.Y - quad.TextureCoordinate0.Y) * v) * 128) - 30;
                int gx = (int)MathF.Floor(.5f + (mirror ? 1 - u : u) * (gpu.Width - 1));
                int gy = (int)MathF.Floor(.5f + v * (gpu.Height - 1));
                Assert.Equal(lx, gx); Assert.Equal(ly, gy);
                bool visible = lx >= sp.TrimX && lx < sp.TrimX + sp.W && ly >= sp.TrimY && ly < sp.TrimY + sp.H;
                int dx = (int)((gpu.Corners >> 24) | (gpu.Light >> 16 & 15) << 8), dy = (int)(gpu.Light >> 20);
                int pw = (int)(gpu.PageHue >> 16 & 4095), ph = (int)((gpu.PageHue >> 28) | (gpu.Corners >> 16 & 255) << 4);
                Assert.Equal(visible, gx - dx >= 0 && gx - dx < pw && gy - dy >= 0 && gy - dy < ph);
                if (visible) covered++;
                if ((int)MathF.Floor((mirror ? 1 - u : u) * 9) != lx || (int)MathF.Floor(v * 11) != ly) oldMappingDefects++;
            }
            Assert.True(covered > 0);
            Assert.True(oldMappingDefects > 0, "edge-UV mutation must remain observable without authored offsets");
            Assert.Equal(indexed ? 0x1234u : 0u, gpu.Corners & 65535);
        }
        finally { Settings.GlobalSettings = previous; }
    }
}
