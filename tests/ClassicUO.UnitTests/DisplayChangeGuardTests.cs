using ClassicUO.Configuration;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;
using static SDL3.SDL;

namespace ClassicUO.UnitTests
{
    // display_change_guard: back-buffer sizes clamped to the window's display (DisplaySizeLimit) and presents/resizes held while
    // the display set changes (DisplaySettle). Each switch-dependent rule is checked with the switch off (no effect) and on.
    public class DisplayChangeGuardTests
    {
        // the 2026-12-03 repro: only a 2560x1440 virtual display left, a 960x720 window asked for 3840x2160
        private static readonly Rectangle Virtual = new(0, 0, 2560, 1440);
        private static readonly Rectangle VirtualUsable = new(0, 0, 2560, 1400); // less a 40 px taskbar
        private const int Borders = 16, Caption = 39; // left + right, top + bottom

        [Fact]
        public void Setting_DefaultsOff()
        {
            new Settings().DisplayChangeGuard.Should().BeFalse();
        }

        [Fact]
        public void Limit_BorderedWindow_IsTheUsableAreaLessTheBorders()
        {
            Point limit = DisplaySizeLimit.Limit(Virtual, VirtualUsable, false, Borders, Caption, 1f, 640, 480);

            limit.Should().Be(new Point(2560 - Borders, 1400 - Caption));
        }

        [Fact]
        public void Limit_FramelessWindow_IsTheWholeDisplay()
        {
            DisplaySizeLimit.Limit(Virtual, VirtualUsable, true, Borders, Caption, 1f, 640, 480).Should().Be(new Point(2560, 1440));
        }

        [Fact]
        public void Limit_ScalesByPixelDensity()
        {
            DisplaySizeLimit.Limit(Virtual, VirtualUsable, true, 0, 0, 2f, 0, 0).Should().Be(new Point(5120, 2880));
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-1f)]
        [InlineData(float.NaN)]
        public void Limit_BadPixelDensity_CountsAsOne(float density)
        {
            DisplaySizeLimit.Limit(Virtual, VirtualUsable, true, 0, 0, density, 0, 0).Should().Be(new Point(2560, 1440));
        }

        [Fact]
        public void Limit_NeverBelowTheWindowMinimum()
        {
            var tiny = new Rectangle(0, 0, 800, 600);

            DisplaySizeLimit.Limit(tiny, tiny, false, Borders, Caption, 1f, 1024, 768).Should().Be(new Point(1024, 768));
        }

        [Fact]
        public void Limit_NoUsableBounds_FallsBackToTheDisplay()
        {
            DisplaySizeLimit.Limit(Virtual, Rectangle.Empty, false, Borders, Caption, 1f, 0, 0)
                .Should().Be(new Point(2560 - Borders, 1440 - Caption));
        }

        [Fact]
        public void Limit_NoDisplay_IsNoLimit()
        {
            Point limit = DisplaySizeLimit.Limit(Rectangle.Empty, Rectangle.Empty, false, Borders, Caption, 1f, 640, 480);
            int w = 3840, h = 2160;

            limit.Should().Be(Point.Zero);
            DisplaySizeLimit.Clamp(ref w, ref h, limit).Should().BeFalse();
            (w, h).Should().Be((3840, 2160));
        }

        [Fact]
        public void Clamp_TheReproRequest_FitsTheVirtualDisplay()
        {
            int w = 3840, h = 2160;

            DisplaySizeLimit.Clamp(ref w, ref h, new Point(2544, 1361)).Should().BeTrue();
            (w, h).Should().Be((2544, 1361));
        }

        [Fact]
        public void Clamp_OneAxisOnly()
        {
            int w = 1280, h = 2000;

            DisplaySizeLimit.Clamp(ref w, ref h, new Point(2544, 1361)).Should().BeTrue();
            (w, h).Should().Be((1280, 1361));
        }

        [Fact]
        public void Clamp_ASizeThatFits_IsUnchanged()
        {
            int w = 960, h = 720;

            DisplaySizeLimit.Clamp(ref w, ref h, new Point(2544, 1361)).Should().BeFalse();
            (w, h).Should().Be((960, 720));
        }

        [Fact]
        public void Settle_WaitsForTheQuietPeriodAfterTheLastEvent()
        {
            var settle = new DisplaySettle();

            settle.Poll(0).Should().Be(DisplaySettleStep.None);
            settle.Changing.Should().BeFalse();

            settle.NoteChange(1000, displaySet: true);
            settle.NoteChange(1800, displaySet: true); // a second event extends the change
            settle.Changing.Should().BeTrue();
            settle.HoldsPresents.Should().BeTrue();
            settle.Changes.Should().Be(2);

            settle.Poll(1000 + DisplaySettle.SettleMs).Should().Be(DisplaySettleStep.None);
            settle.Poll(1800 + DisplaySettle.SettleMs - 1).Should().Be(DisplaySettleStep.None);
            settle.Poll(1800 + DisplaySettle.SettleMs).Should().Be(DisplaySettleStep.Settled);
            settle.Changing.Should().BeFalse();
            settle.HoldsPresents.Should().BeFalse();
            settle.Poll(1800 + DisplaySettle.SettleMs + 1).Should().Be(DisplaySettleStep.None); // once

            settle.TakeChanges().Should().Be(2);
            settle.Changes.Should().Be(0);
        }

        // L6: a drag to another monitor (the display set unchanged) settles quickly and does not hold presents
        [Fact]
        public void Settle_WindowOnlyChange_IsShortAndDoesNotHoldPresents()
        {
            var settle = new DisplaySettle();
            settle.NoteChange(1000, displaySet: false);

            settle.Changing.Should().BeTrue();
            settle.HoldsPresents.Should().BeFalse();
            settle.HoldPresent(true, true, false, false, false, false).Should().BeFalse();
            settle.DeferResize(true, applyDue: false).Should().BeTrue(); // the reset still waits
            settle.Poll(1000 + DisplaySettle.WindowSettleMs - 1).Should().Be(DisplaySettleStep.None);
            settle.Poll(1000 + DisplaySettle.WindowSettleMs).Should().Be(DisplaySettleStep.Settled);
        }

        // L6: a display event during a window change makes it a full display-set change
        [Fact]
        public void Settle_DisplayEventDuringAWindowChange_UpgradesToTheFullSettle()
        {
            var settle = new DisplaySettle();
            settle.NoteChange(1000, displaySet: false);
            settle.NoteChange(1100, displaySet: true);

            settle.HoldsPresents.Should().BeTrue();
            settle.Poll(1100 + DisplaySettle.WindowSettleMs).Should().Be(DisplaySettleStep.None);
            settle.Poll(1100 + DisplaySettle.SettleMs).Should().Be(DisplaySettleStep.Settled);

            // the next change starts as a window change again
            settle.NoteChange(5000, displaySet: false);
            settle.HoldsPresents.Should().BeFalse();
        }

        // M2: events that never stop cannot hold presents for more than MaxHoldMs; then they pass through until quiet
        [Fact]
        public void Settle_EventsThatNeverStop_AreCappedThenPassThroughUntilQuiet()
        {
            var settle = new DisplaySettle();
            long t = 0;

            for (; t < DisplaySettle.MaxHoldMs; t += 1000)
            {
                settle.NoteChange(t, displaySet: true);
                settle.Poll(t).Should().Be(DisplaySettleStep.None);
            }

            settle.NoteChange(t, displaySet: true);
            settle.Poll(t).Should().Be(DisplaySettleStep.Capped);
            settle.Changing.Should().BeFalse();
            settle.HoldsPresents.Should().BeFalse();
            settle.PassThrough.Should().BeTrue();
            settle.HoldPresent(true, true, false, false, false, false).Should().BeFalse();
            settle.DeferResize(true, applyDue: false).Should().BeFalse();

            // still flapping: noted, but no new hold
            settle.NoteChange(t + 1000, displaySet: true);
            settle.Changing.Should().BeFalse();
            settle.Poll(t + 1000 + DisplaySettle.SettleMs - 1).Should().Be(DisplaySettleStep.None);
            settle.PassThrough.Should().BeTrue();

            settle.Poll(t + 1000 + DisplaySettle.SettleMs).Should().Be(DisplaySettleStep.Quiet);
            settle.PassThrough.Should().BeFalse();

            // the next change is held again
            settle.NoteChange(t + 10_000, displaySet: true);
            settle.HoldsPresents.Should().BeTrue();
        }

        [Fact]
        public void Settle_TheCapCountsFromTheFirstEventOfTheChange()
        {
            var settle = new DisplaySettle();
            settle.NoteChange(0, displaySet: true);
            settle.Poll(DisplaySettle.SettleMs).Should().Be(DisplaySettleStep.Settled);

            settle.NoteChange(20_000, displaySet: true);
            settle.NoteChange(20_000 + DisplaySettle.MaxHoldMs - 1, displaySet: true);
            settle.Poll(20_000 + DisplaySettle.MaxHoldMs - 1).Should().Be(DisplaySettleStep.None);
            settle.Poll(20_000 + DisplaySettle.MaxHoldMs).Should().Be(DisplaySettleStep.Capped);
        }

        // R1: one event every 1.6 s settles each change before the next starts; the cap still counts from the run's start
        [Fact]
        public void Settle_EventsJustOverTheSettlePeriod_AreStillCapped()
        {
            var settle = new DisplaySettle();
            const int Spacing = DisplaySettle.SettleMs + 100;
            DisplaySettleStep last = DisplaySettleStep.None;
            long t;

            for (t = 0; t <= DisplaySettle.MaxHoldMs + Spacing && last != DisplaySettleStep.Capped; t += 50)
            {
                if (t % Spacing == 0)
                {
                    settle.NoteChange(t, displaySet: true);
                }

                last = settle.Poll(t);
            }

            last.Should().Be(DisplaySettleStep.Capped);
            (t - 50).Should().BeLessThan(DisplaySettle.MaxHoldMs + Spacing);
            settle.PassThrough.Should().BeTrue();
            settle.HoldsPresents.Should().BeFalse();
        }

        // R1: a change after a real quiet gap (at least SettleMs since the last settle) gets a fresh cap
        [Fact]
        public void Settle_ANewChangeAfterAQuietGap_GetsAFreshCap()
        {
            var settle = new DisplaySettle();
            settle.NoteChange(0, displaySet: true);
            settle.NoteChange(6000, displaySet: true);
            settle.Poll(6000 + DisplaySettle.SettleMs).Should().Be(DisplaySettleStep.Settled);

            long start = 6000 + 2 * DisplaySettle.SettleMs; // quiet for SettleMs after the settle
            settle.NoteChange(start, displaySet: true);
            settle.NoteChange(start + DisplaySettle.MaxHoldMs - 1, displaySet: true);
            settle.Poll(start + DisplaySettle.MaxHoldMs - 1).Should().Be(DisplaySettleStep.None);
            settle.Poll(start + DisplaySettle.MaxHoldMs).Should().Be(DisplaySettleStep.Capped);
        }

        // R1: just under that gap the run goes on, so the cap comes from the earlier change's start
        [Fact]
        public void Settle_AChangeRightAfterASettle_ContinuesTheRunForTheCap()
        {
            var settle = new DisplaySettle();
            settle.NoteChange(0, displaySet: true);
            settle.NoteChange(6000, displaySet: true);
            settle.Poll(6000 + DisplaySettle.SettleMs).Should().Be(DisplaySettleStep.Settled);

            long next = 6000 + 2 * DisplaySettle.SettleMs - 1;
            settle.NoteChange(next, displaySet: true);
            settle.Poll(next + 1).Should().Be(DisplaySettleStep.Capped); // 0 + MaxHoldMs is already past
        }

        [Fact]
        public void Settle_KeepsTheLastResizeRequest()
        {
            var settle = new DisplaySettle();
            settle.NoteChange(0, displaySet: true);
            settle.SetPending(3840, 2160, viaClientSize: true);
            settle.SetPending(1920, 1080, viaClientSize: false);

            settle.HasPending.Should().BeTrue();
            settle.TakePending(out int w, out int h, out bool via).Should().BeTrue();
            (w, h, via).Should().Be((1920, 1080, false));
            settle.TakePending(out _, out _, out _).Should().BeFalse();
        }

        [Fact]
        public void Reset_DropsTheChangeThePassThroughAndTheHeldResize()
        {
            var settle = new DisplaySettle();
            settle.NoteChange(0, displaySet: true);
            settle.NoteChange(DisplaySettle.MaxHoldMs, displaySet: true);
            settle.Poll(DisplaySettle.MaxHoldMs).Should().Be(DisplaySettleStep.Capped);
            settle.NoteChange(DisplaySettle.MaxHoldMs + 1, displaySet: true);
            settle.SetPending(3840, 2160, viaClientSize: false);

            settle.Reset();

            settle.Changing.Should().BeFalse();
            settle.PassThrough.Should().BeFalse();
            settle.HasPending.Should().BeFalse();
            settle.Changes.Should().Be(0);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DeferResize_OnlyWithTheSwitchOn(bool guardOn)
        {
            var settle = new DisplaySettle();

            settle.DeferResize(guardOn, applyDue: false).Should().BeFalse();
            settle.DeferResize(guardOn, applyDue: true).Should().Be(guardOn); // settled, but no output yet

            settle.NoteChange(0, displaySet: true);
            settle.DeferResize(guardOn, applyDue: false).Should().Be(guardOn);
        }

        // M1: only explicit sizes are clamped or held; the window's own size is applied as it is, or left to the settle's sync
        [Theory]
        // changing, applyDue, explicitSize, expected with the switch on
        [InlineData(false, false, true, (int)ResizeAction.ApplyClamped)]
        [InlineData(false, false, false, (int)ResizeAction.Apply)]
        [InlineData(true, false, true, (int)ResizeAction.Hold)]
        [InlineData(true, false, false, (int)ResizeAction.LeaveToSync)]
        [InlineData(false, true, true, (int)ResizeAction.Hold)]
        [InlineData(false, true, false, (int)ResizeAction.LeaveToSync)]
        public void DecideResize_PerSwitchState(bool changing, bool applyDue, bool explicitSize, int expectedOn)
        {
            var settle = new DisplaySettle();

            if (changing)
            {
                settle.NoteChange(0, displaySet: true);
            }

            settle.DecideResize(false, applyDue, explicitSize).Should().Be(ResizeAction.Apply);
            settle.DecideResize(true, applyDue, explicitSize).Should().Be((ResizeAction)expectedOn);
        }

        // M1: the settle that follows the screens going off must not shrink a window the OS holds above the new display
        [Fact]
        public void DecideResize_TheSettleSyncOfALargeWindowIsNotClamped()
        {
            var settle = new DisplaySettle();
            settle.NoteChange(0, displaySet: true);
            settle.Poll(DisplaySettle.SettleMs).Should().Be(DisplaySettleStep.Settled);

            settle.DecideResize(true, applyDue: false, explicitSize: false).Should().Be(ResizeAction.Apply);
        }

        // L1: with the switch off a caller resizes the viewport even when the reset was skipped (a lost device), as before
        [Theory]
        [InlineData(false, false, true)]
        [InlineData(false, true, true)]
        [InlineData(true, false, false)]
        [InlineData(true, true, true)]
        public void CallerContinues_OffAlwaysAsBase(bool guardOn, bool applied, bool expected)
        {
            DisplaySettle.CallerContinues(guardOn, applied).Should().Be(expected);
        }

        [Theory]
        // hasOutput, changing, minimized, occluded, hidden, automation, expected (with the switch on)
        [InlineData(false, true, false, false, false, false, true)]
        [InlineData(false, false, false, false, false, false, true)]
        [InlineData(true, false, false, false, false, false, false)]
        [InlineData(true, true, false, false, false, false, true)]
        [InlineData(true, false, true, false, false, false, true)]
        [InlineData(true, false, false, true, false, false, true)]
        [InlineData(true, false, false, false, true, false, true)]
        [InlineData(true, false, true, true, true, true, false)] // automation ignores the window flags
        [InlineData(false, false, false, false, false, true, true)] // but not a missing output
        [InlineData(true, true, false, false, false, true, true)] // nor a changing display set
        public void HoldPresent_PerSwitchState(bool hasOutput, bool changing, bool minimized, bool occluded, bool hidden, bool automation,
            bool expectedOn)
        {
            var settle = new DisplaySettle();

            if (changing)
            {
                settle.NoteChange(0, displaySet: true);
            }

            settle.HoldPresent(false, hasOutput, minimized, occluded, hidden, automation).Should().BeFalse();
            settle.HoldPresent(true, hasOutput, minimized, occluded, hidden, automation).Should().Be(expectedOn);
        }

        [Theory]
        [InlineData(SDL_EventType.SDL_EVENT_DISPLAY_ADDED, false, (int)DisplayEventAction.DisplaySet)]
        [InlineData(SDL_EventType.SDL_EVENT_DISPLAY_REMOVED, false, (int)DisplayEventAction.DisplaySet)]
        [InlineData(SDL_EventType.SDL_EVENT_DISPLAY_MOVED, false, (int)DisplayEventAction.DisplaySet)]
        [InlineData(SDL_EventType.SDL_EVENT_DISPLAY_ORIENTATION, false, (int)DisplayEventAction.DisplaySet)]
        [InlineData(SDL_EventType.SDL_EVENT_DISPLAY_DESKTOP_MODE_CHANGED, false, (int)DisplayEventAction.DisplaySet)]
        [InlineData(SDL_EventType.SDL_EVENT_DISPLAY_CURRENT_MODE_CHANGED, false, (int)DisplayEventAction.DisplaySet)]
        [InlineData(SDL_EventType.SDL_EVENT_DISPLAY_CONTENT_SCALE_CHANGED, false, (int)DisplayEventAction.DisplaySet)]
        [InlineData(SDL_EventType.SDL_EVENT_DISPLAY_USABLE_BOUNDS_CHANGED, false, (int)DisplayEventAction.DisplaySet)]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_CHANGED, false, (int)DisplayEventAction.WindowDrop)]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED, false, (int)DisplayEventAction.Window)]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_RESIZED, false, (int)DisplayEventAction.NotHandled)]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_RESIZED, true, (int)DisplayEventAction.ResizeDrop)]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED, true, (int)DisplayEventAction.NotHandled)]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_EXPOSED, true, (int)DisplayEventAction.NotHandled)]
        [InlineData(SDL_EventType.SDL_EVENT_KEY_DOWN, true, (int)DisplayEventAction.NotHandled)]
        public void Classify_PerSwitchState(SDL_EventType type, bool deferring, int expectedOn)
        {
            DisplaySettle.Classify(false, (uint)type, deferring, false, true).Should().Be(DisplayEventAction.NotHandled);
            DisplaySettle.Classify(true, (uint)type, deferring, false, true).Should().Be((DisplayEventAction)expectedOn);
        }

        // L6: the scale event SDL raises at startup, or with the effective scale unchanged, is not a change
        [Fact]
        public void Classify_ScaleEventWithoutAScaleChange_IsNotHandled()
        {
            uint type = (uint)SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED;

            DisplaySettle.Classify(false, type, false, false, false).Should().Be(DisplayEventAction.NotHandled);
            DisplaySettle.Classify(true, type, false, false, false).Should().Be(DisplayEventAction.NotHandled);
        }

        // M2: after a capped hold, display changes get the usual handling (FNA sees them) but are still noted
        [Theory]
        [InlineData(SDL_EventType.SDL_EVENT_DISPLAY_ADDED, (int)DisplayEventAction.PassThrough)]
        [InlineData(SDL_EventType.SDL_EVENT_DISPLAY_CURRENT_MODE_CHANGED, (int)DisplayEventAction.PassThrough)]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_CHANGED, (int)DisplayEventAction.PassThrough)]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED, (int)DisplayEventAction.PassThrough)]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_RESIZED, (int)DisplayEventAction.NotHandled)]
        public void Classify_InPassThrough(SDL_EventType type, int expectedOn)
        {
            DisplaySettle.Classify(false, (uint)type, false, true, true).Should().Be(DisplayEventAction.NotHandled);
            DisplaySettle.Classify(true, (uint)type, false, true, true).Should().Be((DisplayEventAction)expectedOn);
        }
    }
}
