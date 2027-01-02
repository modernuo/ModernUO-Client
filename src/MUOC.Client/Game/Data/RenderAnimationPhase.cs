using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Game.Map;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using Uo.Pack;

namespace MUOC.Game.Data;

internal readonly record struct ResolvedAnimationPhase(sbyte Offset, bool Active)
{
    internal ushort PickGraphic(ushort graphic) => Active ? (ushort)(graphic + Offset) : graphic;
    internal bool NeedsGpuReplacement => Offset != 0;
}

internal readonly record struct AnimationPhaseSource(bool Supported, uint Seed)
{
    internal static AnimationPhaseSource Static(ushort facet, ushort x, ushort y, short z, ushort graphic)
        => new(true, Finish(Mix(Mix(Mix(Mix(Mix(Start(1), facet), x), y), unchecked((uint)z)), graphic)));

    internal static AnimationPhaseSource Item(uint serial)
        => serial == 0 ? default : new(true, Finish(Mix(Start(2), serial)));

    // Supply only an active, source-validated T09 binding. Unknown multi components use default.
    internal static AnimationPhaseSource Group(in RenderGroupBinding binding)
        => binding.Group.Id == 0 || binding.Facts.Role != RenderGroupRole.AnimationSync ? default
            : new(true, Finish(Mix(Mix(Start(binding.Group.IsMulti ? 4u : 3u), binding.Group.Facet), binding.Group.Id)));

    private static uint Start(uint domain) => Mix(2166136261, domain);
    private static uint Mix(uint hash, uint value) => unchecked((hash ^ value) * 16777619);
    private static uint Finish(uint hash)
    {
        unchecked
        {
            hash = (hash ^ (hash >> 16)) * 0x85ebca6b;
            hash = (hash ^ (hash >> 13)) * 0xc2b2ae35;
            return hash ^ (hash >> 16);
        }
    }
}

/// <summary>Shared visual policy over the ordinal published by the existing static animation clock.</summary>
internal static class RenderAnimationPhase
{
    internal static AnimationPhaseSource GroupSource(RenderGroupIndex index, object instance,
        in RenderFactResolver resolver, SeasonArt season)
    {
        if (!resolver.Enabled || index == null || !index.TryResolveObject(instance, out var binding) ||
            binding.Facts.Role != RenderGroupRole.AnimationSync) return default;
        // A partial opt-in cannot tear an explicit object apart. The immutable directory also
        // covers valid unloaded neighbors, while revoked source blocks disable the entire group.
        foreach (var member in index.Members(binding.Group.Id))
        {
            if (!index.IsBlockValid(member.Key.Block)) return default;
            ushort original = member.Key.OriginalGraphic;
            ushort drawn = SeasonManager.GetSeasonGraphic(season, original);
            if (!SeasonManager.UsesAlternate(GraphicKind.Static, season, original))
                drawn = StaticRenderFacts.SeasonGraphic(resolver, GraphicKind.Static, original, (byte)season.Season, drawn);
            if (ShardRules.StumpsTrees(ProfileManager.CurrentProfile) && StaticFilters.IsTree(original, drawn, out _))
                drawn = Constants.TREE_REPLACE_GRAPHIC;
            var facts = resolver.Metadata.ResolveStatic(original, drawn, member.Key);
            if (!facts.Has(StaticVisualFields.PhaseEligible) || !facts.PhaseEligible) return default;
        }
        return AnimationPhaseSource.Group(binding);
    }

    internal static ResolvedAnimationPhase ResolveFrame(in RenderFactResolver resolver, Settings settings,
        ushort original, ushort drawn, in PlacementKey placement, in AnimationPhaseSource source,
        in AnimDataFrame animation, in ArtEntry entry)
    {
        int frame = entry.AnimFramePlusOne - 1;
        bool active = animation.FrameCount is > 0 and <= 64 && (uint)frame < animation.FrameCount &&
            Eligible(resolver, settings, original, drawn, placement, source);
        return new(SelectOffset(resolver, settings, original, drawn, placement, source, animation, frame, entry.AnimOffset), active);
    }

    internal static ResolvedAnimationPhase For(GameObject obj, ushort graphic)
    {
        var fm = Client.Game.UO.FileManager;
        ref var entry = ref fm.Arts.GetEntry(graphic + 0x4000);
        var settings = Settings.GlobalSettings;
        if (!GraphicsTiers.AllowsAnimationPhase(settings)) return Canonical(settings, StaticRenderFacts.Original(obj), graphic, entry.AnimOffset);
        var resolver = RenderFactResolver.Current;
        AnimationPhaseSource source = default;
        PlacementKey placement = default;
        if (obj is Static st)
        {
            var map = st.World.Map;
            var groups = map?.RenderGroups;
            ushort facet = (ushort)(map?.Index ?? 0);
            var block = new RenderMapBlockKey(facet, (ushort)(st.X >> 3), (ushort)(st.Y >> 3));
            if (groups != null && groups.ReferencesBlock(block) && !groups.IsBlockActive(block)) return Canonical(settings, st.OriginalGraphic, graphic, entry.AnimOffset);
            if (groups != null && groups.TryResolveObject(st, out var binding) && binding.Facts.Role == RenderGroupRole.AnimationSync)
                source = GroupSource(groups, st, resolver, st.World.SeasonArt);
            else source = AnimationPhaseSource.Static(facet, st.X, st.Y, st.Z, st.OriginalGraphic);
        }
        else if (obj is Item item && !item.IsMulti && !item.IsCorpse && item.OnGround)
            source = AnimationPhaseSource.Item(item.Serial);
        if (!source.Supported || !fm.AnimData.TryGetAnimData(graphic, out var animation)) return Canonical(settings, StaticRenderFacts.Original(obj), graphic, entry.AnimOffset);
        return ResolveFrame(resolver, settings, StaticRenderFacts.Original(obj), graphic, placement, source, animation, entry);
    }

    internal static sbyte ItemOffset(in ItemSpriteInput item, ushort graphic, ArtLoader arts)
    {
        ref var entry = ref arts.GetEntry(graphic + 0x4000);
        var settings = Settings.GlobalSettings;
        if (item.Multi || item.IsCorpse || !item.OnGround || !GraphicsTiers.AllowsAnimationPhase(settings)) return Canonical(settings, item.Graphic, graphic, entry.AnimOffset).Offset;
        var fm = Client.Game?.UO?.FileManager;
        if (fm?.AnimData == null || !fm.AnimData.TryGetAnimData(graphic, out var animation)) return Canonical(settings, item.Graphic, graphic, entry.AnimOffset).Offset;
        return ResolveFrame(RenderFactResolver.Current, settings, item.Graphic, graphic, default,
            AnimationPhaseSource.Item(item.Serial), animation, entry).Offset;
    }

    private static ResolvedAnimationPhase Canonical(Settings settings, ushort original, ushort drawn, sbyte offset)
    {
#if MUOC_DEVTOOLS
        global::MUOC.Rendering.Diagnostics.RenderAnimationPhaseCheck.Observe(settings?.RenderAnimationPhase == true, settings?.RenderMetadata == true, original, drawn, 0, default, -1, offset, false, offset);
#endif
        return new(offset, false);
    }

    private static bool Eligible(in RenderFactResolver resolver, Settings settings, ushort original, ushort drawn,
        in PlacementKey placement, in AnimationPhaseSource source)
    {
        if (!resolver.Enabled || !GraphicsTiers.AllowsAnimationPhase(settings) || !source.Supported) return false;
        var facts = resolver.Metadata.ResolveStatic(original, drawn, in placement);
        return facts.Has(StaticVisualFields.PhaseEligible) && facts.PhaseEligible;
    }

    internal static sbyte SelectOffset(in RenderFactResolver resolver, Settings settings, ushort original, ushort drawn,
        in PlacementKey placement, in AnimationPhaseSource source, in AnimDataFrame animation, int canonicalFrame, sbyte fallback)
    {
        bool enabled = Eligible(resolver, settings, original, drawn, placement, source);
        sbyte result = enabled ? AnimationPhase.SelectOffset(in animation, canonicalFrame, source.Seed, fallback) : fallback;
#if MUOC_DEVTOOLS
        global::MUOC.Rendering.Diagnostics.RenderAnimationPhaseCheck.Observe(settings?.RenderAnimationPhase == true, resolver.Enabled, original, drawn, source.Seed, in animation, canonicalFrame, fallback, enabled, result);
#endif
        return result;
    }
}
