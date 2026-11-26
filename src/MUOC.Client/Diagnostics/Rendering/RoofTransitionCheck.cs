// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

#if MUOC_DEVTOOLS
// Records actual roof/max-Z state in requested FrameBurst sequences; controlled by burst command.
// TEMPORARY: retain until Gradient transition acceptance completes.
using System.Diagnostics;
namespace MUOC.Game.Scenes;
internal partial class GameScene
{
    private static class RoofTransitionCheck
    {
        [Conditional("MUOC_DEVTOOLS")]
        internal static void Append(GameScene scene, ref string state)
        {
            state += $" roofHidden {scene._noDrawRoofs} maxZ {scene._maxZ} alphaChanged {scene._alphaChanged}";
        }
    }
}
#endif
