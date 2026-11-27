#if CUO_DEVTOOLS
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class CotRasterCoverageTests
{
    [Fact]
    public void ReviewBoundaryRetainsPossibleLastColumnCoverage()
    {
        var camera = new Camera(.5f, 2.5f) { Bounds = new Rectangle(0, 0, 1280, 720), Zoom = 1.2f };
        camera.SetWorldOffset(-4740, 68330);
        var center = camera.GpuCenter(1280, 720);
        var cam = new WorldCamera { CenterX = center.X, CenterY = center.Y, Zoom = center.Scale, ViewportWidth = 1280, ViewportHeight = 720 };
        var instance = new SpriteInstance { X = -3333, Y = 68500, Whf = SpriteInstance.PackWhf(198, 133, 0) };
        var bounds = new CotSelectionCheck.ReferenceBounds(instance.X, instance.Y, 198, 133, cam, default);
        // Review's independent shader reduction: left 1279.5000839233398 snaps to 1279.5.
        Assert.InRange(bounds.Left, 1279.50006, 1279.50007);
        Assert.True(bounds.Visible);
        Assert.True(CotSelectionCheck.Visible(instance, true, cam.CenterX, cam.CenterY, cam.Zoom, 1280, 720));
    }

    [Theory]
    [InlineData(-197, 10, 198, 10)]
    [InlineData(10, -197, 10, 198)]
    public void ScaledDimensionsCannotRoundAnEdgeOutsideItsProjectionEnvelope(int x, int y, int width, int height)
    {
        const float zoom = .4932079315185547f;
        var cam = new WorldCamera { CenterX = 640d / zoom, CenterY = 640d / zoom, Zoom = zoom,
            ViewportWidth = 1280, ViewportHeight = 1280 };
        var instance = new SpriteInstance { X = x, Y = y, Whf = SpriteInstance.PackWhf(width, height, 0) };
        // The ideal end + tolerance is .5000000220; rounding size*zoom to float loses .0000038147.
        Assert.True(CotSelectionCheck.Visible(instance, true, cam.CenterX, cam.CenterY, zoom, 1280, 1280));
        Assert.True(new CotSelectionCheck.ReferenceBounds(x, y, width, height, cam, default).Visible);
    }

    [Theory]
    [InlineData(19, 4, .5001f, true)]  // left just past the last centre
    [InlineData(4, 19, .5001f, true)]  // top just past the last centre
    [InlineData(0, 4, .4999f, true)]   // right just short of the first centre
    [InlineData(4, 0, .4999f, true)]   // bottom just short of the first centre
    [InlineData(19, 4, .501f, false)]
    [InlineData(4, 19, .501f, false)]
    [InlineData(0, 4, .49f, false)]
    [InlineData(4, 0, .49f, false)]
    [InlineData(19, 4, .500206f, true)] // ~.0039138px gap needs float epsilon as well as 1/256
    [InlineData(4, 19, .500206f, true)]
    public void NearSampleEdgesRemainDetectable(int x, int y, float zoom, bool visible)
    {
        var cam = new WorldCamera { CenterX = 5 / (double)zoom, CenterY = 5 / (double)zoom, Zoom = zoom,
            ViewportX = 17, ViewportY = 29, ViewportWidth = 10, ViewportHeight = 10 };
        var instance = new SpriteInstance { X = x, Y = y, Whf = SpriteInstance.PackWhf(1, 1, 0) };
        Assert.Equal(visible, new CotSelectionCheck.ReferenceBounds(x, y, 1, 1, cam, default).Visible);
        Assert.Equal(visible, CotSelectionCheck.Visible(instance, true, cam.CenterX, cam.CenterY, zoom, 10, 10));
        Assert.False(CotSelectionCheck.Visible(instance, false, cam.CenterX, cam.CenterY, zoom, 10, 10));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000000000)]
    [InlineData(-1000000000)]
    public void ProjectionToleranceUsesCameraRelativeRatherThanAbsoluteWorldCoordinates(int origin)
    {
        var cam = new WorldCamera { CenterX = origin + 5, CenterY = origin + 5, Zoom = 1, ViewportWidth = 10, ViewportHeight = 10 };
        var instance = new SpriteInstance { X = origin - 1, Y = origin + 4, Whf = SpriteInstance.PackWhf(1, 1, 0) };
        Assert.False(new CotSelectionCheck.ReferenceBounds(instance.X, instance.Y, 1, 1, cam, default).Visible);
        Assert.False(CotSelectionCheck.Visible(instance, true, cam.CenterX, cam.CenterY, 1, 10, 10));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void ToleranceDoesNotGiveZeroAreaGeometryCoverage(int width, int height)
    {
        var cam = new WorldCamera { CenterX = 5, CenterY = 5, Zoom = 1, ViewportWidth = 10, ViewportHeight = 10 };
        var instance = new SpriteInstance { Whf = SpriteInstance.PackWhf(width, height, 0) };
        Assert.False(new CotSelectionCheck.ReferenceBounds(0, 0, width, height, cam, default).Visible);
        Assert.False(CotSelectionCheck.Visible(instance, true, 5, 5, 1, 10, 10));
    }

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
