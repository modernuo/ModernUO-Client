// SPDX-License-Identifier: BSD-2-Clause
using System;
using Uo.Buffers;

namespace ClassicUO.Game.Scenes
{
    internal sealed class LegacyItemRuns : IDisposable
    {
        // 32 bytes: exact pool byte classes, including when a dense frame grows beyond the small pool.
        internal struct Run
        {
            public LegacyItemCache Cache;
            public int EntryStart, EntryEnd, InsertAt;
            public long PoolPadding;
        }

        private Run[] _runs = BufferPool.Rent<Run>(64);
        public int Count { get; private set; }
        private int _next;
        public int NextInsert => _next < Count ? _runs[_next].InsertAt : int.MaxValue;
        public ref readonly Run this[int index] => ref _runs[index];

        public void Queue(LegacyItemCache cache, int entry, int insertAt)
        {
            if (Count > 0)
            {
                ref Run last = ref _runs[Count - 1];
                if (ReferenceEquals(last.Cache, cache) && last.EntryEnd == entry && last.InsertAt == insertAt &&
                    cache.Entries[entry - 1].First + cache.Entries[entry - 1].Count == cache.Entries[entry].First)
                {
                    last.EntryEnd++;
                    return;
                }
            }
            if (Count == _runs.Length)
            {
                Run[] next = BufferPool.Rent<Run>(Count * 2);
                Array.Copy(_runs, next, Count);
                BufferPool.Return(_runs, clearArray: true);
                _runs = next;
            }
            _runs[Count++] = new Run { Cache = cache, EntryStart = entry, EntryEnd = entry + 1, InsertAt = insertAt };
        }

        public bool Take(int insertAt, out Run run)
        {
            if (NextInsert != insertAt) { run = default; return false; }
            run = _runs[_next++];
            return true;
        }

        public void Clear()
        {
            Array.Clear(_runs, 0, Count);
            Count = _next = 0;
        }

        public void Dispose()
        {
            Clear();
            BufferPool.Return(_runs, clearArray: true);
            _runs = Array.Empty<Run>();
        }
    }
}
