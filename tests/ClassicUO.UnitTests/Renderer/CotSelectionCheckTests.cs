#if CUO_DEVTOOLS
using Uo.Render;
using Xunit;
namespace ClassicUO.UnitTests.Renderer;
public class CotSelectionCheckTests
{
    [Fact]
    public void LosingEligibilityResumesRawFadeInsteadOfNormalizedInstanceOpacity()
    {
        var history = new CotSelectionCheck.OpacityHistory();
        history.Advance(255, true, false, 25, false, true, true, 31);
        Assert.Equal(255, history.Opacity);
        // Player Z changes eligibility while the object remains visible and the shader stays on.
        history.Advance(255, true, false, 25, false, false, true, 255);
        Assert.Equal(50, history.Opacity);
        Assert.Equal(2, CotSelectionCheck.ReferencePassMask(true, false, false, history.Opacity, false, false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndependentFoliageOverlapFadesAndRecoversWithoutChangingScalarContract(bool shader)
    {
        var history = new CotSelectionCheck.OpacityHistory { OldAlpha = 255, FadeAlpha = 255, Opacity = 255 };
        for (int i = 0; i < 8; i++)
        {
            history.Advance(255, false, false, 25, false, false, shader, 255);
            history.FadeFoliage(76, false, 25, false);
        }
        Assert.Equal(76, history.Opacity);
        Assert.Equal(2, CotSelectionCheck.ReferencePassMask(true, false, true, history.Opacity, false, false));
        for (int i = 0; i < 8; i++) history.FadeFoliage(255, false, 25, false);
        Assert.Equal(255, history.Opacity);
        Assert.Equal(1, CotSelectionCheck.ReferencePassMask(true, false, false, history.Opacity, false, false));
        history.Advance(255, false, false, 25, false, true, true, 0);
        history.FadeFoliage(76, true, 25, true);
        Assert.Equal(255, history.Opacity); // active Gradient normalizes the instance opacity
    }

    [Fact]
    public void OnlyExplicitGlobalRefreshRestoresOrdinaryOpacity()
    {
        var history = new CotSelectionCheck.OpacityHistory { FadeAlpha = 100, Opacity = 100 };
        history.Advance(255, false, false, 25, false, false, true, 255, refresh: true);
        Assert.Equal(255, history.Opacity);
    }

    [Theory]
    [InlineData(255, false, true, false, true, true)]
    [InlineData(255, false, false, true, true, true)]
    [InlineData(255, false, false, false, false, true)]
    [InlineData(255, false, false, false, true, false)]
    [InlineData(0, false, true, false, true, false)]
    [InlineData(100, false, false, true, true, false)]
    [InlineData(255, true, true, false, true, false)]
    public void BakedCapabilityUsesReferenceOpacityAndTint(byte opacity, bool spectral, bool tree, bool foliage, bool transparent, bool expected)
        => Assert.Equal(expected, CotSelectionCheck.ReferenceOpaqueSprite(opacity, spectral, tree, foliage, transparent));

    [Fact]
    public void NewlyObservedOrdinaryObjectDoesNotInventGlobalShaderRefresh()
    {
        var history = new CotSelectionCheck.OpacityHistory();
        history.Advance(255, true, false, 25, false, false, true, 255);
        Assert.Equal(25, history.Opacity);
        Assert.Equal(2, CotSelectionCheck.ReferencePassMask(true, false, false, history.Opacity, false, false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ZeroCentreAlphaDoesNotBecomeShaderGeometryAdmission(bool shader)
    {
        var history = new CotSelectionCheck.OpacityHistory();
        for (int frame = 0; frame < 3; frame++)
        {
            history.Advance(255, true, true, 25, false, true, shader, 0);
            Assert.Equal(0, history.OldAlpha);
            Assert.Equal(shader ? 255 : 0, history.Opacity);
            Assert.Equal(shader ? 3 : 0, CotSelectionCheck.ReferencePassMask(true, shader, true,
                history.Opacity, false, false));
        }
        // Admission is an independent input even if the previous sample was at the centre.
        Assert.Equal(0, CotSelectionCheck.ReferencePassMask(false, shader, true, history.Opacity, false, false));
    }

    [Fact]
    public void HiddenFadeSeedsPreviousScalarWhileVisibleOpacityStaysNormalized()
    {
        var history = new CotSelectionCheck.OpacityHistory();
        history.Advance(255, true, true, 25, false, true, true, 125);
        Assert.Equal(255, history.Opacity);
        Assert.Equal(125, history.OldAlpha);
        history.Advance(0, true, false, 25, true, false, true, 255);
        Assert.Equal(100, history.Opacity);
        Assert.Equal(100, history.OldAlpha);
        Assert.Equal(2, CotSelectionCheck.ReferencePassMask(true, false, true, history.Opacity, false, false));
        history.Advance(0, true, true, 25, true, false, true, 255);
        Assert.Equal(0, history.Opacity);
        Assert.Equal(0, CotSelectionCheck.ReferencePassMask(true, false, true, history.Opacity, false, false));
    }

    [Fact]
    public void ShaderOffReturnsToIndependentCpuScalarAndRetainsOrdinaryFailures()
    {
        var history = new CotSelectionCheck.OpacityHistory();
        history.Advance(178, true, true, 25, false, true, true, 0);
        history.Advance(178, false, false, 25, false, true, false, 100);
        Assert.Equal(100, history.Opacity);
        byte expected = CotSelectionCheck.ReferencePassMask(true, false, false, history.Opacity, false, false);
        Assert.Equal(2, expected);
        var failures = new CotSelectionCheck.Counts();
        failures.Observe(false, false, expected, 0, false);
        Assert.Equal(1, failures.Pass);
    }

    [Theory]
    [InlineData(1f, 111, true)]
    [InlineData(1f, 112, false)]
    [InlineData(0.5f, 111, true)]
    [InlineData(2.5f, 111, true)]
    public void SubmissionRectangleUsesExpandedWorldBoundsEvenOutsidePhysicalDisk(float zoom, int x, bool included)
    {
        var camera = new WorldCamera { Zoom = zoom, ViewportWidth = 800, ViewportHeight = 600 };
        var uniforms = new FrameUniforms { CotCenterX = 500, CotCenterY = 300, CotRadius = 10 };
        // Keep the circle at world (100,0), radius 10, at every zoom.
        uniforms.CotCenterX = 400 + 100 * zoom;
        uniforms.CotRadius = 10 * zoom;
        var b = new CotSelectionCheck.ReferenceBounds(x, 0, 2, 2, camera, uniforms);
        Assert.True(b.Visible);
        Assert.Equal(89, b.CircleLeft);
        Assert.Equal(111, b.CircleRight);
        Assert.Equal(included, b.SubmissionRectangle);
        Assert.Equal(included ? 3 : 1, CotSelectionCheck.ReferencePassMask(true, true, b.SubmissionRectangle, 255, false, false));
    }

    [Fact]
    public void RectangleOverlapAtCircleCornerStillRequiresTranslucentSubmission()
    {
        var camera = new WorldCamera { Zoom = 1, ViewportWidth = 800, ViewportHeight = 600 };
        var uniforms = new FrameUniforms { CotCenterX = 400, CotCenterY = 300, CotRadius = 10 };
        var b = new CotSelectionCheck.ReferenceBounds(10, 10, 1, 1, camera, uniforms);
        Assert.True(b.SubmissionRectangle); // outside the physical disk, inside conservative submission
        var failures = new CotSelectionCheck.Counts();
        failures.Observe(true, true, 3, 1, false);
        Assert.Equal(1, failures.Pass);
    }

    [Fact]
    public void VisibilityUsesSnappedCameraAtOddViewportEdge()
    {
        // The renderer puts the right edge exactly at pixel zero; the raw centre leaves 0.01 pixels visible.
        var sprite = new SpriteInstance { X = -401, Whf = SpriteInstance.PackWhf(1, 10, 0) };
        Assert.False(CotSelectionCheck.Visible(sprite, true, 0.49, 0, 1, 801, 601));
    }

    [Fact]
    public void OffscreenResidentIsNotExtra()
    {
        var i = new SpriteInstance { X = -902, Y = 100, Whf = SpriteInstance.PackWhf(44, 80, 0) };
        bool visible = CotSelectionCheck.Visible(i, true, 0, 0, 1, 800, 600);
        Assert.False(visible);
        Assert.False(CotSelectionCheck.Visible(i, false, -902, 100, 1, 800, 600));
        var counts = new CotSelectionCheck.Counts();
        bool selected = CotSelectionCheck.VisibleSelection(true, visible, 3, 3, out byte passes);
        counts.Observe(false, selected, 0, passes, false);
        Assert.Equal(0, counts.Extra);
    }
    [Theory]
    [InlineData(true, false, 1, 0, 0, 0)]
    [InlineData(false, true, 0, 1, 0, 0)]
    [InlineData(true, true, 0, 0, 1, 0)]
    [InlineData(false, false, 0, 0, 0, 1)]
    public void FailuresHaveIndependentCountersAndQuotas(bool expected, bool actual, int missing, int extra, int pass, int fragment)
    {
        var c = new CotSelectionCheck.Counts();
        c.Observe(expected, actual, 1, (byte)(pass == 1 ? 3 : 1), fragment == 1);
        Assert.Equal(missing, c.Missing);
        Assert.Equal(extra, c.Extra);
        Assert.Equal(pass, c.Pass);
        Assert.Equal(fragment, c.Fragment);
        for (int n = 0; n < 25; n++) c.Observe(false, true, 1, 1, false);
        Assert.True(c.TakeMissingLog());
        Assert.True(c.TakeFragmentLog());
        Assert.True(c.TakePassLog());
        for (int n = 0; n < 20; n++) c.TakeExtraLog();
        Assert.False(c.TakeExtraLog());
        Assert.True(c.TakeMissingLog());
    }
    [Fact]
    public void SubmissionUsesActualChunkRanges()
    {
        ChunkDraw[] table = [new() { First = 100, Prefix = 0 }, new() { First = 500, Prefix = 3 }];
        Assert.True(CotSelectionCheck.Submitted(102, table, 5));
        Assert.True(CotSelectionCheck.Submitted(501, table, 5));
        Assert.False(CotSelectionCheck.Submitted(103, table, 5));
        Assert.False(CotSelectionCheck.Submitted(499, table, 5));
        Assert.False(CotSelectionCheck.Submitted(502, table, 5));
    }
    [Fact]
    public void MissingOrdinarySubmissionStillFailsReferencePass()
    {
        var c = new CotSelectionCheck.Counts();
        byte expected = CotSelectionCheck.ReferencePassMask(true, false, false, 255, false, false);
        c.Observe(false, false, expected, 0, false);
        Assert.Equal(1, c.Pass);
    }
    [Fact]
    public void HiddenFadingRoofKeepsOrdinaryTranslucentPass()
    {
        Assert.Equal(2, CotSelectionCheck.ReferencePassMask(true, false, true, 100, false, false));
        Assert.Equal(0, CotSelectionCheck.ReferencePassMask(true, false, true, 0, false, false));
    }
    [Fact]
    public void UnexpectedVisibleGradientFlagIsExtraEvenWhenReferenceRejects()
    {
        var i = new SpriteInstance { Whf = SpriteInstance.PackWhf(44, 80, 0) };
        bool visible = CotSelectionCheck.Visible(i, true, 0, 0, 1, 800, 600);
        var c = new CotSelectionCheck.Counts();
        bool selected = CotSelectionCheck.VisibleSelection(true, visible, 3, 3, out byte passes);
        c.Observe(false, selected, 0, passes, false);
        Assert.Equal(1, c.Extra);
        Assert.Equal(1, c.Pass);
    }
    [Theory]
    [InlineData(false, false, 178, false, false, 2)]
    [InlineData(true, false, 178, false, false, 1)]
    [InlineData(true, true, 0, false, false, 3)]
    [InlineData(true, true, 192, true, false, 2)]
    [InlineData(true, true, 255, false, true, 2)]
    public void ReferencePassesUseIndependentOpacityAndDisk(bool gradient, bool disk, byte alpha, bool custom, bool spectral, byte expected)
        => Assert.Equal(expected, CotSelectionCheck.ReferencePassMask(true, gradient, disk, alpha, custom, spectral));

    [Fact]
    public void MissingTranslucentSubmissionFailsPassEvenWhenIntrinsicMatches()
    {
        bool selected = CotSelectionCheck.VisibleSelection(true, true, 3, 1, out byte passes);
        var c = new CotSelectionCheck.Counts();
        c.Observe(true, selected, 3, passes, false);
        Assert.Equal(1, c.Pass);
        Assert.Equal(0, c.Missing);
    }

    [Fact]
    public void ClassicCircleSplitsOpaquePassesWithoutNormalizingTranslucency()
    {
        Assert.Equal(3, CotSelectionCheck.ReferencePassMask(true, false, true, 255, false, false, true));
        Assert.Equal(2, CotSelectionCheck.ReferencePassMask(true, false, true, 178, false, false, true));
        Assert.Equal(1, CotSelectionCheck.ReferencePassMask(true, false, false, 255, false, false, true));
    }

}
#endif
