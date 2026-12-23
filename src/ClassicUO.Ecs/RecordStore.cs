// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;

namespace ClassicUO.Ecs.Own
{
    /// <summary>
    /// The records of the world: items, mobiles, effects and active item entries under one id space. Not thread safe.
    /// </summary>
    /// <remarks>
    /// Where a component is kept (RecordStore.Columns.cs):
    /// <list type="bullet">
    /// <item>what every item and mobile has: in the record's <see cref="Slot"/>, an array by id. A read is a bounds check, a
    /// generation check, a presence check and a load, all in one line of memory;</item>
    /// <item>the parent links: an array by id in each <see cref="ParentIndex{T}"/>;</item>
    /// <item>a mobile's animation, inputs, clock, steps and equipment: parallel arrays by block, dense (deleting a mobile
    /// moves the last block into the hole);</item>
    /// <item>what few records have: <see cref="SparseSet{T}"/>.</item>
    /// </list>
    /// The queries walk lists or a bitmap of the matching records, never the free or the other slots.
    /// <para>
    /// Validity of refs and rows: until the next structural change, which is a create, a delete, or a component or tag added
    /// or removed. Any of them may grow an array or move a block. A ref kept over a growth points into the old array: it
    /// reads the old values and its writes are lost, without an error. A delete or a removal moves the last block or sparse
    /// entry into the hole, so a ref kept over it may point at another record's component: a write there changes that record.
    /// An overwriting <see cref="Set{T}"/> is not a structural change. Arrays never shrink.
    /// </para>
    /// <para>
    /// Not detected (the first two are found by the CuoRecordStress build, RecordStore.Stress.cs):
    /// <list type="bullet">
    /// <item>a ref or an <see cref="EcsRow"/> kept over a structural change: also, a row kept over the delete of its record
    /// reads the next record that gets the id;</item>
    /// <item>a <see cref="RecordSet"/> kept while its children change: a wrong record or a null one;</item>
    /// <item><see cref="EquippedOn"/>.Parent or <see cref="ContainedIn"/>.Parent written through a ref: the parent index no
    /// longer matches;</item>
    /// <item>use from another thread.</item>
    /// </list>
    /// </para>
    /// <para>
    /// The members are internal: the client uses <see cref="Records"/> and <see cref="RecordQueries"/>.
    /// </para>
    /// <para>
    /// Ids: the most recently freed id is used first, else the next new one, so equal histories give equal ids. Id 0 is
    /// never a record.
    /// </para>
    /// </remarks>
    public sealed partial class RecordStore
    {
        private const int FIRST_SLOTS = 1024, FIRST_BLOCKS = 64;

        private Slot[] _slots;

        // the highest id used so far, and the most recently freed one (0: none; Slot.Block has the next)
        private int _lastId, _free;

        // the mobile blocks 0 .. _blocks - 1; index i of each array is one block
        private int _blocks;
        internal MobileRow[] Mobiles;
        internal ClockRow[] Clocks;
        internal AnimationTimer[] Timers;
        internal Steps[] StepQueues;
        internal EquipmentSlots[] Equipment;

        internal readonly ParentIndex<EquippedOn> Worn;
        internal readonly ParentIndex<ContainedIn> Contained;

        internal readonly SparseSet<EntityName> Names = new SparseSet<EntityName>();
        internal readonly SparseSet<Vitals> Vitals = new SparseSet<Vitals>();
        internal readonly SparseSet<ItemPrice> Prices = new SparseSet<ItemPrice>();
        internal readonly SparseSet<ItemTraits> ItemTraits = new SparseSet<ItemTraits>();
        internal readonly SparseSet<SpellbookContent> Spellbooks = new SparseSet<SpellbookContent>();
        internal readonly SparseSet<ItemOffset> Offsets = new SparseSet<ItemOffset>();
        internal readonly SparseSet<BoatSteps> Boats = new SparseSet<BoatSteps>();
        internal readonly SparseSet<ActiveItemEntry> ActiveEntries = new SparseSet<ActiveItemEntry>();
        internal readonly SparseSet<EffectState> Effects = new SparseSet<EffectState>();


        // the records that meet Bit.GROUND: one bit per id, so that the sweep reads the slots in the order of memory however
        // the items came to the ground
        private ulong[] _ground;
        private int _groundCount;

        // the records that meet Bit.DIRTY, and each one's place in the list, by block
        private int[] _dirty, _dirtyAt;
        private int _dirtyCount;

        internal RecordStore() : this(FIRST_SLOTS, FIRST_BLOCKS) { }

        /// <summary>Tests: other first capacities (slots: 2 at least, as id 0 is never a record; blocks: 1 at least), so
        /// that few records make the arrays grow.</summary>
        internal RecordStore(int slots, int blocks)
        {
            _slots = new Slot[slots];
            Mobiles = new MobileRow[blocks];
            Clocks = new ClockRow[blocks];
            Timers = new AnimationTimer[blocks];
            StepQueues = new Steps[blocks];
            Equipment = new EquipmentSlots[blocks];
            Worn = new ParentIndex<EquippedOn>(slots);
            Contained = new ParentIndex<ContainedIn>(slots);
            _ground = new ulong[GroundWords(slots)];
            _dirty = new int[blocks];
            _dirtyAt = new int[blocks];
        }

        internal int SlotCapacity => _slots.Length;

        internal int BlockCapacityForTests => Mobiles.Length;

        // RecordStore.Stress.cs: after every structural change; nothing in a normal build
        partial void StressStructuralChange();

        /// <summary>The living records.</summary>
        internal int Count { get; private set; }

        // ---- reads

        /// <summary>The component by ref; <see cref="NullReferenceException"/> when the record has none, is deleted or
        /// null.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ref T Get<T>(Record record) where T : struct, IStoredData
        {
            // a null handle has no store: the runtime's own NullReferenceException
            RecordStore store = record.Store;
            ref Slot slot = ref store._slots[record.Slot];

            if (slot.Generation != record.Generation || (slot.Bits & T.Bit) == 0)
            {
                ThrowMissing();
            }

            return ref At<T>(store, ref slot, record.Slot);
        }

        /// <summary>A copy of the component; false and default when the record has none.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool TryGet<T>(Record record, out T value) where T : struct, IStoredData
        {
            ref Slot slot = ref Live(record);

            if ((slot.Bits & T.Bit) == 0)
            {
                value = default;

                return false;
            }

            value = At<T>(record.Store, ref slot, record.Slot);

            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool Has<T>(Record record) where T : struct, IStoredData => (Live(record).Bits & T.Bit) != 0;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool Tagged<T>(Record record) where T : struct, IStoredTag => (Live(record).Bits & T.Bit) != 0;

        /// <summary>One lookup for several reads. A deleted record gives a null row; the null handle throws.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static EcsRow Row(Record record)
        {
            ref Slot slot = ref record.Store._slots[record.Slot];

            return slot.Generation == record.Generation ? new EcsRow(record.Store, ref slot, record.Slot) : default;
        }

        /// <summary>The handle is null or its record was deleted. Never throws.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsNull(Record record) => record.Store == null || record.Store._slots[record.Slot].Generation != record.Generation;

        /// <summary>The living record under an id; the null handle for any other id.</summary>
        internal Record ById(int id)
        {
            if ((uint)id < (uint)_slots.Length)
            {
                uint generation = _slots[id].Generation;

                if ((generation & 1) != 0)
                {
                    return new Record(this, id, generation);
                }
            }

            return default;
        }

        /// <summary>Fetches the record's slot ahead of a read. Takes any handle.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void PrefetchSlot(Record record)
        {
            if (record.Store != null)
            {
                Prefetch(ref Unsafe.As<Slot, byte>(ref record.Store._slots[record.Slot]), Slot.SIZE);
            }
        }

        /// <summary>Fetches a component kept outside the slot ahead of a read. Takes any handle; reads the slot.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void PrefetchData<T>(Record record) where T : struct, IStoredData
        {
            // those in the slot came with it
            if ((T.Bit & (Bit.SPRITE | Bit.ItemData | Bit.ItemDrawRow)) == 0 && record.Store != null)
            {
                ref Slot slot = ref record.Store._slots[record.Slot];

                if (slot.Generation == record.Generation && (slot.Bits & T.Bit) != 0)
                {
                    Prefetch(ref T.Locate(record.Store, ref slot, record.Slot), Unsafe.SizeOf<T>());
                }
            }
        }

        // The first line and, where the value may reach into it, the next. The address is only a hint: a GC that moves the
        // array in between makes it useless, not wrong.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static unsafe void Prefetch(ref byte start, int size)
        {
            if (System.Runtime.Intrinsics.X86.Sse.IsSupported)
            {
                byte* p = (byte*)Unsafe.AsPointer(ref start);
                System.Runtime.Intrinsics.X86.Sse.Prefetch0(p);

                if (size > 8)
                {
                    System.Runtime.Intrinsics.X86.Sse.Prefetch0(p + Math.Min(size, 64) - 1);
                }
            }
        }

        // The component of a record that has it. The cast is safe because T.Locate takes the ref from a T (IStoredData).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ref T At<T>(RecordStore store, ref Slot slot, int id) where T : struct, IStoredData =>
            ref Unsafe.As<byte, T>(ref T.Locate(store, ref slot, id));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ref Slot Live(Record record)
        {
            ref Slot slot = ref record.Store._slots[record.Slot];

            if (slot.Generation != record.Generation)
            {
                ThrowMissing();
            }

            return ref slot;
        }

        // ---- writes

        /// <summary>Adds the component or overwrites it (which is not a structural change).</summary>
        internal static void Set<T>(Record record, in T value) where T : struct, IStoredData
        {
            ref Slot slot = ref Live(record);
            RecordStore store = record.Store;
            int id = record.Slot;

            if ((slot.Bits & T.Bit) == 0)
            {
                store.CheckNoLoop();
                T.Attach(store, ref slot, id);
                Write(store, ref slot, id, in value);
                store.ChangeBits(ref slot, id, T.Bit, slot.Bits | T.Bit);
                store.StressStructuralChange();
            }
            else
            {
                Write(store, ref slot, id, in value);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Write<T>(RecordStore store, ref Slot slot, int id, in T value) where T : struct, IStoredData
        {
            if (typeof(T) == typeof(EquippedOn))
            {
                ref EquippedOn link = ref Unsafe.As<T, EquippedOn>(ref Unsafe.AsRef(in value));
                store.Worn.Set(id, in link, link.Parent, (slot.Bits & T.Bit) != 0 ? store.Worn.At(id).Parent : null);
            }
            else if (typeof(T) == typeof(ContainedIn))
            {
                ref ContainedIn link = ref Unsafe.As<T, ContainedIn>(ref Unsafe.AsRef(in value));
                store.Contained.Set(id, in link, link.Parent, (slot.Bits & T.Bit) != 0 ? store.Contained.At(id).Parent : null);
            }
            else if (typeof(T) == typeof(ItemDrawRow))
            {
                // a view: its fields only, and not the tags
                ref ItemDrawRow from = ref Unsafe.As<T, ItemDrawRow>(ref Unsafe.AsRef(in value));
                ref ItemDrawRow to = ref slot.DrawRow;
                to.Graphic = from.Graphic;
                to.Hue = from.Hue;
                to.X = from.X;
                to.Y = from.Y;
                to.Z = from.Z;
                to.Flags = from.Flags;
                to.Amount = from.Amount;
                to.Layer = from.Layer;
            }
            else
            {
                At<T>(store, ref slot, id) = value;
            }
        }

        /// <summary>Removes the component; nothing happens when the record has none.</summary>
        internal static void Remove<T>(Record record) where T : struct, IStoredData
        {
            ref Slot slot = ref Live(record);

            if ((slot.Bits & T.Bit) == 0)
            {
                return;
            }

            RecordStore store = record.Store;
            int id = record.Slot;
            store.CheckNoLoop();
            store.ChangeBits(ref slot, id, T.Bit, slot.Bits & ~T.Bit);

            if (typeof(T) == typeof(EquippedOn))
            {
                store.Worn.Remove(id, store.Worn.At(id).Parent);
            }
            else if (typeof(T) == typeof(ContainedIn))
            {
                store.Contained.Remove(id, store.Contained.At(id).Parent);
            }
            else
            {
                T.Detach(store, ref slot, id);
            }

            store.StressStructuralChange();
        }

        /// <summary>Adds the tag; nothing happens when the record has it.</summary>
        internal static void Tag<T>(Record record) where T : struct, IStoredTag
        {
            ref Slot slot = ref Live(record);

            if ((slot.Bits & T.Bit) == 0)
            {
                record.Store.CheckNoLoop();
                record.Store.ChangeBits(ref slot, record.Slot, T.Bit, slot.Bits | T.Bit);
                record.Store.StressStructuralChange();
            }
        }

        /// <summary>Removes the tag; nothing happens when the record does not have it.</summary>
        internal static void Untag<T>(Record record) where T : struct, IStoredTag
        {
            ref Slot slot = ref Live(record);

            if ((slot.Bits & T.Bit) != 0)
            {
                record.Store.CheckNoLoop();
                record.Store.ChangeBits(ref slot, record.Slot, T.Bit, slot.Bits & ~T.Bit);
                record.Store.StressStructuralChange();
            }
        }

        // Writes the bits and keeps the queries' lists in step. "changed" is a constant in every caller, so only the lists that
        // can change are looked at.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ChangeBits(ref Slot slot, int id, ulong changed, ulong bits)
        {
            ulong old = slot.Bits;
            slot.Bits = bits;

            if ((changed & Bit.GROUND) != 0 && Meets(old, Bit.GROUND) != Meets(bits, Bit.GROUND))
            {
                if (Meets(bits, Bit.GROUND))
                {
                    AddGround(id);
                }
                else
                {
                    RemoveGround(id);
                }
            }

            if ((changed & Bit.DIRTY) != 0 && Meets(old, Bit.DIRTY) != Meets(bits, Bit.DIRTY))
            {
                if (Meets(bits, Bit.DIRTY))
                {
                    AddDirty(id, slot.Block);
                }
                else
                {
                    RemoveDirty(slot.Block);
                }
            }

            if ((changed & (Bit.CLOCKED | Bit.AnimationTimer)) != 0 && slot.Block != Slot.NO_BLOCK)
            {
                ref ClockRow clock = ref Clocks[slot.Block];
                clock.Clocked = Meets(bits, Bit.CLOCKED);
                clock.Timed = Meets(bits, Bit.AnimationTimer);
            }

            if ((changed & Bit.ItemActive) != 0)
            {
                ItemActiveCount += (bits & Bit.ItemActive) != 0 ? 1 : -1;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Meets(ulong bits, ulong condition) => (bits & condition) == condition;

        // the bits 0 .. slots - 1
        private static int GroundWords(int slots) => (slots + 63) / 64;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void AddGround(int id)
        {
            _ground[id >> 6] |= 1UL << id;
            _groundCount++;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void RemoveGround(int id)
        {
            _ground[id >> 6] &= ~(1UL << id);
            _groundCount--;
        }

        private void AddDirty(int id, int block)
        {
            // at most one entry per block, and _dirty is as long as the block arrays
            _dirtyAt[block] = _dirtyCount;
            _dirty[_dirtyCount++] = id;
        }

        private void RemoveDirty(int block)
        {
            int at = _dirtyAt[block];
            int moved = _dirty[--_dirtyCount];
            _dirty[at] = moved;
            _dirtyAt[_slots[moved].Block] = at;
        }

        // ---- creation and deletion

        /// <summary>A record without components.</summary>
        internal Record Create()
        {
            Record record = NewRecord();
            StressStructuralChange();

            return record;
        }

        private Record NewRecord()
        {
            CheckNoLoop();
            int id = _free;

            if (id != 0)
            {
                _free = _slots[id].Block;
            }
            else
            {
                id = _lastId + 1;

                if (id == _slots.Length)
                {
                    GrowSlots();
                }

                // only now: a growth that runs out of memory leaves the store as it was
                _lastId = id;
            }

            ref Slot slot = ref _slots[id];
            uint generation = slot.Generation + 1;

            // the last record's values go, although no read reaches them without their bits: the draw row's view reads some
            // of them without a check of its own
            slot = default;
            slot.Generation = generation;
            slot.Block = Slot.NO_BLOCK;
            Count++;

            return new Record(this, id, generation);
        }

        /// <summary>A record with one component.</summary>
        internal Record Create<T>(in T value) where T : struct, IStoredData
        {
            Record record = NewRecord();
            Set(record, in value);

            return record;
        }

        /// <summary>An item's record, tagged <see cref="ItemTag"/>, with a draw row.</summary>
        internal Record CreateItem(in Serial serial, in Graphic graphic, in Hue hue, in Position position, in Facing facing, in Flags flags, in ItemData data)
        {
            Record record = NewRecord();
            ref Slot slot = ref _slots[record.Slot];
            WriteCommon(ref slot, in serial, in graphic, in hue, in position, in facing, in flags);
            slot.Item = data;
            // no list to keep: without OnGround the record meets no query's condition
            slot.Bits = Bit.SPRITE | Bit.ItemData | Bit.ItemDrawRow | Bit.Item;
            StressStructuralChange();

            return record;
        }

        /// <summary>A mobile's record, tagged <see cref="MobileTag"/>, <see cref="EquipmentDirty"/> and, for the player,
        /// <see cref="PlayerTag"/>. The caller adds the timer, the steps and the clock.</summary>
        internal Record CreateMobile
        (
            in Serial serial, in Graphic graphic, in Hue hue, in Position position, in Facing facing, in Flags flags,
            in AnimationState animation, in MobileRenderState render, in EquipmentSlots equipment, in MobileInputs inputs, bool isPlayer
        )
        {
            Record record = NewRecord();
            ref Slot slot = ref _slots[record.Slot];
            WriteCommon(ref slot, in serial, in graphic, in hue, in position, in facing, in flags);
            NeedBlock(ref slot, record.Slot);
            ref MobileRow row = ref Mobiles[slot.Block];
            row.Animation = animation;
            row.Render = render;
            row.Inputs = inputs;
            Equipment[slot.Block] = equipment;

            slot.Bits = Bit.SPRITE | Bit.AnimationState | Bit.MobileRenderState | Bit.EquipmentSlots | Bit.MobileInputs | Bit.Mobile | Bit.EquipmentDirty
                | (isPlayer ? Bit.Player : 0);
            AddDirty(record.Slot, slot.Block);
            StressStructuralChange();

            return record;
        }

        private static void WriteCommon(ref Slot slot, in Serial serial, in Graphic graphic, in Hue hue, in Position position, in Facing facing, in Flags flags)
        {
            slot.Serial = serial;
            slot.Graphic = graphic;
            slot.Hue = hue;
            slot.Position = position;
            slot.Facing = facing;
            slot.Flags = flags;
        }

        /// <summary>Deletes the record: every handle to it reads as null from now on. Its children keep their parent
        /// serial.</summary>
        internal static void Delete(Record record)
        {
            ref Slot slot = ref Live(record);
            RecordStore store = record.Store;
            store.CheckNoLoop();
            store.Release(ref slot, record.Slot);
            store.Free(ref slot, record.Slot);
            store.StressStructuralChange();
        }

        // Takes the record out of every list and gives its places back.
        private void Release(ref Slot slot, int id)
        {
            ulong bits = slot.Bits;

            if (Meets(bits, Bit.GROUND))
            {
                RemoveGround(id);
            }

            if ((bits & Bit.EquippedOn) != 0)
            {
                Worn.Remove(id, Worn.At(id).Parent);
            }

            if ((bits & Bit.ContainedIn) != 0)
            {
                Contained.Remove(id, Contained.At(id).Parent);
            }

            if ((bits & Bit.ItemActive) != 0)
            {
                ItemActiveCount--;
            }

            if ((bits & Bit.SPARSE) != 0)
            {
                ReleaseSparse(bits, id);
            }

            if (slot.Block != Slot.NO_BLOCK)
            {
                if (Meets(bits, Bit.DIRTY))
                {
                    RemoveDirty(slot.Block);
                }

                ReleaseBlock(slot.Block);
            }
        }

        private void ReleaseSparse(ulong bits, int id)
        {
            if ((bits & Bit.EntityName) != 0) Names.Remove(id);
            if ((bits & Bit.Vitals) != 0) Vitals.Remove(id);
            if ((bits & Bit.ItemPrice) != 0) Prices.Remove(id);
            if ((bits & Bit.ItemTraits) != 0) ItemTraits.Remove(id);
            if ((bits & Bit.SpellbookContent) != 0) Spellbooks.Remove(id);
            if ((bits & Bit.ItemOffset) != 0) Offsets.Remove(id);
            if ((bits & Bit.BoatSteps) != 0) Boats.Remove(id);
            if ((bits & Bit.ActiveItemEntry) != 0) ActiveEntries.Remove(id);
            if ((bits & Bit.EffectState) != 0) Effects.Remove(id);
        }

        private void Free(ref Slot slot, int id)
        {
            Count--;
            slot.Bits = 0;

            // An odd generation ends in uint.MaxValue at the latest: the next create would start over at 1, a generation that
            // old handles may still carry. The slot is retired instead: free, but never on the free list again.
            if (slot.Generation == uint.MaxValue)
            {
                slot.Generation = 0;

                return;
            }

            slot.Generation++;
            slot.Block = _free;
            _free = id;
        }

        /// <summary>Deletes every record; the arrays stay. Every old handle reads as null. New records get their ids from 1
        /// up.</summary>
        internal void Clear()
        {
            CheckNoLoop();
            Array.Clear(_ground);
            _free = 0;

            for (int id = _lastId; id > 0; id--)
            {
                ref Slot slot = ref _slots[id];

                if ((slot.Generation & 1) != 0)
                {
                    Free(ref slot, id);
                }
                else if (slot.Generation != 0)
                {
                    slot.Block = _free;
                    _free = id;
                }
            }

            _blocks = _groundCount = _dirtyCount = ItemActiveCount = 0;
            Worn.Clear();
            Contained.Clear();
            Names.Clear();
            Vitals.Clear();
            Prices.Clear();
            ItemTraits.Clear();
            Spellbooks.Clear();
            Offsets.Clear();
            Boats.Clear();
            ActiveEntries.Clear();
            Effects.Clear();
            StressStructuralChange();
        }

        /// <summary>Tests only: moves the record to a generation (odd) and returns its new handle, so that the end of a
        /// slot's generations can be reached.</summary>
        internal static Record SetGenerationForTests(Record record, uint generation)
        {
            Live(record).Generation = generation;

            return new Record(record.Store, record.Slot, generation);
        }

        private void GrowSlots()
        {
            int capacity = _slots.Length * 2;
            Array.Resize(ref _ground, GroundWords(capacity));
            Worn.GrowSlots(capacity);
            Contained.GrowSlots(capacity);
            // last: its length says that the others have grown
            Array.Resize(ref _slots, capacity);
        }

        // ---- the mobile blocks

        internal void NeedBlock(ref Slot slot, int id)
        {
            if (slot.Block != Slot.NO_BLOCK)
            {
                return;
            }

            if (_blocks == Mobiles.Length)
            {
                int capacity = _blocks * 2;
                Array.Resize(ref Clocks, capacity);
                Array.Resize(ref Timers, capacity);
                Array.Resize(ref StepQueues, capacity);
                Array.Resize(ref Equipment, capacity);
                Array.Resize(ref _dirty, capacity);
                Array.Resize(ref _dirtyAt, capacity);
                // last: its length says that the others have grown
                Array.Resize(ref Mobiles, capacity);
            }

            slot.Block = _blocks++;
            Clocks[slot.Block] = new ClockRow { Slot = id };
        }

        private void ReleaseBlock(int block)
        {
            int last = --_blocks;

            if (block == last)
            {
                return;
            }

            Mobiles[block] = Mobiles[last];
            Clocks[block] = Clocks[last];
            Timers[block] = Timers[last];
            StepQueues[block] = StepQueues[last];
            Equipment[block] = Equipment[last];
            _dirtyAt[block] = _dirtyAt[last];
            _slots[Clocks[block].Slot].Block = block;
        }

        // ---- children by parent serial

        /// <summary>The records whose <see cref="EquippedOn"/> names the serial. In the index's order: a new child is the
        /// last; for a removal see <see cref="ParentIndex{T}.Remove"/>.</summary>
        internal RecordSet WornBy(uint parent) => Worn.Children(this, parent);

        /// <summary><see cref="WornBy"/> for <see cref="ContainedIn"/>.</summary>
        internal RecordSet ContainedBy(uint parent) => Contained.Children(this, parent);

        // ---- inspection

        internal static int ComponentCount(Record record) => System.Numerics.BitOperations.PopCount(Live(record).Bits & ~Bit.TAGS);

        internal static int TagCount(Record record) => System.Numerics.BitOperations.PopCount(Live(record).Bits & Bit.TAGS);

        internal static string TagsText(Record record)
        {
            ulong bits = Live(record).Bits;
            var text = new StringBuilder("Tags: [");

            foreach ((ulong bit, string name) in new[]
            {
                (Bit.Mobile, nameof(MobileTag)), (Bit.Item, nameof(ItemTag)), (Bit.Player, nameof(PlayerTag)), (Bit.OnGround, nameof(OnGround)),
                (Bit.Multi, nameof(MultiTag)), (Bit.EquipmentDirty, nameof(EquipmentDirty)), (Bit.ItemActive, nameof(ItemActive))
            })
            {
                if ((bits & bit) != 0)
                {
                    text.Append(text[^1] == '[' ? "#" : ", #").Append(name);
                }
            }

            return text.Append(']').ToString();
        }

        [DoesNotReturn]
        internal static void ThrowMissing() => throw new NullReferenceException("The record is deleted or has no such component.");
    }
}
