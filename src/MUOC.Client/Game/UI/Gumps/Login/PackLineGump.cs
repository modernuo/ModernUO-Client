// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Game.Managers;
using MUOC.Game.UI.Controls;
using MUOC.Utility;

namespace MUOC.Game.UI.Gumps.Login
{
    /// <summary>
    /// What the checks of the pack found (<see cref="PackNotices.LoginLine"/>): light text on a dark strip at the top edge
    /// of <see cref="LoginBackground"/>, the same on every step of the login. It takes no input, so clicks go through.
    /// </summary>
    internal sealed class PackLineGump : Gump
    {
        private const int BackgroundWidth = 640;
        // the background before 7.0.64 has its quit button at x 555 of the top edge: the strip ends before it
        private const int WidthBesideQuitButton = 551;
        private const int PadX = 6, PadY = 4;
        private const ushort TextHue = 0xFFFF;

        public PackLineGump(World world, string text) : base(world, 0, 0)
        {
            Width = Client.Game.UO.Version < ClientVersion.CV_706400 ? WidthBesideQuitButton : BackgroundWidth;
            var label = new Label(text, true, TextHue, Width - 2 * PadX, 1) { X = PadX, Y = PadY };
            Height = label.Height + 2 * PadY;

            Add(new AlphaBlendControl(0.9f) { Width = Width, Height = Height });
            Add(label);

            CanMove = false;
            CanCloseWithRightClick = false;
            CanCloseWithEsc = false;
            AcceptKeyboardInput = false;
            AcceptMouseInput = false;
            LayerOrder = UILayer.Over;
        }
    }
}
