using System;
using System.IO;
using System.Linq;
using ClassicUO.UnitTests.TestSupport;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Assets;

public class RenderPoseFactsTests
{
    [Fact]
    public void EveryPoseBytePreservesTheClosedPoseDomain()
    {
        var contact = Contact(7);
        var poses = new RenderPoses(new[] { PoseKind.Live, PoseKind.Corpse, PoseKind.Seated }
            .Select(p => new RenderPoseRecord(200, p, null, null, null, 0, null, contact)), RenderProfiles.Empty);
        for (int value = 0; value <= byte.MaxValue; value++)
        {
            var pose = (PoseKind)value;
            Assert.Equal(Enum.IsDefined(pose) ? contact : default, poses.Resolve(new(200, 0, 0, pose, 0)));
        }
        Assert.Equal(default, poses.Resolve(new(200, 0, 8, PoseKind.Live, 0)));
        Assert.Equal(default, poses.Resolve(new(201, 0, 0, PoseKind.Live, 0)));
    }

    private static RenderPoseRecord Row(PoseVisualFacts f, ushort? action = null, byte? direction = null, ushort? first = null, uint end = 0, byte? mirror = null) =>
        new(200, PoseKind.Live, action, direction, first, end, mirror, f);
    private static PoseVisualFacts Contact(int x) => new(PoseVisualFields.Contact, 0, Contact: new(x, 0));

    [Fact]
    public void HierarchyIsFieldwiseAndClearIsDifferentFromZero()
    {
        var rows = new[] { Row(Contact(5)), Row(new(PoseVisualFields.Ground, 0, Ground: new(3, 4)), 1),
            Row(Contact(0), 1, 2), Row(new(0, PoseVisualFields.Contact), 1, 2, 3, 4) };
        var m = new RenderMetadata([], new RenderPoses(rows, RenderProfiles.Empty));
        Assert.Equal(5, m.ResolvePose(new(200, 9, 0, PoseKind.Live, 0)).Contact.X);
        var zero = m.ResolvePose(new(200, 1, 2, PoseKind.Live, 2));
        Assert.Equal(PoseVisualFields.Contact | PoseVisualFields.Ground, zero.Fields);
        Assert.Equal(default, zero.Contact);
        var clear = m.ResolvePose(new(200, 1, 2, PoseKind.Live, 3));
        Assert.Equal(PoseVisualFields.Ground, clear.Fields);
        Assert.Equal(PoseVisualFields.Contact, clear.Clear);
        Assert.Equal(default, m.ResolvePose(new(200, 1, 2, PoseKind.Corpse, 3)));
    }

    [Fact]
    public void ExplicitDirectionOverridesReuseAndSlicesReplaceAtomically()
    {
        var profiles = new RenderProfiles([new(1, [new(0, 0, 5, 8, 0, 0)]), new(2, [new(0, 0, 5, 4, 0, 0), new(0, 4, 5, 8, 128, 1)])]);
        var m = new RenderPoses([Row(new(PoseVisualFields.SliceProfile, 0, SliceProfile: 1)),
            Row(Contact(1), 0, 1, mirror: 7), Row(Contact(2), 0, 7),
            Row(new(PoseVisualFields.SliceProfile, 0, SliceProfile: 2), 0, 7, 1, 2)], profiles);
        var f = m.Resolve(new(200, 0, 7, PoseKind.Live, 1));
        Assert.Equal(2, f.Contact.X); Assert.Equal(2U, f.SliceProfile); Assert.Equal(0U, (uint)f.Mirrored);
        var reuse = new RenderPoses([Row(Contact(1), 0, 1, mirror: 7)], profiles).Resolve(new(200, 0, 7, PoseKind.Live, 0));
        Assert.Equal(PoseVisualFields.Contact, reuse.Mirrored);
    }

    [Fact]
    public void DisjointIntervalsAreLegalAndOverlapIsRejected()
    {
        _ = new RenderPoses([Row(Contact(1), 0, 0, 0, 2), Row(Contact(2), 0, 0, 2, 4)], RenderProfiles.Empty);
        Assert.Throws<InvalidDataException>(() => new RenderPoses([Row(Contact(1), 0, 0, 0, 3), Row(Contact(2), 0, 0, 2, 4)], RenderProfiles.Empty));
    }

    [Fact]
    public void OddWidthReflectionUsesPixelCentersAndHalfOpenRegionEdges()
    {
        Assert.Equal(new RenderPoint(3, 9), new RenderPoint(1, 9).ReflectPixel(5));
        Assert.Equal(new RenderPoint(1, 9), new RenderPoint(1, 9).ReflectPixel(5).ReflectPixel(5));
        var s = new RenderSlice(0, 0, 2, 8, 0, 0);
        Assert.Equal(s with { Left = 3, Right = 5 }, s.Reflect(5));
        Assert.Equal(s, s.Reflect(5).Reflect(5));
        Assert.Equal(new RenderPoint(256, -128), new RenderPoint(-128, 256).ReflectMap());
        // A trim of one pixel does not enter an untrimmed anchor reflection.
        Assert.Equal(3, new RenderPoint(1, 0).ReflectPixel(5).X);
    }

    [Theory]
    [InlineData(0, false)] [InlineData(512, true)] [InlineData(513, false)]
    public void SliceLimitsAndCoverage(int count, bool valid)
    {
        var slices = Enumerable.Range(0, count).Select(i => new RenderSlice(0, i, 5, i + 1, 0, 0)).ToArray();
        if (valid) new RenderProfile(1, slices).ValidateCoverage(5, count, false);
        else Assert.Throws<InvalidDataException>(() => new RenderProfile(1, slices).ValidateCoverage(5, count, false));
    }

    [Fact]
    public void RejectsGapsOverlapNonconvexAndEmptyVisibleButAllowsInvisible()
    {
        Assert.Throws<InvalidDataException>(() => new RenderProfile(1, [new(0, 0, 5, 3, 0, 0)]).ValidateCoverage(5, 4, false));
        Assert.Throws<InvalidDataException>(() => new RenderProfile(1, [new(0, 0, 5, 3, 0, 0), new(0, 2, 5, 4, 0, 0)]).ValidateCoverage(5, 4, false));
        Assert.Throws<InvalidDataException>(() => new RenderProfile(1, footprint: [new(0, 0), new(256, 0), new(64, 64), new(0, 256)]));
        new RenderProfile(1).ValidateCoverage(5, 4, true);
        Assert.Throws<InvalidDataException>(() => new RenderProfile(1).ValidateCoverage(5, 4, false));
    }

    [Fact]
    public void ExplicitWorldDirectionWinsOverMoreSpecificCanonicalReuse()
    {
        var poses = new RenderPoses([Row(Contact(10), 0, 1, 0, 2, 7), Row(Contact(20), 0, 7)], RenderProfiles.Empty);
        var f = poses.Resolve(new(200, 0, 7, PoseKind.Live, 0));
        Assert.Equal(20, f.Contact.X);
        Assert.Equal(PoseVisualFields.None, f.Mirrored);
    }

    [Theory]
    [InlineData(32, true)] [InlineData(33, false)]
    public void ConvexFootprintVertexCap(int count, bool valid)
    {
        var points = Enumerable.Range(0, count).Select(i => new RenderPoint((int)(100000 * Math.Cos(i * Math.PI * 2 / count)),
            (int)(100000 * Math.Sin(i * Math.PI * 2 / count)))).ToArray();
        if (valid) Assert.Equal(32, new RenderProfile(1, footprint: points).Footprint.Length);
        else Assert.Throws<InvalidDataException>(() => new RenderProfile(1, footprint: points));
    }

    [Fact]
    public void ResidentLookupAllocatesZeroAfterWarmup()
    {
        var m = new RenderMetadata([], new RenderPoses([Row(Contact(4))], RenderProfiles.Empty));
        var key = new PoseKey(200, 0, 0, PoseKind.Live, 0);
        for (int i = 0; i < 1000; i++) _ = m.ResolvePose(key);
        int sum = default;
        long bytes = AllocationAssert.AtMost(0, () =>
        {
            sum = 0; for (int i = 0; i < 10000; i++) sum += m.ResolvePose(key).Contact.X;
        });
        Assert.Equal(40000, sum); Assert.Equal(0, bytes);
    }
}
