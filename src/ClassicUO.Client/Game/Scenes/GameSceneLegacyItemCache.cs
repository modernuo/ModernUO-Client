// SPDX-License-Identifier: BSD-2-Clause
using System;
using ClassicUO.Configuration;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using ClassicUO.Graphics;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.Scenes
{
    internal partial class GameScene
    {
        private readonly LegacyItemRuns _legacyItemRuns = new LegacyItemRuns();
        private readonly ItemSpriteExtract _legacyItemExtract = new ItemSpriteExtract();
        private LegacyItemAdmission _legacyItemAdmission;
        private bool _legacyItemsOn, _legacyItemsSuspend, _legacyRange;
        private uint _legacyPrepPass;
        private int _legacyGeneration;
        private ulong _legacySceneKey, _legacyRangeKey;
        private object _legacyArts, _legacyMap, _legacyTileData;
        private GraphicsDevice _legacyDevice;
        private GfxDevice _legacyGfx;
        private int _legacyDeviceGeneration;

        private void LegacyDeviceReset(object sender, EventArgs args) => _legacyDeviceGeneration++;

        private void DisposeLegacyItemRuns()
        {
            if (_legacyDevice != null) _legacyDevice.DeviceReset -= LegacyDeviceReset;
            _legacyDevice = null;
            _legacyGfx = null;
            _legacyItemRuns.Dispose();
        }

        private void LegacyItemCacheBegin<TSubmission>(UltimaBatcher2D batcher, bool handles) where TSubmission : struct
        {
            _legacyItemRuns.Clear();
            _legacyPrepPass++;
            var profile = ProfileManager.CurrentProfile;
            _legacyItemsOn = LegacyChunkItems.RequestFor(_gpuWorld == null,
                batcher != null && batcher.CanPrepareResidentInstances && !DepthModel.On && typeof(TSubmission) != typeof(Uo.Render.LandSubmission), profile.UseCircleOfTransparency, handles);
#if CUO_DEVTOOLS
            _legacyItemsOn &= !GoldenCapture.Recording;
#endif
            _legacyItemsOn = _legacyItemAdmission.BeginFrame(_legacyItemsOn);
            if (!_legacyItemsOn) return;
            if (!ReferenceEquals(_legacyDevice, batcher.GraphicsDevice))
            {
                if (_legacyDevice != null) _legacyDevice.DeviceReset -= LegacyDeviceReset;
                _legacyDevice = batcher.GraphicsDevice;
                _legacyGfx = batcher.Gfx;
                _legacyDevice.DeviceReset += LegacyDeviceReset;
                _legacyDeviceGeneration++;
            }
            ItemSpriteInput.BeginFrame();
            _legacyRange = profile.NoColorObjectsOutOfRange;
            _legacyRangeKey = _legacyRange ? GpuItemGen.RangeKey(_world) : 0;
            ulong key = (ushort)_maxZ | (ulong)(ushort)_maxGroundZ << 16 | (ulong)(byte)_world.Season << 32 |
                (_noDrawRoofs ? 1UL << 40 : 0) | (_legacyRange ? 1UL << 41 : 0) |
                (_world.Player.IsDead && profile.EnableBlackWhiteEffect ? 1UL << 42 : 0) |
                (profile.UseObjectsFading ? 1UL << 43 : 0) | (_snapAlphas ? 1UL << 44 : 0) | (Settings.GlobalSettings.RenderMetadata ? 1UL << 45 : 0);
            object arts = Client.Game.UO.Arts, data = Client.Game.UO.FileManager.TileData.StaticData;
            _legacyItemsSuspend = key != _legacySceneKey || !ReferenceEquals(arts, _legacyArts) ||
                !ReferenceEquals(_world.Map, _legacyMap) || !ReferenceEquals(data, _legacyTileData);
            if (_legacyItemsSuspend)
            {
                _legacyGeneration++;
                _legacySceneKey = key; _legacyArts = arts; _legacyMap = _world.Map; _legacyTileData = data;
            }
        }

        private int LegacyItemReason(Item item, Chunk chunk, int maxZ)
        {
            ref var data = ref item.IsMulti ? ref Client.Game.UO.FileManager.TileData.StaticData[item.MultiGraphic] : ref item.ItemData;
            return ChunkItemRules.LegacyReason(item, chunk, ref data, _maxZ, _maxGroundZ, _noDrawRoofs,
                maxZ, SelectedObject.Object as GameObject, SelectedObject.SelectedContainer, ReferenceEquals(item, _multi));
        }

        private void LegacyItemCachePrepare(Chunk chunk)
        {
            if (!_legacyItemsOn) return;
            LegacyItemCache cache = chunk.LegacyItems ??= new LegacyItemCache();
            cache.BeginPrepare(_legacyPrepPass);
            if (!cache.ValidateResources(_legacyArts, _legacyGeneration) ||
                cache.ContentVersion != chunk.ContentVersion || cache.RenderGen != chunk.GpuItemRenderGen ||
                cache.Generation != _legacyGeneration)
            {
                BuildLegacyItemCache(chunk, cache);
            }
        }

        private void BuildLegacyItemCache(Chunk chunk, LegacyItemCache cache)
        {
            cache.BeginBuild();
            ulong merged = TileWalk.MergeCells(chunk);
            for (int x = 0; x < 8; x++)
            for (int y = 0; y < 8; y++)
            {
                int tile = x * 8 + y;
                bool merge = (merged & 1UL << tile) != 0;
                GameObject head = TileWalk.First(chunk, x, y);
                if (head == null) continue;
                GameObject obj = TileWalk.StartTile(head, chunk, merge, false, out TileWalk walk, out TileListObject list);
                for (; obj != null; obj = merge ? walk.Next() : list = list?.TNext)
                {
                    if (obj is not Item item) continue;
                    int reason = LegacyItemReason(item, chunk, GPU_WALK_MAX_Z);
                    if (reason == 0)
                    {
                        RenderEmitterInput.Gather(item, out ItemSpriteInput input);
                        int wx = (item.X - item.Y) * 22 - 22;
                        int wy = (item.X + item.Y) * 22 - (item.Z << 2) - 22;
                        if (cache.TryBuildItem(item, in input, _legacyItemExtract, ClientLegacySpriteSource.Instance,
                            false, wx, wy, item.CalculateDepthZ(), _legacyRange, _world.ClientViewRange)) continue;
                        reason = 3; // unresolved/unrepresentable: retry next time, even without an item writer event
                    }
                    cache.Observe(item, tile, reason, _legacyRange, _world.ClientViewRange);
                }
            }
            cache.SetSource(_legacyArts, _legacyGeneration);
            cache.Commit(chunk, _legacyGeneration, _legacyPrepPass, _legacyRangeKey);
        }

        private bool LegacyItemTileReady(Chunk chunk, int tile)
        {
            if (!_legacyItemsOn || _legacyItemsSuspend) return false;
            LegacyItemCache cache = chunk.LegacyItems;
            if (cache == null || !cache.OffsetIsExact(_offset.X, _offset.Y)) return false;
            switch (cache.Decide(chunk, tile, _legacyGeneration, _legacyRange, _legacyRangeKey))
            {
                case LegacyItemCache.TileCheck.Fallback:
                    cache.Invalidate();
                    return false;
                case LegacyItemCache.TileCheck.Signatures:
                    if (!cache.Poll(tile, _legacyRange, _world.ClientViewRange)) return false;
                    break;
            }
            var mouse = SelectedObject.TranslatedMousePositionByViewport;
            return !cache.TileNeedsPicking(tile, mouse.X + _offset.X, mouse.Y + _offset.Y);
        }

        private bool TryServeLegacyItem(Item item, Chunk chunk, int index, int maxZ, int screenY)
        {
            LegacyItemCache cache = chunk.LegacyItems;
            if (index < 0 || cache.Dirty || cache.Entries[index].Reason != 0 || cache.Entries[index].Count <= 0 ||
                screenY < _minPixel.Y || screenY > _maxPixel.Y || LegacyItemReason(item, chunk, maxZ) != 0) return false;
            // A generation can change after chunk preparation. Never omit a known stale item.
            if (cache.Decide(chunk, cache.Entries[index].Tile, _legacyGeneration, _legacyRange, _legacyRangeKey) == LegacyItemCache.TileCheck.Fallback)
            {
                cache.Invalidate();
                return false;
            }
            if (!cache.EnsureBuffer(_legacyGfx, _legacyDeviceGeneration)) return false;
            item.DrawnFrame = _drawFrame;
            if (_vmCount) CountMarginListed(item);
            _legacyItemRuns.Queue(cache, index, _renderLists.StaticsCount);
            return true;
        }

        // Mutations affecting list classification require preparation again before anything is drawn.
        private bool LegacyItemRunsValid()
        {
            for (int r = 0; r < _legacyItemRuns.Count; r++)
            {
                ref readonly var run = ref _legacyItemRuns[r];
                var cache = run.Cache;
                for (int i = run.EntryStart; i < run.EntryEnd; i++)
                {
                    ref var e = ref cache.Entries[i];
                    if (!cache.SnapshotHolds(e.Item.TileChunk, _legacyGeneration) ||
                        !cache.EntryHolds(i, _legacyRange, _world.ClientViewRange) || e.Item.AlphaSnap)
                    {
                        cache.Invalidate();
                        return false;
                    }
                }
            }
            return true;
        }

        private void DrawLegacyResidentSlice<TSubmission>(UltimaBatcher2D batcher, LegacyItemCache cache, GfxTexture texture,
            int first, int count, int offsetX, int offsetY, int insertAt) where TSubmission : struct
        {
#if CUO_DEVTOOLS
            if (typeof(TSubmission) == typeof(Uo.Render.CheckedSubmission))
                batcher.DrawResidentInstancesChecked(cache.Buffer, texture, first, count, offsetX, offsetY);
            else
#endif
                batcher.DrawResidentInstances(cache.Buffer, texture, first, count, offsetX, offsetY);
            FrameStats.Inc(FrameCounter.LegResidentSlices);
#if CUO_DEVTOOLS
            _legacyItemCheck?.ObserveSlice(cache, texture, first, count, offsetX, offsetY, insertAt);
#endif
        }

        internal bool HasLegacyItemRuns => _legacyItemRuns.Count != 0;

        internal int EmitLegacyItemRuns(UltimaBatcher2D batcher, int insertAt)
            => EmitLegacyItemRuns<Uo.Render.OrdinarySubmission>(batcher, insertAt);

        internal int EmitLegacyItemRuns<TSubmission>(UltimaBatcher2D batcher, int insertAt) where TSubmission : struct
        {
            int done = 0;
            while (_legacyItemRuns.Take(insertAt, out var run))
            {
                FrameStats.Inc(FrameCounter.LegResidentRuns);
                var cache = run.Cache;
                // Split for late selection/atlas fallback at the exact item position, never regroup by texture.
                int first = -1, end = -1;
                GfxTexture texture = null;
                bool resourcesLive = cache.ResourcesLive();
                for (int i = run.EntryStart; i <= run.EntryEnd; i++)
                {
                    bool terminal = i == run.EntryEnd;
                    bool fallback = !terminal && (!batcher.CanDrawResidentInstances ||
                        ReferenceEquals(cache.Entries[i].Item, SelectedObject.Object) ||
                        ReferenceEquals(cache.Entries[i].Item, SelectedObject.SelectedContainer) || !resourcesLive);
                    if (terminal || fallback)
                    {
                        if (first >= 0) DrawLegacyResidentSlice<TSubmission>(batcher, cache, texture, first, end - first, _offset.X, _offset.Y, insertAt);
                        first = -1;
                        if (terminal) break;
                        Item item = cache.Entries[i].Item;
#if CUO_DEVTOOLS
                        LegacyItemCheckSubmit(item, insertAt, false);
#endif
#if CUO_DEVTOOLS
                        if (typeof(TSubmission) != typeof(Uo.Render.OrdinarySubmission)) LandClipCheck.BeginObject(item);
#endif
                        try { LegacySpriteSink.Draw<TSubmission>(batcher, item, item.CalculateDepthZ()); }
                        finally
                        {
#if CUO_DEVTOOLS
                            if (typeof(TSubmission) != typeof(Uo.Render.OrdinarySubmission)) LandClipCheck.EndObject();
#endif
                        }
                        cache.Invalidate();
                        done++;
                        continue;
                    }
                    ref var entry = ref cache.Entries[i];
                    SpritePickTable.RecordItem(entry.Item, false, false, entry.HasArtPick, entry.ArtGraphic,
                        entry.Sx - entry.Left - 5, entry.Sy - entry.Top - 5);
                    bool light = entry.Light;
                    int lightX = entry.LightX - _offset.X, lightY = entry.LightY - _offset.Y;
#if CUO_DEVTOOLS
                    _legacyItemCheck?.BeginLight(entry.Item);
#endif
                    if (light) AddLight(entry.Item, entry.Item, lightX, lightY);
#if CUO_DEVTOOLS
                    LegacyItemCheckResident(cache, i, insertAt);
                    if (ClassicUO.OrderDiagnostics.OrderInvariantCheck.On) ClassicUO.OrderDiagnostics.OrderLogicalFrameCheck.LegacyResident(cache, i, _offset.X, _offset.Y);
#endif
                    for (int s = entry.First; s < entry.First + entry.Count; s++)
                    {
                        GfxTexture next = cache.TextureAt(s);
                        if (first >= 0 && (!ReferenceEquals(next, texture) || s != end))
                        {
                            DrawLegacyResidentSlice<TSubmission>(batcher, cache, texture, first, end - first, _offset.X, _offset.Y, insertAt);
                            first = -1;
                        }
                        if (first < 0) { first = s; texture = next; }
                        end = s + 1;
                    }
                    if (UltimaBatcher2D.CollectFrameStats)
                    {
                        FrameStats.Inc(FrameCounter.LegResidentItems);
                        FrameStats.Add(FrameCounter.LegResidentSprites, entry.Count);
                        UltimaBatcher2D.FrameSpriteSplit[2] += entry.Count;
                        UltimaBatcher2D.FrameObjectSplit[2]++;
                    }
                    done++;
                }
            }
            return done;
        }
    }
}
