#if CUO_DEVTOOLS
using ClassicUO.DevTools.Diagnostics.Rendering;
using Xunit;

namespace ClassicUO.UnitTests.Diagnostics;

public class ArtDemandWindowTests
{
    [Fact]
    public void PeakBytesAreExactBeyondIntRangeAndResetPerWindow()
    {
        var window = new ArtDemandWindow();
        window.Record(40, 10_000_000_001L, 300, 100, true);
        window.Record(5, 100, 400, 0, false);
        Assert.Equal(40, window.PeakRequiredPages);
        Assert.Equal(10_000_000_001L, window.PeakRequiredBytes);
        Assert.Equal(400, window.PeakLiveBytes);
        Assert.Equal(100, window.PeakRetiringBytes);
        Assert.Equal(1, window.StarvedFrames);
        window.Reset();
        Assert.Equal(0, window.PeakRequiredPages);
        Assert.Equal(0, window.PeakRequiredBytes);
        Assert.Equal(0, window.StarvedFrames);
    }
}
#endif
