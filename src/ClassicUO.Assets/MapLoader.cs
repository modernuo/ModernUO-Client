// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.IO;
using ClassicUO.Utility.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Uo.Buffers;
using Uo.Pack;

namespace ClassicUO.Assets
{
    public class MapLoader : UOFileLoader
    {
        private const int CACHED_REGIONS = 24;

        private static readonly int RegionHeaderOffset = StructIo.SizeOf<FileHeader>();
        private static readonly int BlockTableOffset = RegionHeaderOffset + StructIo.SizeOf<RegionHeader>();

        public static int MAPS_COUNT = 6;

        private Dictionary<long, LinkedListNode<RegionData>> _regions = new Dictionary<long, LinkedListNode<RegionData>>();
        private LinkedList<RegionData> _lru = new LinkedList<RegionData>();
        private readonly object _sync = new object();
        private FacetInfo[] _facets = Array.Empty<FacetInfo>();
        // facet overlays (pack revision 1.7), by facet index: the regions that are wholly the base facet's (no file). Such
        // a region is looked up, cached and prefetched under the base facet's key, so both facets share it.
        private bool[][] _inherited = Array.Empty<bool[]>();

        // regions being decoded on the thread pool (PrefetchRegion); adopted into the cache by the next lookup that needs
        // them, under _sync, so the cache itself is only changed by callers of the lookups (the main thread). Entries
        // nobody adopts (the player turned away or changed facet) are dropped by PrunePendingLocked and on LoadMap, and
        // their buffers go back to the pool.
        private Dictionary<long, PendingLoad> _pending = new Dictionary<long, PendingLoad>();

        private readonly struct PendingLoad
        {
            public readonly Task<RegionData> Task;
            public readonly long StartedMs;

            public PendingLoad(Task<RegionData> task, long startedMs)
            {
                Task = task;
                StartedMs = startedMs;
            }
        }

        // a completed prefetch not adopted within this time is dropped; more than MaxPending entries drop the oldest
        // completed ones (a 3x3 block neighbourhood touches at most 4 regions)
        private const long PendingMaxAgeMs = 10_000;
        public const int MaxPending = 8;

        /// <summary>
        /// False (CUO_CHUNK_SYNC=1) turns prefetching off: every region decodes on the calling thread when first needed,
        /// as before the incremental chunk loading.
        /// </summary>
        public static bool PrefetchEnabled = Environment.GetEnvironmentVariable("CUO_CHUNK_SYNC") != "1";

        /// <summary>Statistics for FrameStats and the tests: regions decoded by a lookup (not prefetched), prefetches
        /// started, lookups that had to wait for a prefetch still decoding, and the time spent waiting (Stopwatch ticks).</summary>
        public int SyncLoads, PrefetchesStarted, PrefetchWaits, PendingDropped;
        public long PrefetchWaitTicks;

        public MapLoader(UOFileManager fileManager) : base(fileManager)
        {
        }

        public int[,] MapBlocksSize { get; private set; }

        public int[,] MapsDefaultSize { get; private set; }

#if CUO_DEVTOOLS
        // Callers own this scope on the mutation thread; no previous worker may overlap it.
        public Action IsolateRuntimeCaches()
        {
            lock (_sync)
            {
                if (_pending.Count != 0) throw new InvalidOperationException("Replay requires an idle map loader");
                var regions = _regions;
                var lru = _lru;
                var pending = _pending;
                var zCache = _zCache;
                var stats = (SyncLoads, PrefetchesStarted, PrefetchWaits, PendingDropped, PrefetchWaitTicks);
                var replayRegions = new Dictionary<long, LinkedListNode<RegionData>>();
                var replayLru = new LinkedList<RegionData>();
                var replayPending = new Dictionary<long, PendingLoad>();
                bool restored = false;
                Action restore = () =>
                {
                    lock (_sync)
                    {
                        if (restored) return;
                        try { ClearResources(); }
                        finally
                        {
                            _regions = regions;
                            _lru = lru;
                            _pending = pending;
                            _zCache = zCache;
                            (SyncLoads, PrefetchesStarted, PrefetchWaits, PendingDropped, PrefetchWaitTicks) = stats;
                            restored = true;
                        }
                    }
                };
                _regions = replayRegions;
                _lru = replayLru;
                _pending = replayPending;
                _zCache = null;
                SyncLoads = PrefetchesStarted = PrefetchWaits = PendingDropped = 0;
                PrefetchWaitTicks = 0;
                return restore;
            }
        }
#endif

        public override void Load()
        {
            int count = 0;

            foreach (var f in FileManager.Pack.Manifest.Facets)
            {
                count = Math.Max(count, f.Index + 1);
            }

            if (count == 0)
            {
                throw new FileNotFoundException("The asset pack has no maps.");
            }

            // refuses an overlay facet that breaks the base rules (pack revision 1.7)
            FacetOverlay.Validate(FileManager.Pack.Manifest.Facets);
            RequireOverlayRegionFiles(FileManager.Pack.Manifest);

            MAPS_COUNT = Math.Max(count, 2);
            _facets = new FacetInfo[MAPS_COUNT];
            _inherited = new bool[MAPS_COUNT][];
            MapsDefaultSize = new int[MAPS_COUNT, 2];
            MapBlocksSize = new int[MAPS_COUNT, 2];

            foreach (var f in FileManager.Pack.Manifest.Facets)
            {
                _facets[f.Index] = f;
                _inherited[f.Index] = FacetOverlay.InheritedMask(f);
            }

            // a client without map1 draws Trammel from map0, as ClassicUO did with the MUL files
            if (_facets[1] == null)
            {
                _facets[1] = _facets[0];
            }

            for (int i = 0; i < MAPS_COUNT; i++)
            {
                var f = _facets[i];

                if (f == null)
                {
                    continue;
                }

                MapsDefaultSize[i, 0] = f.Width;
                MapsDefaultSize[i, 1] = f.Height;
                MapBlocksSize[i, 0] = f.BlocksX;
                MapBlocksSize[i, 1] = f.BlocksY;
            }
        }

        /// <summary>Map patch counts (0xBF/0x18, one call per map) are not applied at run time. The converter bakes mapdif/stadif into the pack
        /// for pre-UOP installs the way ModernUO serves them (land below 6.0.0.0, statics below 7.0.9.0; Uo.Converter
        /// ClientLoad.ApplyLegacyMapRules), so the counts the server sends describe patches the pack already holds.</summary>
        public bool ApplyPatch(int map, uint land, uint statics)
        {
            if (statics != 0 || land != 0)
            {
                Log.Warn($"Server sent map patches for map {map} ({land} land, {statics} statics); ignored: the converter bakes map diffs into the pack");
            }

            return false;
        }

        public bool HasMap(int map) => (uint)map < (uint)_facets.Length && _facets[map] != null;

        public void LoadMap(int map)
        {
            if (!HasMap(map))
            {
                Log.Warn($"Map {map} is not in the asset pack");
            }

            // a facet change: prefetches of the other facets are never adopted
            lock (_sync)
            {
                long facetKey = HasMap(map) ? _facets[map].Index : -1;
                long baseKey = HasMap(map) && _facets[map].Base is int b ? b : -1;

                foreach (var kv in _pending)
                {
                    if ((kv.Key >> 40) != facetKey && (kv.Key >> 40) != baseKey)
                    {
                        DropPendingLocked(kv.Key, kv.Value.Task);
                    }
                }
            }
        }

        public void SanitizeMapIndex(ref int map)
        {
            if (!HasMap(map))
            {
                map = 0;
            }
        }

        public bool TryGetBlock(int map, int blockX, int blockY, out MapBlockData block)
        {
            block = default;

            if (!HasMap(map))
            {
                return false;
            }

            var facet = _facets[map];

            if ((uint)blockX >= (uint)facet.BlocksX || (uint)blockY >= (uint)facet.BlocksY)
            {
                return false;
            }

            int side = facet.RegionBlocks;
            RegionData region;

            lock (_sync)
            {
                region = GetRegion(facet, blockX / side, blockY / side);
            }

            return region != null && region.TryGetBlock(blockX % side, blockY % side, out block);
        }

        /// <summary>
        /// The land z of cell (x, y), or -125 when the cell has no map block (as Map.GetTileZ). The last block looked up
        /// is remembered, so the stretch calculation's 13 neighbour lookups per land cell mostly skip the lock and the
        /// region lookup. Main thread only (the cache is not synchronised).
        /// </summary>
        public sbyte GetLandZ(int map, int x, int y)
        {
            if (x < 0 || y < 0)
            {
                return -125;
            }

            int bx = x >> 3, by = y >> 3;
            var c = _zCache;

            if (c == null || c.Map != map || c.BlockX != bx || c.BlockY != by || (c.Region != null && !c.Region.Live))
            {
                // one cache object, reused (a chunk load moves between up to four blocks)
                c ??= new LandZCache();
                c.Map = map;
                c.BlockX = bx;
                c.BlockY = by;
                c.Region = null;
                c.Offset = 0;

                if (HasMap(map) && (uint)bx < (uint)_facets[map].BlocksX && (uint)by < (uint)_facets[map].BlocksY)
                {
                    var facet = _facets[map];
                    int side = facet.RegionBlocks;

                    lock (_sync)
                    {
                        c.Region = GetRegion(facet, bx / side, by / side);
                    }

                    c.Offset = c.Region.BlockOffset(bx % side, by % side);
                }

                _zCache = c;
            }

            return c.Offset == 0 ? (sbyte)-125 : c.Region.LandZ(c.Offset, ((y & 7) << 3) + (x & 7));
        }

        private sealed class LandZCache
        {
            public int Map, BlockX, BlockY;
            public RegionData Region;
            public int Offset; // 0 = no block
        }

        private LandZCache _zCache;

        /// <summary>Reads one region without caching it, for bulk readers such as the world map.</summary>
        /// <summary>
        /// Starts decoding region (rx, ry) of <paramref name="map"/> on the thread pool unless it is cached or already being
        /// decoded. Never blocks. The decoded region joins the cache on the next lookup that needs it (or IsBlockReady).
        /// </summary>
        public void PrefetchRegion(int map, int rx, int ry)
        {
            if (!PrefetchEnabled || !HasMap(map))
            {
                return;
            }

            var facet = _facets[map];
            int side = facet.RegionBlocks;

            if (rx < 0 || ry < 0 || rx * side >= facet.BlocksX || ry * side >= facet.BlocksY)
            {
                return;
            }

            lock (_sync)
            {
                StartPrefetch(facet, rx, ry);
            }
        }

        /// <summary>
        /// Prefetches every region that the square of +/- <paramref name="radius"/> tiles around tile (x, y) touches, the
        /// region under (x, y) first.
        /// </summary>
        public void PrefetchAround(int map, int x, int y, int radius)
        {
            if (!PrefetchEnabled || !HasMap(map) || x < 0 || y < 0)
            {
                return;
            }

            int tiles = _facets[map].RegionBlocks * 8;
            PrefetchRegion(map, x / tiles, y / tiles);

            int rx0 = Math.Max(0, x - radius) / tiles, rx1 = (x + radius) / tiles;
            int ry0 = Math.Max(0, y - radius) / tiles, ry1 = (y + radius) / tiles;

            for (int rx = rx0; rx <= rx1; rx++)
            {
                for (int ry = ry0; ry <= ry1; ry++)
                {
                    PrefetchRegion(map, rx, ry);
                }
            }
        }

        /// <summary>
        /// True when the regions holding block (blockX, blockY) and its eight neighbours (the land stretch reads the z of
        /// neighbouring cells) are decoded, so loading that chunk will not wait for a decode. Regions that are neither
        /// cached nor being decoded are prefetched, finished prefetches are adopted. Never blocks. Always true when
        /// prefetching is off or the block is outside the map.
        /// </summary>
        public bool IsBlockReady(int map, int blockX, int blockY)
        {
            if (!PrefetchEnabled || !HasMap(map))
            {
                return true;
            }

            var facet = _facets[map];

            if ((uint)blockX >= (uint)facet.BlocksX || (uint)blockY >= (uint)facet.BlocksY)
            {
                return true;
            }

            int side = facet.RegionBlocks;
            int rx0 = Math.Max(0, blockX - 1) / side, rx1 = Math.Min(facet.BlocksX - 1, blockX + 1) / side;
            int ry0 = Math.Max(0, blockY - 1) / side, ry1 = Math.Min(facet.BlocksY - 1, blockY + 1) / side;
            bool ready = true;

            lock (_sync)
            {
                for (int rx = rx0; rx <= rx1; rx++)
                {
                    for (int ry = ry0; ry <= ry1; ry++)
                    {
                        long key = RegionKey(Owner(facet, rx, ry), rx, ry);

                        if (_regions.ContainsKey(key))
                        {
                            continue;
                        }

                        if (_pending.TryGetValue(key, out var pending))
                        {
                            if (pending.Task.IsCompleted)
                            {
                                GetRegion(facet, rx, ry); // adopts it without waiting

                                continue;
                            }
                        }
                        else
                        {
                            StartPrefetch(facet, rx, ry);
                        }

                        ready = false;
                    }
                }
            }

            return ready;
        }

        /// <summary>Land z of cell (x, y) as GetLandZ when its region is decoded; otherwise false and a prefetch.</summary>
        public bool TryGetLandZ(int map, int x, int y, out sbyte z)
        {
            z = -125;

            if (x >= 0 && y >= 0 && !IsBlockReady(map, x >> 3, y >> 3))
            {
                return false;
            }

            z = GetLandZ(map, x, y);

            return true;
        }

        /// <summary>Number of regions being decoded on the thread pool and not yet adopted.</summary>
        public int PendingCount
        {
            get
            {
                lock (_sync)
                {
                    return _pending.Count;
                }
            }
        }

        private static long RegionKey(FacetInfo facet, int rx, int ry) => ((long)facet.Index << 40) | ((long)rx << 20) | (uint)ry;

        // the facet whose region (rx, ry) is read: an overlay's base for a wholly inherited region, else the facet itself
        private FacetInfo Owner(FacetInfo facet, int rx, int ry)
        {
            var mask = _inherited[facet.Index];

            if (mask == null)
            {
                return facet;
            }

            int i = ry * FacetOverlay.RegionsX(facet) + rx;

            return (uint)i < (uint)mask.Length && mask[i] ? _facets[facet.Base.Value] : facet;
        }

        // under _sync
        private void StartPrefetch(FacetInfo facet, int rx, int ry)
        {
            facet = Owner(facet, rx, ry);
            long key = RegionKey(facet, rx, ry);

            if (_regions.ContainsKey(key) || _pending.ContainsKey(key))
            {
                return;
            }

            PrunePendingLocked();
            PrefetchesStarted++;
            _pending[key] = new PendingLoad(StartLoad(facet, rx, ry), Environment.TickCount64);
        }

        // under _sync: drops completed prefetches older than PendingMaxAgeMs, then the oldest completed ones while
        // MaxPending or more are pending. Running ones stay (dropped on LoadMap, or adopted).
        private void PrunePendingLocked()
        {
            if (_pending.Count == 0)
            {
                return;
            }

            long now = Environment.TickCount64;

            foreach (var kv in _pending)
            {
                if (kv.Value.Task.IsCompleted && now - kv.Value.StartedMs > PendingMaxAgeMs)
                {
                    DropPendingLocked(kv.Key, kv.Value.Task);
                }
            }

            while (_pending.Count >= MaxPending)
            {
                long oldestKey = 0, oldestMs = long.MaxValue;

                foreach (var kv in _pending)
                {
                    if (kv.Value.Task.IsCompleted && kv.Value.StartedMs < oldestMs)
                    {
                        oldestMs = kv.Value.StartedMs;
                        oldestKey = kv.Key;
                    }
                }

                if (oldestMs == long.MaxValue)
                {
                    return;
                }

                DropPendingLocked(oldestKey, _pending[oldestKey].Task);
            }
        }

        // under _sync: forgets a prefetch and returns its buffer to the pool, now or when its decode finishes
        private void DropPendingLocked(long key, Task<RegionData> task)
        {
            _pending.Remove(key);
            PendingDropped++;

            if (task.IsCompleted)
            {
                ReleasePrefetch(task);
            }
            else
            {
                task.ContinueWith(static t => ReleasePrefetch(t), TaskScheduler.Default);
            }
        }

        private static void ReleasePrefetch(Task<RegionData> task)
        {
            if (task.IsCompletedSuccessfully)
            {
                ReturnBuffer(task.Result.Release());
            }
        }

        // out of line: a lambda in StartPrefetch made it allocate its closure on entry, on every call (several per frame,
        // nearly all of them returning early above)
        private Task<RegionData> StartLoad(FacetInfo facet, int rx, int ry) => Task.Run(() =>
        {
            RegionData region = LoadRegion(facet, rx, ry);
            Volatile.Read(ref RegionLoaded)?.Invoke();

            return region;
        });

        /// <summary>Any thread: a prefetched region finished loading (the client loop's asset_ready_wake installs it: chunks
        /// waiting on map data can load now).</summary>
        public static Action RegionLoaded;

        public RegionData ReadRegion(int map, int rx, int ry)
        {
            return HasMap(map) ? LoadRegion(Owner(_facets[map], rx, ry), rx, ry) : null;
        }

        /// <summary>Returns the buffer of a region from <see cref="ReadRegion"/> to the pool; the region is unusable after.</summary>
        public void ReleaseRegion(RegionData region)
        {
            if (region != null)
            {
                region.Live = false;
                ReturnBuffer(region.Release());
            }
        }

        public int RegionBlocks(int map) => HasMap(map) ? _facets[map].RegionBlocks : PackConst.RegionBlocks;

        /// <summary>A hash of the facet's region files, from the pack manifest; an overlay facet's include its base
        /// facet's (pack revision 1.7), so a cached world map image changes when the base does.</summary>
        public string GetFacetHash(int map)
        {
            if (!HasMap(map))
            {
                return "";
            }

            var prefix = $"map/{_facets[map].Index}/";
            var basePrefix = _facets[map].Base is int b ? $"map/{b}/" : null;
            var sb = new StringBuilder();

            foreach (var f in FileManager.Pack.Manifest.Files)
            {
                if (f.Path.StartsWith(prefix, StringComparison.Ordinal) || (basePrefix != null && f.Path.StartsWith(basePrefix, StringComparison.Ordinal)))
                {
                    sb.Append(f.Path).Append(f.Sha256);
                }
            }

            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..32].ToLowerInvariant();
        }

        // Refuses at open an overlay whose own region files, or the base region files they compose over, are not in the
        // manifest, so a bad pack fails here and not on the main thread mid-walk (LoadRegion stays as the backstop).
        private static void RequireOverlayRegionFiles(Manifest manifest)
        {
            HashSet<string> paths = null;

            foreach (var f in manifest.Facets)
            {
                if (f.Base is not int b)
                {
                    continue;
                }

                if (paths == null)
                {
                    paths = new HashSet<string>(manifest.Files.Count, StringComparer.Ordinal);

                    foreach (var file in manifest.Files)
                    {
                        paths.Add(file.Path);
                    }
                }

                for (int ry = 0; ry < FacetOverlay.RegionsY(f); ry++)
                {
                    for (int rx = 0; rx < FacetOverlay.RegionsX(f); rx++)
                    {
                        if (FacetOverlay.IsInherited(f, rx, ry))
                        {
                            continue;
                        }

                        string own = $"map/{f.Index}/r_{rx}_{ry}.bin", basePath = $"map/{b}/r_{rx}_{ry}.bin";

                        if (!paths.Contains(own))
                        {
                            throw new InvalidDataException($"map facet {f.Index}: {own} is missing and region {rx},{ry} is not listed in inheritedRegions; convert the pack again");
                        }

                        if (!paths.Contains(basePath))
                        {
                            throw new InvalidDataException($"map facet {f.Index}: {basePath} (the base region of {own}) is missing; convert the pack again");
                        }
                    }
                }
            }
        }

        public override void ClearResources()
        {
            lock (_sync)
            {
                foreach (var region in _lru)
                {
                    region.Live = false;
                }

                foreach (var kv in _pending)
                {
                    DropPendingLocked(kv.Key, kv.Value.Task);
                }

                foreach (var region in _lru)
                {
                    ReturnBuffer(region.Release());
                }

                _regions.Clear();
                _lru.Clear();
                _zCache = null;
            }
        }

        // under _sync
        private RegionData GetRegion(FacetInfo facet, int rx, int ry)
        {
            facet = Owner(facet, rx, ry);
            long key = RegionKey(facet, rx, ry);

            if (_regions.TryGetValue(key, out var node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);

                return node.Value;
            }

            RegionData region;

            if (_pending.Remove(key, out var pending))
            {
                var task = pending.Task;
                // a prefetch: adopt it, waiting for the rest of its decode if it is still running. The wait is never longer
                // than decoding here would take, and LoadRegion takes no lock this thread holds.
                if (!task.IsCompleted)
                {
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    ((IAsyncResult)task).AsyncWaitHandle.WaitOne();
                    PrefetchWaits++;
                    PrefetchWaitTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                }

                region = task.IsCompletedSuccessfully ? task.Result : LoadRegion(facet, rx, ry);
            }
            else
            {
                SyncLoads++;
                region = LoadRegion(facet, rx, ry);
            }

            node = _lru.AddFirst(region);
            _regions[key] = node;

            if (_lru.Count > CACHED_REGIONS)
            {
                // the evicted region's buffer goes back to the pool for the next load (the cache and TryGetBlock's
                // callers are main-thread; a block span never outlives 24 further region loads)
                var last = _lru.Last;
                _lru.RemoveLast();
                _regions.Remove(last.Value.Key);
                last.Value.Live = false;
                ReturnBuffer(last.Value.Release());
            }

            return region;
        }

        // logical region buffers (1.2-3.3 MB) come from the large pool: rented by a prefetch task, returned on the main
        // thread at eviction
        private static void ReturnBuffer(byte[] buffer) => BufferPool.ReturnShared(buffer, LargeUse.Region);

        private string RegionPath(FacetInfo facet, int rx, int ry) => PackConst.RegionPath(FileManager.Pack.PathOf(Path.Combine("map", facet.Index.ToString())), rx, ry);

        // thread-safe: called by lookups and by prefetch tasks. facet is the Owner of the region.
        private RegionData LoadRegion(FacetInfo facet, int rx, int ry)
        {
            long key = RegionKey(facet, rx, ry);
            var path = RegionPath(facet, rx, ry);

            if (!File.Exists(path))
            {
                if (facet.Base != null)
                {
                    throw new InvalidDataException($"map/{facet.Index}/r_{rx}_{ry}.bin is missing and not listed in inheritedRegions; convert the pack again");
                }

                return new RegionData(key, null, 0);
            }

            byte[] logical = null;
            int length = ReadLogical(path, ref logical);

            if (facet.Base is not int b)
            {
                return new RegionData(key, logical, length);
            }

            // an overlay region: composed with the base facet's region into one self-contained pooled buffer, so the
            // lookups read it as any other region. The overlay and base buffers go back to the pool here.
            byte[] baseLogical = null, composed = null;

            try
            {
                var basePath = RegionPath(_facets[b], rx, ry);

                if (!File.Exists(basePath))
                {
                    throw new InvalidDataException($"map/{b}/r_{rx}_{ry}.bin (the base of map/{facet.Index}) is missing; convert the pack again");
                }

                int baseLength = ReadLogical(basePath, ref baseLogical);
                int n = FacetOverlay.ComposeInto(logical.AsSpan(0, length), baseLogical.AsSpan(0, baseLength), ref composed, pooled: true);
                var region = new RegionData(key, composed, n);
                composed = null;

                return region;
            }
            finally
            {
                ReturnBuffer(logical);

                if (baseLogical != null)
                {
                    ReturnBuffer(baseLogical);
                }

                if (composed != null)
                {
                    ReturnBuffer(composed);
                }
            }
        }

        // the compressed file goes into a pooled buffer and decodes straight into a pooled logical buffer: no
        // File.ReadAllBytes, MemoryStream or ToArray copies (those were about 3.9 MB of garbage per region)
        private static int ReadLogical(string path, ref byte[] logical)
        {
            using var fh = File.OpenHandle(path);
            int size = (int)RandomAccess.GetLength(fh);
            var file = BufferPool.Rent<byte>(size);

            try
            {
                RandomAccess.Read(fh, file.AsSpan(0, size), 0);

                return RegionFile.DecompressInto(file.AsSpan(0, size), ref logical, pooled: true);
            }
            finally
            {
                BufferPool.Return(file);
            }
        }

        public sealed class RegionData
        {
            private byte[] _logical;
            private readonly int _length;
            private readonly RegionHeader _header;

            internal RegionData(long key, byte[] logical, int length)
            {
                Key = key;
                _logical = logical;
                _length = length;
                Live = true;

                if (logical != null)
                {
                    _header = MemoryMarshal.Read<RegionHeader>(logical.AsSpan(RegionHeaderOffset));
                }
            }

            internal long Key { get; }

            /// <summary>False once evicted from the cache (its buffer may then hold another region).</summary>
            internal bool Live { get; set; }

            public int BlocksW => _header.BlocksW;
            public int BlocksH => _header.BlocksH;

            internal byte[] Release()
            {
                var buffer = _logical;
                _logical = null;

                return buffer;
            }

            /// <summary>Byte offset of block (x, y) in the logical file, 0 when the block is empty or outside the region.</summary>
            internal int BlockOffset(int x, int y)
            {
                if (_logical == null || (uint)x >= _header.BlocksW || (uint)y >= _header.BlocksH)
                {
                    return 0;
                }

                // compared as uint: a corrupt 0xFFFFFFFF (or any offset with no whole block behind it) reads as no block
                uint offset = MemoryMarshal.Read<uint>(_logical.AsSpan(BlockTableOffset + (y * _header.BlocksW + x) * 4));

                return offset > (uint)_length || _length - (int)offset < PackConst.CellsPerBlock * 4 + 4 ? 0 : (int)offset;
            }

            /// <summary>Land z of cell <paramref name="cell"/> (y * 8 + x) of the block at <paramref name="offset"/>.</summary>
            internal sbyte LandZ(int offset, int cell) => (sbyte)_logical[offset + cell * 4 + 2];

            public bool TryGetBlock(int x, int y, out MapBlockData block)
            {
                block = default;
                int offset = BlockOffset(x, y);

                if (offset == 0 || offset >= _length)
                {
                    return false;
                }

                var span = _logical.AsSpan(offset, _length - offset);
                var land = MemoryMarshal.Cast<byte, LandCell>(span.Slice(0, PackConst.CellsPerBlock * 4));
                int statics = MemoryMarshal.Read<ushort>(span.Slice(PackConst.CellsPerBlock * 4));
                var cells = MemoryMarshal.Cast<byte, StaticCell>(span.Slice(PackConst.CellsPerBlock * 4 + 4, statics * 8));
                block = new MapBlockData(land, cells);

                return true;
            }
        }
    }

    public readonly ref struct MapBlockData
    {
        public MapBlockData(ReadOnlySpan<LandCell> land, ReadOnlySpan<StaticCell> statics)
        {
            Land = land;
            Statics = statics;
        }

        /// <summary>64 cells, row-major (y * 8 + x).</summary>
        public readonly ReadOnlySpan<LandCell> Land;
        public readonly ReadOnlySpan<StaticCell> Statics;
    }
}
