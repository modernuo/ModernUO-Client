using System;
using Uo.Pack;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class ArtAllowanceTests
{
    [Fact]
    public void RequiredPagesAreDistinctAndEpochDoesNotDependOnWorldFrame()
    {
        var demand = new ArtDemand(8);
        demand.BeginFrame();
        demand.Touch(2); demand.Touch(2); demand.Touch(7); demand.Touch(-1); demand.Touch(8);
        Assert.Equal(new[] { 2, 7 }, demand.Pages.ToArray());
        Assert.Equal(1, demand.Missing(new uint[] { 0, 0, 1, 0, 0, 0, 0, uint.MaxValue }));
        demand.BeginFrame();
        demand.Touch(2);
        Assert.Equal(new[] { 2 }, demand.Pages.ToArray());
    }

    [Fact]
    public void SevenRequiredSixLayersGrowsWithoutAnyCompletedLoad()
    {
        var allowance = new ArtAllowance(30 * 10, 24 * 10, 10, 100);
        Assert.Equal(12, allowance.Plan(7, 6, 0).TargetLayers);
        Assert.Equal(6, allowance.Plan(6, 6, 0).TargetLayers);
        Assert.Equal(ArtFallbackReason.None, allowance.Plan(6, 6, 0).Reason);
        Assert.Equal(ArtFallbackReason.AllowanceExceeded, allowance.Plan(31, 24, 0).Reason);
    }

    [Fact]
    public void GeometricGrowthTriesMinimalTargetAndChargesRetiredArrays()
    {
        var allowance = new ArtAllowance(30 * 10, 5 * 10, 10, 100);
        Assert.Equal(25, allowance.Plan(25, 10, 0).TargetLayers);
        Assert.Equal(ArtFallbackReason.PeakAllowanceExceeded, allowance.Plan(26, 10, 0).Reason);
        Assert.Equal(ArtFallbackReason.PeakAllowanceExceeded, allowance.Plan(25, 10, 10).Reason);
    }

    [Theory]
    [InlineData(PixelFormat.Rgba8, 15)]
    [InlineData((PixelFormat)2, 30)]
    [InlineData(PixelFormat.Bc7, 60)]
    public void ExactUploadFormatAndMipBytesSetFloor(PixelFormat format, int expected)
    {
        var allowance = new ArtAllowance(ArtAllowance.MediumSteadyBytes, ArtAllowance.TransientReserveBytes,
            PageFormats.ChainBytes(2048, 6, format), 1000);
        Assert.Equal(expected, allowance.MaxLayers);
    }

    [Fact]
    public void InvalidGrantsAndOverflowAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ArtAllowance(0, 0, 10, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ArtAllowance(9, 0, 10, 100));
        Assert.Throws<OverflowException>(() => new ArtAllowance(long.MaxValue, 1, 10, 100));
        Assert.Throws<OverflowException>(() => PageFormats.ChainBytes(32768, 6, PixelFormat.Rgba8));
        var allowance = new ArtAllowance(1000, 1000, 10, 1000, 6);
        Assert.Equal(ArtFallbackReason.LayerLimit, allowance.Plan(7, 6, 0).Reason);
        Assert.Equal(256, new ArtAllowance(1000, 1000, 1, 1000).MaxLayers);
    }

    [Fact]
    public void RecorderDoesNotAllocatePerFrame()
    {
        // Warm the whole measured path, then require one of a bounded number of identical batches to allocate nothing:
        // a real per-frame allocation makes every batch positive (same pattern as the allocation-test flake fixes).
        var demand = new ArtDemand(100);
        RunFrames(demand, 1000);
        long best = long.MaxValue;
        for (int attempt = 0; attempt < 40 && best != 0; attempt++)
        {
            long start = GC.GetAllocatedBytesForCurrentThread();
            RunFrames(demand, 1000);
            best = Math.Min(best, GC.GetAllocatedBytesForCurrentThread() - start);
        }
        Assert.Equal(0, best);
    }

    private static void RunFrames(ArtDemand demand, int frames)
    {
        for (int f = 0; f < frames; f++) { demand.BeginFrame(); for (int p = 0; p < 100; p++) demand.Touch(p); }
    }
}
