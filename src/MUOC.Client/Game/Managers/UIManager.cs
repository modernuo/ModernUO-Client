// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Configuration;
using MUOC.Game.Scenes;
using MUOC.Game.UI.Controls;
using MUOC.Game.UI.Gumps;
using MUOC.Input;
using MUOC.Renderer;
using MUOC.Utility;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System.Collections.Generic;

namespace MUOC.Game.Managers
{
    internal static class UIManager
    {
        private static readonly Dictionary<uint, Point> _gumpPositionCache = new Dictionary<uint, Point>();
        private static readonly Control[] _mouseDownControls = new Control[0xFF];


        //private static readonly Dictionary<uint, TargetLineGump> _targetLineGumps = new Dictionary<uint, TargetLineGump>();
        private static Point _dragOrigin;
        private static bool _isDraggingControl;
        private static Control _keyboardFocusControl, _lastFocus;
        private static bool _needSort;
        private static readonly RenderLists _renderLists = new();

        public static float ContainerScale { get; set; } = 1f;

        public static AnchorManager AnchorManager { get; } = new AnchorManager();

        public static LinkedList<Gump> Gumps { get; } = new LinkedList<Gump>();

        public static Control MouseOverControl { get; private set; }

        public static bool IsModalOpen { get; private set; }

        public static bool IsMouseOverWorld
        {
            get
            {
                Point mouse = Mouse.Position;
                Profile profile = ProfileManager.CurrentProfile;

                return profile != null &&
                    Client.Game.UO.GameCursor.AllowDrawSDLCursor &&
                    DraggingControl == null &&
                    MouseOverControl == null &&
                    !IsModalOpen &&
                    Client.Game.Scene.Camera.Bounds.Contains(mouse);
            }
        }

        public static Control DraggingControl { get; private set; }

        public static SystemChatControl SystemChat { get; set; }

        public static PopupMenuGump PopupMenu { get; private set; }

        public static Control KeyboardFocusControl
        {
            get => _keyboardFocusControl;
            set
            {
                if (_keyboardFocusControl != value)
                {
                    _keyboardFocusControl?.OnFocusLost();
                    _keyboardFocusControl = value;

                    if (value != null && value.AcceptKeyboardInput)
                    {
                        if (!value.IsFocused)
                        {
                            value.OnFocusEnter();
                        }
                    }
                }
            }
        }

        public static bool IsDragging => _isDraggingControl && DraggingControl != null;

        public static ContextMenuShowMenu ContextMenu { get; private set; }

        public static void ShowGamePopup(PopupMenuGump popup)
        {
            PopupMenu?.Dispose();
            PopupMenu = popup;

            if (popup == null || popup.IsDisposed)
            {
                return;
            }

            Add(PopupMenu);
        }


        public static bool IsModalControlOpen()
        {
            foreach (Gump control in Gumps)
            {
                // a modal gump closed earlier this frame stays in the list until Update drops it; it no longer blocks input
                if (control.IsModal && !control.IsDisposed)
                {
                    return true;
                }
            }

            return false;
        }


        public static void OnMouseDragging()
        {
            HandleMouseInput();

            if (_mouseDownControls[(int) MouseButtonType.Left] != null)
            {
                if (ProfileManager.CurrentProfile == null || !ProfileManager.CurrentProfile.HoldAltToMoveGumps || Keyboard.Alt)
                {
                    AttemptDragControl(_mouseDownControls[(int) MouseButtonType.Left], true);
                }
            }

            if (_isDraggingControl)
            {
                DoDragControl();
            }
        }

        public static void OnMouseButtonDown(MouseButtonType button)
        {
            HandleMouseInput();

            if (MouseOverControl != null)
            {
                if (MouseOverControl.IsEnabled && MouseOverControl.IsVisible)
                {
                    if (_lastFocus != MouseOverControl)
                    {
                        _lastFocus?.OnFocusLost();
                        MouseOverControl.OnFocusEnter();
                        _lastFocus = MouseOverControl;
                    }
                }

                MakeTopMostGump(MouseOverControl);
                MouseOverControl.InvokeMouseDown(Mouse.Position, button);

                if (MouseOverControl.AcceptKeyboardInput)
                {
                    _keyboardFocusControl = MouseOverControl;
                }

                _mouseDownControls[(int) button] = MouseOverControl;
            }
            else
            {
                foreach (Gump s in Gumps)
                {
                    if (s.IsModal && s.ModalClickOutsideAreaClosesThisControl)
                    {
                        s.Dispose();
                        Mouse.CancelDoubleClick = true;
                    }
                }
            }

            if (PopupMenu != null && !PopupMenu.Bounds.Contains(Mouse.Position.X, Mouse.Position.Y))
            {
                ShowGamePopup(null);
            }
        }

        public static void OnMouseButtonUp(MouseButtonType button)
        {
            EndDragControl(Mouse.Position);
            HandleMouseInput();

            int index = (int) button;

            if (MouseOverControl != null)
            {
                if (_mouseDownControls[index] != null && MouseOverControl == _mouseDownControls[index] || Client.Game.UO.GameCursor.ItemHold.Enabled)
                {
                    MouseOverControl.InvokeMouseUp(Mouse.Position, button);
                }
                else if (_mouseDownControls[index] != null && MouseOverControl != _mouseDownControls[index])
                {
                    if (!_mouseDownControls[index].IsDisposed)
                    {
                        _mouseDownControls[index].InvokeMouseUp(Mouse.Position, button);
                    }
                }
            }
            else if (_mouseDownControls[index] != null && !_mouseDownControls[index].IsDisposed)
            {
                _mouseDownControls[index].InvokeMouseUp(Mouse.Position, button);
            }

            if (button == MouseButtonType.Right)
            {
                var mouseDownControl = _mouseDownControls[index];
                // only attempt to close the gump if the mouse is still on the gump when right click mouse up occurs
                if(mouseDownControl != null && MouseOverControl == mouseDownControl)
                {
                    mouseDownControl.InvokeMouseCloseGumpWithRClick();
                }
            }

            _mouseDownControls[index] = null;
        }

        public static bool OnMouseDoubleClick(MouseButtonType button)
        {
            HandleMouseInput();

            if (MouseOverControl != null)
            {
                if (MouseOverControl.InvokeMouseDoubleClick(Mouse.Position, button))
                {
                    if (button == MouseButtonType.Left)
                    {
                        Client.Game.UO.World.DelayedObjectClickManager.Clear();
                    }

                    return true;
                }
            }

            return false;
        }

        public static void OnMouseWheel(bool isup)
        {
            if (MouseOverControl != null && MouseOverControl.AcceptMouseInput)
            {
                MouseOverControl.InvokeMouseWheel(isup ? MouseEventType.WheelScrollUp : MouseEventType.WheelScrollDown);
            }
        }

        public static Control LastControlMouseDown(MouseButtonType button)
        {
            return _mouseDownControls[(int) button];
        }

        // Control.Dispose: a closed control is dropped from the mouse-down and focus slots at once, so it is neither kept
        // alive until the next click nor sent FocusLost when another control takes the focus.
        internal static void OnControlDisposed(Control control)
        {
            if (_lastFocus == control)
            {
                _lastFocus = null;
            }

            for (int i = 0; i < (int) MouseButtonType.Size; i++)
            {
                if (_mouseDownControls[i] == control)
                {
                    _mouseDownControls[i] = null;
                }
            }
        }

        public static void SavePosition(uint serverSerial, Point point)
        {
#if MUOC_DEVTOOLS
            if (Replay.ReplayOfflineHost.Active is { } offline) { offline.Effects.SavePosition(serverSerial, point); return; }
#endif
            _gumpPositionCache[serverSerial] = point;
        }

        public static bool RemovePosition(uint serverSerial)
        {
#if MUOC_DEVTOOLS
            if (Replay.ReplayOfflineHost.Active is { } offline) return offline.Effects.RemovePosition(serverSerial);
#endif
            return _gumpPositionCache.Remove(serverSerial);
        }

        public static bool GetGumpCachePosition(uint id, out Point pos)
        {
#if MUOC_DEVTOOLS
            if (Replay.ReplayOfflineHost.Active is { } offline) return offline.Effects.GetPosition(id, out pos);
#endif
            return _gumpPositionCache.TryGetValue(id, out pos);
        }

        public static void ShowContextMenu(ContextMenuShowMenu menu)
        {
            ContextMenu?.Dispose();

            ContextMenu = menu;

            if (ContextMenu == null || menu.IsDisposed)
            {
                return;
            }

            Add(ContextMenu);
        }

        public static T GetGump<T>(uint? serial = null) where T : Control
        {
            if (serial.HasValue)
            {
                for (LinkedListNode<Gump> last = Gumps.Last; last != null; last = last.Previous)
                {
                    Control c = last.Value;

                    if (!c.IsDisposed && c.LocalSerial == serial.Value && c is T t)
                    {
                        return t;
                    }
                }
            }
            else
            {
                for (LinkedListNode<Gump> first = Gumps.First; first != null; first = first.Next)
                {
                    Control c = first.Value;

                    if (!c.IsDisposed && c is T t)
                    {
                        return t;
                    }
                }
            }

            return null;
        }

        public static Gump GetGump(uint serial)
        {
            for (LinkedListNode<Gump> last = Gumps.Last; last != null; last = last.Previous)
            {
                Control c = last.Value;

                if (!c.IsDisposed && c.LocalSerial == serial)
                {
                    return c as Gump;
                }
            }

            return null;
        }

        public static TradingGump GetTradingGump(uint serial)
        {
            for (LinkedListNode<Gump> g = Gumps.Last; g != null; g = g.Previous)
            {
                if (g.Value != null && !g.Value.IsDisposed && g.Value is TradingGump trading && (trading.ID1 == serial || trading.ID2 == serial || trading.LocalSerial == serial))
                {
                    return trading;
                }
            }

            return null;
        }

        public static void Update()
        {
            SortControlsByInfo();

            LinkedListNode<Gump> first = Gumps.First;

            while (first != null)
            {
                LinkedListNode<Gump> next = first.Next;

                Control g = first.Value;

                g.Update();

                if (g.IsDisposed)
                {
                    Gumps.Remove(first);
                }

                first = next;
            }

            HandleKeyboardInput();
            HandleMouseInput();
        }

        public static void Draw(UltimaBatcher2D batcher)
        {
            _renderLists.Clear();

            SortControlsByInfo();

            batcher.Begin();
            batcher.SetStencil(DepthStencilState.Default);

            float layerDepth = -10000;

            FrameStats.Begin(FramePhase.UiTraverse);
            for (LinkedListNode<Gump> last = Gumps.Last; last != null; last = last.Previous)
            {
                Gump g = last.Value;
                layerDepth+=10;
                if (!UiGumpRecording.TryQueue(g, _renderLists, ref layerDepth, Settings.GlobalSettings.UiGumpDirty, batcher.IsRecording))
                {
                    // Dropping recordings on disable makes a later re-enable independent of off-period uploads.
                    g.Recording = null;
                    FrameStats.Inc(FrameCounter.GumpsWalked);
                    g.AddToRenderLists(_renderLists, g.X, g.Y, ref layerDepth);
                }
            }
            FrameStats.End(FramePhase.UiTraverse);

            Profiler.EnterContext(Profiler.ProfilerContext.RENDER_FRAME_UI);
            _renderLists.DrawRenderLists(batcher, sbyte.MaxValue);
            Profiler.ExitContext(Profiler.ProfilerContext.RENDER_FRAME_UI);

            batcher.SetStencil(null);
            batcher.End();
        }

        public static void Add(Gump gump, bool front = true)
        {
            if (!gump.IsDisposed)
            {
                if (front)
                {
                    Gumps.AddFirst(gump);
                }
                else
                {
                    Gumps.AddLast(gump);
                }

                _needSort = Gumps.Count > 1;
            }
        }

        public static void Clear()
        {
            foreach (Gump s in Gumps)
            {
                s.Dispose();
            }
        }


        private static void HandleKeyboardInput()
        {
            if (_keyboardFocusControl != null && _keyboardFocusControl.IsDisposed)
            {
                _keyboardFocusControl = null;
            }

            if (_keyboardFocusControl == null)
            {
                if (SystemChat != null && !SystemChat.IsDisposed)
                {
                    _keyboardFocusControl = SystemChat.TextBoxControl;
                    _keyboardFocusControl.OnFocusEnter();
                }
                else
                {
                    for (LinkedListNode<Gump> first = Gumps.First; first != null; first = first.Next)
                    {
                        Control c = first.Value;

                        if (!c.IsDisposed && c.IsVisible && c.IsEnabled)
                        {
                            _keyboardFocusControl = c.GetFirstControlAcceptKeyboardInput();

                            if (_keyboardFocusControl != null)
                            {
                                _keyboardFocusControl.OnFocusEnter();

                                break;
                            }
                        }
                    }
                }
            }
        }

        private static void HandleMouseInput()
        {
            Control gump = GetMouseOverControl(Mouse.Position);

            if (MouseOverControl != null && gump != MouseOverControl)
            {
                // a control closed since the last frame gets no Exit (its gump may still be open and does get one)
                if (!MouseOverControl.IsDisposed)
                {
                    MouseOverControl.InvokeMouseExit(Mouse.Position);
                }

                Control root = MouseOverControl.RootParent;

                if (root != null && !root.IsDisposed)
                {
                    if (gump == null || gump.RootParent != root)
                    {
                        root.InvokeMouseExit(Mouse.Position);
                    }
                }
            }

            if (gump != null)
            {
                if (gump != MouseOverControl)
                {
                    gump.InvokeMouseEnter(Mouse.Position);

                    if (gump.RootParent != null)
                    {
                        if (MouseOverControl == null || gump.RootParent != MouseOverControl.RootParent)
                        {
                            gump.RootParent.InvokeMouseEnter(Mouse.Position);
                        }
                    }
                }

                gump.InvokeMouseOver(Mouse.Position);
            }

            if (MouseOverControl != gump)
            {
                MouseOverControl?.InvalidateDraw();
                gump?.InvalidateDraw();
            }
            MouseOverControl = gump;

            //for (int i = 0; i < (int) MouseButtonType.Size; i++)
            //{
            //    if (_mouseDownControls[i] != null && _mouseDownControls[i] != gump)
            //    {
            //        _mouseDownControls[i].InvokeMouseOver(Mouse.Position);
            //    }
            //}
        }

        private static Control GetMouseOverControl(Point position)
        {
            if (_isDraggingControl)
            {
                return DraggingControl;
            }

            Control control = null;

            IsModalOpen = IsModalControlOpen();

            for (LinkedListNode<Gump> first = Gumps.First; first != null; first = first.Next)
            {
                Control c = first.Value;

                if (IsModalOpen && !c.IsModal || !c.IsVisible || !c.IsEnabled)
                {
                    continue;
                }

                c.HitTest(position, ref control);

                if (control != null)
                {
                    return control;
                }
            }

            return null;
        }

        /// <summary>
        ///     Returns all controls which are part of a Gump from the provided list,
        ///     as long as they are below the current mouse cursor position.
        ///     
        ///     Never returns null, but an empty enumerable instead.
        /// </summary>
        /// <param name="allowedGumps">Gumps for which hovered controls should be returned</param>
        /// <returns>Read-only enumerable with the desired controls.</returns>
        public static IEnumerable<Control> GetAllMouseOverControlsOfType<T>() where T : Control
        {
            List<Control> results = new List<Control>();

            Point position = Mouse.Position;

            Control control = null;

            IsModalOpen = IsModalControlOpen();

            for (LinkedListNode<Gump> first = Gumps.First; first != null; first = first.Next)
            {
                Control c = first.Value;

                if (IsModalOpen && !c.IsModal || !c.IsVisible || !c.IsEnabled || c is not T)
                {
                    continue;
                }

                c.HitTest(position, ref control);

                if (control != null)
                {
                    results.Add(control);
                }
            }

            return results.AsReadOnly();
        }



        public static void MakeTopMostGump(Control control)
        {
            Gump gump = control as Gump;
            if (gump == null && control?.RootParent is Gump)
            {
                gump = control.RootParent as Gump;
            }

            if (gump != null)
            {
                for (LinkedListNode<Gump> start = Gumps.First; start != null; start = start.Next)
                {
                    if (start.Value == gump)
                    {
                        if (gump.LayerOrder == UILayer.Under)
                        {
                            if (start != Gumps.Last)
                            {
                                Gumps.Remove(gump);
                                Gumps.AddBefore(Gumps.Last, start);
                            }
                        }
                        else
                        {
                            Gumps.Remove(gump);
                            Gumps.AddFirst(start);
                        }

                        break;
                    }
                }

                _needSort = Gumps.Count > 1;
            }
        }

        private static void SortControlsByInfo()
        {
            if (_needSort)
            {
                for (LinkedListNode<Gump> el = Gumps.First; el != null; el = el.Next)
                {
                    Gump c = el.Value;

                    if (c.LayerOrder == UILayer.Default)
                    {
                        continue;
                    }

                    if (c.LayerOrder == UILayer.Under)
                    {
                        for (LinkedListNode<Gump> first = Gumps.First; first != null; first = first.Next)
                        {
                            if (first.Value == c)
                            {
                                if (c != Gumps.Last.Value)
                                {
                                    Gumps.Remove(first);
                                    Gumps.AddBefore(Gumps.Last, first);
                                }
                            }
                        }
                    }
                    else if (c.LayerOrder == UILayer.Over)
                    {
                        for (LinkedListNode<Gump> first = Gumps.First; first != null; first = first.Next)
                        {
                            if (first.Value == c)
                            {
                                // Reuses the node (AddFirst(c) allocated a new one). Remove used to leave `el` unlinked, which
                                // ended this walk after the first Over gump; keep that: with the node relinked it would walk on
                                // and move Over gumps to the front again and again.
                                Gumps.Remove(first);
                                Gumps.AddFirst(first);
                                _needSort = false;

                                return;
                            }
                        }
                    }
                }

                _needSort = false;
            }
        }

        public static void AttemptDragControl(Control control, bool attemptAlwaysSuccessful = false)
        {
            if ((_isDraggingControl && !attemptAlwaysSuccessful) || Client.Game.UO.GameCursor.ItemHold.Enabled && !Client.Game.UO.GameCursor.ItemHold.IsFixedPosition)
            {
                return;
            }

            Control dragTarget = control;

            if (!dragTarget.CanMove)
            {
                return;
            }

            while (dragTarget.Parent != null)
            {
                dragTarget = dragTarget.Parent;
            }

            if (dragTarget.CanMove)
            {
                if (attemptAlwaysSuccessful || !_isDraggingControl)
                {
                    DraggingControl = dragTarget;
                    _dragOrigin = Mouse.LClickPosition;

                     for (int i = 0; i < (int) MouseButtonType.Size; i++)
                     {
                        _mouseDownControls[i] = null;
                     }
                }

                Point delta = Mouse.Position - _dragOrigin;

                if (attemptAlwaysSuccessful || delta != Point.Zero)
                {
                    _isDraggingControl = true;
                    dragTarget.InvokeDragBegin(delta);
                }
            }
        }

        private static void DoDragControl()
        {
            if (DraggingControl == null)
            {
                return;
            }

            Point delta = Mouse.Position - _dragOrigin;

            DraggingControl.X += delta.X;
            DraggingControl.Y += delta.Y;
            DraggingControl.InvokeMove(delta.X, delta.Y);
            _dragOrigin = Mouse.Position;
        }

        private static void EndDragControl(Point mousePosition)
        {
            if (_isDraggingControl)
            {
                DoDragControl();
            }

            DraggingControl?.InvokeDragEnd(mousePosition);
            DraggingControl = null;
            _isDraggingControl = false;
        }
    }
}