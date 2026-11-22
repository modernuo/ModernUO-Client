// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Assets;
using MUOC.Game.Scenes;
using MUOC.Utility;
using System;
using System.Collections.Generic;

namespace MUOC.Game.UI.Controls
{
    internal class Label : Control
    {
        private readonly RenderedText _gText;

        public Label
        (
            string text,
            bool isunicode,
            ushort hue,
            int maxwidth = 0,
            byte font = 0xFF,
            FontStyle style = FontStyle.None,
            TEXT_ALIGN_TYPE align = TEXT_ALIGN_TYPE.TS_LEFT,
            bool ishtml = false
        )
        {
            _gText = RenderedText.Create
            (
                text,
                hue,
                font,
                isunicode,
                style,
                align,
                maxwidth,
                isHTML: ishtml
            );

            AcceptMouseInput = false;
            Width = _gText.Width;
            Height = _gText.Height;
        }

        public Label(List<string> parts, string[] lines) : this
        (
            int.TryParse(parts[4], out int lineIndex) && lineIndex >= 0 && lineIndex < lines.Length ? lines[lineIndex] : string.Empty,
            true,
            (ushort) (UInt16Converter.Parse(parts[3]) + 1),
            0,
            style: FontStyle.BlackBorder
        )
        {
            X = int.Parse(parts[1]);
            Y = int.Parse(parts[2]);
            IsFromServer = true;
        }

        public string Text
        {
            get => _gText.Text;
            set
            {
                if (_gText.Text != value) InvalidateDraw();
                _gText.Text = value;
                Width = _gText.Width;
                Height = _gText.Height;
            }
        }


        // G2: refreshing gumps (status, info bar) set their numbers through these: the text is formatted on the stack and a
        // string is made only when it differs from the shown one. Same text as ToString()/$"{a}/{b}" (current culture).
        public void SetText(ReadOnlySpan<char> value)
        {
            string current = _gText.Text;

            if (current != null && value.SequenceEqual(current))
            {
                Text = current;

                return;
            }

            Text = value.ToString();
        }

        public void SetNumber(long value)
        {
            Span<char> buffer = stackalloc char[24];
            value.TryFormat(buffer, out int written);
            SetText(buffer.Slice(0, written));
        }

        public void SetPair(long a, char separator, long b)
        {
            Span<char> buffer = stackalloc char[48];
            a.TryFormat(buffer, out int written);
            buffer[written++] = separator;
            b.TryFormat(buffer.Slice(written), out int second);
            SetText(buffer.Slice(0, written + second));
        }

        public ushort Hue
        {
            get => _gText.Hue;
            set
            {
                if (_gText.Hue != value)
                {
                    InvalidateDraw();
                    _gText.Hue = value;
                    _gText.CreateTexture();
                }
            }
        }


        public byte Font => _gText.Font;

        public bool Unicode => _gText.IsUnicode;

        public override bool AddToRenderLists(RenderLists renderLists, int x, int y, ref float layerDepthRef)
        {
            if (IsDisposed)
            {
                return false;
            }

            renderLists.AddGumpNoAtlas(_gText, x, y, layerDepthRef, Alpha);

            return base.AddToRenderLists(renderLists, x, y, ref layerDepthRef);
        }

        public override void Dispose()
        {
            base.Dispose();
            _gText.Destroy();
        }
    }
}