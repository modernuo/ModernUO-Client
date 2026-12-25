// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using ClassicUO.Host;
using ClassicUO.UnitTests.Graphics;
using Xunit;
using static ClassicUO.UnitTests.Graphics.GpuDevice;

namespace ClassicUO.UnitTests.Host
{
    /// <summary>The clock of our loop, against FNA's rule and against FNA itself.</summary>
    [Collection(nameof(GpuDeviceCollection))]
    public sealed class FrameClockTests
    {
        private const long Ms = TimeSpan.TicksPerMillisecond;

        private static FrameTime[] Advance(params long[] ticks)
        {
            var readings = new Queue<long>(ticks.Prepend(0)); // the start
            var clock = new FrameClock(readings.Dequeue);

            return ticks.Select(_ => clock.Advance()).ToArray();
        }

        [Fact]
        public void Total_Is_The_Sum_Of_Elapsed()
        {
            FrameTime[] frames = Advance(3, 16 * Ms, 16 * Ms, 40 * Ms + 7);

            Assert.Equal(new[] { 3, 16 * Ms - 3, 0, 24 * Ms + 7 }, frames.Select(f => f.Elapsed.Ticks));
            Assert.Equal(new[] { 3, 16 * Ms, 16 * Ms, 40 * Ms + 7 }, frames.Select(f => f.Total.Ticks));
        }

        [Fact]
        public void A_Stall_Counts_As_500_Ms()
        {
            FrameTime[] frames = Advance(10 * Ms, 9_010 * Ms, 9_020 * Ms);

            Assert.Equal(new long[] { 10, 500, 10 }, frames.Select(f => f.Elapsed.Ticks / Ms));
            Assert.Equal(new long[] { 10, 510, 520 }, frames.Select(f => f.Total.Ticks / Ms));
        }

        [Fact]
        public void The_Time_Before_The_Clock_Does_Not_Count()
        {
            long now = 7_000 * Ms;
            var clock = new FrameClock(() => now);
            now += Ms;

            Assert.Equal(new FrameTime(TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1)), clock.Advance());
        }

        private sealed class Times : IHostedGame
        {
            public readonly List<FrameTime> Seen = new();
            public IGameHost Host;
            public void Initialize() { }
            public void Load() { }

            public void Update(in FrameTime time)
            {
                Seen.Add(time);
                Host.SuppressDraw();
            }

            public bool BeginFrame() => false;
            public void Draw(in FrameTime time) { }
            public void EndFrame() { }
            public void Wait() { }
            public void ActiveChanged(bool active) { }
            public void DisplayChanged() { }
            public void Exiting() { }
            public void Unload() { }
        }

        // FNA's own game, whose stopwatch stands still and is set to each reading
        [DeviceFact]
        [Trait("Category", "GpuDevice")]
        public void Same_Values_As_Fna_For_A_Recorded_Tick_List() => OnWindowThread(() =>
        {
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            long[] ticks = { 41, 166_702, 333_369, 333_369, 333_370, 5_333_370, 10_333_371, 98_765_432, 98_765_433, 98_932_100, 104_000_000 };
            var game = new Times();
            using var fna = new FnaGameHost(game, vsync: false, mailbox: false);
            game.Host = fna;
            ((IGameHost)fna).RunFrame(); // starts it
            Type type = typeof(Microsoft.Xna.Framework.Game);
            var watch = new Stopwatch();
            type.GetField("gameTimer", fields)!.SetValue(fna, watch);
            type.GetField("previousTicks", fields)!.SetValue(fna, 0L);
            TimeSpan before = game.Seen[^1].Total;
            game.Seen.Clear();

            foreach (long reading in ticks)
            {
                typeof(Stopwatch).GetField("_elapsed", fields)!.SetValue(watch, reading * (Stopwatch.Frequency / TimeSpan.TicksPerSecond));
                Assert.Equal(reading, watch.Elapsed.Ticks);
                ((IGameHost)fna).RunFrame();
            }

            Assert.Equal(game.Seen.Select(t => new FrameTime(t.Total - before, t.Elapsed)), Advance(ticks));
        });
    }
}
