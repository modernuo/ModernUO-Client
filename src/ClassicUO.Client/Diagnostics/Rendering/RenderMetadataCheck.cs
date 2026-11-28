#if CUO_DEVTOOLS
// Checks mount facts against frozen legacy selection/seat behavior; render_metadata, CUO_RENDER_METADATA_CHECK=1.
// Lifetime: TEMPORARY; retire with the old mount fallback and migration switch after acceptance.
// Observes fresh shared emission, which seeds both renderer recordings. Replay geometry is covered by CUO_MOBILE_CACHE_CHECK.
using System;
using System.Diagnostics;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Ecs;
using ClassicUO.Utility.Logging;
using Uo.Pack;

namespace ClassicUO.Rendering.Diagnostics
{
    internal sealed class RenderMetadataCheck
    {
        private static readonly RenderMetadataCheck Session = new(
            Environment.GetEnvironmentVariable("CUO_RENDER_METADATA_CHECK") == "1", static message => Log.Warn(message));
        private readonly bool _on;
        private readonly Action<string> _log;
        private long _checks;
        public long Mismatches { get; private set; }

        internal RenderMetadataCheck(bool on, Action<string> log) { _on = on; _log = log; }

        [Conditional("CUO_DEVTOOLS")]
        internal static void ObserveBody(bool enabled, ushort graphic, ushort animId, ushort body) => Session.CheckBody(enabled, graphic, animId, body);

        [Conditional("CUO_DEVTOOLS")]
        internal static void ObserveOffset(bool enabled, ushort graphic, MountSeat seat, int offset) => Session.CheckOffset(enabled, graphic, seat, offset);

        [Conditional("CUO_DEVTOOLS")]
        internal static void ObservePickEligibility(bool enabled, ushort graphic, ItemVisualFacts facts, bool eligible) =>
            Session.CheckPickEligibility(enabled, graphic, facts, eligible);

        [Conditional("CUO_DEVTOOLS")]
        internal static void ObserveExtract(uint serial, in AnimationState actual, in EquipmentSlots equipment,
            AnimationsLoader animations, int appliedOffset)
        {
            if (!Session._on) return;
            Session.CheckExtract(Settings.GlobalSettings?.RenderMetadata ?? false, serial, in actual, in equipment,
                animations.PackBodies, appliedOffset);
        }

        internal void CheckBody(bool enabled, ushort graphic, ushort animId, ushort body)
        {
            if (!_on) return;
            ushort expected = MountTable.MountBody(graphic, animId);
            if (body != expected && ++Mismatches <= 20)
                _log($"[render-metadata-check] switch={enabled} item=0x{graphic:X4} anim={animId} body expected={expected} actual={body}");
            Summary(enabled);
        }

        internal void CheckOffset(bool enabled, ushort graphic, MountSeat seat, int offset)
        {
            if (!_on) return;
            int expected = seat.RiderOffset(graphic);
            if (offset != expected && ++Mismatches <= 20)
                _log($"[render-metadata-check] switch={enabled} item=0x{graphic:X4} seat={seat.Value} absolute={seat.Absolute} offset expected={expected} actual={offset}");
            Summary(enabled);
        }

        internal void CheckPickEligibility(bool enabled, ushort graphic, ItemVisualFacts facts, bool eligible)
        {
            if (!_on) return;
            // The frozen picker admits tillers too. Only admitted, enabled facts may suppress that path.
            bool expected = graphic != 0x3E96 || !enabled || facts.Fields == 0;
            if (eligible != expected && ++Mismatches <= 20)
                _log($"[render-metadata-check] pick switch={enabled} item=0x{graphic:X4} fields={facts.Fields} expected={expected} actual={eligible}");
            Summary(enabled);
        }

        internal void CheckMounted(bool enabled, uint serial, in AnimationState actual, in EquipmentSlots equipment)
        {
            if (!_on) return;
            bool expected = equipment.MountItem != 0 && equipment.MountGraphic != 0x3E96
                && MountTable.MountBody(equipment.MountGraphic, equipment.MountAnimId) != ushort.MaxValue;
            bool mounted = (actual.Flags & AnimStateFlags.Mounted) != 0;
            if ((equipment.Mounted != expected || mounted != expected) && ++Mismatches <= 20)
                _log($"[render-metadata-check] mounted switch={enabled} serial=0x{serial:X8} item=0x{equipment.MountGraphic:X4} anim={equipment.MountAnimId} expected={expected} slots={equipment.Mounted} state={mounted}");
            Summary(enabled);
        }

        internal void CheckExtract(bool enabled, uint serial, in AnimationState actual, in EquipmentSlots equipment,
            ReadOnlySpan<AnimBodyEntry> bodies, int appliedOffset)
        {
            if (!_on) return;
            CheckMounted(enabled, serial, in actual, in equipment);
            ushort body = MountTable.MountBody(equipment.MountGraphic, equipment.MountAnimId);
            bool expectedDraw = (actual.Flags & AnimStateFlags.Human) != 0 && equipment.MountItem != 0
                && equipment.MountGraphic != 0x3E96 && body != ushort.MaxValue && body < bodies.Length;
            int expectedOffset = expectedDraw ? bodies[body].MountSeat.RiderOffset(equipment.MountGraphic) : 0;
            ushort expectedBody = expectedDraw ? body : (ushort)0;
            bool actualDraw = (actual.Flags & AnimStateFlags.MountDrawn) != 0;
            if ((actualDraw != expectedDraw || actual.MountBody != expectedBody || actual.MountOffsetY != expectedOffset
                || (actualDraw && appliedOffset != expectedOffset)) && ++Mismatches <= 20)
                _log($"[render-metadata-check] extract switch={enabled} serial=0x{serial:X8} item=0x{equipment.MountGraphic:X4} expectedDraw={expectedDraw} actualDraw={actualDraw} expectedBody={expectedBody} actualBody={actual.MountBody} expectedOffset={expectedOffset} actualOffset={actual.MountOffsetY} applied={appliedOffset}");
            Summary(enabled);
        }

        private void Summary(bool enabled)
        {
            if ((++_checks & 4095) == 0)
                _log($"[render-metadata-check] summary switch={enabled} checks={_checks} mismatches={Mismatches}");
        }
    }
}
#endif
