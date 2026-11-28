using System;
using System.Collections.Generic;
using System.IO;
using Uo.Pack;

namespace ClassicUO.Game.Map;

internal readonly record struct RenderEnclosureVolume(RenderGroupIdentity Group, RenderEnclosureProfile Profile, int X256, int Y256, int Z);

internal sealed partial class RenderGroupIndex
{
    private Dictionary<(int X, int Y), RenderEnclosureVolume[]> _enclosureChunks = new();
    internal uint EnclosureVersion { get; private set; }

    internal ReadOnlySpan<RenderEnclosureVolume> EnclosuresAt(RenderPoint point256)
        => Enabled && Admitted && _enclosureChunks.TryGetValue((point256.X >> 11,point256.Y >> 11),out var volumes)
            ? volumes : ReadOnlySpan<RenderEnclosureVolume>.Empty;

    private void BuildEnclosureVolumes(RenderProfiles profiles)
    {
        var chunks = new Dictionary<(int X,int Y),List<RenderEnclosureVolume>>();
        var visited = new HashSet<RenderEnclosureProfile>();
        int references=0;
        foreach (var (group,rows) in _members)
        {
            visited.Clear();
            var first=rows[0]; var template=_groups.Find(first.Template);
            var member=template.Members[first.Member];
            int x=(first.Key.X-member.X)*256, y=(first.Key.Y-member.Y)*256, z=first.Key.Z-member.Z;
            foreach (var m in template.Members)
            {
                if (m.Role != RenderGroupRole.Enclosure) continue;
                var profile=profiles.FindEnclosure(template.Id,m.Socket);
                if (profile == null || !visited.Add(profile)) continue;
                var region=profile.Content;
                int left=Math.Max(0,(x+region.Left)>>11), right=Math.Min(8191,(x+region.Right-1)>>11);
                int top=Math.Max(0,(y+region.Top)>>11), bottom=Math.Min(8191,(y+region.Bottom-1)>>11);
                if (right<left || bottom<top) continue;
                long bins=(long)(right-left+1)*(bottom-top+1);
                if (bins > 64 || references+bins > RenderMetadataFile.MaxRows)
                    throw new InvalidDataException("render enclosure: unsupported spatial reach (64 chunks/volume, 1048576 references/facet)");
                var volume=new RenderEnclosureVolume(new(false,Facet,group),profile,x,y,z);
                for(int cx=left;cx<=right;cx++)
                for(int cy=top;cy<=bottom;cy++)
                {
                    if(!chunks.TryGetValue((cx,cy),out var list)) chunks.Add((cx,cy),list=new());
                    if (list.Count == 64) throw new InvalidDataException("render enclosure: more than 64 candidate volumes/chunk");
                    list.Add(volume); references++;
                }
            }
        }
        var result=new Dictionary<(int X,int Y),RenderEnclosureVolume[]>(chunks.Count);
        foreach(var (key,list) in chunks) result.Add(key,list.ToArray());
        _enclosureChunks=result;
    }
}
