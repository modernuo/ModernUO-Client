using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes
{
    public sealed class LegacyChunkItemInvalidationTests
    {
        [Fact]
        public void WriterAndMembershipChanges()
        {
            var world = new World();
            var chunk = new Chunk(world);
            var item = LegacyChunkItemEligibilityTests.Ground(world, chunk);
            using var cache = new LegacyItemCache();
            chunk.LegacyItems = cache;
            cache.Observe(item, 9, 0, false, 18);
            cache.Commit(chunk, 1, 1, 0);
            Assert.Equal(LegacyItemCache.TileCheck.Trust, cache.Decide(chunk, 9, 1, false, 0));
            world.Writer.UpsertWorldItem(item.Serial, 1, 0, 1, 1001, 1000, 0, Direction.North, 33, Flags.Hidden, 0, out _, out _);
            Assert.Equal(LegacyItemCache.TileCheck.Fallback, cache.Decide(chunk, 9, 1, false, 0));
            cache.Commit(chunk, 1, 2, 0);
            chunk.OnTileContentChanged(item);
            chunk.GpuItemsDirty = false; // GPU clearing its flags cannot validate Legacy.
            Assert.Equal(LegacyItemCache.TileCheck.Fallback, cache.Decide(chunk, 9, 1, false, 0));
            cache.Commit(chunk, 1, 3, 0);
            Assert.Equal(LegacyItemCache.TileCheck.Fallback, cache.Decide(chunk, 9, 2, false, 0));
        }

        [Fact]
        public void RangeAndMissedPassPoll()
        {
            var world = new World();
            var chunk = new Chunk(world);
            var item = LegacyChunkItemEligibilityTests.Ground(world, chunk);
            using var cache = new LegacyItemCache();
            ulong key = 1000UL | 1000UL << 16 | 18UL << 32;
            cache.Observe(item, 9, 0, false, 18);
            cache.Commit(chunk, 1, 1, key);
            cache.BeginPrepare(2);
            Assert.Equal(LegacyItemCache.TileCheck.Trust, cache.Decide(chunk, 9, 1, true, key + 1));
            Assert.Equal(LegacyItemCache.TileCheck.Fallback, cache.Decide(chunk, 9, 1, true, 900UL | 1000UL << 16 | 18UL << 32));
            cache.BeginPrepare(4);
            Assert.Equal(LegacyItemCache.TileCheck.Signatures, cache.Decide(chunk, 9, 1, false, 0));
            Assert.True(cache.Poll(9, false, 18));
            cache.NoteWalked(9);
            item.AlphaHue = 128; // preparation changes alpha without a writer event.
            Assert.False(cache.Poll(9, false, 18));
            Assert.True(cache.Dirty);
        }
    }
}
