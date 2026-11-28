using System;
using ClassicUO.Assets;
using ClassicUO.Ecs;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using Microsoft.Xna.Framework;
using Uo.Pack;

namespace ClassicUO.Game;

/// <summary>Presentation-only attachment to the unchanged canonical flight clock and trajectory.</summary>
internal struct EffectAnchorMotion
{
    private bool _captured, _launch;
    private Vector2 _start, _launchDelta;
    private object _owner;

    internal static Vector2 Screen(int x, int y, int z) => new((x - y) * 22, (x + y) * 22 - z * 4);

    internal static Vector2 VisualOffset(Vector2 start, Vector2 current, Vector2 target,
        Vector2 launchDelta, Vector2 contactDelta, out float contactWeight)
    {
        float length = Vector2.Distance(start, target);
        contactWeight = length > 0 ? Math.Clamp(1 - Vector2.Distance(current, target) / length, 0, 1) : 1;
        return Vector2.Lerp(launchDelta, contactDelta, contactWeight);
    }

    internal void Capture(GameEffect effect, in EffectState state, int x, int y, int z)
    {
        if (_captured) return;
        _captured = true;
        var resolver = effect.AnchorResolverForTests ?? RenderFactResolver.Current;
        _owner = resolver.Enabled ? resolver.Identity : null;
        _start = Screen(x, y, z) + new Vector2(state.OffsetX, state.OffsetY + state.OffsetZ);
        if (_owner == null) return;
        var anims = effect.AnchorAnimationsForTests ?? Client.Game?.UO?.FileManager?.Animations;
        if (anims != null && (state.Ends & EffectState.END_SOURCE_MOBILE) != 0 &&
            TryPoint(effect.World.FindMobile(state.SourceSerial), anims, in resolver, PoseVisualFields.LaunchMain, out var point))
        {
            _launch = true;
            _launchDelta = new Vector2(point.X - state.OffsetX, point.Y - state.OffsetY - state.OffsetZ);
        }
    }

    internal void Apply(GameEffect effect, in EffectState state, ref EffectSpriteInput input)
    {
        var resolver = effect.AnchorResolverForTests ?? RenderFactResolver.Current;
        if (!_captured || !resolver.Enabled || !ReferenceEquals(_owner, resolver.Identity)) return;
        var current = Screen(state.X, state.Y, state.Z) + new Vector2(state.OffsetX, state.OffsetY + state.OffsetZ);
        var target = Screen(state.TargetX, state.TargetY, state.TargetZ);
        var contact = Vector2.Zero;
        bool hasContact = false;
        var anims = effect.AnchorAnimationsForTests ?? Client.Game?.UO?.FileManager?.Animations;
        if (anims != null && (state.Ends & (EffectState.END_TARGET | EffectState.END_TARGET_MOBILE | EffectState.END_TARGET_GONE)) ==
            (EffectState.END_TARGET | EffectState.END_TARGET_MOBILE))
        {
            // The canonical endpoint hook owns liveness/rekeying. This read never changes its state.
            var row = EcsRead.Row(state.TargetEntity);
            if (!row.IsNull && row.TryGet(out Serial serial) && serial.Value == state.TargetSerial &&
                TryPoint(effect.World.FindMobile(state.TargetSerial), anims, in resolver, PoseVisualFields.Contact, out var point))
            {
                hasContact = true;
                contact = new Vector2(point.X, point.Y);
            }
        }
        input.VisualOffset = VisualOffset(_start, current, target, _launchDelta, contact, out float t);
        input.ContactWeight = t;
        if (!_launch && !hasContact) return;
        if ((state.Flags & EffectState.FLAG_FIXED_DIR) == 0)
        {
            var aim = target + contact - current - input.VisualOffset;
            if (aim.LengthSquared() > 0) input.Angle = MathF.Atan2(-aim.Y, -aim.X);
        }
    }

    private static bool TryPoint(Mobile mobile, AnimationsLoader anims, in RenderFactResolver resolver,
        PoseVisualFields field, out RenderPoint point)
    {
        point = default;
        if (mobile == null || mobile.IsDestroyed || !MobileEntityLookup.TryGet(mobile, out var entity)) return false;
        var row = EcsRead.Row(entity);
        if (!row.Has<MobileRenderState>()) return false;
        if (mobile.FrameCache?.PosePickValid == true)
            return MobilePose.TryPresentedAnchor(mobile.FrameCache, in resolver, in row.Get<MobileRenderState>(), field, out point);
        return MobilePose.TryAnchor(anims, in resolver, in row.Get<AnimationState>(), in row.Get<MobileRenderState>(), field, out point);
    }
}
