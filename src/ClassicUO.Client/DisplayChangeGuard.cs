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
    /// display_change_guard: holds back-buffer resets (and presents, for a display-set change) while the displays change. A
    /// display added, removed, moved, re-moded or re-scaled starts (or extends) a display-set change: it settles
    /// <see cref="SettleMs"/> after the last event, and presents are held while it lasts. The window moving to another display
    /// or its effective scale changing, with the display set itself unchanged, starts a window change: it settles after
    /// <see cref="WindowSettleMs"/> and does not hold presents. While either lasts, explicit resize requests are kept (the last
    /// one wins) and applied once at the settle. A change that keeps being extended is cut off <see cref="MaxHoldMs"/> after
    /// its first event (a flapping TV, KVM or driver); a change that starts less than <see cref="SettleMs"/> after the previous
    /// one settled continues its run for the cap, so events spaced just over the settle period are cut off too; display events are then handled as without the guard until they stop
    /// for <see cref="SettleMs"/>. Presents are also held while the window has no usable output or is minimized, occluded or
    /// hidden. 2026-12-03: a GPU client resized to more than the desktop right after both screens were unplugged lost its
    /// Vulkan device (VK_ERROR_DEVICE_LOST); resetting into an output that is still changing is the suspected trigger.
    /// <para><see cref="NoteChange"/> may run on the SDL event-filter thread; the rest runs on the main thread.</para>
    /// </summary>
    internal sealed class DisplaySettle
    {
        public const int SettleMs = 1500;
        public const int WindowSettleMs = 250;
        public const int MaxHoldMs = 8000;

        private long _lastChangeMs, _firstChangeMs;
        private long _lastSettleMs = long.MinValue / 2;
        private int _changing, _displaySet, _passThrough;
        private int _changes;
        private int _pendingWidth, _pendingHeight;
        private bool _pendingViaClientSize;

        public bool Changing => Volatile.Read(ref _changing) != 0;

        /// <summary>A display-set change (not only the window's display) is in progress: presents are held.</summary>
        public bool HoldsPresents => Volatile.Read(ref _changing) != 0 && Volatile.Read(ref _displaySet) != 0;

        /// <summary>A hold was cut off at <see cref="MaxHoldMs"/> and display events have not stopped since: they get the usual
        /// handling.</summary>
        public bool PassThrough => Volatile.Read(ref _passThrough) != 0;

        /// <summary>Display events since the last settle.</summary>
        public int Changes => Volatile.Read(ref _changes);

        public bool HasPending => _pendingWidth > 0 && _pendingHeight > 0;

        /// <param name="displaySet">The display set changed (display events), not only the window's display or scale.</param>
        public void NoteChange(long nowMs, bool displaySet)
        {
            Volatile.Write(ref _lastChangeMs, nowMs);
            Interlocked.Increment(ref _changes);

            if (Volatile.Read(ref _passThrough) != 0)
            {
                return; // only the quiet period is tracked
            }

            if (displaySet)
            {
                Volatile.Write(ref _displaySet, 1);
            }

            if (Volatile.Read(ref _changing) == 0)
            {
                // a change right after the last settle is the same flapping run: the cap keeps counting from its start
                if (nowMs - Volatile.Read(ref _lastSettleMs) >= SettleMs)
                {
                    Volatile.Write(ref _firstChangeMs, nowMs);
                }

                Interlocked.Exchange(ref _changing, 1);
            }
        }

        /// <summary>Call once per tick. <see cref="DisplaySettleStep.Settled"/> or <see cref="DisplaySettleStep.Capped"/> once,
        /// on the tick the change ends; the caller then applies what was held.</summary>
        public DisplaySettleStep Poll(long nowMs)
        {
            if (Volatile.Read(ref _passThrough) != 0)
            {
                if (nowMs - Volatile.Read(ref _lastChangeMs) < SettleMs)
                {
                    return DisplaySettleStep.None;
                }

                Interlocked.Exchange(ref _passThrough, 0);

                return DisplaySettleStep.Quiet;
            }

            if (Volatile.Read(ref _changing) == 0)
            {
                return DisplaySettleStep.None;
            }

            int displaySet = Volatile.Read(ref _displaySet);
            int delay = displaySet != 0 ? SettleMs : WindowSettleMs;
            bool quiet = nowMs - Volatile.Read(ref _lastChangeMs) >= delay;
            bool capped = !quiet && nowMs - Volatile.Read(ref _firstChangeMs) >= MaxHoldMs;

            if (!quiet && !capped)
            {
                return DisplaySettleStep.None;
            }

            if (capped)
            {
                Interlocked.Exchange(ref _passThrough, 1);
            }

            Interlocked.Exchange(ref _displaySet, 0);
            Interlocked.Exchange(ref _changing, 0); // full fences: the re-read below cannot move above the clears

            // an event that landed between the check and the clears keeps the change going
            if (!capped && nowMs - Volatile.Read(ref _lastChangeMs) < delay)
            {
                Interlocked.Exchange(ref _displaySet, displaySet | Volatile.Read(ref _displaySet));
                Interlocked.Exchange(ref _changing, 1);

                return DisplaySettleStep.None;
            }

            Volatile.Write(ref _lastSettleMs, capped ? long.MinValue / 2 : nowMs); // after a cap, pass-through ends the run

            return capped ? DisplaySettleStep.Capped : DisplaySettleStep.Settled;
        }

        /// <summary>Resets the event count after the settle has been logged.</summary>
        public int TakeChanges() => Interlocked.Exchange(ref _changes, 0);

        /// <summary>An explicit resize asked for while the display changes, applied at the settle. <paramref name="viaClientSize"/>:
        /// it came through the client-size path (profile and full-size viewport), not SetWindowSize.</summary>
        public void SetPending(int width, int height, bool viaClientSize)
        {
            _pendingWidth = width;
            _pendingHeight = height;
            _pendingViaClientSize = viaClientSize;
        }

        public bool TakePending(out int width, out int height, out bool viaClientSize)
        {
            width = _pendingWidth;
            height = _pendingHeight;
            viaClientSize = _pendingViaClientSize;
            _pendingWidth = _pendingHeight = 0;
            _pendingViaClientSize = false;

            return width > 0 && height > 0;
        }

        /// <summary>Ends the change and the pass-through and drops the held resize (the switch was turned off; the caller takes
        /// the held resize first).</summary>
        public void Reset()
        {
            Interlocked.Exchange(ref _changing, 0);
            Interlocked.Exchange(ref _displaySet, 0);
            Interlocked.Exchange(ref _passThrough, 0);
            Volatile.Write(ref _lastSettleMs, long.MinValue / 2);
            _pendingWidth = _pendingHeight = 0;
            _pendingViaClientSize = false;
            Interlocked.Exchange(ref _changes, 0);
        }

        /// <summary>Whether this frame must not present. <paramref name="automation"/> (a DevBench or driver session) ignores
        /// the window state flags, as FocusRule does for focus, but not a display-set change or a missing output. A window-only
        /// change (a drag to another monitor) does not hold. Off: never.</summary>
        public bool HoldPresent(bool guardOn, bool hasOutput, bool minimized, bool occluded, bool hidden, bool automation)
        {
            return guardOn && (HoldsPresents || !hasOutput || (!automation && (minimized || occluded || hidden)));
        }

        /// <summary>Whether a resize must wait for the settle: a change is in progress, or it settled but what it held is not
        /// applied yet (no output). Off: never.</summary>
        public bool DeferResize(bool guardOn, bool applyDue) => guardOn && (Changing || applyDue);

        /// <summary>What a back-buffer resize does. An explicit size (SetWindowSize, the DevBench and driver winsize, the DPI
        /// rescale) is clamped to the window's display, or held for the settle. A size taken from the window itself (an OS or
        /// user resize, the settle sync, maximize, borderless) is applied as it is: the swapchain follows the window, so a
        /// smaller back buffer protects nothing, and pushing it to the window would shrink a window the OS holds (one spanning
        /// monitors, or one left on a small virtual display while the screens are off); while deferred it is left to the
        /// settle's sync. Off: always <see cref="ResizeAction.Apply"/>.</summary>
        public ResizeAction DecideResize(bool guardOn, bool applyDue, bool explicitSize)
        {
            if (!guardOn)
            {
                return ResizeAction.Apply;
            }

            if (DeferResize(true, applyDue))
            {
                return explicitSize ? ResizeAction.Hold : ResizeAction.LeaveToSync;
            }

            return explicitSize ? ResizeAction.ApplyClamped : ResizeAction.Apply;
        }

        /// <summary>Whether a resize caller goes on to resize the full-size viewport after <see cref="ResizeAction"/> applied
        /// nothing. Off: always, as before the guard (a reset skipped on a lost device still resized the viewport).</summary>
        public static bool CallerContinues(bool guardOn, bool applied) => applied || !guardOn;

        /// <summary>What the SDL event filter does with an event. The guard starts a display-set change on display events, and a
        /// window change on the window changing display or effective scale (<paramref name="scaleChanged"/>: SDL also raises
        /// the scale event at startup and when nothing changed). It keeps FNA from resetting into a changing output: it drops
        /// the window display-changed event, and a resize while resizes are deferred. In pass-through (<see cref="MaxHoldMs"/>
        /// reached) display events are only noted. Off: <see cref="DisplayEventAction.NotHandled"/>.</summary>
        public static DisplayEventAction Classify(bool guardOn, uint type, bool deferringResizes, bool passThrough, bool scaleChanged)
        {
            if (!guardOn)
            {
                return DisplayEventAction.NotHandled;
            }

            if (type >= (uint)SDL_EventType.SDL_EVENT_DISPLAY_FIRST && type <= (uint)SDL_EventType.SDL_EVENT_DISPLAY_LAST)
            {
                // FNA only refreshes its adapter list for these (GraphicsAdapter.AdaptersChanged), no reset
                return passThrough ? DisplayEventAction.PassThrough : DisplayEventAction.DisplaySet;
            }

            return (SDL_EventType)type switch
            {
                SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_CHANGED => passThrough ? DisplayEventAction.PassThrough : DisplayEventAction.WindowDrop, // FNA resets the device for the new adapter
                SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED when scaleChanged => passThrough ? DisplayEventAction.PassThrough : DisplayEventAction.Window,
                SDL_EventType.SDL_EVENT_WINDOW_RESIZED when deferringResizes => DisplayEventAction.ResizeDrop, // FNA resets the back buffer
                _ => DisplayEventAction.NotHandled,
            };
        }
    }

    internal enum DisplaySettleStep
    {
        None,
        /// <summary>The change settled: apply what was held.</summary>
        Settled,
        /// <summary>The change lasted <see cref="DisplaySettle.MaxHoldMs"/>: apply what was held; pass-through starts.</summary>
        Capped,
        /// <summary>Display events stopped for <see cref="DisplaySettle.SettleMs"/> after a cap: pass-through ends.</summary>
        Quiet,
    }

    internal enum ResizeAction
    {
        /// <summary>Applied at the size given.</summary>
        Apply,
        /// <summary>Clamped to the window's display, then applied.</summary>
        ApplyClamped,
        /// <summary>Kept and applied at the settle.</summary>
        Hold,
        /// <summary>Not applied: the settle syncs the back buffer to the window.</summary>
        LeaveToSync,
    }

    internal enum DisplayEventAction
    {
        /// <summary>The usual handling (the switch is off, or the event is not a display change).</summary>
        NotHandled,
        /// <summary>A display change after a capped hold: noted for the quiet period, then the usual handling.</summary>
        PassThrough,
        /// <summary>A display-set change; FNA still sees the event.</summary>
        DisplaySet,
        /// <summary>A window change (effective scale); FNA still sees the event.</summary>
        Window,
        /// <summary>A window change FNA must not see (it would reset now); applied at the settle.</summary>
        WindowDrop,
        /// <summary>A window resize while resizes are deferred: the back buffer is synced to the window at the settle.</summary>
        ResizeDrop,
    }
}
