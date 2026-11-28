#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using ClassicUO.UnitTests.TestSupport;
using ClassicUO.Assets;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using ClassicUO.UnitTests.Ecs;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes
{
    [Collection("ChunkStaticTileDataCollection")]
    public sealed class LegacyChunkItemTransitionTests
    {
        // These fail if admission uses the current count, counts only eligible items/per chunk,
        // replay survives a missed prepare without validation, or runs keep a prior frame's entries.
        [Theory]
        [InlineData("add")]
        [InlineData("move")]
        [InlineData("hue")]
        [InlineData("delete")]
        public void MutationsDuring511BypassAreFreshOn512Reentry(string mutation)
        {
            using var scene = new Scene();
            Assert.False(scene.Frame(512)); // first prepare is ordinary
            Assert.True(scene.Frame(512));
            Assert.True(scene.Frame(512)); // warm resident snapshot
            scene.ShowBoundary = false;
            Assert.True(scene.Frame(511)); // previous pass still had 512
            Assert.False(scene.Frame(511));
            var target = scene.Items[20];
            switch (mutation)
            {
                case "add": scene.Add(0, 7, 7); break;
                case "move": scene.Update(target, 1, 6, 5, target.Hue); break;
                case "hue": scene.Update(target, 0, target.X & 7, target.Y & 7, 33); break;
                case "delete": scene.World.RemoveItem(target.Serial, true); break;
            }
            int count = mutation == "add" ? 512 : mutation == "delete" ? 510 : 511;
            Assert.False(scene.Frame(count)); // mutation was made while bypassed
            if (mutation == "add") Assert.True(scene.Frame(512));
            else
            {
                scene.ShowBoundary = true;
                if (mutation == "delete") scene.Add(0, 7, 7);
                Assert.False(scene.Frame(512));
                Assert.True(scene.Frame(512));
            }
            Assert.True(scene.Frame(512));
            Assert.True(scene.Check.Compared > 0);
            Assert.True(scene.Check.ServedItems > 0);
            Assert.Equal(0, scene.Check.Mismatches);
        }

        [Fact]
        public void FrameByFrame511512OscillationReusesStorageAndDoesNotRebuild()
        {
            using var scene = new Scene();
            scene.Frame(512);
            scene.Frame(512);
            // Warm checker/run storage and both directions before measuring.
            for (int i = 0; i < 20; i++)
            {
                scene.ShowBoundary = (i & 1) == 0;
                scene.Frame(scene.ShowBoundary ? 512 : 511);
            }
            var a = scene.Chunks[0].LegacyItems.Entries;
            var b = scene.Chunks[1].LegacyItems.Entries;
            int builds = scene.Builds;
            bool admissionsCorrect = true;
            long bytes = AllocationAssert.AtMost(0, () =>
            {
                for (int i = 0; i < 200; i++)
                {
                    scene.ShowBoundary = (i & 1) == 0;
                    bool admitted = scene.Frame(scene.ShowBoundary ? 512 : 511, verify: false);
                    admissionsCorrect &= admitted == !scene.ShowBoundary;
                }
            });
            Assert.True(admissionsCorrect);
            Assert.True(scene.StreamComplete);
            Assert.Equal(0, bytes);
            Assert.Equal(builds, scene.Builds);
            Assert.Same(a, scene.Chunks[0].LegacyItems.Entries);
            Assert.Same(b, scene.Chunks[1].LegacyItems.Entries);
            Assert.Equal(0, scene.Check.Mismatches);
        }

        // CPU integration of the production admission, merged tile walk, cache, extraction, run queue
        // and checker. Only atlas/device IO and scene constants are supplied as fixtures; live G1
        // covers GameScene wiring/native submissions. The boundary chunk's item is an exclusion,
        // proving the count is across chunks and before eligibility filtering.
        private sealed class Scene : IDisposable
        {
            public readonly World World = new World();
            public readonly Chunk[] Chunks;
            public readonly List<Item> Items = new List<Item>();
            public readonly LegacyChunkItemChecker Check = new LegacyChunkItemChecker();
            private readonly List<Item> _ordinary = new List<Item>(512);
            private readonly LegacyItemRuns _runs = new LegacyItemRuns();
            private readonly LegacyChunkItemBufferTests.Atlas _atlas = new LegacyChunkItemBufferTests.Atlas();
            private readonly ItemSpriteExtract _extract;
            private readonly StaticTiles[] _saved = Chunk.StaticTileData;
            private LegacyItemAdmission _admission;
            private uint _pass, _serial = 0x40050000;
            public bool ShowBoundary = true;
            public int Builds;
            public bool StreamComplete = true;

            public Scene()
            {
                Chunk.StaticTileData = new StaticTiles[0x10000];
                Chunks = new[] { new Chunk(World), new Chunk(World), new Chunk(World) };
                var (arts, _) = DynamicSpriteTests.ArtFixture();
                _extract = new ItemSpriteExtract(arts, null);
                for (int i = 0; i < 511; i++) Add(i % 2, (i / 2) % 8, (i / 16) % 8);
                Add(2, 0, 0);
                // Last chunk is never drawable, but its encountered item must still admit the cache.
                Items[511].AllowedToDraw = false;
            }

            public Item Add(int c, int x, int y)
            {
                Item item = World.Writer.UpsertWorldItem(_serial++, 0x0E75, 0, 1,
                    (ushort)(1000 + c * 8 + x), (ushort)(1000 + y), 0,
                    Direction.North, 0, Flags.None, 0, out _, out _);
                item.AlphaSnap = false;
                item.AlphaHue = 255;
                item.AllowedToDraw = true;
                Chunks[c].AddGameObject(item, x, y);
                Items.Add(item);
                return item;
            }

            public void Update(Item item, int c, int x, int y, ushort hue)
            {
                World.Writer.UpsertWorldItem(item.Serial, item.Graphic, 0, 1,
                    (ushort)(1000 + c * 8 + x), (ushort)(1000 + y), 0,
                    Direction.North, hue, Flags.None, 0, out _, out _);
                item.AlphaSnap = false;
                Chunks[c].AddGameObject(item, x, y);
            }

            private static ItemSpriteInput Input(Item item) => new ItemSpriteInput
            {
                Serial = item.Serial, Graphic = item.Graphic, Hue = item.Hue, Amount = item.Amount,
                X = item.X, Y = item.Y, Z = item.Z, OnGround = item.OnGround,
                AllowedToDraw = item.AllowedToDraw, AlphaHue = item.AlphaHue
            };

            private static int X(Item item) => (item.X - item.Y) * 22 - 22;
            private static int Y(Item item) => (item.X + item.Y) * 22 - (item.Z << 2) - 22;
            private static int Reason(Item item, Chunk chunk)
            {
                var data = new StaticTiles();
                return ChunkItemRules.LegacyReason(item, chunk, ref data, 100, 100, false, 150, null, null);
            }

            private void Build(Chunk chunk, LegacyItemCache cache)
            {
                Builds++;
                cache.BeginBuild();
                ulong merged = TileWalk.MergeCells(chunk);
                for (int x = 0; x < 8; x++)
                for (int y = 0; y < 8; y++)
                {
                    bool merge = (merged & 1UL << (x * 8 + y)) != 0;
                    var head = TileWalk.First(chunk, x, y);
                    if (head == null) continue;
                    var obj = TileWalk.StartTile(head, chunk, merge, false, out TileWalk walk, out TileListObject list);
                    for (; obj != null; obj = merge ? walk.Next() : list = list?.TNext)
                    {
                        if (obj is not Item item) continue;
                        int reason = Reason(item, chunk);
                        var input = Input(item);
                        if (reason == 0)
                            Assert.True(cache.TryBuildItem(item, in input, _extract, _atlas, false, X(item), Y(item), 456, false, 18));
                        else cache.Observe(item, x * 8 + y, reason, false, 18);
                    }
                }
                cache.Commit(chunk, 1, _pass, 0);
            }

            public bool Frame(int encountered, bool verify = true)
            {
                _pass++;
                _runs.Clear();
                _ordinary.Clear();
                bool admitted = _admission.BeginFrame(true);
                Check.BeginFrame(admitted);
                int count = 0, insert = 0;
                for (int c = 0; c < (ShowBoundary ? 3 : 2); c++)
                {
                    Chunk chunk = Chunks[c];
                    LegacyItemCache cache = null;
                    if (admitted)
                    {
                        cache = chunk.LegacyItems ??= new LegacyItemCache();
                        cache.BeginPrepare(_pass);
                        if (!cache.SnapshotHolds(chunk, 1) || cache.Dirty) Build(chunk, cache);
                    }
                    ulong merged = TileWalk.MergeCells(chunk);
                    for (int x = 0; x < 8; x++)
                    for (int y = 0; y < 8; y++)
                    {
                        int tile = x * 8 + y;
                        bool ready = cache != null;
                        if (ready)
                        {
                            var decision = cache.Decide(chunk, tile, 1, false, 0);
                            ready = decision != LegacyItemCache.TileCheck.Fallback &&
                                (decision != LegacyItemCache.TileCheck.Signatures || cache.Poll(tile, false, 18));
                        }
                        int cursor = cache?.TileStart[tile] ?? 0, end = cache?.TileStart[tile + 1] ?? 0;
                        bool merge = (merged & 1UL << tile) != 0;
                        var head = TileWalk.First(chunk, x, y);
                        if (head == null) continue;
                        var obj = TileWalk.StartTile(head, chunk, merge, false, out TileWalk walk, out TileListObject list);
                        for (; obj != null; obj = merge ? walk.Next() : list = list?.TNext)
                        {
                            if (obj is not Item item) continue;
                            count++;
                            _admission.ObserveItem();
                            int entry = cache?.FindEntry(item, ref cursor, end) ?? -1;
                            if (Reason(item, chunk) != 0) continue;
                            Check.Expect(item, insert);
                            if (ready && entry >= 0 && cache.EntryHolds(entry, false, 18))
                            {
                                Check.PlanResident(cache, entry, 0, 0);
                                var input = Input(item);
                                Check.Compare(cache, entry, in input, _extract, _atlas, false, X(item), Y(item), 456, 0, 0, false, 0, 0);
                                _runs.Queue(cache, entry, insert);
                            }
                            else
                            {
                                _ordinary.Add(item);
                                cache?.NoteWalked(tile);
                                insert++;
                            }
                        }
                    }
                }
                // Production queues during prepare, then submits during draw; never drain a run
                // while it can still coalesce with the next prepared item.
                for (int i = 0; i <= _ordinary.Count; i++)
                {
                    Drain(i);
                    if (i < _ordinary.Count) Check.Submit(_ordinary[i], i, false);
                }
                Check.EndFrame();
                StreamComplete &= encountered == count && _runs.NextInsert == int.MaxValue;
                if (verify)
                {
                    Assert.True(StreamComplete);
                    Assert.Equal(0, Check.Mismatches);
                }
                return admitted;
            }

            private void Drain(int insert)
            {
                while (_runs.Take(insert, out var run))
                    for (int i = run.EntryStart; i < run.EntryEnd; i++)
                    {
                        ref var entry = ref run.Cache.Entries[i];
                        Check.ObserveSlice(run.Cache, _atlas.Info.Texture, entry.First, entry.Count, 0, 0, insert);
                    }
            }

            public void Dispose()
            {
                foreach (var chunk in Chunks) chunk.LegacyItems?.Dispose();
                _runs.Dispose();
                Check.Dispose();
                Chunk.StaticTileData = _saved;
            }
        }
    }
}
#endif
