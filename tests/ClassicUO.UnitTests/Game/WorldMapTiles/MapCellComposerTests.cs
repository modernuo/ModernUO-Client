using System.IO;
using ClassicUO.Assets;
using ClassicUO.UnitTests.Assets;
using ClassicUO.Utility;
using FluentAssertions;
using Uo.Pack;
using Uo.Pack.WorldMap;
using Xunit;
using Xunit.Abstractions;

namespace ClassicUO.UnitTests.Game.WorldMapTiles
{
    public class MapCellComposerTests
    {
        private const int Stride = 11; // wider than a block, so a stride mistake shows
        private const ushort Grass = 3, Cave = 4, Wall = 10, Roof = 11, Hidden = 12, Wings = 13;

        private sealed class Block
        {
            public readonly LandCell[] Land = new LandCell[64];
            public readonly ushort[] Colors = new ushort[Stride * 8];
            public readonly sbyte[] Heights = new sbyte[Stride * 8];
            public readonly bool[] StaticWon = new bool[Stride * 8];
            public readonly List<StaticCell> Statics = new();

            private readonly MapPalette _palette;

            public Block()
            {
                var radar = new ushort[0x4000 + 16];
                radar[Grass] = 0x0100;
                radar[Cave] = 0x0200;
                radar[0x4000 + Wall] = 0x0300;
                radar[0x4000 + Roof] = 0x0400;
                radar[0x4000 + Hidden] = 0x0500;
                radar[0x4000 + Wings] = 0x0600;

                var landFlags = new ushort[16];
                landFlags[Cave] = (ushort)TilePackFlags.NoDraw;

                var staticFlags = new ushort[16];
                staticFlags[Hidden] = (ushort)TilePackFlags.NoDraw;
                staticFlags[Wings] = (ushort)TilePackFlags.NoDrawUnlessGargoyle;

                _palette = new MapPalette(radar, static hue => (ushort)(0x1000 + hue), landFlags, staticFlags);

                for (int i = 0; i < 64; i++)
                {
                    Land[i].TileId = Grass;
                }
            }

            public void SetLand(int x, int y, ushort id, sbyte z) => Land[y * 8 + x] = new LandCell { TileId = id, Z = z };

            public void Add(int x, int y, ushort graphic, sbyte z, ushort hue = 0) =>
                Statics.Add(new StaticCell { Graphic = graphic, X = (byte)x, Y = (byte)y, Z = z, Hue = hue });

            public (int Color, int Height, bool StaticWon) Compose(int x, int y, bool gargoyle = false)
            {
                // the outputs start dirty: every cell of the block must be written
                Array.Fill(Colors, (ushort)0x7FFF);
                Array.Fill(Heights, (sbyte)99);
                Array.Fill(StaticWon, true);
                MapCellComposer.ComposeBlock(Land, Statics.ToArray(), _palette, gargoyle, Colors, Heights, Stride, StaticWon);
                int i = y * Stride + x;

                return (Colors[i], Heights[i], StaticWon[i]);
            }
        }

        [Fact]
        public void Land_Fills_The_Block_At_The_Stride_And_Nothing_Else()
        {
            var block = new Block();
            block.SetLand(7, 7, Grass, -3);

            block.Compose(7, 7).Should().Be((0x8100, -3, false));
            block.Compose(0, 0).Should().Be((0x8100, 0, false));

            for (int y = 0; y < 8; y++)
            {
                for (int x = 8; x < Stride; x++)
                {
                    block.Colors[y * Stride + x].Should().Be(0x7FFF);
                    block.Heights[y * Stride + x].Should().Be(99);
                    block.StaticWon[y * Stride + x].Should().BeTrue();
                }
            }
        }

        [Fact]
        public void Highest_Static_Wins_And_Later_One_Wins_A_Tie()
        {
            var block = new Block();
            block.Add(2, 1, Wall, 5);
            block.Add(2, 1, Wall, 9);
            block.Add(2, 1, Roof, 9);
            block.Add(2, 1, Wall, 8);

            block.Compose(2, 1).Should().Be((0x8400, 9, true));
            block.Compose(1, 2).Should().Be((0x8100, 0, false));
        }

        [Fact]
        public void Static_Level_With_Land_Wins()
        {
            var block = new Block();
            block.SetLand(0, 0, Grass, 10);
            block.Add(0, 0, Wall, 10);

            block.Compose(0, 0).Should().Be((0x8300, 10, true));
        }

        [Fact]
        public void Static_Below_Land_Is_Hidden()
        {
            var block = new Block();
            block.SetLand(0, 0, Grass, 10);
            block.Add(0, 0, Wall, 9);

            block.Compose(0, 0).Should().Be((0x8100, 10, false));
        }

        [Fact]
        public void NoDraw_Land_Never_Hides_A_Static()
        {
            var block = new Block();
            block.SetLand(3, 3, Cave, 30);
            block.Add(3, 3, Wall, 20);

            block.Compose(3, 3).Should().Be((0x8300, 20, true));
        }

        [Fact]
        public void Statics_On_NoDraw_Land_Still_Compete_By_Height()
        {
            var block = new Block();
            block.SetLand(3, 3, Cave, 30);
            block.Add(3, 3, Roof, 20);
            block.Add(3, 3, Wall, 10);

            block.Compose(3, 3).Should().Be((0x8400, 20, true));
        }

        [Fact]
        public void NoDraw_Land_Alone_Keeps_Its_Radar_Colour()
        {
            var block = new Block();
            block.SetLand(3, 3, Cave, 30);
            block.Add(3, 3, Hidden, 40);

            block.Compose(3, 3).Should().Be((0x8200, 30, false));
        }

        [Fact]
        public void Hued_Static_Uses_The_Hue_Colour()
        {
            var block = new Block();
            block.Add(0, 0, Wall, 1, hue: 33);

            block.Compose(0, 0).Should().Be((0x8000 | (0x1000 + 33), 1, true));
        }

        [Fact]
        public void Gargoyle_Only_Statics_Show_For_Gargoyles_Only()
        {
            var block = new Block();
            block.Add(0, 0, Wings, 1);

            block.Compose(0, 0).Should().Be((0x8100, 0, false));
            block.Compose(0, 0, gargoyle: true).Should().Be((0x8600, 1, true));
        }

        [Fact]
        public void Undrawable_And_Unknown_Statics_Are_Skipped()
        {
            var block = new Block();
            block.Add(0, 0, Hidden, 5);
            block.Add(0, 0, 500, 5); // no tile data

            block.Compose(0, 0, gargoyle: true).Should().Be((0x8100, 0, false));
        }

        [Theory]
        [InlineData(5, 6, 0.8f)]
        [InlineData(6, 5, 1.25f)]
        [InlineData(5, 5, 1f)]
        public void Shade_Uses_The_South_West_Neighbour(int z, int southWest, float factor)
        {
            // red 16, green 8, blue 31 (5 bits each): 0x83, 0x41, 0xFF
            const ushort color = 0x8000 | (16 << 10) | (8 << 5) | 31;

            uint expected = 0xFF00_0000u
                | (uint)Math.Min(255f, 0x83 * factor)
                | (uint)Math.Min(255f, 0x41 * factor) << 8
                | (uint)Math.Min(255f, 0xFF * factor) << 16;

            MapCellComposer.Shade(color, (sbyte)z, (sbyte)southWest).Should().Be(expected);
        }
    }

    // Every cell of real facets against the world map image as WorldMapGump.LoadMap builds it (kept below as the oracle).
    // The one intended difference: land that is never drawn no longer hides a static below it. Pack: see TileDrawOracleTests.
    public class MapCellComposerPackTests
    {
        private readonly ITestOutputHelper _output;

        public MapCellComposerPackTests(ITestOutputHelper output) => _output = output;

        [TileDataPackFact]
        public void Composed_Cells_Match_The_Old_Image_Except_Where_Hidden_Land_Met_A_Static()
        {
            string dir = TileDrawOracleTests.PackDir();
            using var pack = PackAssets.Open(dir);
            ClientVersionHelper.IsClientVersionValid(pack.Manifest.SourceClientVersion, out var version).Should().BeTrue();
            var files = new UOFileManager(version, Path.GetTempPath(), pack);
            files.TileData.Load();
            files.Hues.Load();
            files.Maps.Load();

            var hues = files.Hues;
            var palette = new MapPalette(
                hues.RadarCol,
                hue => hues.GetColor16(16384, hue),
                files.TileData.LandData.Select(t => (ushort)t.PackFlags).ToArray(),
                files.TileData.StaticData.Select(t => (ushort)t.PackFlags).ToArray());

            var small = pack.Manifest.Facets.Where(f => f.Index > 1).OrderBy(f => f.Width * f.Height).First();

            foreach (int map in new[] { 0, 1, small.Index })
            {
                CompareFacet(files, palette, map);
            }
        }

        private void CompareFacet(UOFileManager files, in MapPalette palette, int map)
        {
            var maps = files.Maps;
            var hues = files.Hues;
            var staticData = files.TileData.StaticData;
            int width = maps.MapsDefaultSize[map, 0], height = maps.MapsDefaultSize[map, 1];
            int blocksX = maps.MapBlocksSize[map, 0], blocksY = maps.MapBlocksSize[map, 1];
            int regionBlocks = maps.RegionBlocks(map);
            int cells = blocksX * 8 * blocksY * 8, stride = blocksX * 8;

            var oldColors = new uint[cells];
            var oldZ = new sbyte[cells];
            var colors = new ushort[cells];
            var heights = new sbyte[cells];
            var staticWon = new bool[cells];
            var met = new bool[cells]; // never-drawn land with a drawable static on it

            for (int rx = 0; rx * regionBlocks < blocksX; ++rx)
            {
                for (int ry = 0; ry * regionBlocks < blocksY; ++ry)
                {
                    var region = maps.ReadRegion(map, rx, ry);

                    if (region == null)
                    {
                        continue;
                    }

                    for (int lx = 0; lx < region.BlocksW; ++lx)
                    {
                        for (int ly = 0; ly < region.BlocksH; ++ly)
                        {
                            if (!region.TryGetBlock(lx, ly, out var block))
                            {
                                continue;
                            }

                            int origin = (ry * regionBlocks + ly) * 8 * stride + (rx * regionBlocks + lx) * 8;

                            MapCellComposer.ComposeBlock(block.Land, block.Statics, palette, false,
                                colors.AsSpan(origin), heights.AsSpan(origin), stride, staticWon.AsSpan(origin));

                            for (int i = 0; i < 64; i++)
                            {
                                int at = origin + (i >> 3) * stride + (i & 7);
                                ushort color = (ushort)(0x8000 | hues.GetRadarColorData(block.Land[i].TileId));
                                oldColors[at] = HuesHelper.Color16To32(color) | 0xFF_00_00_00;
                                oldZ[at] = block.Land[i].Z;
                            }

                            foreach (ref readonly var sb in block.Statics)
                            {
                                if (sb.Graphic >= staticData.Length || !TileDraw.Static(staticData[sb.Graphic].PackFlags, false))
                                {
                                    continue;
                                }

                                int at = origin + sb.Y * stride + sb.X;
                                var land = block.Land[sb.Y * 8 + sb.X].TileId;

                                if (!TileDraw.Land(files.TileData.LandData[land].PackFlags))
                                {
                                    met[at] = true;
                                }

                                if (sb.Z >= oldZ[at])
                                {
                                    var color = (ushort)(0x8000 | (sb.Hue != 0 ? hues.GetColor16(16384, sb.Hue) : hues.GetRadarColorData(sb.Graphic + 0x4000)));
                                    oldColors[at] = HuesHelper.Color16To32(color) | 0xFF_00_00_00;
                                    oldZ[at] = sb.Z;
                                }
                            }
                        }
                    }

                    maps.ReleaseRegion(region);
                }
            }

            int metCells = 0, differed = 0, shadedDiffered = 0, unexpected = 0;

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int at = y * stride + x, sw = at + stride - 1;
                    bool same = oldZ[at] == heights[at]
                                && oldColors[at] == (colors[at] == 0 ? 0 : MapCellComposer.Shade(colors[at], 0, 0));

                    // the old image leaves its outer ring unshaded
                    bool shaded = x > 0 && y > 0 && x < width - 1 && y < height - 1;
                    uint old = shaded ? OldShade(oldColors[at], oldZ[at], oldZ[sw]) : oldColors[at];
                    uint now = colors[at] == 0 ? 0 : MapCellComposer.Shade(colors[at], heights[at], shaded ? heights[sw] : heights[at]);

                    if (met[at])
                    {
                        metCells++;
                        differed += same ? 0 : 1;

                        if (!staticWon[at] && unexpected++ < 10)
                        {
                            _output.WriteLine($"map {map} ({x},{y}): no static won on hidden land");
                        }
                    }
                    else if (!same && unexpected++ < 10)
                    {
                        _output.WriteLine($"map {map} ({x},{y}): colour or height differs");
                    }

                    if (old != now)
                    {
                        shadedDiffered++;

                        // a changed height also changes the shade of the cell north-east of it
                        if (!met[at] && !(shaded && met[sw]) && unexpected++ < 10)
                        {
                            _output.WriteLine($"map {map} ({x},{y}): shaded pixel {old:X8} became {now:X8}");
                        }
                    }
                }
            }

            _output.WriteLine($"map {map} {width}x{height}: {metCells} cells where hidden land met a static, {differed} differ in colour or height, " +
                              $"{shadedDiffered} shaded pixels differ, {unexpected} unexpected");
            unexpected.Should().Be(0);
        }

        // WorldMapGump.LoadMap's shading pass, one pixel
        private static uint OldShade(uint cc, sbyte z0, sbyte z1)
        {
            const float MAG_0 = 80f / 100f;
            const float MAG_1 = 100f / 80f;

            byte r = (byte)(cc & 0xFF);
            byte g = (byte)((cc >> 8) & 0xFF);
            byte b = (byte)((cc >> 16) & 0xFF);
            byte a = (byte)((cc >> 24) & 0xFF);

            if (z0 == z1 || cc == 0 || (r == 0 && g == 0 && b == 0))
            {
                return cc;
            }

            float mag = z0 < z1 ? MAG_0 : MAG_1;
            r = (byte)Math.Min(0xFF, r * mag);
            g = (byte)Math.Min(0xFF, g * mag);
            b = (byte)Math.Min(0xFF, b * mag);

            return (uint)(r | (g << 8) | (b << 16) | (a << 24));
        }
    }
}
