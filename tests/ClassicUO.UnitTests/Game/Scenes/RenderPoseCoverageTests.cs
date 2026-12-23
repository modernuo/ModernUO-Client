using System;
using System.Linq;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Uo.Pack;
using Uo.Render;
using Xunit;

using static ClassicUO.UnitTests.Ecs.DynamicSpriteTests;

namespace ClassicUO.UnitTests.Ecs;

public class RenderPoseCoverageTests
{
    private const ushort HUMAN = 400, ROBE = 0x01F0;
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Authored_512_rectangles_are_not_truncated_and_both_sinks_keep_exact_source_coverage(bool flip)
    {
        var (anims, tables) = AnimFixture(39);
        var world = new WorldMirror();
        var entity = MobileCase(world, "plain");
        ref var state = ref Records.GetCold<AnimationState>(entity);
        state.Flags &= ~AnimStateFlags.Shadow;
        if (flip) state.Flags |= AnimStateFlags.Mirror;
        MobileSpriteExtract.TryGetFrames(anims, state.Body, state.Group, state.Dir, false, false, out uint first, out int count, out _);
        int ordinal = Math.Min(state.Frame, count - 1);
        tables.AnimFrames[first + ordinal].Sprite = new SpriteEntry { OrigW = 512, OrigH = 1, W = 512, H = 1 };
        var slices = Enumerable.Range(0, 512).Select(i => new RenderSlice(i, 0, i + 1, 1, i - 256, 0)).ToArray();
        var poses = new RenderPoses(new[] { new RenderPoseRecord(state.Body, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.SliceProfile, 0, SliceProfile: 1)) }, new RenderProfiles(new[] { new RenderProfile(1, slices) }));
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true) };
        extract.Begin(in tables, 0, 0); extract.Select(entity, 600, 400, 812.25f);
        var selected = extract.Selected.ToArray();
        Assert.Equal(512, selected.Length);
        var atlas = new FakeAtlas(anims, tables.Sprites);
        var instances = new SpriteInstance[1024]; int n = 0;
        var collector = new EffectMobileFrame();
        collector.Collect(selected, tables.AnimFrames, 123, 813.25f);
        Assert.Equal(512, collector.Strips.Length);
        foreach (var record in selected)
        {
            Assert.True(LegacySpriteResolve.Resolve(atlas, in record, out var legacy));
            int before = n;
            GpuSpriteResolve.Resolve(in tables, in record, 0, 0, ref instances, ref n);
            Assert.Equal(before + 1, n);
            Assert.Equal(legacy.Position.X, instances[before].X);
            Assert.Equal(legacy.Position.Y, instances[before].Y);
            Assert.Equal(legacy.Source.Width, instances[before].Width);
            Assert.Equal(legacy.Source.Height, instances[before].Height);
            Assert.Equal(flip, legacy.Flip);
            Assert.Equal(BakeJob.DepthKeyD((int)MathF.Round(legacy.Depth * 100) - 50, record.ObjX, 7), instances[before].Depth);
        }
        Assert.Equal(512, selected.Select(s => s.SrcX).Distinct().Count());
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Authored_invisible_pose_emits_nothing_including_shadows(bool enabled)
    {
        var (anims, tables) = AnimFixture(41);
        var world = new WorldMirror(); var entity = MobileCase(world, "plain");
        var poses = new RenderPoses(new[] { new RenderPoseRecord(HUMAN, PoseKind.Live, null, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.Invisible, 0, Invisible: true)) }, RenderProfiles.Empty);
        var extract = new MobileSpriteExtract(anims) { PoseResolverForTests = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), enabled) };
        extract.Begin(in tables, 0, 0); extract.Select(entity, 600, 400, 812.25f);
        Assert.Equal(enabled, extract.Selected.IsEmpty);
    }
}
