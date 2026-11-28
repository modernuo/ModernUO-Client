// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Configuration;
using ClassicUO.Assets;
using Uo.Pack;

namespace ClassicUO.Game.Data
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
        private readonly RenderStaticTable _statics;
        private RenderStaticTable Statics => _statics ?? Metadata.Statics;
        public RenderMetadata Metadata => _metadata ?? RenderMetadata.Empty;
        public object Identity => _identity ?? Metadata;
        public bool Enabled { get; }

        public RenderFactResolver(RenderMetadata metadata, bool enabled)
        {
            _metadata = metadata ?? RenderMetadata.Empty;
            _identity = _metadata;
            Enabled = enabled;
        }

        private RenderFactResolver(RenderMetadata metadata, bool enabled, object identity, RenderStaticTable statics) : this(metadata, enabled)
        {
            _identity = identity;
            _statics = statics;
        }

        public static RenderFactResolver FromPack(PackAssets pack, bool enabled) => new(pack?.RenderMetadata, enabled, pack, pack?.StaticMetadata);
        internal RenderFactResolver WithEnabled(bool enabled) => new(Metadata, enabled, Identity, Statics);

        public static RenderFactResolver Current => FromPack(
            Client.Game?.UO?.FileManager?.Pack, Settings.GlobalSettings?.RenderMetadata ?? false);

        private ItemVisualFacts Item(ushort graphic) => Enabled ? Metadata.ResolveItem(graphic) : default;

        public bool CanPickMount(ushort graphic)
        {
            var facts = Item(graphic);
            bool eligible = graphic != 0x3E96 || (!facts.HasMountBody && !facts.HasRiderOffsetY);
#if CUO_DEVTOOLS
            global::ClassicUO.Rendering.Diagnostics.RenderMetadataCheck.ObservePickEligibility(Enabled, graphic, facts, eligible);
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
#if CUO_DEVTOOLS
            global::ClassicUO.Rendering.Diagnostics.RenderMetadataCheck.ObserveBody(Enabled, graphic, animId, body);
#endif
            return body;
        }

        public int MountOffsetY(ushort graphic, MountSeat seat)
        {
            var facts = Item(graphic);
            int offset = Offset(graphic, seat, in facts);
#if CUO_DEVTOOLS
            global::ClassicUO.Rendering.Diagnostics.RenderMetadataCheck.ObserveOffset(Enabled, graphic, seat, offset);
#endif
            return offset;
        }

        public ResolvedMount ResolveMount(ushort graphic, ushort animId, MountSeat seat)
        {
            var facts = Item(graphic);
            ushort body = Body(graphic, animId, in facts);
            int offset = Offset(graphic, seat, in facts);
#if CUO_DEVTOOLS
            global::ClassicUO.Rendering.Diagnostics.RenderMetadataCheck.ObserveBody(Enabled, graphic, animId, body);
            global::ClassicUO.Rendering.Diagnostics.RenderMetadataCheck.ObserveOffset(Enabled, graphic, seat, offset);
#endif
            return new ResolvedMount(body, offset, facts.HasMountBody, facts.HasRiderOffsetY && !seat.Absolute);
        }

        public bool IsMounted(uint serial, ushort graphic, ushort animId) =>
            serial != 0 && graphic != 0x3E96 && MountTable.MountBody(graphic, animId) != ushort.MaxValue;

        public ResolvedPose ResolvePose(in PoseKey key) => new(key, Enabled ? Metadata.ResolvePose(in key) : default);
        public ResolvedStatic ResolveStatic(ushort originalGraphic, ushort drawnGraphic, in PlacementKey placement) =>
            new(originalGraphic, drawnGraphic, Enabled ? Statics.Resolve(originalGraphic, drawnGraphic, RenderContext.World) : default);
        public ResolvedEffect ResolveEffect(ushort originalGraphic, ushort drawnGraphic) =>
            new(originalGraphic, drawnGraphic, Enabled ? Statics.Resolve(originalGraphic, drawnGraphic, RenderContext.Effect) : default);
    }
}
