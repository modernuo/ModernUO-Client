using ClassicUO.Game;
using ClassicUO.Game.Scenes;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class EffectMobileDeformationTests
{
    [Theory]
    [InlineData(-8, 92)]
    [InlineData(8, 100)]
    public void GpuSectionBoundsIncludeBothShearedEdges(int shear, int left)
    {
        var frame = new EffectMobileFrame();
        var instance = new SpriteInstance { X = 137, Y = 188,
            Whf = SpriteInstance.PackWhf(40, 20, SpriteInstance.FlagDeform),
            Corners = SpriteInstance.DeformCorners(0, shear, 30),
            Depth = EffectMobileOrder.Key(202.28f, 100, 7) };
        frame.CollectGpu([instance], 37, -12, 1, 100, 202.28f);
        Assert.Equal(new Rectangle(left, 200, 48, 20), frame.Strips[0].Bounds);
        var edge = new Rectangle(shear < 0 ? 92 : 140, 200, 8, 10);
        Assert.Equal(EffectOrderDecision.Adjusted, EffectMobileOrder.Resolve(edge, 201.79f, 100,
            frame.Strips, [], true, true, 0).Decision);
    }

    [Theory]
    [InlineData(false, 140)]
    [InlineData(true, 92)]
    public void LegacySeatedBoundsIncludeTheDisplacedUpperBody(bool flip, int edgeX)
    {
        // Trimmed pack art must not remove the atlas draw's seated displacement.
        var frames = new[] { new AnimFrameEntry { Sprite = new SpriteEntry {
            Page = 0, OrigW = 40, OrigH = 100, TrimX = 4, TrimY = 5, W = 32, H = 90 } } };
        var sprite = new DynamicSprite { Id = 0, X = 100, Y = 200, SrcH = 100,
            Flags = DynamicSpriteFlags.Sitted | (flip ? DynamicSpriteFlags.Flip : 0),
            SitMod = new Vector3(.35f, .60f, .94f), Hue = Vector3.One, Depth = 202.28f, ObjX = 100, Rank = 7 };
        var frame = new EffectMobileFrame();
        frame.Collect([sprite], frames, 1, 202.28f);
        var edge = new Rectangle(edgeX, 205, 8, 10);
        Assert.Contains(frame.Strips.ToArray(), piece => piece.Bounds.Intersects(edge));
        Assert.Equal(EffectOrderDecision.Adjusted, EffectMobileOrder.Resolve(edge, 201.79f, 100,
            frame.Strips, [], true, false, 0).Decision);
    }
}
