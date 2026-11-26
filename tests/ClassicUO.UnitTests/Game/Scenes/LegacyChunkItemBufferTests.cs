using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ClassicUO.Game;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Ecs;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Xunit;
using Uo.Buffers;

namespace ClassicUO.UnitTests.Game.Scenes
{
    [Collection(nameof(ClassicUO.UnitTests.Buffers.LargeBufferPoolCollection))]
    public sealed class LegacyChunkItemBufferTests
    {
        internal sealed class Atlas : ILegacySpriteSource
        {
            internal SpriteInfo Info;
            internal Atlas()
            {
                var texture = (Texture2D)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
                typeof(Texture2D).GetProperty(nameof(Texture2D.Width)).SetValue(texture, 2048);
                typeof(Texture2D).GetProperty(nameof(Texture2D.Height)).SetValue(texture, 2048);
                Info = new SpriteInfo { Texture = texture, UV = new Rectangle(123, 457, 44, 60) };
            }
            public ref readonly SpriteInfo Art(uint graphic) => ref Info;
            public Span<SpriteInfo> Frames(ushort body, byte group, byte dir, bool equip, bool corpse) => Span<SpriteInfo>.Empty;
        }

        private static void EqualQuad(in UltimaBatcher2D.PositionNormalTextureColor4 want, in UltimaBatcher2D.PositionNormalTextureColor4 got) =>
            Assert.True(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in want, 1)).SequenceEqual(
                MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in got, 1))));

        // Run the real screen-space batcher write without constructing a device or rasterizing.
        private static UltimaBatcher2D QuadBatcher(out UltimaBatcher2D.PositionNormalTextureColor4[] vertices)
        {
            var batcher = (UltimaBatcher2D)RuntimeHelpers.GetUninitializedObject(typeof(UltimaBatcher2D));
            vertices = new UltimaBatcher2D.PositionNormalTextureColor4[4];
            SetField(batcher, "_started", true);
            SetField(batcher, "_vertexInfo", vertices);
            SetField(batcher, "_textureInfo", new Texture2D[4]);
            return batcher;
        }

        private static void SetField(object target, string field, object value) =>
            target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);

        [Fact]
        public void DenseStorageReusesReturnedArrays()
        {
            var world = new World();
            var item = LegacyChunkItemEligibilityTests.Ground(world, new Chunk(world));
            using var cache = new LegacyItemCache();
            cache.Reserve(2048, 16);
            for (int i = 0; i < 2048; i++) cache.Observe(item, 0, 0, false, 18);
            var entries = cache.Entries;
            ref var instance = ref cache.Instances[0];
            cache.Reset();
            long allocated = LargeBufferPool.AllocatedBytes;
            cache.Reserve(2048, 16);
            for (int i = 0; i < 2048; i++) cache.Observe(item, 0, 0, false, 18);
            Assert.Same(entries, cache.Entries);
            Assert.True(Unsafe.AreSame(ref instance, ref cache.Instances[0]));
            Assert.Equal(allocated, LargeBufferPool.AllocatedBytes);
        }

        [Theory]
        [InlineData(-16777217, 300)]
        [InlineData(700, -16777217)]
        [InlineData(16777217, 300)]
        [InlineData(700, 16777217)]
        public void OriginalIntegerOutsideExactDomainFallsBack(int x, int y)
        {
            var world = new World();
            var item = LegacyChunkItemEligibilityTests.Ground(world, new Chunk(world));
            var (arts, _) = DynamicSpriteTests.ArtFixture();
            var extract = new ItemSpriteExtract(arts, null);
            var atlas = new Atlas();
            var input = DynamicSpriteTests.ItemCase("plain");
            using var cache = new LegacyItemCache();
            Assert.False(cache.TryBuildItem(item, in input, extract, atlas, false, x, y, 456f, false, 18));
            Assert.Equal(0, cache.InstanceCount);
            Assert.Equal(0, cache.RunCount);
            Assert.Equal(0, cache.Count);
            if (x == -16777217)
            {
                var batcher = QuadBatcher(out var vertices);
                extract.SelectDraw(batcher, atlas, in input, false, x - (-16777216), y, 456f);
                Assert.Equal(-1f, vertices[0].Position0.X);
            }
        }

        [Fact]
        public void PlaceholderIntegerOffsetOutsideExactDomainFallsBack()
        {
            var world = new World();
            var item = LegacyChunkItemEligibilityTests.Ground(world, new Chunk(world));
            var (arts, _) = DynamicSpriteTests.ArtFixture();
            var extract = new ItemSpriteExtract(arts, null);
            var atlas = new Atlas();
            atlas.Info.UV.Width = 46; // Placeholder subtracts one from the integer X before converting to float.
            var input = DynamicSpriteTests.ItemCase("missing");
            using var cache = new LegacyItemCache();
            Assert.False(cache.TryBuildItem(item, in input, extract, atlas, false, -16777216, 300, 456f, false, 18));
            Assert.Equal(0, cache.InstanceCount);
            Assert.Equal(0, cache.RunCount);
        }

        [Fact]
        public void InPlaceBuildMatchesOldQuad()
        {
            var world = new World();
            var chunk = new Chunk(world);
            var item = LegacyChunkItemEligibilityTests.Ground(world, chunk);
            var (arts, _) = DynamicSpriteTests.ArtFixture();
            var extract = new ItemSpriteExtract(arts, null);
            var atlas = new Atlas();
            using var cache = new LegacyItemCache();
            var batcher = QuadBatcher(out var vertices);
            foreach (string name in new[] { "plain", "hued", "partial", "hidden", "light", "missing", "coins" })
            {
                cache.Reset();
                var input = DynamicSpriteTests.ItemCase(name);
                Assert.True(cache.TryBuildItem(item, in input, extract, atlas, false, 700, 300, 455.5f, false, 18));
                SetField(batcher, "_numSprites", 0);
                extract.SelectDraw(batcher, atlas, in input, false, 700, 300, 455.5f);
                Assert.Equal(batcher.PendingSprites, cache.InstanceCount);
                for (int i = 0; i < cache.InstanceCount; i++)
                {
                    var expected = vertices[i];
                    var actual = default(UltimaBatcher2D.PositionNormalTextureColor4);
                    LegacySpriteInstance.Expand(in cache.Instances[i], ref actual);
                    EqualQuad(in expected, in actual);
                }
            }
            cache.Reset();
            atlas.Info.Texture = null;
            var missing = DynamicSpriteTests.ItemCase("plain");
            Assert.False(cache.TryBuildItem(item, in missing, extract, atlas, false, 700, 300, 455.5f, false, 18));
            Assert.Equal(0, cache.InstanceCount);
            Assert.Equal(0, cache.RunCount);
        }

        [Fact]
        public void StackOrderAndDepth()
        {
            var world = new World();
            var item = LegacyChunkItemEligibilityTests.Ground(world, new Chunk(world));
            var (arts, _) = DynamicSpriteTests.ArtFixture();
            var extract = new ItemSpriteExtract(arts, null);
            var atlas = new Atlas();
            var input = DynamicSpriteTests.ItemCase("stack");
            using var cache = new LegacyItemCache();
            Assert.True(cache.TryBuildItem(item, in input, extract, atlas, false, 700, 300, 455.5f, false, 18));
            Assert.Equal(2, cache.InstanceCount);
            Assert.Equal(695, cache.Instances[0].DestinationX);
            Assert.Equal(279, cache.Instances[0].DestinationY);
            Assert.Equal(700, cache.Instances[1].DestinationX);
            Assert.Equal(284, cache.Instances[1].DestinationY);
            Assert.Equal(456f, cache.Instances[0].Depth);
            Assert.Equal(456f, cache.Instances[1].Depth);
            Assert.Equal(1, cache.RunCount);
            Assert.Equal(2, cache.Runs[0].Count);
            Assert.Equal(2, cache.Entries[0].Count);
        }

        [Fact]
        public void WorldOffsetMatchesScreenPath()
        {
            var world = new World();
            var item = LegacyChunkItemEligibilityTests.Ground(world, new Chunk(world));
            var (arts, _) = DynamicSpriteTests.ArtFixture();
            var extract = new ItemSpriteExtract(arts, null);
            var atlas = new Atlas();
            using var cache = new LegacyItemCache();
            var batcher = QuadBatcher(out var vertices);
            var random = new Random(0xB002);
            for (int n = 0; n < 10000; n++)
            {
                int x = n == 0 ? 65535 : random.Next(65536), y = n == 0 ? 65535 : random.Next(65536);
                int z = random.Next(-128, 128);
                int wx = (x - y) * 22 - 22, wy = (x + y) * 22 - z * 4 - 22;
                int ox = n % 2 == 0 ? wx - random.Next(-5000, 5000) : random.Next(-5000000, 5000000);
                int oy = n % 2 == 0 ? wy - random.Next(-5000, 5000) : random.Next(-5000000, 5000000);
                var input = DynamicSpriteTests.ItemCase(n % 2 == 0 ? "stack" : "plain");
                cache.Reset();
                Assert.True(cache.TryBuildItem(item, in input, extract, atlas, false, wx, wy, n + 0.5f, false, 18));
                Assert.True(cache.OffsetIsExact(ox, oy));
                SetField(batcher, "_numSprites", 0);
                extract.SelectDraw(batcher, atlas, in input, false, wx - ox, wy - oy, n + 0.5f);
                Assert.Equal(batcher.PendingSprites, cache.InstanceCount);
                for (int i = 0; i < batcher.PendingSprites; i++)
                {
                    var expected = vertices[i];
                    var actual = default(UltimaBatcher2D.PositionNormalTextureColor4);
                    LegacySpriteInstance.Expand(in cache.Instances[i], ref actual);
                    actual.Position0.X -= ox; actual.Position0.Y -= oy;
                    actual.Position1.X -= ox; actual.Position1.Y -= oy;
                    actual.Position2.X -= ox; actual.Position2.Y -= oy;
                    actual.Position3.X -= ox; actual.Position3.Y -= oy;
                    EqualQuad(in expected, in actual);
                }
            }
            Assert.False(cache.OffsetIsExact(int.MaxValue, int.MinValue));
            cache.BeginBuild();
            atlas.Info.UV.Width = 1;
            var plain = DynamicSpriteTests.ItemCase("plain");
            Assert.False(cache.TryBuildItem(item, in plain, extract, atlas, false, 1 << 24, 0, 1, false, 18));
        }

        [Fact]
        public void ReplayResourcesReuseValidationUntilAtlasRetirement()
        {
            var world = new World();
            var chunk = new Chunk(world);
            var item = LegacyChunkItemEligibilityTests.Ground(world, chunk);
            var (arts, _) = DynamicSpriteTests.ArtFixture();
            var extract = new ItemSpriteExtract(arts, null);
            var atlas = new Atlas();
            var input = DynamicSpriteTests.ItemCase("plain");
            using var cache = new LegacyItemCache();
            Assert.True(cache.TryBuildItem(item, in input, extract, atlas, false, 700, 300, 1, false, 18));
            int epoch = ClassicUO.Renderer.Animations.AtlasPageClock.FreedEpoch;
            cache.SetSource(atlas, 1, epoch);
            cache.Commit(chunk, 1, 1, 0);
            var buffer = (DynamicVertexBuffer)RuntimeHelpers.GetUninitializedObject(typeof(DynamicVertexBuffer));
            typeof(LegacyItemCache).GetProperty(nameof(LegacyItemCache.Buffer)).SetValue(cache, buffer);
            try
            {
                Assert.True(cache.ResourcesLive());
                // Retirement publishes its epoch after disposing the page. Only that epoch requires a rescan.
                typeof(GraphicsResource).GetProperty(nameof(GraphicsResource.IsDisposed)).SetValue(atlas.Info.Texture, true);
                Assert.True(cache.ResourcesLive());
                ClassicUO.Renderer.Animations.AtlasPageClock.FreedEpoch++;
                Assert.False(cache.ResourcesLive());
                Assert.False(cache.ResourcesLive());
                Assert.True(cache.Dirty);
                // A rebuilt mirror must forget the failed validation, even in the same epoch.
                cache.BeginBuild();
                atlas = new Atlas();
                Assert.True(cache.TryBuildItem(item, in input, extract, atlas, false, 700, 300, 1, false, 18));
                cache.SetSource(atlas, 1);
                cache.Commit(chunk, 1, 2, 0);
                Assert.True(cache.ResourcesLive());
                typeof(GraphicsResource).GetProperty(nameof(GraphicsResource.IsDisposed)).SetValue(buffer, true);
                Assert.False(cache.ResourcesLive());
                // A page may retire while resolving a later sprite in a build, before SetSource stamps its epoch.
                typeof(GraphicsResource).GetProperty(nameof(GraphicsResource.IsDisposed)).SetValue(atlas.Info.Texture, true);
                cache.SetSource(atlas, 1);
                Assert.False(cache.ValidateResources(atlas, 1));
            }
            finally
            {
                ClassicUO.Renderer.Animations.AtlasPageClock.FreedEpoch = epoch;
                // CPU fixture has no native buffer to dispose.
                typeof(LegacyItemCache).GetProperty(nameof(LegacyItemCache.Buffer)).SetValue(cache, null);
            }
        }

        [Fact]
        public void AtlasRetirementAndChunkReuse()
        {
            Console.WriteLine($"Legacy cache sizes: entry={Unsafe.SizeOf<LegacyItemCache.Entry>()}, instance={Unsafe.SizeOf<LegacySpriteInstance>()}, run={Unsafe.SizeOf<LegacyItemCache.TextureRun>()}");
            var world = new World();
            var chunk = new Chunk(world);
            var item = LegacyChunkItemEligibilityTests.Ground(world, chunk);
            var (arts, _) = DynamicSpriteTests.ArtFixture();
            var extract = new ItemSpriteExtract(arts, null);
            var atlas = new Atlas();
            var input = DynamicSpriteTests.ItemCase("plain");
            using var cache = new LegacyItemCache();
            chunk.LegacyItems = cache;
            Assert.True(cache.TryBuildItem(item, in input, extract, atlas, false, 700, 300, 455.5f, false, 18));
            cache.SetSource(atlas, 1, 0);
            cache.Commit(chunk, 1, 1, 0);
            Assert.True(cache.ValidateResources(atlas, 1, 1)); // unrelated atlas page retired
            Assert.False(cache.ValidateResources(atlas, 2, 1)); // source replaced
            cache.SetSource(atlas, 2, 1);
            cache.Commit(chunk, 1, 2, 0);
            typeof(GraphicsResource).GetProperty(nameof(GraphicsResource.IsDisposed)).SetValue(atlas.Info.Texture, true);
            Assert.False(cache.ValidateResources(atlas, 2, 2));
            Assert.True(cache.Dirty);
            // CPU-only fixture: EnsureBuffer's upload/recreation and draw-state restoration require Task 5's device gate.
            // Dense chunk arrays and reference-bearing entries cannot survive reuse without bound.
            cache.Reserve(10000, 10000);
            for (int i = 0; i < 10000; i++) cache.Observe(item, 63, 1, false, 18);
            var retiredEntries = cache.Entries;
            chunk.ClearForReload();
            Assert.False(cache.Valid);
            Assert.Equal(0, cache.InstanceCount);
            Assert.Equal(0, cache.Count);
            Assert.Equal(0, cache.RunCount);
            Assert.True(cache.Instances.Length <= LegacyItemCache.RetainedInstanceCapacity);
            Assert.True(cache.Entries.Length <= LegacyItemCache.RetainedEntryCapacity);
            Assert.Null(cache.Entries[0].Item);
            foreach (var entry in retiredEntries) Assert.Null(entry.Item);
            chunk.Destroy();
            Assert.True(chunk.InPool);
            world.ChunkPool.Close();
            Assert.Empty(cache.Entries);
            Assert.True(cache.Instances.IsEmpty);
        }
    }
}
