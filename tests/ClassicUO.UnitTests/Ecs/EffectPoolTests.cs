using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.UnitTests.TestSupport;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Ecs
{
    // effect_pool: destroyed effects are reused for later effect packets. Both switch states are exercised; the reset test
    // reflects over every instance field of each effect type.
    [Collection("ChunkStaticTileDataCollection")] // Time.Ticks is process-wide
    public sealed class EffectPoolTests : IDisposable
    {
        private const uint PLAYER = 0x0000_0100, SRC = 0x0000_0200, TRG = 0x0000_0300;
        private const uint T0 = 1_000_000;

        private readonly bool? _savedOverride;

        public EffectPoolTests()
        {
            _savedOverride = EffectPool.OverrideForTests;
            Time.Ticks = T0;
            Time.Delta = 0.025f;
        }

        public void Dispose() => EffectPool.OverrideForTests = _savedOverride;

        private static World Build()
        {
            World w = WorldWriterMobileTests.BuildPlayer(out _, PLAYER);
            w.RangeSize.X = 1000;
            w.RangeSize.Y = 1000;
            AddMobile(w, SRC, 1000, 1000);
            AddMobile(w, TRG, 1002, 1000);

            return w;
        }

        private static void AddMobile(World w, uint serial, int x, int y)
        {
            Mobile m = w.GetOrCreateMobile(serial);
            m.TestSetGraphic(0x190);
            m.SetInWorldTile((ushort)x, (ushort)y, 0);
            w.Ecs.Sync(m);
        }

        private static readonly GraphicEffectType[] s_types =
        {
            GraphicEffectType.Moving, GraphicEffectType.DragEffect, GraphicEffectType.Lightning,
            GraphicEffectType.FixedXYZ, GraphicEffectType.FixedFrom
        };

        private static void Create(World w, GraphicEffectType type, uint src, uint trg, ushort graphic, ushort hue, int x, bool fixedDir = false) =>
            w.Effects.CreateEffect(type, src, trg, graphic, hue, (ushort)x, 1000, 0, (ushort)(x + 3), 1001, 5, 5, 20, fixedDir, true, false,
                GraphicEffectBlendMode.Screen);

        private static List<GameEffect> Live(World w)
        {
            var list = new List<GameEffect>();

            for (GameEffect f = w.Effects.Items; f != null; f = f.Next)
            {
                list.Add(f);
            }

            return list;
        }

        // ---- reflection helpers (as ItemPoolTests') ----

        private static IEnumerable<FieldInfo> AllFields(Type t)
        {
            for (; t != null && t != typeof(object); t = t.BaseType)
            {
                foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    yield return f;
                }
            }
        }

        private static bool IsFixedPerObject(FieldInfo f) => f.FieldType == typeof(World) || f.FieldType == typeof(EffectManager);

        private static object Dirty(Type t, object current, int salt)
        {
            if (t == typeof(bool)) return !(bool)current;
            if (t == typeof(byte)) return (byte)((byte)current + 7 + salt);
            if (t == typeof(sbyte)) return (sbyte)((sbyte)current + 7 + salt);
            if (t == typeof(short)) return (short)((short)current + 7 + salt);
            if (t == typeof(ushort)) return (ushort)((ushort)current + 7 + salt);
            if (t == typeof(int)) return (int)current + 7 + salt;
            if (t == typeof(uint)) return (uint)current + 7u + (uint)salt;
            if (t == typeof(long)) return (long)current + 7 + salt;
            if (t == typeof(ulong)) return (ulong)current + 7ul + (ulong)salt;
            if (t == typeof(float)) return (float)current + 7.5f + salt;
            if (t == typeof(double)) return (double)current + 7.5 + salt;
            if (t.IsEnum) return Enum.ToObject(t, Convert.ToInt64(current) + 1);

            Type underlying = Nullable.GetUnderlyingType(t);

            if (underlying != null)
            {
                return Dirty(underlying, current ?? Activator.CreateInstance(underlying), salt);
            }

            if (t.IsValueType)
            {
                object boxed = RuntimeHelpers.GetObjectValue(current);
                int i = 0;

                foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    f.SetValue(boxed, Dirty(f.FieldType, f.GetValue(boxed), salt + i++));
                }

                return boxed;
            }

            if (t == typeof(string)) return "dirty" + salt;
            if (t.IsArray) return Array.CreateInstance(t.GetElementType(), 1 + salt % 3);

            if (t.IsAbstract || t.IsInterface)
            {
                if (t.IsAssignableFrom(typeof(FixedEffect)))
                {
                    return RuntimeHelpers.GetUninitializedObject(typeof(FixedEffect));
                }

                if (t.IsAssignableFrom(typeof(Static)))
                {
                    return RuntimeHelpers.GetUninitializedObject(typeof(Static));
                }

                throw new NotSupportedException($"no sentinel for abstract type {t}");
            }

            return RuntimeHelpers.GetUninitializedObject(t);
        }

        private static void DirtyAll(GameEffect e)
        {
            int salt = 0;

            foreach (FieldInfo f in AllFields(e.GetType()))
            {
                if (IsFixedPerObject(f))
                {
                    continue;
                }

                object before = f.GetValue(e);
                f.SetValue(e, Dirty(f.FieldType, before, salt++));
                object stored = f.GetValue(e);

                // every field must really change, or the reset check could not see a field the reset misses
                (f.FieldType.IsValueType ? !Equals(before, stored) : stored != null && !ReferenceEquals(before, stored))
                    .Should().BeTrue($"{f.DeclaringType.Name}.{f.Name} could not be dirtied");
            }
        }

        private static void AssertSameState(GameEffect expected, GameEffect actual, uint expectedIncarnation)
        {
            foreach (FieldInfo f in AllFields(expected.GetType()))
            {
                if (IsFixedPerObject(f))
                {
                    f.GetValue(actual).Should().BeSameAs(f.GetValue(expected));

                    continue;
                }

                if (f.Name == nameof(GameObject.Incarnation))
                {
                    ((uint)f.GetValue(actual)).Should().Be(expectedIncarnation);

                    continue;
                }

                object e = f.GetValue(expected), a = f.GetValue(actual);
                bool same = f.FieldType.IsValueType ? Equals(e, a) : ReferenceEquals(e, a);
                same.Should().BeTrue($"{f.DeclaringType.Name}.{f.Name} is not reset: expected {e ?? "null"}, got {a ?? "null"}");
            }
        }

        // ---- the reset ----

        [Fact]
        public void Reuse_Puts_Every_Field_Of_Every_Effect_Type_Back_To_A_New_Effects_State()
        {
            World w = Build();
            EffectManager em = w.Effects;
            Mobile src = w.Get(SRC) as Mobile;

            // each kind: a fresh effect from the constructor, and a dirtied one put through Reuse with the same arguments
            var cases = new (Func<GameEffect> Fresh, GameEffect Dirty, Action<GameEffect> Reuse)[]
            {
                (() => new MovingEffect(w, em, SRC, TRG, 5, 6, 1, 8, 9, 2, 0x36D4, 0x21, true, 0, 5),
                    new MovingEffect(w, em, 0, 0, 1, 1, 0, 2, 2, 0, 0x1, 0, false, 0, 1),
                    e => ((MovingEffect)e).Reuse(SRC, TRG, 5, 6, 1, 8, 9, 2, 0x36D4, 0x21, true, 5)),
                (() => new DragEffect(w, em, SRC, 0, 5, 6, 1, 8, 9, 2, 0xEED, 0x21, 40, 5),
                    new DragEffect(w, em, 0, TRG, 1, 1, 0, 2, 2, 0, 0x1, 0, 10, 1),
                    e => ((DragEffect)e).Reuse(SRC, 0, 5, 6, 1, 8, 9, 2, 0xEED, 0x21, 40, 5)),
                (() => new LightningEffect(w, em, SRC, 5, 6, 1, 0x21),
                    new LightningEffect(w, em, 0, 1, 1, 0, 0),
                    e => ((LightningEffect)e).Reuse(SRC, 5, 6, 1, 0x21)),
                (() => new FixedEffect(w, em, SRC, 5, 6, 1, 0x3779, 0x21, 40, 0),
                    new FixedEffect(w, em, 1, 1, 0, 0x1, 0, 10, 3),
                    e => ((FixedEffect)e).Reuse(true, SRC, 5, 6, 1, 0x3779, 0x21, 40, 0)),
                (() => new FixedEffect(w, em, 5, 6, 1, 0x3779, 0x21, 40, 0),
                    new FixedEffect(w, em, SRC, 1, 1, 0, 0x1, 0, 10, 3),
                    e => ((FixedEffect)e).Reuse(false, 0, 5, 6, 1, 0x3779, 0x21, 40, 0)),
                (() => { var f = new FixedEffect(w, em, 0x36CB, 0x21, 400, 0); return f; },
                    new FixedEffect(w, em, 1, 1, 0, 0x1, 0, 10, 3),
                    e => ((FixedEffect)e).Reuse((ushort)0x36CB, (ushort)0x21, 400, (byte)0))
            };

            foreach (var c in cases)
            {
                GameEffect fresh = c.Fresh();
                DirtyAll(c.Dirty);
                uint incarnation = c.Dirty.Incarnation;

                c.Reuse(c.Dirty);

                AssertSameState(fresh, c.Dirty, incarnation + 1);
                src.Should().NotBeNull();
            }
        }

        [Fact]
        public void The_Field_Check_Catches_A_Field_The_Reset_Misses()
        {
            World w = Build();
            var fresh = new FixedEffect(w, w.Effects, 5, 6, 1, 0x3779, 0, 40, 0);
            var dirty = new FixedEffect(w, w.Effects, 5, 6, 1, 0x3779, 0, 40, 0);
            DirtyAll(dirty);

            Action check = () => AssertSameState(fresh, dirty, dirty.Incarnation);
            check.Should().Throw<Exception>();
        }

        // ---- both switch states ----

        // the fields that decide what an effect is and does, as a comparable list
        private static List<string> Snapshot(GameEffect e)
        {
            var s = new List<string>();

            foreach (FieldInfo f in AllFields(e.GetType()))
            {
                if (IsFixedPerObject(f) || f.Name == nameof(GameObject.Incarnation) || f.Name == nameof(GameEffect.InEffectPool))
                {
                    continue;
                }

                object v = f.GetValue(e);
                s.Add($"{f.Name}={(v is GameObject or Friflo.Engine.ECS.Entity ? "obj" : v)}");
            }

            s.Add($"graphic={e.Graphic} hue={e.Hue} x={e.X} y={e.Y} z={e.Z} moving={e.IsMoving}");

            return s;
        }

        private static List<List<string>> Wave(World w, int x, bool seeds)
        {
            // a first wave that is only there to be destroyed (its objects return to the pool when it is on)
            for (int i = 0; i < s_types.Length; i++)
            {
                Create(w, s_types[i], SRC, TRG, (ushort)(0x36D4 + i), (ushort)(i * 3), x + i, i % 2 == 0);
            }

            if (seeds)
            {
                return null;
            }

            var shots = new List<List<string>>();

            foreach (GameEffect f in Live(w))
            {
                shots.Add(Snapshot(f));
            }

            return shots;
        }

        [Fact]
        public void An_Effect_Made_From_A_Pooled_Object_Matches_One_Made_New()
        {
            World on = Build(), off = Build();

            EffectPool.OverrideForTests = true;
            Wave(on, 1000, seeds: true);
            var first = Live(on);
            first.Count.Should().Be(5);
            on.Effects.Clear();
            Time.Ticks += EffectPool.QuarantineMs + 1;

            var reusedShots = Wave(on, 1010, seeds: false);
            var live = Live(on);
            on.Effects.PoolIfCreated.Reused.Should().Be(5, "all five came from the pool");
            live.Should().OnlyContain(e => first.Contains(e));

            EffectPool.OverrideForTests = false;
            var freshShots = Wave(off, 1010, seeds: false);
            off.Effects.PoolIfCreated.Should().BeNull("the switch is off: no pool was made");

            reusedShots.Count.Should().Be(freshShots.Count);

            for (int i = 0; i < freshShots.Count; i++)
            {
                reusedShots[i].Should().Equal(freshShots[i], $"effect {i}");
            }
        }

        [Fact]
        public void With_The_Switch_Off_Nothing_Is_Retired_Or_Reused()
        {
            World w = Build();
            EffectPool.OverrideForTests = false;
            Wave(w, 1000, seeds: true);
            var first = Live(w);
            w.Effects.Clear();
            Time.Ticks += EffectPool.QuarantineMs + 1;
            Wave(w, 1000, seeds: true);

            w.Effects.PoolIfCreated.Should().BeNull();
            Live(w).Should().NotIntersectWith(first);
        }

        [Fact]
        public void An_Effect_Waits_In_Quarantine_Before_It_Is_Reused()
        {
            World w = Build();
            EffectPool.OverrideForTests = true;
            Create(w, GraphicEffectType.FixedXYZ, 0, 0, 0x3779, 0, 1000);
            GameEffect a = Live(w)[0];
            a.Destroy();
            a.Destroy(); // twice: retired once
            w.Effects.PoolIfCreated.Retired.Should().Be(1);

            Time.Ticks += EffectPool.QuarantineMs - 1;
            Create(w, GraphicEffectType.FixedXYZ, 0, 0, 0x3779, 0, 1001);
            Live(w)[0].Should().NotBeSameAs(a);

            Time.Ticks += 2;
            Create(w, GraphicEffectType.FixedXYZ, 0, 0, 0x3779, 0, 1002);
            Live(w).Should().Contain(a);
            a.IsDestroyed.Should().BeFalse();
            a.InEffectPool.Should().BeFalse();
        }

        [Fact]
        public void A_Kind_Keeps_At_Most_The_Cap()
        {
            World w = Build();
            EffectPool.OverrideForTests = true;

            for (int i = 0; i < EffectPool.MaxPerKind + 5; i++)
            {
                Create(w, GraphicEffectType.FixedXYZ, 0, 0, 0x3779, 0, 1000);
            }

            w.Effects.Clear();
            EffectPool pool = w.Effects.PoolIfCreated;
            pool.Count(EffectPool.Fixed).Should().Be(EffectPool.MaxPerKind);
            pool.Overflow.Should().Be(5);
        }

        [Fact]
        public void The_Manager_Update_Retires_An_Effect_That_Ran_Out()
        {
            World w = Build();
            EffectPool.OverrideForTests = true;
            Create(w, GraphicEffectType.FixedXYZ, 0, 0, 0x3779, 0, 1000);
            Time.Ticks += 100_000;
            w.Effects.Update();

            w.Effects.IsEmpty.Should().BeTrue();
            w.Effects.PoolIfCreated.Retired.Should().Be(1);
        }

        // ---- allocations ----

        [Fact]
        public void A_Warm_Pool_Allocates_Nothing_Per_Effect()
        {
            World w = Build();
            EffectPool.OverrideForTests = true;

            void One()
            {
                for (int i = 0; i < s_types.Length; i++)
                {
                    Create(w, s_types[i], SRC, TRG, (ushort)(0x36D4 + i), (ushort)(i * 3), 1000 + i, i % 2 == 0);
                }

                w.Effects.Clear();
                Time.Ticks += EffectPool.QuarantineMs + 1;
            }

            // fills every kind's quarantine (the explosion-less kinds each retire one per round)
            AllocationAssert.Zero(One, setup: () => { for (int i = 0; i < 4; i++) One(); });
        }

#if CUO_DEVTOOLS
        // the replay digest names an effect by its ordinal: a pooled run and an unpooled run must hand out the same ones
        private static (List<uint> Ordinals, uint Next) ReplayOrdinals(bool pooled)
        {
            World w = Build();
            EffectPool.OverrideForTests = pooled;
            var ordinals = new ClassicUO.Replay.ReplayEffectOrdinals(1024);
            var seen = new List<uint>();

            void Observe()
            {
                foreach (GameEffect f in Live(w))
                {
                    ordinals.Observe(f);
                    seen.Add(ordinals.Resolve(f));
                }
            }

            for (int round = 0; round < 3; round++)
            {
                for (int i = 0; i < s_types.Length; i++)
                {
                    Create(w, s_types[i], SRC, TRG, (ushort)(0x36D4 + i), 0, 1000 + i);
                }

                Observe();
                w.Effects.Clear();
                Time.Ticks += EffectPool.QuarantineMs + 1;
            }

            if (pooled)
            {
                w.Effects.PoolIfCreated.Reused.Should().BeGreaterThan(0, "the scenario must reuse objects");
            }

            return (seen, ordinals.Next);
        }

        [Fact]
        public void The_Replay_Effect_Ordinals_Are_The_Same_With_The_Pool_On_And_Off()
        {
            var off = ReplayOrdinals(false);
            var on = ReplayOrdinals(true);

            on.Ordinals.Should().Equal(off.Ordinals);
            on.Next.Should().Be(off.Next);
        }
#endif
    }
}
