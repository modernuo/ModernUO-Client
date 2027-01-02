using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Game.Managers;
using MUOC.Game.UI.Gumps.WorldMapTiles;
using MUOC.UnitTests.Assets;
using MUOC.UnitTests.Game.Scenes;
using Microsoft.Xna.Framework;
using Uo.Buffers;
using Uo.Converter;
using Uo.Pack;
using Uo.Pack.WorldMap;
using Xunit;
using static MUOC.UnitTests.Assets.TileDrawOracleTests;

namespace MUOC.UnitTests.Game.WorldMapTiles;

/// <summary>The season on the radar and the world map (SeasonMapLook) against the game view's rule, cell by cell.</summary>
[Collection("SpanBuffersCollection")]
public sealed class SeasonMapTileTests
{
    private const int Side = 512;

    private static RenderStaticIntegrationTests.Session Open()
    {
        var session = new RenderStaticIntegrationTests.Session(false);
        session.Metadata(new RenderMetadata([], [], RenderSeasonSeed.Seasons().Rows.ToArray()));
        return session;
    }

    private static StaticTiles[] Data(RenderStaticIntegrationTests.Session session) => session.Seam.Game.UO.FileManager.TileData.StaticData;

    private static bool Hidden(StaticTiles[] data, SeasonArt art, ushort graphic, ushort shown) => !SeasonManager.IsVisible(GraphicKind.Static,
        graphic, art, !(data[shown].IsFoliage && !data[shown].IsMultiMovable && art.Season >= Season.Winter));

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Every_Static_Is_That_Of_The_Game_View(bool alternate, bool mapWinter)
    {
        using var session = Open();
        StaticTiles[] data = Data(session);
        for (int g = 0; g < data.Length; g += 3) data[g].Flags |= TileFlag.Foliage;
        int hidden = 0, swapped = 0;

        for (int season = 0; season <= 5; season++)
        {
            var art = new SeasonArt((Season)season, alternate, mapWinter && season == 3);
            var look = new SeasonMapLook(art, data);

            // in the open, in an area the newer art leaves alone, and past the edge of desolation
            foreach (var (x, y) in new[] { (1, 1), (3460, 1020), (6144, 100) })
            for (int i = 0; i < 0xFFFF; i++)
            {
                ushort g = (ushort)i, shown = SeasonManager.GetSeasonGraphic(art, g, x, y);
                bool hides = Hidden(data, art, g, shown);
                ushort expected = hides ? MapCellComposer.HiddenStatic : shown;
                if (look.Static(g, x, y) != expected) Assert.Fail($"{art} 0x{g:X4} at {x},{y}: 0x{look.Static(g, x, y):X4}, not 0x{expected:X4}");
                hidden += hides ? 1 : 0;
                swapped += shown != g ? 1 : 0;
            }
        }

        Assert.True(hidden > 0 && swapped > 0);
    }

    [Theory]
    [InlineData(3, true, 0)]
    [InlineData(3, true, -1)]
    [InlineData(3, false, 0)]
    [InlineData(2, true, 0)]
    [InlineData(5, true, 0)]
    public void Tiles_Show_The_Season_Also_Across_Regions(int season, bool alternate, int level)
    {
        using var session = Open();
        StaticTiles[] data = Data(session);
        data[0x0CDB].Flags = TileFlag.Foliage;
        var art = new SeasonArt((Season)season, alternate);
        var map = new Regions(4096, 1536);
        var radar = Enumerable.Range(0, 0x10000).Select(i => (ushort)(i * 2741 & 0x7FFF)).ToArray();
        var palette = new MapPalette(radar, static h => h, new ushort[0x4000], new ushort[0x10000]);
        // textures that do not exist: the detail level shows cells of one colour
        var ground = new MapGround(new ushort[0x4000], new GroundThumbnails(new NoTextures()));
        using IMapFacetTiles tiles = new MapTileBuilder(map, palette, ground: ground) { Look = new SeasonMapLook(art, data) }.Open(0, false);
        int changed = 0;

        ushort Land(int x, int y)
        {
            ushort id = map.Id(x, y), to = id;
            if (season == 3 && alternate && !SeasonBlocking.IsUnchangedArea(x, y))
            {
                Span<ushort> near = stackalloc ushort[9];
                for (int i = 0; i < 9; i++) near[i] = map.Id(x + i % 3 - 1, y + i / 3 - 1);
                to = SeasonalLand.Snow(near);
            }

            return to != id ? to : SeasonManager.GetLandSeasonGraphic(art, id);
        }

        (ushort Color, sbyte Z) Cell(int x, int y)
        {
            ushort color = (ushort)(0x8000 | radar[Land(x, y)]);
            sbyte z = Regions.Z(x, y);
            ushort g = map.Static(x, y), shown = SeasonManager.GetSeasonGraphic(art, g, x, y);
            if (shown != g || Land(x, y) != map.Id(x, y)) changed++;
            return Hidden(data, art, g, shown) ? (color, z) : ((ushort)(0x8000 | radar[0x4000 + shown]), (sbyte)(z + 5));
        }

        // (6, 1) has one of the areas that the newer art leaves alone; the detail tiles touch its corners
        var keys = level == 0
            ? new[] { new MapTileKey(0, 0, 6, 1, false), new MapTileKey(0, 0, 0, 0, false), new MapTileKey(0, 0, 7, 2, false) }
            : [new MapTileKey(0, -1, 12, 2, false), new MapTileKey(0, -1, 13, 3, false)];

        foreach (MapTileKey key in keys)
        {
            uint[] tile = MapTilePackTests.Finish(tiles, key);
            int scale = 1 << -level, cells = Side / scale;

            for (int i = 0; i < cells * cells; i++)
            {
                int cx = i % cells, cy = i / cells, x = key.X * cells + cx, y = key.Y * cells + cy;
                bool ring = x == 0 || y == 0 || x == map.Width - 1 || y == map.Height - 1;
                var (color, z) = Cell(x, y);
                uint expected = MapCellComposer.Shade(color, z, ring ? z : Cell(x - 1, y + 1).Z), actual = tile[cy * scale * Side + cx * scale];
                if (actual != expected) Assert.Fail($"{key} cell {x},{y}: {actual:X8}, not {expected:X8}");
            }
        }

        Assert.True(changed > 1000);
        Assert.Equal(0, map.Out);
    }

    // a real pack, as pictures to look at, when MUOC_MAP_TILE_PICTURES names a folder
    [TileDataPackFact]
    public void Pictures_Of_The_Seasons()
    {
        if (Environment.GetEnvironmentVariable("MUOC_MAP_TILE_PICTURES") is not { Length: > 0 } folder) return;
        using var session = Open();
        using var pack = PackAssets.Open(PackDir());
        UOFileManager files = MapTilePackTests.Load(pack);
        Directory.CreateDirectory(folder);

        foreach (var (season, alternate) in new[] { (1, false), (2, true), (3, false), (3, true), (4, false), (5, true) })
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var look = new SeasonMapLook(new SeasonArt((Season)season, alternate), files.TileData.StaticData);
            double made = clock.Elapsed.TotalMilliseconds;
            using IMapFacetTiles tiles = new MapTileBuilder(new PackMapRegions(files.Maps), MapTileBuilder.PaletteOf(files)) { Look = look }.Open(0, false);
            clock.Restart();
            uint[] tile = MapTilePackTests.Finish(tiles, new MapTileKey(0, 0, 2, 3, false));
            double first = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            MapTilePackTests.Finish(tiles, new MapTileKey(0, 0, 3, 3, false));
            File.AppendAllText(Path.Combine(folder, "times.txt"), $"{(Season)season} {alternate}: look {made:F1} ms, first tile {first:F1} ms, second {clock.Elapsed.TotalMilliseconds:F1} ms\n");
            Uo.Render.Png.Write(Path.Combine(folder, $"season{season}_{(alternate ? "new" : "old")}.png"), Side, Side, MemoryMarshal.AsBytes<uint>(tile));
        }
    }

    private sealed class NoTextures : IGroundTextures
    {
        public int Count => 1;
        public Point Size(int id) => Point.Zero;
        public long Place(int id) => 0;
        public void Read(int id, Span<uint> pixels) { }
        public long HeldBytes => 0;
        public void Rest() { }
    }

    /// <summary>Grass, dirt, rock, water and land winter does not know, in patches, with a static on every cell.</summary>
    private sealed class Regions(int width, int height) : IMapRegions
    {
        private static readonly ushort[] _land = [3, 4, 0x15, 0x71, 0x85, 0xF8, 0xA8, 0x1C, 0x21F, 0x3FFF, 0xEC, 0xC4];
        private static readonly ushort[] _statics = [0x0C9E, 0x0CDB, 0x0CE9, 0x0CD7, 0x0C37, 0x0042];
        private int _out;

        public int Width => width;
        public int Height => height;
        public int Out => _out;

        public ushort Id(int x, int y) => x < 0 || y < 0 || x >= width || y >= height ? SeasonalLand.OUTSIDE_MAP
            : _land[(int)((uint)(x / 3 * 73856093 ^ y / 2 * 19349663) % 97 % (uint)_land.Length)];

        public static sbyte Z(int x, int y) => (sbyte)((x * 5 ^ y * 3) % 23);

        public ushort Static(int x, int y) => _statics[(x * 7 + y * 11) % _statics.Length];

        public Point FacetSize(int facet) => new(width, height);

        public MapLoader.RegionData Read(int facet, int rx, int ry)
        {
            System.Threading.Interlocked.Increment(ref _out);
            const int block = 260 + 64 * 8;
            int table = StructIo.SizeOf<FileHeader>() + StructIo.SizeOf<RegionHeader>(), length = table + 64 * 64 * (4 + block);
            byte[] bytes = BufferPool.RentShared<byte>(length, LargeUse.Region);
            bytes.AsSpan(0, length).Clear();
            var header = new RegionHeader { BlocksW = 64, BlocksH = 64 };
            MemoryMarshal.Write(bytes.AsSpan(StructIo.SizeOf<FileHeader>()), in header);

            for (int b = 0; b < 64 * 64; b++)
            {
                int at = table + 64 * 64 * 4 + b * block;
                MemoryMarshal.Write(bytes.AsSpan(table + b * 4), in at);
                ushort count = 64;
                MemoryMarshal.Write(bytes.AsSpan(at + 256), in count);

                for (int i = 0; i < 64; i++)
                {
                    int x = rx * Side + b % 64 * 8 + i % 8, y = ry * Side + b / 64 * 8 + i / 8;
                    var land = new LandCell { TileId = Id(x, y), Z = Z(x, y) };
                    var tree = new StaticCell { Graphic = Static(x, y), X = (byte)(i % 8), Y = (byte)(i / 8), Z = (sbyte)(Z(x, y) + 5) };
                    MemoryMarshal.Write(bytes.AsSpan(at + i * 4), in land);
                    MemoryMarshal.Write(bytes.AsSpan(at + 260 + i * 8), in tree);
                }
            }

            return new MapLoader.RegionData(0, bytes, length);
        }

        public void Release(MapLoader.RegionData region)
        {
            if (region == null) return;
            System.Threading.Interlocked.Decrement(ref _out);
            BufferPool.ReturnShared(region.Release(), LargeUse.Region);
        }
    }
}
