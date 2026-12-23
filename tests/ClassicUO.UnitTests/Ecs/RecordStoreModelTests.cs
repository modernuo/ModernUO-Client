// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using ClassicUO.Ecs;
using Xunit;
using Flags = ClassicUO.Ecs.Flags;

namespace ClassicUO.UnitTests.Ecs
{
    using RecordStore = ClassicUO.Ecs.Own.RecordStore;

    // The store against a plain model of it (dictionaries and lists, one class per record): the same random operations on
    // both, then every record, tag, child list and query is equal. The store is reached through Records and RecordQueries.
    // Changes inside a query loop are not in it: the store refuses them, RecordStoreTests has the rule.
    public class RecordStoreModelTests
    {
        private const int RUNS = 200, OPERATIONS = 2000, CHECK_EVERY = 500;

        // The seeds above RUNS build large worlds: past the first 1,024 slots and 64 mobile blocks, with more than 1,024 items
        // on the ground and many children per parent. The odd seeds below keep small worlds but start from FEW_SLOTS and
        // FEW_BLOCKS, so that they cross every growth from there on.
        private const int LARGE_RUNS = 6, LARGE_OPERATIONS = 10000, LARGE_CHECK_EVERY = 5000, FEW_SLOTS = 2, FEW_BLOCKS = 1;

        private enum Kind
        {
            Create, CreateItem, CreateMobile, CreateEntry, CreateEffect, Delete, Set, SetParent, SetThree, Remove, RemoveParent, AddTag, RemoveTag, WriteRef, DeleteMany, Ground
        }

        private readonly record struct Op(Kind Kind, int A, int B, int C);

        // how often each operation comes, in Kind's order
        private static readonly int[] _weights = { 4, 14, 6, 3, 3, 14, 30, 16, 2, 14, 6, 20, 16, 6, 1, 0 };
        private static readonly int[] _largeWeights = { 1, 45, 8, 1, 1, 8, 10, 16, 1, 4, 4, 4, 2, 3, 0, 90 };

        private static List<Op> Generate(int seed)
        {
            var random = new Random(seed);
            var kinds = (seed > RUNS ? _largeWeights : _weights).SelectMany((w, i) => Enumerable.Repeat((Kind)i, w)).ToArray();

            return Enumerable.Range(0, seed > RUNS ? LARGE_OPERATIONS : OPERATIONS).Select(_ => new Op(kinds[random.Next(kinds.Length)], random.Next(), random.Next(), random.Next(1 << 20))).ToList();
        }

        /// <summary>What a record holds, by type. A value stays when its component is removed: only the draw row can still show
        /// it (<see cref="ReadRow"/>).</summary>
        private sealed class ModelRecord
        {
            public int Id;
            public readonly Dictionary<Type, object> Values = new();
            public readonly HashSet<Type> Present = new(), Tags = new();

            public bool Has<T>() => Present.Contains(typeof(T));

            public bool Tagged<T>() => Tags.Contains(typeof(T));

            public T Value<T>() where T : struct => Values.TryGetValue(typeof(T), out object value) ? (T)value : default;

            /// <summary>The component, boxed; null when the record has none.</summary>
            public object Read(Type type) => !Present.Contains(type) ? null : type == typeof(ItemDrawRow) ? ReadRow() : Values[type];

            /// <summary>Adds or overwrites a component that is no parent link.</summary>
            public void Set(object value)
            {
                Present.Add(value.GetType());

                if (value is ItemDrawRow row)
                {
                    WriteRow(row);
                }
                else
                {
                    Values[value.GetType()] = value;
                }
            }

            // the draw row is no copy: it shows the record's other values, also of components the record does not have
            private ItemDrawRow ReadRow()
            {
                Position position = Value<Position>();
                ItemData data = Value<ItemData>();

                return new ItemDrawRow
                {
                    Graphic = Value<Graphic>().Value, Hue = Value<Hue>().Value, X = position.X, Y = position.Y, Z = position.Z,
                    Flags = Value<Flags>().Value, Amount = data.Amount, Layer = data.Layer
                };
            }

            private void WriteRow(in ItemDrawRow row)
            {
                Values[typeof(Graphic)] = new Graphic { Value = row.Graphic };
                Values[typeof(Hue)] = new Hue { Value = row.Hue };
                Values[typeof(Position)] = new Position { X = row.X, Y = row.Y, Z = row.Z };
                Values[typeof(Flags)] = new Flags { Value = row.Flags };
                Values[typeof(ItemData)] = new ItemData { Stamp = Value<ItemData>().Stamp, Amount = row.Amount, Layer = row.Layer };
            }
        }

        /// <summary>The children of each parent by one kind of link, in the store's order: a new child is the last one; the last
        /// one takes the place of a removed one, but where a power of two is left the later ones move up.</summary>
        private sealed class ModelChildren
        {
            private readonly Dictionary<uint, List<ModelRecord>> _of = new();

            public IReadOnlyList<ModelRecord> this[uint parent] => _of.TryGetValue(parent, out List<ModelRecord> children) ? children : Array.Empty<ModelRecord>();

            public void Add(uint parent, ModelRecord child)
            {
                if (!_of.TryGetValue(parent, out List<ModelRecord> children))
                {
                    _of.Add(parent, children = new List<ModelRecord>());
                }

                children.Add(child);
            }

            public void Remove(uint parent, ModelRecord child)
            {
                List<ModelRecord> children = _of[parent];
                int at = children.IndexOf(child), left = children.Count - 1;

                if (left is 1 or 2 or 4 or 8 or 16 or 32 or 64 or 128 or 256 or 512 or 1024 or 2048)
                {
                    children.RemoveAt(at);
                }
                else
                {
                    children[at] = children[left];
                    children.RemoveAt(left);
                }
            }
        }

        private sealed class ModelStore
        {
            private readonly Stack<int> _free = new();
            private int _lastId;

            public readonly List<ModelRecord> Live = new();
            public readonly ModelChildren Worn = new(), Contained = new();

            public ModelRecord Create(params object[] values)
            {
                var record = new ModelRecord { Id = _free.TryPop(out int id) ? id : ++_lastId };
                Live.Add(record);

                foreach (object value in values)
                {
                    record.Set(value);
                }

                return record;
            }

            public void Set(ModelRecord record, object value)
            {
                if (value is IRecordParent link)
                {
                    ModelChildren children = value is EquippedOn ? Worn : Contained;
                    object old = record.Read(value.GetType());

                    if (old == null || ((IRecordParent)old).GetIndexedValue() != link.GetIndexedValue())
                    {
                        Remove(record, value.GetType());
                        children.Add(link.GetIndexedValue(), record);
                    }
                }

                record.Set(value);
            }

            public void Remove(ModelRecord record, Type type)
            {
                if (record.Read(type) is IRecordParent link)
                {
                    (link is EquippedOn ? Worn : Contained).Remove(link.GetIndexedValue(), record);
                }

                record.Present.Remove(type);
            }

            public void Delete(ModelRecord record)
            {
                Remove(record, typeof(EquippedOn));
                Remove(record, typeof(ContainedIn));
                Live.Remove(record);
                _free.Push(record.Id);
            }

            private IEnumerable<ModelRecord> Items => Live.Where(r => r.Tagged<ItemTag>() && r.Has<Serial>() && r.Has<Position>());

            private IEnumerable<ModelRecord> Mobiles => Live.Where(r => r.Tagged<MobileTag>() && r.Has<Serial>());

            public void GroundItemSprites(ref VisitLog log) => Sprites(Live.Where(r => r.Tagged<ItemTag>() && r.Tagged<OnGround>()), ref log);

            public void MobileSprites(ref VisitLog log) => Sprites(Live.Where(r => r.Tagged<MobileTag>()), ref log);

            private static void Sprites(IEnumerable<ModelRecord> records, ref VisitLog log)
            {
                foreach (ModelRecord r in records.Where(r => r.Has<Serial>() && r.Has<Graphic>() && r.Has<Hue>() && r.Has<Position>() && r.Has<Facing>() && r.Has<Flags>()))
                {
                    log.Visit(r.Value<Serial>(), r.Value<Graphic>(), r.Value<Hue>(), r.Value<Position>(), r.Value<Facing>(), r.Value<Flags>(), r.Tagged<PlayerTag>());
                }
            }

            public void SweepMobiles(ref VisitLog log)
            {
                foreach (ModelRecord r in Mobiles.Where(r => r.Has<Position>() && r.Has<MobileClock>()))
                {
                    log.Visit(r.Value<Serial>(), r.Value<Position>(), r.Value<MobileClock>());
                }
            }

            public void SweepGroundItems(ref VisitLog log)
            {
                foreach (ModelRecord r in Items.Where(r => r.Tagged<OnGround>()))
                {
                    log.Visit(r.Value<Serial>(), r.Value<Position>());
                }
            }

            public void SweepWornItems(ref VisitLog log)
            {
                foreach (ModelRecord r in Items.Where(r => r.Has<EquippedOn>()))
                {
                    log.Visit(r.Value<Serial>(), r.Value<Position>(), r.Value<EquippedOn>(), r.Tagged<OnGround>());
                }
            }

            public void SweepContainedItems(ref VisitLog log)
            {
                foreach (ModelRecord r in Items.Where(r => r.Has<ContainedIn>()))
                {
                    log.Visit(r.Value<Serial>(), r.Value<Position>(), r.Value<ContainedIn>(), r.Tagged<OnGround>());
                }
            }

            public void SweepInputs(ref VisitLog log)
            {
                foreach (ModelRecord r in Mobiles.Where(r => r.Has<MobileInputs>()))
                {
                    log.Visit(r.Value<Serial>(), r.Value<MobileInputs>());
                }
            }

            public void MobileClocks(bool timers, ref VisitLog log)
            {
                foreach (ModelRecord r in Mobiles.Where(r => r.Has<MobileClock>()))
                {
                    AnimationTimer timer = r.Value<AnimationTimer>();
                    log.Visit(r.Value<Serial>(), r.Value<MobileClock>(), in timers && r.Has<AnimationTimer>() ? ref timer : ref Unsafe.NullRef<AnimationTimer>());
                }
            }
        }

        private sealed class Pair
        {
            private readonly ModelStore _model = new ModelStore();
            private readonly RecordStore _store;
            private readonly RecordQueries _queries;
            private readonly List<(ModelRecord Model, Record Record)> _live = new();
            private readonly List<Record> _dead = new();

            public Pair(bool few)
            {
                _store = few ? new RecordStore(FEW_SLOTS, FEW_BLOCKS) : new RecordStore();
                _queries = new RecordQueries(_store);
            }

            /// <summary>The most seen at a comparison.</summary>
            public Reached Most { get; private set; }

            public (int Slots, int Blocks) Capacity => (_store.SlotCapacity, _store.BlockCapacityForTests);

            public void Run(in Op op)
            {
                if (op.Kind <= Kind.CreateEffect)
                {
                    (ModelRecord Model, Record Record) made = Create(op);
                    Assert.Equal(made.Model.Id, Records.Id(made.Record));
                    _live.Add(made);

                    return;
                }

                if (_live.Count == 0)
                {
                    return;
                }

                int at = op.A % _live.Count;
                (ModelRecord model, Record record) = _live[at];
                DataKind data = DataKind.All[op.B % DataKind.All.Length];

                switch (op.Kind)
                {
                    case Kind.Delete:
                        Delete(at);
                        break;

                    case Kind.DeleteMany:
                        for (int n = _live.Count / 2; n > 0; n--)
                        {
                            Delete((op.A + n * 7) % _live.Count);
                        }

                        break;

                    case Kind.Set:
                        _model.Set(model, data.Make(op.C));
                        data.Set(record, op.C);
                        break;

                    case Kind.SetParent:
                        data = (op.B & 1) == 0 ? _equipped : _contained;
                        _model.Set(model, data.Make(op.C));
                        data.Set(record, op.C);
                        break;

                    case Kind.SetThree:
                        var timer = new AnimationTimer { AnimDue = op.C };
                        var steps = new Steps { LastStepTime = (uint)op.C };
                        var clock = new MobileClock { IdleDue = op.C };
                        _model.Set(model, timer);
                        _model.Set(model, steps);
                        _model.Set(model, clock);
                        Records.Set(record, timer, steps, clock);
                        break;

                    case Kind.Remove:
                        _model.Remove(model, data.Type);
                        data.Remove(record);
                        break;

                    case Kind.RemoveParent:
                        data = (op.B & 1) == 0 ? _equipped : _contained;
                        _model.Remove(model, data.Type);
                        data.Remove(record);
                        break;

                    case Kind.AddTag:
                    case Kind.RemoveTag:
                        TagKind tag = TagKind.All[op.B % TagKind.All.Length];
                        _ = op.Kind == Kind.AddTag ? model.Tags.Add(tag.Type) : model.Tags.Remove(tag.Type);
                        tag.Change(record, op.Kind == Kind.AddTag);
                        break;

                    case Kind.Ground:
                        model.Tags.Add(typeof(OnGround));
                        Records.AddTag<OnGround>(record);
                        break;

                    case Kind.WriteRef:
                        if (model.Has<Hue>())
                        {
                            model.Set(new Hue { Value = (ushort)op.C });
                            Records.Get<Hue>(record).Value = (ushort)op.C;
                        }

                        if (model.Has<Steps>())
                        {
                            model.Set(model.Value<Steps>() with { LastStepTime = (uint)op.C });
                            Records.Row(record).Get<Steps>().LastStepTime = (uint)op.C;
                        }

                        break;
                }
            }

            private static readonly DataKind _equipped = DataKind.For<EquippedOn>(), _contained = DataKind.For<ContainedIn>();

            private void Delete(int at)
            {
                (ModelRecord model, Record record) = _live[at];
                _model.Delete(model);
                Records.Delete(record);
                _dead.Add(record);
                _live[at] = _live[^1];
                _live.RemoveAt(_live.Count - 1);
            }

            private (ModelRecord, Record) Create(in Op op)
            {
                var serial = new Serial { Value = (uint)op.C };
                var graphic = new Graphic { Value = (ushort)op.A };
                var hue = new Hue { Value = (ushort)op.B };
                var position = new Position { X = (ushort)op.B, Y = (ushort)op.A, Z = (sbyte)op.C };
                var facing = new Facing { Value = (byte)op.A };
                var flags = new Flags { Value = (byte)op.B };

                switch (op.Kind)
                {
                    case Kind.CreateItem:
                        var data = new ItemData { Stamp = (ulong)op.A, Amount = (ushort)op.B, Layer = (byte)op.C };

                        // the draw row is made from the other values
                        ModelRecord item = _model.Create(serial, graphic, hue, position, facing, flags, data);
                        item.Present.Add(typeof(ItemDrawRow));
                        item.Tags.Add(typeof(ItemTag));

                        return (item, Records.CreateItem(_store, serial, graphic, hue, position, facing, flags, data));

                    case Kind.CreateMobile:
                        var animation = new AnimationState { Body = (ushort)op.A };
                        var render = new MobileRenderState { Alpha = (byte)op.A };
                        var slots = new EquipmentSlots { Version = (uint)op.A };
                        var inputs = new MobileInputs { Pushes = (uint)op.A };
                        bool player = (op.B & 1) != 0;
                        ModelRecord mobile = _model.Create(serial, graphic, hue, position, facing, flags, animation, render, slots, inputs);
                        mobile.Tags.UnionWith(player ? new[] { typeof(MobileTag), typeof(EquipmentDirty), typeof(PlayerTag) } : new[] { typeof(MobileTag), typeof(EquipmentDirty) });

                        return (mobile, Records.CreateMobile(_store, serial, graphic, hue, position, facing, flags, animation, render, slots, inputs, player));

                    case Kind.CreateEntry:
                        var entry = new ActiveItemEntry { Handle = op.A, Slot = op.B };

                        return (_model.Create(entry), Records.Create(_store, entry));

                    case Kind.CreateEffect:
                        var effect = new EffectState { Duration = op.A };

                        return (_model.Create(effect), Records.Create(_store, effect));

                    default:
                        return (_model.Create(), Records.Create(_store));
                }
            }

            public void Compare()
            {
                Assert.Equal(_live.Count, _store.Count);

                foreach (Record record in _dead)
                {
                    Assert.True(Records.IsNull(record) && Records.Row(record).IsNull);
                    Assert.NotEqual(record, Records.ById(_store, Records.Id(record)));
                }

                foreach ((ModelRecord model, Record record) in _live)
                {
                    Assert.False(Records.IsNull(record));
                    Assert.Equal(record, Records.ById(_store, model.Id));
                    Assert.Equal((model.Present.Count, model.Tags.Count), (Records.ComponentCount(record), Records.TagCount(record)));

                    foreach (DataKind kind in DataKind.All)
                    {
                        object expected = model.Read(kind.Type) is { } value ? kind.Key(value) : null, actual = kind.Read(record);
                        Assert.True(Equals(expected, actual), $"{kind.Type.Name} of {record}: {expected} in the model, {actual} in the store");
                    }

                    foreach (TagKind tag in TagKind.All)
                    {
                        Assert.True(model.Tags.Contains(tag.Type) == tag.On(record), $"{tag.Type.Name} of {record}");
                    }
                }

                int children = 0;

                // the children in order, also of parents without any
                for (uint parent = 0; parent < 10; parent++)
                {
                    RecordSet worn = Records.WornBy(_store, parent), contained = Records.ContainedBy(_store, parent);
                    Assert.Equal(_model.Worn[parent].Select(r => r.Id), worn.Select(Records.Id));
                    Assert.Equal(_model.Contained[parent].Select(r => r.Id), contained.Select(Records.Id));
                    Assert.Equal((_model.Worn[parent].Count, _model.Contained[parent].Count), (worn.Count, contained.Count));
                    children = Math.Max(children, Math.Max(worn.Count, contained.Count));
                }

                Visits("ground sprites", _model.GroundItemSprites, (ref VisitLog l) => _queries.GroundItemSprites(ref l));
                Visits("mobile sprites", _model.MobileSprites, (ref VisitLog l) => _queries.MobileSprites(ref l));
                Visits("mobiles", _model.SweepMobiles, (ref VisitLog l) => Counted(ref l, _queries.SweepMobiles(ref l)));
                int ground = Visits("ground", _model.SweepGroundItems, (ref VisitLog l) => Counted(ref l, _queries.SweepGroundItems(ref l)));
                Most = new Reached(Math.Max(Most.Live, _live.Count), Math.Max(Most.Ground, ground), Math.Max(Most.Children, children));
                Visits("worn", _model.SweepWornItems, (ref VisitLog l) => _queries.SweepWornItems(ref l));
                Visits("contained", _model.SweepContainedItems, (ref VisitLog l) => _queries.SweepContainedItems(ref l));
                Visits("inputs", _model.SweepInputs, (ref VisitLog l) => _queries.SweepInputs(ref l));
                Visits("clocks", (ref VisitLog l) => _model.MobileClocks(true, ref l), (ref VisitLog l) => Counted(ref l, _queries.MobileClocks(true, ref l)));
                Visits("clocks only", (ref VisitLog l) => _model.MobileClocks(false, ref l), (ref VisitLog l) => Counted(ref l, _queries.MobileClocks(false, ref l)));

                Assert.Equal((_model.Live.Count(r => r.Has<ActiveItemEntry>()), _model.Live.Count(r => r.Tagged<ItemActive>()), _model.Live.Count(r => r.Has<EffectState>())),
                    (_queries.ActiveEntryCount, _queries.ItemActiveCount, _queries.EffectCount));

                List<int> dirty = new(), entries = new(), slots = new();
                foreach (Record r in _queries.DirtyEquipment()) dirty.Add(Records.Id(r));
                foreach (Record r in _queries.ActiveEntryRecords()) entries.Add(Records.Id(r));
                foreach (ref ActiveItemEntry e in _queries.ActiveEntries()) slots.Add(e.Slot);
                Assert.Equal(_model.Live.Where(r => r.Has<EquipmentSlots>() && r.Tagged<EquipmentDirty>()).Select(r => r.Id).Order(), dirty.Order());
                Assert.Equal(_model.Live.Where(r => r.Has<ActiveItemEntry>()).Select(r => r.Id).Order(), entries.Order());
                Assert.Equal(_model.Live.Where(r => r.Has<ActiveItemEntry>()).Select(r => r.Value<ActiveItemEntry>().Slot).Order(), slots.Order());
            }

            private delegate void Query(ref VisitLog log);

            private static void Counted(ref VisitLog log, int visited) => Assert.Equal(log.Lines.Count, visited);

            // returns the number of visits
            private static int Visits(string name, Query model, Query store)
            {
                var a = new VisitLog { Lines = new List<string>() };
                var b = new VisitLog { Lines = new List<string>() };
                model(ref a);
                store(ref b);
                a.Lines.Sort(StringComparer.Ordinal);
                b.Lines.Sort(StringComparer.Ordinal);
                Assert.True(a.Lines.SequenceEqual(b.Lines), $"query {name}: {a.Lines.Count} visits in the model, {b.Lines.Count} in the store");

                return b.Lines.Count;
            }
        }

        private readonly record struct Reached(int Live, int Ground, int Children);

        // null when the store and the model agree
        private static Exception Try(List<Op> ops, int seed) => Try(ops, seed, out _);

        private static Exception Try(List<Op> ops, int seed, out Pair pair)
        {
            int checkEvery = seed > RUNS ? LARGE_CHECK_EVERY : CHECK_EVERY;
            pair = new Pair(seed <= RUNS && (seed & 1) != 0);

            try
            {
                for (int i = 0; i < ops.Count; i++)
                {
                    pair.Run(ops[i]);

                    if ((i + 1) % checkEvery == 0)
                    {
                        pair.Compare();
                    }
                }

                pair.Compare();

                return null;
            }
            catch (Exception e)
            {
                return e;
            }
        }

        // Leaves out every piece that is not needed for a failure, from halves down to single operations; the single ones again
        // until none can go. Any failure counts, so the last one may be another than the first: Check prints both.
        private static List<Op> Shrink(List<Op> ops, Func<List<Op>, bool> fails)
        {
            for (int piece = Math.Max(1, ops.Count / 2); ; piece = Math.Max(1, piece / 2))
            {
                int before = ops.Count;

                for (int at = 0; at < ops.Count;)
                {
                    List<Op> less = ops.Take(at).Concat(ops.Skip(at + piece)).ToList();

                    if (fails(less))
                    {
                        ops = less;
                    }
                    else
                    {
                        at += piece;
                    }
                }

                if (piece == 1 && ops.Count == before)
                {
                    return ops;
                }
            }
        }

        private static Pair Check(int seed)
        {
            List<Op> ops = Generate(seed);
            Exception failure = Try(ops, seed, out Pair pair);

            if (failure == null)
            {
                return pair;
            }

            List<Op> few = Shrink(ops, o => Try(o, seed) != null);
            var text = new StringBuilder($"seed {seed}: {failure.Message}\n{few.Count} operations are enough: {Try(few, seed)?.Message}\n");

            foreach (Op op in few)
            {
                string what = op.Kind switch
                {
                    Kind.Set or Kind.Remove => DataKind.All[op.B % DataKind.All.Length].Type.Name,
                    Kind.SetParent or Kind.RemoveParent => (op.B & 1) == 0 ? nameof(EquippedOn) : nameof(ContainedIn),
                    Kind.AddTag or Kind.RemoveTag => TagKind.All[op.B % TagKind.All.Length].Type.Name,
                    _ => ""
                };
                text.AppendLine($"  {op.Kind} {what} ({op.A}, {op.B}, {op.C})");
            }

            Assert.Fail(text.ToString());

            return pair;
        }

        [Fact]
        public void Random_Operations_Give_What_The_Model_Gives()
        {
            // CUO_RECORD_MODEL_SEED: one seed of a failure
            if (int.TryParse(Environment.GetEnvironmentVariable("CUO_RECORD_MODEL_SEED"), out int one))
            {
                Check(one);

                return;
            }

            for (int seed = 1; seed <= RUNS; seed++)
            {
                Pair pair = Check(seed);

                // the arrays grew at least three times
                Assert.True((seed & 1) == 0 || pair.Capacity.Slots >= FEW_SLOTS * 8 && pair.Capacity.Blocks >= FEW_BLOCKS * 8, $"seed {seed}: {pair.Capacity}");
            }

            for (int seed = RUNS + 1; seed <= RUNS + LARGE_RUNS; seed++)
            {
                Pair pair = Check(seed);
                Assert.True(pair.Most is { Live: >= 1500, Ground: > 1024, Children: >= 17 } && pair.Capacity is { Slots: > 1024, Blocks: > 64 },
                    $"seed {seed} stays too small: {pair.Most}, {pair.Capacity}");
            }
        }

        [Fact]
        public void A_Failure_Shrinks_To_The_Operations_That_Matter()
        {
            List<Op> ops = Generate(1);
            List<Op> few = Shrink(ops, o => o.Any(x => x.Kind == Kind.SetThree) && o.Any(x => x.Kind == Kind.DeleteMany));
            Assert.Equal(new[] { Kind.SetThree, Kind.DeleteMany }.Order(), few.Select(x => x.Kind).Order());

            // one that can only go after a later one went: a single pass would keep it
            List<Op> last = Shrink(ops.Take(3).ToList(), o => o.Count == 3 || o.SequenceEqual(ops.Take(2)) || o.SequenceEqual(new[] { ops[1] }));
            Assert.Equal(new[] { ops[1] }, last);
        }
    }
}
