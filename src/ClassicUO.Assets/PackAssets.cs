// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Utility.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Uo.Pack;
using Uo.Buffers;

namespace ClassicUO.Assets
{
    /// <summary>
    /// The converted asset pack (docs/dev/pack-format.md). It is the only runtime source for art, texmaps,
    /// maps, tiledata, hues, radarcol, animations, animdata, multis, lights and tileart appearances.
    /// </summary>
    public sealed class PackAssets : IDisposable
    {
        public const string DefaultFolderName = "pack";

        private PackAssets(string root, ManifestSnapshot snapshot)
        {
            Manifest manifest = snapshot.Manifest;
            Root = root;
            ManifestKey = Convert.ToHexStringLower(snapshot.Sha256.AsSpan(0, 16));
            Manifest = manifest;
            UseArtDir(Path.Combine(root, "art"));
            Tex = new PackPages(Path.Combine(root, "tex"), 8 << 20);
            Anim = new PackPages(Path.Combine(root, "anim"), 32 << 20);
            var items = RenderMetadataAdmission.LoadItems(root, manifest, out string reason);
            RenderMetadata = RenderStaticAdmission.Load(root, manifest, items, out bool statics, out bool seasons, out string semanticReason);
            RenderStaticsPresent = statics;
            RenderSeasonsPresent = seasons;
            RenderMetadataReason = reason ?? semanticReason;
            var poses = PackPoseMetadata.Load(root, manifest, out string poseReason);
            if (!ReferenceEquals(poses, RenderPoses.Empty)) RenderMetadata = new RenderMetadata(RenderMetadata, poses);
            var clips = PackClipMetadata.Load(root, manifest, out string clipReason);
            if (!ReferenceEquals(clips, RenderClips.Empty)) RenderMetadata = new RenderMetadata(RenderMetadata, clips);
            if (clipReason != null) Log.Warn($"Render metadata: clips disabled ({clipReason}); using legacy defaults");
            if (poseReason != null) Log.Warn($"Render metadata: poses disabled ({poseReason}); using legacy defaults");
            if (reason != null) Log.Warn($"Render metadata: items disabled ({reason}); using legacy defaults");
            if (semanticReason != null) Log.Warn($"Render metadata: {semanticReason}; using family defaults");
        }

        public string Root { get; }
        public Manifest Manifest { get; }

        /// <summary>The name of this manifest in the client's caches (<see cref="SharedTableCache.PackKeyOf"/>), from the bytes
        /// that were read when the pack was opened.</summary>
        public string ManifestKey { get; }
        public PackPages Art { get; private set; }

        /// <summary>The folder art pages and their sprite table are read from: the pack's, or the client's own layout of
        /// them (art_layout_cache).</summary>
        public string ArtDir { get; private set; }
        public PackPages Tex { get; }
        public PackPages Anim { get; }
        public RenderMetadata RenderMetadata { get; }
        public bool RenderStaticsPresent { get; }
        public bool RenderSeasonsPresent { get; }
        public string RenderMetadataReason { get; }

        public string PathOf(string relative) => Path.Combine(Root, relative);

        private const string FileKey = "pack-file";

        /// <summary>Reads one file while the assets load. An error that comes from the file is marked with its path, which
        /// many of them do not say (<see cref="FileOf"/>).</summary>
        public static T ReadFile<T>(string path, Func<string, T> read)
        {
            try
            {
                return read(path);
            }
            // overflow: a damaged count
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or OverflowException)
            {
                e.Data[FileKey] = path;

                throw;
            }
        }

        /// <summary>The pack file that caused <paramref name="e"/>, relative to the pack with '/'; null when it was none.</summary>
        public static string FileOf(Exception e, string root)
        {
            string path = e.Data[FileKey] as string ?? (e as FileNotFoundException)?.FileName;

            if (string.IsNullOrEmpty(path) || !PublishedPacks.IsSameOrUnder(Path.GetFullPath(path), Path.GetFullPath(root)))
            {
                return null;
            }

            return Path.GetRelativePath(root, path).Replace('\\', '/');
        }

        /// <summary>The layout at <see cref="ArtDir"/> does not hold what was built: read the pack's own art instead.</summary>
        internal volatile bool ArtLayoutDamaged;

        /// <summary>Before the first art read, or through <see cref="ArtLoader.LeaveBrokenLayout"/>.</summary>
        internal void UseArtDir(string dir)
        {
            ArtDir = dir;
            Art = new PackPages(dir, 48 << 20);
        }

        /// <summary>
        /// Resolves the pack folder: the configured path if set, else a "pack" folder next to the client, else one in
        /// the UO directory.
        /// </summary>
        public static string Resolve(string configured, string clientDir, string uoPath)
        {
            if (!string.IsNullOrWhiteSpace(configured))
            {
                return Path.GetFullPath(configured);
            }

            foreach (var dir in new[] { clientDir, uoPath })
            {
                if (string.IsNullOrEmpty(dir))
                {
                    continue;
                }

                var candidate = Path.Combine(dir, DefaultFolderName);

                if (File.Exists(Path.Combine(candidate, "manifest.json")))
                {
                    return candidate;
                }
            }

            return Path.Combine(clientDir ?? "", DefaultFolderName);
        }

        public static PackAssets Open(string root) => Open(root, null, requireRevision12: true);

        /// <summary><see cref="Open(string)"/> with a manifest the caller has already read; the file is not read again.</summary>
        public static PackAssets Open(string root, ManifestSnapshot snapshot) => Open(root, snapshot, requireRevision12: true);

        /// <summary>
        /// Tests on reference packs converted before revision 1.2: everything <see cref="Open"/> checks except the 1.2
        /// tables (skills.bin).
        /// </summary>
        internal static PackAssets OpenBefore12ForTests(string root) => Open(root, null, requireRevision12: false);

        private static PackAssets Open(string root, ManifestSnapshot snapshot, bool requireRevision12)
        {
            if (snapshot == null)
            {
                var manifestPath = Path.Combine(root, "manifest.json");

                if (!File.Exists(manifestPath))
                {
                    throw new FileNotFoundException($"No asset pack at '{root}' (manifest.json missing). Convert the client with Uo.Converter and pass -pack <dir>.", manifestPath);
                }

                snapshot = ManifestFileIo.ReadSnapshot(manifestPath);
            }

            Manifest manifest = snapshot.Manifest;

            if (manifest.Version > PackConst.Version)
            {
                throw new InvalidDataException($"Pack format {manifest.Version} is newer than this client supports ({PackConst.Version}).");
            }

            foreach (var required in new[]
            {
                TableConst.TileDataFile, "hues_raw.bin", "radarcol.bin", "multis.bin", "lights.bin",
                "tileart.bin", "equipconv.bin", "art/sprites.bin", "tex/texmaps.bin", "anim/anim.bin",
                "anim/palettes.bin", "anim/animdata.bin"
            })
            {
                if (!File.Exists(Path.Combine(root, required)))
                {
                    throw new FileNotFoundException($"Incomplete asset pack: '{required}' is missing (format 1.1 required: convert the client again with Uo.Converter).", Path.Combine(root, required));
                }
            }

            // revision 1.2: the skills come from the pack (every supported install has skills.mul); a pack converted
            // before it would leave the client without a skill list
            if (requireRevision12 && !File.Exists(Path.Combine(root, MiscConst.SkillsFile)))
            {
                throw new FileNotFoundException($"Incomplete asset pack: '{MiscConst.SkillsFile}' is missing (format 1.2 required: convert the client again with Uo.Converter).", Path.Combine(root, MiscConst.SkillsFile));
            }

            // revision 1.6: pages, regions and records are zstd; Brotli packs are refused at startup with the convert-again
            // message (every reader refuses them too, PackCodec.OfFileKind / PackCodec.Check)
            CheckCodecRevision(PackConst.PagePath(Path.Combine(root, "art"), 0));

            Log.Trace($"Asset pack: {root} (format {manifest.Version}, from {manifest.SourceClientVersion})");

            return new PackAssets(root, snapshot);
        }

        private static void CheckCodecRevision(string page)
        {
            if (!File.Exists(page))
            {
                return;
            }

            FileHeader? header = ReadFile<FileHeader?>(page, static path =>
            {
                using var fh = File.OpenHandle(path);
                FileHeader read = default;

                return RandomAccess.Read(fh, MemoryMarshal.AsBytes(new Span<FileHeader>(ref read)), 0) == StructIo.SizeOf<FileHeader>()
                    ? read
                    : null;
            });

            // outside ReadFile: a pack of a retired codec is not damaged, it must be converted again
            if (header is { } known)
            {
                PackCodec.OfFileKind(known.Kind, page);
            }
        }

        /// <summary>Tests: a pack folder without the files <see cref="Open"/> requires.</summary>
        internal static PackAssets OpenForTests(string root) => new PackAssets(root,
            File.Exists(Path.Combine(root, "manifest.json"))
                ? ManifestFileIo.ReadSnapshot(Path.Combine(root, "manifest.json"))
                : new ManifestSnapshot(new Manifest(), new byte[32]));

        public void Dispose()
        {
            Art.Clear();
            Tex.Clear();
            Anim.Clear();
        }
    }

    /// <summary>
    /// Mip-0 texel access to a folder of atlas pages. Chunked pages are decoded one 1 MiB chunk at a time, so a sprite
    /// costs only the chunks its rows touch; decoded chunks stay in an LRU bounded by <c>cacheBytes</c>.
    /// Thread-safe: a chunk decodes outside the lock (several threads can decode at once) into a buffer reused from an
    /// evicted chunk, and every copy out of a cached chunk happens under the lock, so an evicted buffer is never in use.
    /// A chunk another thread is decoding is waited for, not decoded a second time (the main thread and a prefetch worker
    /// asking for the same direction decoded it twice).
    /// </summary>
    public sealed class PackPages
    {
        private static readonly int FileHeaderSize = StructIo.SizeOf<FileHeader>();
        private static readonly int PageHeaderSize = StructIo.SizeOf<PageHeader>();

        private readonly string _dir;
        private readonly long _cacheBytes;
        private readonly Dictionary<int, PageInfo> _pages = new Dictionary<int, PageInfo>();
        private readonly Dictionary<long, LinkedListNode<Chunk>> _chunks = new Dictionary<long, LinkedListNode<Chunk>>();
        private readonly LinkedList<Chunk> _lru = new LinkedList<Chunk>();
        private readonly object _sync = new object();
        // chunks a thread is decoding now (under _sync); readers of one wait on _sync, the decoder pulses when it publishes
        private readonly HashSet<long> _decoding = new HashSet<long>();
        private long _cachedBytes;
        private int _decodedChunks, _waitedChunks;

        public PackPages(string dir, long cacheBytes)
        {
            _dir = dir;
            _cacheBytes = cacheBytes;
        }

        public long CachedBytes => _cachedBytes;
        public int DecodedChunks => _decodedChunks;

        /// <summary>Reads that waited for another thread's decode of the same chunk instead of decoding it again.</summary>
        public int WaitedChunks => _waitedChunks;

        public PageHeader GetHeader(int page) => GetPage(page).Header;

        /// <summary>Copies a <paramref name="w"/> x <paramref name="h"/> rect of mip 0 into <paramref name="dst"/>, rows packed.</summary>
        public void ReadRect(int page, int x, int y, int w, int h, Span<byte> dst)
        {
            var info = GetPage(page);
            int bpp = BytesPerTexel(info.Header.Format);
            int side = info.Header.Width;
            int rowBytes = w * bpp;

            for (int row = 0; row < h; row++)
            {
                long logical = PageHeaderSize + ((long)(y + row) * side + x) * bpp;
                ReadLogical(info, page, logical, dst.Slice(row * rowBytes, rowBytes), false);
            }
        }

        /// <summary>True when every chunk under the rect is decoded and cached, so a <see cref="ReadRect"/> would not decode.</summary>
        public bool IsResident(int page, int x, int y, int w, int h)
        {
            lock (_sync)
            {
                if (!_pages.TryGetValue(page, out var info))
                {
                    return false;
                }

                ChunkRange(info, x, y, w, h, out long first, out long last);

                for (long c = first; c <= last; c++)
                {
                    if (!_chunks.ContainsKey(((long)page << 32) | (uint)c))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>Decodes the chunks under a rect into the cache without copying anything out (prefetch).</summary>
        public void Touch(int page, int x, int y, int w, int h)
        {
            var info = GetPage(page);
            ChunkRange(info, x, y, w, h, out long first, out long last);

            for (long c = first; c <= last; c++)
            {
                ReadLogical(info, page, c * info.ChunkBytes, Span<byte>.Empty, true);
            }
        }

        public void Clear()
        {
            lock (_sync)
            {
                foreach (var chunk in _lru)
                {
                    ReturnBufferLocked(chunk.Data);
                }

                _chunks.Clear();
                _lru.Clear();
                _pages.Clear();
                _cachedBytes = 0;
            }
        }

        public static int BytesPerTexel(PixelFormat format) => format switch
        {
            PixelFormat.B5G5R5A1 => 2,
            PixelFormat.Indexed8 => 1,
            PixelFormat.Rgba8 => 4,
            _ => throw new NotSupportedException($"pack pixel format {format}")
        };

        private static void ChunkRange(PageInfo info, int x, int y, int w, int h, out long first, out long last)
        {
            int bpp = BytesPerTexel(info.Header.Format);
            long side = info.Header.Width;
            first = (PageHeaderSize + (y * side + x) * bpp) / info.ChunkBytes;
            last = (PageHeaderSize + ((y + Math.Max(h, 1) - 1) * side + x + Math.Max(w, 1)) * bpp - 1) / info.ChunkBytes;
        }

        private void ReadLogical(PageInfo info, int page, long offset, Span<byte> dst, bool touchOnly)
        {
            do
            {
                int index = (int)(offset / info.ChunkBytes);
                int within = (int)(offset - (long)index * info.ChunkBytes);
                long key = ((long)page << 32) | (uint)index;
                int n;
                bool decode = false;

                lock (_sync)
                {
                    while ((n = TryCopyLocked(key, within, dst, touchOnly)) < 0 && _decoding.Contains(key))
                    {
                        // another thread decodes this chunk: woken when it publishes (or fails), then copy or decode
                        _waitedChunks++;
                        Monitor.Wait(_sync);
                    }

                    if (n < 0)
                    {
                        _decoding.Add(key);
                        decode = true;
                    }
                }

                if (decode)
                {
                    // miss: decode outside the lock, then publish and wake the readers waiting above
                    byte[] buffer = null;
                    int length = 0;

                    try
                    {
                        buffer = RentBuffer(info.ChunkBytes);
                        length = DecodeChunk(info, page, index, buffer);
                        Interlocked.Increment(ref _decodedChunks);
                    }
                    catch
                    {
                        buffer = null;

                        throw;
                    }
                    finally
                    {
                        lock (_sync)
                        {
                            _decoding.Remove(key);

                            if (buffer != null)
                            {
                                if (_chunks.ContainsKey(key))
                                {
                                    ReturnBufferLocked(buffer);
                                }
                                else
                                {
                                    InsertLocked(key, buffer, length);
                                }

                                n = TryCopyLocked(key, within, dst, touchOnly);
                            }

                            Monitor.PulseAll(_sync);
                        }
                    }
                }

                if (touchOnly)
                {
                    return;
                }

                if (n <= 0)
                {
                    throw new InvalidDataException($"page {page}: read past the end of the page");
                }

                dst = dst.Slice(n);
                offset += n;
            }
            while (!dst.IsEmpty);
        }

        // -1 = not cached, else the bytes copied (0 when touchOnly)
        private int TryCopyLocked(long key, int within, Span<byte> dst, bool touchOnly)
        {
            if (!_chunks.TryGetValue(key, out var node))
            {
                return -1;
            }

            _lru.Remove(node);
            _lru.AddFirst(node);

            if (touchOnly)
            {
                return 0;
            }

            var chunk = node.Value;
            int n = Math.Min(dst.Length, chunk.Length - within);

            if (n > 0)
            {
                chunk.Data.AsSpan(within, n).CopyTo(dst);
            }

            return n;
        }

        private void InsertLocked(long key, byte[] buffer, int length)
        {
            var node = _lru.AddFirst(new Chunk { Key = key, Data = buffer, Length = length });
            _chunks[key] = node;
            _cachedBytes += buffer.Length;

            while (_cachedBytes > _cacheBytes && _lru.Count > 1)
            {
                var last = _lru.Last;
                _lru.RemoveLast();
                _chunks.Remove(last.Value.Key);
                _cachedBytes -= last.Value.Data.Length;
                ReturnBufferLocked(last.Value.Data);
            }
        }

        // Chunk buffers come from the large pool: decoded on any thread, returned at eviction on any thread.
        private static byte[] RentBuffer(int size) => BufferPool.RentShared<byte>(size, LargeUse.Page);

        private static void ReturnBufferLocked(byte[] buffer) => BufferPool.ReturnShared(buffer, LargeUse.Page);

        // decodes chunk `index` into `buffer` (capacity info.ChunkBytes) and returns its length
        private int DecodeChunk(PageInfo info, int page, int index, byte[] buffer)
        {
            using var fh = File.OpenHandle(PackConst.PagePath(_dir, page));
            long start = (long)index * info.ChunkBytes;
            int length = (int)Math.Min(info.ChunkBytes, info.LogicalBytes - start);
            var dst = buffer.AsSpan(0, length);

            if (info.Codec == PackCodec.Raw)
            {
                RandomAccess.Read(fh, dst, FileHeaderSize + start);

                return length;
            }

            int size = (int)info.ChunkSizes[index];

            if (size > PackCodec.MaxStoredBytes(info.Codec, length))
            {
                throw new InvalidDataException($"page {page}: corrupt chunk {index}");
            }

            var compressed = BufferPool.Rent<byte>(size);

            try
            {
                RandomAccess.Read(fh, compressed.AsSpan(0, size), info.ChunkOffsets[index]);
                // the decoding thread's codec context: chunks decode on any worker
                PackCodec.ForThread(info.Codec).Decode(compressed.AsSpan(0, size), dst);
                PackDecodeCounts.PageChunk(length);
            }
            catch (InvalidDataException e)
            {
                throw new InvalidDataException($"page {page}: corrupt chunk {index}", e);
            }
            finally
            {
                BufferPool.Return(compressed);
            }

            return length;
        }

        private PageInfo GetPage(int page)
        {
            lock (_sync)
            {
                if (_pages.TryGetValue(page, out var cached))
                {
                    return cached;
                }
            }

            var path = PackConst.PagePath(_dir, page);
            PageInfo info;

            using (var fh = File.OpenHandle(path))
            {
                FileHeader fileHeader = default;
                RandomAccess.Read(fh, MemoryMarshal.AsBytes(new Span<FileHeader>(ref fileHeader)), 0);

                if (fileHeader.Magic != PackConst.MagicPage || !PackConst.VersionSupported(fileHeader.Version))
                {
                    throw new InvalidDataException($"'{path}' is not a supported pack page");
                }

                // the codec is resolved once per page file; a Brotli page (revision 1.5 or older) is refused here
                info = new PageInfo { Codec = PackCodec.OfFileKind(fileHeader.Kind, path) };

                if (info.Codec == PackCodec.Raw)
                {
                    info.LogicalBytes = RandomAccess.GetLength(fh) - FileHeaderSize;
                    info.ChunkBytes = 1 << 20;
                }
                else
                {
                    ChunkedHeader ch = default;
                    RandomAccess.Read(fh, MemoryMarshal.AsBytes(new Span<ChunkedHeader>(ref ch)), FileHeaderSize);
                    ChunkedFile.Check(ch);
                    info.LogicalBytes = (long)ch.LogicalBytes;
                    info.ChunkBytes = (int)ch.ChunkBytes;
                    info.ChunkSizes = new uint[ch.ChunkCount];
                    long table = FileHeaderSize + ChunkedFile.HeaderBytes;
                    RandomAccess.Read(fh, MemoryMarshal.AsBytes(info.ChunkSizes.AsSpan()), table);
                    info.ChunkOffsets = new long[ch.ChunkCount];
                    long offset = table + 4L * ch.ChunkCount;

                    for (int i = 0; i < info.ChunkSizes.Length; i++)
                    {
                        info.ChunkOffsets[i] = offset;
                        offset += info.ChunkSizes[i];
                    }
                }
            }

            // the PageHeader comes from chunk 0, which then stays cached for the sprites in it
            PageHeader pageHeader = default;
            ReadLogical(info, page, 0, MemoryMarshal.AsBytes(new Span<PageHeader>(ref pageHeader)), false);
            info.Header = pageHeader;

            if (info.Header.Width != info.Header.Height || info.Header.Width == 0)
            {
                throw new InvalidDataException($"'{path}': bad page size");
            }

            lock (_sync)
            {
                if (_pages.TryGetValue(page, out var raced))
                {
                    return raced;
                }

                _pages[page] = info;
            }

            return info;
        }

        private sealed class PageInfo
        {
            public ushort Codec;
            public long LogicalBytes;
            public int ChunkBytes;
            public uint[] ChunkSizes;
            public long[] ChunkOffsets;
            public PageHeader Header;
        }

        private sealed class Chunk
        {
            public long Key;
            public byte[] Data;
            public int Length;
        }
    }
}
