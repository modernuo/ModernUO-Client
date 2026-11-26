// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using Uo.Pack;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection("AnimationRolls")]
public sealed class DeviceFixtureTests
{
    [Fact]
    public void RoutingCounterIncludesScanAndBothBodyPasses()
    {
        var counts = new DeviceRoutingCounts();
        counts.Begin(10000, 1000);
        for (int i = 0; i < 10000; i++) counts.ScanVisit();
        for (int i = 0; i < 20000; i++) counts.BodyVisit();
        for (int i = 0; i < 1000; i++) counts.EffectVisit();
        Assert.Equal(31000, counts.Visits);
        Assert.Equal(31000, counts.Bound);
        Assert.True(counts.WithinBound);
        counts.BodyVisit();
        Assert.False(counts.WithinBound);
        counts.Begin(0, 0);
        Assert.Equal(0, counts.Visits);
    }

    [Theory]
    [InlineData("same-tile", 127, 127, 0)]
    [InlineData("adjacent", 127, 128, 0)]
    [InlineData("x-wrap", 127, 128, 0)]
    [InlineData("behind", 127, 127, -1)]
    [InlineData("ahead", 127, 127, 1)]
    public void ParityLayoutPreservesEqualSumAndOneQuantumCases(string name, int origin, int x, int priority)
    {
        var pair = DeviceFixtureLayout.Pair(name, origin, 200);
        Assert.Equal(x, pair.BodyX);
        Assert.Equal(origin + 200, pair.BodyX + pair.BodyY);
        Assert.Equal(priority, pair.BodyPriority);
    }

    [Fact]
    public void UnknownFixtureAndUnfitCoordinatesAreRefused()
    {
        Assert.Throws<ArgumentException>(() => DeviceFixtureLayout.Pair("missing", 100, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => DeviceFixtureLayout.Pair("adjacent", ushort.MaxValue, 0));
    }

    [Fact]
    public void BakedFixtureRequiresThirtyThreeRealDistinctPages()
    {
        var sprites = new SpriteEntry[66];
        for (int i = 0; i < sprites.Length; i++)
            sprites[i] = new SpriteEntry { Page = (ushort)(i / 2), W = 10, H = 11, OrigW = 12, OrigH = 13, X = 2, Y = 3 };
        var fixture = GpuWorldRenderer.BuildBakedPageFixture(sprites, 33, 100, 100, 0);
        Assert.Equal(33, fixture.Length);
        for (int i = 0; i < fixture.Length; i++)
        {
            Assert.Equal(i, fixture[i].Page);
            Assert.Equal(10, fixture[i].Width);
            Assert.Equal(11, fixture[i].Height);
            Assert.Equal(2u | 3u << 16, fixture[i].Uv);
        }
        Assert.Throws<InvalidOperationException>(() => GpuWorldRenderer.BuildBakedPageFixture(sprites.AsSpan(0, 64), 33, 100, 100, 0));
        Assert.Throws<InvalidOperationException>(() => GpuWorldRenderer.BuildBakedPageFixture(sprites, 32, 100, 100, 0));
    }

    private static void Set(object target, string field, object value) => target.GetType().GetField(field,
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(target, value);

    [Fact]
    public unsafe void BakedFixtureUploadsThirtyThreePagesIntoOneActualDrawTableEntry()
    {
        var previous = BakeJob.Pack;
        try
        {
            var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet));
            var store = new ChunkStore(pack, null, 64);
            var sprites = new SpriteInstance[33];
            for (int i = 0; i < sprites.Length; i++) sprites[i] = new SpriteInstance { PageHue = (uint)i, Whf = SpriteInstance.PackWhf(2, 2, 0) };
            int slot = store.InjectDeviceChunk(sprites, sprites.Length);
            Assert.False(store.DeviceChunkInfo(slot, out _, out _, out _));
            byte* mapped = stackalloc byte[4096];
            uint offset = 0;
            Assert.Equal(1, store.StageUploads(mapped, ref offset, 4096, 64));
            Assert.True(store.DeviceChunkInfo(slot, out int pages, out int count, out uint first));
            Assert.Equal(33, pages);
            Assert.Equal(33, count);
            Assert.False(store.DeviceChunkWasVisible(slot));
            var residency = (PageResidency)RuntimeHelpers.GetUninitializedObject(typeof(PageResidency));
            var layers = new int[33];
            for (int i = 0; i < layers.Length; i++) layers[i] = i;
            Set(residency, "LogicalCount", 33);
            Set(residency, "_layerOf", layers);
            Set(residency, "_layerUsed", new long[33]);
            var table = new ChunkDraw[4];
            Assert.Equal(1, store.BuildDrawList(new RectI(-1, -1, 3, 3), table, residency, 5, out int instances));
            Assert.Equal(33, instances);
            Assert.Equal(first, table[0].First);
            Assert.True(store.DeviceChunkWasVisible(slot));
            Assert.Equal(1, store.BuildDrawList(new RectI(-1, -1, 3, 3), table, residency, 6, out _));
            store.RemoveDeviceChunk(slot);
            Assert.False(store.DeviceChunkInfo(slot, out _, out _, out _));
            Assert.Equal(0, store.Alloc.Used);
        }
        finally { BakeJob.Pack = previous; }
    }

    [Fact]
    public unsafe void ClearingBakedFixtureBeforeUploadLeavesNoStaleQueueEntry()
    {
        var previous = BakeJob.Pack;
        try
        {
            var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet));
            var store = new ChunkStore(pack, null, 64);
            int slot = store.InjectDeviceChunk([new SpriteInstance { Whf = SpriteInstance.PackWhf(2, 2, 0) }], 1);
            store.RemoveDeviceChunk(slot);
            byte* mapped = stackalloc byte[4096];
            uint offset = 0;
            Assert.Equal(0, store.StageUploads(mapped, ref offset, 4096, 64));
            Assert.Equal(0, store.Alloc.Used);
        }
        finally { BakeJob.Pack = previous; }
    }

    [Fact]
    public unsafe void KeyedFixtureCanBeFoundOverriddenAndRemovedWithoutReusingOldOwnership()
    {
        var previous = BakeJob.Pack;
        try
        {
            var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet));
            Set(pack, "BlocksX", 4); Set(pack, "BlocksY", 4);
            var store = new ChunkStore(pack, null, 64);
            SpriteInstance[] sprites = [new() { Whf = SpriteInstance.PackWhf(2, 2, 0), Depth = BakeJob.DepthKey(9, 10, 3, 0) }];
            uint[] keys = [BakeJob.ObjectKey(17, true, 3, 0x0E75)];
            int original = store.InjectDeviceMapChunk(sprites, keys, 1, 1, 1);
            byte* mapped = stackalloc byte[4096];
            uint offset = 0;
            Assert.Equal(1, store.StageUploads(mapped, ref offset, 4096, 64));
            Span<int> locals = stackalloc int[8];
            Assert.Equal(1, store.FindObject(9, 10, true, 3, 0x0E75, out int slot, locals));
            Assert.Equal(keys[0], store.ObjectKeys(slot)[locals[0]]);
            int replacement = store.InjectDeviceMapChunk(sprites, keys, 1, 1, 1);
            Assert.NotEqual(original, replacement);
            Assert.Throws<InvalidOperationException>(() => store.KeepDeviceChunk(original, 5));
            store.RemoveDeviceChunk(original);
            store.KeepDeviceChunk(replacement, 5);
            offset = 0;
            Assert.Equal(1, store.StageUploads(mapped, ref offset, 4096, 64));
            Assert.True(store.DeviceChunkInfo(replacement, out _, out int count, out _));
            Assert.Equal(1, count);
            int adjacent = store.InjectDeviceMapChunk(sprites, keys, 1, 2, 1);
            offset = 0;
            Assert.Equal(1, store.StageUploads(mapped, ref offset, 4096, 64));
            Assert.Equal(1, store.FindObject(17, 10, true, 3, 0x0E75, out _, locals));
            Assert.Equal(1, store.FindObject(9, 10, true, 3, 0x0E75, out _, locals));
            store.RemoveDeviceChunk(replacement);
            Assert.False(store.TryGetReadySlot(1, 1, out _));
            Assert.True(store.DeviceChunkInfo(adjacent, out _, out _, out _));
            store.RemoveDeviceChunk(adjacent);
            Assert.Equal(0, store.Alloc.Used);
        }
        finally { BakeJob.Pack = previous; }
    }
}
#endif
