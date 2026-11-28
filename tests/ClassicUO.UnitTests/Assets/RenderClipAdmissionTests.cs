using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using ClassicUO.Assets;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Assets;

public class RenderClipAdmissionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Whole_family_refusal_preserves_independent_item_and_pose_facts(bool malformed)
    {
        string root=Path.Combine(Path.GetTempPath(),"clip-admission-"+Guid.NewGuid().ToString("N"));
        try
        {
            var manifest=new Manifest();
            Assert.Same(RenderClips.Empty,PackClipMetadata.Load(root,manifest,out var reason)); Assert.Null(reason);
            var facts=new ClipVisualFacts {Fields=ClipVisualFields.Faces,Faces=new([new(new(256,0),new(256,256))])};
            var table=RenderClipFile.Table(new([new(42,RenderContext.World,facts)]),new string('a',64));
            byte[] bytes=RenderMetadataFile.Encode(table);
            Directory.CreateDirectory(Path.Combine(root,"render")); File.WriteAllBytes(Path.Combine(root,RenderClipFile.FileName),bytes);
            string hash=Convert.ToHexStringLower(SHA256.HashData(bytes));
            manifest.Files.Add(new(){Path=RenderClipFile.FileName,Size=bytes.Length,Sha256=hash});
            manifest.RenderMetadata=[new(){Path=RenderClipFile.FileName,Schema=1,Policy=1,SourceSetSha256=table.SourceSetSha256,Sha256=hash,Dependencies=[]}];
            Assert.Equal(1,PackClipMetadata.Load(root,manifest,out reason).Records.Length); Assert.Null(reason);
            if (malformed) File.WriteAllBytes(Path.Combine(root,RenderClipFile.FileName),[1,2,3]);
            else manifest.RenderMetadata[0].Schema=2;
            Assert.Same(RenderClips.Empty,PackClipMetadata.Load(root,manifest,out reason)); Assert.NotNull(reason);
            var poses=new RenderPoses([new RenderPoseRecord(400,PoseKind.Live,null,null,null,0,null,
                new PoseVisualFacts(PoseVisualFields.Ground,0,Ground:new RenderPoint(3,4)))],RenderProfiles.Empty);
            var source=new RenderMetadata([new(1,new(ItemVisualFields.RiderOffsetY,0,0,7))],poses);
            var composed=new RenderMetadata(source,RenderClips.Empty);
            Assert.Equal(7,composed.ResolveItem(1).RiderOffsetY); Assert.Same(source.Poses,composed.Poses);
            Assert.Equal(new RenderPoint(3,4),composed.ResolvePose(new(400,0,0,PoseKind.Live,0)).Ground);
            var staticSource=new RenderMetadata([], [new(42,RenderContext.World,new(){Fields=StaticVisualFields.Facing,Facing=StaticFacing.X})],[]);
            var staticComposed=new RenderMetadata(staticSource,RenderClips.Empty);
            Assert.Same(staticSource.Statics,staticComposed.Statics); Assert.Same(staticSource.Seasons,staticComposed.Seasons);
            Assert.Equal(StaticFacing.X,staticComposed.ResolveStatic(42,42,default).Facing);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
    }
}
