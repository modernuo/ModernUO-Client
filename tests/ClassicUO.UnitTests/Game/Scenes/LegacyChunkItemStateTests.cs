using ClassicUO.Assets;
using ClassicUO.Game;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes
{
    public sealed class LegacyChunkItemStateTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void BothSwitchStates(bool on)
        {
            LegacyChunkItems.OverrideForTests = on;
            LegacyInstancedSprites.OverrideForTests = true;
            try
            {
                Assert.Equal(on, LegacyChunkItems.RequestFor(true, true, false, false));
                Assert.False(LegacyChunkItems.RequestFor(false, true, false, false));
                Assert.False(LegacyChunkItems.RequestFor(true, false, false, false));
                Assert.False(LegacyChunkItems.RequestFor(true, true, true, false));
                Assert.False(LegacyChunkItems.RequestFor(true, true, false, true));
                LegacyInstancedSprites.OverrideForTests = false;
                Assert.False(LegacyChunkItems.RequestFor(true, true, false, false));
            }
            finally { LegacyChunkItems.OverrideForTests = null; LegacyInstancedSprites.OverrideForTests = null; }
        }

        [Fact]
        public void SparseSceneBypassesCacheAndDenseSceneRecovers()
        {
            var admission = new LegacyItemAdmission();
            Assert.False(admission.BeginFrame(true));
            for (int i = 0; i < 106; i++) admission.ObserveItem();
            Assert.False(admission.BeginFrame(true));
            for (int i = 0; i < 16000; i++) admission.ObserveItem();
            Assert.True(admission.BeginFrame(true));
            for (int i = 0; i < 38; i++) admission.ObserveItem();
            Assert.False(admission.BeginFrame(true));
            for (int i = 0; i < 16000; i++) admission.ObserveItem();
            Assert.False(admission.BeginFrame(false));
            Assert.False(admission.BeginFrame(true));
        }

        [Fact]
        public void WarmAdmissionDoesNotAllocate()
        {
            var admission = new LegacyItemAdmission();
            for (int f = 0; f < 1000; f++)
            {
                admission.BeginFrame(true);
                for (int i = 0; i < 600; i++) admission.ObserveItem();
            }
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            for (int f = 0; f < 100; f++)
            {
                admission.BeginFrame(true);
                for (int i = 0; i < 600; i++) admission.ObserveItem();
            }
            Assert.Equal(0, System.GC.GetAllocatedBytesForCurrentThread() - before);
        }

        [Fact]
        public void SelectionFadeAndMarginFallback()
        {
            var world = new World();
            var chunk = new Chunk(world);
            var item = LegacyChunkItemEligibilityTests.Ground(world, chunk);
            using var cache = new LegacyItemCache();
            ref var entry = ref cache.Observe(item, 8, 0, false, 18);
            entry.Left = 10; entry.Top = 20; entry.Right = 40; entry.Bottom = 60;
            cache.Commit(chunk, 1, 1, 0);
            Assert.True(cache.TileNeedsPicking(8, 10, 60));
            Assert.False(cache.TileNeedsPicking(8, 41, 60));
            Assert.False(cache.TileNeedsPicking(9, 10, 60));
            var data = new StaticTiles();
            Assert.Equal(2, ChunkItemRules.LegacyReason(item, chunk, ref data, 100, 100, false, 150, item, null));
            item.AlphaHue = 128;
            Assert.Equal(2, ChunkItemRules.LegacyReason(item, chunk, ref data, 100, 100, false, 150, null, null));
            cache.NotePrepared(0, 2, false, 18);
            Assert.True(cache.Dirty);
            Assert.False(cache.OffsetIsExact(int.MaxValue, int.MinValue));
        }
    }
}
