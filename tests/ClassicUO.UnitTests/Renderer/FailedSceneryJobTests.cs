using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Runtime.InteropServices;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Uo.Pack;
using Uo.Render;
using Uo.Buffers;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection("AnimationRolls")]
public class FailedSceneryJobTests
{
    const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static T Get<T>(object o, string field) => (T)o.GetType().GetField(field, Fields)!.GetValue(o)!;
    static void Set(object o, string field, object value) => o.GetType().GetField(field, Fields)!.SetValue(o, value);

    static PackSet Pack()
    {
        var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet));
        Set(pack, "BlocksX", 1); Set(pack, "BlocksY", 1); Set(pack, "RegionBlocks", 8);
        Set(pack, "FacetDir", "absent-test-facet");
        return pack;
    }

    [Fact]
    public void A_Short_Read_Cannot_Parse_Valid_Looking_Bytes()
    {
        using var module = ModuleDefinition.ReadModule(typeof(Region).Assembly.Location);
        var definition = module.Types.Single(t => t.Name == "Region");
        var read = definition.Methods.Single(m => m.Name == "ReadLogical");
        var call = read.Body.Instructions.Single(i => i.Operand is MethodReference m && m.DeclaringType.FullName == "System.IO.RandomAccess" && m.Name == "Read");
        var original = (MethodReference)call.Operand;
        var shortRead = new MethodDefinition("ShortRead", Mono.Cecil.MethodAttributes.Static | Mono.Cecil.MethodAttributes.Private, module.TypeSystem.Int32);
        foreach (var parameter in original.Parameters) shortRead.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
        definition.Methods.Add(shortRead);
        var il = shortRead.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Call, original); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Sub); il.Emit(OpCodes.Ret);
        call.Operand = shortRead;
        var context = new AssemblyLoadContext("short-region-read", isCollectible: true);
        using var stream = new MemoryStream(); module.Write(stream); stream.Position = 0;
        var type = context.LoadFromStream(stream).GetType(typeof(Region).FullName!)!;
        var region = Activator.CreateInstance(type)!;
        string path = Path.Combine(AppContext.BaseDirectory, "short-region-" + Guid.NewGuid() + ".bin");
        try
        {
            RegionFile.Write(path, new RegionHeader { BlocksW = 1, BlocksH = 1 }, new BlockData[1]);
            var error = Assert.Throws<TargetInvocationException>(() => type.GetMethod("Parse", new[] { typeof(string), typeof(string) })!.Invoke(region, new object[] { path, null }));
            Assert.IsType<EndOfStreamException>(error.InnerException);
            Assert.Null(type.GetField("Data")!.GetValue(region));
        }
        finally
        {
            type.GetMethod("ReleaseData")!.Invoke(region, null);
            File.Delete(path);
            context.Unload();
        }
    }

    [Fact]
    public void Failed_Region_Parsing_Returns_The_Logical_Buffer_Exactly_Once()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "bad-region-" + Guid.NewGuid() + ".bin");
        byte[] file = new byte[16 + ChunkedFile.HeaderBytes + 4];
        var header = new FileHeader { Magic = PackConst.MagicRegion, Version = PackConst.Version, Kind = FileKind.ChunkedZstd };
        var chunked = new ChunkedHeader { ChunkBytes = 131072, LogicalBytes = 131072, ChunkCount = 1 };
        uint stored = 10;
        MemoryMarshal.Write(file.AsSpan(), in header);
        MemoryMarshal.Write(file.AsSpan(16), in chunked);
        MemoryMarshal.Write(file.AsSpan(16 + ChunkedFile.HeaderBytes), in stored);
        File.WriteAllBytes(path, file);
        var region = new Region();
        var before = LargeBufferPool.StatsOf(LargeUse.Region);
        try
        {
            Assert.Throws<InvalidDataException>(() => region.Parse(path, null));
            Assert.Null(region.Data);
            region.ReleaseData();
            var after = LargeBufferPool.StatsOf(LargeUse.Region);
            Assert.Equal(before.OutCount, after.OutCount);
            Assert.Equal(before.OutBytes, after.OutBytes);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Failed_Regions_Retry_Three_Times_With_A_Pause_Then_Log_Once()
    {
        using var workers = new WorkerPool(0);
        var store = new ChunkStore(Pack(), workers, 32);
        var errors = new List<string>();
        store.LoadError = errors.Add;
        var lookup = typeof(ChunkStore).GetMethod("GetRegion", Fields)!;
        var region = (Region)lookup.Invoke(store, new object[] { 0, 0, 1L })!;
        var job = Assert.IsType<RegionJob>(Get<Queue<Job>>(workers, "_normal").Dequeue());
        job.BasePath = "base";
        string path = job.Path;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try { job.Run(); } catch (InvalidDataException) { }
            store.OnRegionLoaded(job);
            Assert.False(region.Loaded);
            Set(store, "_nowTicks", Get<long>(job, "RetryAt") - 1);
            for (int i = 0; i < 100; i++) lookup.Invoke(store, new object[] { 0, 0, 1L });
            Assert.Empty(Get<Queue<Job>>(workers, "_normal"));
            Assert.Equal(attempt == 2 ? 1 : 0, errors.Count);
            Set(store, "_nowTicks", Get<long>(job, "RetryAt"));
            lookup.Invoke(store, new object[] { 0, 0, 2L });
            if (attempt < 2)
                Assert.Same(job, Get<Queue<Job>>(workers, "_normal").Dequeue());
        }
        Assert.Contains(path, Assert.Single(errors));
        Assert.Empty(Get<Queue<Job>>(workers, "_normal"));
        Assert.Null(job.Region);
        Assert.Contains(job, Get<Stack<RegionJob>>(store, "_regionJobPool"));
        Assert.Equal(0, store.RegionsLoaded);
        var rect = new RectI(-1000, -1000, 1000, 1000);
        store.Update(3, rect, rect);
        AssertSettledEmpty(store, rect, 3);
        Assert.False(store.SetTieMetadataEnabled(true));
        store.Update(4, rect, rect);
        AssertSettledEmpty(store, rect, 4);
        Assert.True(store.SetTieMetadataEnabled(true));
        Assert.Single(errors);
        Assert.Empty(Get<Queue<Job>>(workers, "_normal"));
    }

    [Fact]
    public void A_Region_Whose_Run_Failed_Is_Not_Loaded()
    {
        using var workers = new WorkerPool(1);
        var store = new ChunkStore(Pack(), workers, 32);
        var region = new Region();
        var job = new RegionJob { Region = region, Path = "missing-overlay", BasePath = "base" };
        workers.Enqueue(job, false);
        workers.WaitIdle();
        Assert.True(workers.TryDequeueDone(out var done));
        Assert.Same(job, done);
        store.OnRegionLoaded(job);
        Assert.False(region.Loaded);
        Assert.Null(region.Data);
        Assert.Equal(0, region.Pins);
    }

    [Fact]
    public void An_Absent_Region_Without_A_Base_Still_Loads_As_Empty()
    {
        var store = new ChunkStore(Pack(), null, 32);
        var region = new Region();
        var job = new RegionJob { Region = region, Path = "absent-region" };
        job.Run(); store.OnRegionLoaded(job);
        Assert.True(region.Loaded);
        Assert.Null(region.Data);
    }

    [Fact]
    public unsafe void A_Thrown_Bake_Releases_All_Pins_And_Never_Queues_Partial_Output()
    {
        var previous = BakeJob.Pack;
        try
        {
            using var workers = new WorkerPool(0);
            var pack = Pack();
            Set(pack, "Land", new LandTileData[2]);
            Set(pack, "Statics", Array.Empty<StaticTileData>());
            Set(pack, "Sprites", new[] { new SpriteEntry { W = 44, H = 44, OrigW = 44, OrigH = 44 } });
            Set(pack, "Texmaps", Array.Empty<SpriteEntry>());
            var store = new ChunkStore(pack, workers, 128);
            Assert.False(store.SetTieMetadataEnabled(true));
            uint block = (uint)(Unsafe.SizeOf<FileHeader>() + Unsafe.SizeOf<RegionHeader>() + 4);
            byte[] bytes = new byte[block + 260];
            MemoryMarshal.Write(bytes.AsSpan((int)block - 4), in block);
            MemoryMarshal.Cast<byte, LandCell>(bytes.AsSpan((int)block, 256))[1].TileId = 1;
            var region = new Region { Loaded = true, Data = bytes, BlocksW = 1, BlocksH = 1 };
            Get<Dictionary<int, Region>>(store, "_regions")[0] = region;
            var rect = new RectI(-1000, -1000, 1000, 1000);
            store.Update(1, rect, rect);
            var queue = Get<Queue<Job>>(workers, "_normal");
            var job = Assert.IsType<BakeJob>(queue.Dequeue());
            Assert.Empty(queue);
            Assert.Equal(1, region.Pins);
            Assert.ThrowsAny<Exception>(job.Run);
            Assert.Equal(1, job.Count);
            store.OnBaked(job);
            Assert.Equal(0, region.Pins);
            Assert.All(job.Regions, r => Assert.Null(r));
            Assert.Equal(0, store.BakesInFlight);
            Assert.Equal(0, Get<int>(store, "_uqCount"));
            Assert.Contains(job, Get<Stack<BakeJob>>(store, "_jobPool"));
            store.Update(2, rect, rect);
            AssertSettledEmpty(store, rect, 2);
            Assert.True(store.SetTieMetadataEnabled(true));
            store.EvictAll();
            MemoryMarshal.Cast<byte, LandCell>(bytes.AsSpan((int)block, 256))[1].TileId = 0;
            store.Update(2, rect, rect);
            var retry = Assert.IsType<BakeJob>(queue.Dequeue());
            retry.Run();
            Assert.True(retry.Ok);
            store.OnBaked(retry);
            uint offset = 0;
            byte* staging = stackalloc byte[4096];
            Assert.Equal(1, store.StageUploads(staging, ref offset, 4096, 1));
            Assert.True(store.TryGetReadySlot(0, 0, out int slot));
            Assert.Equal(64, store.CpuInstances(slot).Length);
            Assert.Equal(0, region.Pins);
        }
        finally { BakeJob.Pack = previous; }
    }

    static void AssertSettledEmpty(ChunkStore store, RectI rect, long frame)
    {
        Assert.Equal(0, store.PendingChunks);
        Assert.True(store.CanReuseMaintenance);
        Assert.Equal(0, store.BuildDrawList(rect, new ChunkDraw[32], null, frame, out int instances));
        Assert.Equal(0, instances);
        Assert.Equal(0, store.MissingNear);
        Assert.Equal(0, store.MissingVisible);
        Assert.Equal(0, store.UploadQueueLength);
        Assert.False(store.TryGetReadySlot(0, 0, out _));
#if CUO_DEVTOOLS
        Set(store, "_deviceChunkSlot", 0);
        Assert.Equal(0, store.BuildDrawList(rect, new ChunkDraw[32], null, frame, out instances));
        Assert.Equal(0, instances);
        Assert.Equal(0, store.MissingNear);
        Assert.Equal(0, store.MissingVisible);
        Set(store, "_deviceChunkSlot", -1);
#endif
        var world = (WorldRenderer)RuntimeHelpers.GetUninitializedObject(typeof(WorldRenderer));
        Set(world, "Chunks", store);
        var pages = (PageResidency)RuntimeHelpers.GetUninitializedObject(typeof(PageResidency));
        Set(pages, "_slotState", Array.Empty<byte>());
        Set(world, "Pages", pages);
        Assert.True(world.VisibleReady);
        Assert.True(world.Settled);
    }

    [Fact]
    public void Idle_Retry_Regions_Are_Evicted_And_A_Later_Request_Starts_Anew()
    {
        using var workers = new WorkerPool(0);
        var pack = Pack(); Set(pack, "BlocksX", 25); Set(pack, "RegionBlocks", 1);
        var store = new ChunkStore(pack, workers, 32);
        var lookup = typeof(ChunkStore).GetMethod("GetRegion", Fields)!;
        var queue = Get<Queue<Job>>(workers, "_normal");
        RegionJob first = null;
        for (int i = 0; i < 25; i++)
        {
            lookup.Invoke(store, new object[] { i, 0, 1L });
            var job = Assert.IsType<RegionJob>(queue.Dequeue());
            first ??= job;
            store.OnRegionLoaded(job);
        }
        typeof(ChunkStore).GetMethod("EvictRegions", Fields)!.Invoke(store, new object[] { 121L });
        Assert.Equal(25, store.RegionsLoaded);
        typeof(ChunkStore).GetMethod("EvictRegions", Fields)!.Invoke(store, new object[] { 122L });
        Assert.Equal(24, store.RegionsLoaded);
        Assert.Null(first.Region);
        Assert.Contains(first, Get<Stack<RegionJob>>(store, "_regionJobPool"));
        lookup.Invoke(store, new object[] { 0, 0, 123L });
        var fresh = Assert.IsType<RegionJob>(queue.Dequeue());
        Assert.Equal(0, Get<int>(fresh, "Attempts"));
        Assert.Same(fresh, first);
        Assert.Equal(25, store.RegionsLoaded);
    }

    [Fact]
    public void A_Readable_Neighbour_Bakes_With_Height_Fallback_Beside_A_Terminal_Region()
    {
        var previous = BakeJob.Pack;
        try
        {
            using var workers = new WorkerPool(0);
            var pack = Pack(); Set(pack, "BlocksX", 2); Set(pack, "RegionBlocks", 1);
            Set(pack, "Land", new LandTileData[1]); Set(pack, "Statics", Array.Empty<StaticTileData>());
            Set(pack, "Sprites", new[] { new SpriteEntry { W = 44, H = 44, OrigW = 44, OrigH = 44 } });
            Set(pack, "Texmaps", Array.Empty<SpriteEntry>());
            var store = new ChunkStore(pack, workers, 128);
            var lookup = typeof(ChunkStore).GetMethod("GetRegion", Fields)!;
            lookup.Invoke(store, new object[] { 0, 0, 1L });
            var queue = Get<Queue<Job>>(workers, "_normal");
            var bad = Assert.IsType<RegionJob>(queue.Dequeue());
            for (int i = 0; i < 3; i++) store.OnRegionLoaded(bad);
            lookup.Invoke(store, new object[] { 1, 0, 1L });
            var good = Assert.IsType<RegionJob>(queue.Dequeue());
            uint block = (uint)(Unsafe.SizeOf<FileHeader>() + Unsafe.SizeOf<RegionHeader>() + 4);
            byte[] bytes = new byte[block + 260];
            MemoryMarshal.Write(bytes.AsSpan((int)block - 4), in block);
            foreach (ref var cell in MemoryMarshal.Cast<byte, LandCell>(bytes.AsSpan((int)block, 256))) cell.Z = 7;
            good.Region.Data = bytes; good.Region.BlocksW = good.Region.BlocksH = 1;
            good.Ok = true; store.OnRegionLoaded(good);
            var rect = new RectI(-1000, -1000, 1000, 1000);
            store.Update(2, rect, rect);
            var bake = Assert.IsType<BakeJob>(Assert.Single(queue)); queue.Clear();
            Assert.Null(bake.Regions[3]);
            Assert.Equal(7, typeof(BakeJob).GetMethod("GetZ", Fields)!.Invoke(bake, new object[] { 7, 0, 7 }));
            bake.Run(); Assert.True(bake.Ok); Assert.Equal(64, bake.Count);
            store.OnBaked(bake);
        }
        finally { BakeJob.Pack = previous; }
    }
}
