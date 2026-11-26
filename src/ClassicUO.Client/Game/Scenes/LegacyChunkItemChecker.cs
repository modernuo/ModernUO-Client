// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using Microsoft.Xna.Framework.Graphics;
using ClassicUO.Renderer;
using ClassicUO.Utility.Logging;
using Uo.Buffers;

namespace ClassicUO.Game.Scenes
{
    /// <summary>Pure old extraction beside resident submission; no preparation or restoration.</summary>
    internal sealed class LegacyChunkItemChecker : IDisposable
    {
        public static readonly bool Enabled = Environment.GetEnvironmentVariable("CUO_LEGACY_CHUNK_ITEM_CHECK") == "1";
        private struct Expected
        {
            public Item Item;
            public LegacyItemCache Cache;
            public Chunk Chunk;
            public int InsertAt, Seen, EntryIndex, Tile, OffsetX, OffsetY, First, Count, Resident;
            public uint Incarnation;
        }
        private Expected[] _expected = BufferPool.Rent<Expected>(64);
        private uint[] _slots = BufferPool.Rent<uint>(128);
        private uint[] _plans = BufferPool.Rent<uint>(64);
        private int _count, _lastStatic, _detail, _planCount, _planNext, _planSprite;
        private bool _switch;
        private Item _lightOwner;
        private int _lightCount, _lightX, _lightY;
        private bool _lightIdentity;
        private long _summaryAt;
        public bool Active { get; private set; }
        public long Generation { get; private set; }
        public long Frames, ServedItems, ResidentSprites, FallbackTiles, Compared;
        public long StreamBad, OrderBad, StateBad, LightBad, MembershipBad;
        public long Mismatches => StreamBad + OrderBad + StateBad + LightBad + MembershipBad;

        public void BeginFrame(bool enabled, bool repeat = false)
        {
            Deactivate();
            Array.Clear(_slots);
            Active = true;
            Generation++;
            _switch = enabled;
            if (!repeat) Frames++;
        }

        public void Deactivate()
        {
            Active = false;
            Array.Clear(_expected, 0, _count);
            _count = _planCount = _planNext = _planSprite = 0;
            _lastStatic = -1;
            _lightOwner = null;
            _lightCount = _lightX = _lightY = 0;
            _lightIdentity = true;
        }

        private int Slot(Item item)
        {
            int slot = RuntimeHelpers.GetHashCode(item) & (_slots.Length - 1);
            while (_slots[slot] != 0 && !ReferenceEquals(_expected[(int)_slots[slot] - 1].Item, item))
                slot = (slot + 1) & (_slots.Length - 1);
            return slot;
        }

        public void Expect(Item item, int insertAt)
        {
            if (!Active) return;
            if ((_count + 1) * 2 >= _slots.Length)
            {
                BufferPool.Return(_slots);
                _slots = BufferPool.Rent<uint>(_slots.Length * 2);
                Array.Clear(_slots);
                for (int i = 0; i < _count; i++) _slots[Slot(_expected[i].Item)] = (uint)i + 1;
            }
            int slot = Slot(item);
            if (_slots[slot] != 0) { Bad(ref MembershipBad, item, "duplicate in old walk"); return; }
            if (_count == _expected.Length)
            {
                Expected[] next = BufferPool.Rent<Expected>(_count * 2);
                Array.Copy(_expected, next, _count);
                BufferPool.Return(_expected, clearArray: true);
                _expected = next;
            }
            _expected[_count] = new Expected { Item = item, InsertAt = insertAt, Chunk = item.TileChunk, Tile = item.X << 16 | item.Y, Incarnation = item.Incarnation };
            _slots[slot] = (uint)++_count;
        }

        public void Submit(Item item, int insertAt, bool resident)
        {
            if (!Active) return;
            uint found = _slots[Slot(item)];
            if (found == 0) { Bad(ref MembershipBad, item, "extra submission"); return; }
            int index = (int)found - 1;
            ref Expected expected = ref _expected[index];
            if (!ReferenceEquals(expected.Chunk, item.TileChunk) || expected.Tile != (item.X << 16 | item.Y) || expected.Incarnation != item.Incarnation)
                Bad(ref MembershipBad, item, "submission moved chunk/tile or incarnation");
            expected.Resident = resident ? 1 : 0;
            if (expected.Seen++ != 0) Bad(ref MembershipBad, item, "duplicate submission");
            if (expected.InsertAt >= 0)
            {
                if (expected.InsertAt != insertAt || index <= _lastStatic)
                    Bad(ref OrderBad, item, $"insertion/order expected={expected.InsertAt}/{index} actual={insertAt}/{_lastStatic}");
                _lastStatic = index;
            }
            if (resident) ServedItems++;
        }

        public void EndFrame()
        {
            if (!Active) return;
            Chunk previousChunk = null;
            int previousTile = -1;
            bool fallbackCounted = false;
            for (int i = 0; i < _count; i++)
            {
                ref Expected e = ref _expected[i];
                if (!ReferenceEquals(previousChunk, e.Chunk) || previousTile != e.Tile) fallbackCounted = false;
                previousChunk = e.Chunk; previousTile = e.Tile;
                if (e.Seen == 0) Bad(ref MembershipBad, e.Item, "missing submission");
                else if (e.Resident == 0 && !fallbackCounted) { FallbackTiles++; fallbackCounted = true; }
            }
            if (_planNext != _planCount || _planSprite != 0)
                Bad(ref StreamBad, null, "resident sprites planned but never submitted");
            Deactivate();
        }

        public void PlanResident(LegacyItemCache cache, int entryIndex, int offsetX, int offsetY)
        {
            if (!Active) return;
            ref var entry = ref cache.Entries[entryIndex];
            uint found = _slots[Slot(entry.Item)];
            if (found == 0) { Bad(ref MembershipBad, entry.Item, "extra resident plan"); return; }
            if (_planCount == _plans.Length)
            {
                uint[] next = BufferPool.Rent<uint>(_planCount * 2);
                Array.Copy(_plans, next, _planCount);
                BufferPool.Return(_plans);
                _plans = next;
            }
            ref Expected e = ref _expected[(int)found - 1];
            e.Cache = cache; e.EntryIndex = entryIndex; e.First = entry.First; e.Count = entry.Count;
            e.OffsetX = offsetX; e.OffsetY = offsetY;
            _plans[_planCount++] = found;
        }

        // Called with the exact arguments used by the successful native draw, including slices spanning items.
        public void ObserveSlice(LegacyItemCache cache, Texture2D texture, int first, int count, int offsetX, int offsetY, int insertAt)
        {
            if (!Active) return;
            ResidentSprites += count;
            for (int sprite = 0; sprite < count; sprite++)
            {
                if (_planNext >= _planCount) { Bad(ref StreamBad, null, "extra resident sprite"); continue; }
                ref Expected e = ref _expected[(int)_plans[_planNext] - 1];
                int expectedSprite = e.First + _planSprite;
                if (!ReferenceEquals(e.Cache, cache) || expectedSprite != first + sprite ||
                    !ReferenceEquals(e.Cache.TextureAt(expectedSprite), texture))
                    Bad(ref StreamBad, e.Item, $"slice expected_first={expectedSprite} actual_first={first + sprite} entry={e.EntryIndex}");
                if (e.OffsetX != offsetX || e.OffsetY != offsetY)
                    Bad(ref StateBad, e.Item, $"slice offset expected={e.OffsetX},{e.OffsetY} actual={offsetX},{offsetY}");
                if (e.InsertAt != insertAt) Bad(ref OrderBad, e.Item, $"slice insertion expected={e.InsertAt} actual={insertAt}");
                if (++_planSprite == e.Count)
                {
                    Submit(e.Item, insertAt, true);
                    _planSprite = 0; _planNext++;
                }
            }
        }

        public void Summary()
        {
            if (Time.Ticks < _summaryAt) return;
            _summaryAt = Time.Ticks + 5000;
            Log.Info($"[legacy-chunk-item-check] switch={(_switch ? "on" : "off")} frames={Frames} served_items={ServedItems} " +
                $"resident_sprites={ResidentSprites} fallback_tiles={FallbackTiles} compared={Compared} " +
                $"stream_bad={StreamBad} order_bad={OrderBad} state_bad={StateBad} light_bad={LightBad} membership_bad={MembershipBad}");
        }

        private void Bad(ref long counter, Item item, string detail)
        {
            counter++;
            if (_detail++ >= 20) return;
            Log.Warn($"[legacy-chunk-item-check] frame={Frames} generation={Generation} item=0x{item?.Serial:X8} tile={item?.X},{item?.Y} " +
                $"content={item?.TileChunk?.ContentVersion} render={item?.TileChunk?.GpuItemRenderGen}: {detail}");
        }

        public void Dispose()
        {
            Deactivate();
            BufferPool.Return(_expected, clearArray: true);
            BufferPool.Return(_slots);
            BufferPool.Return(_plans);
            _plans = Array.Empty<uint>();
            _expected = Array.Empty<Expected>(); _slots = Array.Empty<uint>(); _count = 0;
        }
        public void BeginLight(Item item)
        {
            if (!Active) return;
            _lightOwner = item; _lightCount = _lightX = _lightY = 0; _lightIdentity = true;
        }

        public void NoteLightRequest(GameObject obj, GameObject lightObject, int x, int y)
        {
            if (!Active) return;
            if (_lightOwner == null) return;
            _lightCount++; _lightX = x; _lightY = y;
            _lightIdentity &= ReferenceEquals(obj, _lightOwner) && ReferenceEquals(lightObject, _lightOwner);
        }

        public (int Count, int X, int Y, bool Identity) EndLight()
        {
            if (!Active) return (0, 0, 0, true);
            _lightOwner = null;
            return (_lightCount, _lightX, _lightY, _lightIdentity);
        }

        public void Compare(LegacyItemCache cache, int index, in ItemSpriteInput input, ItemSpriteExtract extract,
            ILegacySpriteSource source, bool hasAnims, int screenX, int screenY, float depth, int offsetX, int offsetY,
            bool light, int lightX, int lightY, int lightCount = -1, bool lightIdentity = true)
        {
            if (!Active) return;
            ref var entry = ref cache.Entries[index];
            extract.Select(in input, hasAnims, screenX, screenY, depth);
            ReadOnlySpan<DynamicSprite> selected = extract.Selected;
            int count = 0;
            for (int i = 0; i < selected.Length; i++)
            {
                if (!LegacySpriteResolve.Resolve(source, in selected[i], out LegacyDraw draw)) continue;
                int ordinal = count++;
                Compared++;
                if (ordinal >= entry.Count || entry.First < 0 || entry.First + ordinal >= cache.InstanceCount)
                {
                    Bad(ref StreamBad, entry.Item, $"missing resident sprite ordinal={ordinal} cache_generation={cache.Generation}");
                    continue;
                }
                int sprite = entry.First + ordinal;
                if (!ReferenceEquals(draw.Texture, cache.TextureAt(sprite)))
                    Bad(ref StreamBad, entry.Item, $"texture ordinal={ordinal} cache_generation={cache.Generation}");
                float iw = 1f / draw.Texture.Width, ih = 1f / draw.Texture.Height;
                float sourceX = draw.Source.X * iw, sourceY = draw.Source.Y * ih;
                float destinationX = draw.Position.X, destinationY = draw.Position.Y;
                var expected = default(UltimaBatcher2D.PositionNormalTextureColor4);
                UltimaBatcher2D.BuildQuad(
                    ref expected,
                    sourceX, sourceY,
                    draw.Source.Width * iw, draw.Source.Height * ih, destinationX, destinationY,
                    draw.Source.Width, draw.Source.Height, draw.Hue, 0, 0, 0, 1, draw.Depth, 0);
                var actual = default(UltimaBatcher2D.PositionNormalTextureColor4);
                LegacySpriteInstance.Expand(in cache.Instances[sprite], ref actual);
                actual.Position0.X -= offsetX; actual.Position0.Y -= offsetY;
                actual.Position1.X -= offsetX; actual.Position1.Y -= offsetY;
                actual.Position2.X -= offsetX; actual.Position2.Y -= offsetY;
                actual.Position3.X -= offsetX; actual.Position3.Y -= offsetY;
                if (!MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in expected, 1)).SequenceEqual(
                    MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(in actual, 1))))
                    Bad(ref StateBad, entry.Item, $"quad ordinal={ordinal} cache_generation={cache.Generation} " +
                        $"expected_p={expected.Position0}/{expected.Position1}/{expected.Position2}/{expected.Position3} " +
                        $"actual_p={actual.Position0}/{actual.Position1}/{actual.Position2}/{actual.Position3} " +
                        $"expected_uv={expected.TextureCoordinate0}/{expected.TextureCoordinate3} actual_uv={actual.TextureCoordinate0}/{actual.TextureCoordinate3} " +
                        $"expected_hue={expected.Hue0} actual_hue={actual.Hue0}");
            }
            if (count != entry.Count)
                Bad(ref StreamBad, entry.Item, $"count expected={count} resident={entry.Count} cache_generation={cache.Generation}");
            if (!lightIdentity || lightCount >= 0 && lightCount != (extract.Light ? 1 : 0) ||
                light != extract.Light || light && (lightX != extract.LightX || lightY != extract.LightY))
                Bad(ref LightBad, entry.Item, $"light expected={extract.Light}/{extract.LightX},{extract.LightY} actual={light}/{lightX},{lightY}");
        }
    }
}
#endif
