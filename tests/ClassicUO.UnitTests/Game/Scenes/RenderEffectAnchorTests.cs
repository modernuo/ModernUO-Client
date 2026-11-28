using System;
using System.Reflection;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using ClassicUO.Assets;
using ClassicUO.UnitTests.Ecs;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using Uo.Pack;
using Xunit;
using static ClassicUO.UnitTests.Ecs.DynamicSpriteTests;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection("ChunkStaticTileDataCollection")]
public class RenderEffectAnchorTests
{
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Effect_origin_and_rotation_pivot_are_independent_of_world_context(bool enabled)
    {
        var (arts, _) = ArtFixture();
        var facts = new StaticVisualFacts { Fields = StaticVisualFields.EffectOrigin | StaticVisualFields.EffectPivot,
            EffectOrigin = new(7, 13), EffectPivot = new(11, 17) };
        var metadata = new RenderMetadata(Array.Empty<RenderItemRecord>(), new[] {
            new RenderStaticRecord(0x0E75, RenderContext.Effect, facts),
            new RenderStaticRecord(0x0E75, RenderContext.World, new StaticVisualFacts { Fields = StaticVisualFields.EffectOrigin, EffectOrigin = new(99, 88) }) }, Array.Empty<RenderSeasonRecord>());
        var extract = new EffectSpriteExtract(arts);
        typeof(EffectSpriteExtract).GetProperty("ResolverForTests", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(extract, new RenderFactResolver(metadata, enabled));
        var input = new EffectSpriteInput { Kind = EffectState.KIND_MOVING, Drawable = true, Graphic = 0x0E75, AnimGraphic = 0x0E75, Angle = MathF.PI / 2 };
        Assert.True(extract.Select(in input, 700, 300, 1));
        Assert.Equal(enabled ? 744 : 700, extract.Sprite.Sprite.X);
        Assert.Equal(enabled ? 315 : 284, extract.Sprite.Sprite.Y);
    }

    [Theory]
    [InlineData("valid")] [InlineData("hash")] [InlineData("schema")] [InlineData("duplicate")] [InlineData("dependency")] [InlineData("schema1")]
    public void Static_family_is_admitted_once_with_descriptor_and_inventory_validation(string mutation)
    {
        string root = Path.Combine(Path.GetTempPath(), "t11-static-" + Guid.NewGuid());
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "render"));
            var facts = mutation == "schema1" ? new StaticVisualFacts { Fields = StaticVisualFields.Chair, Chair = new ChairVisual(0, -1, 4, -1, 7, 11, true) } :
                new StaticVisualFacts { Fields = StaticVisualFields.EffectOrigin, EffectOrigin = new(7, 13) };
            var table = RenderStaticFile.Table(new RenderStaticTable(new[] { new RenderStaticRecord(9, RenderContext.Effect, facts) }), new string('0', 64),
                mutation == "dependency" ? new[] { new RenderMetadataDependency(RenderDependencyKind.ArtContent, 9, new string('1', 64)) } : Array.Empty<RenderMetadataDependency>());
            var bytes = RenderMetadataFile.Encode(table);
            File.WriteAllBytes(Path.Combine(root, RenderStaticFile.FileName), bytes);
            string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            var descriptor = new RenderMetadataDescriptor { Path = RenderStaticFile.FileName, Schema = mutation == "schema" ? (ushort)99 : table.Schema,
                Policy = RenderMetadataFile.PolicyVersion, SourceSetSha256 = table.SourceSetSha256, Sha256 = mutation == "hash" ? new string('0', 64) : hash, Dependencies = table.Dependencies.ToArray().ToList() };
            var manifest = new Manifest { Files = new() { new ManifestFile { Path = RenderStaticFile.FileName, Size = bytes.Length, Sha256 = hash } },
                RenderMetadata = new() { descriptor } };
            if (mutation == "duplicate") manifest.RenderMetadata.Add(descriptor);
            File.WriteAllText(Path.Combine(root, "manifest.json"), System.Text.Json.JsonSerializer.Serialize(manifest));
            using var pack = PackAssets.OpenForTests(root);
            var property = typeof(PackAssets).GetProperty("StaticMetadata");
            Assert.NotNull(property);
            var admitted = (RenderStaticTable)property.GetValue(pack);
            Assert.Equal(mutation == "valid", admitted.Find(9, RenderContext.Effect).Has(StaticVisualFields.EffectOrigin));
            Assert.Equal(mutation == "valid", RenderFactResolver.FromPack(pack, true).ResolveEffect(9, 9).Facts.Has(StaticVisualFields.EffectOrigin));
            Assert.False(RenderFactResolver.FromPack(pack, false).ResolveEffect(9, 9).Facts.Has(StaticVisualFields.EffectOrigin));
            if (mutation == "schema1") Assert.True(admitted.Find(9, RenderContext.Effect).Has(StaticVisualFields.Chair));
            File.WriteAllBytes(Path.Combine(root, RenderStaticFile.FileName), Array.Empty<byte>());
            Assert.Same(admitted, property.GetValue(pack));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(0, false)] [InlineData(1, false)] [InlineData(2, false)] [InlineData(3, false)]
    [InlineData(4, false)] [InlineData(5, false)] [InlineData(6, false)] [InlineData(7, false)]
    [InlineData(0, true)] [InlineData(1, true)] [InlineData(2, true)] [InlineData(3, true)]
    [InlineData(4, true)] [InlineData(5, true)] [InlineData(6, true)] [InlineData(7, true)]
    public void Launch_anchor_uses_selected_rider_frame_and_mount_origin(int facing, bool mounted)
    {
        var (anims, tables) = AnimFixture(23);
        var entity = MobileCase(new WorldMirror(), mounted ? "mounted" : "plain");
        var state = entity.GetComponent<AnimationState>();
        state.Facing = (byte)facing;
        var (dir, mirror) = AnimConst.MapDirection((byte)facing);
        state.Dir = dir;
        if (mirror) state.Flags |= AnimStateFlags.Mirror; else state.Flags &= ~AnimStateFlags.Mirror;
        state.Frame = 250;
        var render = entity.GetComponent<MobileRenderState>();
        render.OffsetX = 7; render.OffsetY = -11;
        MobileSpriteExtract.TryGetFrames(anims, state.Body, state.Group, state.Dir, false, false, out uint first, out int count, out _);
        var frame = tables.AnimFrames[first + count - 1];
        var records = new System.Collections.Generic.List<RenderPoseRecord> {
            new(state.Body, PoseKind.Live, state.Group, (byte)facing, (ushort)(count - 1), (uint)count, null,
                new PoseVisualFacts(PoseVisualFields.LaunchMain, 0, LaunchMain: new RenderPoint(3, 8))) };
        int originX = 7, originY = -14;
        if (mounted)
        {
            MobileSpriteExtract.TryGetFrames(anims, state.MountBody, state.MountGroup, dir, false, false, out uint mountFirst, out int mountCount, out _);
            var mount = tables.AnimFrames[mountFirst + mountCount - 1];
            records.Add(new(state.MountBody, PoseKind.Live, state.MountGroup, (byte)facing, (ushort)(mountCount - 1), (uint)mountCount, null,
                new PoseVisualFacts(PoseVisualFields.RiderSeat, 0, RiderSeat: new RenderPoint(4, 9))));
            originX += -(mirror ? mount.Sprite.OrigW - mount.CenterX : mount.CenterX) + 4;
            originY += -mount.Sprite.OrigH - mount.CenterY + 9;
        }
        var resolver = new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), new RenderPoses(records, RenderProfiles.Empty)), true);
        var method = typeof(MobileSpriteExtract).Assembly.GetType("ClassicUO.Game.MobilePose").GetMethod("TryAnchor", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(method);
        object[] args = { anims, resolver, state, render, PoseVisualFields.LaunchMain, default(RenderPoint) };
        Assert.True((bool)method.Invoke(null, args));
        Assert.Equal(new RenderPoint(originX - (mirror ? frame.Sprite.OrigW - frame.CenterX : frame.CenterX) + 3,
            originY - frame.Sprite.OrigH - frame.CenterY + 8), (RenderPoint)args[5]);
        args[1] = new RenderFactResolver(resolver.Metadata, false);
        Assert.False((bool)method.Invoke(null, args));
    }

    [Theory]
    [InlineData("live")] [InlineData("moving")] [InlineData("gone")] [InlineData("ground")]
    public void Authored_endpoints_change_presentation_without_changing_motion_or_target_identity(string targetKind)
    {
        var (anims, _) = AnimFixture(23);
        var sample = MobileCase(new WorldMirror(), "plain");
        var selected = sample.GetComponent<AnimationState>();
        var poses = new RenderPoses(new[] { new RenderPoseRecord(selected.Body, PoseKind.Live, selected.Group, null, null, 0, null,
            new PoseVisualFacts(PoseVisualFields.LaunchMain | PoseVisualFields.Contact, 0, LaunchMain: new(3, 8), Contact: new(4, 9))) }, RenderProfiles.Empty);
        var metadata = new RenderMetadata(Array.Empty<RenderItemRecord>(), poses);
        var off = Build(false); var on = Build(true);
        Time.Delta = .025f;
        for (int tick = 0; tick < 6; tick++)
        {
            Time.Ticks = (uint)(2000000 + tick * 25);
            if (targetKind == "moving")
            {
                off.Target.SetInWorldTile((ushort)(1010 + tick), 1004, 0);
                on.Target.SetInWorldTile((ushort)(1010 + tick), 1004, 0);
            }
            if (targetKind == "gone" && tick == 2) { off.Target.Destroy(); on.Target.Destroy(); }
            EffectSystem.StepMoving(off.Effect); EffectSystem.StepMoving(on.Effect);
            Assert.Equal(off.Effect.IsDestroyed, on.Effect.IsDestroyed);
            if (on.Effect.IsDestroyed) break;
            var a = off.Effect.EcsEntity.GetComponent<EffectState>();
            var b = on.Effect.EcsEntity.GetComponent<EffectState>();
            Assert.Equal((a.X, a.Y, a.Z, a.OffsetX, a.OffsetY, a.OffsetZ, a.Angle, a.Interval, a.Flags, a.Ends, a.TargetX, a.TargetY, a.TargetZ, a.TargetSerial),
                (b.X, b.Y, b.Z, b.OffsetX, b.OffsetY, b.OffsetZ, b.Angle, b.Interval, b.Flags, b.Ends, b.TargetX, b.TargetY, b.TargetZ, b.TargetSerial));
            Assert.True(EffectSpriteInput.Gather(off.Effect, out var offInput));
            Assert.True(EffectSpriteInput.Gather(on.Effect, out var onInput));
            Assert.Equal(Microsoft.Xna.Framework.Vector2.Zero, offInput.VisualOffset);
            Assert.NotEqual(Microsoft.Xna.Framework.Vector2.Zero, onInput.VisualOffset);
        }

        (ClassicUO.Game.GameObjects.MovingEffect Effect, ClassicUO.Game.GameObjects.Mobile Target) Build(bool enabled)
        {
            var world = ClassicUO.UnitTests.Ecs.WorldWriterMobileTests.BuildPlayer(out _, 0x100);
            world.RangeSize.X = world.RangeSize.Y = 1000;
            world.EffectsCheckOverride = false;
            Time.Ticks = 2000000;
            var source = Add(0x200, 1003, 1003);
            var target = Add(0x300, 1010, 1004);
            var effect = new ClassicUO.Game.GameObjects.MovingEffect(world, world.Effects, source.Serial, targetKind == "ground" ? 0 : target.Serial,
                1003, 1003, 0, 1010, 1004, 0, 0x0E75, 0, false, 10000, 3);
            effect.AnchorResolverForTests = new RenderFactResolver(metadata, enabled);
            effect.AnchorAnimationsForTests = anims;
            world.Effects.Add(effect);
            return (effect, target);

            ClassicUO.Game.GameObjects.Mobile Add(uint serial, ushort x, ushort y)
            {
                var mobile = world.GetOrCreateMobile(serial);
                mobile.TestSetGraphic(400); mobile.SetInWorldTile(x, y, 0); world.Ecs.Sync(mobile);
                world.Ecs.Mirror.TryGetEntity(serial, out var entity);
                if (!entity.HasComponent<AnimationState>()) entity.AddComponent(selected);
                else entity.GetComponent<AnimationState>() = selected;
                if (!entity.HasComponent<MobileRenderState>()) entity.AddComponent(default(MobileRenderState));
                return mobile;
            }
        }
    }

    [Theory]
    [InlineData(PeopleAnimationGroup.AttackBow)] [InlineData(PeopleAnimationGroup.AttackCrossbow)]
    [InlineData(PeopleAnimationGroup.CastDirected)] [InlineData(PeopleAnimationGroup.CastArea)]
    public void Launch_and_offhand_anchors_bind_to_the_actual_bow_or_spell_action(PeopleAnimationGroup action)
    {
        var (anims, tables) = AnimFixture(29);
        var entity = MobileCase(new WorldMirror(), "plain");
        var state = entity.GetComponent<AnimationState>(); state.Group = (byte)action; state.Frame = 250;
        var render = entity.GetComponent<MobileRenderState>();
        MobileSpriteExtract.TryGetFrames(anims, state.Body, state.Group, state.Dir, false, false, out uint first, out int count, out _);
        var frame = tables.AnimFrames[first + count - 1];
        var metadata = new RenderMetadata(Array.Empty<RenderItemRecord>(), new RenderPoses(new[] {
            new RenderPoseRecord(state.Body, PoseKind.Live, state.Group, null, null, 0, null,
                new PoseVisualFacts(PoseVisualFields.LaunchMain | PoseVisualFields.LaunchOff, 0, LaunchMain: new(0, 0), LaunchOff: new(5, 9))) }, RenderProfiles.Empty));
        var resolver = new RenderFactResolver(metadata, true);
        Assert.True(MobilePose.TryAnchor(anims, in resolver, in state, in render, PoseVisualFields.LaunchMain, out var main));
        Assert.True(MobilePose.TryAnchor(anims, in resolver, in state, in render, PoseVisualFields.LaunchOff, out var off));
        Assert.Equal(new RenderPoint(render.OffsetX - frame.CenterX, render.OffsetY - 3 - frame.Sprite.OrigH - frame.CenterY), main);
        Assert.Equal(new RenderPoint(main.X + 5, main.Y + 9), off);
        state.Group = 255;
        Assert.False(MobilePose.TryAnchor(anims, in resolver, in state, in render, PoseVisualFields.LaunchMain, out _));
    }

    [Fact]
    public void Static_contact_alignment_has_progress_against_a_ground_target_without_pose_anchors()
    {
        var world = WorldWriterMobileTests.BuildPlayer(out _, 0x100);
        world.RangeSize.X = world.RangeSize.Y = 1000;
        world.EffectsCheckOverride = false;
        Time.Ticks = 2000000; Time.Delta = .025f;
        var metadata = new RenderMetadata(Array.Empty<RenderItemRecord>(), new[] {
            new RenderStaticRecord(0x0E75, RenderContext.Effect, new StaticVisualFacts {
                Fields = StaticVisualFields.ContactAlignment, ContactAlignment = new(5, 19) }) }, Array.Empty<RenderSeasonRecord>());
        var effect = new ClassicUO.Game.GameObjects.MovingEffect(world, world.Effects, 0, 0,
            1003, 1003, 0, 1010, 1004, 0, 0x0E75, 0, false, 10000, 3) {
            AnchorResolverForTests = new RenderFactResolver(metadata, true) };
        world.Effects.Add(effect);
        Assert.True(EffectSystem.StepMoving(effect));
        Assert.True(EffectSpriteInput.Gather(effect, out var input));
        Assert.InRange(input.ContactWeight, .00001f, 1f);
        Assert.Equal(Microsoft.Xna.Framework.Vector2.Zero, input.VisualOffset);
        Assert.Equal(effect.EcsEntity.GetComponent<EffectState>().Angle, input.Angle);
    }
}
