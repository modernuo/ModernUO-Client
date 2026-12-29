using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection("AnimationRolls")]
public class PageResidencyRecoveryTests
{
    const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static void Set(object obj, string name, object value) => obj.GetType().GetField(name, Fields)!.SetValue(obj, value);
    static T Get<T>(object obj, string name) => (T)obj.GetType().GetField(name, Fields)!.GetValue(obj)!;
    static int NextQueued(PageResidency pages, long frame) => (int)typeof(PageResidency)
        .GetMethod("NextQueued", Fields)!.Invoke(pages, [frame])!;

    static PageResidency Pages(int budget, int slots)
    {
        var pages = (PageResidency)RuntimeHelpers.GetUninitializedObject(typeof(PageResidency));
        Set(pages, "LogicalCount", 6);
        Set(pages, "MipCount", 1);
        Set(pages, "UploadFormat", Uo.Pack.PixelFormat.Rgba8);
        Set(pages, "<Layers>k__BackingField", 3);
        Set(pages, "MaxLayers", 3);
        Set(pages, "UploadBudget", budget);
        Set(pages, "_layerOf", new[] { 0, 1, 2, -1, -1, -1 });
        Set(pages, "_logicalOf", new[] { 0, 1, 2 });
        Set(pages, "_layerUsed", new long[3]);
        Set(pages, "_requested", new long[6]);
        Set(pages, "_queue", new int[6]);
        Set(pages, "Table", new uint[] { 0, 1, 2, uint.MaxValue, uint.MaxValue, uint.MaxValue });
        var stateType = typeof(PageResidency).GetField("_state", Fields)!.FieldType.GetElementType()!;
        var states = Array.CreateInstance(stateType, 6);
        for (int p = 0; p < 3; p++) states.SetValue(Enum.Parse(stateType, "Resident"), p);
        Set(pages, "_state", states);
        Set(pages, "_staging", new IntPtr[slots]);
        Set(pages, "_slotState", new byte[slots]);
        Set(pages, "_slots", new StagingSlots(slots));
        Set(pages, "_jobs", Enumerable.Range(0, slots).Select(s => new PageJob
        {
            Owner = pages, Slot = s, Ok = true, Size = 1, Mips = 1
        }).ToArray());
        pages.ResidentCount = 3;
        return pages;
    }

    [Fact]
    public void FailedGrowthStillEvictsAndUploadsWhileTheRetryIsPaused()
    {
        var pages = Pages(1, 1);
        Set(pages, "MaxLayers", 6);
        Set(pages, "_layerStep", 4);
        Set(pages, "<Demand>k__BackingField", new ArtDemand(6));
        var policy = new GrowthPolicy();
        policy.Failed(0);
        Set(pages, "_growth", policy);
        pages.GrowFailed = true;
        pages.Touch(3, 1);
        CompleteLoads(pages, 1);
        pages.Upload(IntPtr.Zero, 1);
        SDL3.SDL.SDL_ClearError();
        Assert.True(pages.GrowFailed);
        Assert.True(Get<GrowthPolicy>(pages, "_growth").CanRetry(120));
        Assert.Equal(3, pages.Layers);
        Assert.Equal(3, pages.ResidentCount);
        Assert.Equal(0, pages.Growth.Count);
        Assert.Equal(1, pages.Evictions);
        Assert.Equal(1, pages.UploadsThisFrame);
        Assert.Equal(uint.MaxValue, pages.Table[0]);
        Assert.Equal(0u, pages.Table[3]);
    }

    // Disk/worker completion is deterministic; queue policy, staging retention, layer choice and table updates
    // execute PageResidency's real code. SDL validates null device/copy handles and records no GPU commands.
    static void CompleteLoads(PageResidency pages, long frame)
    {
        var slots = Get<byte[]>(pages, "_slotState");
        var states = Get<Array>(pages, "_state");
        var stateType = states.GetType().GetElementType()!;
        var jobs = Get<PageJob[]>(pages, "_jobs");
        for (int s = 0; s < slots.Length; s++)
        {
            if (slots[s] != 0) continue;
            int page = NextQueued(pages, frame);
            if (page < 0) break;
            Set(pages, "_qHead", (Get<int>(pages, "_qHead") + 1) % pages.LogicalCount);
            Set(pages, "_qCount", Get<int>(pages, "_qCount") - 1);
            states.SetValue(Enum.Parse(stateType, "Loading"), page);
            slots[s] = 1;
            jobs[s].Page = page;
            pages.OnLoaded(jobs[s]);
        }
    }

    static unsafe ChunkStore CachedView(PackSet pack, PageResidency pages, int[] demand)
    {
        var store = new ChunkStore(pack, null, 32);
        store.InjectDebugChunk(demand.Select(p => new SpriteInstance
        {
            PageHue = (uint)p, Whf = 1 | 1 << 12
        }).ToArray(), demand.Length);
        byte* mapped = stackalloc byte[1024];
        uint offset = 0;
        Assert.Equal(1, store.StageUploads(mapped, ref offset, 1024, 64));
        Assert.Equal(1, store.BuildDrawList(new RectI(-1, -1, 2, 2), new ChunkDraw[8], pages,
            0, out int instances));
        Assert.Equal(demand.Length, instances);
        return store;
    }

    static void Frame(PageResidency pages, ChunkStore view, long frame)
    {
        pages.BeginFrame();
        view.TouchVisiblePages(pages, frame);
        CompleteLoads(pages, frame);
        pages.Upload(IntPtr.Zero, frame);
        SDL3.SDL.SDL_ClearError();
        Assert.InRange(pages.UploadsThisFrame, 0, pages.UploadBudget);
        var layerOf = Get<int[]>(pages, "_layerOf");
        var logicalOf = Get<int[]>(pages, "_logicalOf");
        Assert.Equal(pages.ResidentCount, layerOf.Count(l => l >= 0));
        Assert.Equal(pages.ResidentCount, logicalOf.Count(p => p >= 0));
        for (int p = 0; p < pages.LogicalCount; p++)
        {
            Assert.Equal(layerOf[p] >= 0, pages.IsResident(p));
            Assert.Equal(layerOf[p] < 0 ? uint.MaxValue : (uint)layerOf[p], pages.Table[p]);
            if (layerOf[p] >= 0) Assert.Equal(p, logicalOf[layerOf[p]]);
        }
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(1, 2, 3)]
    [InlineData(2, 1, 3)]
    [InlineData(2, 2, 3)]
    public void OverCapacityThenFittingCachedViewRecoversWithoutRebake(int budget, int slots, int needed)
    {
        var previous = BakeJob.Pack;
        try
        {
            var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet));
            Set(pack, "BlocksX", 1); Set(pack, "BlocksY", 1); Set(pack, "RegionBlocks", 8);
            var pages = Pages(budget, slots);
            var overloaded = CachedView(pack, pages, [0, 1, 2, 3, 4, 5]);
            int[] demand = Enumerable.Range(6 - needed, needed).ToArray();
            var fitting = CachedView(pack, pages, demand);
            long overloadedEpoch = overloaded.ChangeEpoch, fittingEpoch = fitting.ChangeEpoch;

            // Longer than the queue's ten-frame stale window: requests must stay alive through cached touches.
            for (long frame = 1; frame <= 24; frame++)
            {
                Frame(pages, overloaded, frame);
                Assert.Equal(3, pages.ResidentCount);
                Assert.Equal(3, pages.MissingVisible);
                Assert.Equal(0, pages.UploadsThisFrame);
                Assert.Equal(slots, pages.LoadedNotPlaced);
                foreach (int p in demand) Assert.Equal(uint.MaxValue, pages.Table[p]);
            }

            int uploads = pages.TotalUploads;
            const int recoveryFrames = 8; // also allows staged pages no longer demanded to drain first
            bool recovered = false;
            for (long frame = 25; frame < 25 + recoveryFrames; frame++)
            {
                pages.TableDirty = false;
                Frame(pages, fitting, frame);
                if (pages.UploadsThisFrame > 0) Assert.True(pages.TableDirty);
                if (demand.All(pages.IsResident)) { recovered = true; break; }
            }
            Assert.True(recovered, $"Fitting demand did not recover within {recoveryFrames} frames");
            Assert.True(pages.TotalUploads > uploads);
            Assert.True(pages.Evictions > 0);
            for (long frame = 40; frame <= 44; frame++)
            {
                Frame(pages, fitting, frame);
                Assert.Equal(0, pages.MissingVisible);
                foreach (int p in demand)
                {
                    Assert.True(pages.IsResident(p));
                    Assert.InRange(pages.Table[p], 0u, 2u);
                }
            }
            Assert.Equal(overloadedEpoch, overloaded.ChangeEpoch);
            Assert.Equal(fittingEpoch, fitting.ChangeEpoch);
            Assert.Equal(1, overloaded.ActiveChunks);
            Assert.Equal(1, fitting.ActiveChunks);
        }
        finally { BakeJob.Pack = previous; }
    }
}
