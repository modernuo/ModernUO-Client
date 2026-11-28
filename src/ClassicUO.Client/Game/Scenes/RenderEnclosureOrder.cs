using System;
using ClassicUO.Game.Data;
using ClassicUO.Game.Map;
using ClassicUO.Renderer;
using Uo.Pack;

namespace ClassicUO.Game.Scenes;

internal readonly record struct RenderGroupAnchor(RenderPoint Point256, int Z, int Depth100);
internal interface IRenderGroupGeometry
{
    bool TryGet(object instance, out RenderGroupAnchor anchor);
}

/// <summary>A relation, never a replacement global key. Submission must preserve unrelated floor/wall constraints.</summary>
internal readonly record struct RenderEnclosureRelation(RenderGroupIdentity Group, int? Front100, int? Rear100)
{
    internal bool HasFront => Front100.HasValue;
    internal bool Conflicting => Front100.HasValue && Rear100.HasValue && Rear100.Value + 1 > Front100.Value - 1;
}

/// <summary>Renderer-neutral preparation over explicit T09 identity and a caller's physical-anchor snapshot.
/// The immutable frame/submission adapter awaits replay T3/T4; no live world key is rewritten here.</summary>
internal static class RenderEnclosureOrder
{
    internal static RenderEnclosureRelation Resolve<T>(bool enabled, RenderGroupIndex index, RenderProfiles profiles,
        object instance, in RenderGroupAnchor content, ref T geometry) where T : struct, IRenderGroupGeometry
    {
        if (!enabled || !RenderGroupFactResolver.TryResolve(index,instance,out var binding) ||
            binding.Facts.Role != RenderGroupRole.Enclosure) return default;
        var profile = profiles.FindEnclosure(binding.Template,binding.Facts.Socket);
        if (profile == null || profile.Role(binding.Facts.Socket) != RenderEnclosureSocket.Content) return default;
        return ResolveGroup(index,profile,binding.Group,content,ref geometry,binding);
    }

    /// <summary>One relation per authored volume, without assigning membership to an unbound candidate.
    /// Returns -1 on insufficient output space: callers must discard that partial result. Capacity 64 covers admission limits.</summary>
    internal static int CollectCandidateRelations<T>(bool enabled, RenderGroupIndex index, in RenderGroupAnchor content,
        ref T geometry, Span<RenderEnclosureRelation> output) where T : struct, IRenderGroupGeometry
    {
        if (!enabled || !RenderGroupFactResolver.Enabled(index)) return 0;
        int count = 0;
        foreach (var volume in index.EnclosuresAt(content.Point256))
        {
            var profile = volume.Profile;
            if (!RenderProfileGeometry.EnclosureContains(profile.Content,content.Point256.X-volume.X256,
                content.Point256.Y-volume.Y256,content.Z-volume.Z)) continue;
            var relation = ResolveGroup(index,profile,volume.Group,content,ref geometry,null);
            if (!relation.HasFront) continue;
            if (count == output.Length) return -1;
            output[count++] = relation;
        }
        return count;
    }

    private static RenderEnclosureRelation ResolveGroup<T>(RenderGroupIndex index, RenderEnclosureProfile profile,
        RenderGroupIdentity group, in RenderGroupAnchor content, ref T geometry, RenderGroupBinding? explicitContent)
        where T : struct, IRenderGroupGeometry
    {
        foreach (var row in index.Members(group.Id))
            if (!index.IsBlockValid(row.Key.Block)) return default;
        int? front = null, rear = null;
        foreach (var row in index.Members(group.Id))
        {
            if (!RenderGroupFactResolver.TryResolve(index,row.Key,out var face) || face.Group != group ||
                !index.TryGetObject(row.Key,out var obj) || !geometry.TryGet(obj,out var anchor)) continue;
            bool relates = explicitContent.HasValue
                ? Relates(true,profile,explicitContent.Value,content.Point256,content.Z,face,anchor.Point256,anchor.Z)
                : CandidateRelates(profile,content.Point256,content.Z,face,anchor.Point256,anchor.Z);
            if (!relates) continue;
            if (profile.Role(face.Facts.Socket) == RenderEnclosureSocket.Front)
                front = front.HasValue ? Math.Min(front.Value,anchor.Depth100) : anchor.Depth100;
            else rear = rear.HasValue ? Math.Max(rear.Value,anchor.Depth100) : anchor.Depth100;
        }
        return new(group,front,rear);
    }

    internal static bool CandidateRelates(RenderEnclosureProfile profile, RenderPoint contentAnchor256, int contentZ,
        in RenderGroupBinding face, RenderPoint faceAnchor256, int faceZ)
    {
        bool result = profile != null && face.Group.Id != 0 && profile.Template == face.Template &&
            face.Facts.Role == RenderGroupRole.Enclosure && Geometry(profile,contentAnchor256,contentZ,face,faceAnchor256,faceZ);
#if CUO_DEVTOOLS
        global::ClassicUO.Rendering.Diagnostics.RenderGroupOrderCheck.ObserveCandidate(profile,contentAnchor256,contentZ,face,faceAnchor256,faceZ,result);
#endif
        return result;
    }

    internal static bool Relates(bool enabled, RenderEnclosureProfile profile, in RenderGroupBinding content,
        RenderPoint contentAnchor256, int contentZ, in RenderGroupBinding face, RenderPoint faceAnchor256, int faceZ)
    {
        bool result = profile != null && RenderGroupRelations.Same(enabled,content,face,RenderGroupRole.Enclosure) &&
            profile.Template == content.Template && profile.Role(content.Facts.Socket) == RenderEnclosureSocket.Content &&
            Geometry(profile,contentAnchor256,contentZ,face,faceAnchor256,faceZ);
#if CUO_DEVTOOLS
        global::ClassicUO.Rendering.Diagnostics.RenderGroupOrderCheck.Observe(enabled,profile,content,contentAnchor256,contentZ,face,faceAnchor256,faceZ,result);
#endif
        return result;
    }

    private static bool Geometry(RenderEnclosureProfile profile, RenderPoint content, int z,
        in RenderGroupBinding face, RenderPoint faceAnchor, int faceZ)
    {
        var role = profile.Role(face.Facts.Socket);
        if (role is not (RenderEnclosureSocket.Front or RenderEnclosureSocket.Rear)) return false;
        int x = content.X-faceAnchor.X+face.Facts.X*256;
        int y = content.Y-faceAnchor.Y+face.Facts.Y*256;
        int localZ = z-faceZ+face.Facts.Z;
        return RenderProfileGeometry.EnclosureContains(profile.Content,x,y,localZ) &&
            RenderProfileGeometry.EnclosureFaceOverlaps(role == RenderEnclosureSocket.Front ? profile.Front : profile.Rear,x,y,localZ);
    }
}
