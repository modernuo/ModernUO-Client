// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

// The own record store has a namespace of its own, so that it also compiles (and is tested against the library) in the
// friflo build, where the names Record, RecordStore, RecordSet and EcsRow mean the library's types.
namespace ClassicUO.Ecs.Own
{
    /// <summary>
    /// A handle to a record of a <see cref="RecordStore"/>: its slot and the slot's generation at the record's creation. It
    /// reads as null for good once the record is deleted, however often the slot is used again: a slot whose 32-bit
    /// generation is used up is retired. <c>default</c> is the null handle.
    /// </summary>
    public readonly struct Record : IEquatable<Record>
    {
        internal readonly RecordStore Store;
        internal readonly int Slot;
        internal readonly uint Generation;

        internal Record(RecordStore store, int slot, uint generation)
        {
            Store = store;
            Slot = slot;
            Generation = generation;
        }

        public bool Equals(Record other) => Slot == other.Slot && Generation == other.Generation && ReferenceEquals(Store, other.Store);

        public override bool Equals(object obj) => obj is Record other && Equals(other);

        // without the store: the handles in one table are of one store
        public override int GetHashCode() => HashCode.Combine(Slot, Generation);

        public override string ToString() => Slot == 0 ? "null" : $"{Slot}:{Generation}";

        public static bool operator ==(Record a, Record b) => a.Equals(b);

        public static bool operator !=(Record a, Record b) => !a.Equals(b);
    }

    /// <summary>One lookup for several reads of a record. Valid until the next structural change of the store (see
    /// <see cref="RecordStore"/>). The row of a deleted record is null: every read of it throws
    /// <see cref="NullReferenceException"/>.</summary>
    public readonly ref struct EcsRow
    {
        private readonly ref Slot _slot;
        private readonly RecordStore _store;
        private readonly int _id;

        internal EcsRow(RecordStore store, ref Slot slot, int id)
        {
            _store = store;
            _slot = ref slot;
            _id = id;
        }

        public bool IsNull => Unsafe.IsNullRef(ref _slot);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool HasTag<T>() where T : struct, IStoredTag => (_slot.Bits & T.Bit) != 0;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Has<T>() where T : struct, IStoredData => (_slot.Bits & T.Bit) != 0;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ref T Get<T>() where T : struct, IStoredData
        {
            if ((_slot.Bits & T.Bit) == 0)
            {
                RecordStore.ThrowMissing();
            }

            return ref RecordStore.At<T>(_store, ref _slot, _id);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryGet<T>(out T value) where T : struct, IStoredData
        {
            if ((_slot.Bits & T.Bit) == 0)
            {
                value = default;

                return false;
            }

            value = RecordStore.At<T>(_store, ref _slot, _id);

            return true;
        }
    }

    /// <summary>The children of one parent (<see cref="RecordStore.WornBy"/>, <see cref="RecordStore.ContainedBy"/>).
    /// <see cref="Count"/> is fixed at the call; the set is stale once a child is added, moved, removed or deleted.</summary>
    public readonly struct RecordSet : IEnumerable<Record>
    {
        private readonly RecordStore _store;
        private readonly int[] _slots;
        private readonly int _start;

        internal RecordSet(RecordStore store, int[] slots, int start, int count)
        {
            _store = store;
            _slots = slots;
            _start = start;
            Count = count;
        }

        public int Count { get; }

#if CUO_RECORD_STRESS
        internal ChildChanges Changes { get; init; }

        internal int ChangesAtCall { get; init; }

        public Enumerator GetEnumerator() => new Enumerator(_store, _slots, _start, Count) { Set = this };
#else
        public Enumerator GetEnumerator() => new Enumerator(_store, _slots, _start, Count);
#endif

        IEnumerator<Record> IEnumerable<Record>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public struct Enumerator : IEnumerator<Record>
        {
            private readonly RecordStore _store;
            private readonly int[] _slots;
            private readonly int _start, _end;
            private int _at;

            internal Enumerator(RecordStore store, int[] slots, int start, int count)
            {
                _store = store;
                _slots = slots;
                _start = start;
                _end = start + count;
                _at = start - 1;
            }

            public readonly Record Current => _store.ById(_slots[_at]);

            readonly object IEnumerator.Current => Current;

#if CUO_RECORD_STRESS
            internal RecordSet Set { get; init; }

            public bool MoveNext()
            {
                if (Set.Changes != null && Set.Changes.Count != Set.ChangesAtCall)
                {
                    throw new InvalidOperationException("The parent's children changed after the RecordSet was taken.");
                }

                return ++_at < _end;
            }
#else
            public bool MoveNext() => ++_at < _end;
#endif

            public void Reset() => _at = _start - 1;

            public readonly void Dispose() { }
        }
    }

    /// <summary>The records of a query, for a foreach. The store must not change during it: a create, a delete, or a
    /// component or tag added or removed throws <see cref="InvalidOperationException"/>.</summary>
    public readonly ref struct RecordList
    {
        private readonly RecordStore _store;
        private readonly int[] _slots;
        private readonly int _count;

        internal RecordList(RecordStore store, int[] slots, int count)
        {
            _store = store;
            _slots = slots;
            _count = count;
        }

        public Enumerator GetEnumerator() => new Enumerator(_store, _slots, _count);

        public ref struct Enumerator
        {
            private readonly RecordStore _store;
            private readonly int[] _slots;
            private readonly int _count;
            private int _at;

            internal Enumerator(RecordStore store, int[] slots, int count)
            {
                _store = store;
                _slots = slots;
                _count = count;
                _at = -1;
                store.EnterLoop();
            }

            public readonly Record Current => _store.ById(_slots[_at]);

            public bool MoveNext() => ++_at < _count;

            public readonly void Dispose() => _store.LeaveLoop();
        }
    }

    /// <summary>The active item entries by ref, for a foreach. The rule of <see cref="RecordList"/>; the entries may be
    /// written.</summary>
    public readonly ref struct ActiveEntryRefs
    {
        private readonly RecordStore _store;
        private readonly Span<ActiveItemEntry> _entries;

        internal ActiveEntryRefs(RecordStore store, Span<ActiveItemEntry> entries)
        {
            _store = store;
            _entries = entries;
        }

        public Enumerator GetEnumerator() => new Enumerator(_store, _entries);

        public ref struct Enumerator
        {
            private readonly RecordStore _store;
            private readonly Span<ActiveItemEntry> _entries;
            private int _at;

            internal Enumerator(RecordStore store, Span<ActiveItemEntry> entries)
            {
                _store = store;
                _entries = entries;
                _at = -1;
                store.EnterLoop();
            }

            public readonly ref ActiveItemEntry Current => ref _entries[_at];

            public bool MoveNext() => ++_at < _entries.Length;

            public readonly void Dispose() => _store.LeaveLoop();
        }
    }
}
