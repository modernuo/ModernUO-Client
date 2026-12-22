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
        private static readonly float _tileTurn = MathHelper.ToRadians(45);

        // null: this map uses the whole-facet texture
        private MapTileLayer _tiles;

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
        /// loops that do not present on change: they do not read the change the tile noted. Not after this draw's upload: the
        /// next one needs a draw, and a minimised window has none.</summary>
        private bool TileReady => _tiles != null && _tiles.Waiting(AssetWake.Draws, GpuSuspend.Active);

        private void ShowTiles(int index)
        {
            UOFileManager files = Client.Game.UO.FileManager;
            PackMapRegions regions = new PackMapRegions(files.Maps);

            // an image load of the old path may still run (the switch was changed since the map opened)
            _mapImages.Request();

            _tiles ??= new MapTileLayer
            (
                new MapTileStore
                (
                    new MapTileBuilder(regions, MapTileBuilder.PaletteOf(files)),
                    new MapTileTextures(Client.Game.GraphicsDevice),
                    AssetWake.SignalChange
                )
            );

            _tiles.Show(index, regions.FacetSize(index), GameObject.PlayerIsGargoyle(World));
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
            bool gargoyle = World.InGame ? GameObject.PlayerIsGargoyle(World) : _tiles.Gargoyle;

            if (_tiles.Update(gargoyle, AssetWake.Draws, GpuSuspend.Active))
            {
                AssetWake.NoteChange();
            }
        }

        private void DrawTiles(UltimaBatcher2D batcher, in Rectangle area, Vector3 hue, float layerDepth)
        {
            if (!_tiles.Choose(_center, area, Zoom, _flipMap, out MapView view))
            {
                return;
            }

            // built after this frame's upload, or over its limit: the next frame takes it
            if (_tiles.HasReady)
            {
                AssetWake.NoteChange();
            }

            DrawTiles(batcher, view, _tiles.Under, hue, layerDepth);
            DrawTiles(batcher, view, _tiles.Over, hue, layerDepth);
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
