// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.UI.Gumps.WorldMapTiles;
using ClassicUO.Loop;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.UI.Gumps
{
    // world_map_tiles: the map's picture from tiles (MapTileStore) instead of one texture of the whole facet
    internal partial class WorldMapGump
    {
        private const int CoarsestTileLevel = 3;

        private static readonly float _tileTurn = MathHelper.ToRadians(45);

        // null: this map uses the whole-facet texture
        private MapTileStore _tiles;
        private Point _tileFacetSize;
        private bool _tileGargoyle;
        private MapTileKey[] _tileKeys = Array.Empty<MapTileKey>();
        private int _lastUploadDraw = -1;

#if CUO_DEVTOOLS
        // the gates' override of world_map_tiles (CUO_WORLD_MAP_TILES=1|0)
        private static readonly bool? _tilesEnv = Environment.GetEnvironmentVariable("CUO_WORLD_MAP_TILES") switch
        {
            "1" => true,
            "0" => false,
            _ => null
        };
#else
        private static readonly bool? _tilesEnv = null;
#endif

        internal static bool TilesEnabled => _tilesEnv ?? Settings.GlobalSettings.WorldMapTiles;

        /// <summary>A built tile waits for its upload. <see cref="NoteLoopDue(World)"/> then keeps the wait short, for the
        /// loops that do not present on change: they do not read the change the tile noted.</summary>
        private bool TileReady => _tiles is { HasReady: true } && !GpuSuspend.Active;

        private void ShowTiles(int index)
        {
            UOFileManager files = Client.Game.UO.FileManager;
            PackMapRegions regions = new PackMapRegions(files.Maps);

            // an image load of the old path may still run (the switch was changed since the map opened)
            _mapImages.Request();

            _tiles ??= new MapTileStore
            (
                new MapTileBuilder(regions, MapTileBuilder.PaletteOf(files)),
                new MapTileTextures(Client.Game.GraphicsDevice),
                AssetWake.SignalChange
            );

            _tileFacetSize = regions.FacetSize(index);
            _tileGargoyle = GameObject.PlayerIsGargoyle(World);
            _tiles.Reset(index, _tileGargoyle);
            AssetWake.NoteChange(); // the next draw asks for the tiles
        }

        private void CloseTiles()
        {
            _tiles?.Dispose();
            _tiles = null;
        }

        private void UpdateTiles()
        {
            // the race is ECS storage: read here, on the game thread
            if (World.InGame && GameObject.PlayerIsGargoyle(World) != _tileGargoyle)
            {
                _tileGargoyle = !_tileGargoyle;
                _tiles.Reset(_map.Index, _tileGargoyle);
                AssetWake.NoteChange();
            }

            // several Updates can run between two frames; the upload limit is per frame. Lost GPU device: tiles wait.
            if (_lastUploadDraw != AssetWake.Draws && !GpuSuspend.Active && _tiles.UploadReady() != 0)
            {
                _lastUploadDraw = AssetWake.Draws;
                AssetWake.NoteChange();
            }
        }

        private void DrawTiles(UltimaBatcher2D batcher, in Rectangle area, Vector3 hue, float layerDepth)
        {
            if (_tileFacetSize.X <= 0 || _tileFacetSize.Y <= 0)
            {
                return;
            }

            MapView view = new MapView(_map.Index, _tileGargoyle, _tileFacetSize, _center, area, Zoom, _flipMap);
            int level = _tiles.FitLevel(view, MapTileView.LevelFor(Zoom, false));
            int count = MapTileView.Count(view, level);
            int coarse = level == CoarsestTileLevel ? 0 : MapTileView.Count(view, CoarsestTileLevel);

            if (_tileKeys.Length < count + coarse)
            {
                _tileKeys = new MapTileKey[Math.Max(count + coarse, 2 * _tileKeys.Length)];
            }

            Span<MapTileKey> keys = _tileKeys.AsSpan(0, count + coarse);
            MapTileView.Collect(view, level, keys.Slice(0, count));
            MapTileView.Collect(view, CoarsestTileLevel, keys.Slice(count));
            _tiles.Request(keys, _center);

            // built after this frame's upload, or over its limit: the next frame takes it
            if (_tiles.HasReady)
            {
                AssetWake.NoteChange();
            }

            // the coarse tiles underneath show wherever a tile is not there yet
            DrawTiles(batcher, view, keys.Slice(count), hue, layerDepth);
            DrawTiles(batcher, view, keys.Slice(0, count), hue, layerDepth);
        }

        private void DrawTiles(UltimaBatcher2D batcher, in MapView view, ReadOnlySpan<MapTileKey> keys, Vector3 hue, float layerDepth)
        {
            foreach (ref readonly MapTileKey key in keys)
            {
                if (_tiles.TryGet(key, out Texture2D texture))
                {
                    MapTileView.Place(view, key.Level, key.X, key.Y, out Vector2 pivot, out Vector2 origin, out float scale);
                    batcher.Draw(texture, pivot, null, hue, view.Rotated ? _tileTurn : 0f, origin, scale, SpriteEffects.None, layerDepth);
                }
            }
        }
    }
}
