#if CUO_DEVTOOLS
using System.IO;
using System.Reflection;
using ClassicUO.UnitTests.TestSupport;
using Uo.Render;
using Uo.Render.Diagnostics;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection(nameof(ClassicUO.UnitTests.Game.Scenes.DepthModelSwitchCollection))]
public sealed class TieCheckAccountingTests
{
    [Fact]
    public void ModeBucketsKeepTransitionMismatchesAndResetOnlyTheCurrentInterval()
    {
        var counts = new TieCheckAccounting();
        counts.Record(false, false, 10, 2, 1);
        counts.Record(true, false, 5, 3, 0);
        counts.Record(true, true, 7, 4, 2);
        counts.Record(true, true, 11, 0, 0);
        Assert.Equal(new TieCheckCounts(1, 10, 2, 1), counts.Off);
        Assert.Equal(new TieCheckCounts(1, 5, 3, 0), counts.Transition);
        Assert.Equal(new TieCheckCounts(2, 18, 4, 2), counts.EffectiveOn);
        Assert.Equal(new TieCheckCounts(2, 18, 4, 2), counts.Interval);
        Assert.Equal("effective-on", counts.Category);
        counts.Record(false, false, 2, 1, 0);
        Assert.Equal(new TieCheckCounts(2, 12, 3, 1), counts.Off);
        Assert.Equal(new TieCheckCounts(1, 2, 1, 0), counts.Interval);
        Assert.Equal("off", counts.Category);
        AllocationAssert.Zero(() => counts.Record(true, true, 3, 1, 1));
    }

    [Fact]
    public void EqualLegacyKeysRemainRawMismatchesAndAreReportedAsIdentityDifferences()
    {
        var same = new LegacyTieKey(4, 1, 2, 3);
        TiePrimitive[] primitives = [new(1, 100, 8, 0, same, 1), new(2, 100, 8, 0, same, 2)];
        TieDraw[] draws = [new(1, 100, 1, 1), new(2, 100, 2, 2)];
        long before = TieOrderCheck.Mismatches;
        var total = typeof(TieOrderCheck).GetField("_mismatches", BindingFlags.NonPublic | BindingFlags.Static)!;
        var equalTotal = typeof(TieOrderCheck).GetField("_equalKeyMismatches", BindingFlags.NonPublic | BindingFlags.Static)!;
        long beforeEqual = (long)equalTotal.GetValue(null)!;
        total.SetValue(null, 0L); // independently exercise the bounded first-mismatch log in any suite order
        var previous = System.Console.Error;
        using var log = new StringWriter();
        try
        {
            System.Console.SetError(log);
            Assert.Equal(1, TieOrderCheck.Compare(primitives, draws, true, log: true));
            Assert.Equal(1, TieOrderCheck.Mismatches);
        }
        finally { System.Console.SetError(previous); total.SetValue(null, before); equalTotal.SetValue(null, beforeEqual); }
        Assert.Contains("key_relation=equal", log.ToString());
    }
}
#endif
