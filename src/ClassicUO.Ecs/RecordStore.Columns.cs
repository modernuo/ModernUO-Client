// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ClassicUO.Ecs.Own;

namespace ClassicUO.Ecs.Own
{
    // Where each component is kept, and its presence bit. The two are static abstract members of the component types (their
    // other halves are at the end of this file), so a read of a T is specialised at compile time, like a typeof(T) switch,
    // but without a switch of 28 cases in the IL of every read: that would use up the JIT's inlining budget in a caller with
    // many reads.

    /// <summary>A tag type of the store: one bit of <see cref="Slot.Bits"/>.</summary>
    public interface IStoredTag
    {
        internal static abstract ulong Bit { get; }
    }

    /// <summary>A component type of the store.</summary>
    public interface IStoredData
    {
        /// <summary>Its presence bit in <see cref="Slot.Bits"/>.</summary>
        internal static abstract ulong Bit { get; }

        /// <summary>The component of a record that has it, as a ref to its first byte (the interface cannot name the
        /// implementing type). Every implementation takes the ref from a field or an array of its own type
        /// (<see cref="Columns.Bytes{T}"/>); RecordStoreTests reads every type back.</summary>
        internal static abstract ref byte Locate(RecordStore store, ref Slot slot, int id);

        /// <summary>Makes room for the component before the record gets it. Nothing for those with a place per slot.</summary>
        internal static virtual void Attach(RecordStore store, ref Slot slot, int id) { }

        /// <summary>Gives the place back after the record lost it.</summary>
        internal static virtual void Detach(RecordStore store, ref Slot slot, int id) { }
    }

    /// <summary>
    /// What every record has, by id: the generation, the presence and tag bits, and the values the walks and the drawing
    /// read of every item and mobile, all in 48 bytes, so a read of any of them touches one cache line (or two neighbours).
    /// A packed draw row is a view of it in the own build (<see cref="ItemDrawRow"/>), not a copy.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = SIZE)]
    internal struct Slot
    {
        public const int SIZE = 48, DRAW_ROW = 8;

        /// <summary>Odd while a record lives in the slot, even while it is free; +1 at each create and delete. So no handle
        /// (always odd) matches a free slot. 0: never used or, below the high-water mark, retired.</summary>
        [FieldOffset(0)] public uint Generation;

        /// <summary>The record's mobile block, or <see cref="NO_BLOCK"/>. In a free slot: the next free one (0: none).</summary>
        [FieldOffset(4)] public int Block;

        [FieldOffset(8)] public ulong Bits;
        [FieldOffset(16)] public Graphic Graphic;
        [FieldOffset(18)] public Hue Hue;
        [FieldOffset(20)] public Position Position; // 6 bytes, the last is padding: a copy of a Position may write it
        [FieldOffset(26)] public Flags Flags;
        [FieldOffset(27)] public Facing Facing;
        [FieldOffset(28)] public Serial Serial;
        [FieldOffset(32)] public ItemData Item; // Stamp, Amount, Layer; the rest is padding

#if CUO_OWN_RECORDS
        [FieldOffset(DRAW_ROW)] public ItemDrawRow DrawRow;
#endif

        public const int NO_BLOCK = -1;
    }

    /// <summary>The bits of <see cref="Slot.Bits"/>.</summary>
    internal static class Bit
    {
        // The first byte is ItemDrawRow.Bits in the own build: these two in its places, and nothing else in the byte.
        public const ulong OnGround = Ecs.ItemDrawRow.ON_GROUND, Multi = Ecs.ItemDrawRow.MULTI;

        public const ulong Item = 1UL << 8, Mobile = 1UL << 9, Player = 1UL << 10, EquipmentDirty = 1UL << 11, ItemActive = 1UL << 12;

        public const ulong TAGS = 0xFFFF;

        // in the slot
        public const ulong Serial = 1UL << 16, Graphic = 1UL << 17, Hue = 1UL << 18, Position = 1UL << 19, Facing = 1UL << 20,
            Flags = 1UL << 21, ItemData = 1UL << 22, ItemDrawRow = 1UL << 23;

        // in the parent indexes
        public const ulong EquippedOn = 1UL << 24, ContainedIn = 1UL << 25;

        // in sparse sets
        public const ulong EntityName = 1UL << 26, Vitals = 1UL << 27, ItemPrice = 1UL << 28, ItemTraits = 1UL << 29,
            SpellbookContent = 1UL << 30, ItemOffset = 1UL << 31, BoatSteps = 1UL << 32, ActiveItemEntry = 1UL << 33, EffectState = 1UL << 34;

        public const ulong SPARSE = EntityName | Vitals | ItemPrice | ItemTraits | SpellbookContent | ItemOffset | BoatSteps | ActiveItemEntry | EffectState;

        // in the mobile blocks
        public const ulong AnimationState = 1UL << 35, MobileInputs = 1UL << 36, MobileRenderState = 1UL << 37, MobileTraits = 1UL << 38,
            MobileNotoriety = 1UL << 39, MobileClock = 1UL << 40, AnimationTimer = 1UL << 41, Steps = 1UL << 42, EquipmentSlots = 1UL << 43;

        // the queries' conditions
        public const ulong SPRITE = Serial | Graphic | Hue | Position | Facing | Flags;
        public const ulong GROUND = Item | OnGround | Serial | Position;
        public const ulong PARENTED = Item | Serial | Position;
        public const ulong DIRTY = EquipmentDirty | EquipmentSlots;
        public const ulong CLOCKED = Mobile | Serial | MobileClock;
        public const ulong SWEPT_MOBILE = Mobile | Serial | Position | MobileClock;
        public const ulong INPUTS = Mobile | Serial | MobileInputs;
    }

    /// <summary>A mobile's small per-frame values: one cache line.</summary>
    internal struct MobileRow
    {
        public AnimationState Animation;
        public MobileInputs Inputs;
        public MobileRenderState Render;
        public MobileTraits Traits;
        public MobileNotoriety Notoriety;
    }

    /// <summary>What the due scan reads of a block every frame, so that it does not touch the slots.</summary>
    internal struct ClockRow
    {
        public MobileClock Clock;

        /// <summary>The block's record.</summary>
        public int Slot;

        /// <summary>The record meets <see cref="Bit.CLOCKED"/>; it has an <see cref="AnimationTimer"/>.</summary>
        public bool Clocked, Timed;
    }

    internal static class Columns
    {
        /// <summary>The first byte of a T. Name the type at the call (<c>Bytes&lt;Hue&gt;(ref slot.Hue)</c>): then the compiler
        /// refuses a field of another type.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ref byte Bytes<T>(ref T value) => ref Unsafe.As<T, byte>(ref value);
    }

    /// <summary>
    /// A component few records have: dense values, and an index by record id (4 bytes per slot, made at the first use). A
    /// removal moves the last value into the hole.
    /// </summary>
    internal sealed partial class SparseSet<T> where T : struct
    {
        private T[] _values = Array.Empty<T>();
        private int[] _slots = Array.Empty<int>(), _index = Array.Empty<int>();

        public int Count { get; private set; }

        /// <summary>The ids of the records, in the order of <see cref="Values"/>.</summary>
        public int[] Slots => _slots;

        public Span<T> Values => new Span<T>(_values, 0, Count);

        /// <summary>The whole array, with the places not in use.</summary>
        internal T[] AllValuesForTests() => _values;

        /// <summary>The value of a record that has one.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ref T At(int id) => ref _values[_index[id]];

        public void Add(int id, int slotCapacity)
        {
            if (id >= _index.Length)
            {
                Array.Resize(ref _index, slotCapacity);
            }

            if (Count == _values.Length)
            {
                int capacity = Math.Max(16, Count * 2);
                Array.Resize(ref _values, capacity);
                Array.Resize(ref _slots, capacity);
            }

            _index[id] = Count;
            _slots[Count++] = id;
        }

        public void Remove(int id)
        {
            int at = _index[id];
            int last = --Count;

            if (at != last)
            {
                _values[at] = _values[last];
                _slots[at] = _slots[last];
                _index[_slots[at]] = at;
            }

            if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
            {
                _values[last] = default;
            }
        }

        public void Clear()
        {
            if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
            {
                Values.Clear();
            }

            Count = 0;
        }
    }
}

namespace ClassicUO.Ecs
{
    // ---- in the slot

    public partial struct Serial : IStoredData
    {
        static ulong IStoredData.Bit => Bit.Serial;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<Serial>(ref slot.Serial);
    }

    public partial struct Graphic : IStoredData
    {
        static ulong IStoredData.Bit => Bit.Graphic;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<Graphic>(ref slot.Graphic);
    }

    public partial struct Hue : IStoredData
    {
        static ulong IStoredData.Bit => Bit.Hue;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<Hue>(ref slot.Hue);
    }

    public partial struct Position : IStoredData
    {
        static ulong IStoredData.Bit => Bit.Position;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<Position>(ref slot.Position);
    }

    public partial struct Facing : IStoredData
    {
        static ulong IStoredData.Bit => Bit.Facing;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<Facing>(ref slot.Facing);
    }

    public partial struct Flags : IStoredData
    {
        static ulong IStoredData.Bit => Bit.Flags;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<Flags>(ref slot.Flags);
    }

    public partial struct ItemData : IStoredData
    {
        static ulong IStoredData.Bit => Bit.ItemData;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<ItemData>(ref slot.Item);
    }

    public partial struct ItemDrawRow : IStoredData
    {
        static ulong IStoredData.Bit => Bit.ItemDrawRow;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) =>
#if CUO_OWN_RECORDS
            ref Columns.Bytes<ItemDrawRow>(ref slot.DrawRow);
#else
            // the friflo build keeps this type's packed 14 bytes, which cannot be a view of the slot
            ref Columns.Bytes<ItemDrawRow>(ref store.DrawRows[id]);
#endif
    }

    // ---- in the parent indexes (RecordStore.Set and Remove treat them apart)

    public partial struct EquippedOn : IStoredData
    {
        static ulong IStoredData.Bit => Bit.EquippedOn;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<EquippedOn>(ref store.Worn.At(id));
    }

    public partial struct ContainedIn : IStoredData
    {
        static ulong IStoredData.Bit => Bit.ContainedIn;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<ContainedIn>(ref store.Contained.At(id));
    }

    // ---- in sparse sets

    public partial struct EntityName : IStoredData
    {
        static ulong IStoredData.Bit => Bit.EntityName;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<EntityName>(ref store.Names.At(id));

        static void IStoredData.Attach(Own.RecordStore store, ref Slot slot, int id) => store.Names.Add(id, store.SlotCapacity);

        static void IStoredData.Detach(Own.RecordStore store, ref Slot slot, int id) => store.Names.Remove(id);
    }

    public partial struct Vitals : IStoredData
    {
        static ulong IStoredData.Bit => Bit.Vitals;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<Vitals>(ref store.Vitals.At(id));

        static void IStoredData.Attach(Own.RecordStore store, ref Slot slot, int id) => store.Vitals.Add(id, store.SlotCapacity);

        static void IStoredData.Detach(Own.RecordStore store, ref Slot slot, int id) => store.Vitals.Remove(id);
    }

    public partial struct ItemPrice : IStoredData
    {
        static ulong IStoredData.Bit => Bit.ItemPrice;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<ItemPrice>(ref store.Prices.At(id));

        static void IStoredData.Attach(Own.RecordStore store, ref Slot slot, int id) => store.Prices.Add(id, store.SlotCapacity);

        static void IStoredData.Detach(Own.RecordStore store, ref Slot slot, int id) => store.Prices.Remove(id);
    }

    public partial struct ItemTraits : IStoredData
    {
        static ulong IStoredData.Bit => Bit.ItemTraits;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<ItemTraits>(ref store.ItemTraits.At(id));

        static void IStoredData.Attach(Own.RecordStore store, ref Slot slot, int id) => store.ItemTraits.Add(id, store.SlotCapacity);

        static void IStoredData.Detach(Own.RecordStore store, ref Slot slot, int id) => store.ItemTraits.Remove(id);
    }

    public partial struct SpellbookContent : IStoredData
    {
        static ulong IStoredData.Bit => Bit.SpellbookContent;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<SpellbookContent>(ref store.Spellbooks.At(id));

        static void IStoredData.Attach(Own.RecordStore store, ref Slot slot, int id) => store.Spellbooks.Add(id, store.SlotCapacity);

        static void IStoredData.Detach(Own.RecordStore store, ref Slot slot, int id) => store.Spellbooks.Remove(id);
    }

    public partial struct ItemOffset : IStoredData
    {
        static ulong IStoredData.Bit => Bit.ItemOffset;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<ItemOffset>(ref store.Offsets.At(id));

        static void IStoredData.Attach(Own.RecordStore store, ref Slot slot, int id) => store.Offsets.Add(id, store.SlotCapacity);

        static void IStoredData.Detach(Own.RecordStore store, ref Slot slot, int id) => store.Offsets.Remove(id);
    }

    public partial struct BoatSteps : IStoredData
    {
        static ulong IStoredData.Bit => Bit.BoatSteps;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<BoatSteps>(ref store.Boats.At(id));

        static void IStoredData.Attach(Own.RecordStore store, ref Slot slot, int id) => store.Boats.Add(id, store.SlotCapacity);

        static void IStoredData.Detach(Own.RecordStore store, ref Slot slot, int id) => store.Boats.Remove(id);
    }

    public partial struct ActiveItemEntry : IStoredData
    {
        static ulong IStoredData.Bit => Bit.ActiveItemEntry;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<ActiveItemEntry>(ref store.ActiveEntries.At(id));

        static void IStoredData.Attach(Own.RecordStore store, ref Slot slot, int id) => store.ActiveEntries.Add(id, store.SlotCapacity);

        static void IStoredData.Detach(Own.RecordStore store, ref Slot slot, int id) => store.ActiveEntries.Remove(id);
    }

    public partial struct EffectState : IStoredData
    {
        static ulong IStoredData.Bit => Bit.EffectState;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<EffectState>(ref store.Effects.At(id));

        static void IStoredData.Attach(Own.RecordStore store, ref Slot slot, int id) => store.Effects.Add(id, store.SlotCapacity);

        static void IStoredData.Detach(Own.RecordStore store, ref Slot slot, int id) => store.Effects.Remove(id);
    }

    // ---- in the mobile blocks: a block is made for a record's first of these and kept until the record is deleted

    public partial struct AnimationState : IStoredData
    {
        static ulong IStoredData.Bit => Bit.AnimationState;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<AnimationState>(ref store.Mobiles[slot.Block].Animation);

        static void IStoredData.Attach(Own.RecordStore store, ref Slot slot, int id) => store.NeedBlock(ref slot, id);
    }

    public partial struct MobileInputs : IStoredData
    {
        static ulong IStoredData.Bit => Bit.MobileInputs;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<MobileInputs>(ref store.Mobiles[slot.Block].Inputs);

        static void IStoredData.Attach(Own.RecordStore store, ref Slot slot, int id) => store.NeedBlock(ref slot, id);
    }

    public partial struct MobileRenderState : IStoredData
    {
        static ulong IStoredData.Bit => Bit.MobileRenderState;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<MobileRenderState>(ref store.Mobiles[slot.Block].Render);

        static void IStoredData.Attach(Own.RecordStore store, ref Slot slot, int id) => store.NeedBlock(ref slot, id);
    }

    public partial struct MobileTraits : IStoredData
    {
        static ulong IStoredData.Bit => Bit.MobileTraits;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<MobileTraits>(ref store.Mobiles[slot.Block].Traits);

        static void IStoredData.Attach(Own.RecordStore store, ref Slot slot, int id) => store.NeedBlock(ref slot, id);
    }

    public partial struct MobileNotoriety : IStoredData
    {
        static ulong IStoredData.Bit => Bit.MobileNotoriety;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<MobileNotoriety>(ref store.Mobiles[slot.Block].Notoriety);

        static void IStoredData.Attach(Own.RecordStore store, ref Slot slot, int id) => store.NeedBlock(ref slot, id);
    }

    public partial struct MobileClock : IStoredData
    {
        static ulong IStoredData.Bit => Bit.MobileClock;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<MobileClock>(ref store.Clocks[slot.Block].Clock);

        static void IStoredData.Attach(Own.RecordStore store, ref Slot slot, int id) => store.NeedBlock(ref slot, id);
    }

    public partial struct AnimationTimer : IStoredData
    {
        static ulong IStoredData.Bit => Bit.AnimationTimer;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<AnimationTimer>(ref store.Timers[slot.Block]);

        static void IStoredData.Attach(Own.RecordStore store, ref Slot slot, int id) => store.NeedBlock(ref slot, id);
    }

    public partial struct Steps : IStoredData
    {
        static ulong IStoredData.Bit => Bit.Steps;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<Steps>(ref store.StepQueues[slot.Block]);

        static void IStoredData.Attach(Own.RecordStore store, ref Slot slot, int id) => store.NeedBlock(ref slot, id);
    }

    public partial struct EquipmentSlots : IStoredData
    {
        static ulong IStoredData.Bit => Bit.EquipmentSlots;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ref byte IStoredData.Locate(Own.RecordStore store, ref Slot slot, int id) => ref Columns.Bytes<EquipmentSlots>(ref store.Equipment[slot.Block]);

        static void IStoredData.Attach(Own.RecordStore store, ref Slot slot, int id) => store.NeedBlock(ref slot, id);
    }

    // ---- tags

    public partial struct MobileTag : IStoredTag
    {
        static ulong IStoredTag.Bit => Bit.Mobile;
    }

    public partial struct ItemTag : IStoredTag
    {
        static ulong IStoredTag.Bit => Bit.Item;
    }

    public partial struct PlayerTag : IStoredTag
    {
        static ulong IStoredTag.Bit => Bit.Player;
    }

    public partial struct OnGround : IStoredTag
    {
        static ulong IStoredTag.Bit => Bit.OnGround;
    }

    public partial struct MultiTag : IStoredTag
    {
        static ulong IStoredTag.Bit => Bit.Multi;
    }

    public partial struct EquipmentDirty : IStoredTag
    {
        static ulong IStoredTag.Bit => Bit.EquipmentDirty;
    }

    public partial struct ItemActive : IStoredTag
    {
        static ulong IStoredTag.Bit => Bit.ItemActive;
    }
}
