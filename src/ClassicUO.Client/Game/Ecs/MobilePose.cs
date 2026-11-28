using ClassicUO.Assets;
using ClassicUO.Game.Data;
using ClassicUO.Renderer;
using Uo.Pack;

namespace ClassicUO.Game;

/// <summary>Visual frame normalization only. These facts never enter mobile clocks or gameplay readers.</summary>
internal static class MobilePose
{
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

    internal static bool HasGeometry(AnimationsLoader anims, in RenderFactResolver resolver,
        in ClassicUO.Ecs.AnimationState state, in ClassicUO.Ecs.EquipmentSlots equipment)
    {
        if (!resolver.Enabled || resolver.Metadata.Poses.Records.IsEmpty) return false;
        var kind = (state.Flags & ClassicUO.Ecs.AnimStateFlags.CharSitting) != 0 ? PoseKind.Seated : PoseKind.Live;
        const PoseVisualFields shape = PoseVisualFields.Ground | PoseVisualFields.SliceProfile | PoseVisualFields.Invisible;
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

    private static bool HasLayer(AnimationsLoader anims, in RenderFactResolver resolver, ushort body, byte action,
        in ClassicUO.Ecs.AnimationState state, PoseKind kind, bool equip, PoseVisualFields mask)
    {
        if (!MobileSpriteExtract.TryGetFrames(anims, body, action, state.Dir, equip, false, out _, out int count, out _)) return false;
        var facts = Facts(anims, in resolver, body, action, state.Facing, kind, (ushort)System.Math.Min(state.Frame, count - 1));
        return (facts.Fields & mask) != 0;
    }
}
