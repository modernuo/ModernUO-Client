#if CUO_DEVTOOLS
// SPDX-License-Identifier: BSD-2-Clause
//
// Checks that a GfxDevice, what it made and its GfxHost are called from the thread that made them: OpenGL has no context on another one, and what a call does
// there goes unnoticed. No switch: it is always on in a developer build.
// Lifetime: LONG-LIVED.

using System;

namespace ClassicUO.Graphics.Diagnostics
{
    internal static class GfxThreadCheck
    {
        /// <exception cref="InvalidOperationException">This is not the thread <paramref name="owner"/>.</exception>
        internal static void Run(int owner, string type, string call)
        {
            if (Environment.CurrentManagedThreadId != owner)
            {
                throw new InvalidOperationException(
                    $"{type}.{call} from thread {Environment.CurrentManagedThreadId}; it belongs to thread {owner}, which made it");
            }
        }
    }
}
#endif
