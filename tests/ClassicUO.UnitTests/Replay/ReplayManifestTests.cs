#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using ClassicUO.Configuration;
using ClassicUO.Replay;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public class ReplayManifestTests
{
    [Fact] public void ReferenceLineageIncludesReviewedSetAndFullSourceBoundary()
    {
        var selector=new SnapshotSelector(new string('a',64),1,2,9,"source",ReplayTier.Low,"base",ReplayFreezePolicy.All);
        var source=new ReplaySceneSource(ReplaySceneManifest.M1Cases()[0],selector,"review-v1",Array.Empty<ReplayTimelineEntry>());
        var first=new ReplaySceneVariant(source,selector,Arm().Policy);
        Assert.NotEqual(first.ReferenceKey,(first with {Source=source with {SourceReferenceSet="review-v2"}}).ReferenceKey);
        Assert.NotEqual(first.ReferenceKey,(first with {Source=source with {Selector=selector with {FrameId=3,LastSequence=12}}}).ReferenceKey);
        Assert.NotEqual(first.ReferenceKey,(first with {Selector=selector with {FeatureArm="other"}}).ReferenceKey);
    }
    [Fact] public void ExpandedFeatureEventsAreFrozen()
    {
        var selector=new SnapshotSelector(new string('a',64),1,2,9,"source",ReplayTier.Low,"base",ReplayFreezePolicy.All);
        var source=new ReplaySceneSource(ReplaySceneManifest.M1Cases()[0],selector,"review-v1",
            new[]{new ReplayTimelineEntry(3,ReplayEventKind.ClientAction,new string('b',64))});
        var events=new[]{new ReplayFeatureRewrite(3,32,true)};
        var expanded=ReplaySceneManifest.ExpandTiers(source,Arm().Policy with {FeatureEvents=events});
        string key=expanded[0].ReferenceKey;
        events[0]=events[0] with {Enabled=false};
        Assert.Equal(key,expanded[0].ReferenceKey);
    }
    [Fact] public void G2CasePinsItsDeclaredPhaseBBit()
    {
        var selector=new SnapshotSelector(new string('a',64),1,2,9,"source",ReplayTier.Low,"base",ReplayFreezePolicy.All);
        foreach(var id in ReplaySceneManifest.M1Cases().Where(x=>x.Anchor=="g2/bank/z1/r1"))
        {
            var source=new ReplaySceneSource(id,selector,"review-v1",Array.Empty<ReplayTimelineEntry>());
            Assert.All(ReplaySceneManifest.ExpandTiers(source,Arm().Policy),x=>Assert.Equal(id.Bracket=="ON",x.Policy.PhaseB));
        }
    }
    [Fact] public void PairModeProvesRendererRolesAndDeclaredBracket()
    {
        Assert.Throws<InvalidDataException>(()=>ReplayAdmission.ValidatePair(Arm(),Arm()));
        Assert.Throws<InvalidDataException>(()=>ReplayAdmission.ValidatePair(Arm(ReplayRenderer.Gpu),Arm(ReplayRenderer.Gpu)));
        var undeclared=Arm().Policy with {PhaseB=null};
        var a=ReplayManifestTests.Resolve(Header(),undeclared);
        Assert.Throws<InvalidDataException>(()=>ReplayAdmission.ValidatePair(a,a,phaseBBracket:true));
        Assert.Throws<InvalidDataException>(()=>ReplayAdmission.ValidatePair(Arm(),Arm(ReplayRenderer.Gpu),phaseBBracket:true));
    }
    [Fact] public void BaseSettingsRetainOriginalValuesBeforeCommonOverlay()
    {
        var h=Header();var settings=(ReplaySetting[])h.Settings.Clone();
        int index=Array.FindIndex(settings,x=>x.Key=="mobile_wall_order");
        settings[index]=settings[index] with {Value="true"};
        var p=Arm().Policy with {CommonFeatures=new[]{new ReplaySetting("mobile_wall_order",ReplayValueType.Boolean,"true")}};
        var left=ReplayManifestTests.Resolve(h,p);var right=ReplayManifestTests.Resolve(h with {Settings=settings},p with {Renderer=ReplayRenderer.Gpu});
        Assert.Throws<InvalidDataException>(()=>ReplayAdmission.ValidatePair(left,right));
    }
    [Theory] [InlineData((ReplayEventKind)0)] [InlineData(ReplayEventKind.DrawBoundary)]
    public void MissingOrNonActionFeatureRewriteRejected(ReplayEventKind kind)
    {
        var selector=new SnapshotSelector(new string('a',64),1,2,9,"source",ReplayTier.Low,"base",ReplayFreezePolicy.All);
        var timeline=kind==0?Array.Empty<ReplayTimelineEntry>():new[]{new ReplayTimelineEntry(3,kind,new string('b',64))};
        var source=new ReplaySceneSource(ReplaySceneManifest.M1Cases()[0],selector,"review-v1",timeline);
        Assert.Throws<InvalidDataException>(()=>ReplaySceneManifest.ExpandTiers(source,Arm().Policy with {FeatureEvents=new[]{new ReplayFeatureRewrite(3,32,true)}}));
    }
    [Fact] public void MatchingInventedFileHashesCannotCertifyActualSource()
    {
        byte[] bytes=SourceRecording();using var stream=new MemoryStream(bytes);using var reader=ReplayReader.Open(stream,new());
        var boundary=reader.Index.Entries.First(x=>x.Kind==ReplayIndexKind.Frame);
        var required=new List<ReplayTimelineEntry>();while(reader.ReadNext(out var e))required.Add(ReplayTimelineEntry.Observe(e));
        string invented=new string('c',64);
        var selector=new SnapshotSelector(invented,boundary.Epoch,boundary.FrameId,boundary.Sequence,"source",ReplayTier.Low,"base",ReplayFreezePolicy.All);
        using var reopened=new MemoryStream(bytes);
        Assert.Throws<InvalidDataException>(()=>ReplayAdmission.ValidateSource(reopened,selector,Header(),required,1,2,Manifest(Header(),selector)));
    }
    [Fact] public void StaleCameraGenerationRejected()
    {
        var selector=new SnapshotSelector(new string('a',64),1,2,9,"source",ReplayTier.Low,"base",ReplayFreezePolicy.All);
        var token=ReplayFrameToken.From(selector,10,1,1);
        Assert.Throws<InvalidDataException>(()=>token.Require(selector,10,1,2));
    }
    internal static ReplayArmSettings Resolve(ReplayHeader header, ReplayVariantPolicy policy,
        bool shadowParityAvailable = true, IReadOnlyList<ReplaySetting> inheritedOverrides = null,
        string recordingSha256 = null, string featureArm = "base", SnapshotSelector selector = null) => ReplayAdmission.Resolve(header, policy,
            selector ?? new SnapshotSelector(recordingSha256 ?? new string('a',64),1,2,9,policy.CameraVariant,policy.Tier,featureArm,policy.FreezePolicy),
            shadowParityAvailable, inheritedOverrides);

    internal static ReplaySceneManifest Manifest(ReplayHeader header, SnapshotSelector selector) =>
        new(header, selector.RecordingSha256, new[]{new ReplayMapBlock(0,0,0)});

    internal static ReplayHeader Header() => ReplayFormatTests.Header() with
    {
        Settings = ReplayAdmission.CaptureSettings(new Settings { LegacyInstancedSprites = true }),
        Profile = ReplayAdmission.CaptureProfile(new Profile())
    };
    internal static ReplayArmSettings Arm(ReplayRenderer renderer = ReplayRenderer.Legacy, ReplayTier tier = ReplayTier.Low,
        bool phaseB = false) => ReplayManifestTests.Resolve(Header(), new ReplayVariantPolicy("parity-v1", ReplayPlaybackMode.Parity,
            tier, renderer, "source", ReplayFreezePolicy.All, null, phaseB));

    [Fact] public void TierExpansionPinsUntouchedSettings()
    {
        foreach (var tier in Enum.GetValues<ReplayTier>())
        {
            var arm = Arm(tier: tier);
            Assert.Equal(tier == ReplayTier.Low ? "true" : "false", arm.Get("light_range"));
            Assert.Equal(tier == ReplayTier.High ? "true" : "false", arm.Get("view_margin"));
            Assert.Equal(tier >= ReplayTier.Medium ? "true" : "false", arm.Get("light_occlusion"));
            Assert.Equal("true", arm.Get("fade_time_based"));
        }
    }
    [Fact] public void ExactPlaybackHonorsRecordedSwitches()
    {
        var policy = new ReplayVariantPolicy("exact", ReplayPlaybackMode.Exact, ReplayTier.Low, ReplayRenderer.Gpu,
            "source", ReplayFreezePolicy.None, null, null);
        byte[] b = new byte[128], scratch = new byte[128];
        var action = new ReplayAction(ReplayActionKind.Renderer, ReplayActionOrigin.User, ReplayCallbackId.None, 0, 0, 0, 0, 0, 0, 0);
        int n = ReplayPayloads.ClientAction(b, action);
        var e = new ReplayEvent(ReplayEventKind.ClientAction, 3, 7, 1, ReplayPhase.LocalInput, b.AsSpan(0, n));
        var transformed = policy.Transform(e, scratch);
        Assert.Equal(e.Payload.ToArray(), transformed.Payload.ToArray());
        Assert.Equal(e.Sequence, transformed.Sequence);
        Assert.Equal(e.TimeUs, transformed.TimeUs);
        Assert.Equal("false", ReplayManifestTests.Resolve(Header(), policy).Get("gpu_shadow_source_parity"));
    }
    [Fact] public void ParityVariantRewritesRendererAndTier()
    {
        byte[] b = new byte[128], scratch = new byte[128];
        var policy = Arm(ReplayRenderer.Gpu, ReplayTier.High).Policy;
        foreach (var kind in new[] { ReplayActionKind.Renderer, ReplayActionKind.Tier })
        {
            int n = ReplayPayloads.ClientAction(b, new(kind, ReplayActionOrigin.User, 0, 0, 0, 0, 0, 0, 0, 0));
            var result = policy.Transform(new(ReplayEventKind.ClientAction, 5, 20, 2, ReplayPhase.LocalInput, b.AsSpan(0, n)), scratch);
            Assert.Equal(kind == ReplayActionKind.Renderer ? 1L : 2L, result.ClientAction.A);
        }
        Assert.NotEqual(policy.ReferenceKey, (policy with { Tier = ReplayTier.Low }).ReferenceKey);
        Assert.Equal(policy.PairPolicyKey, (policy with { Renderer = ReplayRenderer.Legacy }).PairPolicyKey);
    }
    [Fact] public void OnlyDeclaredArmSettingsDiffer() => ReplayAdmission.ValidatePair(Arm(), Arm(ReplayRenderer.Gpu));
    [Fact] public void GpuShadowParityOverlayExplicitAndAvailable()
    {
        Assert.Equal("true", Arm(ReplayRenderer.Gpu).Get("gpu_shadow_source_parity"));
        Assert.Equal("false", Arm().Get("gpu_shadow_source_parity"));
        Assert.Throws<InvalidDataException>(() => ReplayManifestTests.Resolve(Header(), Arm(ReplayRenderer.Gpu).Policy, shadowParityAvailable: false));
    }
    [Fact] public void OldShadowGuardNotParity()
    {
        var bad = Arm(ReplayRenderer.Gpu).WithObserved("gpu_shadow_source_parity", "false");
        Assert.Throws<InvalidDataException>(() => ReplayAdmission.ValidatePair(Arm(), bad));
    }
    [Theory] [InlineData("light_budget", "99")] [InlineData("view_margin", "true")]
    [InlineData("legacy_chunk_items", "true")] [InlineData("world_renderer", "auto")]
    public void UnknownArmDifferenceRejected(string key, string value) =>
        Assert.Throws<InvalidDataException>(() => ReplayAdmission.ValidatePair(Arm(), Arm(ReplayRenderer.Gpu).WithObserved(key, value)));
    [Fact] public void PhaseBBracketPermitsOnlyDeclaredBit()
    {
        ReplayAdmission.ValidatePair(Arm(), Arm(phaseB: true), phaseBBracket: true);
        Assert.Throws<InvalidDataException>(() => ReplayAdmission.ValidatePair(Arm(), Arm(phaseB: true)));
    }
    [Fact] public void UndeclaredOverrideConflictRejected() =>
        Assert.Throws<InvalidDataException>(() => ReplayManifestTests.Resolve(Header(), Arm().Policy,
            inheritedOverrides: new[] { new ReplaySetting("CUO_VIEW_MARGIN", ReplayValueType.Text, "1") }));
    [Fact] public void MissingOrDuplicateCaseRejected()
    {
        var ids = ReplaySceneManifest.M1Cases();
        Assert.Equal(34, ids.Count(x => x.Suite == "r01"));
        Assert.Equal(90, ids.Count(x => x.Suite == "g2"));
        Assert.Equal(30, ids.Where(x => x.Suite == "g2").Select(x => x.Anchor).Distinct().Count());
        Assert.Contains(ids, x => x.Anchor == "g2/large/z2.5/r3" && x.Bracket == "OFF2");
        Assert.Contains(ids, x => x.Scene == "x-wrap" && x.EffectList == "transparent");
        ReplaySceneManifest.ValidateM1Cases(ids);
        Assert.Throws<InvalidDataException>(() => ReplaySceneManifest.ValidateM1Cases(ids.Skip(1).ToArray()));
        Assert.Throws<InvalidDataException>(() => ReplaySceneManifest.ValidateM1Cases(ids.Concat(new[] { ids[0] }).ToArray()));
    }
    [Fact] public void MapFootprintIndependentOfRendererDemand()
    {
        var footprint = ReplaySceneManifest.UnionFootprint(new[] { new ReplayMapRegion(0, 0, 0, 2, 1), new ReplayMapRegion(0, 1, 0, 2, 2) });
        Assert.Equal(new[] { new ReplayMapBlock(0,0,0), new ReplayMapBlock(0,1,0), new ReplayMapBlock(0,2,0),
            new ReplayMapBlock(0,1,1), new ReplayMapBlock(0,2,1) }, footprint);
        var manifest = new ReplaySceneManifest(Header(), new string('a',64), footprint);
        Assert.Equal(footprint, manifest.PublicationFootprint(ReplayRenderer.Legacy));
        Assert.Equal(footprint, manifest.PublicationFootprint(ReplayRenderer.Gpu));
        Assert.Throws<InvalidDataException>(() => manifest.RequireCovered(new(0,3,0)));
    }
    [Fact] public void WrongPackOrProtocolRejected()
    {
        var h = Header();
        ReplayAdmission.ValidateIdentity(h, h);
        Assert.Throws<InvalidDataException>(() => ReplayAdmission.ValidateIdentity(h, h with { PackManifestSha256 = new string('b',64) }));
        Assert.Throws<InvalidDataException>(() => ReplayAdmission.ValidateIdentity(h, h with { WireVersion = new(7,0,99,1) }));
        Assert.Throws<InvalidDataException>(() => ReplayAdmission.ValidateIdentity(h, h with { MapPolicySha256 = new string('c',64) }));
    }
    [Fact] public void MissingOrUnknownSettingsRejected()
    {
        var h = Header();
        Assert.Throws<InvalidDataException>(() => ReplayManifestTests.Resolve(h with { Settings = h.Settings.Skip(1).ToArray() }, Arm().Policy));
        Assert.Throws<InvalidDataException>(() => ReplayManifestTests.Resolve(h with { Profile = h.Profile.Concat(new[] { new ReplaySetting("future_required", ReplayValueType.Boolean,"true") }).ToArray() }, Arm().Policy));
    }
    [Theory] [InlineData(ReplayEventKind.ClientAction)] [InlineData(ReplayEventKind.FrameEnd)]
    [InlineData(ReplayEventKind.RngReset)] [InlineData(ReplayEventKind.SemanticPublication)]
    public void MissingTimelineRejected(ReplayEventKind missing)
    {
        var required = new[] { new ReplayTimelineEntry(1, ReplayEventKind.BeginWorld, new string('a',64)),
            new ReplayTimelineEntry(2, missing, new string('b',64)) };
        Assert.Throws<InvalidDataException>(() => ReplayAdmission.ValidateTimeline(required, required.Take(1).ToArray()));
        ReplayAdmission.ValidateTimeline(required, required);
        Assert.Throws<InvalidDataException>(() => ReplayAdmission.ValidateTimeline(required,
            new[] { required[0], required[1] with { PayloadSha256 = new string('c',64) } }));
    }
    [Fact] public void SelectorRequiresExactCompletedBoundary()
    {
        var selector = new SnapshotSelector(new string('a',64),1,2,9,"source",ReplayTier.Low,"base",ReplayFreezePolicy.All);
        var token = ReplayFrameToken.From(selector, 50, 1, 1);
        Assert.Equal(9UL, token.LastSequence);
        token.Require(selector, 50, 1, 1);
        Assert.Throws<InvalidDataException>(() => token.Require(selector with { LastSequence = 8 },50,1,1));
        Assert.Throws<InvalidDataException>(() => token.Require(selector,50,2,1));
    }
    [Fact] public void CameraFreezeAndFeatureTransformsAreNamed()
    {
        var geometry = new ReplayGeometry(95,96,7,960,540,0x40200000,0x3f800000);
        var policy = Arm().Policy with { CameraVariant = "wide", Geometry = geometry,
            CommonFeatures = new[] { new ReplaySetting("mobile_wall_order",ReplayValueType.Boolean,"true") } };
        byte[] b = new byte[128], scratch = new byte[128];
        int n = ReplayPayloads.ClientAction(b,new(ReplayActionKind.Camera,ReplayActionOrigin.User,0,0,0,0,1,2,3,4));
        var e = policy.Transform(new(ReplayEventKind.ClientAction,3,4,1,ReplayPhase.LocalInput,b.AsSpan(0,n)),scratch);
        Assert.Equal(95,e.ClientAction.A); Assert.Equal(96,e.ClientAction.B); Assert.Equal(7,e.ClientAction.C);
        Assert.Equal(4,e.ClientAction.D);
        Assert.NotEqual(Arm().Policy.ReferenceKey,policy.ReferenceKey);
        Assert.Equal("true",ReplayManifestTests.Resolve(Header(),policy).Get("mobile_wall_order"));
    }
    [Fact] public void CurrentSettingsAndProfileInventoryIsExplicit()
    {
        var settings = ReplayAdmission.CaptureSettings(new Settings());
        var profile = ReplayAdmission.CaptureProfile(new Profile());
        foreach (var property in typeof(Settings).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            var name = property.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonPropertyNameAttribute),false)
                .Cast<System.Text.Json.Serialization.JsonPropertyNameAttribute>().SingleOrDefault()?.Name;
            if(name != null && !ReplayAdmission.ExcludedSettings.Contains(name)) Assert.Contains(settings,x=>x.Key==name);
        }
        foreach(var property in typeof(Profile).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if(property.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute),false).Length==0)
                Assert.Contains(profile,x=>x.Key==property.Name);
        }
        Assert.DoesNotContain(settings,x=>x.Key=="password" || x.Key=="username" || x.Key=="ip");
        Assert.DoesNotContain(profile,x=>x.Key=="Username" || x.Key=="CharacterName");
    }
    [Fact] public void TierVariantsHaveSeparateReviewedReferenceLineage()
    {
        var selector=new SnapshotSelector(new string('a',64),1,2,9,"source",ReplayTier.Low,"base",ReplayFreezePolicy.All);
        var source=new ReplaySceneSource(ReplaySceneManifest.M1Cases()[0],selector,"source-reviewed-v1",
            new[] { new ReplayTimelineEntry(1,ReplayEventKind.BeginWorld,new string('b',64)) });
        var expanded=ReplaySceneManifest.ExpandTiers(source,Arm().Policy);
        Assert.Equal(3,expanded.Count);
        Assert.Equal(3,expanded.Select(x=>x.ReferenceKey).Distinct().Count());
        Assert.All(expanded,x=>Assert.NotEqual(source.SourceReferenceSet,x.ReferenceKey));
        var manifest=new ReplaySceneManifest(Header(),new string('a',64),new[]{new ReplayMapBlock(0,0,0)});
        Assert.Throws<InvalidDataException>(()=>manifest.ValidateSourceDeclarations(new[]{source},requireFullM1:true));
    }
    [Fact] public void G2TripleMustShareFullInputAnchor()
    {
        var selector=new SnapshotSelector(new string('a',64),1,2,9,"source",ReplayTier.Low,"base",ReplayFreezePolicy.All);
        var ids=ReplaySceneManifest.M1Cases().Where(x=>x.Anchor=="g2/bank/z1/r1").ToArray();
        var timeline=new[]{new ReplayTimelineEntry(1,ReplayEventKind.BeginWorld,new string('b',64))};
        var sources=ids.Select(id=>new ReplaySceneSource(id,selector,"source-reviewed-v1",timeline)).ToArray();
        var manifest=new ReplaySceneManifest(Header(),new string('a',64),new[]{new ReplayMapBlock(0,0,0)});
        manifest.ValidateSourceDeclarations(sources,requireFullM1:false);
        sources[1]=sources[1] with { Selector=selector with { FrameId=3 } };
        Assert.Throws<InvalidDataException>(()=>manifest.ValidateSourceDeclarations(sources,requireFullM1:false));
    }
    [Fact] public void UndeclaredProfileChangeFailsActualArmValidation()
    {
        var arm=Arm(); var profile=arm.Profile.ToArray();
        int i=Array.FindIndex(profile,s=>s.Key=="ShadowsEnabled");
        profile[i]=profile[i] with {Value="false"};
        Assert.Throws<InvalidDataException>(()=>arm.ValidateObserved(arm.Settings,profile));
    }
    [Fact] public void InvalidMapAndGeometryRejectBeforeReplay()
    {
        var manifest=new ReplaySceneManifest(Header(),new string('a',64),new[]{new ReplayMapBlock(0,0,0)});
        Assert.Throws<InvalidDataException>(()=>new ReplaySceneManifest(Header(),new string('a',64),new[]{new ReplayMapBlock(0,8191,0)}));
        Assert.Throws<InvalidDataException>(()=>ReplayManifestTests.Resolve(Header(),Arm().Policy with { CameraVariant="bad", Geometry=new(0,0,0,0,540,0x7fc00000,0) }));
    }
    [Fact] public void ExplicitFeatureEventRewritePreservesUnlistedActions()
    {
        byte[] b=new byte[128],scratch=new byte[128];
        var policy=Arm().Policy with { FeatureEvents=new[]{new ReplayFeatureRewrite(3,0x20,true)} };
        int n=ReplayPayloads.ClientAction(b,new(ReplayActionKind.Feature,ReplayActionOrigin.User,0,0,0,0,0x20,0,0,0));
        var result=policy.Transform(new(ReplayEventKind.ClientAction,3,5,1,ReplayPhase.LocalInput,b.AsSpan(0,n)),scratch);
        Assert.Equal(1,result.ClientAction.B);Assert.Equal(0x20,result.ClientAction.A);
        result=policy.Transform(new(ReplayEventKind.ClientAction,4,5,1,ReplayPhase.LocalInput,b.AsSpan(0,n)),scratch);
        Assert.Equal(0,result.ClientAction.B);
        Assert.NotEqual(Arm().Policy.PairPolicyKey,policy.PairPolicyKey);
    }
    internal static byte[] SourceRecording()
    {
        using var original=new MemoryStream(ReplayFormatTests.SyntheticRecording());
        using var reader=ReplayReader.Open(original,new());
        using var target=new MemoryStream();
        using(var writer=new ReplayWriter(target,Header(),new()))
        {
            while(reader.ReadNext(out var e))writer.Append(e);
            writer.Complete();
        }
        return target.ToArray();
    }
    [Fact] public void FinalizedSourceBindsPhysicalHashTimelineAndCompletedSelector()
    {
        byte[] bytes=SourceRecording();
        string hash=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        using var stream=new MemoryStream(bytes);
        using var reader=ReplayReader.Open(stream,new());
        var boundary=reader.Index.Entries.First(x=>x.Kind==ReplayIndexKind.Frame);
        var required=new List<ReplayTimelineEntry>();
        while(reader.ReadNext(out var e))required.Add(ReplayTimelineEntry.Observe(e));
        var selector=new SnapshotSelector(hash,boundary.Epoch,boundary.FrameId,boundary.Sequence,"source",ReplayTier.Low,"base",ReplayFreezePolicy.All);
        using var reopened=new MemoryStream(bytes);
        var token=ReplayAdmission.ValidateSource(reopened,selector,Header(),required,1,2,Manifest(Header(),selector));
        Assert.Equal(123UL,token.TimeUs);Assert.Equal(boundary.Sequence,token.LastSequence);
        using var wrong=new MemoryStream(bytes);
        Assert.Throws<InvalidDataException>(()=>ReplayAdmission.ValidateSource(wrong,selector with {LastSequence=boundary.Sequence-1},Header(),required,1,2,Manifest(Header(),selector)));
        using var missing=new MemoryStream(bytes);
        Assert.Throws<InvalidDataException>(()=>ReplayAdmission.ValidateSource(missing,selector,Header(),required.Where(x=>x.Kind!=ReplayEventKind.ClientAction).ToArray(),1,2,Manifest(Header(),selector)));
        using var wrongHash=new MemoryStream(bytes);
        Assert.Throws<InvalidDataException>(()=>ReplayAdmission.ValidateSource(wrongHash,selector with {RecordingSha256=new string('b',64)},Header(),required,1,2,Manifest(Header(),selector)));
    }
}
#endif
