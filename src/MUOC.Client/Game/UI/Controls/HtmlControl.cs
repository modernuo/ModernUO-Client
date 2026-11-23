// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Assets;
using MUOC.Game.Scenes;
using MUOC.Input;
using MUOC.Renderer;
using MUOC.Utility;
using MUOC.Utility.Logging;
using MUOC.Utility.Platforms;
using Microsoft.Xna.Framework;
using System.Collections.Generic;

namespace MUOC.Game.UI.Controls
{
    internal class HtmlControl : Control, IGumpDeferredDraw
    {
        private RenderedText _gameText;
        private ScrollBarBase _scrollBar;

        public HtmlControl(GumpArgs parts, string[] lines) : this()
        {
            X = int.Parse(parts[1]);
            Y = int.Parse(parts[2]);
            Width = int.Parse(parts[3]);
            Height = int.Parse(parts[4]);
            int textIndex = int.Parse(parts[5]);
            HasBackground = parts.Is(6, "1");
            HasScrollbar = !parts.Is(7, "0");
            UseFlagScrollbar = HasScrollbar && parts.Is(7, "2");
            _gameText.IsHTML = true;
            _gameText.MaxWidth = Width - (HasScrollbar ? 16 : 0) - (HasBackground ? 8 : 0);
            IsFromServer = true;

            if (textIndex >= 0 && textIndex < lines.Length)
            {
                InternalBuild(lines[textIndex], 0);
            }
        }

        public HtmlControl
        (
            int x,
            int y,
            int w,
            int h,
            bool hasbackground,
            bool hasscrollbar,
            bool useflagscrollbar = false,
            string text = "",
            int hue = 0,
            bool ishtml = false,
            byte font = 1,
            bool isunicode = true,
            FontStyle style = FontStyle.None,
            TEXT_ALIGN_TYPE align = TEXT_ALIGN_TYPE.TS_LEFT
        ) : this()
        {
            X = x;
            Y = y;
            Width = w;
            Height = h;
            HasBackground = hasbackground;
            HasScrollbar = hasscrollbar;
            UseFlagScrollbar = useflagscrollbar; //hasscrollbar != 0 && hasscrollbar == 2;

            if (!string.IsNullOrEmpty(text))
            {
                _gameText.IsHTML = ishtml;
                _gameText.FontStyle = style;
                _gameText.Align = align;
                _gameText.Font = font;
                _gameText.IsUnicode = isunicode;
                _gameText.MaxWidth = w - (HasScrollbar ? 16 : 0) - (HasBackground ? 8 : 0);
            }

            InternalBuild(text, hue);
        }

        public HtmlControl()
        {
            _gameText = RenderedText.Create(string.Empty, isunicode: true, font: 1);

            CanMove = true;
        }

        public bool HasScrollbar { get; }

        public bool HasBackground { get; }

        public bool UseFlagScrollbar { get; }

        public int ScrollX { get; set; }

        public int ScrollY { get; set; }

        public string Text
        {
            get => _gameText.Text;
            set => _gameText.Text = value;
        }

        /// <summary>
        /// gump_resend_patch: a new server line for an html text that had one and keeps one (the colours InternalBuild chose for
        /// the first text stay); the scroll position is kept within the new height.
        /// </summary>
        internal void SetServerText(string text)
        {
            _gameText.Text = text;

            if (_scrollBar != null)
            {
                _scrollBar.MaxValue = _gameText.Height - Height + (HasBackground ? 8 : 0);
                ScrollY = _scrollBar.Value;
            }

            InvalidateDraw();
        }

        private void InternalBuild(string text, int hue)
        {
            if (!string.IsNullOrEmpty(text))
            {
                if (_gameText.IsHTML)
                {
                    uint htmlColor = 0xFFFFFFFF;
                    ushort color = 0;

                    if (hue > 0)
                    {
                        if (hue == 0x00FFFFFF || hue == 0xFFFF || hue == 0xFF)
                        {
                            htmlColor = 0xFFFFFFFE;
                        }
                        else
                        {
                            htmlColor = (HuesHelper.Color16To32((ushort) hue) << 8) | 0xFF;
                        }
                    }
                    else if (!HasBackground)
                    {
                        color = 0xFFFF;

                        if (!HasScrollbar)
                        {
                            htmlColor = 0x010101FF;
                        }
                    }
                    else
                    {
                        _gameText.MaxWidth -= 9;
                        htmlColor = 0x010101FF;
                    }

                    _gameText.HTMLColor = htmlColor;
                    _gameText.Hue = color;
                }
                else
                {
                    _gameText.Hue = (ushort) hue;
                }

                _gameText.HasBackgroundColor = !HasBackground;
                _gameText.Text = text;
            }

            if (HasBackground)
            {
                Add
                (
                    new ResizePic(0x2486)
                    {
                        Width = Width - (HasScrollbar ? 16 : 0), Height = Height, AcceptMouseInput = false
                    }
                );
            }


            if (UseFlagScrollbar)
            {
                _scrollBar = new ScrollFlag
                {
                    Location = new Point(Width - 14, 0),
                };
            }
            else
            {
                _scrollBar = new ScrollBar(Width - 14, 0, Height);
            }

            _scrollBar.IsVisible = HasScrollbar;
            _scrollBar.Height = Height;
            _scrollBar.MinValue = 0;

            _scrollBar.MaxValue = /* _gameText.Height*/ /* Children.Sum(s => s.Height) - Height +*/
                _gameText.Height - Height + (HasBackground ? 8 : 0);

            ScrollY = _scrollBar.Value;

            Add(_scrollBar);

            //if (Width != _gameText.Width)
            //    Width = _gameText.Width;
        }

        protected override void OnMouseWheel(MouseEventType delta)
        {
            switch (delta)
            {
                case MouseEventType.WheelScrollUp:
                    _scrollBar.Value -= _scrollBar.ScrollStep;

                    break;

                case MouseEventType.WheelScrollDown:
                    _scrollBar.Value += _scrollBar.ScrollStep;

                    break;
            }
        }

        public override void Update()
        {
            if (WantUpdateSize)
            {
                _scrollBar.Height = Height;
                _scrollBar.MinValue = 0;

                _scrollBar.MaxValue = /* _gameText.Height*/ /*Children.Sum(s => s.Height) - Height */
                    _gameText.Height - Height + (HasBackground ? 8 : 0);

                //_scrollBar.IsVisible = _scrollBar.MaxValue > _scrollBar.MinValue;
                WantUpdateSize = false;
            }

            ScrollY = _scrollBar.Value;
            base.Update();
        }

        public override bool AddToRenderLists(RenderLists renderLists, int x, int y, ref float layerDepthRef)
        {
            if (IsDisposed)
            {
                return false;
            }

            renderLists.AddGumpNoAtlas(GumpCommand.Deferred(this, x, y, layerDepthRef));

            return true;
        }

        // the children draw inside the clip, through a RenderLists of their own that is reused every frame
        private RenderLists _childRenderLists;

        bool IGumpDeferredDraw.DrawDeferred(UltimaBatcher2D batcher, int x, int y, float layerDepth, int arg)
        {
            if (batcher.ClipBegin(x, y, Width, Height))
            {
                RenderLists childRenderLists = _childRenderLists ??= new RenderLists();
                childRenderLists.Clear();
                base.AddToRenderLists(childRenderLists, x, y, ref layerDepth);
                childRenderLists.DrawRenderLists(batcher, sbyte.MaxValue);
                childRenderLists.Clear();

                int offset = HasBackground ? 4 : 0;

                _gameText.Draw
                (
                    batcher,
                    x + offset,
                    y + offset,
                    ScrollX,
                    ScrollY,
                    Width + ScrollX,
                    Height + ScrollY,
                    layerDepth
                );

                batcher.ClipEnd();
            }

            return true;
        }

        protected override void OnMouseUp(int x, int y, MouseButtonType button)
        {
            if (button == MouseButtonType.Left)
            {
                if (_gameText != null)
                {
                    for (int i = 0; i < _gameText.Links.Count; i++)
                    {
                        WebLinkRect link = _gameText.Links[i];

                        bool inbounds = link.Bounds.Contains(x, (_scrollBar == null ? 0 : _scrollBar.Value) + y);

                        if (inbounds && !string.IsNullOrEmpty(link.Url))
                        {
                            Log.Info("LINK CLICKED: " + link.Url);

                            Client.Game.UO.FileManager.Fonts.MarkVisited(link.Url);
                            PlatformHelper.LaunchBrowser(link.Url);

                            _gameText.CreateTexture();

                            break;
                        }
                    }
                }
            }

            base.OnMouseUp(x, y, button);
        }

        public override void Dispose()
        {
            _gameText?.Destroy();
            _gameText = null;
            base.Dispose();
        }
    }
}
