// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using System.Buffers;
using System.Diagnostics;
using MUOC.Assets;
using MUOC.Graphics;
using Uo.Buffers;

namespace MUOC.Renderer.Gumps
{
    /// <summary>
    /// Gump textures. <see cref="GetGump"/> is synchronous: gump controls take their size and their existence from it
    /// at construction, so a gump the client asks for is always decoded by the time the call returns. With a pack the
    /// decode reads one record (pooled buffers, no copies) and the size and existence of any gump are known without
    /// decoding (<see cref="TryGetSize"/>, <see cref="Exists"/>). Gumps that will be needed soon can be decoded ahead on
    /// worker threads (<see cref="Request"/>, uploaded by <see cref="DrainReady"/>); a <see cref="GetGump"/> that comes
    /// first decodes on the spot and the worker's result is dropped. MUOC_GUMP_SYNC=1 turns requests off.
    /// </summary>
    public sealed class Gump
    {
        private readonly TextureAtlas _atlas;
        private readonly SpriteInfo[] _spriteInfos;
        private readonly PixelPicker _picker;
        private readonly GumpsLoader _gumpsLoader;
        private readonly FirstSightDecoder _decoder;

        public static readonly bool AsyncRequests = Environment.GetEnvironmentVariable("MUOC_GUMP_SYNC") != "1";

        /// <summary>Main-thread first-sight decodes and their time; FrameStats resets them.</summary>
        public static int FrameSyncLoads;
        public static long FrameSyncTicks;
        /// <summary>Worker decodes uploaded by <see cref="DrainReady"/> and the time spent there; FrameStats resets them.</summary>
        public static int FrameAsyncUploads;
        public static long FrameUploadTicks;
        /// <summary>Main-thread decodes and their time since start (never reset; for scripted measurements).</summary>
        public static int TotalSyncLoads;
        public static long TotalSyncTicks;

        /// <param name="decodeBudget">Switch gump_decode_budget (read at startup): worker decodes are counted in
        /// <see cref="DecodeBudget.Gumps"/> (32 MiB in flight) and wait for room there. Off: not counted, as before.</param>
        public Gump(GumpsLoader gumpsLoader, GfxDevice device, bool decodeBudget = false)
            : this(gumpsLoader, device, gumpsLoader.Count, decodeBudget)
        {
        }

        /// <summary>Test seam: room for <paramref name="count"/> gumps whatever the loader holds (see <see cref="SetResidentForTests"/>).</summary>
        internal Gump(GumpsLoader gumpsLoader, GfxDevice device, int count, bool decodeBudget = false)
        {
            _gumpsLoader = gumpsLoader;
            int page = TextureAtlas.PageSize(4096, 2048);
            _atlas = new TextureAtlas(device, page, page, GfxFormat.Rgba8);
            _spriteInfos = new SpriteInfo[count];
            _picker = new PixelPicker(_spriteInfos.Length);
            _decoder = CreateDecoder(_spriteInfos.Length, DecodeOnWorker, UploadDecoded, decodeBudget ? PooledBytesOf : null);
        }

        /// <summary>The gump decoder: counted in <see cref="DecodeBudget.Gumps"/> when <paramref name="bytesOf"/> is given
        /// (switch gump_decode_budget on), else outside any budget. Tests build it without a device.</summary>
        internal static FirstSightDecoder CreateDecoder(int count, Func<FirstSightDecoder.Job, bool> decode, Action<FirstSightDecoder.Job> upload,
            Func<uint, long> bytesOf, DecodeBudget budget = null) =>
            new FirstSightDecoder("gump", count, decode, upload, bytesOf, bytesOf != null ? budget ?? DecodeBudget.Gumps : null);

        private long PooledBytesOf(uint idx) => DecodeBudget.PooledBytes(_gumpsLoader.PixelCount(idx));

        /// <summary>Whether worker decodes are counted in <see cref="DecodeBudget.Gumps"/> (switch gump_decode_budget).</summary>
        public bool DecodeBudgetOn => _decoder.CountedIn != null;

        /// <summary>Worker decodes requested and not uploaded yet.</summary>
        public int PendingDecodes => _decoder.Pending;

        /// <summary>Decodes finished on a worker and not uploaded yet (MUOC_ASSET_WAKE_CHECK).</summary>
        public int ReadyDecodes => _decoder.ReadyCount;

        /// <summary>
        /// Same answer as <c>GetGump(idx).Texture != null</c>, from the pack's size table without decoding.
        /// </summary>
        public bool Exists(uint idx)
        {
            if (idx >= _spriteInfos.Length)
            {
                return false;
            }

            if (_spriteInfos[idx].Texture != null)
            {
                return true;
            }

            return _gumpsLoader.PixelCount(idx) > 0;
        }

        /// <summary>Width and height of gump <paramref name="idx"/> without decoding it. False = no such gump.</summary>
        public bool TryGetSize(uint idx, out int width, out int height)
        {
            if (idx < _spriteInfos.Length && _spriteInfos[idx].Texture != null)
            {
                width = _spriteInfos[idx].UV.Width;
                height = _spriteInfos[idx].UV.Height;

                return true;
            }

            if (idx < _spriteInfos.Length)
            {
                return _gumpsLoader.TryGetSize(idx, out width, out height);
            }

            width = height = 0;

            return false;
        }

        /// <summary>
        /// Queues a worker decode of gump <paramref name="idx"/> if it exists and isn't in the atlas (pack only; main
        /// thread). Returns true when nothing needs to wait for it.
        /// </summary>
        public bool Request(uint idx)
        {
            // lost GPU device: handled (see Art.Request)
            if (idx >= _spriteInfos.Length || _spriteInfos[idx].Texture != null || !AsyncRequests || !_gumpsLoader.CanDecodeOnWorker
                || _decoder.IsFailed(idx) || _gumpsLoader.PixelCount(idx) == 0 || GpuSuspend.Active)
            {
                return true;
            }

            _decoder.Request(idx);

            return false;
        }

        /// <summary>Gumps decoded by <see cref="Prefetch"/> batches, and their wall time (never reset; for scripted measurements).</summary>
        public static int TotalPrefetched;
        public static long TotalPrefetchTicks;

        /// <summary>Most gumps one <see cref="Prefetch"/> batch queues, and most decoded RGBA bytes it puts in flight.</summary>
        public const int PrefetchMaxBatch = 64;
        public const long PrefetchMaxBytes = 64L << 20;

        /// <summary>
        /// A window about to be built from many gumps (a server gump's layout): decodes the ones not in the atlas on
        /// worker threads at once and waits for them, so the controls' synchronous <see cref="GetGump"/> calls find them
        /// uploaded. The main thread then waits for the slowest decode instead of doing every decode in turn. Main thread;
        /// pack only. Fewer than two missing gumps: nothing to gain, nothing is queued.
        /// <list type="bullet">
        /// <item>The batch is bounded: at most <see cref="PrefetchMaxBatch"/> distinct gumps and <see cref="PrefetchMaxBytes"/>
        /// of decoded pixels; the rest decode on the spot when the controls ask, as before.</item>
        /// <item><paramref name="timeoutMs"/> bounds queueing and waiting. The wait uploads finished decodes only before the
        /// deadline; one atlas upload (a GPU copy) can't be interrupted, so the call can overrun by one upload.</item>
        /// <item>After a timeout, decodes still running keep their jobs: a <see cref="GetGump"/> for one of them takes the
        /// worker's result if it has finished by then, else decodes on the spot and the worker's result is dropped (at most
        /// one duplicate decode per gump of the batch).</item>
        /// </list>
        /// </summary>
        public int Prefetch(ReadOnlySpan<uint> ids, int timeoutMs = 20)
        {
            if (!AsyncRequests || !_gumpsLoader.CanDecodeOnWorker)
            {
                return 0;
            }

            long t0 = Stopwatch.GetTimestamp();
            long deadline = t0 + Stopwatch.Frequency * timeoutMs / 1000;
            Span<uint> batch = stackalloc uint[PrefetchMaxBatch];
            int n = 0;
            long bytes = 0;

            foreach (uint id in ids)
            {
                if (n == batch.Length)
                {
                    break;
                }

                if (id >= _spriteInfos.Length || _spriteInfos[id].Texture != null || _decoder.IsRequested(id) || _decoder.IsFailed(id)
                    || batch.Slice(0, n).Contains(id))
                {
                    continue;
                }

                long b = _gumpsLoader.PixelCount(id) * 4L;

                if (b == 0 || bytes + b > PrefetchMaxBytes)
                {
                    continue;
                }

                batch[n++] = id;
                bytes += b;
            }

            if (n < 2)
            {
                return 0;
            }

            int queued = 0;

            for (int i = 0; i < n && Stopwatch.GetTimestamp() < deadline; i++)
            {
                if (!Request(batch[i]))
                {
                    queued++;
                }
            }

            AwaitBatch(_decoder, batch.Slice(0, n), deadline);

            TotalPrefetched += queued;
            TotalPrefetchTicks += Stopwatch.GetTimestamp() - t0;

            return queued;
        }

        /// <summary>
        /// <see cref="Prefetch"/>'s wait: until every gump of <paramref name="batch"/> is uploaded or its decode has finished
        /// without a result, or until <paramref name="deadline"/> (Stopwatch ticks). Takes only the batch's finished decodes
        /// (FirstSightDecoder.TryTakeReady); other finished decodes wait for <see cref="DrainReady"/>'s per-frame budget, and
        /// a failed one stays requested until a drain marks it failed. Main thread.
        /// </summary>
        public static void AwaitBatch(FirstSightDecoder decoder, ReadOnlySpan<uint> batch, long deadline)
        {
            while (true)
            {
                bool waiting = false, took = false;
                // read before the scan: a decode finishing during it ends the wait below at once
                int seen = decoder.PublishedCount;

                for (int i = 0; i < batch.Length; i++)
                {
                    uint id = batch[i];

                    if (!decoder.IsRequested(id))
                    {
                        continue;
                    }

                    if (Stopwatch.GetTimestamp() < deadline && decoder.TryTakeReady(id))
                    {
                        took = true;
                    }
                    else if (!decoder.HasFinished(id))
                    {
                        waiting = true;
                    }
                }

                long now = Stopwatch.GetTimestamp();

                if (!waiting || now >= deadline)
                {
                    break;
                }

                // perf-9: a signaled wait for the next finished decode instead of a Thread.Yield spin, bounded by the
                // deadline as Art's wait (FirstSightDecoder.RequestAndWait)
                if (!took)
                {
                    long leftMs = (deadline - now) / Math.Max(1, Stopwatch.Frequency / 1000);
                    decoder.WaitPublishedSince(seen, (int)Math.Clamp(leftMs, 1, int.MaxValue));
                }
            }
        }

        /// <summary>Uploads finished worker decodes until <paramref name="deadline"/> (Stopwatch ticks), at least one. Main thread.</summary>
        public void DrainReady(long deadline)
        {
#if MUOC_DEVTOOLS
            if (GumpBudgetCheck.Enabled)
            {
                GumpBudgetCheck.Observe(_decoder);
            }
#endif

            if (_decoder.HasReady)
            {
                long t0 = Stopwatch.GetTimestamp();
                _decoder.Drain(deadline);
                FrameUploadTicks += Stopwatch.GetTimestamp() - t0;
            }
        }

        /// <summary>Drops finished worker decodes and returns their buffers (scene teardown).</summary>
        public void CancelPending() => _decoder.Cancel();

        // Worker thread: touches only the loader's pack store and size table (immutable after Load, reads thread-safe),
        // the hue table (immutable) and the buffer pools, plus the job. Internal for the tests.
        internal bool DecodeOnWorker(FirstSightDecoder.Job job)
        {
            int count = _gumpsLoader.PixelCount(job.Index);

            if (count == 0)
            {
                return false;
            }

            job.Pixels = BufferPool.RentShared<uint>(count);
            var info = _gumpsLoader.GetGump(job.Index, job.Pixels);

            if (info.Pixels.IsEmpty)
            {
                return false;
            }

            job.Width = info.Width;
            job.Height = info.Height;

            return true;
        }

        // main thread: what GetGump does after its decode
        private void UploadDecoded(FirstSightDecoder.Job job)
        {
            ref var spriteInfo = ref _spriteInfos[job.Index];

            if (spriteInfo.Texture != null)
            {
                return; // a lookup needed it first and decoded it itself
            }

            Upload(job.Index, ref spriteInfo, job.Pixels.AsSpan(0, job.Width * job.Height), job.Width, job.Height);
            FrameAsyncUploads++;
        }

        private void Upload(uint idx, ref SpriteInfo spriteInfo, ReadOnlySpan<uint> pixels, int width, int height)
        {
            spriteInfo.Texture = _atlas.AddSprite(pixels, width, height, out spriteInfo.UV);
            _lru?.Uploaded(spriteInfo.Texture, idx, width, height);
            // the whole image is the "trim rect": SetTrimmed gives Set's mask with the SIMD run scan
            _picker.SetTrimmed(idx, width, height, 0, 0, width, height, pixels);
        }

        /// <summary>
        /// GetGump's take of gump <paramref name="idx"/>'s finished worker decode (FirstSightDecoder.TryTakeReady): only that
        /// one is uploaded; other finished decodes wait for <see cref="DrainReady"/>'s per-frame budget. Gumps have no frame
        /// allowance; the upload time is charged to <see cref="FrameUploadTicks"/>, as DrainReady does. Main thread.
        /// </summary>
        public static bool TakeReady(FirstSightDecoder decoder, uint idx)
        {
            long drained = decoder.DrainTicks;

            if (!decoder.TryTakeReady(idx))
            {
                return false;
            }

            FrameUploadTicks += decoder.DrainTicks - drained;

            return true;
        }

        public ref readonly SpriteInfo GetGump(uint idx)
        {
            if (idx >= _spriteInfos.Length)
                return ref SpriteInfo.Empty;

            ref var spriteInfo = ref _spriteInfos[idx];

            if (spriteInfo.Texture == null && _decoder.IsRequested(idx))
            {
                // a worker is on it (a prefetch that timed out, a request): take its result if it has finished instead
                // of decoding the same gump again
                TakeReady(_decoder, idx);
            }

            if (spriteInfo.Texture == null)
            {
                long t0 = Stopwatch.GetTimestamp();

                int count = _gumpsLoader.PixelCount(idx);

                if (count > 0)
                {
                    FrameSyncLoads++;
                    // the image only lives until the atlas upload: decode into a pooled buffer
                    var buffer = BufferPool.Rent<uint>(count);

                    try
                    {
                        var gumpInfo = _gumpsLoader.GetGump(idx, buffer);

                        if (!gumpInfo.Pixels.IsEmpty)
                        {
                            Upload(idx, ref spriteInfo, gumpInfo.Pixels, gumpInfo.Width, gumpInfo.Height);
                        }
                    }
                    finally
                    {
                        BufferPool.Return(buffer);
                    }
                }

                if (spriteInfo.Texture != null)
                {
                    long dt = Stopwatch.GetTimestamp() - t0;
                    FrameSyncTicks += dt;
                    TotalSyncTicks += dt;
                    TotalSyncLoads++;
                }
            }

            return ref spriteInfo;
        }

        /// <summary>
        /// Test seam: gump <paramref name="idx"/> as if it were in the atlas already, <paramref name="width"/> x <paramref name="height"/>
        /// on <paramref name="texture"/> (a texture without a device: tests have none). GetGump then returns it without a decode.
        /// </summary>
        internal void SetResidentForTests(uint idx, GfxTexture texture, int width, int height)
        {
            ref var spriteInfo = ref _spriteInfos[idx];
            spriteInfo.Texture = texture;
            spriteInfo.UV = new Microsoft.Xna.Framework.Rectangle(0, 0, width, height);
        }

        public bool PixelCheck(uint idx, int x, int y) => _picker.Get(idx, x, y);

        // ---- atlas_lru: the gump atlas's page LRU ----

        private AtlasPageLru _lru;

        public AtlasPageLru Lru => _lru;

        public long AtlasPageBytes => _atlas.PageBytes;

        /// <summary>atlas_lru on: call before the first sprite loads.</summary>
        public void EnableLru(Animations.AtlasLruPolicy policy)
        {
            _atlas.TrackPages = true;
            _lru = new AtlasPageLru("gump", _atlas, _atlas.PageBytes, policy, DropPage);
        }

        /// <summary>Once per frame before anything is drawn: forgets what a lost device held, and with atlas_lru on frees pages
        /// above the budget.</summary>
        public void TickLru(long nowMs, bool unfocused)
        {
            if (_atlas.ForgetLost())
            {
                Array.Clear(_spriteInfos);
                _lru?.ForgetEvictions();
            }

            _lru?.Tick(nowMs, unfocused);
        }

        // the entries on a page about to be freed load again on their next lookup
        private void DropPage(GfxTexture page, System.Collections.Generic.List<uint> keys)
        {
            if (keys == null)
            {
                return;
            }

            foreach (uint idx in keys)
            {
                ref var spriteInfo = ref _spriteInfos[idx];

                if (ReferenceEquals(spriteInfo.Texture, page))
                {
                    _lru.Forgot(idx, spriteInfo.UV.Width, spriteInfo.UV.Height);
                    spriteInfo = default;
                }
            }
        }
    }
}
