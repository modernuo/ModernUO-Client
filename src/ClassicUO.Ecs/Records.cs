// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
#if !CUO_OWN_RECORDS
using Friflo.Engine.ECS;
#else
using ClassicUO.Ecs.Own;
#endif

namespace ClassicUO.Ecs
{
    // The seam for record access: everything outside ClassicUO.Ecs (and WorldMirror) reaches the record store through
    // Records and RecordQueries, never through a member of the handle. The CuoRecordStore build property picks the store
    // behind it: friflo (this file's implementation, Friflo.Engine.ECS) or own (CUO_OWN_RECORDS). The names Record,
    // RecordStore and RecordSet are global usings (build/Records.props).

#if !CUO_OWN_RECORDS
    /// <summary>A component of a record.</summary>
    public interface IRecordData : IComponent { }

    /// <summary>A tag of a record.</summary>
    public interface IRecordTag : ITag { }

    /// <summary>A component that names the record's parent by serial: the store keeps parent serial -> children in step
    /// with it. Written only by <see cref="Records.Set{T}"/> and <see cref="Records.Remove{T}"/>, never through a ref.</summary>
    public interface IRecordParent : IRecordData, IIndexedComponent<uint> { }
#else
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
#endif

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

#if !CUO_OWN_RECORDS
    /// <summary>
    /// Record access. A ref or an <see cref="EcsRow"/> is valid until the next structural change of the store: a record
    /// created or deleted, a component or a tag added or removed. A call on a deleted (or default) record throws
    /// <see cref="NullReferenceException"/> unless it says otherwise.
    /// </summary>
    /// <remarks>
    /// Two spellings of the same read exist only to leave this build's costs as they were: <see cref="Get{T}"/> and
    /// <see cref="TryGet{T}"/> go through <see cref="EcsRead"/>, <see cref="GetCold{T}"/> and <see cref="TryGetCold{T}"/>
    /// through the library's own calls, each where the caller used that before. They answer alike.
    /// </remarks>
    public static class Records
    {
        /// <summary>The handle's type name, for the replay's field inventories.</summary>
        public static string HandleTypeName => typeof(Entity).FullName;

        // ---- reads

        /// <summary>The component by ref; <see cref="NullReferenceException"/> when the record has none.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ref T Get<T>(Entity record) where T : struct, IRecordData => ref EcsRead.Get<T>(record);

        /// <summary>A copy of the component; false and default when the record has none.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool TryGet<T>(Entity record, out T value) where T : struct, IRecordData => EcsRead.TryGet(record, out value);

        /// <summary><see cref="Get{T}"/>, for callers off the hot paths.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ref T GetCold<T>(Entity record) where T : struct, IRecordData => ref record.GetComponent<T>();

        /// <summary><see cref="TryGet{T}"/>, for callers off the hot paths.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool TryGetCold<T>(Entity record, out T value) where T : struct, IRecordData => record.TryGetComponent(out value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool Has<T>(Entity record) where T : struct, IRecordData => record.HasComponent<T>();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool HasTag<T>(Entity record) where T : struct, IRecordTag => record.Tags.Has<T>();

        /// <summary>One lookup for several reads of the record. A deleted record gives a row with
        /// <see cref="EcsRow.IsNull"/>; a default handle throws.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static EcsRow Row(Entity record) => EcsRead.Row(record);

        /// <summary>First prefetch stage of <see cref="Row"/>; takes any handle and never throws.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void PrefetchNode(Entity record) => EcsRead.PrefetchNode(record);

        /// <summary>Second prefetch stage: the record's components; takes any handle and never throws.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void PrefetchRow<T1, T2, T3, T4>(Entity record)
            where T1 : struct, IRecordData where T2 : struct, IRecordData where T3 : struct, IRecordData where T4 : struct, IRecordData =>
            EcsRead.PrefetchRow<T1, T2, T3, T4>(record);

        /// <inheritdoc cref="PrefetchRow{T1, T2, T3, T4}"/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void PrefetchRow<T>(Entity record) where T : struct, IRecordData => EcsRead.PrefetchRow<T>(record);

        // ---- the handle

        /// <summary>The handle is default or its record was deleted. Never throws.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsNull(Entity record) => record.IsNull;

        /// <summary>The record's id in its store: not 0 for a created record, and reused after a delete.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Id(Entity record) => record.Id;

        /// <summary>What tells two records under the same <see cref="Id"/> apart.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Generation(Entity record) => record.Revision;

        /// <summary>Both handles name the same record of one store (the store is not compared). Also true for two handles to
        /// a deleted record.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool Same(Entity a, Entity b) => a.Id == b.Id && a.Revision == b.Revision;

        /// <summary>The record now under <paramref name="id"/> (<see cref="IsNull"/> when there is none).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Entity ById(EntityStore store, int id) => store.GetEntityById(id);

        // ---- writes

        /// <summary>Adds the component or overwrites it. Overwriting is not a structural change, but inside a foreach over a query
        /// the library refuses it too.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Set<T>(Entity record, in T value) where T : struct, IRecordData => record.AddComponent(in value);

        /// <summary>Adds or overwrites three components in one structural change.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Set<T1, T2, T3>(Entity record, in T1 a, in T2 b, in T3 c)
            where T1 : struct, IRecordData where T2 : struct, IRecordData where T3 : struct, IRecordData => record.Add(in a, in b, in c);

        /// <summary>Removes the component; nothing happens when the record has none.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Remove<T>(Entity record) where T : struct, IRecordData => record.RemoveComponent<T>();

        /// <summary>Adds the tag; nothing happens when the record has it.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void AddTag<T>(Entity record) where T : struct, IRecordTag => record.AddTag<T>();

        /// <summary>Removes the tag; nothing happens when the record does not have it.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void RemoveTag<T>(Entity record) where T : struct, IRecordTag => record.RemoveTag<T>();

        /// <summary>Deletes the record: every handle to it reads as null from now on.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Delete(Entity record) => record.DeleteEntity();

        // ---- creation

        public static EntityStore CreateStore()
        {
            EcsSchema.Register();

            return new EntityStore();
        }

        /// <summary>A record without components.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Entity Create(EntityStore store) => store.CreateEntity();

        /// <summary>A record with one component (effects, active item entries).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Entity Create<T>(EntityStore store, in T value) where T : struct, IRecordData => store.CreateEntity(value);

        /// <summary>A mobile's record, tagged <see cref="MobileTag"/>, <see cref="EquipmentDirty"/> and, for the player,
        /// <see cref="PlayerTag"/>. The caller adds the timer, steps and clock (the library creates with ten components at
        /// most).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Entity CreateMobile
        (
            EntityStore store, in Serial serial, in Graphic graphic, in Hue hue, in Position position, in Facing facing, in Flags flags,
            in AnimationState animation, in MobileRenderState render, in EquipmentSlots equipment, in MobileInputs inputs, bool isPlayer
        ) =>
            store.CreateEntity
            (
                serial, graphic, hue, position, facing, flags, animation, render, equipment, inputs,
                isPlayer ? Tags.Get<MobileTag, PlayerTag, EquipmentDirty>() : Tags.Get<MobileTag, EquipmentDirty>()
            );

        /// <summary>An item's record, tagged <see cref="ItemTag"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Entity CreateItem
        (
            EntityStore store, in Serial serial, in Graphic graphic, in Hue hue, in Position position, in Facing facing, in Flags flags,
            in ItemData data, in ItemDrawRow row
        ) =>
            store.CreateEntity(serial, graphic, hue, position, facing, flags, data, row, Tags.Get<ItemTag>());

        // ---- children by parent serial

        /// <summary>The records whose <see cref="EquippedOn"/> names the serial, in the index's order (not stable across
        /// removes). Valid until one of them changes its parent or is deleted.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Entities WornBy(EntityStore store, uint parent) => store.ComponentIndex<EquippedOn, uint>()[parent];

        /// <summary><see cref="WornBy"/> for <see cref="ContainedIn"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Entities ContainedBy(EntityStore store, uint parent) => store.ComponentIndex<ContainedIn, uint>()[parent];

        // ---- inspection (the replay's completeness check, the inspector)

        public static int ComponentCount(Entity record) => record.Components.Count;

        public static int TagCount(Entity record) => record.Tags.Count;

        public static string TagsText(Entity record) => record.Tags.ToString();
    }

    /// <summary>
    /// The queries in use, one member each. Each reader keeps its own instance; a query object is made at its first use and
    /// kept, so a run allocates nothing after that. Records come in archetype order: the order of the archetypes' creation,
    /// and within one the order of arrival, except that a removal moves the last record into the hole.
    /// </summary>
    public sealed class RecordQueries
    {
        private readonly EntityStore _store;
        private ArchetypeQuery _groundSprites, _mobileSprites, _sweepMobiles, _sweepItems, _sweepWorn, _sweepContained, _sweepInputs, _clocks, _dirtyEquipment, _itemActive;
        private ArchetypeQuery<ActiveItemEntry> _activeEntries;
        private ArchetypeQuery<EffectState> _effects;

        public RecordQueries(EntityStore store)
        {
            _store = store;
        }

        private static ComponentTypes SpriteTypes()
        {
            ComponentTypes types = ComponentTypes.Get<Serial, Graphic, Hue, Position, Facing>();
            types.Add(ComponentTypes.Get<Flags>());

            return types;
        }

        /// <summary>The -ecscheck extract: items on the ground.</summary>
        public void GroundItemSprites<TVisitor>(ref TVisitor visitor) where TVisitor : struct, ISpriteRecordVisitor =>
            Sprites(_groundSprites ??= _store.Query().AllComponents(SpriteTypes()).AllTags(Tags.Get<ItemTag, OnGround>()), ref visitor);

        /// <summary>The -ecscheck extract: mobiles.</summary>
        public void MobileSprites<TVisitor>(ref TVisitor visitor) where TVisitor : struct, ISpriteRecordVisitor =>
            Sprites(_mobileSprites ??= _store.Query().AllComponents(SpriteTypes()).AllTags(Tags.Get<MobileTag>()), ref visitor);

        private static void Sprites<TVisitor>(ArchetypeQuery query, ref TVisitor visitor) where TVisitor : struct, ISpriteRecordVisitor
        {
            foreach (Archetype arch in query.Archetypes)
            {
                int n = arch.Count;

                if (n == 0)
                {
                    continue;
                }

                ReadOnlySpan<Serial> serials = arch.Components<Serial>();
                ReadOnlySpan<Graphic> graphics = arch.Components<Graphic>();
                ReadOnlySpan<Hue> hues = arch.Components<Hue>();
                ReadOnlySpan<Position> positions = arch.Components<Position>();
                ReadOnlySpan<Facing> facings = arch.Components<Facing>();
                ReadOnlySpan<Flags> flags = arch.Components<Flags>();
                bool player = arch.Tags.Has<PlayerTag>();
                visitor.Reserve(n);

                for (int i = 0; i < n; i++)
                {
                    visitor.Visit(in serials[i], in graphics[i], in hues[i], in positions[i], in facings[i], in flags[i], player);
                }
            }
        }

        /// <summary>The range sweep's mobiles (those with a clock). Returns the records visited.</summary>
        public int SweepMobiles<TVisitor>(ref TVisitor visitor) where TVisitor : struct, IRecordVisitor<Serial, Position, MobileClock>
        {
            _sweepMobiles ??= _store.Query().AllComponents(ComponentTypes.Get<Serial, Position, MobileClock>()).AllTags(Tags.Get<MobileTag>());
            int visited = 0;

            foreach (Archetype arch in _sweepMobiles.Archetypes)
            {
                int n = arch.Count;

                if (n == 0)
                {
                    continue;
                }

                ReadOnlySpan<Serial> serials = arch.Components<Serial>();
                ReadOnlySpan<Position> positions = arch.Components<Position>();
                ReadOnlySpan<MobileClock> clocks = arch.Components<MobileClock>();
                visited += n;

                for (int i = 0; i < n; i++)
                {
                    visitor.Visit(in serials[i], in positions[i], in clocks[i]);
                }
            }

            return visited;
        }

        /// <summary>The range sweep's items on the ground. Returns the records visited.</summary>
        public int SweepGroundItems<TVisitor>(ref TVisitor visitor) where TVisitor : struct, IRecordVisitor<Serial, Position>
        {
            _sweepItems ??= _store.Query().AllComponents(ComponentTypes.Get<Serial, Position>()).AllTags(Tags.Get<ItemTag, OnGround>());
            int visited = 0;

            foreach (Archetype arch in _sweepItems.Archetypes)
            {
                int n = arch.Count;

                if (n == 0)
                {
                    continue;
                }

                ReadOnlySpan<Serial> serials = arch.Components<Serial>();
                ReadOnlySpan<Position> positions = arch.Components<Position>();
                visited += n;

                for (int i = 0; i < n; i++)
                {
                    visitor.Visit(in serials[i], in positions[i]);
                }
            }

            return visited;
        }

        /// <summary>The range sweep's items with an <see cref="EquippedOn"/>.</summary>
        public void SweepWornItems<TVisitor>(ref TVisitor visitor) where TVisitor : struct, IParentedItemVisitor<EquippedOn> =>
            Parented<EquippedOn, TVisitor>(_sweepWorn ??= _store.Query().AllComponents(ComponentTypes.Get<Serial, Position, EquippedOn>()).AllTags(Tags.Get<ItemTag>()), ref visitor);

        /// <summary>The range sweep's items with a <see cref="ContainedIn"/>.</summary>
        public void SweepContainedItems<TVisitor>(ref TVisitor visitor) where TVisitor : struct, IParentedItemVisitor<ContainedIn> =>
            Parented<ContainedIn, TVisitor>(_sweepContained ??= _store.Query().AllComponents(ComponentTypes.Get<Serial, Position, ContainedIn>()).AllTags(Tags.Get<ItemTag>()), ref visitor);

        private static void Parented<TParent, TVisitor>(ArchetypeQuery query, ref TVisitor visitor)
            where TParent : struct, IRecordParent where TVisitor : struct, IParentedItemVisitor<TParent>
        {
            foreach (Archetype arch in query.Archetypes)
            {
                int n = arch.Count;

                if (n == 0)
                {
                    continue;
                }

                ReadOnlySpan<Serial> serials = arch.Components<Serial>();
                ReadOnlySpan<Position> positions = arch.Components<Position>();
                ReadOnlySpan<TParent> parents = arch.Components<TParent>();
                bool onGround = arch.Tags.Has<OnGround>();

                for (int i = 0; i < n; i++)
                {
                    visitor.Visit(in serials[i], in positions[i], in parents[i], onGround);
                }
            }
        }

        /// <summary>The world map's allies: every mobile's pushed inputs.</summary>
        public void SweepInputs<TVisitor>(ref TVisitor visitor) where TVisitor : struct, IRecordVisitor<Serial, MobileInputs>
        {
            _sweepInputs ??= _store.Query().AllComponents(ComponentTypes.Get<Serial, MobileInputs>()).AllTags(Tags.Get<MobileTag>());

            foreach (Archetype arch in _sweepInputs.Archetypes)
            {
                int n = arch.Count;

                if (n == 0)
                {
                    continue;
                }

                ReadOnlySpan<Serial> serials = arch.Components<Serial>();
                ReadOnlySpan<MobileInputs> inputs = arch.Components<MobileInputs>();

                for (int i = 0; i < n; i++)
                {
                    visitor.Visit(in serials[i], in inputs[i]);
                }
            }
        }

        /// <summary>The per-frame due scan: every mobile's clock, and its animation timer when <paramref name="timers"/> is
        /// set (else the timers are not read). Returns the records visited.</summary>
        public int MobileClocks<TVisitor>(bool timers, ref TVisitor visitor) where TVisitor : struct, IMobileClockVisitor
        {
            _clocks ??= _store.Query().AllComponents(ComponentTypes.Get<Serial, MobileClock>()).AllTags(Tags.Get<MobileTag>());
            int visited = 0;

            foreach (Archetype arch in _clocks.Archetypes)
            {
                int n = arch.Count;

                if (n == 0)
                {
                    continue;
                }

                ReadOnlySpan<MobileClock> clocks = arch.Components<MobileClock>();
                ReadOnlySpan<Serial> serials = arch.Components<Serial>();
                visited += n;

                if (timers && arch.ComponentTypes.Has<AnimationTimer>())
                {
                    ReadOnlySpan<AnimationTimer> animations = arch.Components<AnimationTimer>();

                    for (int i = 0; i < n; i++)
                    {
                        visitor.Visit(in serials[i], in clocks[i], in animations[i]);
                    }
                }
                else
                {
                    for (int i = 0; i < n; i++)
                    {
                        visitor.Visit(in serials[i], in clocks[i], in Unsafe.NullRef<AnimationTimer>());
                    }
                }
            }

            return visited;
        }

        /// <summary>The records tagged <see cref="EquipmentDirty"/>, for a foreach. The store must not change during it.</summary>
        public QueryEntities DirtyEquipment() =>
            (_dirtyEquipment ??= _store.Query().AllComponents(ComponentTypes.Get<EquipmentSlots>()).AllTags(Tags.Get<EquipmentDirty>())).Entities;

        private ArchetypeQuery<ActiveItemEntry> ActiveQuery => _activeEntries ??= _store.Query<ActiveItemEntry>();

        /// <summary>The active item entries' number.</summary>
        public int ActiveEntryCount => ActiveQuery.Count;

        /// <summary>The records with an <see cref="ActiveItemEntry"/>, for a foreach. The store must not change during it.</summary>
        public QueryEntities ActiveEntryRecords() => ActiveQuery.Entities;

        /// <summary>The active item entries by ref, for a foreach. The store must not change during it; the entries may.</summary>
        public ActiveEntryRefs ActiveEntries() => new ActiveEntryRefs(ActiveQuery);

        /// <summary>The records tagged <see cref="ItemActive"/> (the active item check).</summary>
        public int ItemActiveCount => (_itemActive ??= _store.Query().AllTags(Tags.Get<ItemActive>())).Count;

        /// <summary>The effect records (the effect check).</summary>
        public int EffectCount => (_effects ??= _store.Query<EffectState>()).Count;

        /// <summary><see cref="ActiveEntries"/>.</summary>
        public readonly ref struct ActiveEntryRefs
        {
            private readonly ArchetypeQuery<ActiveItemEntry> _query;

            internal ActiveEntryRefs(ArchetypeQuery<ActiveItemEntry> query)
            {
                _query = query;
            }

            public Enumerator GetEnumerator() => new Enumerator(_query);

            public ref struct Enumerator
            {
                private ChunkEnumerator<ActiveItemEntry> _chunks;
                private Span<ActiveItemEntry> _span;
                private int _index;

                internal Enumerator(ArchetypeQuery<ActiveItemEntry> query)
                {
                    _chunks = query.Chunks.GetEnumerator();
                    _span = default;
                    _index = -1;
                }

                public readonly ref ActiveItemEntry Current => ref _span[_index];

                public bool MoveNext()
                {
                    while (++_index >= _span.Length)
                    {
                        if (!_chunks.MoveNext())
                        {
                            return false;
                        }

                        _span = _chunks.Current.Chunk1.Span;
                        _index = -1;
                    }

                    return true;
                }

                public void Dispose() => _chunks.Dispose();
            }
        }
    }
#else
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

        /// <summary><see cref="Get{T}"/>; the name is of use in the friflo build only.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ref T GetCold<T>(Record record) where T : struct, IRecordData => ref RecordStore.Get<T>(record);

        /// <summary><see cref="TryGet{T}"/>; the name is of use in the friflo build only.</summary>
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
            in ItemData data, in ItemDrawRow row
        ) =>
            store.CreateItem(in serial, in graphic, in hue, in position, in facing, in flags, in data, in row);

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
#endif
}
