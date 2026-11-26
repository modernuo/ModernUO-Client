#if CUO_DEVTOOLS
// Records actual roof/max-Z state in requested FrameBurst sequences; controlled by burst command.
// TEMPORARY: retain until Gradient transition acceptance completes.
using System.Diagnostics;
namespace ClassicUO.Game.Scenes;
internal partial class GameScene
{
    private static class RoofTransitionCheck
    {
        [Conditional("CUO_DEVTOOLS")]
        internal static void Append(GameScene scene, ref string state)
        {
            state += $" roofHidden {scene._noDrawRoofs} maxZ {scene._maxZ} alphaChanged {scene._alphaChanged}";
        }
    }
}
#endif
