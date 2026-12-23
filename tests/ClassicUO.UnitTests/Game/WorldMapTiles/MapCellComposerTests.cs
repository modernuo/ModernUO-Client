using ClassicUO.Assets;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Game.UI.Gumps.WorldMapTiles;
using ClassicUO.UnitTests.Assets;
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

    // Every cell of real facets against the old world map image. The one intended difference: land that is never drawn no
    // longer hides a static below it. Pack: see TileDrawOracleTests.
    public class MapCellComposerPackTests
    {
        private readonly ITestOutputHelper _output;

        public MapCellComposerPackTests(ITestOutputHelper output) => _output = output;

        [TileDataPackFact]
        public void Composed_Cells_Match_The_Old_Image_Except_Where_Hidden_Land_Met_A_Static()
        {
            using var pack = PackAssets.Open(TileDrawOracleTests.PackDir());
            UOFileManager files = MapTilePackTests.Load(pack);
            MapPalette palette = MapTileBuilder.PaletteOf(files);
            var small = pack.Manifest.Facets.Where(f => f.Index > 1).OrderBy(f => f.Width * f.Height).First();
            GameObject.TestStaticData = files.TileData.StaticData;

            try
            {
                foreach (int map in new[] { 0, 1, small.Index })
                {
                    CompareFacet(files, palette, map);
                }
            }
            finally
            {
                GameObject.TestStaticData = null;
            }
        }

        private void CompareFacet(UOFileManager files, in MapPalette palette, int map)
        {
            var maps = files.Maps;
            int width = maps.MapsDefaultSize[map, 0], height = maps.MapsDefaultSize[map, 1];
            int blocksX = maps.MapBlocksSize[map, 0], blocksY = maps.MapBlocksSize[map, 1];
            int regionBlocks = maps.RegionBlocks(map);
            int cells = blocksX * 8 * blocksY * 8, stride = blocksX * 8;

            // both with a border of one cell
            var old = new uint[(width + 2) * (height + 2)];
            var oldZ = new sbyte[old.Length];
            WorldMapGump.BuildMapPixels(maps, files.Hues, map, false, old, oldZ);

            var colors = new ushort[cells];
            var heights = new sbyte[cells];
            var staticWon = new bool[cells];
            var met = new StaticCell?[cells]; // on never-drawn land, the drawable static that must win: the highest, the last of equals

            for (int rx = 0; rx * regionBlocks < blocksX; ++rx)
            {
                for (int ry = 0; ry * regionBlocks < blocksY; ++ry)
                {
                    var region = maps.ReadRegion(map, rx, ry);

                    for (int i = 0; region != null && i < region.BlocksW * region.BlocksH; i++)
                    {
                        int lx = i % region.BlocksW, ly = i / region.BlocksW;

                        if (!region.TryGetBlock(lx, ly, out var block))
                        {
                            continue;
                        }

                        int origin = (ry * regionBlocks + ly) * 8 * stride + (rx * regionBlocks + lx) * 8;

                        MapCellComposer.ComposeBlock(block.Land, block.Statics, palette, false,
                            colors.AsSpan(origin), heights.AsSpan(origin), stride, staticWon.AsSpan(origin));

                        foreach (ref readonly StaticCell sb in block.Statics)
                        {
                            int at = origin + sb.Y * stride + sb.X;

                            if (GameObject.CanBeDrawn(sb.Graphic, false) && !(met[at] is { } best && best.Z > sb.Z)
                                && !TileDraw.Land(files.TileData.LandData[block.Land[sb.Y * 8 + sb.X].TileId].PackFlags))
                            {
                                met[at] = sb;
                            }
                        }
                    }

                    maps.ReleaseRegion(region);
                }
            }

            int metCells = 0, differed = 0, unexpected = 0;

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int at = y * stride + x, sw = at + stride - 1, oldAt = (y + 1) * (width + 2) + x + 1;

                    // the old image leaves its outer ring unshaded
                    bool shaded = x > 0 && y > 0 && x < width - 1 && y < height - 1;
                    uint now = colors[at] == 0 ? 0 : MapCellComposer.Shade(colors[at], heights[at], shaded ? heights[sw] : heights[at]);
                    differed += now == old[oldAt] ? 0 : 1;
                    string wrong = null;

                    if (met[at] is { } winner)
                    {
                        metCells++;
                        int color = 0x8000 | (winner.Hue != 0 ? files.Hues.GetColor16(16384, winner.Hue) : files.Hues.GetRadarColorData(winner.Graphic + 0x4000));

                        if (!staticWon[at] || heights[at] != winner.Z || colors[at] != color)
                        {
                            wrong = $"static {winner.Graphic:X4} at {winner.Z} did not win on hidden land";
                        }
                    }
                    else if (heights[at] != oldZ[oldAt])
                    {
                        wrong = $"height {oldZ[oldAt]} became {heights[at]}";
                    }
                    // a changed height also changes the shade of the cell north-east of it
                    else if (now != old[oldAt] && !(shaded && met[sw] != null))
                    {
                        wrong = $"pixel {old[oldAt]:X8} became {now:X8}";
                    }

                    if (wrong != null && unexpected++ < 10)
                    {
                        _output.WriteLine($"map {map} ({x},{y}): {wrong}");
                    }
                }
            }

            _output.WriteLine($"map {map} {width}x{height}: {metCells} cells where hidden land met a static, {differed} pixels differ, {unexpected} unexpected");
            unexpected.Should().Be(0);
        }
    }
}
