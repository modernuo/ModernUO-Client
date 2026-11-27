using ClassicUO.Utility.Logging;
using Uo.Pack;

namespace ClassicUO.Game.Map;

internal sealed partial class Map
{
    internal RenderGroupIndex RenderGroups { get; private set; }

    private void InitializeRenderGroups()
    {
        bool enabled = Configuration.Settings.GlobalSettings?.RenderGroupMetadata ?? false;
        if (!enabled && !RenderGroupIndex.ShadowRequested) return;
        var maps = Client.Game.UO.FileManager.Maps;
        var pack = Client.Game.UO.FileManager.Pack;
        var session = RenderGroupSession.For(_world, pack);
        RenderGroups = RenderGroupIndex.LoadValidated(pack.Root, (ushort)Index, enabled,
            (directory, k) => maps.TryGetBlock(k.Facet, k.X, k.Y, out var b) && directory.ValidateBlock(k, b.Land, b.Statics), out string reason, session);
        if (reason != null && session.ReportOnce((ushort)Index)) Log.Warn($"render groups: facet={Index} disabled: {reason}");
    }

    internal void LoadRenderGroupBlock(int x, int y, System.ReadOnlySpan<LandCell> land, System.ReadOnlySpan<StaticCell> statics)
    {
        if (RenderGroups == null || !RenderGroups.Admitted) return;
        var key = new RenderMapBlockKey((ushort)Index, (ushort)x, (ushort)y);
        if (RenderGroups.ReferencesBlock(key))
        {
            System.Span<byte> hash = stackalloc byte[32];
            RenderPlacementSource.WriteHash(land, statics, hash);
            RenderGroups.LoadBlock(key, hash);
        }
    }

    internal void BindRenderGroupSource(object instance, int sourceOrdinal, int x, int y)
        => RenderGroups?.BindSourceObject(instance, new((ushort)Index, (ushort)x, (ushort)y), sourceOrdinal);

    internal void UnloadRenderGroupBlock(int x, int y)
        => RenderGroups?.UnloadBlock(new((ushort)Index, (ushort)x, (ushort)y));

    /// <summary>Future in-memory block replacement routes call this before rebuilding affected content summaries.</summary>
    internal void InvalidateRenderGroupBlock(int x, int y)
    {
        RenderGroups?.ReplaceBlock(new((ushort)Index, (ushort)x, (ushort)y));
        NoteContentChanged(x, y);
    }
}
