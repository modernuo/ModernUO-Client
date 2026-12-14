using System;
using ClassicUO.Game;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Ecs
{
    // mobile_reentry_step: the cache of removed mobiles' end positions (Game/Ecs/ReentryStep.cs)
    public class ReentryCacheTests
    {
        private static void Save(ReentryCache c, uint serial, uint now, ushort body = 0x12, int x = 1000) =>
            c.Save(serial, body, x, 1000, 5, 2, default, now);

        [Fact]
        public void A_Hit_Returns_The_Entry_And_Consumes_It()
        {
            var c = new ReentryCache();
            Save(c, 7, 10_000);

            c.TryTake(7, 0x12, 10_500, out ReentryCache.Entry e).Should().BeTrue();
            e.X.Should().Be(1000);
            e.Z.Should().Be(5);
            e.Direction.Should().Be(2);
            c.TryTake(7, 0x12, 10_500, out _).Should().BeFalse("a hit consumes the entry");
        }

        [Fact]
        public void An_Entry_Older_Than_The_Window_Is_A_Miss_And_Is_Dropped()
        {
            var c = new ReentryCache();
            Save(c, 7, 10_000);
            Save(c, 8, 10_000);

            c.TryTake(7, 0x12, 10_000 + ReentryStep.WINDOW_MS + 1, out _).Should().BeFalse();
            c.TryTake(7, 0x12, 10_000, out _).Should().BeFalse("dropped at the lookup");
            c.TryTake(8, 0x12, 10_000 + ReentryStep.WINDOW_MS, out _).Should().BeTrue("exactly the window is still a hit");
        }

        [Fact]
        public void Another_Body_Is_A_Miss_And_Drops_The_Entry()
        {
            var c = new ReentryCache();
            Save(c, 7, 10_000);

            c.TryTake(7, 0x13, 10_100, out _).Should().BeFalse();
            c.TryTake(7, 0x12, 10_100, out _).Should().BeFalse();
        }

        [Fact]
        public void Saving_The_Same_Serial_Replaces_Its_Entry()
        {
            var c = new ReentryCache();
            Save(c, 7, 10_000, x: 1000);
            Save(c, 7, 10_200, x: 1005);

            c.TryTake(7, 0x12, 10_300, out ReentryCache.Entry e).Should().BeTrue();
            e.X.Should().Be(1005);
            e.Time.Should().Be(10_200u);
            c.TryTake(7, 0x12, 10_300, out _).Should().BeFalse("one entry per serial");
        }

        [Fact]
        public void A_Full_Ring_Overwrites_The_Oldest()
        {
            var c = new ReentryCache();

            for (uint s = 1; s <= ReentryCache.Capacity + 1; s++)
            {
                Save(c, s, 10_000);
            }

            c.TryTake(1, 0x12, 10_000, out _).Should().BeFalse("the first entry was overwritten");
            c.TryTake(2, 0x12, 10_000, out _).Should().BeTrue();
            c.TryTake(ReentryCache.Capacity + 1, 0x12, 10_000, out _).Should().BeTrue();
        }

        [Fact]
        public void A_Freed_Slot_Is_Reused_Before_The_Oldest_Entry_Is_Overwritten()
        {
            var c = new ReentryCache();

            for (uint s = 1; s <= ReentryCache.Capacity; s++)
            {
                Save(c, s, 10_000 + s);
            }

            c.TryTake(100, 0x12, 10_500, out _).Should().BeTrue();
            Save(c, 1000, 10_600);
            c.TryTake(1, 0x12, 10_600, out _).Should().BeTrue("the freed slot took the new entry, the oldest stays");

            Save(c, 1001, 10_700);
            Save(c, 1002, 10_700);
            c.TryTake(2, 0x12, 10_700, out _).Should().BeFalse("1001 took the slot freed by taking 1; 1002 found none free and overwrote the oldest, serial 2");
            c.TryTake(1000, 0x12, 10_700, out _).Should().BeTrue();
            c.TryTake(1002, 0x12, 10_700, out _).Should().BeTrue();
        }

        [Fact]
        public void Serial_Zero_And_Clear()
        {
            var c = new ReentryCache();
            Save(c, 0, 10_000);
            c.TryTake(0, 0x12, 10_000, out _).Should().BeFalse();

            Save(c, 7, 10_000);
            c.Clear();
            c.TryTake(7, 0x12, 10_000, out _).Should().BeFalse();
        }

        [Fact]
        public void The_Window_Holds_Across_The_Tick_Wrap()
        {
            var c = new ReentryCache();
            Save(c, 7, uint.MaxValue - 100);

            c.TryTake(7, 0x12, 400, out _).Should().BeTrue();
        }

#if CUO_DEVTOOLS
        // replay: an empty cache (always, with the switch and its checker off) writes nothing, so the state of a recording made
        // without them is unchanged; an entry is part of the state
        [Fact]
        public void Replay_State_Is_Empty_Until_An_Entry_Is_Saved()
        {
            var c = new ReentryCache();
            var bytes = new ClassicUO.Replay.ReplayCanonicalBuffer(4096);
            c.WriteReplayState(bytes);
            bytes.Written.Length.Should().Be(0);

            Save(c, 7, 10_000);
            c.WriteReplayState(bytes);
            bytes.Written.Length.Should().BeGreaterThan(0);

            c.TryTake(7, 0x12, 10_000, out _);
            bytes.Clear();
            c.WriteReplayState(bytes);
            bytes.Written.Length.Should().Be(0, "a consumed entry leaves the state");
        }

        // step_drain's held run (StepCadence.Held, HeldUntil) is written only when set: a cadence without one writes the bytes
        // it wrote before the field existed
        [Fact]
        public void Replay_State_Writes_The_Held_Run_Only_When_Set()
        {
            var plain = new ReentryCache();
            var held = new ReentryCache();
            ClassicUO.Ecs.StepCadence c = default;
            c.Mode = 1;
            plain.Save(7, 0x12, 1000, 1000, 5, 2, c, 10_000);
            c.Held = 3;
            c.HeldUntil = 11_000;
            held.Save(7, 0x12, 1000, 1000, 5, 2, c, 10_000);

            var a = new ClassicUO.Replay.ReplayCanonicalBuffer(4096);
            var b = new ClassicUO.Replay.ReplayCanonicalBuffer(4096);
            plain.WriteReplayState(a);
            held.WriteReplayState(b);

            b.Written.Length.Should().Be(a.Written.Length + 5, "Held (1 byte) and HeldUntil (4)");
            b.Written.Slice(0, a.Written.Length - 8 * 2).SequenceEqual(a.Written.Slice(0, a.Written.Length - 8 * 2)).Should().BeTrue();
        }

        [Fact]
        public void Both_Switches_Are_Classified_For_Replay()
        {
            ClassicUO.Replay.ReplaySettingClassifications.Entries.Should().ContainKey("step_pace_slow");
            ClassicUO.Replay.ReplaySettingClassifications.Entries.Should().ContainKey("mobile_reentry_step");
            ClassicUO.Replay.ReplaySettingClassifications.Classify("step_pace_slow").Should().BeTrue();
            ClassicUO.Replay.ReplaySettingClassifications.Classify("mobile_reentry_step").Should().BeTrue();
        }
#endif
    }
}
