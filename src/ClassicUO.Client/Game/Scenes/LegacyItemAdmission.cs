// SPDX-License-Identifier: BSD-2-Clause
using System.Runtime.CompilerServices;

namespace ClassicUO.Game.Scenes
{
    // Sparse scenes saved only 1-5 KB of uploads but added 16-26 draws. Count during the retained
    // walk so they bypass all chunk bookkeeping; a dense scene pays one ordinary frame on entry.
    internal struct LegacyItemAdmission
    {
        private const int MinimumItems = 512;
        private int _items;
        private bool _requested;

        public bool BeginFrame(bool requested)
        {
            bool admitted = requested && _requested && _items >= MinimumItems;
            _requested = requested;
            _items = 0;
            return admitted;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ObserveItem()
        {
            if (_requested && _items < MinimumItems) _items++;
        }
    }
}
