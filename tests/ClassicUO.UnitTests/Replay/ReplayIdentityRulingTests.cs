#if CUO_DEVTOOLS
using System;
using System.Linq;
using ClassicUO.Replay;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public class ReplayIdentityRulingTests
{
    // Probe the envelope directly so admission validation cannot hide an omitted immutable field.
    [Fact] public void EveryImmutableHeaderFieldIndependentlyChangesSeed()
    {
        var h=ReplayManifestTests.Header();var arm=ReplayManifestTests.Arm();
        var selector=new SnapshotSelector(new string('a',64),1,2,9,"source",ReplayTier.Low,"base",ReplayFreezePolicy.All);
        var seed=ReplayIdentityEnvelope.Hash(h,selector,arm.Policy);
        foreach(var property in typeof(ReplayHeader).GetProperties().Where(p=>p.CanWrite && p.Name is not "Settings" and not "Profile"))
        {
            var changed=h with { };
            object value=property.GetValue(h);
            object replacement=value switch
            {
                string text=>text+"different",
                ushort n=>(ushort)(n+1),
                ulong n=>n+1,
                ReplayProvenance n=>(ReplayProvenance)((int)n+1),
                ReplayCaptureMode n=>(ReplayCaptureMode)((int)n+1),
                WireVersion v=>v with {Revision=(ushort)(v.Revision+1)},
                ReplayBootstrap b=>b with {PlayerSerial=b.PlayerSerial+1},
                ReplayGeometry g=>g with {CameraX=g.CameraX+1},
                ReplayPacketDefinition[] a=>a.Select((v,i)=>i==0?v with {Length=v.Length+1}:v).ToArray(),
                ReplayContentHash[] a=>a.Length==0?new[]{new ReplayContentHash("test",new string('a',64))}:a.Select((v,i)=>i==0?v with {Sha256=new string('f',64)}:v).ToArray(),
                ReplayFacet[] a=>a.Select((v,i)=>i==0?v with {Width=v.Width+8}:v).ToArray(),
                ReplayClockDomain[] a=>a.Select((v,i)=>i==0?v with {Offset=v.Offset+1}:v).ToArray(),
                ReplayRngStream[] a=>a.Select((v,i)=>i==0?v with {S0=v.S0+1}:v).ToArray(),
                _=>throw new InvalidOperationException("Add immutable identity probe for "+property.Name)
            };
            property.SetValue(changed,replacement);
            Assert.True(seed!=ReplayIdentityEnvelope.Hash(changed,selector,arm.Policy),property.Name);
        }
    }
    [Fact] public void SyntheticStateAndTileOrderChangeComputedDigestsWithIdenticalSeeds()
    {
        var arm=ReplayManifestTests.Arm();
        ReplayInputDigest Capture(byte state,bool reverse)
        {
            using var writer=new ReplayInputDigestWriter(2,arm);
            Assert.Equal(arm.SharedInputHash,writer.SharedInputHash);
            writer.Begin(2);
            var one=new ReplayObjectIdentity(ReplayObjectKind.Mobile,1,1,0,0,0,0,0,0);
            var two=one with {Serial=2};
            writer.Entity(one,new[]{state});writer.Entity(two,"unchanged"u8);
            writer.Tile(0,0,0);
            writer.Placement(reverse?two:one,0,0,2,1);
            writer.Placement(reverse?one:two,0,0,2,2);
            for(int i=2;i<6;i++)writer.State((ReplayDigestKind)i,1,"same"u8);
            arm.WriteDigests(writer);return writer.End();
        }
        var a=Capture(1,false);var semantic=Capture(2,false);var ordered=Capture(1,true);
        Assert.NotEqual(a.SemanticWorld,semantic.SemanticWorld);
        Assert.Equal(a.OrderedTiles,semantic.OrderedTiles);
        Assert.Equal(a.SemanticWorld,ordered.SemanticWorld);
        Assert.NotEqual(a.OrderedTiles,ordered.OrderedTiles);
    }
    [Theory][InlineData("gpu_force_point",false)][InlineData("mobile_wall_order",true)]
    public void ExpectationsOnlyAnnotateComputedDifferences(string key,bool expected)
    {
        var p=ReplayManifestTests.Arm().Policy with {PhaseB=null};
        var left=ReplayManifestTests.Resolve(ReplayManifestTests.Header(),p with
        {CommonFeatures=new[]{new ReplaySetting(key,ReplayValueType.Boolean,"false")}});
        var right=ReplayManifestTests.Resolve(ReplayManifestTests.Header(),p with
        {CommonFeatures=new[]{new ReplaySetting(key,ReplayValueType.Boolean,"true")}});
        Assert.Equal(left.SharedInputHash,right.SharedInputHash);
        Assert.NotEqual(left.ReferenceKey,right.ReferenceKey);
        var a=default(ReplayInputDigest);var b=a with {OrderedTiles=new ReplayHash(1,2,3,4)};
        Assert.Empty(ReplayDigestReport.Compare(left,a,right,a));
        var difference=Assert.Single(ReplayDigestReport.Compare(left,a,right,b));
        Assert.Equal(ReplayDigestKind.OrderedTiles,difference.Domain);
        Assert.Equal(expected,difference.Expected);
        Assert.False(a.SameSemanticInput(b));
    }
    [Theory][InlineData(false)][InlineData(true)]
    public void RewriteExpectationOnlyAnnotatesComputedDifferences(bool expected)
    {
        var p=ReplayManifestTests.Arm().Policy with {FeatureEvents=new[]{new ReplayFeatureRewrite(3,32,false,expected)}};
        var q=p with {FeatureEvents=new[]{new ReplayFeatureRewrite(3,32,true,expected)}};
        var left=ReplayManifestTests.Resolve(ReplayManifestTests.Header(),p);
        var right=ReplayManifestTests.Resolve(ReplayManifestTests.Header(),q);
        Assert.Equal(left.SharedInputHash,right.SharedInputHash);
        var a=default(ReplayInputDigest);var b=a with {SemanticWorld=new ReplayHash(1,2,3,4)};
        Assert.Equal(expected,Assert.Single(ReplayDigestReport.Compare(left,a,right,b)).Expected);
        Assert.False(a.SameSemanticInput(b));
    }

    [Theory][InlineData("tier")][InlineData("freeze")][InlineData("camera")]
    public void EffectivePolicyVariantBindsSeedEvenWithAnExplicitSelector(string field)
    {
        var h=ReplayManifestTests.Header();var p=ReplayManifestTests.Arm().Policy;
        var selector=new SnapshotSelector(new string('a',64),1,2,9,"source",ReplayTier.Low,"base",ReplayFreezePolicy.All);
        var q=field switch
        {
            "tier"=>p with {Tier=ReplayTier.High},
            "freeze"=>p with {FreezePolicy=ReplayFreezePolicy.None},
            _=>p with {CameraVariant="wide"}
        };
        var a=ReplayManifestTests.Resolve(h,p,selector:selector);
        var b=ReplayManifestTests.Resolve(h,q,selector:selector);
        Assert.NotEqual(a.SharedInputHash,b.SharedInputHash);
    }
    [Fact] public void ProfileReorderingDoesNotMakeADifferenceExpected()
    {
        var h=ReplayManifestTests.Header();var p=ReplayManifestTests.Arm().Policy;
        var a=ReplayManifestTests.Resolve(h,p);
        var b=ReplayManifestTests.Resolve(h with {Profile=h.Profile.Reverse().ToArray()},p);
        Assert.Equal(a.ReferenceKey,b.ReferenceKey);
        var left=default(ReplayInputDigest);var right=left with {SemanticWorld=new ReplayHash(1,2,3,4)};
        Assert.False(Assert.Single(ReplayDigestReport.Compare(a,left,b,right)).Expected);
    }

}
#endif
