using System;
using ClassicUO.Assets;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes
{
    public sealed class LegacyChunkItemEligibilityTests
    {
        internal static Item Ground(World world, Chunk chunk)
        {
            Item item = world.Writer.UpsertWorldItem(0x40007B10, 1, 0, 1, 1001, 1000, 0,
                Direction.North, 0, Flags.None, 0, out _, out _);
            item.TileChunk = chunk;
            item.AlphaSnap = false;
            item.AlphaHue = 255;
            item.AllowedToDraw = true;
            return item;
        }

        [Fact]
        public void ReasonMatrix()
        {
            var world = new World();
            var chunk = new Chunk(world);
            Item item = Ground(world, chunk);
            var data = new StaticTiles { Height = 1 };
            Assert.Equal(1, ChunkItemRules.LegacyReason(null, chunk, ref data, 100, 100, false, 150, null, null));
            Assert.Equal(0, ChunkItemRules.LegacyReason(item, chunk, ref data, 100, 100, false, 150, null, null));
            foreach (TileFlag flag in new[] { TileFlag.Internal, TileFlag.Foliage, TileFlag.Animation, TileFlag.Translucent })
            {
                data.Flags = flag;
                Assert.Equal(1, ChunkItemRules.LegacyReason(item, chunk, ref data, 100, 100, false, 150, null, null));
            }
            data.Flags = TileFlag.LightSource;
            Assert.Equal(0, ChunkItemRules.LegacyReason(item, chunk, ref data, 100, 100, false, 150, null, null));
            Assert.Equal(1, ChunkItemRules.LegacyReason(item, new Chunk(world), ref data, 100, 100, false, 150, null, null));
            Assert.Equal(1, ChunkItemRules.LegacyReason(item, chunk, ref data, 100, 100, false, 150, null, null, true));
            item.AllowedToDraw = false;
            Assert.Equal(1, ChunkItemRules.LegacyReason(item, chunk, ref data, 100, 100, false, 150, null, null));
            item.AllowedToDraw = true;
            Assert.Equal(2, ChunkItemRules.LegacyReason(item, chunk, ref data, 100, 100, false, 150, item, null));
            Assert.Equal(2, ChunkItemRules.LegacyReason(item, chunk, ref data, 100, 100, false, 150, null, item));
            item.AlphaSnap = true;
            Assert.Equal(2, ChunkItemRules.LegacyReason(item, chunk, ref data, 100, 100, false, 150, null, null));
            item.AlphaSnap = false;
            item.ObjectHandlesStatus = ObjectHandlesStatus.OPEN;
            Assert.Equal(2, ChunkItemRules.LegacyReason(item, chunk, ref data, 100, 100, false, 150, null, null));
            item.ObjectHandlesStatus = ObjectHandlesStatus.NONE;
            item.AddMessage(new TextObject(world));
            Assert.Equal(2, ChunkItemRules.LegacyReason(item, chunk, ref data, 100, 100, false, 150, null, null));
            item.TextContainer.Clear();
            Item corpse = world.Writer.UpsertWorldItem(0x40007B12, 0x2006, 0, 1, 1001, 1000, 0,
                Direction.North, 0, Flags.None, 0, out _, out _);
            corpse.TileChunk = chunk;
            Assert.Equal(1, ChunkItemRules.LegacyReason(corpse, chunk, ref data, 100, 100, false, 150, null, null));
            Item multi = world.Writer.UpsertWorldItem(0x40007B13, 1, 0, 1, 1001, 1000, 0,
                Direction.North, 0, Flags.None, 2, out _, out _);
            multi.TileChunk = chunk;
            Assert.Equal(1, ChunkItemRules.LegacyReason(multi, chunk, ref data, 100, 100, false, 150, null, null));
            world.GetOrCreateItem(0x40007B11);
            world.Writer.PlaceInContainer(item.Serial, 1, 1, 0, 0, 0, 0x40007B11, out _);
            Assert.Equal(1, ChunkItemRules.LegacyReason(item, chunk, ref data, 100, 100, false, 150, null, null));
        }

        [Fact]
        public void RoofAndHeightLimits()
        {
            var world = new World();
            var chunk = new Chunk(world);
            Item item = Ground(world, chunk);
            var data = new StaticTiles { Flags = TileFlag.Roof, Height = 10 };
            Assert.Equal(0, ChunkItemRules.LegacyReason(item, chunk, ref data, 1, 0, false, item.PriorityZ + 10, null, null));
            Assert.Equal(1, ChunkItemRules.LegacyReason(item, chunk, ref data, 1, 0, true, 150, null, null));
            Assert.Equal(1, ChunkItemRules.LegacyReason(item, chunk, ref data, 0, 100, false, 150, null, null));
            Assert.Equal(1, ChunkItemRules.LegacyReason(item, chunk, ref data, 100, -1, false, 150, null, null));
            Assert.Equal(1, ChunkItemRules.LegacyReason(item, chunk, ref data, 100, 100, false, item.PriorityZ + 9, null, null));
            data.Flags = TileFlag.Bridge;
            Assert.Equal(0, ChunkItemRules.LegacyReason(item, chunk, ref data, 100, 100, false, item.PriorityZ + 5, null, null));
        }

        [Fact]
        public void TemporaryExclusionRecovery()
        {
            var world = new World();
            var chunk = new Chunk(world);
            Item item = Ground(world, chunk);
            using var cache = new LegacyItemCache();
            item.AlphaHue = 128;
            cache.Observe(item, 9, 2, false, 18);
            cache.Commit(chunk, 3, 1, 0);
            cache.NotePrepared(item, 2, false, 18);
            Assert.False(cache.Dirty);
            item.AlphaHue = 255;
            cache.NotePrepared(item, 0, false, 18);
            Assert.True(cache.Dirty);
            cache.Reset();
            cache.Observe(item, 9, 1, false, 18);
            cache.Commit(chunk, 3, 2, 0);
            for (int i = 0; i < 100; i++)
            {
                item.AlphaHue = (byte)i;
                cache.NotePrepared(item, 1, false, 18);
            }
            Assert.False(cache.Dirty);
            item.AlphaHue = 255;
            ItemOffsets.Push(world, item, new Vector3(1, 0, 0));
            var data = new StaticTiles();
            Assert.Equal(2, ChunkItemRules.LegacyReason(item, chunk, ref data, 100, 100, false, 150, null, null));
            ItemOffsets.Push(world, item, Vector3.Zero);
            Assert.Equal(0, ChunkItemRules.LegacyReason(item, chunk, ref data, 100, 100, false, 150, null, null));
        }
    }
}
