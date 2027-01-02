using MUOC.Assets;
using System;
using Uo.Pack;
using Uo.Pack.WorldMap;

namespace MUOC.Game.Managers
{
    /// <summary>
    /// What the season shows on the radar and the world map: the graphics of the game view (<see cref="SeasonManager"/>), as
    /// tables that do not change after they are made, for the map's workers. Houses and boats are not in the map's statics,
    /// so they are never asked for. Older EA clients (7.0.103) do not swap on their radar; here every client does.
    /// </summary>
    internal sealed class SeasonMapLook : IMapLook
    {
        private const int LandIds = 0x4000;
        public const int NearStride = 10;

        // by the map's graphic; HiddenStatic where the season shows nothing (leaves in winter)
        private readonly ushort[] _statics, _kept;
        private readonly ushort[] _land;
        private readonly bool[] _playersLand; // null: no snow by the newer art
        private readonly SeasonArt _art;

        internal SeasonMapLook(SeasonArt art, StaticTiles[] data)
        {
            _art = art;
            _statics = new ushort[0x10000];
            bool byPlace = SeasonManager.StaticsDependOnPlace(art);
            _kept = byPlace ? new ushort[0x10000] : null;

            for (int i = 0; i < _statics.Length; i++)
            {
                ushort g = (ushort)i;
                _statics[i] = Shown(g, SeasonManager.GetSeasonGraphic(art, g));

                if (byPlace)
                {
                    _kept[i] = Shown(g, SeasonManager.GetKeptGraphic(art, g));
                }
            }

            _land = new ushort[LandIds];

            if (art.Season == Season.Winter && SeasonManager.DependsOnPlace(art))
            {
                _playersLand = new bool[LandIds];
            }

            for (int i = 0; i < LandIds; i++)
            {
                _land[i] = SeasonManager.GetLandSeasonGraphic(art, (ushort)i);

                if (_playersLand != null)
                {
                    _playersLand[i] = SeasonManager.IsPlayersRow(GraphicKind.Land, art.Season, (ushort)i);
                }
            }

            ushort Shown(ushort graphic, ushort shown)
            {
                bool visible = shown >= data.Length || !(data[shown].IsFoliage && !data[shown].IsMultiMovable && art.Season >= Season.Winter);

                return SeasonManager.IsVisible(GraphicKind.Static, graphic, art, visible) ? shown : MapCellComposer.HiddenStatic;
            }
        }

        private static SeasonMapLook _last;
        private static UOFileManager _lastFiles;

        /// <summary>The look of a map, null when it is as in the pack. The server tells the season of the player's map only,
        /// so another one has none. Game thread; made once for each season.</summary>
        internal static SeasonMapLook Of(World world, int map)
        {
            if (map != world.MapIndex)
            {
                return null;
            }

            SeasonArt art = world.SeasonArt;
            UOFileManager files = Client.Game.UO.FileManager;

            if (_last == null || _last._art != art || _lastFiles != files)
            {
                _last = new SeasonMapLook(art, files.TileData.StaticData);
                _lastFiles = files;
            }

            return _last.ChangesNothing ? null : _last;
        }

        private bool? _changesNothing;

        private bool ChangesNothing => _changesNothing ??= _playersLand == null && IsIdentity(_statics) && (_kept == null || IsIdentity(_kept)) && IsIdentity(_land);

        private static bool IsIdentity(ushort[] table)
        {
            for (int i = 0; i < table.Length; i++)
            {
                if (table[i] != i)
                {
                    return false;
                }
            }

            return true;
        }

        public ushort Static(ushort graphic, int x, int y) =>
            (_kept != null && SeasonManager.KeepsMapStatics(_art, x, y) ? _kept : _statics)[graphic];

        /// <summary>The land depends on that around it: <see cref="Land(ReadOnlySpan{ushort}, int, int, Span{ushort})"/>.</summary>
        public bool NeedsNeighbours => _playersLand != null;

        /// <summary>A block's 64 land tiles as shown, without <see cref="NeedsNeighbours"/>.</summary>
        public void Land(ReadOnlySpan<LandCell> land, Span<ushort> shown)
        {
            for (int i = 0; i < 64; i++)
            {
                ushort id = land[i].TileId;
                shown[i] = id < _land.Length ? _land[id] : id;
            }
        }

        /// <summary>A block's 64 land tiles as shown. <paramref name="near"/>: the map's, with one more on each side, in rows
        /// of <see cref="NearStride"/>; <see cref="SeasonalLand.OUTSIDE_MAP"/> where there is none.</summary>
        public void Land(ReadOnlySpan<ushort> near, int left, int top, Span<ushort> shown)
        {
            Span<ushort> nine = stackalloc ushort[9];

            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 8; x++)
                {
                    int at = (y + 1) * NearStride + x + 1;
                    ushort id = near[at], to = id;

                    if (id >= _land.Length)
                    {
                        shown[y * 8 + x] = id;

                        continue;
                    }

                    if (!_playersLand[id] && SeasonalLand.CanChange(id) && !SeasonBlocking.IsUnchangedArea(left + x, top + y))
                    {
                        near.Slice(at - NearStride - 1, 3).CopyTo(nine);
                        near.Slice(at - 1, 3).CopyTo(nine.Slice(3));
                        near.Slice(at + NearStride - 1, 3).CopyTo(nine.Slice(6));
                        to = SeasonalLand.Snow(nine);
                    }

                    shown[y * 8 + x] = to != id ? to : _land[id];
                }
            }
        }

        /// <summary>A block of a loaded map. Game thread.</summary>
        public void Land(Map.Map map, int bx, int by, ReadOnlySpan<LandCell> land, Span<ushort> shown)
        {
            if (!NeedsNeighbours)
            {
                Land(land, shown);

                return;
            }

            Span<ushort> near = stackalloc ushort[NearStride * NearStride];

            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    bool there = map.TryGetBlock(bx + dx, by + dy, out MapBlockData block);
                    CopyNear(there ? block.Land : default, dx, dy, near);
                }
            }

            Land(near, bx * 8, by * 8, shown);
        }

        /// <summary>Puts what <see cref="Land(ReadOnlySpan{ushort}, int, int, Span{ushort})"/> needs of the block (<paramref name="dx"/>,
        /// <paramref name="dy"/>) away into its place. Empty: there is no such block.</summary>
        internal static void CopyNear(ReadOnlySpan<LandCell> land, int dx, int dy, Span<ushort> near)
        {
            int firstX = dx < 0 ? 7 : 0, lastX = dx > 0 ? 0 : 7, firstY = dy < 0 ? 7 : 0, lastY = dy > 0 ? 0 : 7;

            for (int y = firstY; y <= lastY; y++)
            {
                for (int x = firstX; x <= lastX; x++)
                {
                    near[(dy * 8 + y + 1) * NearStride + dx * 8 + x + 1] = land.IsEmpty ? SeasonalLand.OUTSIDE_MAP : land[y * 8 + x].TileId;
                }
            }
        }
    }
}
