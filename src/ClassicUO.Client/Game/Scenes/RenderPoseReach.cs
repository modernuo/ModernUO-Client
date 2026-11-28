using System;
using ClassicUO.Assets;
using ClassicUO.Game.Data;
using ClassicUO.Renderer;
using Uo.Pack;

namespace ClassicUO.Game.Scenes;

internal static class RenderPoseReach
{
    // Conservative over every resolved action/direction/frame, once per body and immutable owner.
    internal static BodyReach.Reach Expand(AnimationsLoader anims, ushort body, bool trim, BodyReach.Reach baseline, in RenderFactResolver resolver)
    {
        if (body >= anims.BodyCount || !resolver.Enabled || resolver.Metadata.Poses.Records.IsEmpty) return baseline;
        int side = baseline.Side, shadow = baseline.SideShadow, up = baseline.Up, down = baseline.Down;
        for (ushort action = 0; action < anims.GetBody(body).ActionCount; action++)
        for (byte direction = 0; direction < 8; direction++)
        {
            var mapped = AnimConst.MapDirection(direction);
            if (!anims.TryGetDirection(body, action, mapped.Stored + 3, out var dir)) continue;
            for (ushort ordinal = 0; ordinal < dir.FrameCount; ordinal++)
            {
                ref readonly var frame = ref anims.PackFrames[dir.FirstFrame + ordinal];
                var sp = frame.Sprite;
                if (!sp.Present) continue;
                for (int kind = 0; kind < 2; kind++)
                {
                    var key = new PoseKey(body, action, direction, kind == 0 ? PoseKind.Live : PoseKind.Seated, ordinal);
                    var facts = resolver.ResolvePose(in key).Facts;
                    if ((facts.Fields & (PoseVisualFields.Ground | PoseVisualFields.ShadowOrigin)) == 0) continue;
                    bool flip = mapped.Mirrored;
                    var origin = RenderProfileGeometry.TopLeft(in frame, new RenderPoint(22, 19), flip, in facts);
                    int tx = trim ? sp.TrimX : 0, ty = trim ? sp.TrimY : 0, w = trim ? sp.W : sp.OrigW, h = trim ? sp.H : sp.OrigH;
                    int left = origin.X + (flip ? sp.OrigW - tx - w : tx);
                    side = Math.Max(side, Math.Max(-left, left + w - 44));
                    shadow = Math.Max(shadow, side + (sp.OrigH - ty + 1) / 2);
                    up = Math.Max(up, -origin.Y - ty);
                    down = Math.Max(down, origin.Y + ty + h - 44);
                    // Ground-only poses keep the original reach; default eligibility is not authored shadow geometry.
                    if ((facts.Fields & (PoseVisualFields.ShadowCaster | PoseVisualFields.ShadowOrigin)) != 0
                        && RenderProfileGeometry.CastsClassicShadow(facts.ShadowCaster, true))
                    {
                        var shadowTop = RenderProfileGeometry.ShadowTopLeft(in frame, new RenderPoint(22, 19), flip, in facts);
                        // Full silhouette is conservative for both source-parity settings and either facing.
                        side = Math.Max(side, -shadowTop.X);
                        shadow = Math.Max(shadow, shadowTop.X + sp.OrigW + (sp.OrigH + 1) / 2 - 44);
                        up = Math.Max(up, -shadowTop.Y - sp.OrigH / 2 + 10);
                        down = Math.Max(down, shadowTop.Y + sp.OrigH - 10 - 44);
                    }
                }
            }
        }
        return new BodyReach.Reach(side, shadow, up, down);
    }
}
