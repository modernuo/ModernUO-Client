// SPDX-License-Identifier: BSD-2-Clause

using static SDL3.SDL;

namespace ClassicUO.Host
{
    /// <summary>SDL's queue and what the pump asks about the window, so that tests can fill in both.</summary>
    internal interface ISdlEvents
    {
        /// <summary>SDL_PollEvent.</summary>
        bool Poll(out SDL_Event e);

        /// <summary>Now, not when the event was queued.</summary>
        bool WindowResizable { get; }

        /// <summary>Now; false when the window has no pixels, as on a display that is switched off.</summary>
        bool WindowHasSize { get; }

        /// <summary><see cref="HostWindow.IsMine"/>, now.</summary>
        bool IsMine(uint windowId);
    }

    internal sealed class SdlEvents : ISdlEvents
    {
        private readonly HostWindow _window;

        public SdlEvents(HostWindow window) => _window = window;

        public bool Poll(out SDL_Event e) => SDL_PollEvent(out e);

        public bool WindowResizable => _window.AllowUserResizing;
        public bool IsMine(uint windowId) => _window.IsMine(windowId);

        public bool WindowHasSize
        {
            get
            {
                _window.GetBackBufferSize(out int width, out int height);

                return width > 0 && height > 0;
            }
        }
    }

    /// <summary>What the host does on events. Called inside <see cref="EventPump.Pump"/>.</summary>
    internal interface IPumpTarget
    {
        /// <summary>The window got or lost the focus. Also when the host already took it for so: it starts as active, before
        /// the system says it. So the host compares, and tells the game of changes only.</summary>
        void ActiveChanged(bool active);

        /// <summary>The window has another size, and one that a back buffer can have. Also after a size the client asked for.</summary>
        void WindowResized();

        /// <summary>The window is mostly on another display.</summary>
        void DisplayChanged();

        /// <param name="allowed">Whether the system's screensaver may start.</param>
        void Screensaver(bool allowed);
    }

    /// <summary>
    /// Takes the events out of SDL's queue, once per turn before Update. Input is not handled here: the client's event filter
    /// (GameController.HandleSdlEvent) reads it when SDL queues an event. So the filter has seen all events of a pump before
    /// the pump looks at the first, and what the filter drops never comes here. Game thread.
    /// </summary>
    internal sealed class EventPump
    {
        private readonly ISdlEvents _events;
        private readonly IPumpTarget _target;

        public EventPump(ISdlEvents events, IPumpTarget target)
        {
            _events = events;
            _target = target;
        }

        /// <returns>False: the user or the system wants the program to end. The events behind that stay in the queue, and the
        /// next call would go on with them, so the host has to remember it.</returns>
        public bool Pump()
        {
            // Only SDL_PollEvent, until it says no. That makes the system's events come in (on macOS MacLoopWaiter's own wait
            // does too, but the poll must pump again) and ends SDL's poll cycle, so that the next call pumps anew. What arrives
            // during this pump stays queued for the next turn, as does what is behind a Quit.
            while (_events.Poll(out SDL_Event e))
            {
                // queued before a new device took another window (device_recreate)
                if ((SDL_EventType)e.type is >= SDL_EventType.SDL_EVENT_WINDOW_FIRST and <= SDL_EventType.SDL_EVENT_WINDOW_LAST && !_events.IsMine(e.window.windowID))
                {
                    continue;
                }

                switch ((SDL_EventType)e.type)
                {
                    case SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED:
                        _target.ActiveChanged(true);
                        _target.Screensaver(false);

                        break;

                    case SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST:
                        _target.ActiveChanged(false);
                        _target.Screensaver(true);

                        break;

                    case SDL_EventType.SDL_EVENT_WINDOW_MOUSE_ENTER:
                        _target.Screensaver(false);

                        break;

                    case SDL_EventType.SDL_EVENT_WINDOW_MOUSE_LEAVE:
                        _target.Screensaver(true);

                        break;

                    // Without the focus too. FNA drops those, and the game area then stays small when the window has no focus
                    // at login.
                    case SDL_EventType.SDL_EVENT_WINDOW_RESIZED when _events.WindowResizable && _events.WindowHasSize:
                        _target.WindowResized();

                        break;

                    case SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_CHANGED:
                        _target.DisplayChanged();

                        break;

                    // Not WINDOW_EXPOSED, for which FNA draws a frame here: the filter has marked a change. With present on change
                    // it is drawn at the next Update that may draw. With an fps cap, or inactive at the reduced rate, Update does not
                    // look at the mark, and the picture waits for the next frame of that rate (up to 100 ms).

                    case SDL_EventType.SDL_EVENT_QUIT:
                        return false;
                }
            }

            return true;
        }
    }
}
