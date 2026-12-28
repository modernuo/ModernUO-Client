// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Host;
using ClassicUO.UnitTests.TestSupport;
using Xunit;
using static SDL3.SDL;
using static SDL3.SDL.SDL_EventType;

namespace ClassicUO.UnitTests.Host
{
    /// <summary>What the pump makes of each event, on a queue of the test's own. The real queue, the client's filter and FNA's
    /// pump are in <see cref="EventPumpSdlTests"/>.</summary>
    public sealed class EventPumpTests
    {
        private sealed class Host : ISdlEvents, IPumpTarget
        {
            public readonly Queue<SDL_EventType> Queue = new();
            public readonly List<string> Calls = new();
            public bool Records = true;

            public bool WindowResizable { get; set; } = true;
            public bool WindowHasSize { get; set; } = true;
            public uint Window; // the client's; the events are of window 0
            public bool IsMine(uint windowId) => windowId == Window;

            public bool Poll(out SDL_Event e)
            {
                e = default;

                if (!Queue.TryDequeue(out SDL_EventType type))
                {
                    return false;
                }

                e.type = (uint)type;

                return true;
            }

            public void ActiveChanged(bool active) => Note(active ? "active" : "inactive");
            public void WindowResized() => Note("resized");
            public void DisplayChanged() => Note("display");
            public void Screensaver(bool allowed) => Note(allowed ? "screensaver" : "no screensaver");

            private void Note(string call)
            {
                if (Records)
                {
                    Calls.Add(call);
                }
            }

            public bool Pump(params SDL_EventType[] events)
            {
                foreach (SDL_EventType type in events)
                {
                    Queue.Enqueue(type);
                }

                return new EventPump(this, this).Pump();
            }
        }

        [Fact]
        public void Focus_Changes_Active_And_The_Screensaver()
        {
            var host = new Host();

            Assert.True(host.Pump(SDL_EVENT_WINDOW_FOCUS_LOST, SDL_EVENT_WINDOW_FOCUS_GAINED));

            Assert.Equal(new[] { "inactive", "screensaver", "active", "no screensaver" }, host.Calls);
        }

        // queued before a new device took another window
        [Fact]
        public void Events_Of_Another_Window_Are_Dropped()
        {
            var host = new Host { Window = 1 };

            Assert.False(host.Pump(SDL_EVENT_WINDOW_FOCUS_LOST, SDL_EVENT_WINDOW_MOUSE_LEAVE, SDL_EVENT_WINDOW_RESIZED, SDL_EVENT_WINDOW_DISPLAY_CHANGED, SDL_EVENT_QUIT));

            Assert.Empty(host.Calls);
        }

        [Fact]
        public void The_Mouse_Over_The_Window_Changes_The_Screensaver_Only()
        {
            var host = new Host();

            host.Pump(SDL_EVENT_WINDOW_MOUSE_LEAVE, SDL_EVENT_WINDOW_MOUSE_ENTER);

            Assert.Equal(new[] { "screensaver", "no screensaver" }, host.Calls);
        }

        // the pump does not ask about the focus: that a window without it counts too is shown on a real one (EventPumpSdlTests)
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Resize_Counts_Only_When_Resizable(bool resizable)
        {
            var host = new Host { WindowResizable = resizable };

            host.Pump(SDL_EVENT_WINDOW_RESIZED);

            Assert.Equal(resizable ? new[] { "resized" } : Array.Empty<string>(), host.Calls);
        }

        [Fact]
        public void Resize_To_Zero_Reaches_No_Reset()
        {
            var host = new Host { WindowHasSize = false };
            host.Pump(SDL_EVENT_WINDOW_RESIZED);
            Assert.Empty(host.Calls);

            host.WindowHasSize = true;
            host.Pump(SDL_EVENT_WINDOW_RESIZED);
            Assert.Equal(new[] { "resized" }, host.Calls);
        }

        [Fact]
        public void Another_Display_Is_Passed_On()
        {
            var host = new Host();

            host.Pump(SDL_EVENT_WINDOW_DISPLAY_CHANGED);

            Assert.Equal(new[] { "display" }, host.Calls);
        }

        [Fact]
        public void Quit_Leaves_The_Pump_And_The_Tick_Finishes()
        {
            var host = new Host();

            // returns to the host, which finishes its turn; what came later waits, as with FNA
            Assert.False(host.Pump(SDL_EVENT_WINDOW_FOCUS_LOST, SDL_EVENT_QUIT, SDL_EVENT_WINDOW_FOCUS_GAINED));

            Assert.Equal(new[] { "inactive", "screensaver" }, host.Calls);
            Assert.Equal(new[] { SDL_EVENT_WINDOW_FOCUS_GAINED }, host.Queue);
        }

        // FNA draws and presents a frame, and waits, for each of these. That the client's filter marks a change for them is in
        // EventPumpSdlTests
        [Fact]
        public void Exposed_Draws_Nothing_Inside_The_Pump()
        {
            var host = new Host();

            Assert.True(host.Pump(SDL_EVENT_WINDOW_EXPOSED, SDL_EVENT_WINDOW_EXPOSED));

            Assert.Empty(host.Calls);
            Assert.Empty(host.Queue);
        }

        [Fact]
        public void All_Other_Events_Leave_The_Queue_Without_A_Call()
        {
            var host = new Host();
            var acted = new HashSet<SDL_EventType>
            {
                SDL_EVENT_QUIT, SDL_EVENT_WINDOW_FOCUS_GAINED, SDL_EVENT_WINDOW_FOCUS_LOST, SDL_EVENT_WINDOW_MOUSE_ENTER,
                SDL_EVENT_WINDOW_MOUSE_LEAVE, SDL_EVENT_WINDOW_RESIZED, SDL_EVENT_WINDOW_DISPLAY_CHANGED
            };

            foreach (SDL_EventType type in Enum.GetValues<SDL_EventType>())
            {
                if (!acted.Contains(type))
                {
                    host.Queue.Enqueue(type);
                }
            }

            Assert.True(host.Queue.Count > 80);
            Assert.True(host.Pump());
            Assert.Empty(host.Queue);
            Assert.Empty(host.Calls);
        }

        [Fact]
        public void A_Pump_Allocates_Nothing()
        {
            var host = new Host { Records = false };
            var pump = new EventPump(host, host);
            host.Queue.EnsureCapacity(16);

            AllocationAssert.Zero(() =>
            {
                for (int i = 0; i < 100; i++)
                {
                    host.Queue.Enqueue(SDL_EVENT_WINDOW_FOCUS_LOST);
                    host.Queue.Enqueue(SDL_EVENT_WINDOW_RESIZED);
                    host.Queue.Enqueue(SDL_EVENT_WINDOW_DISPLAY_CHANGED);
                    host.Queue.Enqueue(SDL_EVENT_MOUSE_MOTION);
                    host.Queue.Enqueue(SDL_EVENT_QUIT);
                    pump.Pump();
                    pump.Pump();
                }
            }, operationsPerBatch: 100);
        }
    }
}
