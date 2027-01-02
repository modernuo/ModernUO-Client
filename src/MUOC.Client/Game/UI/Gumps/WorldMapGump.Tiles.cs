using System;
using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.Game.UI.Gumps.WorldMapTiles;
using MUOC.Graphics;
using MUOC.Loop;
using MUOC.Renderer;
using Microsoft.Xna.Framework;
using Uo.Pack.WorldMap;

namespace MUOC.Game.UI.Gumps
{
    // the map's picture, from tiles (MapTileStore)
    internal partial class WorldMapGump
    {
        private static readonly float _tileTurn = MathHelper.ToRadians(45);

        // null: the pack has no such map, or not as tiles need it (MapTileBuilder.CanBuild)
        private MapTileLayer _tiles;
        private MapTileBuilder _tileBuilder;

#if MUOC_DEVTOOLS
        // the gates' override of world_map_ground_textures (MUOC_WORLD_MAP_GROUND_TEXTURES=1|0)
        private static readonly bool? _groundEnv = Environment.GetEnvironmentVariable("MUOC_WORLD_MAP_GROUND_TEXTURES") switch
        {
            "1" => true,
            "0" => false,
            _ => null
        };
#else
        private static readonly bool? _groundEnv = null;
#endif

        private static bool GroundTexturesEnabled => _groundEnv ?? Settings.GlobalSettings.WorldMapGroundTextures;

        /// <summary>A built tile waits for its upload. <see cref="NoteLoopDue(World)"/> then keeps the wait short, for the
        /// loops that do not present on change: they do not read the change the tile noted. Not after this draw's upload: the
        /// next one needs a draw, and a minimised window has none.</summary>
        private bool TileReady => _tiles != null && _tiles.Waiting(AssetWake.Draws, GpuSuspend.Active);

        // for the process, built when a map first shows tiles: the colour tables, and the averaged land textures, which are
        // made as tiles need them, by whichever map. Game thread only.
        private static UOFileManager _tileFiles;
        private static MapPalette _palette;
        private static MapGround _ground;

        internal static MapPalette PaletteOf(UOFileManager files)
        {
            if (_tileFiles != files)
            {
                _palette = MapTileBuilder.PaletteOf(files);
                _ground = null;
                _tileFiles = files;
            }

            return _palette;
        }

        private void ShowTiles(int index)
        {
            UOFileManager files = Client.Game.UO.FileManager;
            PackMapRegions regions = new PackMapRegions(files.Maps);

            if (_tiles == null)
            {
                MapPalette palette = PaletteOf(files);
                MapGround ground = GroundTexturesEnabled ? _ground ??= MapGround.Of(files, new GroundThumbnails(new PackGroundTextures(files))) : null;

                _tileBuilder = new MapTileBuilder(regions, palette, ground: ground);
                _tiles = new MapTileLayer
                (
                    new MapTileStore
                    (
                        _tileBuilder,
                        new MapTileTextures(Client.Game.Gfx),
                        AssetWake.SignalChange
                    ),
                    ground != null
                );
            }

            _tileBuilder.Look = SeasonMapLook.Of(World, index);
            _tiles.Show(index, regions.FacetSize(index), GameObject.PlayerIsGargoyle(World));
            AssetWake.NoteChange(); // the next draw asks for the tiles
        }

        private void CloseTiles()
        {
            _tiles?.Dispose();
            _tiles = null;
            _tileBuilder = null;
        }

        private void UpdateTiles()
        {
            // another season, or another look of it
            if (World.InGame && SeasonMapLook.Of(World, _map.Index) != _tileBuilder.Look)
            {
                ShowTiles(_map.Index);
            }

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
            DrawTiles(batcher, view, _tiles.Between, hue, layerDepth);
            DrawTiles(batcher, view, _tiles.Over, hue, layerDepth);
        }

        private void DrawTiles(UltimaBatcher2D batcher, in MapView view, ReadOnlySpan<MapTileKey> keys, Vector3 hue, float layerDepth)
        {
            foreach (ref readonly MapTileKey key in keys)
            {
                if (_tiles.TryGet(key, out GfxTexture texture))
                {
                    MapTileView.Place(view, key.Level, key.X, key.Y, out Vector2 pivot, out Vector2 origin, out float scale);
                    batcher.Draw(texture, pivot, null, hue, view.Rotated ? _tileTurn : 0f, origin, scale, SpriteEffects.None, layerDepth);
                }
            }
        }
    }
}
