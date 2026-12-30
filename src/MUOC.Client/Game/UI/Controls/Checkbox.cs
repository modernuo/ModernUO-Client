// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Game.Scenes;
using MUOC.Input;
using MUOC.Renderer;
using MUOC.Utility;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;

namespace MUOC.Game.UI.Controls
{
    internal class Checkbox : Control
    {
        private bool _isChecked;
        private readonly RenderedText _text;
        private ushort _inactive,
            _active;

        public Checkbox(
            ushort inactive,
            ushort active,
            string text = "",
            byte font = 0,
            ushort color = 0,
            bool isunicode = true,
            int maxWidth = 0
        )
        {
            _inactive = inactive;
            _active = active;

            ref readonly var gumpInfoInactive = ref Client.Game.UO.Gumps.GetGump(inactive);
            ref readonly var gumpInfoActive = ref Client.Game.UO.Gumps.GetGump(active);

            if (gumpInfoInactive.Texture == null || gumpInfoActive.Texture == null)
            {
                Dispose();

                return;
            }

            Width = gumpInfoInactive.UV.Width;

            _text = RenderedText.Create(text, color, font, isunicode, maxWidth: maxWidth);

            Width += _text.Width;

            Height = Math.Max(gumpInfoInactive.UV.Width, _text.Height);
            CanMove = false;
            AcceptMouseInput = true;
        }

        public Checkbox(GumpArgs parts, string[] lines)
            : this(ushort.Parse(parts[3]), ushort.Parse(parts[4]))
        {
            X = int.Parse(parts[1]);
            Y = int.Parse(parts[2]);
            IsChecked = parts.Is(5, "1");
            LocalSerial = SerialHelper.Parse(parts[6]);
            IsFromServer = true;
        }

        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (_isChecked != value)
                {
                    _isChecked = value;
                    OnCheckedChanged();
                }
            }
        }

        public override ClickPriority Priority => ClickPriority.High;

        public string Text => _text.Text;

        public event EventHandler ValueChanged;

        public override bool AddToRenderLists(RenderLists renderLists, int x, int y, ref float layerDepthRef)
        {
            if (IsDisposed)
            {
                return false;
            }

            var ok = base.AddToRenderLists(renderLists, x, y, ref layerDepthRef);
            float layerDepth = layerDepthRef;

            ref readonly var gumpInfo = ref Client.Game.UO.Gumps.GetGump(
                IsChecked ? _active : _inactive
            );
            var sourceRectangle = gumpInfo.UV;
            renderLists.AddGumpWithAtlas(GumpCommand.SpriteAt(gumpInfo.Texture, x, y, sourceRectangle, ShaderHueTranslator.GetHueVector(0), layerDepth));
            renderLists.AddGumpNoAtlas(_text, x + sourceRectangle.Width + 2, y, layerDepth);

            return ok;
        }

        public string LabelText => _text.Text;

        public ushort LabelHue => _text.Hue;

        /// <summary>Replaces the label; the width follows it.</summary>
        public void SetLabel(string text, ushort hue)
        {
            if (_text == null)
            {
                return;
            }

            int box = Width - _text.Width;
            _text.Hue = hue;
            _text.Text = text;
            Width = box + _text.Width;
            InvalidateDraw();
        }

        protected virtual void OnCheckedChanged()
        {
            ValueChanged.Raise(this);
        }

        protected override void OnMouseUp(int x, int y, MouseButtonType button)
        {
            if (button == MouseButtonType.Left && MouseIsOver)
            {
                IsChecked = !IsChecked;
            }
        }

        public override void Dispose()
        {
            base.Dispose();
            _text?.Destroy();
        }
    }
}
