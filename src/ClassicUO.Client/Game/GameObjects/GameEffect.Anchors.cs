using ClassicUO.Assets;
using ClassicUO.Game.Data;

namespace ClassicUO.Game.GameObjects;

internal abstract partial class GameEffect
{
    internal EffectAnchorMotion AnchorMotion;
    internal RenderFactResolver? AnchorResolverForTests;
    internal AnimationsLoader AnchorAnimationsForTests;
}
