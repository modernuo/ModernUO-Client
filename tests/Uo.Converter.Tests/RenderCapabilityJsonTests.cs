using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderCapabilityJsonTests
{
    [Theory]
    [InlineData("\"visualBodyKind\":\"human\"", "\"visualBodyKind\": \"human\"")]
    [InlineData("\"ghostTarget\":200", "\"ghostTarget\": 200")]
    [InlineData("\"actionProfile\":\"weapon\"", "\"actionProfile\": \"weapon\"")]
    [InlineData("\"clear\":[\"visualBodyKind\",\"ghostTarget\",\"actionProfile\"]", "\"clear\"")]
    public void VisualFieldsRoundTripUsingAdditiveSchema(string patch, string exportedField)
    {
        var source = RenderPoseCompilationTests.Source();
        const string profiles = """{"renderMetadata":1,"kind":"profiles","profiles":[{"name":"weapon","status":"reviewed","weaponClass":"twoHanded"}]}""";
        var bundle = RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(source, patch), profiles, source);
        Assert.Equal(2, bundle.Poses.Schema);
        Assert.Equal(2, bundle.Profiles.Schema);
        var exported = RenderPoseJson.Export(bundle, source);
        Assert.Contains(exportedField, exported.Poses);
        var again = RenderPoseJson.Compile(exported.Poses, exported.Profiles, source);
        Assert.Equal(RenderMetadataFile.Encode(bundle.Poses), RenderMetadataFile.Encode(again.Poses));
        Assert.Equal(RenderMetadataFile.Encode(bundle.Profiles), RenderMetadataFile.Encode(again.Profiles));
        RenderPoseFile.DecodePoses(RenderMetadataFile.Encode(bundle.Poses));
        RenderPoseFile.DecodeProfiles(RenderMetadataFile.Encode(bundle.Profiles));
    }

    [Fact]
    public void OldInputsKeepSchemaOneAndExactBytesAfterRoundTrip()
    {
        var s = RenderPoseCompilationTests.Source();
        var b = RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(s), RenderPoseCompilationTests.Profiles, s);
        Assert.Equal(1, b.Poses.Schema); Assert.Equal(1, b.Profiles.Schema);
        var e = RenderPoseJson.Export(b, s);
        var c = RenderPoseJson.Compile(e.Poses, e.Profiles, s);
        Assert.Equal(RenderMetadataFile.Encode(b.Poses), RenderMetadataFile.Encode(c.Poses));
        Assert.Equal(RenderMetadataFile.Encode(b.Profiles), RenderMetadataFile.Encode(c.Profiles));
    }
    [Fact]
    public void SourceBoundDefaultExportContainsOnlyInheritedVisualLists()
    {
        var source = new RenderPoseContent(new[] {
            new RenderContentFrame(new PoseKey(400, 0, 0, PoseKind.Live, 0), 1, 1, 0, 0, new uint[] { 0xffffffff })
        });
        var json = RenderPoseJson.ExportVisualDefaults(source);
        var bundle = RenderPoseJson.Compile(json.Poses, json.Profiles, source);
        var facts = RenderPoseFile.Read(bundle.Poses, bundle.Profiles, source).Resolve(new(400, 0, 0, PoseKind.Live, 0));
        Assert.Equal(PoseVisualFields.VisualBodyKind, facts.Fields);
        Assert.Equal(VisualBodyKind.Human, facts.VisualBodyKind);
    }

    [Fact]
    public void FiniteDefaultListsRoundTripAllHumanGhostAndWeaponEntries()
    {
        ushort[] humans = { 0x190,0x191,0x192,0x193,0xb7,0xb8,0xb9,0xba,0x25d,0x25e,0x25f,0x260,0x29a,0x29b,0x2b6,0x2b7,0x3db,0x3df,0x3e2,0x2e8,0x2e9,0x4e5 };
        ushort[] idle = { 0x263,0x264,0x265,0x266,0x267,0x268,0x269,0x26d,0x270,0x272,0x274,0x27a,0x27c,0x27f,0x281,0x286,0x288,0x289,0x28b };
        ushort[] walk = { 0x240,0x241,0x242,0x243,0x244,0x245,0x246,0x3e0,0x3e1 };
        var bodies = humans.Concat(idle).Concat(walk).Append((ushort)1234).Distinct().ToArray();
        var source = new RenderPoseContent(bodies.Select(body => new RenderContentFrame(new(body,0,0,PoseKind.Live,0), 1,1,0,0, new uint[] { 0xffffffff })));
        var json = RenderPoseJson.ExportVisualDefaults(source);
        var bundle = RenderPoseJson.Compile(json.Poses, json.Profiles, source);
        var poses = RenderPoseFile.Read(bundle.Poses, bundle.Profiles, source);
        foreach (ushort body in bodies)
        {
            var facts = poses.ResolveBody(body, PoseKind.Live);
            Assert.Equal(humans.Contains(body), (facts.Fields & PoseVisualFields.VisualBodyKind) != 0);
            if (humans.Contains(body)) Assert.Equal(body is 666 or 667 or 694 or 695 ? VisualBodyKind.Gargoyle : VisualBodyKind.Human, facts.VisualBodyKind);
            ushort target = body switch { 402 => 400, 403 => 401, 694 => 667, 695 => 666, _ => body };
            Assert.Equal(target != body, (facts.Fields & PoseVisualFields.GhostTarget) != 0);
            if (target != body) Assert.Equal(target, facts.GhostTarget);
            if (idle.Contains(body)) Assert.Equal(WeaponActionClass.IdleTwoHanded, poses.Profiles.Find(facts.ActionProfile)!.WeaponClass);
            if (walk.Contains(body)) Assert.Equal(WeaponActionClass.WalkTwoHanded, poses.Profiles.Find(facts.ActionProfile)!.WeaponClass);
        }
        Assert.DoesNotContain(poses.Records.ToArray(), r => r.Body == 1234);
    }

    [Fact]
    public void VisualDefaultCliExportsBoundFilesWithoutWritingThePack()
    {
        string root = Path.Combine(Path.GetTempPath(), "t15b-export-" + Guid.NewGuid());
        string output = root + "-json";
        try
        {
            RenderPoseTestPack.Write(root, 0);
            byte[] before = File.ReadAllBytes(Path.Combine(root, "manifest.json"));
            Assert.True(RenderPoseCommands.TryRun(new[] { "--export-render-visual-defaults", output, "--pack", root, "--bodies", "200" }, out int code));
            Assert.Equal(0, code);
            Assert.True(File.Exists(Path.Combine(output, "poses.json")));
            Assert.True(File.Exists(Path.Combine(output, "profiles.json")));
            Assert.Equal(before, File.ReadAllBytes(Path.Combine(root, "manifest.json")));
            Assert.False(Directory.Exists(Path.Combine(root, "render")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); if (Directory.Exists(output)) Directory.Delete(output, true); }
    }

}
