using ClassicUO.Game;
using ClassicUO.UnitTests.TestSupport;
using Xunit;

namespace ClassicUO.UnitTests.Ecs;

[Collection("CachePool")]
public class MobileFrameCacheRetentionTests
{
    [Fact]
    public void Pool_Retains_512_Caches_And_Warmed_Rent_Return_Allocates_Nothing()
    {
        var drained = new List<MobileFrameCache>();
        try
        {
            // Drain any existing pool before returning an independently sized burst.
            for (int i = 0; i < 513; i++) drained.Add(MobileFrameCache.Rent());
            int kept = 0;
            long drops = MobileFrameCache.PoolDropped;
            foreach (var cache in drained)
                if (MobileFrameCache.Return(cache)) kept++;
            Assert.Equal(512, MobileFrameCache.PoolMax);
            Assert.Equal(512, kept);
            Assert.Equal(1, MobileFrameCache.PoolDropped - drops);
            Assert.Equal(512, MobileFrameCache.PoolCount);
            Assert.True(MobileFrameCache.EstimatedRetainedArrayBytes > 0);
            AllocationAssert.Zero(() => MobileFrameCache.Return(MobileFrameCache.Rent()), operationsPerBatch: 100);
        }
        finally
        {
            // Leave no test-owned cache pooled.
            while (MobileFrameCache.PoolCount != 0) MobileFrameCache.Rent();
        }
    }

    [Fact]
    public void Retained_Byte_Estimate_Accounts_For_Grown_Backing_Arrays()
    {
        var drained = new List<MobileFrameCache>();
        while (MobileFrameCache.PoolCount != 0) drained.Add(MobileFrameCache.Rent());
        try
        {
            var cache = MobileFrameCache.Rent();
            MobileFrameCache.Return(cache);
            long before = MobileFrameCache.EstimatedRetainedArrayBytes;
            cache = MobileFrameCache.Rent();
            cache.EnsureCapacity(16);
            cache.EnsureLegacyCapacity(4);
            MobileFrameCache.Return(cache);
            Assert.True(MobileFrameCache.EstimatedRetainedArrayBytes > before);
        }
        finally
        {
            while (MobileFrameCache.PoolCount != 0) MobileFrameCache.Rent();
            foreach (var cache in drained) MobileFrameCache.Return(cache);
        }
    }
}
