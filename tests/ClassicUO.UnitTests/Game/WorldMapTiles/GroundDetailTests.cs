using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using ClassicUO.Assets;
using ClassicUO.Game.UI.Gumps.WorldMapTiles;
using ClassicUO.UnitTests.TestSupport;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Uo.Buffers;
using Uo.Pack;
using Uo.Pack.WorldMap;
using Xunit;

namespace ClassicUO.UnitTests.Game.WorldMapTiles
{
    // world_map_ground_textures: the detail levels through the real builder, on a made-up map and made-up textures.
    [Collection("CachePool")] // some read the global log
    public class GroundDetailTests
    {
        private const int Side = 512;
        private const ushort Grass = 3, Rock = 4, Plain = 5, NoSuchTexture = 6, Hidden = 7; // land tile ids
        private const ushort Roof = 0x100;

        [Theory, InlineData(-1), InlineData(-2), InlineData(-3)]
        public void Land_Cell_Uses_Its_Texture_And_Todays_Shading(int level)
        {
            // every slope: lower than, level with and higher than the south-west neighbour
            var map = new Map(1024, 1024) { Land = (x, y) => ((x + y) % 3 == 0 ? Rock : Grass, (sbyte)((x * 5 ^ y * 3) % 4)) };
            using var rig = new Rig(map);
            int scale = 1 << -level, cells = Side / scale;
            uint[] tile = rig.Finish(Key(level, 1, 1));
            var factors = new HashSet<float>();

            for (int y = 0; y < Side; y++)
            for (int x = 0; x < Side; x++)
            {
                int cx = cells + x / scale, cy = cells + y / scale;
                (ushort id, sbyte z) = map.Land(cx, cy);
                sbyte southWest = map.Land(cx - 1, cy + 1).Z;
                float factor = z < southWest ? 0.8f : z > southWest ? 1.25f : 1f;
                factors.Add(factor);
                uint expected = Shaded(Textures.Mean(rig.TextureOf(id), scale, x % scale, y % scale), factor);
                tile[y * Side + x].Should().Be(expected, "pixel {0},{1}", x, y);
            }

            factors.Should().HaveCount(3);
        }

        [Theory, InlineData(-1), InlineData(-2), InlineData(-3)]
        public void Static_Cell_Stays_One_Flat_Colour(int level)
        {
            var map = new Map(1024, 1024) { Land = (_, _) => (Grass, 0) };
            map.Statics.Add((20, 30, Roof, 10, 0));
            map.Statics.Add((22, 30, Roof, -10, 0)); // under the land
            using var rig = new Rig(map);
            int scale = 1 << -level;
            uint[] tile = rig.Finish(Key(level, 0, 0));

            Cell(tile, scale, 20, 30).Should().OnlyContain(p => p == MapCellComposer.Shade(Rig.Radar(0x4000 + Roof), 10, 0));
            Cell(tile, scale, 22, 30).Distinct().Should().HaveCountGreaterThan(1, "the land hides that one");
        }

        [Fact]
        public void Land_Without_A_Texture_Uses_Its_Radar_Colour()
        {
            var map = new Map(1024, 1024) { Land = (x, _) => (x % 2 == 0 ? Plain : NoSuchTexture, 0) };
            using var rig = new Rig(map);
            uint[] tile = rig.Finish(Key(-3, 1, 1));

            Cell(tile, 8, 4, 4).Should().OnlyContain(p => p == MapCellComposer.Shade(Rig.Radar(Plain), 0, 0));
            Cell(tile, 8, 5, 4).Should().OnlyContain(p => p == MapCellComposer.Shade(Rig.Radar(NoSuchTexture), 0, 0));
        }

        [Fact]
        public void NoDraw_Land_Never_Uses_Its_Texture()
        {
            var map = new Map(1024, 1024) { Land = (_, _) => (Hidden, 30) };
            map.Statics.Add((70, 70, Roof, 20, 0));
            using var rig = new Rig(map);
            uint[] tile = rig.Finish(Key(-3, 1, 1));

            rig.TextureOf(Hidden).Should().NotBe(0, "it has one");
            Cell(tile, 8, 0, 0).Should().OnlyContain(p => p == MapCellComposer.Shade(Rig.Radar(Hidden), 0, 0));
            Cell(tile, 8, 6, 6).Should().OnlyContain(p => p == MapCellComposer.Shade(Rig.Radar(0x4000 + Roof), 20, 30));
            rig.Textures.Reads.Should().Be(0);
        }

        [Fact]
        public void Thumbnail_Cache_Is_Bounded_By_The_Texture_Count()
        {
            // land tile ids go far past the textures there are
            var map = new Map(1024, 1024) { Land = (x, y) => ((ushort)((x + y * 64) % 0x4000), 0) };
            using var rig = new Rig(map, id => (ushort)(id % 600));

            for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < 4; i++)
            {
                rig.Finish(Key(-1, i % 2, i / 2));
                rig.Finish(Key(-3, i % 2, i / 2));
            }

            int existing = Enumerable.Range(1, rig.Textures.Count - 1).Count(id => rig.Textures.Size(id).X != 0);
            rig.Ground.Made.Should().Be(existing);
            rig.Textures.Reads.Should().Be(existing, "each is read once");
            rig.Ground.HeldBytes.Should().BeLessThanOrEqualTo(rig.Textures.Count * (8 + 336));
        }

        [Fact]
        public void Without_Textures_A_Detail_Tile_Is_The_Enlarged_One_To_One_Tile()
        {
            // the facet ends inside a block; tiles on both sides of the region seams at 512 and at the facet's edges
            var map = new Map(1100, 1090)
            {
                // the two cells around the corner that four regions share decide the shade of the one north-east of it
                Land = (x, y) => ((ushort)(x / 3 * 7 + y / 5 * 13 & 0xFFF), (x, y) switch { (511, 512) => (sbyte)40, (511, 513) => (sbyte)-40, _ => (sbyte)((x * 5 ^ y * 3) % 23) })
            };

            for (int i = 0; i < 4000; i++)
            {
                map.Statics.Add((i * 37 % 1100, i * 91 % 1090, (ushort)(i % 50), (sbyte)(i % 30), (ushort)(i % 3)));
            }

            using var rig = new Rig(map, _ => 0);

            foreach (int level in new[] { -1, -2, -3 })
            {
                int scale = 1 << -level, cells = Side / scale;

                foreach (int x in new[] { 0, 511, 512, 1024, 1099 })
                foreach (int y in new[] { 0, 511, 512, 1024, 1089 })
                {
                    MapTileKey key = Key(level, x / cells, y / cells);
                    uint[] tile = rig.Finish(key), flat = rig.Finish(Key(0, x / Side, y / Side));
                    int different = 0;

                    for (int i = 0; i < tile.Length; i++)
                    {
                        int cx = key.X * cells + i % Side / scale, cy = key.Y * cells + i / Side / scale;
                        different += tile[i] == flat[cy % Side * Side + cx % Side] ? 0 : 1;
                    }

                    different.Should().Be(0, $"{key}");
                }
            }

            map.Out.Should().Be(0);
        }

        [Fact]
        public void A_Texture_That_Cannot_Be_Read_Shows_The_Radar_Colour_And_One_Log_Line()
        {
            var map = new Map(1024, 1024) { Land = (x, _) => (x % 2 == 0 ? Grass : Rock, 0) };
            using var rig = new Rig(map);
            rig.Textures.Broken = true;
            uint[] tile = null;

            string log = MapTileStoreTests.Logged(() =>
            {
                tile = rig.Finish(Key(-2, 1, 1));
                rig.Finish(Key(-2, 2, 1));
            });

            log.Split("could not be read").Should().HaveCount(2);
            Cell(tile, 4, 4, 4).Should().OnlyContain(p => p == MapCellComposer.Shade(Rig.Radar(Grass), 0, 0));
            rig.Textures.Reads.Should().Be(2, "it is not tried again");

            // the map closes or changes facet: the next tiles read it again
            rig.Textures.Broken = false;
            rig.Ground.Rest();
            tile = rig.Finish(Key(-2, 1, 1));
            rig.Textures.Reads.Should().Be(4);
            Cell(tile, 4, 4, 4)[0].Should().Be(Textures.Mean(11, 4, 0, 0));
            rig.Ground.Rest();
            rig.Finish(Key(-2, 1, 1));
            rig.Textures.Reads.Should().Be(4, "those that could be read stay");
            rig.Textures.Awake = true; // no read since the last Rest, and the rig looks for one
        }

#if CUO_DEVTOOLS
        [Fact]
        public void Held_Bytes_Include_What_The_Texture_Reader_Keeps()
        {
            var map = new Map(1024, 1024) { Land = (_, _) => (Grass, 0) };
            using var rig = new Rig(map);
            long before = ((MapFacetTiles)rig.Tiles).HeldBytes;
            rig.Textures.HeldBytes = 3 << 20;
            (((MapFacetTiles)rig.Tiles).HeldBytes - before).Should().Be(3 << 20);
        }
#endif

        [Fact]
        public void A_Region_That_Cannot_Be_Read_Is_Dark()
        {
            var map = new Map(1024, 1024) { Land = (_, _) => (Grass, 0), Broken = true };
            using var rig = new Rig(map);
            uint[] tile = null;

            MapTileStoreTests.Logged(() => tile = rig.Finish(Key(-3, 1, 1))).Should().Contain("region 0,0 of map 0 could not be read");
            tile.Should().OnlyContain(p => p == 0xFF000000);
        }

        [Fact]
        public void Two_Workers_Make_The_Same_Tiles_As_One()
        {
            var map = new Map(1024, 1024) { Land = (x, y) => ((ushort)((x + y * 7) % 3000), (sbyte)(x % 5)) };
            MapTileKey[] keys = Enumerable.Range(0, 24).Select(i => Key(-1 - i % 3, i / 3 % 4, i / 12)).ToArray();
            uint[][] one, two = new uint[keys.Length][];

            using (var rig = new Rig(map, id => (ushort)(id % 600)))
            {
                one = keys.Select(k => rig.Finish(k)).ToArray();
            }

            using (var rig = new Rig(map, id => (ushort)(id % 600)))
            {
                Parallel.For(0, keys.Length, new ParallelOptions { MaxDegreeOfParallelism = 2 }, i => two[i] = rig.Finish(keys[i]));
                rig.Ground.Made.Should().BeLessThanOrEqualTo(rig.Textures.Count);
            }

            for (int i = 0; i < keys.Length; i++)
            {
                two[i].AsSpan().SequenceEqual(one[i]).Should().BeTrue($"{keys[i]}");
            }
        }

        // Closing and changing facet while the real builder is on detail tiles: no region, buffer or texture reader is left behind.
        [Fact]
        public void Reset_And_Dispose_Race_Two_Workers_On_Detail_Tiles()
        {
            var map = new Map(1024, 1024) { Land = (x, y) => ((ushort)((x + y * 7) % 3000), (sbyte)(x % 5)) };
            var pool = new TrackingPool();
            var random = new Random(5);
            int rounds = 0;
            var textures = new Textures();

            string log = MapTileStoreTests.Logged(() =>
            {
                long end = Stopwatch.GetTimestamp() + 2 * Stopwatch.Frequency;

                while (Stopwatch.GetTimestamp() < end || rounds < 4)
                {
                    rounds++;
                    // thumbnails start over, so that the workers read textures too
                    MapGround ground = Rig.GroundOf(textures, id => (ushort)(id % 600));
                    var uploaded = new MapTileStoreTests.FakeTextures(true);
                    var store = new MapTileStore(new MapTileBuilder(map, Rig.Palette, pool, ground), uploaded, () => { }, 16 << 19, pool);
                    store.Reset(0, false);
                    bool gargoyle = false;
                    var keys = new MapTileKey[8];

                    for (int i = 0, n = random.Next(1, 12); i < n; i++)
                    {
                        for (int k = 0; k < keys.Length; k++)
                        {
                            keys[k] = Key(random.Next(-3, 1), random.Next(2), random.Next(2)) with { Gargoyle = gargoyle };
                        }

                        store.Request(keys.Distinct().ToArray());
                        Thread.Sleep(random.Next(4));
                        store.UploadReady();

                        if (random.Next(4) == 0)
                        {
                            store.Reset(0, gargoyle = !gargoyle);
                        }
                    }

                    // The rounds above are over in milliseconds, before a slow machine has finished one tile. Some wait for a
                    // picture, so that closing also meets workers that got that far.
                    if (rounds % 4 == 1)
                    {
                        store.Request([Key(-1, 0, 0), Key(-2, 1, 0), Key(-3, 0, 1), Key(-1, 1, 1)]);
                        SpinWait.SpinUntil(() => store.UploadReady() != 0, 60000).Should().BeTrue("a tile that stays wanted is uploaded");
                    }

                    store.Dispose();
                    uploaded.Released.Should().Be(uploaded.Created);
                }

                SpinWait.SpinUntil(() => pool.Outstanding == 0 && map.Out == 0 && !textures.Awake, 60000);
            });

            log.Should().NotContain("failed").And.NotContain("could not be");
            pool.Outstanding.Should().Be(0);
            pool.BadReturns.Should().Be(0);
            map.Out.Should().Be(0);
            textures.Awake.Should().BeFalse("the last one out lets the reader rest");
        }

        [Fact]
        public void A_Tile_Whose_Textures_Are_There_Allocates_Nothing()
        {
            var map = new Map(1024, 1024) { Land = (x, y) => ((ushort)((x + y * 7) % 3000), (sbyte)(x % 5)), Reuse = true };
            using var rig = new Rig(map, id => (ushort)(id % 600));
            var pixels = new uint[Side * Side];
            long shown = 0;
            MapTileKey key = Key(-2, 1, 1);

            void Build() => rig.Tiles.Build(key, default, true, ref shown, pixels);

            Build();
            AllocationAssert.Zero(Build, operationsPerBatch: 20);
        }

        [Fact]
        public void Without_Ground_Textures_The_Builder_Refuses_Detail_Levels()
        {
            var map = new Map(1024, 1024) { Land = (_, _) => (Grass, 0) };
            using IMapFacetTiles tiles = new MapTileBuilder(map, Rig.Palette).Open(0, false);

            FluentActions.Invoking(() => MapTilePackTests.Finish(tiles, Key(-1, 0, 0))).Should().Throw<NotSupportedException>();
        }

        [Theory, InlineData(64, 64), InlineData(128, 128), InlineData(44, 44), InlineData(5, 3)]
        public void Average_Takes_Any_Size(int width, int height)
        {
            uint[] one = Enumerable.Repeat(0xFF102030u, width * height).ToArray();
            var result = new uint[64];
            GroundDetail.Average(one, width, height, 8, result);
            result.Should().OnlyContain(p => p == 0xFF102030);
        }

        private static MapTileKey Key(int level, int x, int y) => new(0, (sbyte)level, (short)x, (short)y, false);

        private static uint[] Cell(uint[] tile, int scale, int x, int y) =>
            Enumerable.Range(0, scale * scale).Select(i => tile[(y * scale + i / scale) * Side + x * scale + i % scale]).ToArray();

        private static uint Shaded(uint pixel, float factor)
        {
            uint C(int shift) => (uint)Math.Min(255f, ((pixel >> shift) & 0xFF) * factor);

            return 0xFF000000u | C(16) << 16 | C(8) << 8 | C(0);
        }

        private sealed class Rig : IDisposable
        {
            private readonly TrackingPool _pool = new();
            private readonly Func<ushort, ushort> _textureOf;
            public readonly Textures Textures = new();
            public readonly GroundThumbnails Ground;
            public readonly IMapFacetTiles Tiles;

            public Rig(Map map, Func<ushort, ushort> textureOf = null)
            {
                _textureOf = textureOf ?? (id => id switch { Grass => 11, Rock => 12, NoSuchTexture => Textures.Missing, Hidden => 13, _ => 0 });
                MapGround ground = GroundOf(Textures, _textureOf);
                Ground = ground.Thumbnails;
                Tiles = new MapTileBuilder(map, Palette, _pool, ground).Open(0, false);
            }

            public static MapGround GroundOf(Textures textures, Func<ushort, ushort> textureOf) =>
                new(Enumerable.Range(0, 0x4000).Select(i => textureOf((ushort)i)).ToArray(), new GroundThumbnails(textures));

            public static readonly MapPalette Palette = new
            (
                Enumerable.Range(0, 0x8000).Select(i => (ushort)(i * 2741 & 0x7FFF)).ToArray(),
                static h => h,
                Enumerable.Range(0, 0x4000).Select(i => i == Hidden ? (ushort)TilePackFlags.NoDraw : (ushort)0).ToArray(),
                new ushort[0x4000]
            );

            public static ushort Radar(int index) => (ushort)(0x8000 | Palette.Radar[index]);

            public ushort TextureOf(ushort land) => _textureOf(land);

            public uint[] Finish(MapTileKey key) => MapTilePackTests.Finish(Tiles, key);

            public void Dispose()
            {
                Textures.Awake.Should().Be(Textures.Reads != 0);
                Tiles.Dispose();
                Textures.Awake.Should().BeFalse();
                _pool.Outstanding.Should().Be(0);
                _pool.BadReturns.Should().Be(0);
            }
        }

        private sealed class Textures : IGroundTextures
        {
            public const ushort Missing = 14;
            private int _reads;

            public volatile bool Awake, Broken;
            public int Reads => _reads;
            public int Count => 500;
            public long HeldBytes { get; set; }

            // two sizes, as in the client's data, and some ids without a texture
            public Point Size(int id) => id % 14 == 0 ? Point.Zero : new Point(id % 2 == 0 ? 64 : 128, id % 2 == 0 ? 64 : 128);

            public long Place(int id) => -id;

            public void Read(int id, Span<uint> pixels)
            {
                Interlocked.Increment(ref _reads);
                Awake = true;

                if (Broken)
                {
                    throw new InvalidDataException("broken");
                }

                int side = Size(id).X;
                pixels.Length.Should().Be(side * side);

                for (int i = 0; i < pixels.Length; i++)
                {
                    pixels[i] = Pixel(id, i % side, i / side);
                }
            }

            public void Rest() => Awake = false;

            private static uint Pixel(int id, int x, int y) => (uint)(id << 24 | (x * 3 + id & 0xFF) << 16 | (y * 5 & 0xFF) << 8 | (x * y + id & 0xFF));

            public static uint Mean(int id, int side, int bx, int by)
            {
                int box = (id % 2 == 0 ? 64 : 128) / side;
                double r = 0, g = 0, b = 0;

                for (int y = by * box; y < (by + 1) * box; y++)
                for (int x = bx * box; x < (bx + 1) * box; x++)
                {
                    uint pixel = Pixel(id, x, y);
                    r += pixel & 0xFF;
                    g += pixel >> 8 & 0xFF;
                    b += pixel >> 16 & 0xFF;
                }

                uint Round(double sum) => (uint)Math.Floor(sum / (box * box) + 0.5);

                return 0xFF000000u | Round(b) << 16 | Round(g) << 8 | Round(r);
            }
        }

        private sealed class Map : IMapRegions
        {
            private readonly int _width, _height;
            private readonly Dictionary<(int, int), MapLoader.RegionData> _kept = new();
            private int _out;

            public Func<int, int, (ushort Id, sbyte Z)> Land;
            public readonly List<(int X, int Y, ushort Graphic, sbyte Z, ushort Hue)> Statics = new();
            public bool Broken, Reuse;

            public Map(int width, int height) => (_width, _height) = (width, height);

            public int Out => _out;

            public Point FacetSize(int facet) => new(_width, _height);

            public MapLoader.RegionData Read(int facet, int rx, int ry)
            {
                if (Broken)
                {
                    throw new InvalidDataException("broken");
                }

                if (Reuse && _kept.TryGetValue((rx, ry), out MapLoader.RegionData kept))
                {
                    return kept;
                }

                return Make(rx, ry);
            }

            private MapLoader.RegionData Make(int rx, int ry)
            {
                int blocksW = Math.Min(64, (_width - rx * Side + 7) / 8), blocksH = Math.Min(64, (_height - ry * Side + 7) / 8);
                int table = StructIo.SizeOf<FileHeader>() + StructIo.SizeOf<RegionHeader>();
                ILookup<int, (int X, int Y, ushort Graphic, sbyte Z, ushort Hue)> statics = Statics.Where(s => s.X / Side == rx && s.Y / Side == ry)
                    .ToLookup(s => s.Y % Side / 8 * blocksW + s.X % Side / 8);
                int length = table + blocksW * blocksH * (4 + 260) + statics.Sum(g => g.Count()) * 8;
                byte[] data = new byte[length];
                var header = new RegionHeader { BlocksW = (ushort)blocksW, BlocksH = (ushort)blocksH };
                MemoryMarshal.Write(data.AsSpan(StructIo.SizeOf<FileHeader>()), in header);
                int at = table + blocksW * blocksH * 4;

                for (int b = 0; b < blocksW * blocksH; b++)
                {
                    MemoryMarshal.Write(data.AsSpan(table + b * 4), in at);

                    for (int i = 0; i < 64; i++)
                    {
                        (ushort id, sbyte z) = Land(rx * Side + b % blocksW * 8 + i % 8, ry * Side + b / blocksW * 8 + i / 8);
                        var cell = new LandCell { TileId = id, Z = z };
                        MemoryMarshal.Write(data.AsSpan(at + i * 4), in cell);
                    }

                    ushort count = (ushort)statics[b].Count();
                    MemoryMarshal.Write(data.AsSpan(at + 256), in count);
                    at += 260;

                    foreach (var s in statics[b])
                    {
                        var cell = new StaticCell { Graphic = s.Graphic, X = (byte)(s.X % 8), Y = (byte)(s.Y % 8), Z = s.Z, Hue = s.Hue };
                        MemoryMarshal.Write(data.AsSpan(at), in cell);
                        at += 8;
                    }
                }

                var region = new MapLoader.RegionData(0, data, length);

                if (Reuse)
                {
                    _kept[(rx, ry)] = region;
                }
                else
                {
                    Interlocked.Increment(ref _out);
                }

                return region;
            }

            public void Release(MapLoader.RegionData region)
            {
                if (region != null && !Reuse)
                {
                    Interlocked.Decrement(ref _out);
                }
            }
        }
    }
}
