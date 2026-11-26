#if CUO_DEVTOOLS
using Uo.Render;
using Xunit;
namespace ClassicUO.UnitTests.Renderer;
public class CotSelectionCheckTests
{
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
