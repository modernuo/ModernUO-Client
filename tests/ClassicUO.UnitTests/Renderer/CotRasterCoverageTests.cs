#if CUO_DEVTOOLS
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class CotRasterCoverageTests
{
    // bench-001669/art-check-0:402,404,406 and art-check-1:6802.
    [Theory]
    [InlineData(-3718, 67339, 27, 39, -2947.499983794987, 68727.49896962197)]
    [InlineData(-3349, 67339, 27, 39, -2947.499983794987, 68727.49896962197)]
    [InlineData(-2332, 70077, 45, 87, -2947.499983794987, 68727.49896962197)]
    [InlineData(-9064, 67512, 44, 44, -8447.499831207098, 68904.99898485841)]
    public void FractionalEdgeStripWithoutPixelCentreIsNotVisible(int x, int y, int w, int h, double cx, double cy)
    {
        var camera = new WorldCamera { CenterX = cx, CenterY = cy, Zoom = .4f, ViewportWidth = 1920, ViewportHeight = 1080 };
        var instance = new SpriteInstance { X = x, Y = y, Whf = SpriteInstance.PackWhf(w, h, 0) };
        var bounds = new CotSelectionCheck.ReferenceBounds(x, y, w, h, camera, default);
        Assert.False(bounds.Visible);
        Assert.False(CotSelectionCheck.Visible(instance, true, cx, cy, .4f, 1920, 1080));
    }

    [Theory]
    [InlineData(-1, 0, false)] // right edge excludes the first sample
    [InlineData(0, 0, true)]
    [InlineData(9, 0, true)]
    [InlineData(10, 0, false)]
    [InlineData(0, -1, false)]
    [InlineData(0, 9, true)]
    [InlineData(0, 10, false)]
    public void ViewportOffsetDoesNotChangePixelCoverage(int x, int y, bool visible)
    {
        var cam = new WorldCamera { CenterX = 5, CenterY = 5, Zoom = 1, ViewportX = 17, ViewportY = 29, ViewportWidth = 10, ViewportHeight = 10 };
        Assert.Equal(visible, new CotSelectionCheck.ReferenceBounds(x, y, 1, 1, cam, default).Visible);
    }

    [Fact]
    public void UnexpectedSpriteCoveringFirstPixelStillReportsExtraAndPassMismatch()
    {
        var instance = new SpriteInstance { X = -3718, Y = 67340, Whf = SpriteInstance.PackWhf(27, 39, 0) };
        bool visible = CotSelectionCheck.Visible(instance, true, -2947.499983794987, 68727.49896962197, .4f, 1920, 1080);
        Assert.True(visible); // move the logged top strip down .4px: bottom is now .6004px
        bool actual = CotSelectionCheck.VisibleSelection(true, visible, 3, 1, out byte mask);
        var counts = new CotSelectionCheck.Counts();
        counts.Observe(false, actual, 0, mask, false);
        Assert.Equal(1, counts.Extra);
        Assert.Equal(1, counts.Pass);
    }
}
#endif
