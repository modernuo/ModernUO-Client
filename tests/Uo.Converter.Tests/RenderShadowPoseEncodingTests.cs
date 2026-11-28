using System.Buffers.Binary;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderShadowPoseEncodingTests
{
    [Fact]
    public void MissingClearDefaultAndMirrorKeepIndependentMeaning()
    {
        var records = new[] {
            new RenderPoseRecord(200, PoseKind.Live, null, null, null, 0, null,
                new(PoseVisualFields.ShadowCaster | PoseVisualFields.ShadowOrigin, 0, ShadowOrigin: new(1, 2)) { ShadowCaster = StaticShadowCaster.Never }),
            new RenderPoseRecord(200, PoseKind.Live, 0, 0, null, 0, 4,
                new(0, PoseVisualFields.ShadowCaster)),
            new RenderPoseRecord(200, PoseKind.Live, 0, 4, 1, 2, null,
                new(PoseVisualFields.ShadowCaster, 0) { ShadowCaster = StaticShadowCaster.Default }) };
        var poses = new RenderPoses(records, RenderProfiles.Empty);
        Assert.Equal(StaticShadowCaster.Never, poses.Resolve(new(200, 1, 0, PoseKind.Live, 0)).ShadowCaster);
        var clear = poses.Resolve(new(200, 0, 4, PoseKind.Live, 0));
        Assert.Equal(PoseVisualFields.ShadowOrigin, clear.Fields);
        Assert.Equal(PoseVisualFields.ShadowCaster, clear.Clear);
        Assert.Equal(PoseVisualFields.None, clear.Mirrored & PoseVisualFields.ShadowCaster);
        var value = poses.Resolve(new(200, 0, 4, PoseKind.Live, 1));
        Assert.True((value.Fields & PoseVisualFields.ShadowCaster) != 0);
        Assert.Equal(PoseVisualFields.None, value.Clear & PoseVisualFields.ShadowCaster);
        Assert.Equal(StaticShadowCaster.Default, value.ShadowCaster);
    }

    [Theory]
    [InlineData(3, true)] [InlineData(1, false)]
    public void BinaryRejectsUnknownAndUnusedPolicy(byte value, bool hasField)
    {
        var s = RenderPoseCompilationTests.Source();
        var b = RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(s, "\"shadowCaster\":\"default\""), RenderPoseJson.EmptyProfiles, s);
        var rows = b.Poses.Rows.ToArray(); rows[97] = value;
        if (!hasField) BinaryPrimitives.WriteUInt32LittleEndian(rows.AsSpan(16), (uint)PoseVisualFields.VisualBodyKind);
        var bad = new RenderMetadataTable(RenderMetadataFamily.Poses, 2, 104, b.Poses.SourceSetSha256, rows, b.Poses.Dependencies);
        Assert.Throws<InvalidDataException>(() => RenderPoseFile.Read(bad, b.Profiles, s));
    }

    [Fact]
    public void SchemaOneCannotSmuggleNewMaskAndOldRowsKeepExactPrefix()
    {
        var s = RenderPoseCompilationTests.Source();
        var old = RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(s, "\"anchors\":{\"shadowOrigin\":[0,0]}"), RenderPoseJson.EmptyProfiles, s);
        Assert.Equal(1, old.Poses.Schema);
        var mixed = RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(s, "\"anchors\":{\"shadowOrigin\":[0,0]},\"shadowCaster\":\"default\""), RenderPoseJson.EmptyProfiles, s);
        var prefix = mixed.Poses.Rows[..96].ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(prefix.AsSpan(16), (uint)PoseVisualFields.ShadowOrigin);
        Assert.Equal(old.Poses.Rows.ToArray(), prefix);
        var bad = new RenderMetadataTable(RenderMetadataFamily.Poses, 1, 96, old.Poses.SourceSetSha256, mixed.Poses.Rows[..96].ToArray(), old.Poses.Dependencies);
        Assert.Throws<InvalidDataException>(() => RenderPoseFile.Read(bad, old.Profiles, s));
    }
}
