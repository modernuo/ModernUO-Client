using ClassicUO.Utility.Logging;
using System.Linq;
using Uo.Pack;

namespace ClassicUO.Game.Map;

internal sealed partial class Map
{
    internal RenderGroupIndex RenderGroups { get; private set; }
    internal RenderPlacementPatchIndex RenderPlacementPatches { get; private set; }

    private void InitializeRenderGroups()
    {
        InitializeRenderPlacementPatches();
        bool enabled = Configuration.Settings.GlobalSettings?.RenderGroupMetadata ?? false;
        if (!enabled && !RenderGroupIndex.ShadowRequested) return;
        var maps = Client.Game.UO.FileManager.Maps;
        var pack = Client.Game.UO.FileManager.Pack;
        var session = RenderGroupSession.For(_world, pack);
        RenderGroups = RenderGroupIndex.LoadValidated(pack.Root, (ushort)Index, enabled,
            (directory, k) => maps.TryGetBlock(k.Facet, k.X, k.Y, out var b) && directory.ValidateBlock(k, b.Land, b.Statics), out string reason, session);
        var profiles = pack.RenderMetadata.Poses.Profiles.HasEnclosures ? pack.RenderMetadata.Poses.Profiles : pack.RenderMetadata.Clips.Profiles;
        string enclosureReason = RenderGroups.AdmitEnclosures(profiles);
        if (enclosureReason != null) Log.Warn($"render enclosures: facet={Index} disabled: {enclosureReason}");
        if (reason != null && session.ReportOnce((ushort)Index)) Log.Warn($"render groups: facet={Index} disabled: {reason}");
    }

    internal void LoadRenderGroupBlock(int x, int y, System.ReadOnlySpan<LandCell> land, System.ReadOnlySpan<StaticCell> statics)
    {
        RenderPlacementPatches?.LoadBlock(new((ushort)Index, (ushort)x, (ushort)y), land, statics);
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
    {
        var block = new RenderMapBlockKey((ushort)Index, (ushort)x, (ushort)y);
        RenderGroups?.BindSourceObject(instance, block, sourceOrdinal);
        RenderPlacementPatches?.BindSourceObject(instance, block, sourceOrdinal);
    }

    internal void UnloadRenderGroupBlock(int x, int y)
    {
        var block = new RenderMapBlockKey((ushort)Index, (ushort)x, (ushort)y);
        RenderGroups?.UnloadBlock(block);
        RenderPlacementPatches?.UnloadBlock(block);
    }

    /// <summary>Future in-memory block replacement routes call this before rebuilding affected content summaries.</summary>
    internal void InvalidateRenderGroupBlock(int x, int y)
    {
        RenderGroups?.ReplaceBlock(new((ushort)Index, (ushort)x, (ushort)y));
        RenderPlacementPatches?.ReplaceBlock(new((ushort)Index, (ushort)x, (ushort)y));
        NoteContentChanged(x, y);
    }

    private void InitializeRenderPlacementPatches()
    {
        if (!(Configuration.Settings.GlobalSettings?.RenderMetadata ?? false)) return;
        var pack = Client.Game.UO.FileManager.Pack;
        var session = RenderGroupSession.For(_world, pack);
        var set = session.Patches(pack, (ushort)Index, out string reason);
        if (reason == null)
        {
            var maps = Client.Game.UO.FileManager.Maps;
            RenderPlacementPatches = new(pack.RenderMetadata, set, true,
                k => maps.TryGetBlock(k.Facet, k.X, k.Y, out var b) ? new(b.Land.ToArray(), b.Statics.ToArray()) : default, session);
            reason = RenderPlacementPatches.Reason;
        }
        if (reason != null && session.ReportPatchesOnce((ushort)Index)) Log.Warn($"render placement patches: facet={Index} disabled: {reason}");
    }
}
