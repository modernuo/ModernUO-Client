// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Threading;
using Microsoft.Xna.Framework;
using static SDL3.SDL;

namespace ClassicUO
{
    /// <summary>
    /// display_change_guard: the largest back buffer the window's display can show. A bordered window's client area is held
    /// to the display's usable bounds less the window borders (the size a maximized window gets); a borderless or fullscreen
    /// window to the whole display. Sizes are in back-buffer pixels: SDL display bounds are in desktop units, scaled by the
    /// window's pixel density. The limit never drops below the window's minimum size, which SDL enforces anyway: a smaller
    /// back buffer than the window would be re-synced every frame (GameController.SyncBackBufferToWindow).
    /// </summary>
    internal static class DisplaySizeLimit
    {
        public static Point Limit(Rectangle displayBounds, Rectangle usableBounds, bool frameless, int borderWidth, int borderHeight,
            float pixelDensity, int minWidth, int minHeight)
        {
            Rectangle area = frameless || usableBounds.Width <= 0 || usableBounds.Height <= 0 ? displayBounds : usableBounds;

            if (area.Width <= 0 || area.Height <= 0)
            {
                return Point.Zero; // no display: no limit
            }

            float density = pixelDensity > 0 && float.IsFinite(pixelDensity) ? pixelDensity : 1f;
            int w = frameless ? area.Width : area.Width - Math.Max(0, borderWidth);
            int h = frameless ? area.Height : area.Height - Math.Max(0, borderHeight);
            w = (int)(w * density);
            h = (int)(h * density);

            return new Point(Math.Max(Math.Max(1, minWidth), w), Math.Max(Math.Max(1, minHeight), h));
        }

        /// <summary>Clamps the size to <paramref name="limit"/> (a zero limit means none); true when it changed.</summary>
        public static bool Clamp(ref int width, ref int height, Point limit)
        {
            if (limit.X <= 0 || limit.Y <= 0)
            {
                return false;
            }

            bool clamped = false;

            if (width > limit.X)
            {
                width = limit.X;
                clamped = true;
            }

            if (height > limit.Y)
            {
                height = limit.Y;
                clamped = true;
            }

            return clamped;
        }
    }

    /// <summary>
    /// display_change_guard: holds presents and back-buffer resets while the display set changes. A display added, removed,
    /// moved, re-moded or re-scaled, or the window moving to another display, starts (or extends) a change; it settles
    /// <see cref="SettleMs"/> after the last such event. While it is changing, resize requests are kept (the last one wins) and
    /// applied once at the settle; presents are held then, and while the window has no usable output or is minimized,
    /// occluded or hidden. 2026-12-03: a GPU client resized to more than the desktop right after the screens were unplugged
    /// lost its Vulkan device (gpufault.md, continuation 4); resetting into an output that is still changing is the
    /// suspected trigger.
    /// <para><see cref="NoteChange"/> may run on the SDL event-filter thread; the rest runs on the main thread.</para>
    /// </summary>
    internal sealed class DisplaySettle
    {
        public const int SettleMs = 1500;

        private long _lastChangeMs;
        private volatile bool _changing;
        private int _changes;
        private int _pendingWidth, _pendingHeight;

        public bool Changing => _changing;

        /// <summary>Display events since the last settle.</summary>
        public int Changes => Volatile.Read(ref _changes);

        public bool HasPending => _pendingWidth > 0 && _pendingHeight > 0;

        public void NoteChange(long nowMs)
        {
            Volatile.Write(ref _lastChangeMs, nowMs);
            Interlocked.Increment(ref _changes);
            _changing = true;
        }

        /// <summary>Call once per tick. True once, on the tick the change settles; the caller then applies what was held.</summary>
        public bool Poll(long nowMs)
        {
            if (!_changing || nowMs - Volatile.Read(ref _lastChangeMs) < SettleMs)
            {
                return false;
            }

            _changing = false;

            // an event that lands between the check and the clear starts a new change on the next poll
            if (nowMs - Volatile.Read(ref _lastChangeMs) < SettleMs)
            {
                _changing = true;

                return false;
            }

            return true;
        }

        /// <summary>Resets the event count after the settle has been logged.</summary>
        public int TakeChanges() => Interlocked.Exchange(ref _changes, 0);

        /// <summary>A resize asked for while the display changes, applied at the settle.</summary>
        public void SetPending(int width, int height)
        {
            _pendingWidth = width;
            _pendingHeight = height;
        }

        public bool TakePending(out int width, out int height)
        {
            width = _pendingWidth;
            height = _pendingHeight;
            _pendingWidth = _pendingHeight = 0;

            return width > 0 && height > 0;
        }

        /// <summary>Drops the change and the held resize (the switch was turned off meanwhile).</summary>
        public void Reset()
        {
            _changing = false;
            _pendingWidth = _pendingHeight = 0;
            Interlocked.Exchange(ref _changes, 0);
        }

        /// <summary>Whether this frame must not present. <paramref name="automation"/> (a DevBench or driver session) ignores
        /// the window state flags, as FocusRule does for focus, but not a changing display or a missing output. Off: never.</summary>
        public bool HoldPresent(bool guardOn, bool hasOutput, bool minimized, bool occluded, bool hidden, bool automation)
        {
            return guardOn && (_changing || !hasOutput || (!automation && (minimized || occluded || hidden)));
        }

        /// <summary>Whether a resize must wait for the settle: the display set changes, or it settled but what it held is not
        /// applied yet (no output). Off: never.</summary>
        public bool DeferResize(bool guardOn, bool applyDue) => guardOn && (_changing || applyDue);

        /// <summary>What the SDL event filter does with an event: the guard starts a change on display events and on the window
        /// changing display or display scale, and keeps FNA from resetting into a changing output (it drops the window
        /// display-changed event, and a resize while resizes are deferred). Off: <see cref="DisplayEventAction.NotHandled"/>.</summary>
        public static DisplayEventAction Classify(bool guardOn, uint type, bool deferringResizes)
        {
            if (!guardOn)
            {
                return DisplayEventAction.NotHandled;
            }

            if (type >= (uint)SDL_EventType.SDL_EVENT_DISPLAY_FIRST && type <= (uint)SDL_EventType.SDL_EVENT_DISPLAY_LAST)
            {
                // FNA only refreshes its adapter list for these (GraphicsAdapter.AdaptersChanged), no reset
                return DisplayEventAction.ChangeKeep;
            }

            return (SDL_EventType)type switch
            {
                SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_CHANGED => DisplayEventAction.ChangeDrop, // FNA resets the device for the new adapter
                SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED => DisplayEventAction.ChangeKeep,
                SDL_EventType.SDL_EVENT_WINDOW_RESIZED when deferringResizes => DisplayEventAction.ResizeDrop, // FNA resets the back buffer
                _ => DisplayEventAction.NotHandled,
            };
        }
    }

    internal enum DisplayEventAction
    {
        /// <summary>The usual handling (the switch is off, or the event is not a display change).</summary>
        NotHandled,
        /// <summary>A display change; FNA still sees the event.</summary>
        ChangeKeep,
        /// <summary>A display change FNA must not see (it would reset now); applied at the settle.</summary>
        ChangeDrop,
        /// <summary>A window resize while resizes are deferred: the back buffer is synced to the window at the settle.</summary>
        ResizeDrop,
    }
}
