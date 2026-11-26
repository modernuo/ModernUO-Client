// SPDX-License-Identifier: BSD-2-Clause
using System;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Map;
using Uo.Buffers;

namespace ClassicUO.Game.Scenes
{
    /// <summary>Legacy owns these observations; GPU rebuilds and dirty-flag clears cannot validate them.</summary>
    internal sealed partial class LegacyItemCache : IDisposable
    {
        internal enum TileCheck : byte { Trust, Signatures, Fallback }

        // 80-byte entries at power-of-two capacities fill the pool's 1.25x byte classes exactly.
        internal struct Entry
        {
            public Item Item;
            public ulong Sig0, Sig1;
            public int First, Count;
            public int Sx, Sy, Left, Top, Right, Bottom, LightX, LightY;
            public byte Tile, Reason;
            public bool Light;
            public ushort ArtGraphic;
            public bool HasArtPick;
            public int PoolPadding;
        }

        public Entry[] Entries = BufferPool.Rent<Entry>(16);
        public int Count { get; private set; }
        public int[] TileStart = BufferPool.Rent<int>(65);
        public bool Valid { get; private set; }
        public bool Dirty { get; private set; } = true;
        public uint ContentVersion { get; private set; }
        public uint RenderGen { get; private set; }
        public int Generation { get; private set; }
        public uint PrepPass { get; private set; }
        public ulong RangeKey { get; private set; }
        public ulong PollTiles { get; private set; }
        private Chunk _chunk;

        public ref Entry Observe(Item item, int tile, int reason, bool rangeOn, int viewRange)
        {
            if (Count == Entries.Length)
            {
                Entry[] next = BufferPool.Rent<Entry>(Count * 2);
                Array.Copy(Entries, next, Count);
                BufferPool.Return(Entries, clearArray: true);
                Entries = next;
            }

            ref Entry entry = ref Entries[Count++];
            entry = default;
            entry.Item = item;
            entry.Tile = (byte)tile;
            entry.Reason = (byte)reason;
            ChunkItemRules.Signature(item, rangeOn, viewRange, out entry.Sig0, out entry.Sig1);
            return ref entry;
        }

        // Observe is called in merged tile-walk order, including exclusions (zero sprites), so recovery is observable.
        public void Commit(Chunk chunk, int generation, uint prepPass, ulong rangeKey)
        {
            int cursor = 0;
            for (int tile = 0; tile <= 64; tile++)
            {
                while (cursor < Count && Entries[cursor].Tile < tile) cursor++;
                TileStart[tile] = cursor;
            }
            _chunk = chunk;
            ContentVersion = chunk.ContentVersion;
            RenderGen = chunk.GpuItemRenderGen;
            Generation = generation;
            PrepPass = prepPass;
            RangeKey = rangeKey;
            PollTiles = 0;
            Dirty = false;
            Valid = true;
        }

        public void BeginPrepare(uint pass)
        {
            if (PrepPass + 1 != pass) PollTiles = ulong.MaxValue;
            PrepPass = pass;
        }

        public void NoteWalked(int tile) => PollTiles |= 1UL << tile;
        public void Invalidate() => Dirty = true;

        public bool SnapshotHolds(Chunk chunk, int generation) => Valid && ReferenceEquals(chunk, _chunk) &&
            chunk.ContentVersion == ContentVersion && chunk.GpuItemRenderGen == RenderGen && generation == Generation;

        public TileCheck Decide(Chunk chunk, int tile, int generation, bool rangeOn, ulong rangeKey)
        {
            if (!Valid || Dirty || !ReferenceEquals(chunk, _chunk) || chunk.ContentVersion != ContentVersion ||
                chunk.GpuItemRenderGen != RenderGen || generation != Generation)
            {
                return TileCheck.Fallback;
            }

            if ((PollTiles & 1UL << tile) != 0) return TileCheck.Signatures;
            if (rangeOn && rangeKey != RangeKey)
            {
                for (int i = TileStart[tile]; i < TileStart[tile + 1]; i++)
                {
                    if (Entries[i].Reason != 0) continue;
                    ulong signature = Entries[i].Sig1;
                    if (GpuItemGen.OutOfRange(signature, rangeKey) != ((signature & GpuItemGen.RANGE_BIT) != 0))
                        return TileCheck.Fallback;
                }
            }
            return TileCheck.Trust;
        }

        public bool Poll(int tile, bool rangeOn, int viewRange)
        {
            for (int i = TileStart[tile]; i < TileStart[tile + 1]; i++)
            {
                ref Entry entry = ref Entries[i];
                if (entry.Reason == 1) continue;
                if (entry.Reason == 3 || !SignatureHolds(in entry, rangeOn, viewRange) || entry.Reason == 0 && entry.Item.AlphaSnap)
                {
                    Dirty = true;
                    return false;
                }
            }
            PollTiles &= ~(1UL << tile);
            return true;
        }

        // Called after the ordinary path prepares an exclusion; an unchanged permanent exclusion never causes churn.
        public void NotePrepared(int index, int reason, bool rangeOn, int viewRange)
        {
            if ((uint)index >= (uint)Count) { Dirty = true; return; }
            ref Entry entry = ref Entries[index];
            if (entry.Reason != reason || reason == 0 && !SignatureHolds(in entry, rangeOn, viewRange)) Dirty = true;
            NoteWalked(entry.Tile);
        }

        // A cursor into one tile, advanced once per encountered item: no scan from the start of the chunk.
        public int FindEntry(Item item, ref int cursor, int end)
        {
            while (cursor < end)
            {
                int index = cursor++;
                if (ReferenceEquals(Entries[index].Item, item)) return index;
            }
            return -1;
        }

        public bool TileNeedsPicking(int tile, int worldX, int worldY)
        {
            for (int i = TileStart[tile]; i < TileStart[tile + 1]; i++)
            {
                ref Entry e = ref Entries[i];
                if (e.Reason == 0 && worldX >= e.Left && worldX <= e.Right && worldY >= e.Top && worldY <= e.Bottom)
                    return true;
            }
            return false;
        }

        public bool EntryHolds(int index, bool rangeOn, int viewRange) =>
            (uint)index < (uint)Count && SignatureHolds(in Entries[index], rangeOn, viewRange);

        private static bool SignatureHolds(in Entry entry, bool rangeOn, int viewRange)
        {
            ChunkItemRules.Signature(entry.Item, rangeOn, viewRange, out ulong a, out ulong b);
            return a == entry.Sig0 && b == entry.Sig1;
        }

        /// <summary>Start a whole-chunk rebuild, retaining the GPU allocation for the next Discard upload.</summary>
        public void BeginBuild()
        {
            BeginBuildStorage();
            Array.Clear(Entries, 0, Count);
            Count = 0;
            Array.Clear(TileStart);
            Valid = false;
            Dirty = true;
            PollTiles = 0;
            _chunk = null;
        }

        /// <summary>Unload/recycle: release the GPU resource and bound retained CPU capacity.</summary>
        public void Reset()
        {
            BeginBuild();
            ResetStorage();
            if (Entries.Length > RetainedEntryCapacity)
            {
                BufferPool.Return(Entries, clearArray: true);
                Entries = BufferPool.Rent<Entry>(16);
            }
        }

        public void Dispose()
        {
            Reset();
            ReleaseStorage();
            if (Entries.Length != 0) BufferPool.Return(Entries, clearArray: true);
            if (TileStart.Length != 0) BufferPool.Return(TileStart);
            Entries = Array.Empty<Entry>();
            TileStart = Array.Empty<int>();
        }
    }
}
