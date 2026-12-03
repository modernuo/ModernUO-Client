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

            settle.Poll(0).Should().BeFalse();
            settle.Changing.Should().BeFalse();

            settle.NoteChange(1000);
            settle.NoteChange(1800); // a second event extends the change
            settle.Changing.Should().BeTrue();
            settle.Changes.Should().Be(2);

            settle.Poll(1000 + DisplaySettle.SettleMs).Should().BeFalse();
            settle.Poll(1800 + DisplaySettle.SettleMs - 1).Should().BeFalse();
            settle.Poll(1800 + DisplaySettle.SettleMs).Should().BeTrue();
            settle.Changing.Should().BeFalse();
            settle.Poll(1800 + DisplaySettle.SettleMs + 1).Should().BeFalse(); // once

            settle.TakeChanges().Should().Be(2);
            settle.Changes.Should().Be(0);
        }

        [Fact]
        public void Settle_KeepsTheLastResizeRequest()
        {
            var settle = new DisplaySettle();
            settle.NoteChange(0);
            settle.SetPending(3840, 2160);
            settle.SetPending(1920, 1080);

            settle.HasPending.Should().BeTrue();
            settle.TakePending(out int w, out int h).Should().BeTrue();
            (w, h).Should().Be((1920, 1080));
            settle.TakePending(out _, out _).Should().BeFalse();
        }

        [Fact]
        public void Reset_DropsTheChangeAndTheHeldResize()
        {
            var settle = new DisplaySettle();
            settle.NoteChange(0);
            settle.SetPending(3840, 2160);

            settle.Reset();

            settle.Changing.Should().BeFalse();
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

            settle.NoteChange(0);
            settle.DeferResize(guardOn, applyDue: false).Should().Be(guardOn);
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
        [InlineData(true, true, false, false, false, true, true)] // nor a changing display
        public void HoldPresent_PerSwitchState(bool hasOutput, bool changing, bool minimized, bool occluded, bool hidden, bool automation,
            bool expectedOn)
        {
            var settle = new DisplaySettle();

            if (changing)
            {
                settle.NoteChange(0);
            }

            settle.HoldPresent(false, hasOutput, minimized, occluded, hidden, automation).Should().BeFalse();
            settle.HoldPresent(true, hasOutput, minimized, occluded, hidden, automation).Should().Be(expectedOn);
        }

        [Theory]
        [InlineData(SDL_EventType.SDL_EVENT_DISPLAY_ADDED, false, (int)DisplayEventAction.ChangeKeep)]
        [InlineData(SDL_EventType.SDL_EVENT_DISPLAY_REMOVED, false, (int)DisplayEventAction.ChangeKeep)]
        [InlineData(SDL_EventType.SDL_EVENT_DISPLAY_MOVED, false, (int)DisplayEventAction.ChangeKeep)]
        [InlineData(SDL_EventType.SDL_EVENT_DISPLAY_ORIENTATION, false, (int)DisplayEventAction.ChangeKeep)]
        [InlineData(SDL_EventType.SDL_EVENT_DISPLAY_DESKTOP_MODE_CHANGED, false, (int)DisplayEventAction.ChangeKeep)]
        [InlineData(SDL_EventType.SDL_EVENT_DISPLAY_CURRENT_MODE_CHANGED, false, (int)DisplayEventAction.ChangeKeep)]
        [InlineData(SDL_EventType.SDL_EVENT_DISPLAY_CONTENT_SCALE_CHANGED, false, (int)DisplayEventAction.ChangeKeep)]
        [InlineData(SDL_EventType.SDL_EVENT_DISPLAY_USABLE_BOUNDS_CHANGED, false, (int)DisplayEventAction.ChangeKeep)]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_CHANGED, false, (int)DisplayEventAction.ChangeDrop)]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED, false, (int)DisplayEventAction.ChangeKeep)]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_RESIZED, false, (int)DisplayEventAction.NotHandled)]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_RESIZED, true, (int)DisplayEventAction.ResizeDrop)]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED, true, (int)DisplayEventAction.NotHandled)]
        [InlineData(SDL_EventType.SDL_EVENT_WINDOW_EXPOSED, true, (int)DisplayEventAction.NotHandled)]
        [InlineData(SDL_EventType.SDL_EVENT_KEY_DOWN, true, (int)DisplayEventAction.NotHandled)]
        public void Classify_PerSwitchState(SDL_EventType type, bool deferring, int expectedOn)
        {
            DisplaySettle.Classify(false, (uint)type, deferring).Should().Be(DisplayEventAction.NotHandled);
            DisplaySettle.Classify(true, (uint)type, deferring).Should().Be((DisplayEventAction)expectedOn);
        }
    }
}
