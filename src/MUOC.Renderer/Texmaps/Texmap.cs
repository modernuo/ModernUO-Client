// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;
using System.Buffers;
using System.Diagnostics;
using MUOC.Assets;
using MUOC.Graphics;
using Uo.Buffers;

namespace MUOC.Renderer.Texmaps
{
    public sealed class Texmap
    {
        private readonly TextureAtlas _atlas;
        private readonly SpriteInfo[] _spriteInfos;
        private readonly TexmapsLoader _texmapsLoader;
        private readonly FirstSightDecoder _decoder;

        public Texmap(TexmapsLoader texmapsLoader, GfxDevice device)
        {
            _texmapsLoader = texmapsLoader;
            int page = TextureAtlas.PageSize(2048, 512);
            _atlas = new TextureAtlas(device, page, page, GfxFormat.Rgba8);
            _spriteInfos = new SpriteInfo[texmapsLoader.Count];
            _decoder = new FirstSightDecoder("texmap", _spriteInfos.Length, DecodeOnWorker, UploadDecoded,
                idx => _texmapsLoader.Exists((int)idx) ? DecodeBudget.PooledBytes(_texmapsLoader.PackSpriteEntries[idx].OrigW * _texmapsLoader.PackSpriteEntries[idx].OrigH) : 0L);
        }

        /// <summary>Worker decodes requested and not uploaded yet.</summary>
        public int PendingDecodes => _decoder.Pending;

        /// <summary>Decodes finished on a worker and not uploaded yet (MUOC_ASSET_WAKE_CHECK).</summary>
        public int ReadyDecodes => _decoder.ReadyCount;

        /// <summary>Worker decodes uploaded so far.</summary>
        public int CompletedDecodes => _decoder.Completed;

        public ref readonly SpriteInfo GetTexmap(uint idx)
        {
            if (idx >= _spriteInfos.Length)
                return ref SpriteInfo.Empty;

            ref var spriteInfo = ref _spriteInfos[idx];

            if (spriteInfo.Texture == null)
            {
                long t0 = Stopwatch.GetTimestamp();
                Arts.Art.FrameSyncLoads++;

                var texmapInfo = _texmapsLoader.GetTexmap(idx);
                if (!texmapInfo.Pixels.IsEmpty)
                {
                    spriteInfo.Texture = _atlas.AddSprite(
                        texmapInfo.Pixels,
                        texmapInfo.Width,
                        texmapInfo.Height,
                        out spriteInfo.UV
                    );
                    _lru?.Uploaded(spriteInfo.Texture, idx, texmapInfo.Width, texmapInfo.Height);
                    PackSpriteMap.Register(spriteInfo.Texture, spriteInfo.UV, PackSpriteMap.Texmap | idx);
                }

                Arts.Art.FrameSyncTicks += Stopwatch.GetTimestamp() - t0;
            }

            return ref spriteInfo;
        }

        /// <summary>
        /// True when texmap <paramref name="idx"/> is in the atlas, or has no image; otherwise queues its worker decode,
        /// once, and returns false (see <see cref="Arts.Art.AsyncFirstSight"/>). Main thread.
        /// </summary>
        public bool Request(uint idx)
        {
            // lost GPU device: handled (see Art.Request)
            if (idx >= _spriteInfos.Length || _spriteInfos[idx].Texture != null || !Arts.Art.AsyncFirstSight || !_texmapsLoader.Exists((int)idx)
                || _decoder.IsFailed(idx) || GpuSuspend.Active)
            {
                return true;
            }

            _decoder.Request(idx);

            return false;
        }

        /// <summary>Scene teardown: drops finished worker decodes and returns their buffers (see FirstSightDecoder.Cancel).</summary>
        public void CancelPending() => _decoder.Cancel();

        /// <summary>Uploads finished worker decodes until <paramref name="deadline"/> (Stopwatch ticks), at least one. Main thread.</summary>
        public void DrainReady(long deadline)
        {
            if (_decoder.HasReady)
            {
                long t0 = Stopwatch.GetTimestamp();
                _decoder.Drain(deadline);
                Arts.Art.FrameUploadTicks += Stopwatch.GetTimestamp() - t0;
            }
        }

        // worker thread: the loader's sprite table (immutable after Load), the pack pages (thread-safe), the buffer pools
        private bool DecodeOnWorker(FirstSightDecoder.Job job)
        {
            if (!_texmapsLoader.Exists((int)job.Index))
            {
                return false;
            }

            ref readonly var sprite = ref _texmapsLoader.PackSpriteEntries[job.Index];
            int count = sprite.OrigW * sprite.OrigH;
            job.Pixels = BufferPool.RentShared<uint>(count);
            PackSprites.DecodeColor(_texmapsLoader.FileManager.Pack.Tex, in sprite, job.Pixels);
            job.Width = sprite.OrigW;
            job.Height = sprite.OrigH;

            return true;
        }

        // main thread: what GetTexmap does after its decode
        private void UploadDecoded(FirstSightDecoder.Job job)
        {
            ref var spriteInfo = ref _spriteInfos[job.Index];

            if (spriteInfo.Texture != null)
            {
                return;
            }

            var pixels = job.Pixels.AsSpan(0, job.Width * job.Height);
            spriteInfo.Texture = _atlas.AddSprite(pixels, job.Width, job.Height, out spriteInfo.UV);
            _lru?.Uploaded(spriteInfo.Texture, job.Index, job.Width, job.Height);
            PackSpriteMap.Register(spriteInfo.Texture, spriteInfo.UV, PackSpriteMap.Texmap | job.Index);
            Arts.Art.FrameAsyncUploads++;
        }

        // ---- atlas_lru: the texmap atlas's page LRU ----

        private AtlasPageLru _lru;

        public AtlasPageLru Lru => _lru;

        public long AtlasPageBytes => _atlas.PageBytes;

        /// <summary>atlas_lru on: call before the first sprite loads.</summary>
        public void EnableLru(Animations.AtlasLruPolicy policy)
        {
            _atlas.TrackPages = true;
            _lru = new AtlasPageLru("texmap", _atlas, _atlas.PageBytes, policy, DropPage);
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
