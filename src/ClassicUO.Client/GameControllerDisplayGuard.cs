// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Configuration;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using static SDL3.SDL;

namespace ClassicUO
{
    // display_change_guard (DisplayChangeGuard.cs): explicit sizes clamped to the window's display, presents held while there is
    // nothing to present to, and back-buffer resets deferred until the displays settle. With the switch off nothing here runs.
    internal unsafe partial class GameController
    {
        private readonly DisplaySettle _displaySettle = new DisplaySettle();
        private bool _displayHasOutput = true;
        private long _displayOutputRecheckMs;
        private volatile bool _displayApplyDue;
        private volatile bool _displayScaleDeferred, _displayAdapterDeferred;
        private int _displayScaleFromWidth, _displayScaleFromHeight;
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
            // SDL raises the scale event at startup (before _displayScale is set) and when the effective scale is unchanged;
            // ApplyDisplayScaleChange ignores those, so they are not a change
            bool scaleChanged = type != (uint)SDL_EventType.SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED
                || (_displayScale != 0 && _displayScale != DpiScale);
            DisplayEventAction action = DisplaySettle.Classify(true, type, _displaySettle.DeferResize(true, _displayApplyDue),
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

        // the DPI rescale reads the client size when the first scale event of a change arrives, as it did when it ran from the
        // event, not after the OS may have resized the window for the new DPI
        private void DeferDisplayScaleChange()
        {
            if (!_displayScaleDeferred)
            {
                Rectangle bounds = Window.ClientBounds;
                _displayScaleFromWidth = bounds.Width;
                _displayScaleFromHeight = bounds.Height;
                _displayScaleDeferred = true;
            }
        }

        /// <summary>Start of Update: settles a display change and applies what it held once the window has an output.</summary>
        private void DisplayGuardUpdate()
        {
            if (!DisplayGuardOn)
            {
                if (_displaySettle.Changing || _displaySettle.PassThrough || _displayApplyDue
                    || _displayAdapterDeferred || _displayScaleDeferred || _displaySettle.HasPending)
                {
                    // turned off during a change: apply what it held now (FNA never saw the window display change, so the
                    // adapter reset and the DPI rescale would otherwise be lost), then size as usual
                    Log.Info("[display] display_change_guard turned off during a display change: applying what it held");
                    _displayApplyDue = _displayHolding = false;
                    _displayHasOutput = true;
                    ApplyHeldDisplayWork();
                    _displaySettle.Reset();
                }
                else if (_displayHolding || !_displayHasOutput)
                {
                    // only held for the window state or a missing output: nothing was deferred, presents just resume
                    _displayHolding = false;
                    _displayHasOutput = true;
                }

                return;
            }

            long now = Environment.TickCount64;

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

            _displayApplyDue = false;
            ApplyHeldDisplayWork();
        }

        // What a change held, in the order base ran it from the events: the DPI rescale, then the explicit resize, then the
        // back buffer synced to the window (the OS may have moved or resized it meanwhile), and the adapter reset last so it
        // resets once with the final, already clamped size.
        private void ApplyHeldDisplayWork()
        {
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

            if (_displayAdapterDeferred)
            {
                _displayAdapterDeferred = false;
                ResetAdapterForWindowDisplay();
            }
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
