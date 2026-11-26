using System;
using ClassicUO.Game.Scenes;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes
{
    public sealed class LegacyChunkItemRunTests
    {
        [Fact]
        public void MixedObjectsPreserveOrder()
        {
            using var a = new LegacyItemCache();
            using var b = new LegacyItemCache();
            using var runs = new LegacyItemRuns();
            runs.Queue(a, 0, 0);
            runs.Queue(b, 0, 0);
            runs.Queue(a, 1, 1); // ordinary static between these submissions
            Assert.True(runs.Take(0, out var first));
            Assert.Same(a, first.Cache);
            Assert.True(runs.Take(0, out var second));
            Assert.Same(b, second.Cache);
            Assert.False(runs.Take(0, out _));
            Assert.True(runs.Take(1, out var third));
            Assert.Same(a, third.Cache);
            Assert.Equal(1, third.EntryStart);
            Assert.Equal(int.MaxValue, runs.NextInsert);
        }

        [Fact]
        public void EqualDepthAndStackCopies()
        {
            using var cache = new LegacyItemCache();
            var world = new ClassicUO.Game.World();
            var item = LegacyChunkItemEligibilityTests.Ground(world, new ClassicUO.Game.Map.Chunk(world));
            cache.Observe(item, 0, 0, false, 18).Count = 2;
            cache.Observe(item, 0, 0, false, 18).First = 2;
            cache.Entries[1].Count = 2;
            using var runs = new LegacyItemRuns();
            runs.Queue(cache, 0, 0);
            runs.Queue(cache, 1, 0);
            Assert.True(runs.Take(0, out var run));
            Assert.Equal(0, run.EntryStart);
            Assert.Equal(2, run.EntryEnd);
            Assert.False(runs.Take(0, out _));
        }

        [Fact]
        public void CullingSplitsRuns()
        {
            using var cache = new LegacyItemCache();
            using var runs = new LegacyItemRuns();
            runs.Queue(cache, 0, 0);
            runs.Queue(cache, 2, 0); // entry 1 culled; never bridge the omitted slice
            Assert.True(runs.Take(0, out var a));
            Assert.Equal(1, a.EntryEnd);
            Assert.True(runs.Take(0, out var b));
            Assert.Equal(2, b.EntryStart);
        }

        [Fact]
        public void EmptyStaticsTerminalRun()
        {
            using var cache = new LegacyItemCache();
            using var runs = new LegacyItemRuns();
            runs.Queue(cache, 0, 0);
            Assert.Equal(0, runs.NextInsert);
            Assert.True(runs.Take(0, out _));
            runs.Clear();
            Assert.Equal(int.MaxValue, runs.NextInsert);
        }

        [Fact]
        public void WarmQueueDoesNotAllocate()
        {
            using var cache = new LegacyItemCache();
            using var runs = new LegacyItemRuns();
            for (int frame = 0; frame < 1000; frame++) Cycle(runs, cache);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int frame = 0; frame < 100; frame++)
                Cycle(runs, cache);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0, allocated);
        }

        private static void Cycle(LegacyItemRuns runs, LegacyItemCache cache)
        {
            for (int n = 0; n < 100; n++) runs.Queue(cache, 0, n);
            for (int n = 0; n < 100; n++) runs.Take(n, out _);
            runs.Clear();
        }
    }
}
