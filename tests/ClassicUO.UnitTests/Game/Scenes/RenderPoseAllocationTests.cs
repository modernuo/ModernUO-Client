using System;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using Uo.Pack;
using Xunit;

using static ClassicUO.UnitTests.Ecs.DynamicSpriteTests;

namespace ClassicUO.UnitTests.Ecs;

public class RenderPoseAllocationTests
{
    private const ushort HUMAN = 400, ROBE = 0x01F0;
    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public void Resident_pose_extraction_has_zero_warm_allocation_with_tiered_JIT(bool enabled, bool hasPoses)
    {
        var (anims, tables) = AnimFixture(35);
        var world = new WorldMirror();
        var entity = MobileCase(world, "mounted");
        entity.GetComponent<AnimationState>().MountOffsetY = (short)(enabled ? 17 : 0);
        var state = entity.GetComponent<AnimationState>();
        MobileSpriteExtract.TryGetFrames(anims, state.Body, state.Group, state.Dir, false, false, out uint first, out int count, out _);
        var frame = tables.AnimFrames[first + Math.Min(state.Frame, count - 1)];
        int w = frame.Sprite.OrigW, h = frame.Sprite.OrigH;
        var profiles = new RenderProfiles(new[] { new RenderProfile(1, new[] { new RenderSlice(0, 0, w / 2, h, -25, 0), new RenderSlice(w / 2, 0, w, h, 175, 0) }) });
        var poses = new RenderPoses(new[] { new RenderPoseRecord(HUMAN, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Ground | PoseVisualFields.SliceProfile, 0, Ground: new RenderPoint(4, 9), SliceProfile: 1)) }, profiles);
        var cache = new MobileFrameCache { SelectGen = 1 };
        var atlas = new FakeAtlas(anims, Array.Empty<SpriteEntry>());
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), hasPoses ? poses : RenderPoses.Empty), enabled) };
        for (int i = 0; i < 100; i++) { extract.Begin(in tables, 0, 0); extract.Select(entity, 600, 400, 812.25f);
                foreach (ref readonly var record in extract.Selected) LegacySpriteResolve.Resolve(atlas, in record, out _);
                extract.Begin(in tables, 0, 0); cache.SelectGen++; extract.Emit(entity, 600, 400, 812.25f, cache); }
        long best = long.MaxValue;
        for (int attempt = 0; attempt < 40 && best != 0; attempt++)
        {
            if (attempt != 0) System.Threading.Thread.Sleep(50);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) { extract.Begin(in tables, 0, 0); extract.Select(entity, 600, 400, 812.25f);
                foreach (ref readonly var record in extract.Selected) LegacySpriteResolve.Resolve(atlas, in record, out _);
                extract.Begin(in tables, 0, 0); cache.SelectGen++; extract.Emit(entity, 600, 400, 812.25f, cache); }
            best = Math.Min(best, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.Equal(0, best);
    }
}
