using MUOC.Assets;
using MUOC.Game.Data;

namespace MUOC.Game.GameObjects;

internal abstract partial class GameEffect
{
    internal EffectAnchorMotion AnchorMotion;
    internal RenderFactResolver? AnchorResolverForTests;
    internal AnimationsLoader AnchorAnimationsForTests;
}
