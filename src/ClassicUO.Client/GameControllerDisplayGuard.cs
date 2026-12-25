// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using ClassicUO.Graphics;
using ClassicUO.Host;
using static SDL3.SDL;

namespace ClassicUO
{
    // Display change guard (DisplayChangeGuard.cs): explicit sizes clamped to the window's display, presents held while there is
    // nothing to present to, and back-buffer resets deferred until the displays settle.
    internal unsafe partial class GameController
    {
        private readonly DisplaySettle _displaySettle = new DisplaySettle();
        private bool _displayHasOutput = true;
        private long _displayOutputRecheckMs;
        private volatile bool _displayApplyDue;
        private volatile bool _displayScaleDeferred, _displayAdapterDeferred;
        private int _displayScaleFromWidth, _displayScaleFromHeight;
        private int _settledWidth, _settledHeight; // the client size at the last settled scale
        private volatile bool _windowMoved; // or resized, since the last Update
        private uint _lastingDpi; // Windows' DPI of a window that was not at SDL's scale in the last such Update; or 0
        private bool _displayHolding;

        /// <summary>Event filter part. True when the guard handled the event; <paramref name="keep"/> false drops it before FNA
        /// sees it (DisplaySettle.Classify).</summary>
        private bool DisplayGuardEvent(SDL_Event* sdlEvent, out bool keep)
        {
            keep = true;
            uint type = sdlEvent->type;
            // SDL raises the scale event at startup (before _displayScale is set) and when the effective scale is unchanged;
            // ApplyDisplayScaleChange ignores those, so they are not a change
            bool scaleChanged = type != (uint)SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED
                || (_displayScale != 0 && _displayScale != DpiScale);
            DisplayEventAction action = DisplaySettle.Classify(type, _displaySettle.DeferResize(_displayApplyDue),
                _displaySettle.PassThrough, scaleChanged);

            if (action == DisplayEventAction.NotHandled)
            {
                return false;
            }

            if (action == DisplayEventAction.ResizeDrop)
            {
                _windowSizeDirty = true;
                keep = false;

                return true;
            }

            long now = Environment.TickCount64;

            if (action == DisplayEventAction.PassThrough)
            {
                _displaySettle.NoteChange(now, displaySet: true);

                return false; // the usual handling
            }

            if (type == (uint)SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_CHANGED)
            {
                _displayAdapterDeferred = true;
                DeferDisplayScaleChange();
            }
            else if (type == (uint)SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED)
            {
                DeferDisplayScaleChange();
            }

            _displaySettle.NoteChange(now, displaySet: action == DisplayEventAction.DisplaySet);
            keep = action != DisplayEventAction.WindowDrop;

            return true;
        }

        // The DPI rescale starts from the client size before the change. On Windows that is not always the size at the scale
        // event: Windows may have told the window its new DPI earlier, and since 3.4.22 SDL scales a resizable window then, so
        // the ratio would come on top of that.
        private void DeferDisplayScaleChange()
        {
            if (!_displayScaleDeferred)
            {
                if (WindowSizing.SystemDpi(Window.Handle) == 0)
                {
                    NoteSettledSize();
                }

                (_displayScaleFromWidth, _displayScaleFromHeight) = (_settledWidth, _settledHeight);
                _displayScaleDeferred = true;
            }
        }

        // The size counts while Windows and SDL agree about the scale and no change of it waits: a resize outside that can be SDL's
        // own, for a scale event that is still to come. SDL's comes with the new DPI, so in the same turn. Later ones are the
        // player's: the two disagree for as long as the window lies across two displays (Windows goes by the half of the window,
        // SDL by four fifths). Our own rescale is to SDL's scale, so its size counts too.
        private void NoteSettledSize(bool resized = false, bool rescaled = false)
        {
            if (!_displayScaleDeferred && (ScalesAgree(out uint dpi) || rescaled || (resized && dpi == _lastingDpi)))
            {
                Rectangle client = Window.ClientBounds;
                (_settledWidth, _settledHeight) = (client.Width, client.Height);
            }
        }

        // Windows' DPI of the window and SDL's scale of its display; always on other systems
        private bool ScalesAgree(out uint dpi)
        {
            dpi = WindowSizing.SystemDpi(Window.Handle);

            return dpi == 0 || dpi == (uint)Math.Round(Window.DisplayScale * 96);
        }

        /// <summary>Start of Update: settles a display change and applies what it held once the window has an output.</summary>
        private void DisplayGuardUpdate()
        {
            long now = Environment.TickCount64;

            if (_windowMoved)
            {
                _windowMoved = false;
                _lastingDpi = ScalesAgree(out uint dpi) ? 0 : dpi;
            }

            switch (_displaySettle.Poll(now))
            {
                case DisplaySettleStep.Settled:
                {
                    int changes = _displaySettle.TakeChanges();
                    RefreshDisplayOutput(now);
                    _displayApplyDue = true;
                    Log.Info($"[display] displays stable after {changes} change(s); window output {(_displayHasOutput ? "present" : "missing: presents stay held")}");

                    break;
                }
                case DisplaySettleStep.Capped:
                {
                    int changes = _displaySettle.TakeChanges();
                    RefreshDisplayOutput(now);
                    _displayApplyDue = true;
                    Log.Warn($"[display] display events kept arriving for {DisplaySettle.MaxHoldMs} ms ({changes} change(s)): applying what was held and presenting; display events get the usual handling until they stop for {DisplaySettle.SettleMs} ms (window output {(_displayHasOutput ? "present" : "missing")})");

                    break;
                }
                case DisplaySettleStep.Quiet:
                    _displaySettle.TakeChanges();
                    Log.Info($"[display] display events stopped for {DisplaySettle.SettleMs} ms: display changes are held again");

                    break;

                default:
                    if (!_displayHasOutput && !_displaySettle.Changing && now >= _displayOutputRecheckMs)
                    {
                        RefreshDisplayOutput(now);

                        if (_displayHasOutput)
                        {
                            Log.Info("[display] the window has an output again");
                        }
                    }

                    break;
            }

            if (!_displayApplyDue || _displaySettle.Changing || !_displayHasOutput)
            {
                return;
            }

            // SDL has its scale event, but Windows has not told the window yet: SDL would scale it after our rescale. Ends with
            // pass-through at the latest.
            if (_displayScaleDeferred && _displaySettle.PassThrough && !ScalesAgree(out _))
            {
                return;
            }

            _displayApplyDue = false;
            ApplyHeldDisplayWork();
        }

        // What a change held: the adapter reset first, because FNA centres the window at every size change on the adapter's
        // display, and with the old adapter the rescale would send the window back to the display it came from (one more device
        // reset per change of display). Then the DPI rescale, the explicit resize, and the back buffer synced to the window
        // (the OS may have moved or resized it meanwhile).
        private void ApplyHeldDisplayWork()
        {
            float scale = _displayScale;

            if (_displayAdapterDeferred)
            {
                _displayAdapterDeferred = false;
                ResetAdapterForWindowDisplay();
            }

            if (_displayScaleDeferred)
            {
                _displayScaleDeferred = false;
                ApplyDisplayScaleChange(_displayScaleFromWidth, _displayScaleFromHeight);
            }

            if (_displaySettle.TakePending(out int width, out int height, out bool viaClientSize))
            {
                if (viaClientSize)
                {
                    WindowOnClientSizeChanged(width, height, explicitSize: true);
                }
                else
                {
                    SetWindowSize(width, height);
                }
            }

            SyncBackBufferToWindow();
            NoteSettledSize(rescaled: _displayScale != scale);
        }

        private void RefreshDisplayOutput(long now)
        {
            _displayOutputRecheckMs = now + 1000;
            uint display = SDL_GetDisplayForWindow(Window.Handle);
            _displayHasOutput = display != 0 && SDL_GetDisplayBounds(display, out SDL_Rect bounds) && bounds.w > 0 && bounds.h > 0;
        }

        /// <summary>Whether this frame must not present (Update treats it as a minimized window). Logs each change of state.</summary>
        private bool DisplayGuardHold()
        {
            var flags = (SDL_WindowFlags)SDL_GetWindowFlags(Window.Handle);
            bool minimized = (flags & SDL_WindowFlags.SDL_WINDOW_MINIMIZED) != 0;
            bool occluded = (flags & SDL_WindowFlags.SDL_WINDOW_OCCLUDED) != 0;
            bool hidden = (flags & SDL_WindowFlags.SDL_WINDOW_HIDDEN) != 0;
            bool hold = _displaySettle.HoldPresent(_displayHasOutput, minimized, occluded, hidden, FocusRule.Automation);

            if (hold != _displayHolding)
            {
                _displayHolding = hold;
                Log.Info(hold
                    ? $"[display] presents held (display changing {_displaySettle.Changing}, output {_displayHasOutput}, minimized {minimized}, occluded {occluded}, hidden {hidden})"
                    : "[display] presents resumed");
            }

            return hold;
        }

        void IHostedGame.DisplayChanged() => ResetAdapterForWindowDisplay();

        /// <summary>FNA resets the device for the new adapter when the window moves display (SDL3_FNAPlatform, window display
        /// changed); the guard drops that event and does the same here after the settle. With our host also for an event the
        /// guard lets through.</summary>
        private void ResetAdapterForWindowDisplay()
        {
            uint id = SDL_GetDisplayForWindow(Window.Handle);
            IntPtr list = SDL_GetDisplays(out int count);
            int index = -1;

            if (list != IntPtr.Zero)
            {
                for (int i = 0; i < count; i++)
                {
                    if (((uint*)list)[i] == id)
                    {
                        index = i;

                        break;
                    }
                }

                SDL_free(list);
            }

            DisplayMove move = GraphicsHost.CheckDisplay(index, count);

            if (move == DisplayMove.Unknown)
            {
                Log.Warn($"[display] no adapter for display {id} ({count} displays, {GraphicsHost.DisplayCount} adapters): adapter kept");
            }
            else if (move == DisplayMove.Moved && !GpuDeviceLost.IsLost)
            {
                Log.Info($"[display] window moved to display {id} (\"{GraphicsHost.DisplayName(index)}\"): device reset for the new adapter");
                GraphicsHost.MoveToDisplay(index);
            }
        }

        /// <summary>The window's display limit for an explicit back-buffer size of <paramref name="width"/> x
        /// <paramref name="height"/> (DisplaySizeLimit), logged; true when it clamped. No display: unchanged.</summary>
        private bool ClampToWindowDisplay(ref int width, ref int height)
        {
            IntPtr window = Window.Handle;
            uint display = SDL_GetDisplayForWindow(window);

            if (display == 0)
            {
                return false;
            }

            Rectangle full = SDL_GetDisplayBounds(display, out SDL_Rect f) ? new Rectangle(f.x, f.y, f.w, f.h) : Rectangle.Empty;
            Rectangle usable = SDL_GetDisplayUsableBounds(display, out SDL_Rect u) ? new Rectangle(u.x, u.y, u.w, u.h) : Rectangle.Empty;
            var flags = (SDL_WindowFlags)SDL_GetWindowFlags(window);
            bool frameless = (flags & (SDL_WindowFlags.SDL_WINDOW_BORDERLESS | SDL_WindowFlags.SDL_WINDOW_FULLSCREEN)) != 0;

            if (!SDL_GetWindowBordersSize(window, out int top, out int left, out int bottom, out int right))
            {
                top = left = bottom = right = 0;
            }

            float density = SDL_GetWindowPixelDensity(window);

            if (!SDL_GetWindowMinimumSize(window, out int minW, out int minH))
            {
                minW = minH = 0;
            }

            if (density > 0)
            {
                minW = (int)(minW * density);
                minH = (int)(minH * density);
            }

            Point limit = DisplaySizeLimit.Limit(full, usable, frameless, left + right, top + bottom, density, minW, minH);
            int w = width, h = height;

            if (!DisplaySizeLimit.Clamp(ref width, ref height, limit))
            {
                return false;
            }

            Log.Warn($"[display] window size {w}x{h} exceeds display {display} ({(frameless ? "bounds" : "usable bounds")} {(frameless ? full : usable).Width}x{(frameless ? full : usable).Height}, limit {limit.X}x{limit.Y}): clamped to {width}x{height}");

            return true;
        }
    }
}
