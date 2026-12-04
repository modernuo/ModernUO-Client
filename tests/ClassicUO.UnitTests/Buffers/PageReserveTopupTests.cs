using System.Text.Json;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.UnitTests.TestSupport;
using Uo.Buffers;
using Xunit;

namespace ClassicUO.UnitTests.Buffers;

[Collection(nameof(LargeBufferPoolCollection))]
public class PageReserveTopupTests
{
    [Fact]
    public void Prefill_Does_Not_Count_As_Demand_And_Balances_Accounting()
    {
        LargeBufferPool.ResetForTesting();
        try
        {
            var borrowed = LargeBufferPool.Rent<byte>(1 << 20, LargeUse.Page);
            var before = LargeBufferPool.StatsOf(LargeUse.Page);
            var classesBefore = new List<(long Bytes, long Hits, long Misses)>();
            LargeBufferPool.CopyClassCounters(classesBefore);
            Assert.Equal(5, LargeBufferPool.Prefill<byte>(1 << 20, 5, LargeUse.Page));
            var after = LargeBufferPool.StatsOf(LargeUse.Page);
            Assert.Equal(1, LargeBufferPool.Rents);
            Assert.Equal(1, LargeBufferPool.Misses);
            Assert.Equal(before.Rents, after.Rents);
            Assert.Equal(before.Misses, after.Misses);
            Assert.Equal(before.OutCount, after.OutCount);
            Assert.Equal(before.OutBytes, after.OutBytes);
            Assert.Equal(1L << 20, LargeBufferPool.OutstandingBytes);
            Assert.Equal(6L << 20, LargeBufferPool.AllocatedBytes);
            Assert.Equal(6L << 20, after.AllocatedBytes);
            Assert.Equal(5L << 20, after.FreeBytes);
            Assert.Equal(5, LargeBufferPool.Prefilled);
            Assert.Contains(" prefilled=5", PoolStats.Format());
            var classesAfter = new List<(long Bytes, long Hits, long Misses)>();
            LargeBufferPool.CopyClassCounters(classesAfter);
            Assert.Equal(classesBefore, classesAfter);
            LargeBufferPool.Return(borrowed, LargeUse.Page);
            Assert.Equal(0, LargeBufferPool.OutstandingBytes);
            Assert.Equal(0, LargeBufferPool.StatsOf(LargeUse.Page).OutCount);
        }
        finally { LargeBufferPool.ResetForTesting(); }
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 6)]
    public void Login_Warmup_Tops_Up_Once_Per_Login(bool enabled, int expected)
    {
        bool old = Settings.GlobalSettings.PageReserveTopup;
        var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        var fields = new[] { "_collectArmed", "_collectDeadline", "_worldFrames", "<CollectPending>k__BackingField" }
            .Select(name => typeof(ClassicUO.Game.Map.MapWarmup).GetField(name, flags)!).ToArray();
        var saved = fields.Select(field => field.GetValue(null)).ToArray();
        LargeBufferPool.ResetForTesting();
        try
        {
            Settings.GlobalSettings.PageReserveTopup = enabled;
            var world = new World();
            ClassicUO.Game.Map.MapWarmup.OnMapCreated(world);
            Assert.True(world.WarmupDone);
            Assert.Equal(expected, LargeBufferPool.StatsOf(LargeUse.Page).FreeCount);
            if (enabled)
            {
                var borrowed = BufferPool.RentShared<byte>(1 << 20, LargeUse.Page);
                ClassicUO.Game.Map.MapWarmup.OnMapCreated(world);
                Assert.Equal(5, LargeBufferPool.StatsOf(LargeUse.Page).FreeCount);
                world.WarmupDone = false; // World.Clear re-arms the next login.
                ClassicUO.Game.Map.MapWarmup.OnMapCreated(world);
                Assert.Equal(6, LargeBufferPool.StatsOf(LargeUse.Page).FreeCount);
                BufferPool.ReturnShared(borrowed, LargeUse.Page);
            }
        }
        finally
        {
            for (int i = 0; i < fields.Length; i++) fields[i].SetValue(null, saved[i]);
            Settings.GlobalSettings.PageReserveTopup = old;
            LargeBufferPool.ResetForTesting();
        }
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 6)]
    public void Switch_Tops_Up_Existing_Page_Reserve_Without_Changing_Caps(bool enabled, int expected)
    {
        bool old = Settings.GlobalSettings.PageReserveTopup;
        LargeBufferPool.ResetForTesting();
        try
        {
            Settings.GlobalSettings.PageReserveTopup = enabled;
            byte[] first = BufferPool.RentShared<byte>(1 << 20, LargeUse.Page);
            BufferPool.ReturnShared(first, LargeUse.Page);
            var before = LargeBufferPool.StatsOf(LargeUse.Page);
            LargePoolCaps.TopUpPageReserve();
            var after = LargeBufferPool.StatsOf(LargeUse.Page);
            Assert.Equal(expected, after.FreeCount);
            Assert.Equal((long)expected << 20, after.FreeBytes);
            Assert.Equal(before.CapBytes, after.CapBytes);
            Assert.Equal(before.CapCount, after.CapCount);
            Assert.Equal(0, after.OutCount);
            Assert.Equal(before.Evicted, after.Evicted);
            // Already full (or disabled): another top-up allocates nothing.
            AllocationAssert.Zero(LargePoolCaps.TopUpPageReserve);
            var rented = new byte[expected][];
            long misses = LargeBufferPool.Misses;
            AllocationAssert.Zero(() =>
            {
                for (int i = 0; i < rented.Length; i++) rented[i] = BufferPool.RentShared<byte>(1 << 20, LargeUse.Page);
                for (int i = 0; i < rented.Length; i++) BufferPool.ReturnShared(rented[i], LargeUse.Page);
            });
            Assert.Equal(misses, LargeBufferPool.Misses);
            Assert.Contains(first, rented);
        }
        finally
        {
            Settings.GlobalSettings.PageReserveTopup = old;
            LargeBufferPool.ResetForTesting();
        }
    }

    [Theory]
    [InlineData(0, 6, 0)]
    [InlineData(2 << 20, 6, 2)]
    [InlineData(6 << 20, 2, 2)]
    public void Topup_Respects_Current_Byte_And_Count_Caps(long bytes, int count, int expected)
    {
        bool old = Settings.GlobalSettings.PageReserveTopup;
        LargeBufferPool.ResetForTesting();
        try
        {
            Settings.GlobalSettings.PageReserveTopup = true;
            LargeBufferPool.SetCaps(LargeUse.Page, bytes, count);
            LargePoolCaps.TopUpPageReserve();
            Assert.Equal(expected, LargeBufferPool.StatsOf(LargeUse.Page).FreeCount);
            Assert.Equal(0, LargeBufferPool.StatsOf(LargeUse.Page).Evicted);
        }
        finally { Settings.GlobalSettings.PageReserveTopup = old; LargeBufferPool.ResetForTesting(); }
    }

    [Fact]
    public void Topup_Does_Not_Evict_Existing_Page_Buffers_Of_Other_Sizes()
    {
        bool old = Settings.GlobalSettings.PageReserveTopup;
        LargeBufferPool.ResetForTesting();
        try
        {
            Settings.GlobalSettings.PageReserveTopup = true;
            var other = BufferPool.RentShared<byte>(2 << 20, LargeUse.Page);
            BufferPool.ReturnShared(other, LargeUse.Page);
            LargePoolCaps.TopUpPageReserve();
            Assert.Equal(6L << 20, LargeBufferPool.StatsOf(LargeUse.Page).FreeBytes);
            Assert.Equal(5, LargeBufferPool.StatsOf(LargeUse.Page).FreeCount);
            Assert.Equal(0, LargeBufferPool.StatsOf(LargeUse.Page).Evicted);
            var retained = BufferPool.RentShared<byte>(2 << 20, LargeUse.Page);
            Assert.Same(other, retained);
            BufferPool.ReturnShared(retained, LargeUse.Page);
        }
        finally { Settings.GlobalSettings.PageReserveTopup = old; LargeBufferPool.ResetForTesting(); }
    }

    [Fact]
    public void Page_Setting_Defaults_Off_And_Json_Opt_In_Roundtrips()
    {
        Assert.False(new Settings().PageReserveTopup);
        Assert.False(JsonSerializer.Deserialize("{}", SettingsJsonContext.RealDefault.Settings).PageReserveTopup);
        var settings = JsonSerializer.Deserialize("{\"page_reserve_topup\":true}", SettingsJsonContext.RealDefault.Settings);
        Assert.True(settings.PageReserveTopup);
        Assert.True(JsonSerializer.Deserialize(JsonSerializer.Serialize(settings, SettingsJsonContext.RealDefault.Settings), SettingsJsonContext.RealDefault.Settings).PageReserveTopup);
    }
}
