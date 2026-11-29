using Uo.Render;
using ClassicUO.UnitTests.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace ClassicUO.UnitTests.Renderer;

public sealed class ExplicitTieOrderTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1920, 1080, 1f)]
    [InlineData(1920, 1080, 2.5f)]
    [InlineData(3840, 2160, 1f)]
    [InlineData(3840, 2160, 2.5f)]
    [InlineData(7680, 4320, 1f)]
    [InlineData(7680, 4320, 2.5f)]
    public void PrimaryStepsRemainDistinctAcrossTheBroadWalkSquare(int width, int height, float zoom)
    {
        int half = (int)(System.Math.Max(width / 44.0 + 1, height / 44.0 + 1) * zoom);
        int camera = 1432727;
        foreach (int relative in new[] { -2 * half * 100 - 10000, 0, 2 * half * 100 + 10000,
                     -TieDepth.HalfRange + 2, TieDepth.HalfRange - 2 })
        {
            Assert.True(TieDepth.TryProject(camera + relative, camera, out float z));
            Assert.True(TieDepth.TryProject(camera + relative + 1, camera, out float nearer));
            Assert.True(nearer < z);
            Assert.InRange(z, float.Epsilon, 1f - float.Epsilon);
        }
        Assert.False(TieDepth.TryProject(camera + TieDepth.HalfRange, camera, out _));
        Assert.False(TieDepth.TryProject(camera - TieDepth.HalfRange, camera, out _));
        Assert.False(TieDepth.TryProject(int.MaxValue, int.MinValue, out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FullXAndOrdinalAreSeparateFromPrimary(bool enabled)
    {
        for (int x = 7; x <= 256; x++)
        for (int rank = 0; rank <= 12; rank++)
        {
            uint key = TieDepth.Encode(20128, x, rank, enabled);
            Assert.Equal(enabled ? unchecked((uint)(20128 ^ int.MinValue)) : BakeJob.DepthKeyD(20128, x, rank), key);
            Assert.Equal(20128, TieDepth.Primary(key, enabled));
            Assert.Equal(enabled ? key : key == 0 ? 0 : key - 1, TieDepth.Shadow(key, enabled));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SavedSwitchDefaultsOffAndRoundTrips(bool enabled)
    {
        Assert.False(new ClassicUO.Configuration.Settings().GpuTieOrderExplicit);
        var context = ClassicUO.Configuration.SettingsJsonContext.RealDefault.Settings;
        var value = System.Text.Json.JsonSerializer.Deserialize("{\"gpu_tie_order_explicit\":" + enabled.ToString().ToLowerInvariant() + "}", context);
        Assert.Equal(enabled, value.GpuTieOrderExplicit);
        string json = System.Text.Json.JsonSerializer.Serialize(value, context);
        Assert.Contains("gpu_tie_order_explicit", json);
        Assert.Equal(enabled, System.Text.Json.JsonSerializer.Deserialize(json, context).GpuTieOrderExplicit);
    }

    [Theory]
    [InlineData(false, false, false, "SDL_GPU_COMPAREOP_LESS")]
    [InlineData(true, false, false, "SDL_GPU_COMPAREOP_LESS")]
    [InlineData(true, true, false, "SDL_GPU_COMPAREOP_LESS_OR_EQUAL")]
    [InlineData(false, false, true, "SDL_GPU_COMPAREOP_LESS_OR_EQUAL")]
    [InlineData(true, false, true, "SDL_GPU_COMPAREOP_LESS_OR_EQUAL")]
    public void ProductionPipelineUsesInclusiveDepthForExplicitOpaqueAndAlpha(bool alpha, bool effect, bool enabled, string expected)
    {
        var method = typeof(global::Uo.Render.Renderer).GetMethod("DepthComparison", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        Assert.Equal(expected, method.Invoke(null, [alpha, effect, enabled])!.ToString());
    }

    [Fact]
    public void MeshBucketStageAndChunkBandsPrecedeFullX()
    {
        // Runtime mesh indices can reverse X; chunk-Y bands are visited before the next local X.
        Assert.True(new LegacyTieKey(2, 11, 10, 9).CompareTo(new LegacyTieKey(2, 11, 10, 3)) > 0);
        Assert.True(new LegacyTieKey(2, 11, 11, 0).CompareTo(new LegacyTieKey(2, 11, 10, 999)) > 0);
        Assert.True(new LegacyTieKey(3, 0, 0, 0).CompareTo(new LegacyTieKey(2, 999, 999, 999)) > 0);
    }

    [Fact]
    public void CachedSceneryRunsMergeWithDynamicsWithoutSteadyAllocations()
    {
        var merge = new TieOrderMerge();
        var a = new TiePrimitive[1024];
        var b = new TiePrimitive[1024];
        var dynamic = new TiePrimitive[64];
        for (int i = 0; i < a.Length; i++)
        {
            a[i] = new((uint)i, 20128, 95, i, new(2, 11, 12, i), 1);
            b[i] = new((uint)(i + 1024), 20128, 96, i, new(2, 12, 11, i), 2);
        }
        for (int i = 0; i < dynamic.Length; i++) dynamic[i] = new((uint)(2048 + i), 20128, 96, i, new(3, 0, 0, i), 3);
        void Frame()
        {
            merge.Begin(); merge.AddRun(a); merge.AddRun(b); merge.AddRun(dynamic); merge.Build();
        }
        Frame();
        Assert.Equal(2112, merge.Count);
        Assert.Equal(2111u, merge.Primitives[^1].Instance);
        Assert.Equal(2112u, merge.Draws[^1].Order);
        output.WriteLine($"N={merge.Count}; cached runs=3; comparisons={merge.Comparisons}; emitted={merge.Count}; no timing measured");
        AllocationAssert.Zero(Frame);
    }

    [Fact]
    public void AlphaComparesOpaqueWinnerAndShadowsCannotWinOwnBodyTies()
    {
        var winner = new TieDraw(8, 20000, 100, 23);
        Assert.False(TieDepth.AcceptAlpha(20000, 99, 24, false, false, in winner));
        Assert.True(TieDepth.AcceptAlpha(20000, 101, 24, false, false, in winner));
        Assert.True(TieDepth.AcceptAlpha(20001, 1, 23, true, false, in winner));
        Assert.False(TieDepth.AcceptAlpha(20000, 101, 23, true, true, in winner));
        Assert.True(TieDepth.AcceptAlpha(20000, 1, 24, true, false, in winner));
        Assert.False(TieDepth.AcceptAlpha(19999, 999, 24, true, false, in winner));
    }
}
