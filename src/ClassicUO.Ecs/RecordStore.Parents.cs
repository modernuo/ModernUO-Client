// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace ClassicUO.Ecs.Own
{
    /// <summary>
    /// The records with a parent link of one kind: each one's link, by record id, and each parent serial's children. The
    /// parent need not exist. A parent's children are one piece of a shared array, which moves to a piece of twice the size
    /// when it is full; freed pieces are used again, so a steady world allocates nothing.
    /// </summary>
    internal sealed partial class ParentIndex<T> where T : struct
    {
        private const int FIRST_PIECE = 4, NONE = -1;

        private struct Entry
        {
            public T Link;

            /// <summary>The record's place among its parent's children.</summary>
            public int At;
        }

        private struct Group
        {
            /// <summary>The piece: its first index in <see cref="_children"/>. In a free group: the next free one.</summary>
            public int Start;

            public int Count;

            /// <summary>The piece holds FIRST_PIECE &lt;&lt; Size children.</summary>
            public int Size;
        }

        private Entry[] _entries;
        private readonly Dictionary<uint, int> _groupOf = new Dictionary<uint, int>();
        private Group[] _groups = new Group[16];
        private int _groupCount, _freeGroup = NONE;
        private int[] _children = new int[64];
        private int _childrenUsed;

        // per size, the first free piece; its first element has the next one
        private readonly int[] _freePieces = new int[30];

        public ParentIndex(int slotCapacity)
        {
            _entries = new Entry[slotCapacity];
            Array.Fill(_freePieces, NONE);
        }

        /// <summary>The link of a record that has one.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ref T At(int id) => ref _entries[id].Link;

        public void GrowSlots(int capacity) => Array.Resize(ref _entries, capacity);

        /// <summary>Writes the link; <paramref name="oldParent"/> is null for a record that had none.</summary>
        public void Set(int id, in T link, uint parent, uint? oldParent)
        {
            // a copy: the value may be a ref to this entry
            T value = link;

            if (oldParent != parent)
            {
                if (oldParent.HasValue)
                {
                    Remove(id, oldParent.Value);
                }

                Add(id, parent);
            }

            _entries[id].Link = value;
        }

        // RecordStore.Stress.cs; nothing in a normal build
        partial void StressChildrenChanged(int group);

        partial void StressAllChildrenChanged();

        private void Add(int id, uint parent)
        {
            if (!_groupOf.TryGetValue(parent, out int index))
            {
                index = _freeGroup;

                if (index != NONE)
                {
                    _freeGroup = _groups[index].Start;
                }
                else
                {
                    index = _groupCount++;

                    if (index == _groups.Length)
                    {
                        Array.Resize(ref _groups, index * 2);
                    }
                }

                _groups[index] = new Group { Start = TakePiece(0) };
                _groupOf.Add(parent, index);
            }

            ref Group group = ref _groups[index];

            if (group.Count == FIRST_PIECE << group.Size)
            {
                int bigger = TakePiece(group.Size + 1);
                Array.Copy(_children, group.Start, _children, bigger, group.Count);
                FreePiece(group.Start, group.Size);
                group.Start = bigger;
                group.Size++;
            }

            _entries[id].At = group.Count;
            _children[group.Start + group.Count++] = id;
            StressChildrenChanged(index);
        }

        /// <summary>Takes the record out of its parent's children, in the library's way, so that both stores list the children
        /// in the same order: the last child moves into the hole, but where the library goes to an array of half the size (a
        /// power of two children is left) the later ones move up by one.</summary>
        public void Remove(int id, uint parent)
        {
            int index = _groupOf[parent];
            ref Group group = ref _groups[index];
            StressChildrenChanged(index);
            int at = _entries[id].At;
            int count = --group.Count;
            Span<int> children = new Span<int>(_children, group.Start, count + 1);

            if (BitOperations.IsPow2(count))
            {
                for (; at < count; at++)
                {
                    children[at] = children[at + 1];
                    _entries[children[at]].At = at;
                }
            }
            else
            {
                children[at] = children[count];
                _entries[children[at]].At = at;
            }

            if (group.Count == 0)
            {
                _groupOf.Remove(parent);
                FreePiece(group.Start, group.Size);
                group.Start = _freeGroup;
                _freeGroup = index;
            }
        }

        public RecordSet Children(RecordStore store, uint parent) =>
            _groupOf.TryGetValue(parent, out int index)
                ? new RecordSet(store, _children, _groups[index].Start, _groups[index].Count)
#if CUO_RECORD_STRESS
                    { Changes = ChangesOf(index), ChangesAtCall = ChangesOf(index).Count }
#endif
                : default;

        /// <summary>The groups to walk for all linked records; a free group is empty.</summary>
        public int GroupCount => _groupCount;

        /// <summary>One group's records.</summary>
        public ReadOnlySpan<int> ChildrenOf(int group) => new ReadOnlySpan<int>(_children, _groups[group].Count == 0 ? 0 : _groups[group].Start, _groups[group].Count);

        internal int ChildCapacityForTests => _children.Length;

        public void Clear()
        {
            StressAllChildrenChanged();
            _groupOf.Clear();
            _groupCount = _childrenUsed = 0;
            _freeGroup = NONE;
            Array.Fill(_freePieces, NONE);
        }

        private int TakePiece(int size)
        {
            int start = _freePieces[size];

            if (start != NONE)
            {
                _freePieces[size] = _children[start];

                return start;
            }

            start = _childrenUsed;
            _childrenUsed += FIRST_PIECE << size;

            if (_childrenUsed > _children.Length)
            {
                Array.Resize(ref _children, Math.Max(_children.Length * 2, _childrenUsed));
            }

            return start;
        }

        private void FreePiece(int start, int size)
        {
            _children[start] = _freePieces[size];
            _freePieces[size] = start;
        }
    }
}
