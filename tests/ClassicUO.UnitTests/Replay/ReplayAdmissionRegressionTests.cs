#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Linq;
using ClassicUO.Replay;
using ClassicUO.Configuration;
using ClassicUO.UnitTests.Replay;
using Uo.Replay;
using Xunit;
namespace ClassicUO.UnitTests.Replay;

public class ReplayAdmissionRegressionTests
{
    static ReplayHeader Header()=>ReplayManifestTests.Header();
    static ReplayVariantPolicy Policy()=>ReplayManifestTests.Arm().Policy;
    static SnapshotSelector Selector()=>new(new string('a',64),1,2,9,"source",ReplayTier.Low,"base",ReplayFreezePolicy.All);
    static ReplaySceneSource Source()=>new(ReplaySceneManifest.M1Cases()[0],Selector(),"review-v1",new[]{new ReplayTimelineEntry(1,ReplayEventKind.BeginWorld,new string('b',64))});
    static ReplayInputDigest Capture(ReplayArmSettings arm)
    {
        using var w=new ReplayInputDigestWriter(1, arm);w.Begin(1);w.EmptyTiles();
        for(int i=2;i<6;i++)w.State((ReplayDigestKind)i,1,"same-current-state"u8);
        arm.WriteDigests(w);return w.End();
    }
    [Theory][InlineData(true)][InlineData(false)] public void FeatureRewriteDoesNotAllocateOnFramePath(bool action)
    {
        var p=ReplaySceneManifest.ExpandTiers(Source() with {Timeline=new[]{new ReplayTimelineEntry(3,ReplayEventKind.ClientAction,new string('b',64))}},Policy() with {FeatureEvents=new[]{new ReplayFeatureRewrite(3,32,true)}})[0].Policy;
        byte[] input=new byte[128],scratch=new byte[128];
        int n=ReplayPayloads.ClientAction(input,new(ReplayActionKind.Feature,ReplayActionOrigin.User,0,0,0,0,32,0,0,0));
        for(int i=0;i<20;i++)_=p.Transform(new(action?ReplayEventKind.ClientAction:ReplayEventKind.FrameEnd,action?3UL:4UL,7,1,action?ReplayPhase.LocalInput:ReplayPhase.FrameEnd,action?input.AsSpan(0,n):ReadOnlySpan<byte>.Empty),scratch);
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<100;i++)_=p.Transform(new(action?ReplayEventKind.ClientAction:ReplayEventKind.FrameEnd,action?3UL:4UL,7,1,action?ReplayPhase.LocalInput:ReplayPhase.FrameEnd,action?input.AsSpan(0,n):ReadOnlySpan<byte>.Empty),scratch);
        Assert.Equal(0,GC.GetAllocatedBytesForCurrentThread()-before);
    }
    [Theory]
    [InlineData("mobile_wall_order")][InlineData("light_range")]
    [InlineData("legacy_chunk_items")][InlineData("gpu_shadow_source_parity")]
    public void SettingRewriteDoesNotAllocateOnFramePath(string key)
    {
        var header=Header();
        var p=ReplayManifestTests.Resolve(header,Policy() with
        {
            CommonFeatures=new[]{new ReplaySetting("mobile_wall_order",ReplayValueType.Boolean,"true")}
        }).Policy;
        int index=Array.FindIndex(header.Settings,s=>s.Key==key);
        byte[] input=new byte[128],scratch=new byte[128];
        int n=ReplayPayloads.ClientAction(input,new(ReplayActionKind.Setting,ReplayActionOrigin.User,0,0,(uint)index,0,0,0,0,0));
        for(int i=0;i<20;i++)_=p.Transform(new(ReplayEventKind.ClientAction,4,7,1,ReplayPhase.LocalInput,input.AsSpan(0,n)),scratch,header.Settings);
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<100;i++)_=p.Transform(new(ReplayEventKind.ClientAction,4,7,1,ReplayPhase.LocalInput,input.AsSpan(0,n)),scratch,header.Settings);
        Assert.Equal(0,GC.GetAllocatedBytesForCurrentThread()-before);
    }
    [Theory][InlineData(0xd800)][InlineData(0xd801)][InlineData(0xdc00)]
    public void MalformedNamedVariantsAreRejected(int code) =>
        Assert.Throws<InvalidDataException>(()=>ReplayManifestTests.Resolve(Header(),Policy() with {Name="arm-"+(char)code}));
    [Theory][InlineData(0xd800)][InlineData(0xd801)][InlineData(0xdc00)]
    public void MalformedCameraVariantsAreRejected(int code) =>
        Assert.Throws<InvalidDataException>(()=>ReplayManifestTests.Resolve(Header(),Policy() with {CameraVariant="camera-"+(char)code}));
    [Fact] public void ValidUnicodeNamesAndCamerasRemainDistinct()
    {
        var a=ReplayManifestTests.Resolve(Header(),Policy() with {Name="arm-\U0001f600",CameraVariant="camera-\U0001f600"});
        var b=ReplayManifestTests.Resolve(Header(),Policy() with {Name="arm-\U0001f601",CameraVariant="camera-\U0001f601"});
        Assert.NotEqual(a.Policy.ReferenceKey,b.Policy.ReferenceKey);
    }
    [Theory][InlineData("commit")][InlineData("pack")][InlineData("freeze")][InlineData("build")][InlineData("wire")][InlineData("packet")][InlineData("camera")][InlineData("tier")][InlineData("protocol")][InlineData("map")][InlineData("geometry")]
    public void InputIdentityMustAffectDigest(string field)
    {
        var h=Header();var p=Policy();
        var a=Capture(ReplayManifestTests.Resolve(h,p));
        if(field=="commit")h=h with {ClientCommit=new string(h.ClientCommit[0]=='a'?'b':'a',40)};
        if(field=="pack")h=h with {PackManifestSha256=new string('f',64)};
        if(field=="freeze")p=p with {FreezePolicy=ReplayFreezePolicy.None};
        if(field=="build")h=h with {ClientBuild="different-build"};
        if(field=="wire")h=h with {WireVersion=new(7,0,99,1)};
        if(field=="packet")h=h with {PacketTableSha256=new string('c',64)};
        if(field=="camera")p=p with {CameraVariant="wide"};
        if(field=="tier")p=p with {Tier=ReplayTier.High};
        if(field=="protocol")h=h with {ProtocolDialect="other"};
        if(field=="map")h=h with {MapPolicySha256=new string('d',64)};
        if(field=="geometry")p=p with {Geometry=h.Geometry with {CameraX=123}};
        var b=Capture(ReplayManifestTests.Resolve(h,p));
        for(int i=0;i<10;i++)Assert.NotEqual(a.Get((ReplayDigestKind)i),b.Get((ReplayDigestKind)i));
    }
    [Fact] public void PhysicalRecordingAffectsEveryDigest()
    {
        var a=Capture(ReplayManifestTests.Resolve(Header(),Policy(),recordingSha256:new string('a',64)));
        var b=Capture(ReplayManifestTests.Resolve(Header(),Policy(),recordingSha256:new string('b',64)));
        for(int i=0;i<10;i++)Assert.NotEqual(a.Get((ReplayDigestKind)i),b.Get((ReplayDigestKind)i));
    }
    [Theory][InlineData("renderer")][InlineData("feature-arm")][InlineData("policy-name")][InlineData("phase-b")]
    public void RenderingArmChangesPreserveEveryInputDomainAndSeparateReferences(string field)
    {
        var source=Source();var p=Policy();var selector=source.Selector;
        var left=ReplayManifestTests.Resolve(Header(),p);var a=Capture(left);
        if(field=="renderer")p=p with {Renderer=ReplayRenderer.Gpu};
        if(field=="feature-arm")selector=selector with {FeatureArm="other"};
        if(field=="policy-name")p=p with {Name="other-rendering-arm"};
        if(field=="phase-b")p=p with {PhaseB=true};
        var right=ReplayManifestTests.Resolve(Header(),p,featureArm:selector.FeatureArm);var b=Capture(right);
        Assert.Equal(left.SharedInputHash,right.SharedInputHash);
        Assert.NotEqual(left.ReferenceKey,right.ReferenceKey);
        for(int i=0;i<10;i++)Assert.Equal(a.Get((ReplayDigestKind)i),b.Get((ReplayDigestKind)i));
        Assert.True(a.SameSemanticInput(b));
        Assert.NotEqual(new ReplaySceneVariant(source,source.Selector,Policy()).ReferenceKey,
            new ReplaySceneVariant(source,selector,p).ReferenceKey);
    }
    [Theory][InlineData("gpu_force_point")][InlineData("legacy_instanced_sprites")]
    public void RenderingOnlySettingOverlayPreservesInput(string key)
    {
        var p=Policy() with {PhaseB=null};
        var left=ReplayManifestTests.Resolve(Header(),p with
        {CommonFeatures=new[]{new ReplaySetting(key,ReplayValueType.Boolean,"false")}});
        var right=ReplayManifestTests.Resolve(Header(),p with
        {CommonFeatures=new[]{new ReplaySetting(key,ReplayValueType.Boolean,"true")}});
        Assert.NotEqual(left.ReferenceKey,right.ReferenceKey);
        var a=Capture(left);var b=Capture(right);
        for(int i=0;i<10;i++)Assert.Equal(a.Get((ReplayDigestKind)i),b.Get((ReplayDigestKind)i));
    }
    [Fact] public void EveryCapturedSettingAndProfileValueBindsOnlyReference()
    {
        var h=Header();var p=Policy() with {PhaseB=null};var a=ReplayManifestTests.Resolve(h,p);
        foreach(bool profile in new[]{false,true})
        foreach(var setting in profile?h.Profile:h.Settings)
        {
            string value=setting.Type switch
            {
                ReplayValueType.Boolean=>setting.Value=="true"?"false":"true",
                ReplayValueType.Int64 or ReplayValueType.UInt64=>setting.Value=="1"?"2":"1",
                ReplayValueType.FloatBits=>setting.Value=="3f800000"?"40000000":"3f800000",
                ReplayValueType.Sha256=>new string(setting.Value[0]=='a'?'b':'a',64),
                _=>setting.Key is "world_renderer" or "world_renderer_resolved"?(setting.Value=="gpu"?"legacy":"gpu"):
                    setting.Value=="null" && (setting.Key is "window_position" or "window_size")?"[1,2]":setting.Value.StartsWith("[")?(setting.Key=="JournalTabs"?"[[\"test\",[0]]]":"[3,4]"):"\"different\""
            };
            var values=(profile?h.Profile:h.Settings).Select(x=>x.Key==setting.Key?x with {Value=value}:x).ToArray();
            var b=ReplayManifestTests.Resolve(profile?h with {Profile=values}:h with {Settings=values},p);
            Assert.True(a.SharedInputHash==b.SharedInputHash,setting.Key);
            Assert.True(a.ReferenceKey!=b.ReferenceKey,setting.Key);
            Assert.Equal(Capture(a),Capture(b));
        }
    }
    [Theory][InlineData(false)][InlineData(true)]
    public void AnyFeatureOffOnOffSharesSeedWithDistinctReferences(bool diagnostic)
    {
        var arms=new[]{"OFF1","ON","OFF2"}.Select(label=>ReplayManifestTests.Resolve(Header(),Policy() with
        {FeatureEvents=new[]{new ReplayFeatureRewrite(3,32,label=="ON",diagnostic)}},featureArm:label)).ToArray();
        Assert.All(arms,a=>Assert.Equal(arms[0].SharedInputHash,a.SharedInputHash));
        Assert.Equal(3,arms.Select(a=>a.ReferenceKey).Distinct().Count());
        Assert.All(arms,a=>Assert.Equal(Capture(arms[0]),Capture(a)));
    }
    [Fact] public void DiagnosticRewriteDeclarationDoesNotAffectEitherHash()
    {
        var p=Policy() with {FeatureEvents=new[]{new ReplayFeatureRewrite(3,32,true,false)}};
        var q=p with {FeatureEvents=new[]{new ReplayFeatureRewrite(3,32,true,true)}};
        var a=ReplayManifestTests.Resolve(Header(),p);var b=ReplayManifestTests.Resolve(Header(),q);
        Assert.Equal(a.SharedInputHash,b.SharedInputHash);
        Assert.Equal(a.ReferenceKey,b.ReferenceKey);
        Assert.Equal(Capture(a),Capture(b));
    }
    [Fact] public void EverySettingsPropertyAndInventoryEntryHasAnExplicitClassification()
    {
        var entries=ReplaySettingClassifications.Entries;
        var properties=typeof(Settings).GetProperties(System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static);
        Assert.Equal(properties.Select(p=>p.Name).OrderBy(n=>n),entries.Values.Select(e=>e.Property).OrderBy(n=>n));
        foreach(var property in properties)
        {
            var name=property.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonPropertyNameAttribute),false)
                .Cast<System.Text.Json.Serialization.JsonPropertyNameAttribute>().SingleOrDefault()?.Name;
            if(name != null)Assert.Equal(property.Name,entries[name].Property);
        }
        foreach(string key in ReplayAdmission.CaptureSettings(new Settings()).Select(s=>s.Key).Concat(ReplayAdmission.ExcludedSettings))
            Assert.True(entries.ContainsKey(key),"Unclassified setting: "+key);
        Assert.All(entries.Values,e=>Assert.False(string.IsNullOrWhiteSpace(e.Evidence)));
    }
    [Theory]
    [InlineData("anim_atlas_lru")][InlineData("atlas_lru")]
    [InlineData("legacy_chunk_items")][InlineData("legacy_instanced_sprites")]
    [InlineData("light_occlusion_bake")][InlineData("light_batch")]
    [InlineData("gpu_shadow_source_parity")][InlineData("world_renderer")]
    [InlineData("force_driver")][InlineData("world_renderer_resolved")]
    [InlineData("world_renderer_override")][InlineData("use_gpu_world_renderer")]
    public void ReviewerFindingsExpectPossibleSharedStateDifferences(string key)
    {
        Assert.True(ReplaySettingClassifications.Classify(key));
    }
    [Fact] public void UnknownSettingsConservativelyExpectSharedStateChanges()
    {
        Assert.True(ReplaySettingClassifications.Classify("future_render_shader"));
    }
    public static System.Collections.Generic.IEnumerable<object[]> ClassifiedCommonFeatures() =>
        ReplayAdmission.CaptureSettings(new Settings()).Where(s=>s.Type==ReplayValueType.Boolean &&
            s.Key is not "gpu_shadow_source_parity" and not "legacy_chunk_items" &&
            !GraphicsTiers.Rows.Any(r=>r.Key==s.Key)).Select(s=>new object[]{s.Key});

    [Theory][MemberData(nameof(ClassifiedCommonFeatures))]
    public void BooleanOverlaysNeverBindSeedAndAlwaysBindReference(string key)
    {
        var p=Policy() with {PhaseB=null};
        var left=ReplayManifestTests.Resolve(Header(),p with
        {CommonFeatures=new[]{new ReplaySetting(key,ReplayValueType.Boolean,"false")}});
        var right=ReplayManifestTests.Resolve(Header(),p with
        {CommonFeatures=new[]{new ReplaySetting(key,ReplayValueType.Boolean,"true")}});
        Assert.NotEqual(left.ReferenceKey,right.ReferenceKey);
        var a=Capture(left);var b=Capture(right);
        Assert.Equal(left.SharedInputHash,right.SharedInputHash);
        for(int i=0;i<10;i++)Assert.Equal(a.Get((ReplayDigestKind)i),b.Get((ReplayDigestKind)i));
    }
    [Theory][InlineData("epoch")][InlineData("frame")][InlineData("sequence")]
    [InlineData("camera")][InlineData("tier")][InlineData("freeze")]
    public void SelectorInputFieldsAffectEveryDomain(string field)
    {
        var selector=Selector();
        var a=Capture(ReplayManifestTests.Resolve(Header(),Policy(),selector:selector));
        selector=field switch
        {
            "epoch"=>selector with {Epoch=2}, "frame"=>selector with {FrameId=3},
            "sequence"=>selector with {LastSequence=10}, "camera"=>selector with {CameraVariant="wide"},
            "tier"=>selector with {Tier=ReplayTier.High}, _=>selector with {FreezePolicy=ReplayFreezePolicy.None}
        };
        var b=Capture(ReplayManifestTests.Resolve(Header(),Policy(),selector:selector));
        for(int i=0;i<10;i++)Assert.NotEqual(a.Get((ReplayDigestKind)i),b.Get((ReplayDigestKind)i));
    }
    [Theory][InlineData(false)][InlineData(true)]
    public void FeatureRewriteExpectationNeverControlsHashing(bool changesInput)
    {
        var p=Policy() with {FeatureEvents=new[]{new ReplayFeatureRewrite(3,32,false,changesInput)}};
        var q=p with {FeatureEvents=new[]{new ReplayFeatureRewrite(3,32,true,changesInput)}};
        var a=Capture(ReplayManifestTests.Resolve(Header(),p));
        var b=Capture(ReplayManifestTests.Resolve(Header(),q));
        Assert.Equal(ReplayManifestTests.Resolve(Header(),p).SharedInputHash,ReplayManifestTests.Resolve(Header(),q).SharedInputHash);
        for(int i=0;i<10;i++)Assert.Equal(a.Get((ReplayDigestKind)i),b.Get((ReplayDigestKind)i));
        Assert.NotEqual(p.ReferenceKey,q.ReferenceKey);
    }
    [Theory][InlineData(ReplayRenderer.Legacy)][InlineData(ReplayRenderer.Gpu)]
    public void AdmittedRecordingHasMatchingInputInBothRendererOrders(ReplayRenderer first)
    {
        byte[] bytes=ReplayManifestTests.SourceRecording();
        string hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        using var input=new MemoryStream(bytes);using var reader=ReplayReader.Open(input,new());
        var boundary=reader.Index.Entries.First(x=>x.Kind==ReplayIndexKind.Frame);
        var selector=Selector() with {RecordingSha256=hash,Epoch=boundary.Epoch,FrameId=boundary.FrameId,LastSequence=boundary.Sequence};
        var timeline=new System.Collections.Generic.List<ReplayTimelineEntry>();
        while(reader.ReadNext(out var e))timeline.Add(ReplayTimelineEntry.Observe(e));
        var manifest=ReplayManifestTests.Manifest(reader.Header,selector);
        using var source=new MemoryStream(bytes);
        _=ReplayAdmission.ValidateSource(source,selector,Header(),timeline,1,1,manifest);
        var second=first==ReplayRenderer.Legacy?ReplayRenderer.Gpu:ReplayRenderer.Legacy;
        var left=ReplayManifestTests.Resolve(reader.Header,Policy() with {Renderer=first},selector:selector);
        var right=ReplayManifestTests.Resolve(reader.Header,Policy() with {Renderer=second},selector:selector);
        ReplayAdmission.ValidatePair(left,right);
        Assert.Equal(Capture(left),Capture(right));
        Assert.NotEqual(left.Policy.ReferenceKey,right.Policy.ReferenceKey);
    }
    [Theory][InlineData(ReplayRenderer.Legacy)][InlineData(ReplayRenderer.Gpu)]
    public void G2TriplesShareEveryInputDomain(ReplayRenderer renderer)
    {
        var variants=ReplaySceneManifest.M1Cases().Where(c=>c.Anchor=="g2/bank/z1/r1")
            .Select(c=>ReplaySceneManifest.ExpandTiers(Source() with {Case=c},Policy() with {Renderer=renderer})[0]).ToArray();
        var digests=variants.Select(v=>Capture(ReplayManifestTests.Resolve(Header(),v.Policy,selector:v.Selector))).ToArray();
        Assert.Equal(3,digests.Length);
        Assert.All(digests,d=>Assert.Equal(digests[0],d));
        Assert.Equal(3,variants.Select(v=>v.ReferenceKey).Distinct().Count());
    }
    [Fact] public void DigestIdentityIsMandatoryAndCannotMixArms()
    {
        Assert.Throws<InvalidDataException>(()=>ReplayAdmission.Resolve(Header(),Policy(),null));
        Assert.Throws<InvalidDataException>(()=>new ReplayInputDigestWriter(1,null));
        using var writer=new ReplayInputDigestWriter(1,ReplayManifestTests.Arm());
        writer.Begin(1);
        Assert.Throws<InvalidDataException>(()=>ReplayManifestTests.Arm(ReplayRenderer.Gpu).WriteDigests(writer));
    }
    [Fact] public void SettingsOrderIsCanonicalForDigest()
    {
        var h=Header();var changed=h with {Settings=h.Settings.Reverse().ToArray(),Profile=h.Profile.Reverse().ToArray()};
        Assert.Equal(Capture(ReplayManifestTests.Resolve(h,Policy())),Capture(ReplayManifestTests.Resolve(changed,Policy())));
    }
    [Fact] public void ProfileShadowChangesOnlyReference()
    {
        var h=Header();var changed=h with {Profile=h.Profile.Select(x=>x.Key=="ShadowsEnabled"?x with {Value="false"}:x).ToArray()};
        var a=ReplayManifestTests.Resolve(h,Policy());var b=ReplayManifestTests.Resolve(changed,Policy());
        Assert.Equal(a.SharedInputHash,b.SharedInputHash);
        Assert.Equal(Capture(a),Capture(b));
        Assert.NotEqual(a.ReferenceKey,b.ReferenceKey);
    }
    [Theory][InlineData("unknown")][InlineData("duplicate")]
    public void UnknownOrDuplicateSettingRejected(string field)
    {
        var h=Header();var arr=(ReplaySetting[])h.Settings.Clone();
        if(field=="duplicate")arr[1]=arr[0];else arr[0]=arr[0] with {Key="unknown_required"};
        Assert.Throws<InvalidDataException>(()=>ReplayManifestTests.Resolve(h with {Settings=arr},Policy()));
    }
    [Fact] public void AllTierRowsMatchDesign()
    {
        foreach(var tier in Enum.GetValues<ReplayTier>())
        {
            var arm=ReplayManifestTests.Arm(tier:tier);
            Assert.Equal(tier==ReplayTier.Low?"true":"false",arm.Get("light_range"));
            foreach(string key in new[]{"view_margin","view_margin_walk"})Assert.Equal(tier==ReplayTier.High?"true":"false",arm.Get(key));
            foreach(string key in new[]{"light_occlusion","light_batch"})Assert.Equal(tier>=ReplayTier.Medium?"true":"false",arm.Get(key));
        }
    }
    [Theory]
    [InlineData("window_size","[1]",false)]
    [InlineData("window_position","[1,2,3]",false)]
    [InlineData("window_display","unquoted",false)]
    [InlineData("window_display","123",false)]
    [InlineData("JournalTabs","{}",true)]
    [InlineData("JournalTabs","[[1,[0]]]",true)]
    [InlineData("JournalTabs","[[\"a\",[999]]]",true)]
    [InlineData("JournalTabs","[[\"a\",[0]],[\"a\",[1]]]",true)]
    public void InvalidTextSnapshotMustBeRejected(string key,string value,bool profile)
    {
        var h=Header();var arr=(profile?h.Profile:h.Settings).Select(x=>x.Key==key?x with {Value=value}:x).ToArray();
        Assert.Throws<InvalidDataException>(()=>ReplayManifestTests.Resolve(profile?h with {Profile=arr}:h with {Settings=arr},Policy()));
    }

    [Theory][InlineData("pack")][InlineData("commit")][InlineData("wire")][InlineData("protocol")][InlineData("packet")]
    public void ManifestHeaderMustBeBoundToActualRecording(string field)
    {
        var h=Header();byte[] bytes;
        using(var original=new MemoryStream(ReplayFormatTests.SyntheticRecording()))
        using(var reader=ReplayReader.Open(original,new()))
        using(var output=new MemoryStream())
        {
            using(var writer=new ReplayWriter(output,h,new()))
            { while(reader.ReadNext(out var e))writer.Append(e);writer.Complete(); }
            bytes=output.ToArray();
        }
        string hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        using var input=new MemoryStream(bytes);using var read=ReplayReader.Open(input,new());
        var boundary=read.Index.Entries.First(x=>x.Kind==ReplayIndexKind.Frame);
        var timeline=new System.Collections.Generic.List<ReplayTimelineEntry>();
        while(read.ReadNext(out var ev))timeline.Add(ReplayTimelineEntry.Observe(ev));
        var selector=new SnapshotSelector(hash,boundary.Epoch,boundary.FrameId,boundary.Sequence,"source",ReplayTier.Low,"base",ReplayFreezePolicy.All);
        var wrongHeader=field switch
        {
            "pack"=>h with {PackManifestSha256=new string('f',64)},
            "commit"=>h with {ClientCommit=new string('e',40)},
            "wire"=>h with {WireVersion=new(7,0,99,1)},
            "protocol"=>h with {ProtocolDialect="other"},
            _=>h with {PacketTableSha256=new string('c',64)}
        };
        var manifest=new ReplaySceneManifest(wrongHeader,hash,new[]{new ReplayMapBlock(0,0,0)});
        Assert.Throws<InvalidDataException>(()=>manifest.ValidateSources(new[]{new ReplaySceneSource(ReplaySceneManifest.M1Cases()[0],selector,"review-v1",timeline)},false,h,_=>new MemoryStream(bytes)));
        Assert.Throws<InvalidDataException>(()=>
        {
            using var source=new MemoryStream(bytes);
            _=ReplayAdmission.ValidateSource(source,selector,h,timeline,1,1,manifest);
        });
        var valid=new ReplaySceneManifest(h,hash,new[]{new ReplayMapBlock(0,0,0)});
        valid.ValidateSources(new[]{new ReplaySceneSource(ReplaySceneManifest.M1Cases()[0],selector,"review-v1",timeline)},false,h,_=>new MemoryStream(bytes));
        using var recording=new MemoryStream(bytes);
        Assert.Throws<InvalidDataException>(()=>ReplayAdmission.ValidateSource(recording,selector,wrongHeader,timeline,1,1,valid));
    }
}
#endif
