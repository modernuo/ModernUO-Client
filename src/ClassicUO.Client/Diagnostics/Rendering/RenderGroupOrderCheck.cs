#if CUO_DEVTOOLS
// TEMPORARY: independent enclosure membership/region reference for render_metadata + render_group_metadata.
// CUO_RENDER_GROUP_ORDER_CHECK=1. Retire with the compatibility group path after default-on acceptance.
using System;
using System.Diagnostics;
using ClassicUO.Configuration;
using ClassicUO.Game.Map;
using ClassicUO.Utility.Logging;
using Uo.Pack;

namespace ClassicUO.Rendering.Diagnostics;

internal static class RenderGroupOrderCheck
{
    private static readonly bool On = Environment.GetEnvironmentVariable("CUO_RENDER_GROUP_ORDER_CHECK") == "1";
    internal static bool? EnabledForTests;
    internal static long Mismatches { get; private set; }
    private static long _checks, _next;

    internal static bool Reference(bool enabled, RenderEnclosureProfile profile, in RenderGroupBinding content,
        RenderPoint point, int z, in RenderGroupBinding face, RenderPoint facePoint, int faceZ)
    {
        if (!enabled || profile == null || content.Group.Id == 0 || content.Group != face.Group ||
            content.Template != face.Template || content.Template != profile.Template ||
            content.Facts.Role != RenderGroupRole.Enclosure || face.Facts.Role != RenderGroupRole.Enclosure ||
            content.Facts.Socket != profile.ContentSocket) return false;
        RenderEnclosureRegion region;
        if (face.Facts.Socket == profile.FrontSocket) region = profile.Front;
        else if (face.Facts.Socket == profile.RearSocket) region = profile.Rear;
        else return false;
        double localX = point.X / 256.0 - facePoint.X / 256.0 + face.Facts.X;
        double localY = point.Y / 256.0 - facePoint.Y / 256.0 + face.Facts.Y;
        double localZ = z - faceZ + face.Facts.Z;
        var box = profile.Content;
        if (localX < box.Left / 256.0 || localX >= box.Right / 256.0 ||
            localY < box.Top / 256.0 || localY >= box.Bottom / 256.0 || localZ < box.MinZ || localZ >= box.MaxZ) return false;
        double column = localX - localY;
        return localZ >= region.MinZ && localZ < region.MaxZ &&
            column > (region.Left - region.Bottom) / 256.0 && column < (region.Right - region.Top) / 256.0;
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void ObserveCandidate(RenderEnclosureProfile profile, RenderPoint point, int z,
        in RenderGroupBinding face, RenderPoint facePoint, int faceZ, bool actual)
    {
        if (!(EnabledForTests ?? On)) return;
        // A geometry query does not add the candidate to the group. Use scalar region arithmetic only.
        double x=point.X/256.0-facePoint.X/256.0+face.Facts.X;
        double y=point.Y/256.0-facePoint.Y/256.0+face.Facts.Y;
        double height=z-faceZ+face.Facts.Z;
        var content=profile.Content;
        var region=face.Facts.Socket==profile.FrontSocket?profile.Front:profile.Rear;
        bool expected=face.Group.Id!=0 && face.Template==profile.Template && face.Facts.Role==RenderGroupRole.Enclosure &&
            (face.Facts.Socket==profile.FrontSocket || face.Facts.Socket==profile.RearSocket) &&
            x>=content.Left/256.0 && x<content.Right/256.0 && y>=content.Top/256.0 && y<content.Bottom/256.0 &&
            height>=content.MinZ && height<content.MaxZ && height>=region.MinZ && height<region.MaxZ &&
            x-y>(region.Left-region.Bottom)/256.0 && x-y<(region.Right-region.Top)/256.0;
        _checks++;
        if(actual!=expected && ++Mismatches<=16)
            Log.Warn($"[render-group-order-check] candidate={point} group={face.Group} face={face.Member} actual={actual} reference={expected}");
        Summary(true);
    }

    private static void Summary(bool enabled)
    {
        long now = Environment.TickCount64;
        if (now < _next) return;
        _next = now + 5000;
        Log.Info($"[render-group-order-check] switch={enabled} metadata={Settings.GlobalSettings?.RenderMetadata ?? false} groups={Settings.GlobalSettings?.RenderGroupMetadata ?? false} checks={_checks} mismatches={Mismatches}");
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void Observe(bool enabled, RenderEnclosureProfile profile, in RenderGroupBinding content,
        RenderPoint point, int z, in RenderGroupBinding face, RenderPoint facePoint, int faceZ, bool actual)
    {
        if (!(EnabledForTests ?? On)) return;
        _checks++;
        bool expected = Reference(enabled,profile,content,point,z,face,facePoint,faceZ);
        if (actual != expected && ++Mismatches <= 16)
            Log.Warn($"[render-group-order-check] group={content.Group} member={content.Member} face={face.Member} switch={enabled} actual={actual} reference={expected}");
        Summary(enabled);
    }
}
#endif
