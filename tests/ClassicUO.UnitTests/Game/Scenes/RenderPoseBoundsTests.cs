using ClassicUO.Renderer;
using System;
using System.Linq;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using Uo.Pack;
using Xunit;

using static ClassicUO.UnitTests.Ecs.DynamicSpriteTests;

namespace ClassicUO.UnitTests.Ecs;

public class RenderPoseBoundsTests
{
    private const ushort HUMAN = 400, ROBE = 0x01F0;
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)]
    public void Authored_mount_seat_replaces_offset_and_uses_the_mounts_clamped_frame(int facing)
    {
        var (anims, tables) = AnimFixture(23);
        var world = new WorldMirror();
        var e = MobileCase(world, "mounted");
        ref var state = ref Records.GetCold<AnimationState>(e);
        state.Facing = (byte)facing;
        var (stored, mirrored) = AnimConst.MapDirection((byte)facing);
        state.Dir = stored;
        if (mirrored) state.Flags |= AnimStateFlags.Mirror; else state.Flags &= ~AnimStateFlags.Mirror;
        ref var render = ref Records.GetCold<MobileRenderState>(e);
        render.OffsetX = 7; render.OffsetY = -11;
        ref var equipment = ref Records.GetCold<EquipmentSlots>(e);
        equipment.Count = 1;
        equipment.Slots[0] = new EquipSlot { Item = 0x40000010, DrawBody = ROBE, Layer = 22, Group = 0xFF };
        state.Frame = 250; // mount and rider counts differ; each clamps independently.
        bool flip = (state.Flags & AnimStateFlags.Mirror) != 0;
        MobileSpriteExtract.TryGetFrames(anims, state.MountBody, state.MountGroup, state.Dir, false, false, out uint first, out int count, out _);
        var mount = tables.AnimFrames[first + count - 1];
        var poses = new RenderPoses(new[] { new RenderPoseRecord(state.MountBody, PoseKind.Live, state.MountGroup, (byte)facing,
            (ushort)(count - 1), (uint)count, null, new PoseVisualFacts(PoseVisualFields.RiderSeat, 0, RiderSeat: new RenderPoint(4, 9))) }, RenderProfiles.Empty);
        var extract = new MobileSpriteExtract(anims);
        extract.Begin(in tables, 0, 0);
        typeof(MobileSpriteExtract).GetProperty("PoseResolverForTests", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.SetValue(extract,
            new RenderFactResolver(new RenderMetadata(Array.Empty<RenderItemRecord>(), poses), true));
        extract.Select(e, 600, 400, 812.25f);
        ushort bodyId = state.Body;
        var body = extract.Selected.ToArray().First(s => s.Body == bodyId && (int)s.Hue.Y != ShaderHueTranslator.SHADER_SHADOW);
        var fe = tables.AnimFrames[body.Id];
        int seatX = 629 - (flip ? mount.Sprite.OrigW - mount.CenterX : mount.CenterX) + 4;
        int seatY = 408 - mount.Sprite.OrigH - mount.CenterY + 9;
        Assert.Equal(seatX - (flip ? fe.Sprite.OrigW - fe.CenterX : fe.CenterX), body.X);
        Assert.Equal(seatY - fe.Sprite.OrigH - fe.CenterY + body.SrcY, body.Y);
        var worn = extract.Selected.ToArray().First(s => s.Body == ROBE);
        var wornFrame = tables.AnimFrames[worn.Id];
        Assert.Equal(seatX - (flip ? wornFrame.Sprite.OrigW - wornFrame.CenterX : wornFrame.CenterX), worn.X);
        Assert.Equal(seatY - wornFrame.Sprite.OrigH - wornFrame.CenterY + worn.SrcY, worn.Y);
    }
}
