// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using System;

namespace MUOC.Game
{
    /// <summary>The pack's message box on the login screen. The login scene owns it and closes it when it is left, so it
    /// never stands over the game; the game has its own system message.</summary>
    internal sealed class PackLoginBox
    {
        private Action _close;
        private bool _over;

        /// <param name="show">Shows the box and returns what closes it. Not called after <see cref="Close"/>. Null: only
        /// the box that is open is closed.</param>
        public void Show(Func<Action> show)
        {
            if (!_over)
            {
                _close?.Invoke();
                _close = show?.Invoke();
            }
        }

        public void Close()
        {
            _over = true;
            _close?.Invoke();
            _close = null;
        }
    }
}
