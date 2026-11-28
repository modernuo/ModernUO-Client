using ClassicUO.Game.Data;
using ClassicUO.Game.Map;
using Uo.Pack;

namespace ClassicUO.Game.Scenes;

internal interface IRenderFoliageVisitor
{
    void Visit(object member);
}

internal static class RenderFoliageGroups
{
    internal static bool IsMember(RenderGroupIndex index, object instance) => TrySeed(index,instance,out _);

    internal static bool TrySeed(RenderGroupIndex index, object instance, out RenderGroupBinding seed)
    {
        seed = default;
        if (!RenderGroupFactResolver.TryResolve(index,instance,out seed) || seed.Facts.Role != RenderGroupRole.Foliage) return false;
        foreach (var row in index.Members(seed.Group.Id))
            if (!index.IsBlockValid(row.Key.Block)) return false;
        return true;
    }

    internal static bool Visit<T>(RenderGroupIndex index, object instance, ref T visitor) where T : struct, IRenderFoliageVisitor
    {
        if (!TrySeed(index,instance,out var seed)) return false;
        foreach (var row in index.Members(seed.Group.Id))
            if (RenderGroupFactResolver.TryResolve(index,row.Key,out var member) && RenderGroupRelations.Foliage(true,seed,member) &&
                index.TryGetObject(row.Key,out var obj)) visitor.Visit(obj);
        return true;
    }
}
