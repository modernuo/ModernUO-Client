using System;
using System.Diagnostics;
using System.Threading;
using ClassicUO.Loop;
using ClassicUO.Network;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Loop
{
    // AssetWake is static: the tests share one collection so they never run beside each other
    [Collection("AssetWake")]
    public class AssetWakeTests : IDisposable
    {
        private sealed class CountingWaiter : LoopWaiter
        {
            public int Wakes;
            public override bool Ready => true;
            public override bool HighResolution => true;
            public override string Name => "test";
            public override void BindNet(NetClient net) { }
            public override WakeReason Wait(double ms) => WakeReason.Timer;
            public override void Wake() => Wakes++;
            public override void ClearWake() { }
            public override void Dispose() { }
        }

        private readonly CountingWaiter _waiter = new CountingWaiter();

        public AssetWakeTests()
        {
            AssetWake.ResetForTests();
            AssetWake.SetWaiter(_waiter);
        }

        public void Dispose()
        {
            AssetWake.OverrideForTests = null;
            AssetWake.ResetForTests();
        }

        private static void Frame(bool incomplete, long tick)
        {
            AssetWake.BeginDraw();
            AssetWake.EndDraw(incomplete, tick);
        }

        // A completion that races the arming must reach the loop one way or the other: a Wake, or ChangeDue. Probabilistic:
        // it can catch the two sides reading each other's old value, but a pass does not prove they cannot.
        [Fact]
        public void Completion_Racing_The_Arm_Wakes_Or_Is_A_Change()
        {
            AssetWake.OverrideForTests = true;
            int go = 0, done = 0, missed = 0, round = 0;
            bool stop = false;

            var worker = new Thread(() =>
            {
                var jitter = new Random(1);

                for (int next = 1; ; next++)
                {
                    while (Volatile.Read(ref go) != next)
                    {
                        if (Volatile.Read(ref stop))
                        {
                            return;
                        }
                    }

                    Thread.SpinWait(jitter.Next(64));
                    AssetWake.Signal();
                    Volatile.Write(ref done, next);
                }
            });
            worker.Start();

            try
            {
                var jitter = new Random(2);
                var sw = Stopwatch.StartNew();

                while (round < 200_000 && sw.ElapsedMilliseconds < 1500)
                {
                    round++;
                    AssetWake.EndDraw(false, 1000); // disarm
                    AssetWake.BeginDraw();
                    int wakes = Volatile.Read(ref _waiter.Wakes);
                    Volatile.Write(ref go, round);
                    Thread.SpinWait(jitter.Next(64));

                    AssetWake.EndDraw(true, 1000);
                    bool changeDue = AssetWake.ChangeDue;

                    var spin = new SpinWait();

                    while (Volatile.Read(ref done) != round)
                    {
                        spin.SpinOnce();
                    }

                    if (!changeDue && Volatile.Read(ref _waiter.Wakes) == wakes)
                    {
                        missed++;
                    }
                }
            }
            finally
            {
                Volatile.Write(ref stop, true);
                worker.Join();
            }

            missed.Should().Be(0, $"of {round} rounds");
        }

        [Fact]
        public void Off_IncompleteFrame_CompletionNeitherWakesNorPresents()
        {
            AssetWake.OverrideForTests = false;
            Frame(true, 1000);

            ClassicUO.Renderer.AssetSignal.Published();
            Uo.Render.WorkerPool.JobCompleted?.Invoke();

            _waiter.Wakes.Should().Be(0);
            AssetWake.ChangeDue.Should().BeFalse();
            AssetWake.FallbackTick.Should().Be(long.MaxValue);
        }

        // world_map_tiles: a tile is not a missing sprite of the scene, so neither the switch nor the last frame matters
        [Theory, InlineData(false), InlineData(true)]
        public void SignalChange_WakesAndIsOneChange(bool on)
        {
            AssetWake.OverrideForTests = on;
            Frame(false, 1000);
            AssetWake.TakeChange().Should().BeFalse();

            AssetWake.SignalChange();

            _waiter.Wakes.Should().Be(1);
            Frame(false, 1010); // signalled after the frame's Update: still there after it
            AssetWake.TakeChange().Should().BeTrue();
            AssetWake.TakeChange().Should().BeFalse();

            AssetWake.NoteChange();
            _waiter.Wakes.Should().Be(1);
            AssetWake.TakeChange().Should().BeTrue();
        }

        [Fact]
        public void On_IncompleteFrame_DecodeCompletionWakesAndIsAChange()
        {
            AssetWake.OverrideForTests = true;
            Frame(true, 1000);
            AssetWake.ChangeDue.Should().BeFalse();
            AssetWake.FallbackTick.Should().Be(1000 + AssetWake.FallbackMs);

            ClassicUO.Renderer.AssetSignal.Published();

            // other test classes' decoders may publish too (parallel runs): at least this one woke
            _waiter.Wakes.Should().BeGreaterOrEqualTo(1);
            AssetWake.ChangeDue.Should().BeTrue();
        }

        [Fact]
        public void On_IncompleteFrame_GpuWorkerCompletionWakes()
        {
            AssetWake.OverrideForTests = true;
            Frame(true, 1000);

            Uo.Render.WorkerPool.JobCompleted.Should().NotBeNull();
            Uo.Render.WorkerPool.JobCompleted();

            _waiter.Wakes.Should().BeGreaterOrEqualTo(1);
            AssetWake.ChangeDue.Should().BeTrue();
        }

        [Fact]
        public void On_CompleteFrame_CompletionChangesNothing()
        {
            AssetWake.OverrideForTests = true;
            Frame(false, 1000);

            ClassicUO.Renderer.AssetSignal.Published();

            _waiter.Wakes.Should().Be(0);
            AssetWake.ChangeDue.Should().BeFalse();
            AssetWake.FallbackTick.Should().Be(long.MaxValue);
        }

        [Fact]
        public void On_NextDrawTakesTheCompletionAndReportsItsTime()
        {
            AssetWake.OverrideForTests = true;
            Frame(true, 1000);
            long before = Stopwatch.GetTimestamp();
            ClassicUO.Renderer.AssetSignal.Published();

            long signalTs = AssetWake.BeginDraw();
            signalTs.Should().BeGreaterOrEqualTo(before);
            AssetWake.EndDraw(false, 1016);

            AssetWake.LastIncomplete.Should().BeFalse();
        }

        [Fact]
        public void On_CompletionDuringTheIncompleteDraw_IsStillAChangeWithoutAWake()
        {
            AssetWake.OverrideForTests = true;
            AssetWake.BeginDraw();
            ClassicUO.Renderer.AssetSignal.Published(); // not armed yet: no wake, but the loop sees the count before it waits
            AssetWake.EndDraw(true, 1000);

            AssetWake.ChangeDue.Should().BeTrue();
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void IncompleteFrame_DeferredUploads_ScheduleTheirResumeInsteadOfTheFallback(bool on)
        {
            AssetWake.OverrideForTests = on;
            AssetWake.BeginDraw();
            AssetWake.EndDraw(true, 1000, 1008);

            AssetWake.FallbackTick.Should().Be(on ? 1008 : long.MaxValue);
            AssetWake.FallbackScheduled.Should().Be(on);

            // a resume later than the fallback: the fallback, not scheduled
            AssetWake.BeginDraw();
            AssetWake.EndDraw(true, 2000, 2000 + AssetWake.FallbackMs + 5);
            AssetWake.FallbackTick.Should().Be(on ? 2000 + AssetWake.FallbackMs : long.MaxValue);
            AssetWake.FallbackScheduled.Should().BeFalse();
        }

#if CUO_DEVTOOLS
        [Fact]
        public void Check_LateOnlyPastOneIntervalPlusSlack()
        {
            long f = Stopwatch.Frequency;
            AssetWakeCheck.IsLate(0, f, 16.7, f).Should().BeFalse();
            AssetWakeCheck.IsLate(f, f + f * 18 / 1000, 16.7, f).Should().BeFalse();
            AssetWakeCheck.IsLate(f, f + f * 19 / 1000, 16.7, f).Should().BeTrue();
        }
#endif
    }
}
