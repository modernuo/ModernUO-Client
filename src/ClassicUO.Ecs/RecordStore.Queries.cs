// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace ClassicUO.Ecs.Own
{
    public sealed partial class RecordStore
    {
        // ---- queries. The order: ground items by id; the others as their lists are, by arrival, but a removal moves the last
        // into the hole.

        // running foreach loops and visitor scans
        private int _loops;

        internal void EnterLoop() => _loops++;

        internal void LeaveLoop() => _loops--;

        private void CheckNoLoop()
        {
            if (_loops != 0)
            {
                ThrowInLoop();
            }
        }

        [DoesNotReturn]
        private static void ThrowInLoop() => throw new InvalidOperationException("The record store must not change while a query is enumerated.");

        /// <summary>The -ecscheck extract: items on the ground.</summary>
        internal void GroundItemSprites<TVisitor>(ref TVisitor visitor) where TVisitor : struct, ISpriteRecordVisitor
        {
            EnterLoop();

            try
            {
                visitor.Reserve(_groundCount);

                for (int word = 0; word < _ground.Length; word++)
                {
                    for (ulong bits = _ground[word]; bits != 0; bits &= bits - 1)
                    {
                        VisitSprite(ref _slots[word * 64 + BitOperations.TrailingZeroCount(bits)], Bit.SPRITE, ref visitor);
                    }
                }
            }
            finally
            {
                LeaveLoop();
            }
        }

        /// <summary>The -ecscheck extract: mobiles. The one query that walks all slots: a mobile needs none of the components
        /// that would put it on a list, and only a diagnostic asks.</summary>
        internal void MobileSprites<TVisitor>(ref TVisitor visitor) where TVisitor : struct, ISpriteRecordVisitor
        {
            EnterLoop();

            try
            {
                for (int id = 1; id <= _lastId; id++)
                {
                    if (Meets(_slots[id].Bits, Bit.SPRITE | Bit.Mobile))
                    {
                        visitor.Reserve(1);
                        VisitSprite(ref _slots[id], Bit.SPRITE | Bit.Mobile, ref visitor);
                    }
                }
            }
            finally
            {
                LeaveLoop();
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void VisitSprite<TVisitor>(ref Slot s, ulong condition, ref TVisitor visitor) where TVisitor : struct, ISpriteRecordVisitor
        {
            if (Meets(s.Bits, condition))
            {
                visitor.Visit(in s.Serial, in s.Graphic, in s.Hue, in s.Position, in s.Facing, in s.Flags, (s.Bits & Bit.Player) != 0);
            }
        }

        /// <summary>The range sweep's mobiles (those with a clock). Returns the records visited.</summary>
        internal int SweepMobiles<TVisitor>(ref TVisitor visitor) where TVisitor : struct, IRecordVisitor<Serial, Position, MobileClock>
        {
            int visited = 0;
            EnterLoop();

            try
            {
                Slot[] slots = _slots;

                foreach (ref readonly ClockRow row in new ReadOnlySpan<ClockRow>(Clocks, 0, _blocks))
                {
                    ref Slot s = ref slots[row.Slot];

                    if (Meets(s.Bits, Bit.SWEPT_MOBILE))
                    {
                        visitor.Visit(in s.Serial, in s.Position, in row.Clock);
                        visited++;
                    }
                }
            }
            finally
            {
                LeaveLoop();
            }

            return visited;
        }

        /// <summary>The range sweep's items on the ground. Returns the records visited.</summary>
        internal int SweepGroundItems<TVisitor>(ref TVisitor visitor) where TVisitor : struct, IRecordVisitor<Serial, Position>
        {
            EnterLoop();

            try
            {
                Slot[] slots = _slots;
                ulong[] ground = _ground;

                for (int word = 0; word < ground.Length; word++)
                {
                    ulong bits = ground[word];

                    if (bits == ulong.MaxValue)
                    {
                        // 64 neighbours: no bit to look for, and one bounds check
                        foreach (ref Slot s in new Span<Slot>(slots, word * 64, 64))
                        {
                            visitor.Visit(in s.Serial, in s.Position);
                        }

                        continue;
                    }

                    for (; bits != 0; bits &= bits - 1)
                    {
                        ref Slot s = ref slots[word * 64 + BitOperations.TrailingZeroCount(bits)];
                        visitor.Visit(in s.Serial, in s.Position);
                    }
                }
            }
            finally
            {
                LeaveLoop();
            }

            return _groundCount;
        }

        /// <summary>The range sweep's items with an <see cref="EquippedOn"/>.</summary>
        internal void SweepWornItems<TVisitor>(ref TVisitor visitor) where TVisitor : struct, IParentedItemVisitor<EquippedOn> => SweepChildren(Worn, ref visitor);

        /// <summary>The range sweep's items with a <see cref="ContainedIn"/>.</summary>
        internal void SweepContainedItems<TVisitor>(ref TVisitor visitor) where TVisitor : struct, IParentedItemVisitor<ContainedIn> =>
            SweepChildren(Contained, ref visitor);

        private void SweepChildren<TParent, TVisitor>(ParentIndex<TParent> index, ref TVisitor visitor)
            where TParent : struct where TVisitor : struct, IParentedItemVisitor<TParent>
        {
            EnterLoop();

            try
            {
                Slot[] slots = _slots;

                for (int group = 0; group < index.GroupCount; group++)
                {
                    foreach (int id in index.ChildrenOf(group))
                    {
                        ref Slot s = ref slots[id];

                        if (Meets(s.Bits, Bit.PARENTED))
                        {
                            visitor.Visit(in s.Serial, in s.Position, in index.At(id), (s.Bits & Bit.OnGround) != 0);
                        }
                    }
                }
            }
            finally
            {
                LeaveLoop();
            }
        }

        /// <summary>The world map's allies: every mobile's pushed inputs.</summary>
        internal void SweepInputs<TVisitor>(ref TVisitor visitor) where TVisitor : struct, IRecordVisitor<Serial, MobileInputs>
        {
            EnterLoop();

            try
            {
                for (int block = 0; block < _blocks; block++)
                {
                    ref Slot s = ref _slots[Clocks[block].Slot];

                    if (Meets(s.Bits, Bit.INPUTS))
                    {
                        visitor.Visit(in s.Serial, in Mobiles[block].Inputs);
                    }
                }
            }
            finally
            {
                LeaveLoop();
            }
        }

        /// <summary>The per-frame due scan: every mobile's clock, and its animation timer when <paramref name="timers"/> is
        /// set. Returns the records visited.</summary>
        internal int MobileClocks<TVisitor>(bool timers, ref TVisitor visitor) where TVisitor : struct, IMobileClockVisitor
        {
            EnterLoop();

            try
            {
                var rows = new ReadOnlySpan<ClockRow>(Clocks, 0, _blocks);

                return timers ? ScanTimedClocks(rows, _slots, Timers, ref visitor) : ScanClocks(rows, _slots, ref visitor);
            }
            finally
            {
                LeaveLoop();
            }
        }

        // The loops are methods of their own: the JIT keeps no local of a try block that is live after it in a register. Taking
        // the ref to the serial does not touch the slot; only a visitor that reads it does.
        private static int ScanClocks<TVisitor>(ReadOnlySpan<ClockRow> rows, Slot[] slots, ref TVisitor visitor) where TVisitor : struct, IMobileClockVisitor
        {
            int visited = 0;

            foreach (ref readonly ClockRow row in rows)
            {
                if (row.Clocked)
                {
                    visitor.Visit(in slots[row.Slot].Serial, in row.Clock, in Unsafe.NullRef<AnimationTimer>());
                    visited++;
                }
            }

            return visited;
        }

        private static int ScanTimedClocks<TVisitor>(ReadOnlySpan<ClockRow> rows, Slot[] slots, AnimationTimer[] timers, ref TVisitor visitor)
            where TVisitor : struct, IMobileClockVisitor
        {
            int visited = 0;

            for (int block = 0; block < rows.Length; block++)
            {
                ref readonly ClockRow row = ref rows[block];

                if (row.Clocked)
                {
                    visitor.Visit(in slots[row.Slot].Serial, in row.Clock, in row.Timed ? ref timers[block] : ref Unsafe.NullRef<AnimationTimer>());
                    visited++;
                }
            }

            return visited;
        }

        /// <summary>The records tagged <see cref="EquipmentDirty"/> that have an <see cref="EquipmentSlots"/>.</summary>
        internal RecordList DirtyEquipment() => new RecordList(this, _dirty, _dirtyCount);

        /// <summary>The records with an <see cref="ActiveItemEntry"/>.</summary>
        internal RecordList ActiveEntryRecords() => new RecordList(this, ActiveEntries.Slots, ActiveEntries.Count);

        /// <summary>The active item entries by ref.</summary>
        internal ActiveEntryRefs ActiveEntryValues() => new ActiveEntryRefs(this, ActiveEntries.Values);

        internal int ActiveEntryCount => ActiveEntries.Count;

        /// <summary>The records tagged <see cref="ItemActive"/>.</summary>
        internal int ItemActiveCount { get; private set; }

        internal int EffectCount => Effects.Count;
    }
}
