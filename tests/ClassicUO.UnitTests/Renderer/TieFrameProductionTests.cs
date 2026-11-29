using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ClassicUO.UnitTests.TestSupport;
using Uo.Render;
using Xunit;
using Xunit.Abstractions;

namespace ClassicUO.UnitTests.Renderer;

[Collection(nameof(ClassicUO.UnitTests.Game.Scenes.DepthModelSwitchCollection))]
public sealed class TieFrameProductionTests(ITestOutputHelper output)
{
    private delegate void Build(ref global::Uo.Render.Renderer.FrameInput frame);
    private sealed class Source : ILegacyTieSource
    {
        public long Version = 1;
        public bool Available = true;
        public long Revision(int x, int y) => Version;
        public bool TryKey(in BakedTieData data, uint objectKey, out LegacyTieKey key)
        { key = new(2, data.TileX >> 3, data.TileY >> 3, 9 - data.Ordinal); return data.Present && Available; }
    }

    [Fact]
    public unsafe void ProductionFrameCachesSceneryAndMergesDynamicAlphaWithoutAllocations()
    {
        var previous = BakeJob.Pack;
        try
        {
            var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet));
            var chunks = new ChunkStore(pack, null, 256);
            chunks.SetTieMetadataEnabled(true);
            var sprites = new SpriteInstance[10];
            var facts = new BakedTieData[10];
            for (int i = 0; i < 10; i++)
            {
                sprites[i] = new SpriteInstance { Whf = 88u | 88u << 12, Depth = BakeJob.DepthKeyD(20127, 95, i) };
                facts[i] = new(20127, 95, 105, i, i);
            }
            chunks.InjectDebugChunk(sprites, 10, facts);
            byte* mapped = stackalloc byte[4096]; uint offset = 0;
            Assert.Equal(1, chunks.StageUploads(mapped, ref offset, 4096, 1));
            Assert.True(chunks.SetTieMetadataEnabled(true));
            var world = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
            void Set(string name, object value) => typeof(WorldRenderer).GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(world, value);
            Set("Chunks", chunks); Set("_dynamic", new SpriteInstance[4]); Set("_dynFirst", 100u);
            Set("_table", new ChunkDraw[] { new() { First = 0, Prefix = 0 } });
            Set("_chunkCount", 1); Set("_instances", 10); Set("_dynCount", 2);
            Set("_trans", new uint[] { 101, 100 }); Set("_transCount", 2); Set("_transRuns", new TransRun[4]);
            Set("_tieDynamics", Array.Empty<TiePrimitive>()); Set("_tieFrame", Array.Empty<TieDraw>());
            var source = new Source(); world.LegacyTieSource = source; world.ExplicitTieOrder = true;
            world.DynamicBuffer[0] = new SpriteInstance { Depth = TieDepth.Encode(20127, 96, 9, true), Light = 77 };
            world.DynamicBuffer[1] = new SpriteInstance { Depth = TieDepth.Encode(20128, 96, 10, true), Light = 77 };
            world.DynamicTieBuffer[0] = new(0, 20127, 96, 9, new(3, 12, 12, 9), 1001);
            world.DynamicTieBuffer[1] = new(1, 20128, 96, 10, new(3, 12, 12, 10), 1002);
            var frame = new global::Uo.Render.Renderer.FrameInput { Uniforms = new() { CamDepth = TieDepth.Encode(20127, 0, 0, true) }, TransRuns = new TransRun[4] };
            var build = typeof(WorldRenderer).GetMethod("BuildExplicitTieFrame", BindingFlags.NonPublic | BindingFlags.Instance)!.CreateDelegate<Build>(world);
            void Frame() { frame.StreamOnly = false; build(ref frame); }
            Frame();
            Assert.Equal(12, frame.TieOpaqueCount); Assert.Equal(2, frame.TieAlphaCount);
            Assert.Equal(9u, frame.TieDraws[0].Instance); Assert.Equal(0u, frame.TieDraws[9].Instance);
            Assert.Equal(100u, frame.TieDraws[12].Instance); Assert.Equal(101u, frame.TieDraws[13].Instance);
            Assert.Equal(1, world.TieSceneryRebuilds);
            for (int i = 0; i < 20; i++) Frame();
            Assert.Equal(1, world.TieSceneryRebuilds);
            AllocationAssert.Zero(Frame);
            world.SetTieFrameKey(0, new(LegacyTieStage.Transparent, 0, 0, 0));
            Frame();
            Assert.Equal(0u, frame.TieDraws[frame.TieOpaqueCount - 1].Instance);
            Assert.Equal(1, world.TieSceneryRebuilds);
            AllocationAssert.Zero(Frame);
            world.ClearTieFrameKeys(); Frame();
            Assert.Equal(101u, frame.TieDraws[frame.TieOpaqueCount - 1].Instance);
            Assert.Equal(1, world.TieSceneryRebuilds);
            source.Version++; Frame(); Assert.Equal(2, world.TieSceneryRebuilds);
            world.DynamicTieBuffer[1] = world.DynamicTieBuffer[1] with { Primary = 20127 + TieDepth.HalfRange };
            Frame(); Assert.True(world.TieOutOfDomain > 0);
            Assert.True(frame.StreamOnly);
            Assert.Equal(0u, frame.TieDraws.Take(frame.TieOpaqueCount).Single(x => x.Instance == 101).Order);
            world.DynamicTieBuffer[1] = world.DynamicTieBuffer[1] with { Primary = 20128 };
            source.Available = false; source.Version++; Frame();
            Assert.True(frame.StreamOnly); Assert.Equal(10, world.TieFrameMissingReference);
            Frame(); Assert.True(frame.StreamOnly); Assert.Equal(10, world.TieFrameMissingReference);
            source.Available = true; source.Version++; Frame(); Assert.False(frame.StreamOnly);
            output.WriteLine($"N=12 cached_chunks=1 dynamic=2 emitted_alpha=2 merge_comparisons={world.TieMergeComparisons}; no timing measured");
            output.WriteLine($"BakedTieData={Marshal.SizeOf<BakedTieData>()} TiePrimitive={Marshal.SizeOf<TiePrimitive>()} TieDraw={Marshal.SizeOf<TieDraw>()} LegacyTieKey={Marshal.SizeOf<LegacyTieKey>()} bytes");
        }
        finally { BakeJob.Pack = previous; }
    }

#if CUO_DEVTOOLS
    [Fact]
    public void IndependentCheckerFindsTheWrapAndDeliberatelyReversedExplicitWinner()
    {
        TiePrimitive[] primitives = [
            new(1, 20128, 95, 6, new(3, 11, 13, 63), 1, BakeJob.DepthKeyD(20128, 95, 6), 0),
            new(2, 20128, 96, 7, new(3, 12, 13, 0), 2, BakeJob.DepthKeyD(20128, 96, 7), 1)];
        TieDraw[] draws = [new(1, 20128, 1, 1), new(2, 20128, 2, 2)];
        Assert.Equal(1, Uo.Render.Diagnostics.TieOrderCheck.Compare(primitives, draws, false));
        Assert.Equal(0, Uo.Render.Diagnostics.TieOrderCheck.Compare(primitives, draws, true));
        (draws[0], draws[1]) = (draws[0] with { Order = 2 }, draws[1] with { Order = 1 });
        Assert.Equal(1, Uo.Render.Diagnostics.TieOrderCheck.Compare(primitives, draws, true));
    }
#endif
}
