using System;
using System.Buffers;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using MUOC.Assets;
using MUOC.Game.Managers;
using MUOC.Utility.Logging;
using Microsoft.Xna.Framework;
using Uo.Buffers;
using Uo.Pack;
using Uo.Pack.WorldMap;

namespace MUOC.Game.UI.Gumps.WorldMapTiles
{
    /// <summary>The map regions tiles are built from. Any thread.</summary>
    internal interface IMapRegions
    {
        /// <summary>The facet's size in cells; (0, 0) when the pack has no such facet.</summary>
        Point FacetSize(int facet);

        /// <summary>A region for the caller to <see cref="Release"/>; null or an empty one where the facet has no data.</summary>
        MapLoader.RegionData Read(int facet, int rx, int ry);

        void Release(MapLoader.RegionData region);
    }

    internal sealed class PackMapRegions : IMapRegions
    {
        private readonly MapLoader _maps;

        public PackMapRegions(MapLoader maps) => _maps = maps;

        public Point FacetSize(int facet) =>
            _maps.HasMap(facet) ? new Point(_maps.MapsDefaultSize[facet, 0], _maps.MapsDefaultSize[facet, 1]) : Point.Zero;

        public MapLoader.RegionData Read(int facet, int rx, int ry) => _maps.ReadRegion(facet, rx, ry);

        public void Release(MapLoader.RegionData region) => _maps.ReleaseRegion(region);
    }

    /// <summary>Builds world map tiles from the pack's map regions.</summary>
    internal sealed class MapTileBuilder : IMapTileBuilder
    {
        private readonly IMapRegions _regions;
        private readonly MapPalette _palette;
        private readonly ArrayPool<uint> _pool;
        private readonly MapGround _ground;

        /// <param name="pool">Buffers that cross threads; null: the client's pool.</param>
        /// <param name="ground">What the detail levels need; null: they are not built.</param>
        public MapTileBuilder(IMapRegions regions, in MapPalette palette, ArrayPool<uint> pool = null, MapGround ground = null)
        {
            _regions = regions;
            _palette = palette;
            _ground = ground;
            _pool = pool ?? SharedFamilyPool<uint>.Instance;
        }

        /// <summary>What the season shows in the tiles of the next <see cref="Open"/>; null: what the map has.</summary>
        public SeasonMapLook Look { get; set; }

        public IMapFacetTiles Open(int facet, bool gargoyle) => new MapFacetTiles(_regions, _palette, _pool, _ground, facet, gargoyle, Look);

        /// <summary>Tiles are made of whole regions of 64 blocks a side, which is what the converter writes. Logs when a facet
        /// has others: its map stays empty.</summary>
        internal static bool CanBuild(MapLoader maps, int facet)
        {
            if (maps.RegionBlocks(facet) == PackConst.RegionBlocks)
            {
                return true;
            }

            Log.Warn($"world map: map {facet} has regions of {maps.RegionBlocks(facet)} blocks, tiles need {PackConst.RegionBlocks}; it is not shown");

            return false;
        }

        /// <summary>The colours and draw flags of the loaded pack.</summary>
        public static MapPalette PaletteOf(UOFileManager files)
        {
            HuesLoader hues = files.Hues;

            return new MapPalette
            (
                hues.RadarCol,
                hue => hues.GetColor16(0x4000, hue),
                files.TileData.LandData.Select(static t => (ushort) t.PackFlags).ToArray(),
                files.TileData.StaticData.Select(static t => (ushort) t.PackFlags).ToArray()
            );
        }
    }

    /// <summary>
    /// One facet's tiles for one race. A 1:1 tile is one region (512 cells a side). A coarser tile is put together from the
    /// averages of its regions, with those around it for the sharpening's margin, one new region per call. Until it is
    /// complete it shows its own regions unsharpened: a tile of the coarsest level those that are there, the others only once
    /// they are all there, because a hole would cover the coarsest tile drawn underneath. The averages of 4 and 8 cells per
    /// pixel are kept for the whole facet
    /// (9.2 MB for Felucca), those of 2 for the <see cref="MaxFine"/> regions used last (16 MB at most).
    /// Two workers may be in <see cref="Build"/> at once: the kept averages and heights are read and written under
    /// <c>_sync</c>, regions are composed outside it. A coarser tile passes over regions that the other worker composes and
    /// those that 1:1 tiles on screen are going to (their averages are kept too), and says <see cref="MapTileStep.Later"/>
    /// when only such ones are left, so its worker can take another tile. Detail tiles are in MapFacetTiles.Detail.cs.
    /// </summary>
    internal sealed partial class MapFacetTiles : IMapFacetTiles
    {
        private const int Cells = PackConst.RegionBlocks * 8;
        private const int BlockSize = 8;
        private const int MaxFine = 64;
        private const int CoarsestLevel = 3;

        /// <summary>A region's cells with one column to the west and one row to the south, where the shade looks.</summary>
        private const int PlaneStride = Cells + 1;

        private const int Plane = PlaneStride * PlaneStride;

        /// <summary>Heights kept per region for its neighbours: its east column, then its north row.</summary>
        private const int EdgeSize = 2 * Cells;

        private const uint Dark = 0xFF000000;

        private readonly object _sync = new object();
        private readonly IMapRegions _regions;
        private readonly MapPalette _palette;
        private readonly ArrayPool<uint> _pool;
        private readonly int _facet;
        private readonly bool _gargoyle;
        private readonly SeasonMapLook _look;
        private readonly Point _size;
        private readonly int _across, _down;

        // by region, under _sync
        private readonly sbyte[][] _edges;
        private readonly ushort[][] _rims; // null: the look needs no neighbours
        private readonly bool[] _hasCoarse, _failed;
        private readonly byte[] _claimed; // workers composing it
        private readonly bool[] _expected, _expectedFine; // 1:1 and 1:2 tiles on screen need it
        private readonly uint[][] _fine;
        private readonly long[] _fineUsed;
        private readonly long[] _arrived; // when its averages came, on _clock
        private int _fineCount;
        private long _clock;

        // the whole facet at 4 and 8 cells per pixel, by whole regions
        private uint[] _quarter, _eighth;

        public MapFacetTiles(IMapRegions regions, in MapPalette palette, ArrayPool<uint> pool, MapGround ground, int facet, bool gargoyle, SeasonMapLook look = null)
        {
            _regions = regions;
            _palette = palette;
            _pool = pool;
            _ground = ground;
            _facet = facet;
            _gargoyle = gargoyle;
            _look = look;
            _size = regions.FacetSize(facet);
            _across = (_size.X + Cells - 1) / Cells;
            _down = (_size.Y + Cells - 1) / Cells;

            int count = _across * _down;
            _edges = new sbyte[count][];
            _rims = look is { NeedsNeighbours: true } ? new ushort[count][] : null;
            _hasCoarse = new bool[count];
            _claimed = new byte[count];
            _expected = new bool[count];
            _expectedFine = new bool[count];
            _failed = new bool[count];
            _fine = new uint[count][];
            _fineUsed = new long[count];
            _arrived = new long[count];
        }

#if MUOC_DEVTOOLS
        /// <summary>The averages and edge heights it keeps, the ground textures' thumbnails and their reader's chunks.</summary>
        internal long HeldBytes
        {
            get
            {
                lock (_sync)
                {
                    long bytes = (_ground?.Thumbnails.HeldBytes ?? 0) + ((_quarter?.LongLength ?? 0) + (_eighth?.LongLength ?? 0)) * sizeof(uint);

                    foreach (uint[] fine in _fine)
                    {
                        bytes += (fine?.LongLength ?? 0) * sizeof(uint);
                    }

                    foreach (sbyte[] edge in _edges)
                    {
                        bytes += edge?.LongLength ?? 0;
                    }

                    foreach (ushort[] rim in _rims ?? [])
                    {
                        bytes += (rim?.LongLength ?? 0) * sizeof(ushort);
                    }

                    return bytes;
                }
            }
        }
#endif

        public MapTileStep Build(in MapTileKey key, Point center, bool wantPicture, ref long shown, Span<uint> pixels)
        {
            if (key.Level < 0)
            {
                return BuildDetail(key, pixels);
            }

            if (key.Level > 0)
            {
                return BuildAveraged(key, center, wantPicture, ref shown, pixels);
            }

            int region = key.Y * _across + key.X;

            lock (_sync)
            {
                _claimed[region]++;
            }

            try
            {
                Compose(key.X, key.Y, pixels);
                KeepAverages(region, pixels, false);
            }
            finally
            {
                lock (_sync)
                {
                    _claimed[region]--;
                    _expected[region] = false;
                }
            }
            return MapTileStep.Finished;
        }

        public void Expect(ReadOnlySpan<MapTileKey> onScreen)
        {
            lock (_sync)
            {
                Array.Clear(_expected);
                Array.Clear(_expectedFine);

                foreach (ref readonly MapTileKey key in onScreen)
                {
                    if (key.Level == 0)
                    {
                        _expected[key.Y * _across + key.X] = true;
                    }
                    else if (key.Level == 1)
                    {
                        Rectangle around = Around(key, out _);

                        for (int y = around.Top; y < around.Bottom; y++)
                        {
                            Array.Fill(_expectedFine, true, y * _across + around.Left, around.Width);
                        }
                    }
                }
            }
        }

        public void GiveUp(in MapTileKey key)
        {
            if (key.Level == 0)
            {
                lock (_sync)
                {
                    _expected[key.Y * _across + key.X] = false;
                }
            }
        }

        public void Dispose()
        {
            _pool.Return(ref _quarter);
            _pool.Return(ref _eighth);

            for (int i = 0; i < _fine.Length; i++)
            {
                _pool.Return(ref _fine[i]);
            }

            _ground?.Thumbnails.Rest();
        }

        private MapTileStep BuildAveraged(in MapTileKey key, Point center, bool wantPicture, ref long shown, Span<uint> pixels)
        {
            int level = key.Level;
            Rectangle around = Around(key, out Rectangle own);

            int region = Claim(level, own, around, center, out bool complete);
            bool later = region < 0 && !complete;

            if (region >= 0)
            {
                uint[] cells = null;

                try
                {
                    cells = BufferPool.Rent<uint>(Cells * Cells);
                    Compose(region % _across, region / _across, cells.AsSpan(0, Cells * Cells));
                    KeepAverages(region, cells.AsSpan(0, Cells * Cells), level == 1 || Volatile.Read(ref _expectedFine[region]));
                }
                finally
                {
                    BufferPool.Return(cells);

                    lock (_sync)
                    {
                        _claimed[region]--;
                        complete = Missing(level, around, center, true) < 0;
                    }
                }
            }

            Point corner = new Point(key.X * MapTileStore.TilePixels, key.Y * MapTileStore.TilePixels);

            if (complete)
            {
                const int margin = MapLevels.SharpenMargin, side = MapTileStore.TilePixels + 2 * margin;
                uint[] source = BufferPool.Rent<uint>(side * side);

                try
                {
                    if (CopyAverages(level, corner.X - margin, corner.Y - margin, side, around, source, true))
                    {
                        MapLevels.Sharpen(source, side, MapTileStore.TilePixels, MapTileStore.TilePixels, pixels);

                        return MapTileStep.Finished;
                    }
                }
                finally
                {
                    BufferPool.Return(source);
                }
            }

            MapTileStep nothing = later ? MapTileStep.Later : MapTileStep.None;

            if (!wantPicture)
            {
                return nothing;
            }

            long newest = Newest(own, out bool all);

            if (newest <= shown || !all && level != CoarsestLevel)
            {
                return nothing;
            }

            // averages that come from here on are for the next picture
            shown = newest;
            CopyAverages(level, corner.X, corner.Y, MapTileStore.TilePixels, own, pixels, false);

            return MapTileStep.Picture;
        }

        /// <summary>The regions a coarser tile needs: its own, and with one more on each side for the sharpening.</summary>
        private Rectangle Around(in MapTileKey key, out Rectangle own)
        {
            int count = 1 << key.Level;
            Rectangle facet = new Rectangle(0, 0, _across, _down);
            own = Rectangle.Intersect(new Rectangle(key.X * count, key.Y * count, count, count), facet);

            return Rectangle.Intersect(new Rectangle(key.X * count - 1, key.Y * count - 1, count + 2, count + 2), facet);
        }

        /// <summary>When the last of the regions' averages came (0: there are none), and whether every region has some.</summary>
        private long Newest(in Rectangle regions, out bool all)
        {
            long newest = 0;
            all = true;

            lock (_sync)
            {
                for (int y = regions.Top; y < regions.Bottom; y++)
                {
                    for (int x = regions.Left; x < regions.Right; x++)
                    {
                        newest = Math.Max(newest, _arrived[y * _across + x]);
                        all &= _hasCoarse[y * _across + x];
                    }
                }
            }

            return newest;
        }

        /// <summary>Takes the next region a tile needs, its own before those around it. -1 when it has them all
        /// (<paramref name="complete"/>) or the rest come from other tiles.</summary>
        private int Claim(int level, in Rectangle own, in Rectangle around, Point center, out bool complete)
        {
            lock (_sync)
            {
                int region = Missing(level, own, center, false);

                if (region < 0)
                {
                    region = Missing(level, around, center, false);
                }

                complete = region < 0 && Missing(level, around, center, true) < 0;

                if (region >= 0)
                {
                    _claimed[region]++;
                }

                return region;
            }
        }

        /// <summary>Under _sync: the region nearest <paramref name="center"/> without averages for the level, or -1.
        /// Without <paramref name="takenToo"/>, one that no other tile is composing or going to.</summary>
        private int Missing(int level, in Rectangle regions, Point center, bool takenToo)
        {
            int best = -1;
            long nearest = long.MaxValue;

            for (int y = regions.Top; y < regions.Bottom; y++)
            {
                for (int x = regions.Left; x < regions.Right; x++)
                {
                    int region = y * _across + x;

                    if (level == 1 ? _fine[region] != null : _hasCoarse[region])
                    {
                        _fineUsed[region] = ++_clock;

                        continue;
                    }

                    long dx = x * Cells + Cells / 2 - center.X, dy = y * Cells + Cells / 2 - center.Y;
                    long distance = dx * dx + dy * dy;

                    if (distance < nearest && (takenToo || _claimed[region] == 0 && !_expected[region]))
                    {
                        nearest = distance;
                        best = region;
                    }
                }
            }

            return best;
        }

        private void KeepAverages(int region, ReadOnlySpan<uint> cells, bool fine)
        {
            lock (_sync)
            {
                if (_hasCoarse[region] && !fine)
                {
                    return;
                }
            }

            const int quarterSide = Cells / 4, eighthSide = Cells / 8, fineSide = Cells / 2;
            uint[] averages = BufferPool.Rent<uint>(quarterSide * quarterSide + eighthSide * eighthSide);
            uint[] half = null;

            try
            {
                Span<uint> quarter = averages.AsSpan(0, quarterSide * quarterSide);
                Span<uint> eighth = averages.AsSpan(quarterSide * quarterSide, eighthSide * eighthSide);
                MapLevels.Average(cells, Cells, 4, quarter);
                MapLevels.Average(cells, Cells, 8, eighth);

                if (fine)
                {
                    half = _pool.Rent(fineSide * fineSide);
                    MapLevels.Average(cells, Cells, 2, half);
                }

                lock (_sync)
                {
                    if (!_hasCoarse[region])
                    {
                        int regions = _across * _down;
                        _quarter ??= _pool.Rent(regions * quarterSide * quarterSide);
                        _eighth ??= _pool.Rent(regions * eighthSide * eighthSide);
                        Put(quarter, quarterSide, _quarter, region);
                        Put(eighth, eighthSide, _eighth, region);
                        _hasCoarse[region] = true;
                        _arrived[region] = ++_clock;
                    }

                    if (half != null && _fine[region] == null)
                    {
                        if (_fineCount == MaxFine)
                        {
                            DropOldestFine();
                        }

                        _fine[region] = half;
                        _fineUsed[region] = _arrived[region] = ++_clock;
                        _fineCount++;
                        half = null;
                    }
                }
            }
            finally
            {
                BufferPool.Return(averages);
                _pool.Return(ref half);
            }
        }

        private void Put(ReadOnlySpan<uint> from, int side, uint[] facet, int region)
        {
            int stride = _across * side;
            int at = region / _across * side * stride + region % _across * side;

            for (int y = 0; y < side; y++)
            {
                from.Slice(y * side, side).CopyTo(facet.AsSpan(at + y * stride));
            }
        }

        private void DropOldestFine()
        {
            int oldest = -1;

            for (int i = 0; i < _fine.Length; i++)
            {
                if (_fine[i] != null && (oldest < 0 || _fineUsed[i] < _fineUsed[oldest]))
                {
                    oldest = i;
                }
            }

            _pool.Return(ref _fine[oldest]);
            _fineCount--;
        }

        /// <summary>Copies the square of a level's pixels that starts at (<paramref name="left"/>, <paramref name="top"/>)
        /// from the averages of <paramref name="regions"/>; the rest of it becomes 0. Where 2 cells per pixel are not there
        /// yet, 4 per pixel stand in. False, with nothing useful written, when <paramref name="all"/> is asked for and one is
        /// missing (the other worker's regions pushed it out).</summary>
        private bool CopyAverages(int level, int left, int top, int side, in Rectangle regions, Span<uint> result, bool all)
        {
            result.Slice(0, side * side).Clear();
            int regionSide = Cells >> level;

            lock (_sync)
            {
                if (all && Missing(level, regions, Point.Zero, true) >= 0)
                {
                    return false;
                }

                for (int ry = regions.Top; ry < regions.Bottom; ry++)
                {
                    for (int rx = regions.Left; rx < regions.Right; rx++)
                    {
                        int region = ry * _across + rx;
                        uint[] fine = level == 1 ? _fine[region] : null;

                        if (fine == null && !_hasCoarse[region])
                        {
                            continue;
                        }

                        int firstX = Math.Max(left, rx * regionSide), lastX = Math.Min(left + side, (rx + 1) * regionSide);
                        int firstY = Math.Max(top, ry * regionSide), lastY = Math.Min(top + side, (ry + 1) * regionSide);

                        for (int y = firstY; y < lastY; y++)
                        {
                            Span<uint> to = result.Slice((y - top) * side + firstX - left, lastX - firstX);

                            if (fine != null)
                            {
                                fine.AsSpan((y - ry * regionSide) * regionSide + firstX - rx * regionSide, to.Length).CopyTo(to);
                            }
                            else if (level == 1)
                            {
                                ReadOnlySpan<uint> from = _quarter.AsSpan(y / 2 * (_across * (Cells / 4)));

                                for (int x = 0; x < to.Length; x++)
                                {
                                    to[x] = from[(firstX + x) / 2];
                                }
                            }
                            else
                            {
                                (level == 2 ? _quarter : _eighth).AsSpan(y * (_across * regionSide) + firstX, to.Length).CopyTo(to);
                            }
                        }
                    }
                }
            }

            return true;
        }

        /// <summary>A region at 1:1: its composed and shaded cells, 0 outside the facet. Blocks the map does not have are
        /// black, and so is a region that cannot be read.</summary>
        private void Compose(int rx, int ry, Span<uint> cells)
        {
            byte[] bytes = null;
            uint[] words = null; // colours: the large pool has no slot for ushort

            try
            {
                bytes = BufferPool.Rent<byte>(2 * Plane);
                words = BufferPool.Rent<uint>((Plane + 1) / 2);
                Span<sbyte> heights = MemoryMarshal.Cast<byte, sbyte>(bytes.AsSpan(0, Plane));
                Span<bool> staticWon = MemoryMarshal.Cast<byte, bool>(bytes.AsSpan(Plane, Plane));
                Span<ushort> colors = MemoryMarshal.Cast<uint, ushort>(words).Slice(0, Plane);
                heights.Clear();
                colors.Clear();
                ComposeBlocks(rx, ry, colors, heights, staticWon);
                AddNeighbours(rx, ry, heights);
                Shade(rx, ry, colors, heights, cells);
            }
            finally
            {
                BufferPool.Return(bytes);
                BufferPool.Return(words);
            }
        }

        private void ComposeBlocks(int rx, int ry, Span<ushort> colors, Span<sbyte> heights, Span<bool> staticWon)
        {
            MapLoader.RegionData region = null;

            Span<ushort> shownLand = stackalloc ushort[_look == null ? 0 : BlockSize * BlockSize];

            try
            {
                region = _regions.Read(_facet, rx, ry);
                KeepRim(rx, ry, region);

                for (int by = 0; region != null && by < region.BlocksH; by++)
                {
                    for (int bx = 0; bx < region.BlocksW; bx++)
                    {
                        if (region.TryGetBlock(bx, by, out MapBlockData block))
                        {
                            int at = by * BlockSize * PlaneStride + bx * BlockSize + 1;
                            ShowLand(region, rx, ry, bx, by, block, shownLand);
                            MapCellComposer.ComposeBlock(block.Land, block.Statics, _palette, _gargoyle, colors.Slice(at),
                                heights.Slice(at), PlaneStride, staticWon.Slice(at), shownLand, _look, rx * Cells + bx * BlockSize, ry * Cells + by * BlockSize);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                heights.Clear();
                colors.Clear();
                NoteFailed(rx, ry, ex);
            }
            finally
            {
                _regions.Release(region);
            }

            int index = ry * _across + rx;

            lock (_sync)
            {
                if (_edges[index] != null)
                {
                    return;
                }
            }

            sbyte[] edges = new sbyte[EdgeSize];

            for (int i = 0; i < Cells; i++)
            {
                edges[i] = heights[i * PlaneStride + Cells];
                edges[Cells + i] = heights[i + 1];
            }

            lock (_sync)
            {
                _edges[index] = edges;
            }
        }

        /// <summary>Fills in the column west of a region and the row south of it. Past the facet's edge they stay 0; no cell
        /// there is shaded.</summary>
        private void AddNeighbours(int rx, int ry, Span<sbyte> heights)
        {
            bool west = rx > 0, south = ry + 1 < _down;

            if (west)
            {
                ReadOnlySpan<sbyte> east = Edges(rx - 1, ry);

                for (int y = 0; y < Cells; y++)
                {
                    heights[y * PlaneStride] = east[y];
                }
            }

            if (south)
            {
                Edges(rx, ry + 1).AsSpan(Cells, Cells).CopyTo(heights.Slice(Cells * PlaneStride + 1));
            }

            if (west && south)
            {
                heights[Cells * PlaneStride] = Edges(rx - 1, ry + 1)[0];
            }
        }

        /// <summary>The kept heights of a region, reading it for them when it was not composed yet.</summary>
        private sbyte[] Edges(int rx, int ry)
        {
            int index = ry * _across + rx;

            lock (_sync)
            {
                if (_edges[index] != null)
                {
                    return _edges[index];
                }
            }

            sbyte[] edges = new sbyte[EdgeSize];
            MapLoader.RegionData region = null;

            try
            {
                region = _regions.Read(_facet, rx, ry);

                KeepRim(rx, ry, region);

                if (region != null)
                {
                    ReadEdges(region, rx, ry, edges);
                }
            }
            catch (Exception ex)
            {
                Array.Clear(edges);
                NoteFailed(rx, ry, ex);
            }
            finally
            {
                _regions.Release(region);
            }

            lock (_sync)
            {
                return _edges[index] ??= edges;
            }
        }

        private void ReadEdges(MapLoader.RegionData region, int rx, int ry, sbyte[] edges)
        {
            Span<ushort> colors = stackalloc ushort[BlockSize * BlockSize];
            Span<sbyte> heights = stackalloc sbyte[BlockSize * BlockSize];
            Span<bool> staticWon = stackalloc bool[BlockSize * BlockSize];

            for (int i = 0; i < PackConst.RegionBlocks; i++)
            {
                if (region.TryGetBlock(PackConst.RegionBlocks - 1, i, out MapBlockData block))
                {
                    MapCellComposer.ComposeBlock(block.Land, block.Statics, _palette, _gargoyle, colors, heights, BlockSize, staticWon,
                        default, _look, (rx + 1) * Cells - BlockSize, ry * Cells + i * BlockSize);

                    for (int y = 0; y < BlockSize; y++)
                    {
                        edges[i * BlockSize + y] = heights[y * BlockSize + BlockSize - 1];
                    }
                }

                if (region.TryGetBlock(i, 0, out block))
                {
                    MapCellComposer.ComposeBlock(block.Land, block.Statics, _palette, _gargoyle, colors, heights, BlockSize, staticWon,
                        default, _look, rx * Cells + i * BlockSize, ry * Cells);
                    heights.Slice(0, BlockSize).CopyTo(edges.AsSpan(Cells + i * BlockSize));
                }
            }
        }

        private void Shade(int rx, int ry, ReadOnlySpan<ushort> colors, ReadOnlySpan<sbyte> heights, Span<uint> cells)
        {
            int left = rx * Cells, top = ry * Cells;
            int width = Math.Min(Cells, _size.X - left), height = Math.Min(Cells, _size.Y - top);

            for (int y = 0; y < Cells; y++)
            {
                Span<uint> row = cells.Slice(y * Cells, Cells);

                if (y >= height)
                {
                    row.Clear();

                    continue;
                }

                ReadOnlySpan<ushort> color = colors.Slice(y * PlaneStride + 1, width);
                ReadOnlySpan<sbyte> own = heights.Slice(y * PlaneStride + 1, width);
                ReadOnlySpan<sbyte> southWest = heights.Slice((y + 1) * PlaneStride, width);
                bool ringRow = top + y == 0 || top + y == _size.Y - 1;

                for (int x = 0; x < width; x++)
                {
                    // as in ClassicUO's image: the facet's outermost cells are not shaded
                    bool ring = ringRow || left + x == 0 || left + x == _size.X - 1;
                    row[x] = color[x] == 0 ? Dark : MapCellComposer.Shade(color[x], own[x], ring ? own[x] : southWest[x]);
                }

                row.Slice(width).Clear();
            }
        }

        private void NoteFailed(int rx, int ry, Exception ex)
        {
            lock (_sync)
            {
                if (_failed[ry * _across + rx])
                {
                    return;
                }

                _failed[ry * _across + rx] = true;
            }

            Log.Error($"world map: region {rx},{ry} of map {_facet} could not be read, it stays black: {ex}");
        }
    }

    internal static class ArrayPoolExtensions
    {
        /// <summary>Returns the buffer, if any, and forgets it.</summary>
        public static void Return(this ArrayPool<uint> pool, ref uint[] buffer)
        {
            if (buffer != null)
            {
                pool.Return(buffer);
                buffer = null;
            }
        }
    }
}
