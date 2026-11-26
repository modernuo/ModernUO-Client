using System.Runtime.CompilerServices;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class EffectMobileSceneryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WetStaticExtensionBlocksTheOutsideEndpointGap(bool gpu)
    {
        var frame = new EffectMobileFrame();
        frame.Begin(gpu, 0);
        try
        {
            var frames = new[] { new AnimFrameEntry { Sprite = new SpriteEntry {
                Page = 0, OrigW = 100, OrigH = 100, W = 100, H = 100 } } };
            var sprite = new DynamicSprite { Id = 0, SrcH = 100, Rank = 7, ObjX = 100,
                Depth = 200.28f, Hue = Vector3.One };
            frame.Collect([sprite, sprite with { Depth = 202.28f }], frames, 1, 202.28f);
            // Unscaled static ends at x=42; the animated copy reaches x=50, y=50.
            var wet = EffectMobileFrame.StaticBounds(0, 0, 40, 40, true);
            var dry = EffectMobileFrame.StaticBounds(0, 0, 40, 40, false);
            Assert.Equal(new Rectangle(2, 4, 40, 40), dry);
            var edge = new Rectangle(44, 44, 3, 2);
            Assert.False(dry.Intersects(edge));
            EffectOrderPiece[] scenery = [new(wet, 200.28f, 100, 7, 0, 0)];
            Assert.Equal(EffectOrderDecision.ClampBlocked, EffectMobileOrder.Resolve(edge, 201.79f, 100,
                frame.Strips, scenery, true, gpu, 0).Decision);
        }
        finally { EffectMobileFrame.End(); }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnimationSceneryUsesSubmittedStripDepthAndRank(bool gpu, bool blocked)
    {
        var bounds = new Rectangle(0, 0, 40, 80);
        var frames = new[] { new AnimFrameEntry { Sprite = new SpriteEntry { Page = 0, OrigW = 40, OrigH = 80, W = 40, H = 80 } } };
        var sprite = new DynamicSprite { Kind = DynamicSpriteKind.Animation, Id = 0, SrcH = 80,
            Rank = 7, ObjX = 100, Depth = 200.28f, Hue = Vector3.One };
        var frame = new EffectMobileFrame();
        frame.Begin(gpu, 0);
        frame.Collect([sprite, sprite with { Depth = 202.28f }], frames, 1, 202.28f);
        // Corpse animation records carry base+1+2i and item rank6, not the art base+.5.
        sprite.Rank = 6;
        frame.CollectScenerySprites([sprite], [], frames);
        Assert.Single(frame.Scenery.ToArray());
        Assert.Equal(200.28f, frame.Scenery[0].Depth);
        var result = EffectMobileOrder.Resolve(bounds, 201.79f, 100, frame.Strips, frame.Scenery, true, gpu, 0);
        Assert.Equal(blocked ? EffectOrderDecision.ClampBlocked : EffectOrderDecision.Adjusted, result.Decision);
        EffectMobileFrame.Current = null;
    }

    [Fact]
    public void MultiSceneryUsesBoatOffsetAndCustomHouseDepthBeforeArtOffset()
    {
        var multi = (Multi)RuntimeHelpers.GetUninitializedObject(typeof(Multi));
        multi.Offset = new Vector3(100, 20, -4);
        multi.State = CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_TRANSPARENT;
        int x = 0, y = 0;
        float depth = 199.79f;
        Assert.True(EffectMobileFrame.MultiDraw(multi, ref x, ref y, ref depth));
        Assert.Equal(100, x);
        Assert.Equal(16, y);
        Assert.Equal(200.28f, depth, 2);
        EffectOrderPiece[] strips = [new(new Rectangle(100, 16, 40, 80), 200.28f, 100, 7, 1, 202.28f),
            new(new Rectangle(100, 16, 40, 80), 202.28f, 100, 7, 1, 202.28f)];
        EffectOrderPiece[] scenery = [new(new Rectangle(x, y, 40, 80), depth, 100, 7, 0, 0)];
        Assert.Equal(EffectOrderDecision.ClampBlocked, EffectMobileOrder.Resolve(new Rectangle(100, 16, 40, 80), 201.79f, 100, strips, scenery, true, false, 0).Decision);
        multi.State = CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_IGNORE_IN_RENDER;
        Assert.False(EffectMobileFrame.MultiDraw(multi, ref x, ref y, ref depth));
    }

    [Theory]
    [InlineData(0, 100, 124)]
    [InlineData(-5, 120, 144)]
    public void StretchedLandBoundsIncludeHigherNeighbourCorners(int z, int py, int height)
    {
        var offsets = new UltimaBatcher2D.YOffsets { Top = z * 4, Right = 80, Left = z * 4, Bottom = z * 4 };
        Assert.Equal(new Rectangle(10, 20, 44, height), EffectMobileFrame.LandBounds(10, py, z, true, in offsets));
    }
}
