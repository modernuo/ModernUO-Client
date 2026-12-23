// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
using ClassicUO.Ecs.Own;

namespace ClassicUO.Ecs
{
    // The seam for record access: everything outside ClassicUO.Ecs (and WorldMirror) reaches the record store through
    // Records and RecordQueries, never through a member of the handle or the store (SeamTests). The names Record, RecordStore,
    // RecordSet and EcsRow are global usings (build/Records.props).

    /// <summary>A component of a record.</summary>
    public interface IRecordData : IStoredData { }

    /// <summary>A tag of a record.</summary>
    public interface IRecordTag : IStoredTag { }

    /// <summary>A component that names the record's parent by serial: the store keeps parent serial -> children in step
    /// with it. Written only by Records.Set and Records.Remove, never through a ref.</summary>
    public interface IRecordParent : IRecordData
    {
        uint GetIndexedValue();
    }

    /// <summary>Called once per record of a query, with refs into the store: they are valid during the call only, and the
    /// visitor must not change the store.</summary>
    public interface IRecordVisitor<T1, T2>
    {
        void Visit(in T1 a, in T2 b);
    }

    /// <inheritdoc cref="IRecordVisitor{T1, T2}"/>
    public interface IRecordVisitor<T1, T2, T3>
    {
        void Visit(in T1 a, in T2 b, in T3 c);
    }

    /// <summary><see cref="IRecordVisitor{T1, T2}"/> for items with a parent component; <c>onGround</c> is the
    /// <see cref="OnGround"/> tag.</summary>
    public interface IParentedItemVisitor<TParent>
    {
        void Visit(in Serial serial, in Position position, in TParent parent, bool onGround);
    }

    /// <summary><see cref="IRecordVisitor{T1, T2}"/> for the mobile clocks; <c>timer</c> is a null ref when the caller did
    /// not ask for the timers or the record has none.</summary>
    public interface IMobileClockVisitor
    {
        void Visit(in Serial serial, in MobileClock clock, ref readonly AnimationTimer timer);
    }

    /// <summary><see cref="IRecordVisitor{T1, T2}"/> for the sprite extract; <see cref="Reserve"/> comes before the visits
    /// of a group of <c>count</c> records.</summary>
    public interface ISpriteRecordVisitor
    {
        void Reserve(int count);

        void Visit(in Serial serial, in Graphic graphic, in Hue hue, in Position position, in Facing facing, in Flags flags, bool player);
    }

    /// <summary>
    /// Record access: the <see cref="Own.RecordStore"/> under the seam's names. A ref or an <see cref="EcsRow"/> is valid
    /// until the next structural change of the store: a record created or deleted, a component or a tag added or removed. A
    /// call on a deleted (or default) record throws <see cref="NullReferenceException"/> unless it says otherwise.
    /// </summary>
    public static class Records
    {
        /// <summary>The handle's type name, for the replay's field inventories.</summary>
        public static string HandleTypeName => typeof(Record).FullName;

        // ---- reads

        /// <summary>The component by ref; <see cref="NullReferenceException"/> when the record has none.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ref T Get<T>(Record record) where T : struct, IRecordData => ref RecordStore.Get<T>(record);

        /// <summary>A copy of the component; false and default when the record has none.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool TryGet<T>(Record record, out T value) where T : struct, IRecordData => RecordStore.TryGet(record, out value);

        /// <summary><see cref="Get{T}"/>: the same read, under the name many callers off the hot paths use.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ref T GetCold<T>(Record record) where T : struct, IRecordData => ref RecordStore.Get<T>(record);

        /// <summary><see cref="TryGet{T}"/>: the same read, under the name many callers off the hot paths use.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool TryGetCold<T>(Record record, out T value) where T : struct, IRecordData => RecordStore.TryGet(record, out value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool Has<T>(Record record) where T : struct, IRecordData => RecordStore.Has<T>(record);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool HasTag<T>(Record record) where T : struct, IRecordTag => RecordStore.Tagged<T>(record);

        /// <summary>One lookup for several reads of the record. A deleted record gives a row with
        /// <see cref="EcsRow.IsNull"/>; a default handle throws.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static EcsRow Row(Record record) => RecordStore.Row(record);

        /// <summary>First prefetch stage of <see cref="Row"/>; takes any handle and never throws.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void PrefetchNode(Record record) => RecordStore.PrefetchSlot(record);

        /// <summary>Second prefetch stage: the record's components; takes any handle and never throws.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void PrefetchRow<T1, T2, T3, T4>(Record record)
            where T1 : struct, IRecordData where T2 : struct, IRecordData where T3 : struct, IRecordData where T4 : struct, IRecordData
        {
            RecordStore.PrefetchData<T1>(record);
            RecordStore.PrefetchData<T2>(record);
            RecordStore.PrefetchData<T3>(record);
            RecordStore.PrefetchData<T4>(record);
        }

        /// <inheritdoc cref="PrefetchRow{T1, T2, T3, T4}"/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void PrefetchRow<T>(Record record) where T : struct, IRecordData => RecordStore.PrefetchData<T>(record);

        // ---- the handle

        /// <summary>The handle is default or its record was deleted. Never throws.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsNull(Record record) => RecordStore.IsNull(record);

        /// <summary>The record's id in its store: not 0 for a created record, and reused after a delete.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Id(Record record) => record.Slot;

        /// <summary>What tells two records under the same <see cref="Id"/> apart.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Generation(Record record) => (int)record.Generation;

        /// <summary>Both handles name the same record of one store (the store is not compared). Also true for two handles to
        /// a deleted record.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool Same(Record a, Record b) => a.Slot == b.Slot && a.Generation == b.Generation;

        /// <summary>The record now under <paramref name="id"/> (<see cref="IsNull"/> when there is none).</summary>
        public static Record ById(RecordStore store, int id) => store.ById(id);

        // ---- writes

        /// <summary>Adds the component or overwrites it. Overwriting is not a structural change.</summary>
        public static void Set<T>(Record record, in T value) where T : struct, IRecordData => RecordStore.Set(record, in value);

        /// <summary>Adds or overwrites three components, one after the other: inside a query loop, where a new component is
        /// refused, those before it are written.</summary>
        public static void Set<T1, T2, T3>(Record record, in T1 a, in T2 b, in T3 c)
            where T1 : struct, IRecordData where T2 : struct, IRecordData where T3 : struct, IRecordData
        {
            RecordStore.Set(record, in a);
            RecordStore.Set(record, in b);
            RecordStore.Set(record, in c);
        }

        /// <summary>Removes the component; nothing happens when the record has none.</summary>
        public static void Remove<T>(Record record) where T : struct, IRecordData => RecordStore.Remove<T>(record);

        /// <summary>Adds the tag; nothing happens when the record has it.</summary>
        public static void AddTag<T>(Record record) where T : struct, IRecordTag => RecordStore.Tag<T>(record);

        /// <summary>Removes the tag; nothing happens when the record does not have it.</summary>
        public static void RemoveTag<T>(Record record) where T : struct, IRecordTag => RecordStore.Untag<T>(record);

        /// <summary>Deletes the record: every handle to it reads as null from now on.</summary>
        public static void Delete(Record record) => RecordStore.Delete(record);

        // ---- creation

        public static RecordStore CreateStore() => new RecordStore();

        /// <summary>A record without components.</summary>
        public static Record Create(RecordStore store) => store.Create();

        /// <summary>A record with one component (effects, active item entries).</summary>
        public static Record Create<T>(RecordStore store, in T value) where T : struct, IRecordData => store.Create(in value);

        /// <summary>A mobile's record, tagged <see cref="MobileTag"/>, <see cref="EquipmentDirty"/> and, for the player,
        /// <see cref="PlayerTag"/>. The caller adds the timer, steps and clock.</summary>
        public static Record CreateMobile
        (
            RecordStore store, in Serial serial, in Graphic graphic, in Hue hue, in Position position, in Facing facing, in Flags flags,
            in AnimationState animation, in MobileRenderState render, in EquipmentSlots equipment, in MobileInputs inputs, bool isPlayer
        ) =>
            store.CreateMobile(in serial, in graphic, in hue, in position, in facing, in flags, in animation, in render, in equipment, in inputs, isPlayer);

        /// <summary>An item's record, tagged <see cref="ItemTag"/>.</summary>
        public static Record CreateItem
        (
            RecordStore store, in Serial serial, in Graphic graphic, in Hue hue, in Position position, in Facing facing, in Flags flags,
            in ItemData data
        ) =>
            store.CreateItem(in serial, in graphic, in hue, in position, in facing, in flags, in data);

        // ---- children by parent serial

        /// <summary>The records whose <see cref="EquippedOn"/> names the serial, in the index's order (not stable across
        /// removes). Valid until one of them changes its parent or is deleted.</summary>
        public static RecordSet WornBy(RecordStore store, uint parent) => store.WornBy(parent);

        /// <summary><see cref="WornBy"/> for <see cref="ContainedIn"/>.</summary>
        public static RecordSet ContainedBy(RecordStore store, uint parent) => store.ContainedBy(parent);

        // ---- inspection (the replay's completeness check, the inspector)

        public static int ComponentCount(Record record) => RecordStore.ComponentCount(record);

        public static int TagCount(Record record) => RecordStore.TagCount(record);

        public static string TagsText(Record record) => RecordStore.TagsText(record);
    }

    /// <summary>The queries in use, one member each (<see cref="Own.RecordStore"/> has them, and says how they go through
    /// the records).</summary>
    public sealed class RecordQueries
    {
        private readonly RecordStore _store;

        public RecordQueries(RecordStore store)
        {
            _store = store;
        }

        public void GroundItemSprites<TVisitor>(ref TVisitor visitor) where TVisitor : struct, ISpriteRecordVisitor => _store.GroundItemSprites(ref visitor);

        public void MobileSprites<TVisitor>(ref TVisitor visitor) where TVisitor : struct, ISpriteRecordVisitor => _store.MobileSprites(ref visitor);

        public int SweepMobiles<TVisitor>(ref TVisitor visitor) where TVisitor : struct, IRecordVisitor<Serial, Position, MobileClock> => _store.SweepMobiles(ref visitor);

        public int SweepGroundItems<TVisitor>(ref TVisitor visitor) where TVisitor : struct, IRecordVisitor<Serial, Position> => _store.SweepGroundItems(ref visitor);

        public void SweepWornItems<TVisitor>(ref TVisitor visitor) where TVisitor : struct, IParentedItemVisitor<EquippedOn> => _store.SweepWornItems(ref visitor);

        public void SweepContainedItems<TVisitor>(ref TVisitor visitor) where TVisitor : struct, IParentedItemVisitor<ContainedIn> => _store.SweepContainedItems(ref visitor);

        public void SweepInputs<TVisitor>(ref TVisitor visitor) where TVisitor : struct, IRecordVisitor<Serial, MobileInputs> => _store.SweepInputs(ref visitor);

        public int MobileClocks<TVisitor>(bool timers, ref TVisitor visitor) where TVisitor : struct, IMobileClockVisitor => _store.MobileClocks(timers, ref visitor);

        public RecordList DirtyEquipment() => _store.DirtyEquipment();

        public int ActiveEntryCount => _store.ActiveEntryCount;

        public RecordList ActiveEntryRecords() => _store.ActiveEntryRecords();

        public ActiveEntryRefs ActiveEntries() => _store.ActiveEntryValues();

        public int ItemActiveCount => _store.ItemActiveCount;

        public int EffectCount => _store.EffectCount;
    }
}
