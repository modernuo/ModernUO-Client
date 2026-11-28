using System.Buffers.Binary;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderCapabilityEncodingTests
{
    [Theory]
    [InlineData("\"visualBodyKind\":\"lizard\"")]
    [InlineData("\"ghostTarget\":65535")]
    [InlineData("\"ghostTarget\":201")]
    [InlineData("\"actionProfile\":\"body\"")]
    [InlineData("\"visualBodyKind\":\"human\",\"clear\":[\"visualBodyKind\"]")]
    public void InvalidVisualValuesAndUnboundReferencesAreRejected(string patch)
    {
        var s = RenderPoseCompilationTests.Source();
        Assert.Throws<InvalidDataException>(() => RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(s, patch), RenderPoseCompilationTests.Profiles, s));
    }

    [Fact]
    public void HierarchyClearZeroAndMirrorDoNotMixClassificationWithGeometry()
    {
        var profiles = new RenderProfiles(new[] { new RenderProfile(1, weaponClass: WeaponActionClass.None) });
        var poses = new RenderPoses(new[] {
            Row(null, null, null, 0, new(PoseVisualFields.VisualBodyKind | PoseVisualFields.GhostTarget | PoseVisualFields.ActionProfile, 0, VisualBodyKind: VisualBodyKind.Human, GhostTarget: 0, ActionProfile: 1)),
            Row(0, 0, null, 0, new(PoseVisualFields.VisualBodyKind, 0, VisualBodyKind: VisualBodyKind.Gargoyle), 6),
            Row(0, 6, 1, 2, new(0, PoseVisualFields.VisualBodyKind | PoseVisualFields.GhostTarget | PoseVisualFields.ActionProfile))
        }, profiles);
        var f = poses.Resolve(new(200, 0, 6, PoseKind.Live, 0));
        Assert.Equal(VisualBodyKind.Gargoyle, f.VisualBodyKind);
        Assert.Equal(0, f.GhostTarget); Assert.Equal(1U, f.ActionProfile);
        Assert.Equal(1U, f.Profile(PoseVisualFields.ActionProfile));
        Assert.Equal(PoseVisualFields.None, f.Mirrored);
        f = poses.Resolve(new(200, 0, 6, PoseKind.Live, 1));
        Assert.Equal(PoseVisualFields.None, f.Fields);
        Assert.Equal(VisualBodyKind.Other, f.VisualBodyKind); Assert.Equal(0U, f.ActionProfile);
        static RenderPoseRecord Row(ushort? action, byte? direction, ushort? first, uint end, PoseVisualFacts f, byte? mirror = null) => new(200, PoseKind.Live, action, direction, first, end, mirror, f);
    }

    [Fact]
    public void ClipsStillBindsSharedSchemaTwoProfilesAndRejectsChangedHash()
    {
        var p = new RenderProfiles(new[] { new RenderProfile(7, footprint: new[] { new RenderPoint(0,0), new RenderPoint(256,0), new RenderPoint(0,256) }, weaponClass: WeaponActionClass.TwoHanded) });
        string hash = new('0', 64);
        var table = RenderPoseFile.ProfilesTable(p, hash);
        Assert.Equal(2, table.Schema);
        var clips = new RenderClips(new[] { new RenderClipRecord(9, RenderContext.World, new() { Fields = ClipVisualFields.Profile, Profile = 7 }) }, p);
        var encoded = RenderClipFile.Table(clips, hash, table);
        Assert.Equal(7U, RenderClipFile.Read(encoded, table).Find(9, RenderContext.World).Profile);
        var changed = RenderPoseFile.ProfilesTable(new(new[] { new RenderProfile(7, weaponClass: WeaponActionClass.None) }), hash);
        Assert.Throws<InvalidDataException>(() => RenderClipFile.Read(encoded, changed));
    }

    [Fact]
    public void SchemaTwoReservedPayloadAndSchemaOneNewMasksAreRefused()
    {
        var s = RenderPoseCompilationTests.Source();
        var bundle = RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(s, "\"ghostTarget\":200"), RenderPoseJson.EmptyProfiles, s);
        var rows = bundle.Poses.Rows.ToArray(); rows[97] = 1;
        var bad = new RenderMetadataTable(RenderMetadataFamily.Poses, 2, RenderPoseFile.PoseSchema2Stride, bundle.Poses.SourceSetSha256, rows, bundle.Poses.Dependencies);
        Assert.Throws<InvalidDataException>(() => RenderPoseFile.Read(bad, bundle.Profiles, s));
        rows = bundle.Poses.Rows.ToArray()[..96];
        bad = new(RenderMetadataFamily.Poses, 1, RenderPoseFile.PoseStride, bundle.Poses.SourceSetSha256, rows, bundle.Poses.Dependencies);
        Assert.Throws<InvalidDataException>(() => RenderPoseFile.Read(bad, bundle.Profiles, s));
        var bytes = RenderMetadataFile.Encode(bundle.Poses); BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(16), 3);
        Assert.Throws<InvalidDataException>(() => RenderPoseFile.DecodePoses(bytes));
    }
    [Fact]
    public void PublishedSchemaTwoPairVerifiesAndSharedProfileCapabilityAdmitsClips()
    {
        string pack = Path.Combine(Path.GetTempPath(), "t15b-pair-" + Guid.NewGuid());
        try
        {
            RenderPoseTestPack.Write(pack, 0);
            var source = RenderPoseContent.FromPack(pack, new ushort[] { 200 });
            const string profilesJson = """{"renderMetadata":1,"kind":"profiles","profiles":[{"name":"weapon","status":"reviewed","weaponClass":"twoHanded","footprint":[[0,0],[256,0],[0,256]]}]}""";
            var bundle = RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(source, "\"actionProfile\":\"weapon\""), profilesJson, source);
            RenderPoseConvert.Build(pack, bundle, source);
            Assert.NotNull(RenderPoseConvert.Verify(pack, source, bundle));
            var shared = RenderClipCapability.Read(pack, ManifestFileIo.Read(Path.Combine(pack, "manifest.json")),
                RenderPoseFile.ProfilesPath, RenderMetadataFamily.Profiles, RenderPoseFile.ProfileStride);
            var profiles = RenderPoseFile.ReadProfiles(shared);
            Assert.Equal(WeaponActionClass.TwoHanded, profiles.Find(1)!.WeaponClass);
            var clips = new RenderClips(new[] { new RenderClipRecord(9, RenderContext.World,
                new() { Fields = ClipVisualFields.Profile, Profile = 1 }) }, profiles);
            var table = RenderClipFile.Table(clips, new string('0', 64), shared);
            Assert.Equal(1U, RenderClipFile.Read(table, shared).Find(9, RenderContext.World).Profile);
        }
        finally { if (Directory.Exists(pack)) Directory.Delete(pack, true); }
    }

}
