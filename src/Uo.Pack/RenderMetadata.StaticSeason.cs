namespace Uo.Pack;

public sealed partial class RenderMetadata
{
    public RenderStaticTable Statics { get; } = RenderStaticTable.Empty;
    public RenderSeasonTable Seasons { get; } = RenderSeasonTable.Empty;

    public RenderMetadata(IEnumerable<RenderItemRecord> items, IEnumerable<RenderStaticRecord> statics,
        IEnumerable<RenderSeasonRecord> seasons) : this(items)
    {
        Statics = new(statics);
        Seasons = new(seasons);
    }

    public RenderMetadata(RenderMetadata source, RenderPoses poses) : this(source.Items.ToArray(), poses)
    {
        Statics = source.Statics;
        Seasons = source.Seasons;
        Clips = source.Clips;
        PlacementPatches = source.PlacementPatches;
    }

    public StaticVisualFacts ResolveStatic(ushort originalGraphic, ushort drawnGraphic, in PlacementKey placement,
        RenderContext context = RenderContext.World) => Statics.Resolve(originalGraphic, drawnGraphic, context)
            .Overlay(placement.OriginalGraphic == originalGraphic ? PlacementPatches.Find(placement, context) : default);

    public SeasonVisualFacts ResolveSeason(GraphicKind kind, ushort originalGraphic, byte season) => Seasons.Find(kind, originalGraphic, season);
}
