using System;
using ClassicUO.Configuration;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.TestSupport;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Renderer
{
    // legacy_flush_lazy / legacy_small_flush without a device: the batcher's pass transitions (InstancedBegin, InstancedEnd,
    // NormalBegin, TakesSmallFlush) drive a model of the effect and the device. Every draw must find the pass it needs applied
    // with the current parameters, the switch-off sequence must be the old code's apply for apply, and the switch-on sequence
    // must never apply more.
    public sealed class LegacyFlushTests
    {
        private sealed class Model
        {
            public bool Lazy;
            public int SmallFlush;
            public bool Old;
            public bool InstancedApplied, EffectDirty = true;
            public int Applies, TechniqueSets, StreamBinds, Draws;
            private char _current = 'N', _applied = '-';
            private int _committed = -1, _version;

            public void Param()
            {
                _version++;
                EffectDirty = true;
            }

            // Begin: other effects may have been applied since the last End
            public void Begin()
            {
                EffectDirty = true;
                _applied = '-';
            }

            // SetLandClip / SetGeo: the selected technique is made current and the pass must be applied again
            public void Select()
            {
                _current = 'N';
                EffectDirty = true;
            }

            public void Quads()
            {
                StreamBinds++;
                ApplyEffect();
                Draw('N');
            }

            public void Mesh()
            {
                ApplyEffect();
                Draw('N');
            }

            public void Instances(int count, int runs)
            {
                if (UltimaBatcher2D.TakesSmallFlush(SmallFlush, count, 0, InstancedApplied, true, false, false, false, false))
                {
                    Quads();
                    return;
                }

                if (Old || UltimaBatcher2D.InstancedBegin(Lazy, ref InstancedApplied, ref EffectDirty))
                {
                    _current = 'I';
                    TechniqueSets++;
                    Apply();
                }

                for (int i = 0; i < runs; i++)
                {
                    StreamBinds++;
                    Draw('I');
                }

                if (Old)
                {
                    _current = 'N';
                    TechniqueSets++;
                    EffectDirty = true;
                    ApplyEffect();
                    StreamBinds++;
                }
                else if (UltimaBatcher2D.InstancedEnd(Lazy, ref InstancedApplied, ref EffectDirty))
                {
                    _current = 'N';
                    TechniqueSets++;
                    ApplyEffect();
                    StreamBinds++;
                }
            }

            private void ApplyEffect()
            {
                if (Old)
                {
                    if (!EffectDirty)
                    {
                        return;
                    }

                    EffectDirty = false;
                }
                else
                {
                    if (!UltimaBatcher2D.NeedsNormalApply(EffectDirty, InstancedApplied))
                    {
                        return;
                    }

                    UltimaBatcher2D.NormalBegin(ref InstancedApplied, ref EffectDirty, out bool restore);

                    if (restore)
                    {
                        _current = 'N';
                        TechniqueSets++;
                    }
                }

                // FNA's EffectPass.Apply throws for a pass outside the current technique
                _current.Should().Be('N');
                Apply();
            }

            private void Apply()
            {
                _applied = _current;
                _committed = _version;
                Applies++;
            }

            private void Draw(char needs)
            {
                Draws++;
                _applied.Should().Be(needs);
                _committed.Should().Be(_version);
            }
        }

        private static void Run(Model m, int seed, int ops)
        {
            var random = new Random(seed);

            for (int i = 0; i < ops; i++)
            {
                switch (random.Next(10))
                {
                    case 0: m.Param(); break;
                    case 1: m.Begin(); break;
                    case 2: m.Select(); break;
                    case 3: m.Quads(); break;
                    case 4: m.Mesh(); break;
                    default: m.Instances(random.Next(1, 40), random.Next(1, 4)); break;
                }
            }
        }

        [Fact]
        public void SwitchOff_Is_The_Old_Sequence()
        {
            for (int seed = 0; seed < 200; seed++)
            {
                var old = new Model { Old = true };
                var off = new Model();
                Run(old, seed, 300);
                Run(off, seed, 300);

                off.Applies.Should().Be(old.Applies);
                off.TechniqueSets.Should().Be(old.TechniqueSets);
                off.StreamBinds.Should().Be(old.StreamBinds);
                off.InstancedApplied.Should().BeFalse();
            }
        }

        [Theory]
        [InlineData(true, 0)]
        [InlineData(false, 8)]
        [InlineData(true, 8)]
        [InlineData(true, 64)]
        public void Every_Draw_Finds_Its_Pass_And_Never_More_Applies(bool lazy, int small)
        {
            for (int seed = 0; seed < 200; seed++)
            {
                var off = new Model();
                var on = new Model { Lazy = lazy, SmallFlush = small };
                Run(off, seed, 300);
                Run(on, seed, 300);

                on.Applies.Should().BeLessThanOrEqualTo(off.Applies);
                on.TechniqueSets.Should().BeLessThanOrEqualTo(off.TechniqueSets);
            }
        }

        [Fact]
        public void Lazy_Keeps_The_Instanced_Pass_Across_Instance_Flushes()
        {
            var off = new Model();
            var on = new Model { Lazy = true };

            foreach (Model m in new[] { off, on })
            {
                m.Quads();
                m.Instances(100, 2);
                m.Instances(100, 1);
                m.Instances(100, 3);
                m.Quads();
            }

            // off: 1 + 2 per instance flush; on: 1 + 1 (instanced) + 1 (restore at the quads)
            off.Applies.Should().Be(7);
            off.TechniqueSets.Should().Be(6);
            on.Applies.Should().Be(3);
            on.TechniqueSets.Should().Be(2);
            on.StreamBinds.Should().Be(off.StreamBinds - 3);
        }

        [Fact]
        public void Lazy_Applies_Again_After_A_Parameter_Change_Or_Begin()
        {
            var on = new Model { Lazy = true };
            on.Instances(100, 1);
            on.Param();
            on.Instances(100, 1);
            on.Begin();
            on.Instances(100, 1);
            on.Instances(100, 1);

            on.Applies.Should().Be(3);
            on.TechniqueSets.Should().Be(3);
        }

        [Fact]
        public void Lazy_Alternating_Paths_Cost_The_Same()
        {
            var off = new Model();
            var on = new Model { Lazy = true };

            foreach (Model m in new[] { off, on })
            {
                for (int i = 0; i < 5; i++)
                {
                    m.Instances(100, 1);
                    m.Quads();
                }
            }

            on.Applies.Should().Be(off.Applies);
            on.TechniqueSets.Should().Be(off.TechniqueSets);
        }

        [Fact]
        public void Small_Flush_Switches_No_Technique()
        {
            var off = new Model();
            var on = new Model { SmallFlush = 8 };

            foreach (Model m in new[] { off, on })
            {
                m.Quads();
                m.Instances(3, 1);
                m.Quads();
                m.Instances(9, 1);
            }

            off.TechniqueSets.Should().Be(4);
            on.TechniqueSets.Should().Be(2);
            on.Applies.Should().Be(off.Applies - 2);
        }

        [Fact]
        public void Small_Flush_Conditions()
        {
            UltimaBatcher2D.TakesSmallFlush(8, 8, 0, false, true, false, false, false, false).Should().BeTrue();
            UltimaBatcher2D.TakesSmallFlush(0, 1, 0, false, true, false, false, false, false).Should().BeFalse("0 is off");
            UltimaBatcher2D.TakesSmallFlush(8, 9, 0, false, true, false, false, false, false).Should().BeFalse("over the threshold");
            UltimaBatcher2D.TakesSmallFlush(8, 0, 0, false, true, false, false, false, false).Should().BeFalse("nothing pending");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 1, false, true, false, false, false, false).Should().BeFalse("quads queued");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 0, true, true, false, false, false, false).Should().BeFalse("instanced pass applied: no switch saved");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 0, false, false, false, false, false, false).Should().BeFalse("land clip/geo technique: another pixel shader");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 0, false, true, true, false, false, false).Should().BeFalse("geo");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 0, false, true, false, true, false, false).Should().BeFalse("custom effect");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 0, false, true, false, false, true, false).Should().BeFalse("recording");
            UltimaBatcher2D.TakesSmallFlush(8, 2, 0, false, true, false, false, false, true).Should().BeFalse("suppressed");
        }

        [Fact]
        public void Transitions_Do_Not_Allocate()
        {
            AllocationAssert.Zero(() =>
            {
                bool applied = false, dirty = true;

                for (int i = 0; i < 1000; i++)
                {
                    UltimaBatcher2D.InstancedBegin(true, ref applied, ref dirty);
                    UltimaBatcher2D.InstancedEnd(true, ref applied, ref dirty);
                    UltimaBatcher2D.NormalBegin(ref applied, ref dirty, out _);
                    UltimaBatcher2D.TakesSmallFlush(8, i & 15, 0, applied, true, false, false, false, false);
                }
            });
        }

        [Fact]
        public void Switches_Default_Off_And_Old_Settings_Load()
        {
            new Settings().LegacyFlushLazy.Should().BeFalse();
            new Settings().LegacySmallFlush.Should().Be(0);
            LegacyFlush.Lazy.Should().BeFalse();
            LegacyFlush.SmallFlush.Should().Be(0);

            var parsed = System.Text.Json.JsonSerializer.Deserialize("{}", SettingsJsonContext.RealDefault.Settings);
            parsed.LegacyFlushLazy.Should().BeFalse();
            parsed.LegacySmallFlush.Should().Be(0);

            parsed = System.Text.Json.JsonSerializer.Deserialize("{\"legacy_flush_lazy\":true,\"legacy_small_flush\":12}", SettingsJsonContext.RealDefault.Settings);
            parsed.LegacyFlushLazy.Should().BeTrue();
            parsed.LegacySmallFlush.Should().Be(12);
        }

        [Fact]
        public void Small_Flush_Is_Clamped()
        {
            try
            {
                LegacyFlush.SmallOverrideForTests = -3;
                LegacyFlush.SmallFlush.Should().Be(0);
                LegacyFlush.SmallOverrideForTests = 100000;
                LegacyFlush.SmallFlush.Should().Be(LegacyFlush.MaxSmallFlush);
                LegacyFlush.SmallOverrideForTests = 16;
                LegacyFlush.SmallFlush.Should().Be(16);
            }
            finally
            {
                LegacyFlush.SmallOverrideForTests = null;
            }
        }

#if CUO_DEVTOOLS
        [Fact]
        public void Checker_Compares_Technique_Owner_And_Parameters()
        {
            object batcher = new object(), other = new object(), normal = new object(), instanced = new object();
            var applied = new UltimaBatcher2D.LegacyFlushCheck.Snapshot { Owner = batcher, Technique = normal, Brightlight = 1f };
            var now = applied;

            UltimaBatcher2D.LegacyFlushCheck.Diff(in applied, in now).Should().BeNull();

            now.Technique = instanced;
            UltimaBatcher2D.LegacyFlushCheck.Diff(in applied, in now).Should().Contain("needs");

            now = applied;
            now.Brightlight = 2f;
            UltimaBatcher2D.LegacyFlushCheck.Diff(in applied, in now).Should().Contain("parameters changed");

            now = applied;
            now.World.M41 = 5f;
            UltimaBatcher2D.LegacyFlushCheck.Diff(in applied, in now).Should().Contain("parameters changed");

            now = applied;
            now.Owner = other;
            UltimaBatcher2D.LegacyFlushCheck.Diff(in applied, in now).Should().Contain("another batcher");

            var none = applied;
            none.Owner = null;
            UltimaBatcher2D.LegacyFlushCheck.Diff(in none, in applied).Should().Contain("no pass applied");
        }
#endif
    }
}
