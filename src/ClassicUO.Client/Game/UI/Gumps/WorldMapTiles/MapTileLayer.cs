// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Graphics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.UI.Gumps.WorldMapTiles
{
    /// <summary>The world map gump's tiles for the facet it shows: which ones it asks for, what it draws, and when the built
    /// ones are written into textures. Game thread only.</summary>
    internal sealed class MapTileLayer : IDisposable
    {
        private const int CoarsestLevel = 3;

        // Screen pixels of the map: up to the small one the tiles may take half the cap (16 MB), from the large one on all of
        // it, and in between in proportion.
        private const int SmallArea = 1000 * 800;
        private const int LargeArea = 2560 * 1440;

        private readonly MapTileStore _store;
        private readonly bool _groundTextures;
        private int _facet;
        private Point _facetSize;
        private MapTileKey[] _keys = Array.Empty<MapTileKey>();
        private MapTileKey[] _around = Array.Empty<MapTileKey>();
        private MapTileKey[] _between = Array.Empty<MapTileKey>();
        private int _under, _over, _count;
        private int _betweenCount, _overAt;
        private bool _betweenFits;
        private MapView _view, _shape;
        private bool _chosen;
        private int _mostNeeded;
        private int _lastUploadDraw = -1;

        /// <param name="groundTextures">The store's builder makes the detail levels.</param>
        public MapTileLayer(MapTileStore store, bool groundTextures = false)
        {
            _store = store;
            _groundTextures = groundTextures;
        }

        /// <summary>The race the tiles are built for.</summary>
        public bool Gargoyle { get; private set; }

        /// <summary>The coarse tiles on screen, drawn first: they show wherever a tile of <see cref="Over"/> is not there
        /// yet. Empty when the view itself is at that level.</summary>
        public ReadOnlySpan<MapTileKey> Under => _keys.AsSpan(0, _under);

        /// <summary>Under a detail level, the 1:1 tiles on screen, drawn second: enlarged, they show until the detail tiles
        /// are there.</summary>
        public ReadOnlySpan<MapTileKey> Between => _between.AsSpan(0, _betweenCount);

        public ReadOnlySpan<MapTileKey> Over => _keys.AsSpan(_overAt, _over);

        /// <summary>Changes with the picture the tiles give of one view.</summary>
        public int DrawnState => HashCode.Combine(_facet, Gargoyle, _store.Writes);

        /// <summary>Drops every tile and starts on a facet.</summary>
        public void Show(int facet, Point facetSize, bool gargoyle)
        {
            _facet = facet;
            _facetSize = facetSize;
            Gargoyle = gargoyle;
            _under = _over = _count = _betweenCount = _overAt = 0;
            _chosen = false;
            _store.Reset(facet, gargoyle);
        }

        /// <summary>The gump's Update. <paramref name="draw"/> counts the draws started so far: several Updates can run
        /// between two frames, and the upload limit is per frame. <paramref name="suspended"/>: the GPU device is lost, tiles
        /// wait. True when the next frame shows something new.</summary>
        public bool Update(bool gargoyle, int draw, bool suspended)
        {
            bool changed = gargoyle != Gargoyle;

            if (changed)
            {
                Show(_facet, _facetSize, gargoyle);
            }

            if (_lastUploadDraw != draw && !suspended && _store.UploadReady() != 0)
            {
                _lastUploadDraw = draw;
                changed = true;
            }

            return changed;
        }

        /// <summary>A built tile waits that the next <see cref="Update"/> would write.</summary>
        public bool Waiting(int draw, bool suspended) => _lastUploadDraw != draw && !suspended && _store.HasReady;

        /// <summary>Asks for the tiles of a view and fills <see cref="Under"/> and <see cref="Over"/>. False when the pack
        /// has no such facet. In this order: the coarsest tiles on screen, under a detail level the few 1:1 tiles on screen
        /// (if there is room for them), the tiles of the view's level on screen, the facet's other coarsest tiles (they stay
        /// loaded, so ground never comes in black), and one ring of tiles around the screen.</summary>
        public bool Choose(Point center, in Rectangle area, float zoom, bool rotated, out MapView view)
        {
            view = new MapView(_facet, Gargoyle, _facetSize, center, area, zoom, rotated);

            if (_facetSize.X <= 0 || _facetSize.Y <= 0)
            {
                return false;
            }

            if (_chosen && view == _view)
            {
                return true;
            }

            _view = view;
            _chosen = true;

            int level = _store.FitLevel(view, MapTileView.LevelFor(zoom, _groundTextures));
            int around = MapTileView.Count(view, level, 1);
            int coarse = _store.CoarseCount(view);
            _over = MapTileView.Count(view, level);
            _under = level == CoarsestLevel ? 0 : MapTileView.Count(view, CoarsestLevel);
            NoteShape(view);
            _betweenCount = level < 0 ? MapTileView.Count(view, 0) : 0;
            _betweenFits &= _betweenCount + _over + coarse <= Room(view);

            Grow(ref _keys, _under + _betweenCount + _over + coarse + around);
            Grow(ref _between, _betweenCount);
            Grow(ref _around, around);

            MapTileView.Collect(view, CoarsestLevel, _keys.AsSpan(0, _under));
            MapTileView.Collect(view, 0, _between.AsSpan(0, _betweenCount));
            _overAt = _under;

            if (_betweenFits)
            {
                Between.CopyTo(_keys.AsSpan(_under));
                _overAt += _betweenCount;
            }

            MapTileView.Collect(view, level, _keys.AsSpan(_overAt, _over));
            _count = _overAt + _over;
            int onScreen = _count;

            if (coarse > (level == CoarsestLevel ? _over : _under))
            {
                AddOtherCoarse();
            }

            int loaded = _count;

            foreach (ref readonly MapTileKey key in _around.AsSpan(0, MapTileView.Collect(view, level, _around.AsSpan(0, around), 1)))
            {
                AddIfNew(key);
            }

            _store.Request(_keys.AsSpan(0, _count), center, onScreen, Limit(view, loaded));

            return true;
        }

        /// <summary>How many tiles to keep: those asked for and a quarter more (at least 4) for panning back, up to the share
        /// of the cap that the map's size on screen gives; never fewer than <paramref name="loaded"/>, those
        /// on screen and the coarsest ones. The number asked for changes while panning, so the most so far counts until the
        /// zoom, turn, size or facet changes: a pan makes no textures only to release them again.</summary>
        private int Limit(in MapView view, int loaded)
        {
            _mostNeeded = Math.Max(_mostNeeded, _count);

            return Math.Max(loaded, Math.Min(Room(view), _mostNeeded + Math.Max(4, _mostNeeded / 4)));
        }

        /// <summary>What is remembered while panning starts over with another zoom, turn, size or facet.</summary>
        private void NoteShape(in MapView view)
        {
            MapView shape = view with { Center = default, Area = new Rectangle(0, 0, view.Area.Width, view.Area.Height) };

            if (shape != _shape)
            {
                _shape = shape;
                _mostNeeded = 0;
                _betweenFits = true;
            }
        }

        /// <summary>The share of the cap that the map's size on screen gives, in tiles.</summary>
        private int Room(in MapView view)
        {
            double share = Math.Clamp((view.Area.Width * (double) view.Area.Height - SmallArea) / (LargeArea - SmallArea), 0, 1);

            return (int) (_store.CapTiles * (0.5 + 0.5 * share));
        }

        private void AddOtherCoarse()
        {
            const int span = MapTileStore.TilePixels << CoarsestLevel;

            for (int y = 0; y * span < _facetSize.Y; y++)
            {
                for (int x = 0; x * span < _facetSize.X; x++)
                {
                    AddIfNew(new MapTileKey(_facet, CoarsestLevel, (short) x, (short) y, Gargoyle));
                }
            }
        }

        private void AddIfNew(in MapTileKey key)
        {
            if (!_keys.AsSpan(0, _count).Contains(key))
            {
                _keys[_count++] = key;
            }
        }

        private static void Grow(ref MapTileKey[] keys, int count)
        {
            if (keys.Length < count)
            {
                keys = new MapTileKey[Math.Max(count, 2 * keys.Length)];
            }
        }

        /// <summary>Tiles wait for the next frame's uploads.</summary>
        public bool HasReady => _store.HasReady;

        public bool TryGet(in MapTileKey key, out GfxTexture texture) => _store.TryGet(key, out texture);

#if CUO_DEVTOOLS
        internal MapDrawState State() => _store.State();
#endif

        public void Dispose() => _store.Dispose();
    }
}
