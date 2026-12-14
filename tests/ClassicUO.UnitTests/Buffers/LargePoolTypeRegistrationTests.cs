using System;
using System.Reflection;
using ClassicUO.Assets;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using Uo.Buffers;
using Uo.Render;
using Xunit;
using Xunit.Abstractions;

namespace ClassicUO.UnitTests.Buffers;

public class LargePoolTypeRegistrationTests(ITestOutputHelper output)
{
    // Include growable ref collections and optional measurement paths in the same session.
    // Poc's ChunkDraw arrays use new; bounded int/ushort/sbyte/Chunk/Wall consumers stay small.
    // float: land_surface_clip's dynamic land anchors (one per dynamic instance, 131072 in the world renderer).
    // EffectOrderPiece: effect_mobile_order's strips (52 B: past 64 KiB at ~1260 strips, a crowd).
    // LegacyItemCache.Entry (80 B, ~820 items in one chunk) and LegacyItemRuns.Run (32 B, 2048 runs in a dense frame).
    private static Type[] ProductionTypes() =>
    [
        typeof(byte), typeof(uint), typeof(char), typeof(ulong), typeof(GameObject),
        typeof(LightSearchMeasure).GetNestedType("Search", BindingFlags.NonPublic)!,
        typeof(GpuItemCache.Entry), typeof(SpriteInstance),
        typeof(WebLinkRect), typeof(HTMLDataInfo), typeof(Multi),
        typeof(float), typeof(EffectOrderPiece), typeof(LegacyItemCache.Entry), typeof(LegacyItemRuns.Run)
    ];

#if CUO_DEVTOOLS
    // CUO_DEVTOOLS checkers whose buffers grow past 64 KiB: they register too, and must not push a production type out.
    private static Type[] CheckerTypes() =>
    [
        typeof(ClassicUO.Game.DynamicSprite),
        typeof(LegacyChunkItemChecker).GetNestedType("Expected", BindingFlags.NonPublic)!,
        typeof(ClassicUO.Replay.ReplayInputDigestWriter).GetNestedType("EntityRecord", BindingFlags.NonPublic)!,
        typeof(ClassicUO.Renderer.UltimaBatcher2D).Assembly.GetType("ClassicUO.Renderer.LandQuadReference+Snapshot", throwOnError: true)!
    ];
#endif

    private static Type[] EligibleTypes() =>
#if CUO_DEVTOOLS
        [.. ProductionTypes(), .. CheckerTypes()];
#else
        ProductionTypes();
#endif

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_poc_element_type_remains_pooled_regardless_of_registration_order(bool reverse)
    {
        using var pool = new IsolatedLargePool();
        Type[] types = EligibleTypes();
        Assert.True(types.Length <= LargeBufferPool.MaxTypes, $"{types.Length} eligible types over the {LargeBufferPool.MaxTypes}-type budget");
        if (reverse) Array.Reverse(types);
        foreach (Type type in types)
        {
            output.WriteLine($"{type.FullName}: {IsolatedLargePool.SizeOf(type)} bytes/element");
            pool.RoundTrip(type);
        }

        Assert.Equal(types.Length, pool.Counter(nameof(LargeBufferPool.Hits)));
        Assert.Equal(types.Length, pool.Counter(nameof(LargeBufferPool.Misses)));
        Assert.Equal(0, pool.Counter(nameof(LargeBufferPool.Dropped)));
        Assert.Equal(0, pool.Counter(nameof(LargeBufferPool.Evicted)));
        Assert.Equal(0, pool.Counter(nameof(LargeBufferPool.OutstandingBytes)));
        Assert.Equal(0, pool.RefusedTypes);
        Assert.True(pool.RetainedBytes > (long)types.Length * BufferPool.SmallMaxBytes);
        output.WriteLine($"Retained payload for one array per type: {pool.RetainedBytes} bytes");
    }

    [Fact]
    public void Fresh_pool_retains_the_budgeted_element_types_and_drops_the_next()
    {
        using var pool = new IsolatedLargePool();
        var warnings = new System.Collections.Generic.List<string>();
        pool.CaptureWarnings(warnings);
        // Test-only wrappers spend registrations only in this isolated assembly: Probe<byte>, Probe<Probe<byte>>, ...
        int budget = LargeBufferPool.MaxTypes;
        Type argument = typeof(byte);
        for (int i = 0; i < budget; i++)
            pool.RoundTrip(argument = typeof(Probe<>).MakeGenericType(argument));

        Assert.Empty(warnings);
        Assert.Equal(0, pool.RefusedTypes);
        pool.RoundTrip(typeof(Guid), retained: false);
        pool.RoundTrip(typeof(Guid), retained: false);
        // one warning naming the refused type, however often it rents
        Assert.Equal(1, pool.RefusedTypes);
        Assert.Single(warnings);
        Assert.Contains(typeof(Guid).FullName!, warnings[0]);
        Assert.Equal(budget, pool.Counter(nameof(LargeBufferPool.Hits)));
        Assert.Equal(budget + 4, pool.Counter(nameof(LargeBufferPool.Misses)));
        Assert.Equal(4, pool.Counter(nameof(LargeBufferPool.Dropped)));
        Assert.Equal(0, pool.Counter(nameof(LargeBufferPool.Evicted)));
        Assert.Equal(0, pool.Counter(nameof(LargeBufferPool.OutstandingBytes)));
    }

    private struct Probe<T> { }
}
