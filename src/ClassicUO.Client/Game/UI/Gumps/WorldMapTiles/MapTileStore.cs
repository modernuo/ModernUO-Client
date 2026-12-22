// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using ClassicUO.Graphics;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Uo.Buffers;

namespace ClassicUO.Game.UI.Gumps.WorldMapTiles
{
    /// <summary>What one <see cref="IMapFacetTiles.Build"/> call left in the pixels.</summary>
    internal enum MapTileStep
    {
        /// <summary>Nothing to show; call again.</summary>
        None,

        /// <summary>Nothing done: what is left is being built for other tiles (<see cref="IMapFacetTiles.Expect"/>). Call
        /// again after one of them moved on.</summary>
        Later,

        /// <summary>The part of the tile that is ready; call again for more.</summary>
        Picture,

        /// <summary>The finished tile.</summary>
        Finished
    }

    internal interface IMapTileBuilder
    {
        /// <summary>Game thread: starts on a facet as a race sees it. The store disposes the result, on any thread, once
        /// the last <see cref="IMapFacetTiles.Build"/> has returned.</summary>
        IMapFacetTiles Open(int facet, bool gargoyle);
    }

    /// <summary>The pixels of one facet's tiles, for one race.</summary>
    internal interface IMapFacetTiles : IDisposable
    {
        /// <summary>One bounded piece of work on a tile (at most one region composed). Runs on a worker, two at once at most
        /// and never two on one tile. <paramref name="center"/> is the cell to start from. <paramref name="pixels"/> takes
        /// 512 x 512 RGBA8 pixels, 0 outside the facet; without <paramref name="wantPicture"/> only a finished tile is
        /// worth writing. <paramref name="shown"/> is the builder's note of what the tile's last picture held; the store
        /// keeps it for the tile and sets it to 0 when that picture is gone.</summary>
        MapTileStep Build(in MapTileKey key, Point center, bool wantPicture, ref long shown, Span<uint> pixels);

        /// <summary>Game thread: the unfinished tiles on screen, which will be built soon. A coarse tile leaves the regions
        /// of the 1:1 ones among them to those tiles.</summary>
        void Expect(ReadOnlySpan<MapTileKey> onScreen);

        /// <summary>The tile failed and is not built again before the next <see cref="Expect"/>: until then its region is no
        /// longer left to it.</summary>
        void GiveUp(in MapTileKey key);
    }

    /// <summary>The tile textures. Game thread only.</summary>
    internal interface IMapTileTextures
    {
        /// <summary>The textures are RGB565, else RGBA8.</summary>
        bool Is16Bit { get; }

        GfxTexture Create();

        /// <summary>Fills the whole texture from the start of <paramref name="pixels"/>.</summary>
        void Write(GfxTexture texture, uint[] pixels);

        void Release(GfxTexture texture);
    }

    /// <summary>
    /// The world map's tiles: at most two thread pool workers build the ones asked for, the game thread writes them into
    /// textures, and the least recently wanted ones make room under a limit.
    /// <para>Hand-over: everything the workers share is under <c>_sync</c>, which is never held while a tile is built or a
    /// texture is written. A worker owns the pixels it builds into until it posts them on the tile's <c>Ready</c> field; the
    /// game thread takes them from there and returns them to the pool. <see cref="Reset"/> and <see cref="Dispose"/> mark
    /// the old tiles dropped, so a late result goes back to the pool instead, and the facet's builder is disposed by
    /// whoever leaves it last. Textures, <c>Used</c> and <c>_tiles</c> belong to the game thread.</para>
    /// <para>Turns: a worker does one <see cref="IMapFacetTiles.Build"/> and then queues itself again, so work that others
    /// queued meanwhile (the region prefetch the game thread may be waiting for) runs in between.</para>
    /// <para>Failures: a tile that could not be built keeps the picture it has, if any, and one that could not be written has
    /// none, so the coarser tile underneath shows. Either is left alone until a request with another list of tiles:
    /// a view that stands still never tries it again, and a moving one at most once for each time its tiles change.</para>
    /// </summary>
    internal sealed class MapTileStore : IDisposable
    {
        public const int TilePixels = 512;

        private const int Area = TilePixels * TilePixels;
        private const int MaxWorkers = 2;

        /// <summary>Built pictures waiting for the game thread, 1 MB each; the workers stop there.</summary>
        private const int MaxReady = 4;

        /// <summary>Of <see cref="MaxReady"/>, the places only urgent tiles may take, so that the others never stop the
        /// workers.</summary>
        private const int UrgentReady = 2;

        private const int CoarsestLevel = 3;

        private sealed class Tile
        {
            public MapTileKey Key;

            // game thread
            public GfxTexture Texture;
            public long Used;

            // written by the game thread under _sync
            public bool Wanted, Dropped;
            public int Order; // in the wanted list
            public bool PictureLost;

            // under _sync
            public bool Busy, Finished, Later;
            public bool Failed; // no more builds until the next changed request
            public long Shown;
            public uint[] Ready;
        }

        private sealed class Session
        {
            public IMapFacetTiles Tiles;
            public int Users; // the store, and each worker inside Build
        }

        private sealed class Worker : IThreadPoolWorkItem
        {
            private readonly MapTileStore _store;
            public bool Running; // under _sync

            // what it is on, under _sync
            public Tile Tile;
            public Session Session;

            public Worker(MapTileStore store) => _store = store;

            public void Execute() => _store.Run(this);
        }

        private readonly object _sync = new object();
        private readonly IMapTileBuilder _builder;
        private readonly IMapTileTextures _textures;
        private readonly Action _wake;
        private readonly ArrayPool<uint> _pool;
        private readonly Action<IThreadPoolWorkItem> _start;
        private readonly int _capTiles;

        private readonly Worker[] _workers = new Worker[MaxWorkers];
        private readonly List<Tile> _ready = new List<Tile>(MaxReady + MaxWorkers);
        private Tile[] _wanted;
        private int _wantedCount, _urgent, _busy, _coarseBusy;
        private int _steps; // counts what can end a tile's Later; wraps
        private Session _session;
        private Point _center;

        private readonly Dictionary<MapTileKey, Tile> _tiles;
        private readonly Stack<Tile> _spareTiles = new Stack<Tile>();
        private readonly Stack<GfxTexture> _spareTextures = new Stack<GfxTexture>();
        private MapTileKey[] _keys, _expected;
        private int _textureCount, _limit;
        private long _clock;
        private bool _uploadFailed;
        private bool _workerFailed, _buildFailed; // under _sync
        private MapView _fitView;
        private int _fitFrom, _fitLevel;

        /// <param name="wake">Called on a worker when a built tile starts to wait for <see cref="UploadReady"/>.</param>
        /// <param name="pool">Pixel buffers that cross threads; null: the client's pool.</param>
        /// <param name="start">Runs a worker; null: the thread pool.</param>
        public MapTileStore(IMapTileBuilder builder, IMapTileTextures textures, Action wake, long capBytes = 32 << 20,
            ArrayPool<uint> pool = null, Action<IThreadPoolWorkItem> start = null)
        {
            _builder = builder;
            _textures = textures;
            _wake = wake;
            _pool = pool ?? SharedFamilyPool<uint>.Instance;
            _start = start ?? (static worker => ThreadPool.UnsafeQueueUserWorkItem(worker, false));
            _capTiles = (int) Math.Max(1, capBytes / (Area * (textures.Is16Bit ? sizeof(ushort) : sizeof(uint))));
            _limit = _capTiles;
            _wanted = new Tile[_capTiles];
            _keys = new MapTileKey[_capTiles];
            _expected = new MapTileKey[_capTiles];
            _tiles = new Dictionary<MapTileKey, Tile>(_capTiles + MaxReady + MaxWorkers);

            for (int i = 0; i < _workers.Length; i++)
            {
                _workers[i] = new Worker(this);
            }
        }

        /// <summary>The most tiles the cap has room for.</summary>
        public int CapTiles => _capTiles;

        /// <summary>Pictures written so far (game thread; wraps).</summary>
        public int Writes { get; private set; }

        /// <summary>A built tile waits for <see cref="UploadReady"/>.</summary>
        public bool HasReady
        {
            get
            {
                lock (_sync)
                {
                    return _ready.Count != 0;
                }
            }
        }

        /// <summary>Drops every tile and starts on a facet as a race sees it.</summary>
        public void Reset(int facet, bool gargoyle) => Replace(_builder.Open(facet, gargoyle));

        public void Dispose()
        {
            Replace(null);

            while (_spareTextures.TryPop(out GfxTexture texture))
            {
                _textures.Release(texture);
            }

            _textureCount = 0;
        }

#if CUO_DEVTOOLS
        /// <summary>Game thread: how far the last <see cref="Request"/> has come, and the memory held.</summary>
        internal MapDrawState State()
        {
            var state = new MapDrawState();

            lock (_sync)
            {
                state.Visible = state.All = _wantedCount != 0;

                for (int i = 0; i < _wantedCount; i++)
                {
                    Tile tile = _wanted[i];
                    bool done = tile.Finished && tile.Ready == null && tile.Texture != null;
                    state.All &= done;

                    if (i < _urgent)
                    {
                        state.First |= tile.Texture != null;
                        state.Visible &= done;
                    }
                }

                // pictures that wait and those being made
                state.OtherBytes = (_ready.Count + _busy) * (long) Area * sizeof(uint);
            }

            foreach (KeyValuePair<MapTileKey, Tile> entry in _tiles)
            {
                state.Tiles += entry.Value.Texture != null ? 1 : 0;
            }

            state.TextureBytes = _textureCount * (long) Area * (_textures.Is16Bit ? sizeof(ushort) : sizeof(uint));
            state.OtherBytes += (_session?.Tiles as MapFacetTiles)?.HeldBytes ?? 0;

            return state;
        }
#endif

        /// <summary>How many of the coarsest tiles stay loaded: the whole facet's, or on a facet where they would take more
        /// than an eighth of the cap those on screen.</summary>
        public int CoarseCount(in MapView view)
        {
            const int span = TilePixels << CoarsestLevel;
            long facet = (long) ((view.FacetSize.X + span - 1) / span) * ((view.FacetSize.Y + span - 1) / span);

            return facet <= _capTiles / 8 ? (int) facet : MapTileView.Count(view, CoarsestLevel);
        }

        /// <summary>The level to draw a view at: <paramref name="level"/>, or the first coarser one whose tiles fit under the
        /// cap together with the coarsest ones, which are drawn underneath. The number of tiles on screen changes while
        /// panning, so a view that did not fit once stays coarser until its zoom, turn, size or facet changes.</summary>
        public int FitLevel(in MapView view, int level)
        {
            MapView shape = view with { Center = default, Area = new Rectangle(0, 0, view.Area.Width, view.Area.Height) };

            if (shape != _fitView || level != _fitFrom)
            {
                _fitView = shape;
                _fitFrom = _fitLevel = level;
            }

            while (_fitLevel < CoarsestLevel && MapTileView.Count(view, _fitLevel) + CoarseCount(view) > _capTiles)
            {
                _fitLevel++;
            }

            return _fitLevel;
        }

        /// <summary>Replaces the list of tiles to have, most wanted first. Tiles that no worker started and that are not in it
        /// are forgotten. <paramref name="center"/> is the cell a coarse tile is filled in from. The first
        /// <paramref name="urgent"/> (default: all) are those on screen: they never wait for the others.
        /// <paramref name="limit"/> (default, and at most: the cap) is how many tiles to keep, wanted and hidden together;
        /// wanted ones past it are left out, and <see cref="UploadReady"/> releases what is over it.</summary>
        public void Request(ReadOnlySpan<MapTileKey> visible, Point center = default, int urgent = int.MaxValue, int limit = int.MaxValue)
        {
            if (_session == null)
            {
                return;
            }

            _limit = Math.Clamp(limit, 1, _capTiles);
            visible = visible.Slice(0, Math.Min(visible.Length, _limit));
            urgent = Math.Min(urgent, visible.Length);

            if (urgent == _urgent && visible.SequenceEqual(_keys.AsSpan(0, _wantedCount)))
            {
                if (center != _center)
                {
                    lock (_sync)
                    {
                        _center = center;
                    }
                }

                return;
            }

            _clock++;
            int expected = 0;

            lock (_sync)
            {
                _center = center;

                for (int i = 0; i < _wantedCount; i++)
                {
                    _wanted[i].Wanted = false;
                    _wanted[i].Used = _clock;
                }

                for (int i = 0; i < visible.Length; i++)
                {
                    if (!_tiles.TryGetValue(visible[i], out Tile tile))
                    {
                        tile = _spareTiles.TryPop(out Tile spare) ? spare : new Tile();
                        tile.Key = visible[i];
                        _tiles.Add(tile.Key, tile);
                    }

                    tile.Wanted = true;
                    tile.Failed = false;
                    tile.Order = i;
                    _wanted[i] = tile;

                    if (i < urgent && !tile.Finished)
                    {
                        _expected[expected++] = tile.Key;
                    }
                }

                _wantedCount = visible.Length;
                _urgent = urgent;
                visible.CopyTo(_keys);

                foreach (KeyValuePair<MapTileKey, Tile> entry in _tiles)
                {
                    ForgetIfEmpty(entry.Value);
                }

                // in the same lock as the tiles were read, or one that fails meanwhile would be expected for good
                _session.Tiles.Expect(_expected.AsSpan(0, expected));
                EndLater();
            }

            StartWorkers();
        }

        /// <summary>Writes up to <paramref name="max"/> built tiles into textures, the most wanted first, and returns how many
        /// it wrote. Not between queueing a tile's draw and the batcher's flush: textures over the limit are released
        /// here.</summary>
        public int UploadReady(int max = 2)
        {
            while (_textureCount > _limit && (_spareTextures.TryPop(out GfxTexture texture) || (texture = TakeFromHidden()) != null))
            {
                _textureCount--;
                _textures.Release(texture);
            }

            int uploaded = 0;
            bool taken = false;

            while (uploaded < max)
            {
                Tile tile;
                uint[] pixels;
                bool finished;

                lock (_sync)
                {
                    tile = TakeReady();

                    if (tile == null)
                    {
                        break;
                    }

                    pixels = tile.Ready;
                    tile.Ready = null;
                    tile.Later = false; // it may have a picture to give
                    finished = tile.Finished;
                }

                taken = true;

                try
                {
                    // half a picture of a tile that went off screen is not worth a texture
                    bool worthIt = tile.Wanted || finished;

                    if (worthIt && Write(tile, pixels))
                    {
                        uploaded++;
                    }
                    else
                    {
                        LosePicture(tile, worthIt);
                    }
                }
                finally
                {
                    _pool.Return(pixels);
                }

                lock (_sync)
                {
                    ForgetIfEmpty(tile);
                }
            }

            if (taken)
            {
                StartWorkers();
            }

            return uploaded;
        }

        /// <summary>The tile's texture, if one was uploaded; a coarse tile may still be filling in.</summary>
        public bool TryGet(in MapTileKey key, out GfxTexture texture)
        {
            texture = _tiles.TryGetValue(key, out Tile tile) ? tile.Texture : null;

            return texture != null;
        }

        /// <summary>RGBA8 to RGB565 in place, each channel to the nearest value: the result is the first half of
        /// <paramref name="pixels"/>.</summary>
        internal static void ToBgr565(Span<uint> pixels)
        {
            Span<ushort> packed = MemoryMarshal.Cast<uint, ushort>(pixels);

            for (int i = 0; i < pixels.Length; i++)
            {
                uint pixel = pixels[i];
                // round(v * 31 / 255) and round(v * 63 / 255) for every byte
                uint r = ((pixel & 0xFF) * 249 + 1014) >> 11;
                uint g = (((pixel >> 8) & 0xFF) * 253 + 505) >> 10;
                uint b = (((pixel >> 16) & 0xFF) * 249 + 1014) >> 11;
                packed[i] = (ushort) (r << 11 | g << 5 | b);
            }
        }

        private void Replace(IMapFacetTiles tiles)
        {
            IMapFacetTiles closed;

            lock (_sync)
            {
                foreach (KeyValuePair<MapTileKey, Tile> entry in _tiles)
                {
                    Tile tile = entry.Value;
                    tile.Dropped = true;

                    if (tile.Ready != null)
                    {
                        _pool.Return(tile.Ready);
                        tile.Ready = null;
                    }

                    if (tile.Texture != null)
                    {
                        _spareTextures.Push(tile.Texture);
                        tile.Texture = null;
                    }
                }

                _ready.Clear();
                Array.Clear(_wanted);
                _wantedCount = _urgent = 0;
                // _busy and _coarseBusy stay: they count workers, and each takes itself off when its build ends
                closed = Leave(_session);
                _session = tiles == null ? null : new Session { Tiles = tiles, Users = 1 };
            }

            _tiles.Clear();
            closed?.Dispose();
        }

        /// <summary>Under _sync: one user less; returns what the caller must dispose after the lock.</summary>
        private static IMapFacetTiles Leave(Session session) => session != null && --session.Users == 0 ? session.Tiles : null;

        /// <summary>Under _sync: takes the most wanted tile that waits, hidden ones last; null when none does.</summary>
        private Tile TakeReady()
        {
            int best = -1;

            for (int i = 0; i < _ready.Count; i++)
            {
                if (best < 0 || _ready[i].Wanted && (!_ready[best].Wanted || _ready[i].Order < _ready[best].Order))
                {
                    best = i;
                }
            }

            if (best < 0)
            {
                return null;
            }

            Tile tile = _ready[best];
            _ready.RemoveAt(best);

            return tile;
        }

        /// <summary>The tile's last picture is not on screen: the builder must give it again. After a failed upload not before
        /// the next changed request, and then also when the tile was finished.</summary>
        private void LosePicture(Tile tile, bool failed)
        {
            lock (_sync)
            {
                tile.PictureLost = true;

                if (failed)
                {
                    tile.Failed = true;
                    tile.Finished = false;
                }
            }
        }

        /// <summary>Under _sync, game thread: forgets a tile that is not wanted and holds nothing.</summary>
        private void ForgetIfEmpty(Tile tile)
        {
            if (!tile.Wanted && !tile.Busy && tile.Ready == null && tile.Texture == null && _tiles.Remove(tile.Key))
            {
                tile.Finished = tile.PictureLost = tile.Later = tile.Failed = false;
                tile.Shown = 0;
                _spareTiles.Push(tile);
            }
        }

        private bool Write(Tile tile, uint[] pixels)
        {
            GfxTexture texture = tile.Texture;

            try
            {
                texture ??= TakeTexture();

                if (texture == null)
                {
                    return false;
                }

                _textures.Write(texture, pixels);
                tile.Texture = texture;
                Writes++;

                return true;
            }
            catch (Exception ex)
            {
                // the map shows what is underneath
                if (texture != null)
                {
                    tile.Texture = null;
                    _textureCount--;
                    _textures.Release(texture);
                }

                if (!_uploadFailed)
                {
                    _uploadFailed = true;
                    Log.Error($"world map: a tile could not be uploaded: {ex}");
                }

                return false;
            }
        }

        /// <summary>A free texture, a new one while the limit allows it, or that of the tile hidden for longest.</summary>
        private GfxTexture TakeTexture()
        {
            if (_spareTextures.TryPop(out GfxTexture spare))
            {
                return spare;
            }

            if (_textureCount < _limit)
            {
                GfxTexture created = _textures.Create();
                _textureCount++;

                return created;
            }

            return TakeFromHidden();
        }

        /// <summary>The texture of the tile hidden for longest, which loses it; null when every tile with one is
        /// wanted.</summary>
        private GfxTexture TakeFromHidden()
        {
            Tile oldest = null;

            foreach (KeyValuePair<MapTileKey, Tile> entry in _tiles)
            {
                Tile tile = entry.Value;

                if (!tile.Wanted && tile.Texture != null && (oldest == null || tile.Used < oldest.Used))
                {
                    oldest = tile;
                }
            }

            if (oldest == null)
            {
                return null;
            }

            GfxTexture texture = oldest.Texture;
            oldest.Texture = null;

            lock (_sync)
            {
                oldest.PictureLost = true;
                ForgetIfEmpty(oldest);
            }

            return texture;
        }

        private void StartWorkers()
        {
            foreach (Worker worker in _workers)
            {
                lock (_sync)
                {
                    if (worker.Running || Next() == null)
                    {
                        continue;
                    }

                    worker.Running = true;
                }

                _start(worker);
            }
        }

        /// <summary>On a pool thread: nothing may leave it, or the process ends. A worker that fails outside a build stops, and
        /// the next request or upload starts it again.</summary>
        private void Run(Worker worker)
        {
            try
            {
                if (Work(worker))
                {
                    // Running stays set. From here on the worker may be on another thread.
                    _start(worker);
                }
            }
            catch (Exception ex)
            {
                IMapFacetTiles closed = null;
                bool first;

                lock (_sync)
                {
                    if (worker.Tile != null)
                    {
                        EndBuild(worker);
                    }

                    if (worker.Session != null)
                    {
                        closed = Leave(worker.Session);
                        worker.Session = null;
                    }

                    worker.Running = false;
                    first = !_workerFailed;
                    _workerFailed = true;
                }

                if (first)
                {
                    Log.Error($"world map: a tile worker failed: {ex}");
                }

                closed?.Dispose();
            }
        }

        /// <summary>Under _sync: the worker is no longer on its tile.</summary>
        private void EndBuild(Worker worker)
        {
            _busy--;
            _coarseBusy -= worker.Tile.Key.Level == CoarsestLevel ? 1 : 0;
            worker.Tile.Busy = false;
            worker.Tile = null;
        }

        /// <summary>Under _sync: something was built, so tiles that waited for it are tried again.</summary>
        private void EndLater()
        {
            _steps++;

            for (int i = 0; i < _wantedCount; i++)
            {
                _wanted[i].Later = false;
            }
        }

        /// <summary>Under _sync: tiles on screen that are not of the coarsest level are not all built, failed ones
        /// aside.</summary>
        private bool FineMissing()
        {
            for (int i = 0; i < _urgent; i++)
            {
                if (_wanted[i].Key.Level != CoarsestLevel && !_wanted[i].Finished && !_wanted[i].Failed)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Under _sync: the most wanted tile with work left that no worker is on. A tile of the coarsest level takes
        /// many regions, so only one worker is on those while finer tiles on screen are missing.</summary>
        private Tile Next()
        {
            bool skipCoarse = _coarseBusy != 0 && FineMissing();

            for (int i = 0; i < _wantedCount; i++)
            {
                Tile tile = _wanted[i];

                if (tile.Later || tile.Failed || skipCoarse && tile.Key.Level == CoarsestLevel)
                {
                    continue;
                }

                int room = i < _urgent ? MaxReady : MaxReady - UrgentReady;

                // a tile that already waits for its upload replaces its own picture, so it takes no more room
                if (!tile.Finished && !tile.Busy && (tile.Ready != null || _ready.Count + _busy < room))
                {
                    return tile;
                }
            }

            return null;
        }

        /// <summary>One build of the most wanted tile. False when there is nothing to do: the worker has stopped.</summary>
        private bool Work(Worker worker)
        {
            Tile tile;
            MapTileKey key;
            Session session;
            Point center;
            bool wantPicture;
            long shown, before;
            int steps;

            lock (_sync)
            {
                tile = Next();

                if (tile == null)
                {
                    worker.Running = false;

                    return false;
                }

                tile.Busy = true;
                _busy++;
                key = tile.Key;
                _coarseBusy += key.Level == CoarsestLevel ? 1 : 0;
                steps = _steps;
                center = _center;
                wantPicture = tile.Ready == null;
                shown = before = tile.PictureLost ? 0 : tile.Shown;
                tile.PictureLost = false;
                session = _session;
                session.Users++;
                worker.Tile = tile;
                worker.Session = session;
            }

            uint[] pixels = null;
            MapTileStep step;
            bool failed = false;

            try
            {
                pixels = _pool.Rent(Area);
                step = session.Tiles.Build(key, center, wantPicture, ref shown, pixels.AsSpan(0, Area));
            }
            catch (Exception ex)
            {
                NoteBuildFailed(key, ex);
                step = MapTileStep.None;
                failed = true;
            }

            if (step >= MapTileStep.Picture && _textures.Is16Bit)
            {
                ToBgr565(pixels.AsSpan(0, Area));
            }

            uint[] unused = pixels;
            IMapFacetTiles closed;
            bool wake = false;

            lock (_sync)
            {
                EndBuild(worker);

                if (failed)
                {
                    // whatever the build noted, it gave no picture
                    tile.Shown = before;
                    tile.Failed = true;
                    session.Tiles.GiveUp(key);
                }
                else
                {
                    tile.Shown = shown;
                }

                if (step != MapTileStep.Later)
                {
                    EndLater();
                }
                else if (steps == _steps)
                {
                    // else what it waits for may have come meanwhile
                    tile.Later = true;
                }

                if (!tile.Dropped && step >= MapTileStep.Picture)
                {
                    tile.Finished = step == MapTileStep.Finished;
                    unused = tile.Ready;
                    tile.Ready = pixels;

                    if (unused == null)
                    {
                        _ready.Add(tile);
                        wake = _ready.Count == 1;
                    }
                }

                closed = Leave(session);
                worker.Session = null;
            }

            if (unused != null)
            {
                _pool.Return(unused);
            }

            closed?.Dispose();

            if (wake)
            {
                _wake();
            }

            return true;
        }

        private void NoteBuildFailed(in MapTileKey key, Exception ex)
        {
            lock (_sync)
            {
                if (_buildFailed)
                {
                    return;
                }

                _buildFailed = true;
            }

            Log.Error($"world map: tile {key} could not be built (later ones are not logged): {ex}");
        }
    }

#if CUO_DEVTOOLS
    /// <summary>What the session driver's <c>map wait</c> waits for and logs.</summary>
    internal struct MapDrawState
    {
        /// <summary>A tile on screen has a picture; every tile on screen is built and uploaded; every tile asked for is.
        /// The whole-facet image has all three at once.</summary>
        public bool First, Visible, All;

        /// <summary>Tiles with a texture.</summary>
        public int Tiles;

        /// <summary>Kept averages, heights at region edges and pixel buffers; not the map loader's own caches.</summary>
        public long OtherBytes;

        public long TextureBytes;
    }
#endif
}
