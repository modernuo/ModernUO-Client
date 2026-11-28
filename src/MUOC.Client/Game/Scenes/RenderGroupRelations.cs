using MUOC.Game.Data;
using MUOC.Game.Map;
using MUOC.Game.GameObjects;
using Uo.Pack;

namespace MUOC.Game.Scenes;

internal static class RenderGroupRelations
{
    internal static bool NeedsIndividualView(GameObject obj)
        => RenderFoliageGroups.IsMember(obj.World?.Map?.RenderGroups,obj);

    internal static bool Same(bool enabled, in RenderGroupBinding a, in RenderGroupBinding b, RenderGroupRole role)
        => enabled && a.Group.Id != 0 && a.Group == b.Group && a.Template == b.Template &&
            a.Facts.Role == role && b.Facts.Role == role;

    internal static bool TryContinuitySeed(RenderGroupIndex index, object instance, out RenderGroupBinding seed)
    {
        seed=default;
        if(!RenderGroupFactResolver.TryResolve(index,instance,out seed) || seed.Facts.Role!=RenderGroupRole.Continuity) return false;
        return true;
    }

    internal static bool Continuous(bool enabled, in RenderGroupBinding a, in RenderGroupBinding b)
        => Same(enabled,a,b,RenderGroupRole.Continuity) && a.Facts.Socket == b.Facts.Socket;

    internal static bool Foliage(bool enabled, in RenderGroupBinding a, in RenderGroupBinding b)
        => Same(enabled,a,b,RenderGroupRole.Foliage);
}
