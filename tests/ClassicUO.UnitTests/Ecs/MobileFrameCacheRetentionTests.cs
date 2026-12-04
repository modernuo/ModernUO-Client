using System.Text.Json;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.UnitTests.TestSupport;
using Xunit;

namespace ClassicUO.UnitTests.Ecs;

[Collection("CachePool")]
public class MobileFrameCacheRetentionTests
{
    [Theory]
    [InlineData(false, 32)]
    [InlineData(true, 128)]
    public void Switch_Retains_Bounded_Caches_And_Warmed_Rent_Return_Allocates_Nothing(bool enabled, int limit)
    {
        bool old = Settings.GlobalSettings.MobileFrameCache128;
        var drained = new List<MobileFrameCache>();
        try
        {
            Settings.GlobalSettings.MobileFrameCache128 = enabled;
            // Drain any existing pool before returning an independently sized burst.
            for (int i = 0; i < 129; i++) drained.Add(MobileFrameCache.Rent());
            int kept = 0;
            long drops = MobileFrameCache.PoolDropped;
            foreach (var cache in drained)
                if (MobileFrameCache.Return(cache)) kept++;
            Assert.Equal(limit, kept);
            Assert.Equal(129 - limit, MobileFrameCache.PoolDropped - drops);
            Assert.Equal(limit, MobileFrameCache.PoolCount);
            Assert.True(MobileFrameCache.EstimatedRetainedArrayBytes > 0);
            AllocationAssert.Zero(() => MobileFrameCache.Return(MobileFrameCache.Rent()), operationsPerBatch: 100);
        }
        finally
        {
            // Leave no test-owned cache pooled, then restore the setting.
            while (MobileFrameCache.PoolCount != 0) MobileFrameCache.Rent();
            Settings.GlobalSettings.MobileFrameCache128 = old;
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

    [Fact]
    public void Switching_Back_To_32_Trims_Excess_On_The_Next_Use()
    {
        bool old = Settings.GlobalSettings.MobileFrameCache128;
        try
        {
            Settings.GlobalSettings.MobileFrameCache128 = true;
            var caches = new MobileFrameCache[128];
            for (int i = 0; i < caches.Length; i++) caches[i] = MobileFrameCache.Rent();
            foreach (var cache in caches) MobileFrameCache.Return(cache);
            Assert.Equal(128, MobileFrameCache.PoolCount);
            Settings.GlobalSettings.MobileFrameCache128 = false;
            long drops = MobileFrameCache.PoolDropped;
            var rented = MobileFrameCache.Rent();
            Assert.Equal(31, MobileFrameCache.PoolCount);
            Assert.Equal(96, MobileFrameCache.PoolDropped - drops);
            MobileFrameCache.Return(rented);
            Assert.Equal(32, MobileFrameCache.PoolCount);
        }
        finally
        {
            while (MobileFrameCache.PoolCount != 0) MobileFrameCache.Rent();
            Settings.GlobalSettings.MobileFrameCache128 = old;
        }
    }

    [Fact]
    public void Setting_Defaults_Off_And_Json_Opt_In_Roundtrips()
    {
        Assert.False(new Settings().MobileFrameCache128);
        Assert.False(JsonSerializer.Deserialize("{}", SettingsJsonContext.RealDefault.Settings).MobileFrameCache128);
        var settings = JsonSerializer.Deserialize("{\"mobile_frame_cache_128\":true}", SettingsJsonContext.RealDefault.Settings);
        Assert.True(settings.MobileFrameCache128);
        Assert.True(JsonSerializer.Deserialize(JsonSerializer.Serialize(settings, SettingsJsonContext.RealDefault.Settings), SettingsJsonContext.RealDefault.Settings).MobileFrameCache128);
    }
}
