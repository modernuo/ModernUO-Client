// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Linq;
using ClassicUO.Ecs;
using ClassicUO.Ecs.Own;
using Flags = ClassicUO.Ecs.Flags;

namespace ClassicUO.UnitTests.Ecs
{
    // Every component and tag type for the record store's tests: a value from a seed, and what identifies a value. Own is the
    // own store, Seam the store of this build behind Records (the library in the friflo build).
    internal abstract class DataKind
    {
        public abstract Type Type { get; }
        public abstract void SetOwn(ClassicUO.Ecs.Own.Record record, int seed);
        public abstract void RemoveOwn(ClassicUO.Ecs.Own.Record record);

        /// <summary>The value's identity; null when the record has none. Reads it on every path and checks that they agree.</summary>
        public abstract object ReadOwn(ClassicUO.Ecs.Own.Record record);

        public abstract object Expected(int seed);
        public abstract void SetSeam(Record record, int seed);
        public abstract void RemoveSeam(Record record);
        public abstract object ReadSeam(Record record);

        /// <summary>The whole component, boxed; null when the record has none.</summary>
        public abstract object SeamValue(Record record);

        public static readonly DataKind[] All =
        {
            Of(s => new Serial { Value = (uint)s }, v => v.Value),
            Of(s => new Graphic { Value = (ushort)s }, v => v.Value),
            Of(s => new Hue { Value = (ushort)s }, v => v.Value),
            Of(s => new Position { X = (ushort)s, Y = (ushort)(s >> 3), Z = (sbyte)s }, v => (v.X, v.Y, v.Z)),
            Of(s => new Facing { Value = (byte)s }, v => v.Value),
            Of(s => new Flags { Value = (byte)s }, v => v.Value),
            Of(s => new ItemData { Stamp = (ulong)s << 20, Amount = (ushort)s, Layer = (byte)s }, v => (v.Stamp, v.Amount, v.Layer)),
            Of(s => new ItemDrawRow { Graphic = (ushort)s, Hue = (ushort)(s >> 1), X = (ushort)(s >> 2), Y = (ushort)(s >> 3), Amount = (ushort)(s >> 4), Z = (sbyte)s, Flags = (byte)(s >> 1), Layer = (byte)(s >> 2) },
                v => (v.Graphic, v.Hue, v.X, v.Y, v.Amount, (v.Z, v.Flags, v.Layer))),
            // few parents, so that they have several children
            Of(s => new EquippedOn { Parent = (uint)s % 9, Layer = (byte)(s >> 8) }, v => (v.Parent, v.Layer)),
            Of(s => new ContainedIn { Parent = (uint)s % 7 }, v => v.Parent),
            Of(s => new EntityName { Value = "name " + s }, v => v.Value),
            Of(s => new Vitals { Hits = (ushort)s, HitsMax = 2, Stamina = 3, StaminaMax = 4, Mana = 5, ManaMax = (ushort)(s >> 1) }, v => (v.Hits, v.HitsMax, v.Stamina, v.StaminaMax, v.Mana, v.ManaMax)),
            Of(s => new MobileNotoriety { Value = (byte)s }, v => v.Value),
            Of(s => new ItemPrice { Value = (uint)s }, v => v.Value),
            Of(s => new ItemTraits { LightId = (byte)s, Bits = (ItemTraitBits)(s & 3) }, v => (v.LightId, v.Bits)),
            Of(s => new MobileTraits { Race = (byte)s, SpeedMode = (byte)(s >> 1), Bits = (MobileTraitBits)(s & 7) }, v => (v.Race, v.SpeedMode, v.Bits)),
            Of(s => new SpellbookContent { Spells = (ulong)s << 30 }, v => v.Spells),
            Of(s => new ItemOffset { X = s, Y = 2, Z = -s }, v => (v.X, v.Y, v.Z)),
            Of(s =>
            {
                var steps = new BoatSteps { Head = 1, Count = (byte)s, LastStepTime = (uint)s, Passengers = new BoatPassenger[1 + s % 3], PassengerCount = s % 3 };
                steps.Ring[BoatSteps.CAPACITY - 1].X = (ushort)s;

                return steps;
            }, v => (v.Head, v.Count, v.LastStepTime, v.Passengers.Length, v.PassengerCount, v.Ring[BoatSteps.CAPACITY - 1].X)),
            Of(s => new AnimationState { Flags = (AnimStateFlags)s, Body = (ushort)s, Dir = 3, NextFrameTime = (uint)s }, v => (v.Flags, v.Body, v.Dir, v.NextFrameTime)),
            Of(s => new MobileInputs { Flags = (AnimStateFlags)s, Body = (ushort)s, Pushes = (uint)s }, v => (v.Flags, v.Body, v.Pushes)),
            Of(s => new MobileClock { AnimDue = s, IdleDue = -s, Flags = (MobileClockFlags)(s & 3) }, v => (v.AnimDue, v.IdleDue, v.Flags)),
            Of(s => new AnimationTimer { Frame = (byte)s, RepeatMode = (ushort)s, AnimDue = s, IdleDue = -s, UsedLayer = (s & 1) != 0 }, v => (v.Frame, v.RepeatMode, v.AnimDue, v.IdleDue, v.UsedLayer)),
            Of(s =>
            {
                var steps = new Steps { Count = (byte)s, LastStepTime = (uint)s, OffsetZ = s };
                steps.Ring[Steps.CAPACITY - 1].Y = s;
                steps.Cadence.HeldUntil = (uint)s;

                return steps;
            }, v => (v.Count, v.LastStepTime, v.OffsetZ, v.Ring[Steps.CAPACITY - 1].Y, v.Cadence.HeldUntil)),
            Of(s => new MobileRenderState { OverrideHue = (ushort)s, Alpha = (byte)s, OffsetY = (short)s }, v => (v.OverrideHue, v.Alpha, v.OffsetY)),
            Of(s =>
            {
                var slots = new EquipmentSlots { Count = (byte)s, MountItem = (uint)s, Version = (uint)s };
                slots.Worn.Serials[0] = (uint)s;
                slots.Slots[EquipmentSlots.MAX - 1].Item = (uint)s;

                return slots;
            }, v => (v.Count, v.MountItem, v.Version, v.Worn.Serials[0], v.Slots[EquipmentSlots.MAX - 1].Item)),
            Of(s => new ActiveItemEntry { Handle = s, Serial = (uint)s, Slot = s >> 1 }, v => (v.Handle, v.Serial, v.Slot)),
            Of(s => new EffectState { Kind = (byte)(s & 3), Graphic = (ushort)s, Duration = s, MoveTime = (uint)s }, v => (v.Kind, v.Graphic, v.Duration, v.MoveTime)),
        };

        public static DataKind For<T>() => All.Single(k => k.Type == typeof(T));

        private static DataKind Of<T>(Func<int, T> make, Func<T, object> key) where T : struct, IRecordData, IStoredData => new Typed<T>(make, key);

        private sealed class Typed<T> : DataKind where T : struct, IRecordData, IStoredData
        {
            private readonly Func<int, T> _make;
            private readonly Func<T, object> _key;

            public Typed(Func<int, T> make, Func<T, object> key)
            {
                _make = make;
                _key = key;
            }

            public override Type Type => typeof(T);

            public override void SetOwn(ClassicUO.Ecs.Own.Record record, int seed) => ClassicUO.Ecs.Own.RecordStore.Set(record, _make(seed));

            public override void RemoveOwn(ClassicUO.Ecs.Own.Record record) => ClassicUO.Ecs.Own.RecordStore.Remove<T>(record);

            public override object ReadOwn(ClassicUO.Ecs.Own.Record record)
            {
                ClassicUO.Ecs.Own.EcsRow row = ClassicUO.Ecs.Own.RecordStore.Row(record);
                bool has = ClassicUO.Ecs.Own.RecordStore.Has<T>(record);
                Xunit.Assert.Equal(has, ClassicUO.Ecs.Own.RecordStore.TryGet(record, out T copy));
                Xunit.Assert.Equal(has, row.Has<T>());
                Xunit.Assert.Equal(has, row.TryGet(out T rowCopy));

                if (!has)
                {
                    return null;
                }

                object value = _key(ClassicUO.Ecs.Own.RecordStore.Get<T>(record));
                Xunit.Assert.Equal(value, _key(copy));
                Xunit.Assert.Equal(value, _key(rowCopy));
                Xunit.Assert.Equal(value, _key(row.Get<T>()));

                return value;
            }

            public override object Expected(int seed) => _key(_make(seed));

            public override void SetSeam(Record record, int seed) => Records.Set(record, _make(seed));

            public override void RemoveSeam(Record record) => Records.Remove<T>(record);

            public override object ReadSeam(Record record) => Records.TryGetCold(record, out T value) ? _key(value) : null;

            public override object SeamValue(Record record) => Records.TryGetCold(record, out T value) ? value : null;
        }
    }

    internal abstract class TagKind
    {
        public abstract Type Type { get; }
        public abstract void ChangeOwn(ClassicUO.Ecs.Own.Record record, bool add);
        public abstract bool OnOwn(ClassicUO.Ecs.Own.Record record);
        public abstract void ChangeSeam(Record record, bool add);
        public abstract bool OnSeam(Record record);

        public static readonly TagKind[] All =
        {
            new Typed<MobileTag>(), new Typed<ItemTag>(), new Typed<PlayerTag>(), new Typed<OnGround>(), new Typed<MultiTag>(),
            new Typed<EquipmentDirty>(), new Typed<ItemActive>(),
        };

        private sealed class Typed<T> : TagKind where T : struct, IRecordTag, IStoredTag
        {
            public override Type Type => typeof(T);

            public override void ChangeOwn(ClassicUO.Ecs.Own.Record record, bool add)
            {
                if (add)
                {
                    ClassicUO.Ecs.Own.RecordStore.Tag<T>(record);
                }
                else
                {
                    ClassicUO.Ecs.Own.RecordStore.Untag<T>(record);
                }
            }

            public override bool OnOwn(ClassicUO.Ecs.Own.Record record)
            {
                bool on = ClassicUO.Ecs.Own.RecordStore.Tagged<T>(record);
                Xunit.Assert.Equal(on, ClassicUO.Ecs.Own.RecordStore.Row(record).HasTag<T>());

                return on;
            }

            public override void ChangeSeam(Record record, bool add)
            {
                if (add)
                {
                    Records.AddTag<T>(record);
                }
                else
                {
                    Records.RemoveTag<T>(record);
                }
            }

            public override bool OnSeam(Record record) => Records.HasTag<T>(record);
        }
    }

    // The visitor queries' results as text, one line per visit; one struct serves both stores.
    internal struct VisitLog : IRecordVisitor<Serial, Position, MobileClock>, IRecordVisitor<Serial, Position>, IRecordVisitor<Serial, MobileInputs>,
        IParentedItemVisitor<EquippedOn>, IParentedItemVisitor<ContainedIn>, IMobileClockVisitor, ISpriteRecordVisitor
    {
        public System.Collections.Generic.List<string> Lines;

        public readonly void Visit(in Serial s, in Position p, in MobileClock c) => Lines.Add($"{s.Value} {p.X},{p.Y},{p.Z} {c.AnimDue}");

        public readonly void Visit(in Serial s, in Position p) => Lines.Add($"{s.Value} {p.X},{p.Y},{p.Z}");

        public readonly void Visit(in Serial s, in MobileInputs i) => Lines.Add($"{s.Value} {i.Pushes}");

        public readonly void Visit(in Serial s, in Position p, in EquippedOn e, bool g) => Lines.Add($"{s.Value} {p.X},{p.Y},{p.Z} {e.Parent}/{e.Layer} {g}");

        public readonly void Visit(in Serial s, in Position p, in ContainedIn e, bool g) => Lines.Add($"{s.Value} {p.X},{p.Y},{p.Z} {e.Parent} {g}");

        public readonly void Visit(in Serial s, in MobileClock c, ref readonly AnimationTimer t) =>
            Lines.Add($"{s.Value} {c.AnimDue} {(System.Runtime.CompilerServices.Unsafe.IsNullRef(in t) ? "-" : t.IdleDue.ToString())}");

        public readonly void Reserve(int count) { }

        public readonly void Visit(in Serial s, in Graphic g, in Hue h, in Position p, in Facing f, in Flags fl, bool player) =>
            Lines.Add($"{s.Value} {g.Value} {h.Value} {p.X},{p.Y},{p.Z} {f.Value} {fl.Value} {player}");
    }
}
