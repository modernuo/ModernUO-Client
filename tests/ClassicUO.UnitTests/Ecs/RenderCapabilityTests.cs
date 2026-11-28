using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.UnitTests.TestSupport;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Ecs;

public class RenderCapabilityTests
{
    internal static RenderFactResolver Resolver(bool enabled, WeaponActionClass weaponClass = WeaponActionClass.TwoHanded)
    {
        var profiles = new RenderProfiles(new[] { new RenderProfile(1, weaponClass: weaponClass) });
        var poses = new RenderPoses(new[] {
            new RenderPoseRecord(1234, PoseKind.Live, null, null, null, 0, null,
                new(PoseVisualFields.VisualBodyKind | PoseVisualFields.GhostTarget | PoseVisualFields.ActionProfile, 0,
                    VisualBodyKind: VisualBodyKind.Human, GhostTarget: 200, ActionProfile: 1)),
            new RenderPoseRecord(400, PoseKind.Live, null, null, null, 0, null,
                new(PoseVisualFields.VisualBodyKind, 0, VisualBodyKind: VisualBodyKind.Other))
        }, profiles);
        return new(new RenderMetadata(System.Array.Empty<RenderItemRecord>(), poses), enabled);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void AuthoredVisualClassificationDoesNotChangeCanonicalGameplayRules(bool enabled)
    {
        var r = Resolver(enabled);
        Assert.Equal(enabled, r.VisualHuman(1234));
        Assert.Equal(!enabled, r.VisualHuman(400));
        Assert.Equal(enabled ? 200 : 1234, r.VisualAnimationBody(1234));
        Assert.False(AnimationRules.IsHumanBody(1234));
        Assert.True(AnimationRules.IsHumanBody(400));
        Assert.False(AnimationRules.IsDeadBody(1234));
        Assert.Equal(1234, AnimationRules.BodyForAnimation(1234));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void AllStockBodyClassificationsAndGhostTargetsKeepFrozenFallback(bool enabled)
    {
        var r = new RenderFactResolver(RenderMetadata.Empty, enabled);
        ushort[] human = { 0x190,0x191,0x192,0x193,0xb7,0xb8,0xb9,0xba,0x25d,0x25e,0x25f,0x260,0x29a,0x29b,0x2b6,0x2b7,0x3db,0x3df,0x3e2,0x2e8,0x2e9,0x4e5 };
        for (int i = 0; i <= ushort.MaxValue; i++)
        {
            ushort body = (ushort)i;
            Assert.Equal(System.Array.IndexOf(human, body) >= 0, r.VisualHuman(body));
            Assert.Equal(body is 666 or 667 or 694 or 695, r.VisualGargoyle(body, true));
            Assert.False(r.VisualGargoyle(body, false));
            Assert.Equal(body switch { 402 => 400, 403 => 401, 694 => 667, 695 => 666, _ => body }, r.VisualAnimationBody(body));
        }
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void WarmVisualResolutionDoesNotAllocate(bool enabled)
    {
        var r = Resolver(enabled);
        AllocationAssert.Zero(() => { for (int i = 0; i < 1000; i++) { r.VisualHuman(1234); r.VisualAnimationBody(1234); r.WeaponClass(1234); } }, operationsPerBatch: 1000);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void PreActionClassificationDoesNotTreatActionZeroAsWildcard(bool enabled)
    {
        var poses = new RenderPoses(new[] {
            new RenderPoseRecord(1234, PoseKind.Live, null, null, null, 0, null, new(PoseVisualFields.VisualBodyKind, 0, VisualBodyKind: VisualBodyKind.Human)),
            new RenderPoseRecord(1234, PoseKind.Live, 0, null, null, 0, null, new(PoseVisualFields.VisualBodyKind, 0, VisualBodyKind: VisualBodyKind.Other))
        }, RenderProfiles.Empty);
        var resolver = new RenderFactResolver(new RenderMetadata(System.Array.Empty<RenderItemRecord>(), poses), enabled);
        Assert.Equal(enabled, resolver.VisualHuman(1234));
        Assert.Equal(VisualBodyKind.Other, poses.Resolve(new(1234, 0, 0, PoseKind.Live, 0)).VisualBodyKind);
    }

}
