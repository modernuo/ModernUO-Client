using Uo.Render;
using Xunit;
using Xunit.Abstractions;

namespace ClassicUO.UnitTests.Renderer;

public sealed class TieOrderWorkCountTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(32768, 64, 512)]
    [InlineData(131072, 256, 1024)]
    [InlineData(524288, 1024, 2048)]
    public void SyntheticCachedRunsReportWorkAndSurviveResidencyPermutation(int scenery, int chunks, int dynamics)
    {
        var runs = new TiePrimitive[chunks][];
        int perChunk = scenery / chunks;
        for (int c = 0; c < chunks; c++)
        {
            runs[c] = new TiePrimitive[perChunk];
            for (int i = 0; i < perChunk; i++)
                runs[c][i] = new((uint)(c * perChunk + i), 20127, c * 8, i,
                    new(LegacyTieStage.MeshStatics, c % 32, c / 32, i), (uint)(c * perChunk + i + 1));
        }
        var live = new TiePrimitive[dynamics];
        for (int i = 0; i < live.Length; i++)
            live[i] = new((uint)(scenery + i), 20127, 95 + i, i,
                new(LegacyTieStage.Statics, 0, 0, i), (uint)(scenery + i + 1));
        var merge = new TieOrderMerge();
        merge.Begin();
        foreach (var run in runs) merge.AddRun(run);
        merge.AddRun(live); merge.Build();
        Assert.Equal(scenery + dynamics, merge.Count);
        var baseline = merge.Draws.ToArray();
        long first = merge.Comparisons;
        merge.Begin(); merge.AddRun(live);
        for (int c = chunks - 1; c >= 0; c--) merge.AddRun(runs[c]);
        merge.Build();
        Assert.True(merge.Draws.SequenceEqual(baseline));
        output.WriteLine($"synthetic=true scenery={scenery} chunks={chunks} dynamics={dynamics} emitted={merge.Count} comparisons={first} permuted_comparisons={merge.Comparisons} timing=not_measured");
    }
}
