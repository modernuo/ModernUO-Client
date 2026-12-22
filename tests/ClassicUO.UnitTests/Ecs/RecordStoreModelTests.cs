// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ClassicUO.Ecs;
using Xunit;
using Flags = ClassicUO.Ecs.Flags;

namespace ClassicUO.UnitTests.Ecs
{
    using OwnRecord = ClassicUO.Ecs.Own.Record;
    using OwnStore = ClassicUO.Ecs.Own.RecordStore;

    // The own store against the library: the same random operations on both, then every record, tag, child list and query is
    // equal. Compiled in the friflo build only, where the seam (Records, RecordQueries) is the library. Changes inside a query
    // loop are not in it: the two differ there on purpose (RecordStoreTests has the own store's rule).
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

        private sealed class Pair
        {
            private readonly Friflo.Engine.ECS.EntityStore _theirs = Records.CreateStore();
            private readonly OwnStore _ours;
            private readonly RecordQueries _queries;
            private readonly List<(Record Theirs, OwnRecord Ours)> _live = new(), _dead = new();

            public Pair(bool few)
            {
                _ours = few ? new OwnStore(FEW_SLOTS, FEW_BLOCKS) : new OwnStore();
                _queries = new RecordQueries(_theirs);
            }

            /// <summary>The most seen at a comparison.</summary>
            public Reached Most { get; private set; }

            public (int Slots, int Blocks) Capacity => (_ours.SlotCapacity, _ours.BlockCapacityForTests);

            public void Run(in Op op)
            {
                if (op.Kind <= Kind.CreateEffect)
                {
                    (Record, OwnRecord) made = Create(op);
                    Assert.Equal(Records.Id(made.Item1), made.Item2.Slot);
                    _live.Add(made);

                    return;
                }

                if (_live.Count == 0)
                {
                    return;
                }

                int at = op.A % _live.Count;
                (Record theirs, OwnRecord ours) = _live[at];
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
                        data.SetSeam(theirs, op.C);
                        data.SetOwn(ours, op.C);
                        break;

                    case Kind.SetParent:
                        data = (op.B & 1) == 0 ? _equipped : _contained;
                        data.SetSeam(theirs, op.C);
                        data.SetOwn(ours, op.C);
                        break;

                    case Kind.SetThree:
                        Records.Set(theirs, new AnimationTimer { AnimDue = op.C }, new Steps { LastStepTime = (uint)op.C }, new MobileClock { IdleDue = op.C });
                        OwnStore.Set(ours, new AnimationTimer { AnimDue = op.C });
                        OwnStore.Set(ours, new Steps { LastStepTime = (uint)op.C });
                        OwnStore.Set(ours, new MobileClock { IdleDue = op.C });
                        break;

                    case Kind.Remove:
                        data.RemoveSeam(theirs);
                        data.RemoveOwn(ours);
                        break;

                    case Kind.RemoveParent:
                        data = (op.B & 1) == 0 ? _equipped : _contained;
                        data.RemoveSeam(theirs);
                        data.RemoveOwn(ours);
                        break;

                    case Kind.AddTag:
                    case Kind.RemoveTag:
                        TagKind tag = TagKind.All[op.B % TagKind.All.Length];
                        tag.ChangeSeam(theirs, op.Kind == Kind.AddTag);
                        tag.ChangeOwn(ours, op.Kind == Kind.AddTag);
                        break;

                    case Kind.Ground:
                        Records.AddTag<OnGround>(theirs);
                        OwnStore.Tag<OnGround>(ours);
                        break;

                    case Kind.WriteRef:
                        if (Records.Has<Hue>(theirs))
                        {
                            Records.Get<Hue>(theirs).Value = (ushort)op.C;
                            OwnStore.Get<Hue>(ours).Value = (ushort)op.C;
                        }

                        if (Records.Has<Steps>(theirs))
                        {
                            Records.Row(theirs).Get<Steps>().LastStepTime = (uint)op.C;
                            OwnStore.Row(ours).Get<Steps>().LastStepTime = (uint)op.C;
                        }

                        break;
                }
            }

            private static readonly DataKind _equipped = DataKind.For<EquippedOn>(), _contained = DataKind.For<ContainedIn>();

            private void Delete(int at)
            {
                (Record theirs, OwnRecord ours) = _live[at];
                Records.Delete(theirs);
                OwnStore.Delete(ours);
                _dead.Add(_live[at]);
                _live[at] = _live[^1];
                _live.RemoveAt(_live.Count - 1);
            }

            private (Record, OwnRecord) Create(in Op op)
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
                        var row = new ItemDrawRow { Graphic = graphic.Value, Bits = (byte)op.C };

                        return (Records.CreateItem(_theirs, serial, graphic, hue, position, facing, flags, data, row), _ours.CreateItem(serial, graphic, hue, position, facing, flags, data, row));

                    case Kind.CreateMobile:
                        var animation = new AnimationState { Body = (ushort)op.A };
                        var render = new MobileRenderState { Alpha = (byte)op.A };
                        var slots = new EquipmentSlots { Version = (uint)op.A };
                        var inputs = new MobileInputs { Pushes = (uint)op.A };
                        bool player = (op.B & 1) != 0;

                        return (Records.CreateMobile(_theirs, serial, graphic, hue, position, facing, flags, animation, render, slots, inputs, player),
                            _ours.CreateMobile(serial, graphic, hue, position, facing, flags, animation, render, slots, inputs, player));

                    case Kind.CreateEntry:
                        var entry = new ActiveItemEntry { Handle = op.A, Slot = op.B };

                        return (Records.Create(_theirs, entry), _ours.Create(entry));

                    case Kind.CreateEffect:
                        var effect = new EffectState { Duration = op.A };

                        return (Records.Create(_theirs, effect), _ours.Create(effect));

                    default:
                        return (Records.Create(_theirs), _ours.Create());
                }
            }

            public void Compare()
            {
                Assert.Equal(_live.Count, _ours.Count);

                foreach ((Record theirs, OwnRecord ours) in _dead)
                {
                    Assert.True(OwnStore.IsNull(ours) && OwnStore.Row(ours).IsNull);
                    Assert.NotEqual(ours, _ours.ById(ours.Slot));

                    // the library's 16-bit revision does not start over within a run
                    Assert.True(Records.IsNull(theirs));
                }

                foreach ((Record theirs, OwnRecord ours) in _live)
                {
                    Assert.False(OwnStore.IsNull(ours) || Records.IsNull(theirs));
                    Assert.Equal(ours, _ours.ById(ours.Slot));
                    Assert.Equal((Records.ComponentCount(theirs), Records.TagCount(theirs)), (OwnStore.ComponentCount(ours), OwnStore.TagCount(ours)));

                    foreach (DataKind kind in DataKind.All)
                    {
                        object expected = kind.ReadSeam(theirs), actual = kind.ReadOwn(ours);
                        Assert.True(Equals(expected, actual), $"{kind.Type.Name} of {ours}: {expected} in the library, {actual} here");
                    }

                    foreach (TagKind tag in TagKind.All)
                    {
                        Assert.True(tag.OnSeam(theirs) == tag.OnOwn(ours), $"{tag.Type.Name} of {ours}");
                    }
                }

                int children = 0;

                // the children in order, also of parents without any
                for (uint parent = 0; parent < 10; parent++)
                {
                    Assert.Equal(Records.WornBy(_theirs, parent).Select(Records.Id), _ours.WornBy(parent).Select(r => r.Slot));
                    Assert.Equal(Records.ContainedBy(_theirs, parent).Select(Records.Id), _ours.ContainedBy(parent).Select(r => r.Slot));
                    Assert.Equal(Records.WornBy(_theirs, parent).Count, _ours.WornBy(parent).Count);
                    children = Math.Max(children, Math.Max(_ours.WornBy(parent).Count, _ours.ContainedBy(parent).Count));
                }

                Visits("ground sprites", (ref VisitLog l) => _queries.GroundItemSprites(ref l), (ref VisitLog l) => _ours.GroundItemSprites(ref l));
                Visits("mobile sprites", (ref VisitLog l) => _queries.MobileSprites(ref l), (ref VisitLog l) => _ours.MobileSprites(ref l));
                Visits("mobiles", (ref VisitLog l) => Counted(ref l, _queries.SweepMobiles(ref l)), (ref VisitLog l) => Counted(ref l, _ours.SweepMobiles(ref l)));
                var ground = new VisitLog { Lines = new List<string>() };
                Most = new Reached(Math.Max(Most.Live, _live.Count), Math.Max(Most.Ground, _ours.SweepGroundItems(ref ground)), Math.Max(Most.Children, children));

                Visits("ground", (ref VisitLog l) => Counted(ref l, _queries.SweepGroundItems(ref l)), (ref VisitLog l) => Counted(ref l, _ours.SweepGroundItems(ref l)));
                Visits("worn", (ref VisitLog l) => _queries.SweepWornItems(ref l), (ref VisitLog l) => _ours.SweepWornItems(ref l));
                Visits("contained", (ref VisitLog l) => _queries.SweepContainedItems(ref l), (ref VisitLog l) => _ours.SweepContainedItems(ref l));
                Visits("inputs", (ref VisitLog l) => _queries.SweepInputs(ref l), (ref VisitLog l) => _ours.SweepInputs(ref l));
                Visits("clocks", (ref VisitLog l) => Counted(ref l, _queries.MobileClocks(true, ref l)), (ref VisitLog l) => Counted(ref l, _ours.MobileClocks(true, ref l)));
                Visits("clocks only", (ref VisitLog l) => Counted(ref l, _queries.MobileClocks(false, ref l)), (ref VisitLog l) => Counted(ref l, _ours.MobileClocks(false, ref l)));

                Assert.Equal((_queries.ActiveEntryCount, _queries.ItemActiveCount, _queries.EffectCount), (_ours.ActiveEntryCount, _ours.ItemActiveCount, _ours.EffectCount));

                List<int> dirty = new(), dirtyHere = new(), entries = new(), entriesHere = new(), slots = new(), slotsHere = new();
                foreach (Record r in _queries.DirtyEquipment()) dirty.Add(Records.Id(r));
                foreach (OwnRecord r in _ours.DirtyEquipment()) dirtyHere.Add(r.Slot);
                foreach (Record r in _queries.ActiveEntryRecords()) entries.Add(Records.Id(r));
                foreach (OwnRecord r in _ours.ActiveEntryRecords()) entriesHere.Add(r.Slot);
                foreach (ref ActiveItemEntry e in _queries.ActiveEntries()) slots.Add(e.Slot);
                foreach (ref ActiveItemEntry e in _ours.ActiveEntryValues()) slotsHere.Add(e.Slot);
                Assert.Equal(dirty.Order(), dirtyHere.Order());
                Assert.Equal(entries.Order(), entriesHere.Order());
                Assert.Equal(slots.Order(), slotsHere.Order());
            }

            private delegate void Query(ref VisitLog log);

            private static void Counted(ref VisitLog log, int visited) => Assert.Equal(log.Lines.Count, visited);

            private static void Visits(string name, Query theirs, Query ours)
            {
                var a = new VisitLog { Lines = new List<string>() };
                var b = new VisitLog { Lines = new List<string>() };
                theirs(ref a);
                ours(ref b);
                a.Lines.Sort(StringComparer.Ordinal);
                b.Lines.Sort(StringComparer.Ordinal);
                Assert.True(a.Lines.SequenceEqual(b.Lines), $"query {name}: {a.Lines.Count} visits in the library, {b.Lines.Count} here");
            }
        }

        private readonly record struct Reached(int Live, int Ground, int Children);

        // null when the stores agree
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
        public void Random_Operations_Give_What_The_Library_Gives()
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
