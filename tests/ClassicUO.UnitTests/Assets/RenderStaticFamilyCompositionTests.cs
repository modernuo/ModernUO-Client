using ClassicUO.Game.Data;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Assets;

public sealed class RenderStaticFamilyCompositionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Adding_Poses_And_Clips_Preserves_Admitted_Item_Static_And_Season_Facts(bool clipsFirst)
    {
        var item = new ItemVisualFacts(ItemVisualFields.MountBody, MountBodyMode.Explicit, 200, 0);
        var statics = new StaticVisualFacts { Fields = StaticVisualFields.PhaseEligible, PhaseEligible = true };
        var season = new SeasonVisualFacts(SeasonVisualFields.Replacement, 43, false);
        var contact = new PoseVisualFacts(PoseVisualFields.Contact, 0, Contact: new(7, 13));
        var poses = new RenderPoses([new(200, PoseKind.Live, null, null, null, 0, null, contact)], RenderProfiles.Empty);
        var clip = new ClipVisualFacts { Fields = ClipVisualFields.Cover, Cover = new(1, 20) };
        var clips = new RenderClips([new(42, RenderContext.World, clip)]);
        var original = new RenderMetadata([new(42, item)], [new(42, RenderContext.World, statics)], [new(GraphicKind.Static, 42, 3, season)]);
        var composed = clipsFirst ? new RenderMetadata(new RenderMetadata(original, clips), poses) :
            new RenderMetadata(new RenderMetadata(original, poses), clips);
        Assert.Equal(item, composed.ResolveItem(42));
        Assert.Equal(statics, composed.ResolveStatic(42, 42, default));
        Assert.Equal(season, composed.ResolveSeason(GraphicKind.Static, 42, 3));
        Assert.Equal(contact, composed.ResolvePose(new(200, 0, 0, PoseKind.Live, 0)));
        Assert.Equal(clip, composed.ResolveClip(42, 42));
        Assert.Empty(original.Poses.Records.ToArray());
        Assert.Same(RenderClips.Empty, original.Clips);
    }
}
