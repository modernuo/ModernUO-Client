// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Configuration;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using static SDL3.SDL;

namespace ClassicUO
{
    // display_change_guard (DisplayChangeGuard.cs): sizes clamped to the window's display, presents held while there is nothing
    // to present to, and back-buffer resets deferred until the display set settles. With the switch off nothing here runs.
    internal unsafe partial class GameController
    {
        private readonly DisplaySettle _displaySettle = new DisplaySettle();
        private bool _displayHasOutput = true;
        private long _displayOutputRecheckMs;
        private volatile bool _displayApplyDue;
        private volatile bool _displayScaleDeferred, _displayAdapterDeferred;
        private bool _displayHolding;

        private static bool DisplayGuardOn => Settings.GlobalSettings.DisplayChangeGuard;

        /// <summary>Event filter part. True when the guard handled the event; <paramref name="keep"/> false drops it before FNA
        /// sees it (DisplaySettle.Classify).</summary>
        private bool DisplayGuardEvent(SDL_Event* sdlEvent, out bool keep)
        {
            keep = true;

            if (!DisplayGuardOn)
            {
                return false;
            }

            uint type = sdlEvent->type;
            DisplayEventAction action = DisplaySettle.Classify(true, type, _displaySettle.DeferResize(true, _displayApplyDue));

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

            if (type == (uint)SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_CHANGED)
            {
                _displayAdapterDeferred = true;
                _displayScaleDeferred = true;
            }
            else if (type == (uint)SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED)
            {
                _displayScaleDeferred = true;
            }

            _displaySettle.NoteChange(Environment.TickCount64);
            keep = action == DisplayEventAction.ChangeKeep;

            return true;
        }

        /// <summary>Start of Update: settles a display change and applies what it held once the window has an output.</summary>
        private void DisplayGuardUpdate()
        {
            if (!DisplayGuardOn)
            {
                if (_displaySettle.Changing || _displayApplyDue || _displayHolding)
                {
                    // turned off during a change: drop what it held and sync the back buffer to the window as usual
                    _displaySettle.Reset();
                    _displayApplyDue = _displayHolding = _displayAdapterDeferred = _displayScaleDeferred = false;
                    _displayHasOutput = true;
                    _windowSizeDirty = true;
                }

                return;
            }

            long now = Environment.TickCount64;

            if (_displaySettle.Poll(now))
            {
                int changes = _displaySettle.TakeChanges();
                RefreshDisplayOutput(now);
                _displayApplyDue = true;
                Log.Info($"[display] display set stable for {DisplaySettle.SettleMs} ms after {changes} change(s); window output {(_displayHasOutput ? "present" : "missing: presents stay held")}");
            }
            else if (!_displayHasOutput && !_displaySettle.Changing && now >= _displayOutputRecheckMs)
            {
                RefreshDisplayOutput(now);

                if (_displayHasOutput)
                {
                    Log.Info("[display] the window has an output again");
                }
            }

            if (!_displayApplyDue || _displaySettle.Changing || !_displayHasOutput)
            {
                return;
            }

            _displayApplyDue = false;

            if (_displayAdapterDeferred)
            {
                _displayAdapterDeferred = false;
                ResetAdapterForWindowDisplay();
            }

            if (_displayScaleDeferred)
            {
                _displayScaleDeferred = false;
                ApplyDisplayScaleChange();
            }

            if (_displaySettle.TakePending(out int width, out int height))
            {
                WindowOnClientSizeChanged(width, height);
            }

            _windowSizeDirty = true; // the window may have been moved or resized by the OS meanwhile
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
            if (!DisplayGuardOn)
            {
                return false;
            }

            var flags = (SDL_WindowFlags)SDL_GetWindowFlags(Window.Handle);
            bool minimized = (flags & SDL_WindowFlags.SDL_WINDOW_MINIMIZED) != 0;
            bool occluded = (flags & SDL_WindowFlags.SDL_WINDOW_OCCLUDED) != 0;
            bool hidden = (flags & SDL_WindowFlags.SDL_WINDOW_HIDDEN) != 0;
            bool hold = _displaySettle.HoldPresent(true, _displayHasOutput, minimized, occluded, hidden, FocusRule.Automation);

            if (hold != _displayHolding)
            {
                _displayHolding = hold;
                Log.Info(hold
                    ? $"[display] presents held (display changing {_displaySettle.Changing}, output {_displayHasOutput}, minimized {minimized}, occluded {occluded}, hidden {hidden})"
                    : "[display] presents resumed");
            }

            return hold;
        }

        /// <summary>FNA resets the device for the new adapter when the window moves display (SDL3_FNAPlatform, window display
        /// changed); the guard drops that event and does the same here after the settle.</summary>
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

            var adapters = GraphicsAdapter.Adapters;

            if (index < 0 || index >= adapters.Count || count != adapters.Count)
            {
                Log.Warn($"[display] no adapter for display {id} ({count} displays, {adapters.Count} adapters): adapter kept");

                return;
            }

            GraphicsAdapter adapter = adapters[index];

            if (adapter != GraphicsDevice.Adapter && !GpuDeviceLost.IsLost)
            {
                Log.Info($"[display] window moved to display {id} (\"{adapter.DeviceName}\"): device reset for the new adapter");
                GraphicsDevice.Reset(GraphicsDevice.PresentationParameters, adapter);
            }
        }

        /// <summary>The window's display limit for a back buffer of <paramref name="width"/> x <paramref name="height"/>
        /// (DisplaySizeLimit); true when it clamped. No display: unchanged.</summary>
        private bool ClampToWindowDisplay(ref int width, ref int height, bool log)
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

            if (log)
            {
                Log.Warn($"[display] window size {w}x{h} exceeds display {display} ({(frameless ? "bounds" : "usable bounds")} {(frameless ? full : usable).Width}x{(frameless ? full : usable).Height}, limit {limit.X}x{limit.Y}): clamped to {width}x{height}");
            }

            return true;
        }
    }
}
