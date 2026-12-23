// SPDX-License-Identifier: BSD-2-Clause

#if CUO_DEVTOOLS
using System;
using ClassicUO.Game.UI.Gumps.WorldMapTiles;
using ClassicUO.Graphics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.UI.Gumps
{
    // What the session driver's map commands (EcsSessionDriver.WorldMap.cs) do to the open map. Like the same change made by
    // hand, they end up in the profile.
    internal partial class WorldMapGump
    {
        /// <summary>The zoom table's entry, or -1.</summary>
        internal static int ZoomIndexOf(float zoom) => Array.IndexOf(_zooms, zoom);

        internal string DriverView => FormattableString.Invariant(
            $"tiles {(_tiles != null ? "on" : "off")}, facet {_map.Index}, {Width}x{Height}, zoom {Zoom}, flip {(_flipMap ? "on" : "off")}, names {_nameStyle}, center {_center.X},{_center.Y}");

        /// <summary>The race the tiles are built for; the whole-facet image does not tell.</summary>
        internal string DriverGargoyle => _tiles == null ? "unknown" : _tiles.Gargoyle ? "yes" : "no";

        internal void DriverResize(int width, int height)
        {
            // now and not in the next Update: the next draw shows it
            Point size = ResizeWindow(new Point(width, height));
            Width = size.X;
            Height = size.Y;
            OnResize();
        }

        internal void DriverZoom(int index) => _zoomIndex = index;

        internal void DriverFlip(bool on) => _flipMap = on;

        internal void DriverNameStyle(MapNameStyle style) => SetNameStyle(style);

        internal void DriverCenter(int x, int y)
        {
            FreeView = true;
            _lastScroll = new Point(x, y);
            _scroll = Point.Zero;
            ScrollCenter(); // for its limits
        }

        internal bool DriverFacet(int index)
        {
            if (!Client.Game.UO.FileManager.Maps.HasMap(index))
            {
                return false;
            }

            FreeView = true; // else Update goes back to the player's facet

            if (index != _map.Index)
            {
                ChangeMap(index);
            }

            return true;
        }

        /// <summary>Starts a drag as OnMouseDown does. Returns the screen pixels a mouse goes to move the centre by that many
        /// cells.</summary>
        internal Point DriverDragStart(int cellsX, int cellsY)
        {
            FreeView = true;
            _lastScroll = _center;
            _isScrolling = true;
            CanMove = false;

            return DragPixels(cellsX, cellsY, Zoom, _flipMap);
        }

        internal static Point DragPixels(int cellsX, int cellsY, float zoom, bool flip) =>
            RotatePoint(-cellsX, -cellsY, zoom, 1, flip ? 45f : 0f);

        /// <summary>What OnMouseOver does with the mouse that far from where it was pressed.</summary>
        internal void DriverDrag(Point pixels)
        {
            _scroll = pixels;
            ScrollCenter();
        }

        internal void DriverDragEnd()
        {
            _isScrolling = false;
            CanMove = true;
            _lastScroll = _center;
        }

        internal MapDrawState DriverState()
        {
            if (_tiles != null)
            {
                return _tiles.State();
            }

            GfxTexture texture = _mapTexture.Texture;
            bool ready = !LoadPending && texture is { IsDisposed: false };

            return new MapDrawState
            {
                First = ready,
                Visible = ready,
                All = ready,
                TextureBytes = texture == null ? 0 : (long) texture.Width * texture.Height * (texture.Format == GfxFormat.Rgba8 ? 4 : 2)
            };
        }
    }
}
#endif
