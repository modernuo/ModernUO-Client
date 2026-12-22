using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using ClassicUO.Assets;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Game.UI.Gumps.WorldMapTiles;
using ClassicUO.Graphics;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Assets;
using ClassicUO.Utility;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Uo.Buffers;
using Uo.Pack;
using Uo.Pack.WorldMap;
using Xunit;
using Xunit.Abstractions;

namespace ClassicUO.UnitTests.Game.WorldMapTiles
{
    // The real builder on made-up regions.
    [Collection("CachePool")] // one test reads the global log
    public class MapTileBuilderTests
    {
        private const int Side = 512;

        [Fact]
        public void One_To_One_Tiles_Shade_Across_Regions_And_Leave_The_Ring_Alone()
        {
            var map = new FakeRegions(1500, 1100);
            using var rig = new Rig(map);

            for (int ty = 0; ty < 3; ty++)
            for (int tx = 0; tx < 3; tx++)
            {
                uint[] tile = rig.Finish(new MapTileKey(0, 0, (short)tx, (short)ty, false));
                Different(tile, (x, y) => map.Shaded(tx * Side + x, ty * Side + y)).Should().Be(0, $"tile {tx},{ty}");
            }

            map.Out.Should().Be(0);
        }

        [Theory, InlineData(1), InlineData(2), InlineData(3)]
        public void Coarse_Tiles_Are_The_Sharpened_Averages_Of_The_Cells(int level)
        {
            var map = new FakeRegions(5000, 1300);
            using var rig = new Rig(map);
            int scale = 1 << level, margin = MapLevels.SharpenMargin, side = Side + 2 * margin;
            var key = new MapTileKey(0, (sbyte)level, (short)(5000 / (Side * scale)), 0, false); // holds the facet's edge
            var averaged = new uint[side * side];

            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                averaged[y * side + x] = map.Mean((key.X * Side + x - margin) * scale, (y - margin) * scale, scale);
            }

            var expected = new uint[Side * Side];
            MapLevels.Sharpen(averaged, side, Side, Side, expected);
            uint[] tile = rig.Finish(key);

            Different(tile, (x, y) => expected[y * Side + x]).Should().Be(0);
            tile.Should().Contain(0u, "the tile reaches past the facet");
            map.Out.Should().Be(0);
        }

        [Fact]
        public void Coarse_Tile_Fills_In_From_The_Centre()
        {
            var map = new FakeRegions(4096, 2048);
            using var rig = new Rig(map);
            var key = new MapTileKey(0, 3, 0, 0, false);
            var pixels = new uint[Side * Side];
            var center = new Point(5 * 512 + 100, 2 * 512 + 100);

            long shown = 0;
            rig.Tiles.Build(key, center, true, ref shown, pixels).Should().Be(MapTileStep.Picture);

            for (int ry = 0; ry < 4; ry++)
            for (int rx = 0; rx < 8; rx++)
            {
                (pixels[(ry * 64 + 32) * Side + rx * 64 + 32] != 0).Should().Be(rx == 5 && ry == 2, $"region {rx},{ry}");
            }

            pixels[(2 * 64 + 10) * Side + 5 * 64 + 10].Should().Be(map.Mean((5 * 64 + 10) * 8, (2 * 64 + 10) * 8, 8), "averaged, not sharpened yet");
        }

        // Regions composed while an earlier picture still waited (wantPicture false) must show with the next one asked for,
        // also when that call adds only a region of the margin.
        [Fact]
        public void Regions_Built_While_A_Picture_Waited_Show_In_The_Next_One()
        {
            var map = new FakeRegions(7168, 4096);
            using var rig = new Rig(map);
            var key = new MapTileKey(0, 2, 1, 0, false); // 16 regions of its own, 8 + 4 around them
            var pixels = new uint[Side * Side];
            var center = new Point(2048 + 700, 700);
            long shown = 0;

            for (int i = 0; i < 16; i++)
            {
                rig.Tiles.Build(key, center, false, ref shown, pixels).Should().Be(MapTileStep.None);
            }

            rig.Tiles.Build(key, center, true, ref shown, pixels).Should().Be(MapTileStep.Picture, "its own regions are all there");
            Different(pixels, (x, y) => map.Mean(2048 + x * 4, y * 4, 4)).Should().Be(0);
            rig.Tiles.Build(key, center, true, ref shown, pixels).Should().Be(MapTileStep.None, "that picture is still right");
        }

        // Both workers start at the centre of the view. The coarse tile takes the averages the 1:1 tiles leave behind.
        [Fact]
        public void Coarse_Tile_Leaves_The_Regions_Of_Tiles_On_Screen_To_Them()
        {
            var map = new FakeRegions(1536, 512);
            using var rig = new Rig(map);
            var coarse = new MapTileKey(0, 3, 0, 0, false);
            MapTileKey left = new(0, 0, 0, 0, false), middle = left with { X = 1 };
            var pixels = new uint[Side * Side];
            long shown = 0;
            rig.Tiles.Expect(new[] { left, middle });

            // only region 2 is left for it
            rig.Tiles.Build(coarse, default, true, ref shown, pixels).Should().Be(MapTileStep.Picture);
            pixels[32 * Side + 160].Should().NotBe(0u);
            pixels[32 * Side + 32].Should().Be(0u);
            int reads = map.Reads;
            rig.Tiles.Build(coarse, default, true, ref shown, pixels).Should().Be(MapTileStep.Later);
            map.Reads.Should().Be(reads);

            rig.Finish(left);
            rig.Tiles.Build(coarse, default, true, ref shown, pixels).Should().Be(MapTileStep.Picture, "what it got from the 1:1 tile");
            rig.Finish(middle);
            reads = map.Reads;
            rig.Tiles.Build(coarse, default, true, ref shown, pixels).Should().Be(MapTileStep.Finished);
            map.Reads.Should().Be(reads);

            // off screen again: nobody else will build it
            using var second = new Rig(map);
            shown = 0;
            second.Tiles.Expect(new[] { left, middle });
            second.Tiles.Expect(default);
            second.Finish(coarse);
        }

        [Fact]
        public void Regions_Composed_For_A_Coarse_Tile_Serve_Half_Size_Tiles_On_Screen()
        {
            var map = new FakeRegions(1024, 1024);
            using var rig = new Rig(map);
            var half = new MapTileKey(0, 1, 0, 0, false);
            rig.Tiles.Expect(new[] { half });
            rig.Finish(new MapTileKey(0, 3, 0, 0, false));
            int reads = map.Reads;
            rig.Finish(half);
            map.Reads.Should().Be(reads);
        }

        // The coarsest tiles lie underneath: a tile with holes would cover them, black in RGB565.
        [Theory, InlineData(1), InlineData(2)]
        public void Unfinished_Tile_Never_Has_Holes(int level)
        {
            var map = new FakeRegions(7168, 4096);
            using var rig = new Rig(map);
            var key = new MapTileKey(0, (sbyte)level, 1, 1, false);
            var pixels = new uint[Side * Side];
            int pictures = 0;
            long shown = 0;
            MapTileStep step;

            do
            {
                step = rig.Tiles.Build(key, new Point(1500, 1500), true, ref shown, pixels);

                if (step != MapTileStep.None)
                {
                    pictures++;
                    pixels.Should().NotContain(0u, $"picture {pictures}");
                }
            } while (step != MapTileStep.Finished);

            pictures.Should().BeGreaterThan(1, "it shows something before its margin is there");
        }

        [Fact]
        public void Half_Size_Tile_Shows_Coarser_Averages_Until_Its_Own_Are_There()
        {
            var map = new FakeRegions(1024, 1024);
            using var rig = new Rig(map);
            rig.Finish(new MapTileKey(0, 3, 0, 0, false));
            var pixels = new uint[Side * Side];

            long shown = 0;
            rig.Tiles.Build(new MapTileKey(0, 1, 0, 0, false), new Point(100, 100), true, ref shown, pixels).Should().Be(MapTileStep.Picture);

            pixels[10 * Side + 10].Should().Be(map.Mean(20, 20, 2));
            pixels[300 * Side + 300].Should().Be(map.Mean(600, 600, 4), "region 1,1 has only its coarser averages");
        }

        [Fact]
        public void Regions_Are_Read_Again_Only_After_Their_Half_Size_Averages_Were_Dropped()
        {
            var map = new FakeRegions(7168, 4096);
            using var rig = new Rig(map);
            rig.Finish(new MapTileKey(0, 2, 0, 0, false));
            int reads = map.Reads;
            rig.Finish(new MapTileKey(0, 2, 0, 0, false));
            map.Reads.Should().Be(reads);

            for (short x = 0; x < 7; x++)
            {
                rig.Finish(new MapTileKey(0, 1, x, 1, false));
            }

            // 16 regions a tile at most, 256 KB each; the facet's own averages are 9.2 MB
            rig.Pool.OutstandingLength.Should().BeLessThanOrEqualTo(64 * 256 * 256 + 112 * (128 * 128 + 64 * 64));
            map.Out.Should().Be(0);
        }

        [Fact]
        public void Failed_Region_Is_Dark_And_Logged_Once()
        {
            var map = new FakeRegions(1536, 1024) { Broken = (1, 0) };
            using var rig = new Rig(map);
            uint[] broken = null, beside = null, coarse = null;
            string log = MapTileStoreTests.Logged(() =>
            {
                beside = rig.Finish(new MapTileKey(0, 0, 0, 0, false));
                broken = rig.Finish(new MapTileKey(0, 0, 1, 0, false));
                rig.Finish(new MapTileKey(0, 0, 2, 0, false));
                coarse = rig.Finish(new MapTileKey(0, 1, 0, 0, false));
            });

            broken.Should().OnlyContain(p => p == 0xFF000000);
            beside[5 * Side + 5].Should().Be(map.Shaded(5, 5));
            coarse[100 * Side + 400].Should().Be(0xFF000000);
            log.Split('\n').Count(l => l.Contains("region 1,0")).Should().Be(1);
            map.Out.Should().Be(0);
        }

        [Fact]
        public void Missing_Region_Is_Dark()
        {
            var map = new FakeRegions(1024, 512) { Missing = (1, 0) };
            using var rig = new Rig(map);

            rig.Finish(new MapTileKey(0, 0, 1, 0, false)).Should().OnlyContain(p => p == 0xFF000000);
        }

        [Fact]
        public void Two_Workers_Build_The_Same_Tiles_As_One()
        {
            var map = new FakeRegions(4096, 2048);
            var keys = new List<MapTileKey> { new(0, 3, 0, 0, false), new(0, 2, 0, 0, false), new(0, 2, 1, 0, false), new(0, 1, 0, 0, false), new(0, 1, 1, 1, false), new(0, 0, 2, 2, false) };
            uint[][] one, two = new uint[keys.Count][];

            using (var rig = new Rig(map))
            {
                one = keys.Select(k => rig.Finish(k)).ToArray();
            }

            using (var rig = new Rig(map))
            {
                Parallel.For(0, keys.Count, new ParallelOptions { MaxDegreeOfParallelism = 2 }, i => two[i] = rig.Finish(keys[i]));
            }

            for (int i = 0; i < keys.Count; i++)
            {
                two[i].AsSpan().SequenceEqual(one[i]).Should().BeTrue($"{keys[i]}");
            }

            map.Out.Should().Be(0);
        }

        // Out of memory for a 1:1 tile's buffer: its region is not left out of the coarse tile, whatever is asked for meanwhile.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_Tile_Without_A_Buffer_Gives_Its_Region_Back(bool requestMeanwhile)
        {
            var map = new FakeRegions(1024, 512);
            var started = new Queue<System.Threading.IThreadPoolWorkItem>();
            var textures = new MapTileStoreTests.FakeTextures(false);
            var pool = new NoFirstBuffer();
            var builder = new MapTileBuilder(map, new MapPalette(new ushort[0x8000], static h => h, new ushort[0x4000], new ushort[0x4000]));
            using var store = new MapTileStore(builder, textures, static () => { }, 32 << 20, pool, started.Enqueue);
            store.Reset(0, false);
            MapTileKey tile = new(0, 0, 0, 0, false), coarse = tile with { Level = 3 };
            pool.Failing = () =>
            {
                if (requestMeanwhile)
                {
                    store.Request([tile, coarse, tile with { X = 1 }], default, 2);
                }
            };
            MapTileStoreTests.Logged(() =>
            {
                store.Request([tile, coarse], default, 2);

                do
                {
                    while (started.TryDequeue(out System.Threading.IThreadPoolWorkItem worker))
                    {
                        worker.Execute();
                    }
                } while (store.UploadReady() != 0);
            }).Should().Contain("no buffer");

            store.TryGet(coarse, out GfxTexture texture).Should().BeTrue();
            textures.FirstPixel[texture].Should().NotBe(0u, "the coarse tile has the region too");
        }

        private sealed class NoFirstBuffer : ArrayPool<uint>
        {
            public Action Failing;

            public override uint[] Rent(int minimumLength)
            {
                Action failing = Failing;
                Failing = null;

                if (failing != null)
                {
                    failing();

                    throw new OutOfMemoryException("no buffer");
                }

                return new uint[minimumLength];
            }

            public override void Return(uint[] array, bool clearArray = false)
            {
            }
        }

        // The real store, builder and thread pool: tiles that wait for each other's regions must all come in the end.
        [Fact]
        public void Every_Wanted_Tile_Comes_Whatever_The_Workers_Wait_For()
        {
            var size = new Point(1536, 1024);
            var map = new FakeRegions(size.X, size.Y);
            var radar = new ushort[0x8000];
            var builder = new MapTileBuilder(map, new MapPalette(radar, static h => h, new ushort[0x4000], new ushort[0x4000]));
            using var layer = new MapTileLayer(new MapTileStore(builder, new MapTileStoreTests.FakeTextures(true), static () => { }));
            int draw = 0;

            for (int round = 0; round < 12; round++)
            {
                layer.Show(0, size, round % 2 == 0);
                float zoom = round % 3 == 0 ? 0.5f : round % 3 == 1 ? 1f : 0.25f;
                var center = new Point(300 + round * 80, 500);
                bool all = System.Threading.SpinWait.SpinUntil(() =>
                {
                    layer.Choose(center, new Rectangle(4, 4, 592, 592), zoom, false, out _);
                    layer.Update(layer.Gargoyle, ++draw, false);
                    bool there = layer.TryGet(new MapTileKey(0, 3, 0, 0, layer.Gargoyle), out _);

                    foreach (MapTileKey key in layer.Over)
                    {
                        there &= layer.TryGet(key, out _);
                    }

                    return there;
                }, 20000);

                all.Should().BeTrue($"round {round}");
            }
        }

        private static int Different(uint[] tile, Func<int, int, uint> expected)
        {
            int different = 0;

            for (int y = 0; y < Side; y++)
            for (int x = 0; x < Side; x++)
            {
                different += tile[y * Side + x] == expected(x, y) ? 0 : 1;
            }

            return different;
        }

        private sealed class Rig : IDisposable
        {
            public readonly TrackingPool Pool = new();
            public readonly IMapFacetTiles Tiles;

            public Rig(FakeRegions map)
            {
                var radar = new ushort[0x8000];

                for (int i = 0; i < radar.Length; i++)
                {
                    radar[i] = (ushort)(i * 2741 & 0x7FFF);
                }

                Tiles = new MapTileBuilder(map, new MapPalette(radar, static h => h, new ushort[0x4000], new ushort[0x4000]), Pool).Open(0, false);
            }

            public uint[] Finish(MapTileKey key, bool wantPicture = false) => MapTilePackTests.Finish(Tiles, key, wantPicture);

            public void Dispose()
            {
                Tiles.Dispose();
                Pool.Outstanding.Should().Be(0);
                Pool.BadReturns.Should().Be(0);
            }
        }

        // Land only: tile id and height are functions of the cell.
        private sealed class FakeRegions : IMapRegions
        {
            private readonly int _width, _height;
            private int _reads, _out;

            public (int, int) Broken = (-1, -1), Missing = (-1, -1);
            public int Reads => _reads;
            public int Out => _out;

            public FakeRegions(int width, int height) => (_width, _height) = (width, height);

            private static ushort Id(int x, int y) => (ushort)(x / 3 * 7 + y / 5 * 13 & 0xFFF);

            private static sbyte Z(int x, int y) => (sbyte)((x * 5 ^ y * 3) % 23);

            public uint Shaded(int x, int y)
            {
                if (x < 0 || y < 0 || x >= _width || y >= _height)
                {
                    return 0;
                }

                bool ring = x == 0 || y == 0 || x == _width - 1 || y == _height - 1;

                return MapCellComposer.Shade((ushort)(0x8000 | (Id(x, y) * 2741 & 0x7FFF)), Z(x, y), ring ? Z(x, y) : Z(x - 1, y + 1));
            }

            public uint Mean(int left, int top, int size)
            {
                var cells = new uint[size * size];

                for (int i = 0; i < cells.Length; i++)
                {
                    cells[i] = Shaded(left + i % size, top + i / size);
                }

                var mean = new uint[1];
                MapLevels.Average(cells, size, size, mean);

                return mean[0];
            }

            public Point FacetSize(int facet) => new(_width, _height);

            public MapLoader.RegionData Read(int facet, int rx, int ry)
            {
                if ((rx, ry) == Broken)
                {
                    throw new InvalidDataException("broken");
                }

                if ((rx, ry) == Missing)
                {
                    return null;
                }

                System.Threading.Interlocked.Increment(ref _reads);
                System.Threading.Interlocked.Increment(ref _out);
                // whole blocks, as in a pack; the facet may end inside one
                int blocksW = Math.Min(64, (_width - rx * Side + 7) / 8), blocksH = Math.Min(64, (_height - ry * Side + 7) / 8);
                int table = StructIo.SizeOf<FileHeader>() + StructIo.SizeOf<RegionHeader>();
                int length = table + blocksW * blocksH * (4 + 260);
                byte[] data = BufferPool.RentShared<byte>(length, LargeUse.Region);
                data.AsSpan(0, length).Clear();
                var header = new RegionHeader { BlocksW = (ushort)blocksW, BlocksH = (ushort)blocksH };
                MemoryMarshal.Write(data.AsSpan(StructIo.SizeOf<FileHeader>()), in header);

                for (int b = 0; b < blocksW * blocksH; b++)
                {
                    int at = table + blocksW * blocksH * 4 + b * 260;
                    MemoryMarshal.Write(data.AsSpan(table + b * 4), in at);

                    for (int i = 0; i < 64; i++)
                    {
                        int x = rx * Side + b % blocksW * 8 + i % 8, y = ry * Side + b / blocksW * 8 + i / 8;
                        var cell = new LandCell { TileId = Id(x, y), Z = Z(x, y) };
                        MemoryMarshal.Write(data.AsSpan(at + i * 4), in cell);
                    }
                }

                return new MapLoader.RegionData(0, data, length);
            }

            public void Release(MapLoader.RegionData region)
            {
                if (region != null)
                {
                    System.Threading.Interlocked.Decrement(ref _out);
                    BufferPool.ReturnShared(region.Release(), LargeUse.Region);
                }
            }
        }
    }

    [Collection("CachePool")] // reads the global log
    public class MapTileFacetTests
    {
        [Fact]
        public void A_Facet_With_Other_Regions_Is_Refused_With_One_Log_Line()
        {
            string root = Path.Combine(Path.GetTempPath(), "cuo-map-tiles", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);

            try
            {
                using var pack = PackAssets.OpenForTests(root);
                pack.Manifest.Facets.Add(new FacetInfo { Index = 0, Width = 1024, Height = 1024, BlocksX = 128, BlocksY = 128 });
                pack.Manifest.Facets.Add(new FacetInfo { Index = 2, Width = 1024, Height = 1024, BlocksX = 128, BlocksY = 128, RegionBlocks = 32 });
                var files = new UOFileManager(ClientVersion.CV_70130, root, pack);
                files.Maps.Load();
                bool usual = false, other = true;

                MapTileStoreTests.Logged(() => usual = MapTileBuilder.CanBuild(files.Maps, 0)).Should().NotContain("world map");
                string log = MapTileStoreTests.Logged(() => other = MapTileBuilder.CanBuild(files.Maps, 2));

                usual.Should().BeTrue();
                other.Should().BeFalse();
                log.Split('\n').Count(l => l.Contains("world map: map 2")).Should().Be(1);
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }
    }

    // Tiles through the real builder from a real pack, against today's image. Pack: see TileDrawOracleTests.
    public class MapTilePackTests
    {
        private const int Side = 512;
        private readonly ITestOutputHelper _output;

        public MapTilePackTests(ITestOutputHelper output) => _output = output;

        [TileDataPackFact]
        public void One_To_One_Tiles_Match_The_Old_Image()
        {
            using var pack = PackAssets.Open(TileDrawOracleTests.PackDir());
            UOFileManager files = Load(pack);
            var regions = new CountingRegions(new PackMapRegions(files.Maps));
            var small = pack.Manifest.Facets.Where(f => f.Index > 1).OrderBy(f => f.Width * f.Height).First();

            foreach ((int facet, bool gargoyle) in new[] { (0, false), (small.Index, true) })
            {
                Point size = regions.FacetSize(facet);
                var old = new uint[(size.X + 2) * (size.Y + 2)];
                GameObject.TestStaticData = files.TileData.StaticData;

                try
                {
                    WorldMapGump.BuildMapPixels(files.Maps, files.Hues, facet, gargoyle, old, new sbyte[old.Length]);
                }
                finally
                {
                    GameObject.TestStaticData = null;
                }

                bool[] hidden = HiddenLand(files, facet, size, true);
                using IMapFacetTiles tiles = new MapTileBuilder(regions, MapTileBuilder.PaletteOf(files)).Open(facet, gargoyle);
                int lastX = (size.X - 1) / Side, lastY = (size.Y - 1) / Side;
                int noDraw = 0, mismatches = 0;

                // both corners, and tiles beside each other in the middle of the land
                foreach ((int tx, int ty) in new[] { (0, 0), (lastX, lastY), (0, lastY), (2, 2), (1, 3), (2, 3), (3, 3) }.Where(t => t.Item1 <= lastX && t.Item2 <= lastY).Distinct())
                {
                    uint[] tile = Finish(tiles, new MapTileKey(facet, 0, (short)tx, (short)ty, gargoyle));

                    for (int i = 0; i < tile.Length; i++)
                    {
                        int x = tx * Side + i % Side, y = ty * Side + i / Side;
                        bool inside = x < size.X && y < size.Y;
                        int at = inside ? (y + 1) * (size.X + 2) + x + 1 : 0;
                        uint expected = !inside ? 0 : old[at] == 0 ? 0xFF000000 : old[at];

                        if (tile[i] != expected)
                        {
                            if (inside && (hidden[at] || hidden[at + size.X + 1]))
                            {
                                noDraw++;
                            }
                            else if (mismatches++ < 10)
                            {
                                _output.WriteLine($"map {facet} cell {x},{y}: {tile[i]:X8}, old {expected:X8}");
                            }
                        }
                    }
                }

                _output.WriteLine($"map {facet} gargoyle {gargoyle}: {noDraw} NoDraw cells differ, {mismatches} others");
                mismatches.Should().Be(0);
            }

            regions.Out.Should().Be(0);
        }

        [TileDataPackFact]
        public void Colour_Tables_Are_Built_Once_For_The_Loaded_Files()
        {
            using var pack = PackAssets.Open(TileDrawOracleTests.PackDir());
            UOFileManager files = Load(pack);
            MapPalette first = WorldMapGump.PaletteOf(files);

            WorldMapGump.PaletteOf(files).StaticFlags.Should().BeSameAs(first.StaticFlags);
            WorldMapGump.PaletteOf(files).LandFlags.Should().BeSameAs(first.LandFlags);
            WorldMapGump.PaletteOf(Load(pack)).StaticFlags.Should().NotBeSameAs(first.StaticFlags);
        }

        [TileDataPackFact]
        public void Coarsest_Tiles_Of_Felucca_Are_The_Averages_Of_The_One_To_One_Tiles()
        {
            using var pack = PackAssets.Open(TileDrawOracleTests.PackDir());
            UOFileManager files = Load(pack);
            var regions = new CountingRegions(new PackMapRegions(files.Maps));
            var builder = new MapTileBuilder(regions, MapTileBuilder.PaletteOf(files));

            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            uint[] left, right;

            using (IMapFacetTiles tiles = builder.Open(0, false))
            {
                left = Finish(tiles, new MapTileKey(0, 3, 0, 0, false));
                right = Finish(tiles, new MapTileKey(0, 3, 1, 0, false));
            }

            _output.WriteLine($"Felucca at 1:8, one thread: {System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} ms, {regions.Reads} regions read");

            // The two pictures joined, from 1:1 tiles of another run.
            Point size = regions.FacetSize(0);
            int width = 2 * Side + 2 * MapLevels.SharpenMargin, margin = MapLevels.SharpenMargin;
            var averaged = new uint[width * (Side + 2 * margin)];

            using (IMapFacetTiles tiles = builder.Open(0, false))
            {
                var mean = new uint[64 * 64];

                for (int ry = 0; ry * Side < size.Y; ry++)
                for (int rx = 0; rx * Side < size.X; rx++)
                {
                    MapLevels.Average(Finish(tiles, new MapTileKey(0, 0, (short)rx, (short)ry, false)), Side, 8, mean);

                    for (int y = 0; y < 64; y++)
                    {
                        mean.AsSpan(y * 64, 64).CopyTo(averaged.AsSpan((margin + ry * 64 + y) * width + margin + rx * 64));
                    }
                }
            }

            var expected = new uint[2 * Side * Side];
            MapLevels.Sharpen(averaged, width, 2 * Side, Side, expected);
            int different = 0;

            for (int y = 0; y < Side; y++)
            {
                for (int x = 0; x < Side; x++)
                {
                    different += left[y * Side + x] == expected[y * 2 * Side + x] ? 0 : 1;
                    different += right[y * Side + x] == expected[y * 2 * Side + Side + x] ? 0 : 1;
                }
            }

            different.Should().Be(0, "the seam between the tiles included");
            regions.Out.Should().Be(0);
        }

        // world_map_ground_textures on the real pack. Writes pictures to look at when CUO_MAP_TILE_PICTURES names a folder.
        [TileDataPackFact]
        public void Detail_Tiles_Show_Statics_And_Bare_Land_As_The_One_To_One_Tiles_Do()
        {
            using var pack = PackAssets.Open(TileDrawOracleTests.PackDir());
            UOFileManager files = Load(pack);
            files.Texmaps.Load();
            var regions = new CountingRegions(new PackMapRegions(files.Maps));
            string folder = Environment.GetEnvironmentVariable("CUO_MAP_TILE_PICTURES");

            foreach ((string name, int left, int top) in new[] { ("britain", 1400, 1560), ("coast", 1400, 1850) })
            foreach (int level in new[] { -1, -2, -3 })
            {
                var reader = new PackGroundTextures(files);
                var thumbnails = new GroundThumbnails(reader);
                MapGround ground = MapGround.Of(files, thumbnails);
                using IMapFacetTiles tiles = new MapTileBuilder(regions, MapTileBuilder.PaletteOf(files), ground: ground).Open(0, false);
                int scale = 1 << -level, cells = Side / scale;
                var times = new List<double>();
                var warm = new List<double>();
                int flat = 0, textured = 0;
                int across = 768 / scale, firstX = left / cells, firstY = top / cells;
                var picture = new uint[768 * 768];

                for (int ty = firstY; ty <= (top + across - 1) / cells; ty++)
                for (int tx = firstX; tx <= (left + across - 1) / cells; tx++)
                {
                    var key = new MapTileKey(0, (sbyte)level, (short)tx, (short)ty, false);
                    long start = System.Diagnostics.Stopwatch.GetTimestamp();
                    uint[] tile = Finish(tiles, key);
                    times.Add(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                    start = System.Diagnostics.Stopwatch.GetTimestamp();
                    Finish(tiles, key);
                    warm.Add(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);

                    uint[] whole = Finish(tiles, new MapTileKey(0, 0, (short)(tx * cells / Side), (short)(ty * cells / Side), false));

                    for (int cell = 0; cell < cells * cells; cell++)
                    {
                        int x = cell % cells, y = cell / cells;
                        uint first = tile[y * scale * Side + x * scale];
                        bool same = true;

                        for (int i = 1; i < scale * scale && same; i++)
                        {
                            same = tile[(y * scale + i / scale) * Side + x * scale + i % scale] == first;
                        }

                        if (same && first == whole[(ty * cells + y) % Side * Side + (tx * cells + x) % Side])
                        {
                            flat++;
                        }
                        else
                        {
                            textured++;
                        }
                    }

                    for (int i = 0; i < tile.Length; i++)
                    {
                        int x = tx * Side + i % Side - left * scale, y = ty * Side + i / Side - top * scale;

                        if ((uint)x < 768 && (uint)y < 768)
                        {
                            picture[y * 768 + x] = tile[i];
                        }
                    }
                }

                _output.WriteLine($"{name} {level}: first tile {times[0]:F1} ms, the others {string.Join(' ', times.Skip(1).Select(t => t.ToString("F1")))}, again {warm.Average():F1} ms; "
                    + $"{thumbnails.Made} thumbnails, {thumbnails.HeldBytes >> 10} KB, {reader.DecodedChunks} chunks decoded, {reader.HeldBytes >> 10} KB of them held; cells {flat} flat, {textured} textured");
                textured.Should().BeGreaterThan(1000);
                flat.Should().BeGreaterThan(1000);

                if (!string.IsNullOrEmpty(folder))
                {
                    Uo.Render.Png.Write(Path.Combine(folder, $"{name}_level{level}.png"), 768, 768, MemoryMarshal.AsBytes(picture.AsSpan()));
                }
            }

            int exist = Enumerable.Range(1, files.Texmaps.Count - 1).Count(files.Texmaps.Exists);
            int used = files.TileData.LandData.Where(t => TileDraw.Land(t.PackFlags) && files.Texmaps.Exists(t.TexID)).Select(t => t.TexID).Distinct().Count();
            _output.WriteLine($"{files.Texmaps.Count} texture ids, {exist} exist, {used} used by land tiles: {(files.Texmaps.Count * 8L + used * 360L) >> 10} KB at most");
            regions.Out.Should().Be(0);
        }

#if CUO_DEVTOOLS
        [TileDataPackFact]
        public void Checker_Finds_A_Changed_Cell()
        {
            using var pack = PackAssets.Open(TileDrawOracleTests.PackDir());
            UOFileManager files = Load(pack);
            int facet = pack.Manifest.Facets.Where(f => f.Index > 1).OrderBy(f => f.Width * f.Height).First().Index;
            GameObject.TestStaticData = files.TileData.StaticData;

            try
            {
                MapTilesCheck.OldImage old = MapTilesCheck.Build(files, facet, false);
                using IMapFacetTiles tiles = new MapTileBuilder(new PackMapRegions(files.Maps), MapTileBuilder.PaletteOf(files)).Open(facet, false);
                var key = new MapTileKey(facet, 0, 1, 1, false);
                uint[] tile = Finish(tiles, key);

                MapTilesCheck.Compare(key, tile, old, out int cells, out _, out int mismatches);
                (cells, mismatches).Should().Be((Side * Side, 0));

                int changed = Enumerable.Range(0, tile.Length).First(i => old.StaticOnHiddenLand[old.At(Side + i % Side, Side + i / Side)] == 0
                    && old.StaticOnHiddenLand[old.At(Side + i % Side - 1, Side + i / Side + 1)] == 0);
                tile[changed] ^= 1;
                MapTilesCheck.Compare(key, tile, old, out _, out _, out mismatches);
                mismatches.Should().Be(1);
                tile[changed] ^= 1;

                // Felucca has bare hidden land: a wrong colour there is no intended difference
                Point size = new Point(files.Maps.MapsDefaultSize[0, 0], files.Maps.MapsDefaultSize[0, 1]);
                old = MapTilesCheck.Build(files, 0, false);
                bool[] hidden = HiddenLand(files, 0, size, false);
                int bare = Enumerable.Range(0, hidden.Length - size.X - 2).First(i => hidden[i] && old.StaticOnHiddenLand[i] == 0
                    && old.StaticOnHiddenLand[i + size.X + 1] == 0);
                int x = bare % (size.X + 2) - 1, y = bare / (size.X + 2) - 1;
                key = new MapTileKey(0, 0, (short)(x / Side), (short)(y / Side), false);
                using IMapFacetTiles felucca = new MapTileBuilder(new PackMapRegions(files.Maps), MapTileBuilder.PaletteOf(files)).Open(0, false);
                tile = Finish(felucca, key);
                tile[y % Side * Side + x % Side] ^= 1;
                MapTilesCheck.Compare(key, tile, old, out _, out _, out mismatches);
                mismatches.Should().Be(1);
            }
            finally
            {
                GameObject.TestStaticData = null;
            }
        }
#endif

        internal static uint[] Finish(IMapFacetTiles tiles, MapTileKey key, bool wantPicture = false)
        {
            var pixels = new uint[Side * Side];
            long shown = 0;

            for (int i = 0; i < 1000; i++)
            {
                MapTileStep step = tiles.Build(key, default, wantPicture, ref shown, pixels);

                if (step == MapTileStep.Finished)
                {
                    return pixels;
                }

                if (step == MapTileStep.Later)
                {
                    System.Threading.Thread.Sleep(5); // the other worker has it
                }
            }

            throw new InvalidOperationException($"{key} never finished");
        }

        internal static UOFileManager Load(PackAssets pack)
        {
            ClientVersionHelper.IsClientVersionValid(pack.Manifest.SourceClientVersion, out var version).Should().BeTrue();
            var files = new UOFileManager(version, Path.GetTempPath(), pack);
            files.TileData.Load();
            files.Hues.Load();
            files.Maps.Load();

            return files;
        }

        // Cells of land that is never drawn, or only those with a static on them.
        private static bool[] HiddenLand(UOFileManager files, int facet, Point size, bool withStatic)
        {
            var hidden = new bool[(size.X + 2) * (size.Y + 2)];

            for (int ry = 0; ry * Side < size.Y; ry++)
            for (int rx = 0; rx * Side < size.X; rx++)
            {
                var region = files.Maps.ReadRegion(facet, rx, ry);

                for (int by = 0; by < region.BlocksH; by++)
                for (int bx = 0; bx < region.BlocksW; bx++)
                {
                    if (region.TryGetBlock(bx, by, out var block))
                    {
                        var covered = new HashSet<int>();

                        foreach (StaticCell s in block.Statics)
                        {
                            covered.Add(s.Y * 8 + s.X);
                        }

                        for (int i = 0; i < 64; i++)
                        {
                            int x = rx * Side + bx * 8 + i % 8, y = ry * Side + by * 8 + i / 8;
                            hidden[(y + 1) * (size.X + 2) + x + 1] = (!withStatic || covered.Contains(i))
                                && !TileDraw.Land(files.TileData.LandData[block.Land[i].TileId].PackFlags);
                        }
                    }
                }

                files.Maps.ReleaseRegion(region);
            }

            return hidden;
        }

        private sealed class CountingRegions : IMapRegions
        {
            private readonly IMapRegions _regions;
            public int Reads, Out;

            public CountingRegions(IMapRegions regions) => _regions = regions;

            public Point FacetSize(int facet) => _regions.FacetSize(facet);

            public MapLoader.RegionData Read(int facet, int rx, int ry)
            {
                Reads++;
                Out++;

                return _regions.Read(facet, rx, ry);
            }

            public void Release(MapLoader.RegionData region)
            {
                Out -= region == null ? 0 : 1;
                _regions.Release(region);
            }
        }
    }
}
