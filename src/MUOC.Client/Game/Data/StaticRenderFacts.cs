using MUOC.Assets;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.Game.Scenes;
using Uo.Pack;

namespace MUOC.Game.Data;

/// <summary>Renderer-neutral static, season and emitter interpretation. Placement identity is never rewritten.</summary>
internal static class StaticRenderFacts
{
    internal static StaticVisualFacts Resolve(in RenderFactResolver resolver, ushort original, ushort drawn,
        in PlacementKey placement, in StaticVisualFacts canonical, RenderContext context = RenderContext.World)
    {
        var patch = resolver.Enabled ? resolver.Metadata.ResolveStatic(original, drawn, in placement, context) : default;
        // A clear selects drawn canonical fallback, rather than zero or the original authored value.
        var result = canonical.Overlay(patch with { ClearFields = 0 });
#if MUOC_DEVTOOLS
        global::MUOC.Rendering.Diagnostics.RenderStaticMetadataCheck.Observe(resolver.Enabled, original, drawn, context, canonical, result);
#endif
        return result;
    }

    internal static bool IsVegetation(in StaticVisualFacts f, bool impassable) =>
        (f.Classification & StaticClassification.Vegetation) != 0 || !impassable &&
        ((f.Classification & StaticClassification.PassableVegetation) != 0 ||
         f.Tree is TreePresentation.ImpassableHatched or TreePresentation.ImpassablePlain);

    internal static bool IsTree(in StaticVisualFacts f, bool impassable, out int stump)
    {
        stump = f.Tree is TreePresentation.Plain or TreePresentation.ImpassablePlain ? 1 : 0;
        return f.Tree is TreePresentation.Hatched or TreePresentation.Plain || impassable &&
            f.Tree is TreePresentation.ImpassableHatched or TreePresentation.ImpassablePlain;
    }

    internal static ushort SeasonGraphic(in RenderFactResolver r, GraphicKind kind, ushort original, byte season, ushort fallback)
    {
        var f = r.Enabled ? r.Metadata.ResolveSeason(kind, original, season) : default;
        ushort result = f.HasReplacement && !IsReplaced(kind, original, season, f.Replacement) ? f.Replacement : fallback;
#if MUOC_DEVTOOLS
        global::MUOC.Rendering.Diagnostics.RenderStaticMetadataCheck.ObserveScalar(r.Enabled, original, "season-graphic", fallback, result);
#endif
        return result;
    }

    // a pack from before the stock table was corrected
    private static bool IsReplaced(GraphicKind kind, ushort original, byte season, ushort replacement)
    {
        if (kind == GraphicKind.Static && season is 0 or 3)
        {
            foreach (var row in SeasonDefaults.Replaced)
            {
                if (row.Graphic == original && row.Season == season && row.Replacement == replacement) return true;
            }
        }

        return kind == GraphicKind.Land && season == 3 && System.Array.IndexOf(SeasonDefaults.ReplacedWinterLand, (original, replacement)) >= 0;
    }

    internal static bool SeasonVisible(in RenderFactResolver r, GraphicKind kind, ushort original, byte season, bool fallback)
    {
        var f = r.Enabled ? r.Metadata.ResolveSeason(kind, original, season) : default;
        bool result = f.HasVisible ? f.Visible : fallback;
#if MUOC_DEVTOOLS
        global::MUOC.Rendering.Diagnostics.RenderStaticMetadataCheck.ObserveScalar(r.Enabled, original, "season-visible", fallback ? 1 : 0, result ? 1 : 0);
#endif
        return result;
    }

    internal static void LightPoint(in StaticVisualFacts f, int ax, int ay, int width, int height,
        int fallbackX, int fallbackY, out int x, out int y)
    {
        x = f.Has(StaticVisualFields.LightPoint) ? ax - ((width >> 1) - 22) + f.LightPoint.X : fallbackX;
        y = f.Has(StaticVisualFields.LightPoint) ? ay - (height - 44) + f.LightPoint.Y : fallbackY;
    }

    internal static byte Facing(in StaticVisualFacts f, int width, int bx, int bw) => f.Has(StaticVisualFields.Facing)
        ? f.Facing switch { StaticFacing.X => LightOcclusion.FacingSouth, StaticFacing.Y => LightOcclusion.FacingEast,
            StaticFacing.Both => (byte)(LightOcclusion.FacingEast | LightOcclusion.FacingSouth), _ => LightOcclusion.FacingNone }
        : LightOcclusion.Facing(width, bx, bw);
    internal static int SourceTop(in StaticVisualFacts f, int fallback) => f.Has(StaticVisualFields.LightExtent) ? f.LightExtent.MaxZ : fallback;
    internal static LightClass LightClass(in StaticVisualFacts f, LightClass fallback) => f.Has(StaticVisualFields.LightClass) ? f.LightClass : fallback;

    internal static bool CotAllowed(ushort original, ushort drawn, bool canonical)
    {
        var f = For(original, drawn);
        return f.Cot switch { CotOverride.Eligible => true, CotOverride.Exempt => false, _ => canonical };
    }

    internal static bool CanBeTransparent(in StaticTiles data) => data.Height > 5 || data.Height == 0 || data.IsRoof ||
        data.IsSurface && data.IsBackground || data.IsWall || data.Height == 5 && data.IsSurface && !data.IsBackground;

    internal static bool CotCapability(GameObject source, bool creationTime)
    {
        // Keep the legacy creation-time cache intact. Only an authored seasonal replacement
        // needs capability from its current tile; unrelated/admission-absent facts cannot refresh it.
        // A house keeps its graphics, whatever the rows say.
        if (source is Multi || !SeasonManager.UsesAlternate(GraphicKind.Static, source.World.SeasonArt, Original(source)) &&
            (!HasSeasonFamily || !RenderFactResolver.Current.Metadata.ResolveSeason(GraphicKind.Static,
                Original(source), (byte)source.World.Season).HasReplacement)) return creationTime;
        return CanBeTransparent(in Client.Game.UO.FileManager.TileData.StaticData[source.Graphic]);
    }

    // Fallback light geometry follows source art; opted-in item presentation uses its selected world frame.
    internal static uint SourceFrame(GameObject source)
    {
        if (source is Item item && ItemVisualRules.HasPresentation(item)) return DrawnFrame(item);
        ushort graphic = source is Item sourceItem ? sourceItem.DisplayedGraphic : source.Graphic;
        return (uint)(graphic + RenderAnimationPhase.For(source, graphic).Offset);
    }

    internal static ushort DrawnFrame(GameObject source)
    {
        ushort drawn = Drawn(source);
        bool groundItem = source is Item { OnGround: true };
        if (groundItem)
        {
            var item = (Item)source;
            drawn = ItemVisualRules.DrawnBase(item, item.ItemData.IsAnimated);
        }
        if (source is Static or Multi || groundItem)
            drawn = (ushort)(drawn + RenderAnimationPhase.For(source, drawn).Offset);
        return drawn;
    }

    internal static ushort Original(GameObject obj) => obj switch
    {
        Static s => s.OriginalGraphic,
        Multi m => m.OriginalGraphic,
        Item item => item.Graphic,
        _ => obj.Graphic
    };

    internal static ushort Drawn(GameObject obj) => obj switch
    {
        Item item => item.WorldDisplayedGraphic,
        Static s => StaticFilters.IsTree(s.OriginalGraphic, s.Graphic, out _) &&
            ShardRules.StumpsTrees(MUOC.Configuration.ProfileManager.CurrentProfile) ? Constants.TREE_REPLACE_GRAPHIC : s.Graphic,
        GameEffect effect when !Records.IsNull(effect.EcsEntity) => Records.Get<MUOC.Ecs.EffectState>(effect.EcsEntity).AnimGraphic,
        _ => obj.Graphic
    };

    internal static StaticVisualFacts For(GameObject obj) => For(Original(obj),
        obj is Item { OnGround: true } item && ItemVisualRules.HasPresentation(item)
            ? ItemVisualRules.DrawnBase(item, item.ItemData.IsAnimated) : Drawn(obj),
        obj is GameEffect ? RenderContext.Effect : RenderContext.World);

    internal static StaticVisualFacts For(ushort original, ushort drawn, RenderContext context = RenderContext.World) =>
        Resolve(RenderFactResolver.Current, original, drawn, default, default, context);

    internal static bool HasStaticFamily => RenderFactResolver.Current.Enabled &&
        (Client.Game?.UO?.FileManager?.Pack?.RenderStaticsPresent ?? false);
    internal static bool HasSeasonFamily => RenderFactResolver.Current.Enabled &&
        (Client.Game?.UO?.FileManager?.Pack?.RenderSeasonsPresent ?? false);
}
