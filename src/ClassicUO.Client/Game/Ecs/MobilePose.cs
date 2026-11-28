using ClassicUO.Assets;
using ClassicUO.Game.Data;
using ClassicUO.Renderer;
using Uo.Pack;

namespace ClassicUO.Game;

/// <summary>Visual frame normalization only. These facts never enter mobile clocks or gameplay readers.</summary>
internal static class MobilePose
{
    internal static byte DrawFacing(in ClassicUO.Ecs.AnimationState state)
    {
        if ((state.Flags & ClassicUO.Ecs.AnimStateFlags.Sitting) == 0) return state.Facing;
        bool flip = (state.Flags & ClassicUO.Ecs.AnimStateFlags.Mirror) != 0;
        for (byte facing = 0; facing < 8; facing++)
        {
            var mapped = AnimConst.MapDirection(facing);
            if (mapped.Stored == state.Dir && mapped.Mirrored == flip) return facing;
        }
        return state.Facing;
    }

    internal static PoseVisualFacts Facts(AnimationsLoader anims, in RenderFactResolver resolver,
        ushort body, byte action, byte facing, PoseKind kind, ushort ordinal)
    {
        if (!resolver.Enabled || resolver.Metadata.Poses.Records.IsEmpty) return default;
        var key = new PoseKey(anims.ResolveBody(body, false, out _), action, (byte)(facing & 7), kind, ordinal);
        return resolver.ResolvePose(in key).Facts;
    }

    internal static RenderPoint RiderOrigin(AnimationsLoader anims, in RenderFactResolver resolver,
        in ClassicUO.Ecs.AnimationState state, RenderPoint ground) => RiderOrigin(anims, in resolver, in state, ground, out _);

    internal static RenderPoint RiderOrigin(AnimationsLoader anims, in RenderFactResolver resolver,
        in ClassicUO.Ecs.AnimationState state, RenderPoint ground, out bool authored)
    {
        authored = false;
        bool flip = (state.Flags & ClassicUO.Ecs.AnimStateFlags.Mirror) != 0;
        if (resolver.Enabled && !resolver.Metadata.Poses.Records.IsEmpty && MobileSpriteExtract.TryGetFrames(anims, state.MountBody, state.MountGroup, state.Dir, false, false,
            out uint first, out int count, out _))
        {
            ushort ordinal = (ushort)System.Math.Min(state.Frame, count - 1);
            var facts = Facts(anims, in resolver, state.MountBody, state.MountGroup, state.Facing, PoseKind.Live, ordinal);
            authored = (facts.Fields & PoseVisualFields.RiderSeat) != 0;
            return RenderProfileGeometry.RiderOrigin(in anims.PackFrames[first + ordinal], ground, flip, in facts, state.MountOffsetY);
        }
        return new RenderPoint(ground.X, ground.Y + state.MountOffsetY);
    }

    // Relative to the physical tile center, including the currently drawn step/seat transform.
    internal static bool TryAnchor(AnimationsLoader anims, in RenderFactResolver resolver,
        in ClassicUO.Ecs.AnimationState state, in ClassicUO.Ecs.MobileRenderState render, PoseVisualFields field, out RenderPoint point)
    {
        point = default;
        if (!resolver.Enabled || !MobileSpriteExtract.TryGetFrames(anims, state.Body, state.Group, state.Dir, false, false,
            out uint first, out int count, out _)) return false;
        ushort ordinal = (ushort)System.Math.Min(state.Frame, count - 1);
        var kind = (state.Flags & ClassicUO.Ecs.AnimStateFlags.CharSitting) != 0 ? PoseKind.Seated : PoseKind.Live;
        var facts = Facts(anims, in resolver, state.Body, state.Group, DrawFacing(in state), kind, ordinal);
        if ((facts.Fields & field) == 0 || (facts.Fields & PoseVisualFields.Invisible) != 0 && facts.Invisible) return false;
        var origin = new RenderPoint(render.OffsetX, render.OffsetY - 3);
        if ((state.Flags & ClassicUO.Ecs.AnimStateFlags.MountDrawn) != 0)
            origin = RiderOrigin(anims, in resolver, in state, origin);
        else if ((state.Flags & ClassicUO.Ecs.AnimStateFlags.Sitting) != 0)
            origin = new RenderPoint(origin.X + state.SitX, origin.Y + state.SitY);
        ref readonly var frame = ref anims.PackFrames[first + ordinal];
        bool flip = (state.Flags & ClassicUO.Ecs.AnimStateFlags.Mirror) != 0;
        var top = RenderProfileGeometry.TopLeft(in frame, origin, flip, in facts);
        if (frame.Sprite.OrigW == 0 || frame.Sprite.OrigH == 0) return false;
        var local = RenderProfileGeometry.Point(facts.Anchor(field), frame.Sprite.OrigW, (facts.Mirrored & field) != 0, 0, 0);
        if (kind == PoseKind.Seated)
        {
            var rows = default(SitDeform.BodyRows);
            var landmarks = (facts.Fields & PoseVisualFields.LandmarkProfile) != 0 ? resolver.Metadata.Poses.Profiles.Find(facts.LandmarkProfile) : null;
            var mod = SitDeform.Mod(ref rows, top.Y, frame.Sprite.OrigH, false, true, landmarks);
            local = RenderProfileGeometry.SeatedPoint(local, frame.Sprite.OrigH, flip, mod);
        }
        point = new RenderPoint(top.X + local.X, top.Y + local.Y);
        return true;
    }

    internal static bool HasGeometry(AnimationsLoader anims, in RenderFactResolver resolver,
        in ClassicUO.Ecs.AnimationState state, in ClassicUO.Ecs.EquipmentSlots equipment)
    {
        if (!resolver.Enabled || resolver.Metadata.Poses.Records.IsEmpty) return false;
        var kind = (state.Flags & ClassicUO.Ecs.AnimStateFlags.CharSitting) != 0 ? PoseKind.Seated : PoseKind.Live;
        const PoseVisualFields shape = PoseVisualFields.Ground | PoseVisualFields.SliceProfile | PoseVisualFields.Invisible | PoseVisualFields.LandmarkProfile;
        if (HasLayer(anims, in resolver, state.Body, state.Group, in state, kind, false, shape)) return true;
        if ((state.Flags & ClassicUO.Ecs.AnimStateFlags.MountDrawn) != 0 &&
            HasLayer(anims, in resolver, state.MountBody, state.MountGroup, in state, PoseKind.Live, false, shape | PoseVisualFields.RiderSeat)) return true;
        for (int i = 0; i < equipment.Count; i++)
        {
            ref readonly var slot = ref equipment.Slots[i];
            if (HasLayer(anims, in resolver, slot.DrawBody, slot.Group == 0xFF ? state.Group : slot.Group, in state, kind, true, shape)) return true;
        }
        return false;
    }

    internal static bool HasChairGeometry(in RenderFactResolver resolver, in ClassicUO.Ecs.AnimationState state, int graphic) =>
        (state.Flags & ClassicUO.Ecs.AnimStateFlags.Sitting) != 0 && graphic is >= 0 and <= ushort.MaxValue &&
        resolver.ResolveStatic((ushort)graphic, (ushort)graphic, default).Facts.Has(StaticVisualFields.Chair);

    internal static bool HasPresentationFacts(AnimationsLoader anims, in RenderFactResolver resolver,
        in ClassicUO.Ecs.AnimationState state, in ClassicUO.Ecs.EquipmentSlots equipment)
    {
        if (HasGeometry(anims, in resolver, in state, in equipment)) return true;
        if (!resolver.Enabled) return false;
        var kind = (state.Flags & ClassicUO.Ecs.AnimStateFlags.CharSitting) != 0 ? PoseKind.Seated : PoseKind.Live;
        const PoseVisualFields anchors = PoseVisualFields.Light | PoseVisualFields.LaunchMain | PoseVisualFields.LaunchOff | PoseVisualFields.Contact | PoseVisualFields.ShadowOrigin | PoseVisualFields.ShadowCaster;
        if (HasLayer(anims, in resolver, state.Body, state.Group, in state, kind, false, anchors)) return true;
        if ((state.Flags & ClassicUO.Ecs.AnimStateFlags.MountDrawn) != 0 &&
            HasLayer(anims, in resolver, state.MountBody, state.MountGroup, in state, PoseKind.Live, false,
                PoseVisualFields.ShadowOrigin | PoseVisualFields.ShadowCaster)) return true;
        for (int i = 0; i < equipment.Count; i++)
        {
            ref readonly var slot = ref equipment.Slots[i];
            if (HasLayer(anims, in resolver, slot.DrawBody, slot.Group == 0xFF ? state.Group : slot.Group, in state, kind, true, anchors)) return true;
        }
        return false;
    }

    internal static bool TryPresentedAnchor(MobileFrameCache cache, in RenderFactResolver resolver,
        in ClassicUO.Ecs.MobileRenderState render, PoseVisualFields field, out RenderPoint point)
    {
        point = default;
        if (!resolver.Enabled || cache == null || !cache.PosePickValid || !ReferenceEquals(cache.PosePickOwner, resolver.Identity) ||
            !cache.PresentedAnchors.TryGet(field, out var local)) return false;
        point = new RenderPoint(local.X + render.OffsetX - 22, local.Y + render.OffsetY - 22);
        return true;
    }

    private static bool HasLayer(AnimationsLoader anims, in RenderFactResolver resolver, ushort body, byte action,
        in ClassicUO.Ecs.AnimationState state, PoseKind kind, bool equip, PoseVisualFields mask)
    {
        if (!MobileSpriteExtract.TryGetFrames(anims, body, action, state.Dir, equip, false, out _, out int count, out _)) return false;
        var facts = Facts(anims, in resolver, body, action, DrawFacing(in state), kind, (ushort)System.Math.Min(state.Frame, count - 1));
        return (facts.Fields & mask) != 0;
    }
}
