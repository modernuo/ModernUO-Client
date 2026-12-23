using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using Uo.Pack;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class RenderMetadataProfileMutationTests
{
    [Theory]
    [InlineData("slices", 81300, 81200)]
    [InlineData("footprint", 22, 11)]
    [InlineData("landmarks", 0, 25)]
    [InlineData("weapon", 8, 7)]
    [InlineData("enclosure", 4127, 0)]
    public void Valid_profile_payload_mutation_changes_the_production_consumer(string kind, int before, int after)
    {
        using var fixture = new MetadataIntegrationPack(3);
        var prior = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings { RenderMetadata = true, RenderGroupMetadata = true };
            WriteProfiles(fixture, "none");
            Assert.Equal(before, Observe(fixture, kind));
            WriteProfiles(fixture, kind);
            Assert.Equal(after, Observe(fixture, kind));
            Assert.NotEqual(before, after);
        }
        finally { Settings.GlobalSettings = prior; }
    }

    private static void WriteProfiles(MetadataIntegrationPack fixture, string mutation)
    {
        var profiles = new RenderProfiles([
            new(1, footprint: [new(0, 0), new(mutation == "footprint" ? 128 : 256, 0),
                new(mutation == "footprint" ? 128 : 256, 256), new(0, 256)]),
            new(2, [new(0, 0, 5, 4, mutation == "slices" ? -125 : -25, 0)]),
            new(3, weaponClass: mutation == "weapon" ? WeaponActionClass.None : WeaponActionClass.TwoHanded),
            RenderProfile.CreateEnclosure(4, new(7, 1, 2, 3, new(0, 0, 512, 512, 0, 20),
                new(0, 480, 512, 512, 0, mutation == "enclosure" ? 4 : 20), new(0, 0, 512, 32, 0, 20))),
            new(5, landmarks: [new(0, mutation == "landmarks" ? 1 : 0), new(0, 2), new(0, 4)])
        ]);
        var profileTable = RenderPoseFile.ProfilesTable(profiles, new string('a', 64));
        var source = PackRenderPoseSource.FromPack(fixture.Root, [200]);
        var poses = new RenderPoses([
            new(200, PoseKind.Live, null, null, null, 0, null,
                new(PoseVisualFields.SliceProfile | PoseVisualFields.ActionProfile, 0, SliceProfile: 2, ActionProfile: 3)),
            new(200, PoseKind.Seated, null, null, null, 0, null,
                new(PoseVisualFields.LandmarkProfile, 0, LandmarkProfile: 5))
        ], profiles);
        fixture.Tables["profiles"] = profileTable;
        // Refresh both dependent bindings: the semantic mutation must remain admitted.
        fixture.Tables["poses"] = RenderPoseFile.PosesTable(poses, new string('b', 64), [
            new(RenderDependencyKind.BodyContent, 200, source.BodyHash(200)),
            new(RenderDependencyKind.Profiles, 0, RenderPoseFile.ProfileHash(profileTable))]);
        fixture.Tables["clips"] = RenderClipFile.Table(new([
            new(42, RenderContext.World, new() { Fields = ClipVisualFields.Profile, Profile = 1 })
        ], profiles), new string('f', 64), profileTable);
        foreach (string family in new[] { "profiles", "poses", "clips" })
            fixture.Write(family, RenderMetadataFile.Encode(fixture.Tables[family]));
        fixture.Save();
    }

    private static int Observe(MetadataIntegrationPack fixture, string kind)
    {
        using var pack = PackAssets.OpenForTests(fixture.Root);
        Assert.Null(pack.RenderMetadataReason);
        Assert.Equal(2, pack.RenderMetadata.Poses.Records.Length);
        Assert.Equal(5, pack.RenderMetadata.Poses.Profiles.Entries.Length);
        Assert.Single(pack.RenderMetadata.Clips.Records.ToArray());
        var resolver = new RenderFactResolver(pack.RenderMetadata, true);
        if (kind == "footprint")
        {
            var clip = StaticClipResolver.Resolve(resolver, 42, 42);
            clip.Footprint(out int lo, out int hi);
            Assert.Equal(-22, lo);
            return hi;
        }
        if (kind == "weapon")
            return AnimationGroupRules.Select(new AnimGroupInput { ServerGroup = 255, WarMode = true,
                Hand2 = new HandItem { Present = true, AnimId = 200 } }, 400, true, new HumanSource(), resolver);
        if (kind == "enclosure")
        {
            var group = new RenderGroupConsumerFixture(true, new(256, 1, 1, 0, RenderGroupRole.Enclosure, 1),
                new(300, 0, 0, 0, RenderGroupRole.Enclosure, 2), new(301, 0, -1, 0, RenderGroupRole.Enclosure, 3));
            Assert.Null(group.Index.AdmitEnclosures(pack.RenderMetadata.Poses.Profiles));
            var geometry = new Anchors { Group = group };
            var relation = RenderEnclosureOrder.Resolve(true, group.Index, pack.RenderMetadata.Poses.Profiles,
                group.Objects[0], new(new(21 * 256, 21 * 256), 5, 5500), ref geometry);
            return relation.Front100 ?? 0;
        }

        var (bodies, dirs, frames) = AnimTableFile.Read(pack.PathOf("anim/anim.bin"));
        var anims = new AnimationsLoader(new UOFileManager(default, fixture.Root, null));
        anims.SetTablesForTests(bodies, dirs, frames);
        var tables = new GpuSpriteTables([], frames, null, 3000, 10, false);
        var entity = ClassicUO.UnitTests.Ecs.DynamicSpriteTests.MobileCase(new WorldMirror(), "plain");
        ref var state = ref Records.GetCold<AnimationState>(entity);
        state.Body = 200; state.Group = 0; state.Frame = 0; state.Dir = 0;
        state.Flags = AnimStateFlags.Visible | (kind == "landmarks" ? AnimStateFlags.Sitting | AnimStateFlags.CharSitting | AnimStateFlags.Human : 0);
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = resolver };
        extract.Begin(in tables, 0, 0);
        extract.Select(entity, 600, 400, 812.25f);
        var body = Assert.Single(extract.Selected.ToArray().Where(s => (int)s.Hue.Y != ShaderHueTranslator.SHADER_SHADOW));
        if (kind == "landmarks")
        {
            Assert.Equal(.5f, body.SitMod.Y); Assert.Equal(1f, body.SitMod.Z);
            return (int)(body.SitMod.X * 100);
        }
        Assert.Equal(5, body.SrcW); Assert.Equal(4, body.SrcH);
        return (int)MathF.Round(body.Depth * 100);
    }

    private readonly struct HumanSource : IAnimationSource
    {
        public int MaxAnimationCount => 65535;
        public AnimationGroupsType GetAnimType(ushort body) => AnimationGroupsType.Human;
        public AnimationFlags GetAnimFlags(ushort body) => 0;
        public void ConvertBodyIfNeeded(ref ushort body, bool parent) { }
        public bool AnimationExists(ushort body, byte group) => true;
        public bool IsReplacedObjectAnimation(byte family, ushort group) => false;
    }

    private struct Anchors : IRenderGroupGeometry
    {
        internal RenderGroupConsumerFixture Group;
        public bool TryGet(object instance, out RenderGroupAnchor anchor)
        {
            int index = Array.IndexOf(Group.Objects, instance);
            if (index < 0) { anchor = default; return false; }
            var key = Group.Keys[index];
            anchor = new(new(key.X * 256, key.Y * 256), key.Z, 100 * (key.X + key.Y) + 127);
            return true;
        }
    }
}
