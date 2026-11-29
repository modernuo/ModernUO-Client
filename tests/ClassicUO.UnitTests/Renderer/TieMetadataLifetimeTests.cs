using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ClassicUO.Configuration;
using ClassicUO.Game.Scenes;
using ClassicUO.UnitTests.TestSupport;
using Uo.Pack;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection(nameof(ClassicUO.UnitTests.Game.Scenes.DepthModelSwitchCollection))]
public sealed class TieMetadataLifetimeTests
{
    static object Field(object obj, string name) => obj.GetType().GetField(name,
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(obj);
    static void Set(object obj, string name, object value) => obj.GetType().GetField(name,
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(obj, value);
    static bool Enable(ChunkStore chunks, bool enabled) => chunks.SetTieMetadataEnabled(enabled);

    // Restoring unconditional allocation, duplicate bookkeeping or upload version writes must fail this test.
    [Fact]
    public unsafe void OffRealBakesAndNineFreshUploadsAllocateZeroAndRetainNoTieMetadata()
    {
        var previous = BakeJob.Pack;
        try
        {
            var (pack, region) = Fixture();
            ChunkStore chunks = null;
            BakeJob[] jobs = new BakeJob[9];
            void Setup()
            {
                chunks = Store(pack, region);
                QueueBakes(chunks, jobs, 1);
            }
            void Upload()
            {
                byte* mapped = stackalloc byte[4096];
                for (int i = 0; i < jobs.Length; i++)
                {
                    jobs[i].Run();
                    chunks.OnBaked(jobs[i]);
                    uint offset = 0;
                    if (chunks.StageUploads(mapped, ref offset, 4096, 1) != 1)
                        throw new InvalidOperationException("Expected one real bake upload");
                }
            }
            // Fresh stores in EVERY sample prevent settlement from warming away uploads 1/4/8's dictionary growth.
            AllocationAssert.Zero(Upload, perCallSetup: Setup);
            Assert.Null(Field(chunks, "_cpuTie"));
            Assert.Null(Field(chunks, "_tieVersions"));
            foreach (var job in (IEnumerable<BakeJob>)Field(chunks, "_jobPool"))
            {
                Assert.Null(job.TieData);
                Assert.Null(Field(job, "_tieMatches"));
            }
            Assert.Equal(9 * 20, chunks.Alloc.Used);
        }
        finally { BakeJob.Pack = previous; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public unsafe void ActivationRebakesEveryChunkBeforeExplicitFrameAndDeactivationReleasesFacts(bool checkerOnly)
    {
        var previous = BakeJob.Pack;
        try
        {
            var (pack, region) = Fixture();
            Set(pack, "BlocksX", 2);
            var chunks = Store(pack, region);
            var jobs = new BakeJob[2];
            QueueBakes(chunks, jobs, 1);
            byte* mapped = stackalloc byte[4096];
            for (int i = 0; i < 2; i++)
            {
                jobs[i].Run(); chunks.OnBaked(jobs[i]); uint offset = 0;
                Assert.Equal(1, chunks.StageUploads(mapped, ref offset, 4096, 1));
            }
            Assert.False(Enable(chunks, true));
            Assert.Equal(0, chunks.ActiveChunks); // old geometry cannot enter an explicit frame without full ranks
            Assert.Equal(0, chunks.Alloc.Used);
            QueueBakes(chunks, jobs, 2);
            jobs[0].Run(); chunks.OnBaked(jobs[0]);
            jobs[1].Run(); chunks.OnBaked(jobs[1]);
            uint position = 0;
            Assert.Equal(1, chunks.StageUploads(mapped, ref position, 4096, 1));
            Assert.False(Enable(chunks, true)); // one complete run must not admit a partial explicit frame
            position = 0;
            Assert.Equal(1, chunks.StageUploads(mapped, ref position, 4096, 1));
            Assert.True(Enable(chunks, true));
            foreach (uint first in new uint[] { 0, 20 })
            {
                Assert.True(chunks.TieVersion(first) > 0);
                for (uint i = 0; i < 20; i++)
                {
                    ref readonly var fact = ref chunks.TieDataAt(first + i);
                    Assert.True(fact.Present);
                    Assert.Equal(first == 0 ? 127 : 927, fact.Primary);
                    Assert.Equal((int)i, fact.Ordinal);
                    Assert.Equal(i < 11 ? (int)i : 0, fact.MatchOrdinal);
                }
            }
            var world = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
            Set(world, "Chunks", chunks);
            Assert.Equal(!checkerOnly, world.PrepareTieMetadata(!checkerOnly, checkerOnly));
            Assert.False(world.PrepareTieMetadata(false, false));
            Assert.Null(Field(chunks, "_cpuTie"));
            Assert.Null(Field(chunks, "_tieVersions"));
            Assert.Equal(-1, chunks.TieVersion(0));
            Assert.Equal(2, chunks.ActiveChunks); // switch-off preserves compatibility geometry
            foreach (var job in (IEnumerable<BakeJob>)Field(chunks, "_jobPool"))
            {
                Assert.Null(job.TieData);
                Assert.Null(Field(job, "_tieMatches"));
            }
        }
        finally { BakeJob.Pack = previous; }
    }

    [Fact]
    public unsafe void HostFrameChoosesCompatibilityUntilAllReplacementUploadsComplete()
    {
        var previous = BakeJob.Pack;
        var settings = Settings.GlobalSettings;
        var geo = DepthModel.OverrideForTests;
        var land = LandSurfaceClip.OverrideForTests;
        try
        {
            Settings.GlobalSettings = new Settings();
            DepthModel.OverrideForTests = false; LandSurfaceClip.OverrideForTests = false;
            var (pack, region) = Fixture(); Set(pack, "BlocksX", 2);
            var chunks = Store(pack, region);
            var world = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
            Set(world, "Chunks", chunks);
            var jobs = new BakeJob[2];
            QueueBakes(chunks, jobs, 1);
            byte* mapped = stackalloc byte[4096]; uint offset = 0;
            foreach (var job in jobs) { job.Run(); chunks.OnBaked(job); }
            chunks.StageUploads(mapped, ref offset, 4096, 2);
            Settings.GlobalSettings.GpuTieOrderExplicit = true;
            using (GpuDepthKey.Frame(false, world))
            {
                Assert.True(GpuDepthKey.Configured); Assert.False(GpuDepthKey.On);
                Assert.Equal(2614782u, GpuDepthKey.FromD(20127, 95, 6));
            }
            QueueBakes(chunks, jobs, 2);
            foreach (var job in jobs) { job.Run(); chunks.OnBaked(job); }
            offset = 0; chunks.StageUploads(mapped, ref offset, 4096, 1);
            using (GpuDepthKey.Frame(false, world)) Assert.False(GpuDepthKey.On);
            offset = 0; chunks.StageUploads(mapped, ref offset, 4096, 1);
            using (GpuDepthKey.Frame(false, world))
            {
                Assert.True(GpuDepthKey.On);
                Assert.Equal(0x80004E9Fu, GpuDepthKey.FromD(20127, 95, 6));
                // Warm real client-side metadata and verify deactivation clears WorldRenderer's copy too.
                Set(world, "_dynamic", new SpriteInstance[2]);
                Assert.Equal(2, world.DynamicTieBuffer.Length);
            }
            Settings.GlobalSettings.GpuTieOrderExplicit = false;
            using (GpuDepthKey.Frame(false, world)) Assert.False(GpuDepthKey.On);
            Assert.Null(Field(world, "_dynamicTie"));
            Assert.Null(Field(chunks, "_cpuTie"));
        }
        finally
        {
            BakeJob.Pack = previous; Settings.GlobalSettings = settings;
            DepthModel.OverrideForTests = geo; LandSurfaceClip.OverrideForTests = land;
        }
    }

    [Fact]
    public unsafe void DeactivationReleasesCompletedJobsAndDiscardsInFlightFactsAtCompletion()
    {
        var previous = BakeJob.Pack;
        try
        {
            var (pack, region) = Fixture(); Set(pack, "BlocksX", 2);
            var chunks = Store(pack, region);
            Enable(chunks, true);
            var jobs = new BakeJob[2]; QueueBakes(chunks, jobs, 1);
            jobs[0].Run(); chunks.OnBaked(jobs[0]);
            jobs[1].Run(); // finished worker whose completion has not reached the main thread
            Assert.NotNull(jobs[0].TieData); Assert.NotNull(jobs[1].TieData);
            Enable(chunks, false);
            Assert.Null(jobs[0].TieData);
            Assert.True(jobs[1].CollectTieData); // no main-thread mutation of a worker-owned job
            chunks.OnBaked(jobs[1]);
            Assert.Null(jobs[1].TieData); Assert.Null(Field(jobs[1], "_tieMatches"));
            byte* mapped = stackalloc byte[4096]; uint offset = 0;
            Assert.Equal(2, chunks.StageUploads(mapped, ref offset, 4096, 2));
            Assert.Null(Field(chunks, "_cpuTie")); Assert.Null(Field(chunks, "_tieVersions"));
        }
        finally { BakeJob.Pack = previous; }
    }

    [Fact]
    public unsafe void ActivationDiscardsOldInFlightBakesEvenWhenTheirSlotsAreReused()
    {
        var previous = BakeJob.Pack;
        try
        {
            var (pack, region) = Fixture(); Set(pack, "BlocksX", 2);
            var chunks = Store(pack, region);
            var old = new BakeJob[2]; QueueBakes(chunks, old, 1);
            Enable(chunks, true);
            var replacements = new BakeJob[2]; QueueBakes(chunks, replacements, 2);
            foreach (var job in replacements) { job.Run(); chunks.OnBaked(job); }
            byte* mapped = stackalloc byte[4096]; uint offset = 0;
            Assert.Equal(2, chunks.StageUploads(mapped, ref offset, 4096, 2));
            Assert.False(Enable(chunks, true));
            foreach (var job in old) { job.Run(); chunks.OnBaked(job); }
            Assert.Equal(0, chunks.UploadQueueLength);
            Assert.True(Enable(chunks, true));
            Assert.Equal(40, chunks.Alloc.Used);
            Assert.Equal(19, chunks.TieDataAt(19).Ordinal);
            Assert.Equal(19, chunks.TieDataAt(39).Ordinal);
        }
        finally { BakeJob.Pack = previous; }
    }

    static ChunkStore Store(PackSet pack, Region region)
    {
        // Zero worker threads lets the test deterministically run the actual dispatch/completion path.
        var chunks = new ChunkStore(pack, new WorkerPool(0), 262144);
        ((Dictionary<int, Region>)Field(chunks, "_regions"))[0] = region;
        ((Region[])Field(chunks, "_regionList"))[0] = region;
        Set(chunks, "_regionCount", 1);
        return chunks;
    }

    static void QueueBakes(ChunkStore chunks, BakeJob[] jobs, long frame)
    {
        var rect = new RectI(-5000, -5000, 5000, 5000);
        chunks.Update(frame, rect, rect);
        var queue = (Queue<Job>)Field(Field(chunks, "_workers"), "_normal");
        for (int i = 0; i < jobs.Length; i++) jobs[i] = (BakeJob)queue.Dequeue();
        Assert.Empty(queue);
    }

    static (PackSet, Region) Fixture()
    {
        var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet));
        Set(pack, "RegionBlocks", 16);
        Set(pack, "BlocksX", 9); Set(pack, "BlocksY", 1);
        Set(pack, "Land", new[] { new LandTileData { PackFlags = TilePackFlags.NoDraw } });
        Set(pack, "Texmaps", Array.Empty<SpriteEntry>());
        Set(pack, "Statics", new StaticTileData[10]);
        var sprites = new SpriteEntry[PackConst.StaticSpriteBase + 10];
        for (int i = PackConst.StaticSpriteBase; i < sprites.Length; i++)
            sprites[i] = new SpriteEntry { W = 44, H = 44, OrigW = 44, OrigH = 44 };
        Set(pack, "Sprites", sprites);
        int header = Unsafe.SizeOf<FileHeader>() + Unsafe.SizeOf<RegionHeader>();
        uint off = (uint)(header + 9 * 4);
        var bytes = new byte[off + 260 + 20 * 8];
        for (int i = 0; i < 9; i++) MemoryMarshal.Write(bytes.AsSpan(header + i * 4), in off);
        ushort count = 20;
        MemoryMarshal.Write(bytes.AsSpan((int)off + 256), in count);
        var statics = MemoryMarshal.Cast<byte, StaticCell>(bytes.AsSpan((int)off + 260));
        for (int i = 0; i < count; i++) statics[i] = new StaticCell { Graphic = (ushort)(i < 10 ? 0 : i - 10) };
        return (pack, new Region { BlocksW = 9, BlocksH = 1, Data = bytes, Loaded = true });
    }
}
