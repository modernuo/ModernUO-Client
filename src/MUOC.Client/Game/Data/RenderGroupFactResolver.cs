using MUOC.Configuration;
using MUOC.Game.Map;
using Uo.Pack;

namespace MUOC.Game.Data;

/// <summary>The shared admission boundary for visual consumers of T09 group facts.</summary>
internal static class RenderGroupFactResolver
{
    internal static bool Enabled(RenderGroupIndex index)
        => Settings.GlobalSettings?.RenderMetadata == true && index is { Enabled: true, Admitted: true };

    internal static bool TryResolve(RenderGroupIndex index, object source, out RenderGroupBinding binding)
    {
        binding = default;
        return Enabled(index) && index.TryResolveObject(source,out binding);
    }

    internal static bool TryResolve(RenderGroupIndex index, in PlacementKey key, out RenderGroupBinding binding)
    {
        binding = default;
        return Enabled(index) && index.TryGetObject(key,out var source) && index.TryResolveObject(source,out binding);
    }
}
