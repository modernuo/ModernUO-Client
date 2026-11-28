using MUOC.Configuration;
using MUOC.Assets;
using Uo.Pack;

namespace MUOC.Game.Data
{
    internal readonly record struct ResolvedMount(ushort Body, int RiderOffsetY, bool BodyFromMetadata, bool OffsetFromMetadata);
    // These views reserve the client adapter boundary; their typed facts/fallbacks are extended by the family consumers.
    internal readonly record struct ResolvedPose(PoseKey Key, PoseVisualFacts Facts);
    internal readonly record struct ResolvedStatic(ushort OriginalGraphic, ushort DrawnGraphic, StaticVisualFacts Facts);
    internal readonly record struct ResolvedEffect(ushort OriginalGraphic, ushort DrawnGraphic, StaticVisualFacts Facts);

    /// <summary>Immutable session view of authored facts and current fallbacks. Body seats belong to the selected body
    /// before alias resolution. Both draw backends and picking apply this same relative/absolute seat rule once.</summary>
    internal readonly struct RenderFactResolver
    {
        private readonly RenderMetadata _metadata;
        private readonly object _identity;
        public RenderMetadata Metadata => _metadata ?? RenderMetadata.Empty;
        public object Identity => _identity ?? Metadata;
        public bool Enabled { get; }

        public RenderFactResolver(RenderMetadata metadata, bool enabled)
        {
            _metadata = metadata ?? RenderMetadata.Empty;
            _identity = _metadata;
            Enabled = enabled;
        }

        private RenderFactResolver(RenderMetadata metadata, bool enabled, object identity) : this(metadata, enabled)
        {
            _identity = identity;
        }

        public static RenderFactResolver FromPack(PackAssets pack, bool enabled) => new(pack?.RenderMetadata, enabled, pack);
        internal RenderFactResolver WithEnabled(bool enabled) => new(Metadata, enabled, Identity);

        public static RenderFactResolver Current => FromPack(
            Client.Game?.UO?.FileManager?.Pack, Settings.GlobalSettings?.RenderMetadata ?? false);

        private ItemVisualFacts Item(ushort graphic) => Enabled ? Metadata.ResolveItem(graphic) : default;

        public bool CanPickMount(ushort graphic)
        {
            var facts = Item(graphic);
            bool eligible = graphic != 0x3E96 || (!facts.HasMountBody && !facts.HasRiderOffsetY);
#if MUOC_DEVTOOLS
            global::MUOC.Rendering.Diagnostics.RenderMetadataCheck.ObservePickEligibility(Enabled, graphic, facts, eligible);
#endif
            return eligible;
        }

        public bool UsesMountAnimId(ushort graphic)
        {
            var facts = Item(graphic);
            if (facts.HasMountBody) return facts.MountMode == MountBodyMode.TileAnimId;
            // The frozen ethereal fallback returns before tiledata access, including before assets are loaded.
            return graphic is not (0x3E9B or 0x3E9C or 0x3E9D);
        }

        private static ushort Body(ushort graphic, ushort animId, in ItemVisualFacts facts) => !facts.HasMountBody
            ? MountTable.MountBody(graphic, animId)
            : facts.MountMode switch
            {
                MountBodyMode.None => ushort.MaxValue,
                MountBodyMode.Explicit => facts.Body,
                _ => animId != 0 ? animId : facts.Body
            };

        private static int Offset(ushort graphic, MountSeat seat, in ItemVisualFacts facts) => seat.Absolute
            ? seat.Value : (facts.HasRiderOffsetY ? facts.RiderOffsetY : MountTable.OffsetY(graphic)) + seat.Value;

        public ushort MountBody(ushort graphic, ushort animId)
        {
            var facts = Item(graphic);
            ushort body = Body(graphic, animId, in facts);
#if MUOC_DEVTOOLS
            global::MUOC.Rendering.Diagnostics.RenderMetadataCheck.ObserveBody(Enabled, graphic, animId, body);
#endif
            return body;
        }

        public int MountOffsetY(ushort graphic, MountSeat seat)
        {
            var facts = Item(graphic);
            int offset = Offset(graphic, seat, in facts);
#if MUOC_DEVTOOLS
            global::MUOC.Rendering.Diagnostics.RenderMetadataCheck.ObserveOffset(Enabled, graphic, seat, offset);
#endif
            return offset;
        }

        public ResolvedMount ResolveMount(ushort graphic, ushort animId, MountSeat seat)
        {
            var facts = Item(graphic);
            ushort body = Body(graphic, animId, in facts);
            int offset = Offset(graphic, seat, in facts);
#if MUOC_DEVTOOLS
            global::MUOC.Rendering.Diagnostics.RenderMetadataCheck.ObserveBody(Enabled, graphic, animId, body);
            global::MUOC.Rendering.Diagnostics.RenderMetadataCheck.ObserveOffset(Enabled, graphic, seat, offset);
#endif
            return new ResolvedMount(body, offset, facts.HasMountBody, facts.HasRiderOffsetY && !seat.Absolute);
        }

        public bool IsMounted(uint serial, ushort graphic, ushort animId) =>
            serial != 0 && graphic != 0x3E96 && MountTable.MountBody(graphic, animId) != ushort.MaxValue;

        // Classification precedes action selection: only body-wide Live facts participate.
        internal PoseVisualFacts BodyCapabilities(ushort body) => Enabled ? Metadata.Poses.ResolveBody(body, PoseKind.Live) : default;

        internal bool HasVisualSelectionFacts(ushort body, in AnimGroupInput input) => Enabled &&
            ((BodyCapabilities(body).Fields & (PoseVisualFields.VisualBodyKind | PoseVisualFields.GhostTarget)) != 0 ||
             input.Hand1.Present && (BodyCapabilities(input.Hand1.AnimId).Fields & PoseVisualFields.ActionProfile) != 0 ||
             input.Hand2.Present && (BodyCapabilities(input.Hand2.AnimId).Fields & PoseVisualFields.ActionProfile) != 0);

        public bool VisualHuman(ushort body, bool? fallback = null)
        {
            var f = BodyCapabilities(body);
            bool value = (f.Fields & PoseVisualFields.VisualBodyKind) != 0 ? f.VisualBodyKind != VisualBodyKind.Other : fallback ?? AnimationRules.IsHumanBody(body);
#if MUOC_DEVTOOLS
            global::MUOC.Rendering.Diagnostics.RenderCapabilityCheck.Observe(Enabled, body, f, 0, value ? 1 : 0);
#endif
            return value;
        }

        public bool VisualGargoyle(ushort body, bool cv7000)
        {
            var f = BodyCapabilities(body);
            bool value = cv7000 && ((f.Fields & PoseVisualFields.VisualBodyKind) != 0 ? f.VisualBodyKind == VisualBodyKind.Gargoyle : AnimationRules.IsGargoyleDrawBody(body, true));
#if MUOC_DEVTOOLS
            global::MUOC.Rendering.Diagnostics.RenderCapabilityCheck.Observe(Enabled, body, f, cv7000 ? 1 : 2, value ? 1 : 0);
#endif
            return value;
        }

        public ushort VisualAnimationBody(ushort body) => VisualAnimationBody(body, AnimationRules.BodyForAnimation(body));

        public ushort VisualAnimationBody(ushort body, ushort fallback)
        {
            var f = BodyCapabilities(body);
            ushort value = (f.Fields & PoseVisualFields.GhostTarget) != 0 ? f.GhostTarget : fallback;
#if MUOC_DEVTOOLS
            global::MUOC.Rendering.Diagnostics.RenderCapabilityCheck.Observe(Enabled, body, f, 3, value);
#endif
            return value;
        }

        public MUOC.Ecs.AnimStateFlags VisualBodyFlags(ushort body, MUOC.Ecs.AnimStateFlags flags, bool cv7000)
        {
            var f = BodyCapabilities(body);
            if ((f.Fields & PoseVisualFields.VisualBodyKind) == 0) return flags;
            const MUOC.Ecs.AnimStateFlags mask = MUOC.Ecs.AnimStateFlags.Human | MUOC.Ecs.AnimStateFlags.GargoyleBody;
            flags &= ~mask;
            if (VisualHuman(body)) flags |= MUOC.Ecs.AnimStateFlags.Human;
            if (VisualGargoyle(body, cv7000)) flags |= MUOC.Ecs.AnimStateFlags.GargoyleBody;
            return flags;
        }

        public WeaponActionClass WeaponClass(ushort body)
        {
            var f = BodyCapabilities(body);
            var value = (f.Fields & PoseVisualFields.ActionProfile) != 0 ? Metadata.Poses.Profiles.Find(f.ActionProfile).WeaponClass.Value : AnimationGroupRules.LegacyWeaponClass(body);
#if MUOC_DEVTOOLS
            global::MUOC.Rendering.Diagnostics.RenderCapabilityCheck.ObserveWeapon(Enabled, body, (f.Fields & PoseVisualFields.ActionProfile) != 0, value);
#endif
            return value;
        }

        public ResolvedPose ResolvePose(in PoseKey key) => new(key, Enabled ? Metadata.ResolvePose(in key) : default);
        public ResolvedStatic ResolveStatic(ushort originalGraphic, ushort drawnGraphic, in PlacementKey placement) =>
            new(originalGraphic, drawnGraphic, Enabled ? Metadata.ResolveStatic(originalGraphic, drawnGraphic, in placement) : default);
        public ResolvedEffect ResolveEffect(ushort originalGraphic, ushort drawnGraphic) =>
            new(originalGraphic, drawnGraphic, Enabled ? Metadata.ResolveStatic(originalGraphic, drawnGraphic, default, RenderContext.Effect) : default);
    }
}
