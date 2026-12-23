#if CUO_DEVTOOLS
using System;
using ClassicUO.Assets;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.UnitTests.Network.Packets;
using ClassicUO.Utility;
using FluentAssertions;
using Uo.Pack;
using Xunit;
using Flags = ClassicUO.Game.Data.Flags;

namespace ClassicUO.UnitTests.Ecs
{
    // anim_freeze (AnimFreeze, developer builds): a repeating mobile's frame holds while frozen and advances again once cleared
    public partial class WorldWriterMobileTests
    {
        private static GameSeam FreezeAssets(bool random = false)
        {
            var seam = new GameSeam();
            var bodies = new AnimBodyEntry[0x400];
            for (int i = 0; i < bodies.Length; i++)
            {
                bodies[i] = new AnimBodyEntry { Type = AnimType.Animal, AliasBody = ushort.MaxValue, CorpseBody = ushort.MaxValue };
            }
            bodies[0x190].Type = AnimType.Human;
            if (random) bodies[0xD0].Flags = (uint)AnimationFlags.CalculateOffsetLowGroupExtended;
            seam.Game.UO.FileManager.Animations.SetTablesForTests(bodies, Array.Empty<AnimDirEntry>(), Array.Empty<AnimFrameEntry>());
            return seam;
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void AnimFreeze_Populates_A_New_Or_Dirty_Mobile_Without_Advancing(bool dirty, bool mounted)
        {
            using var seam = FreezeAssets();
            bool saved = AnimFreeze.On;
            AnimationState expected = default;
            try
            {
                foreach (bool frozen in new[] { false, true })
                {
                    AnimFreeze.On = frozen;
                    World world = BuildPlayer(out _);
                    Mobile m = world.GetOrCreateMobile(0x3ABFD);
                    world.Writer.SetMobileBody(m, 0x6, 0, Flags.None, true, true, Direction.North);
                    world.Ecs.Mirror.TryGetEntity(m.Serial, out Record e).Should().BeTrue();

                    if (dirty)
                    {
                        world.Ecs.Animation.Update(world, m, e);
                        Records.GetCold<AnimationState>(e).Body.Should().Be(0x6);
                    }

                    ushort body = (ushort)(mounted ? 0x190 : 0xD0);
                    world.Writer.SetMobileBody(m, body, 0, Flags.None, true, true, Direction.East);
                    if (mounted)
                    {
                        world.Writer.Equip(MOUNT_ITEM, ETHEREAL, Layer.Mount, m.Serial, 0, out _, out _).Should().NotBeNull();
                    }
                    Records.HasTag<EquipmentDirty>(e).Should().BeTrue();
                    // A due mobile with frame iteration disabled stays at its initial frame in both paths.
                    Records.GetCold<AnimationTimer>(e).ExecuteAnimation = false;
                    Records.GetCold<AnimationTimer>(e).AnimDue = Time.Ticks - 1;
                    Records.GetCold<AnimationTimer>(e).IdleDue = Time.Ticks + 60_000;
                    world.Ecs.PushClock(m);
                    AnimationTimer timer = Records.GetCold<AnimationTimer>(e);
                    MobileClock clock = Records.GetCold<MobileClock>(e);
                    MobileClockRules.IsDue(in clock, Time.Ticks).Should().BeTrue();
                    var source = new LiveAdvanceSource(seam.Game.UO.Animations, seam.Game.UO.FileManager.Animations);

                    new MobileAnimationAdvanceSystem().TryRun(world, m, in source).Should().BeTrue();
                    if (!frozen)
                    {
                        // AnimationState is normally populated by drawing, not by the timer write.
                        world.Ecs.Animation.Update(world, m, e);
                        expected = Records.GetCold<AnimationState>(e);
                    }

                    AnimationState state = Records.GetCold<AnimationState>(e);
                    state.Body.Should().Be(body);
                    state.Group.Should().Be(mounted ? (byte)25 : (byte)2);
                    state.Facing.Should().Be((byte)Direction.East);
                    state.Dir.Should().Be(1);
                    state.Frame.Should().Be(0);
                    state.MountBody.Should().Be(mounted ? (ushort)0xC0 : (ushort)0);
                    state.MountGroup.Should().Be(mounted ? (byte)2 : (byte)0);
                    state.MountOffsetY.Should().Be((short)(mounted ? AnimationRules.MountOffsetY(ETHEREAL) : 0));
                    state.Should().BeEquivalentTo(expected);
                    state.Body.Should().Be(m.GetGraphicForAnimation());
                    state.Group.Should().Be(Mobile.GetGroupForAnimation(m, isParent: true));
                    state.Frame.Should().Be(m.AnimIndex);
                    Records.GetCold<AnimationTimer>(e).Should().BeEquivalentTo(timer);
                    Records.GetCold<MobileClock>(e).Should().BeEquivalentTo(clock);
                    Records.HasTag<EquipmentDirty>(e).Should().BeFalse();
                }
            }
            finally { AnimFreeze.On = saved; }
        }

        private static EquipSlot[] FreezeEquipment(Record e)
        {
            ref EquipmentSlots eq = ref Records.GetCold<EquipmentSlots>(e);
            var slots = new EquipSlot[eq.Count];
            for (int i = 0; i < slots.Length; i++) slots[i] = eq.Slots[i];
            return slots;
        }

        [Theory]
        [InlineData(false, new byte[] { 13, 5, 11 })]
        [InlineData(true, new byte[] { 5, 13 })]
        public void AnimFreeze_Rebuilds_Status_Only_Equipment_Keys_And_Preserves_Them_After_Thaw(bool dead, byte[] layers)
        {
            using var seam = FreezeAssets();
            var tiles = seam.Game.UO.FileManager.TileData.StaticData;
            tiles[256].AnimID = 0x200;
            tiles[257].AnimID = 0x399;
            tiles[258].AnimID = 0x203;
            bool saved = AnimFreeze.On;
            AnimationState expectedState = default;
            EquipSlot[] expectedSlots = Array.Empty<EquipSlot>();
            try
            {
                foreach (bool frozen in new[] { false, true })
                {
                    AnimFreeze.On = false;
                    World world = BuildPlayer(out _);
                    Mobile m = world.GetOrCreateMobile(0x3ABFD);
                    world.Writer.SetMobileBody(m, 0x190, 0, Flags.None, true, true, Direction.North);
                    world.Writer.Equip(0x40001100, 256, Layer.Shirt, m.Serial, 0, out _, out _).Should().NotBeNull();
                    world.Writer.Equip(0x40001101, 257, Layer.Torso, m.Serial, 0, out _, out _).Should().NotBeNull();
                    world.Writer.Equip(0x40001102, 258, Layer.Hair, m.Serial, 0, out _, out _).Should().NotBeNull();
                    world.Ecs.Mirror.TryGetEntity(m.Serial, out Record e).Should().BeTrue();
                    world.Ecs.Animation.Update(world, m, e);
                    Array.ConvertAll(FreezeEquipment(e), slot => slot.Layer).Should().Equal(5, 13, 11);
                    int rebuilds = world.Ecs.Animation.Rebuilds;
                    uint version = Records.GetCold<EquipmentSlots>(e).Version;

                    if (dead) world.Writer.SetDead(m, true);
                    else world.Writer.SetMobileStatus(m, false, true, true);
                    Records.HasTag<EquipmentDirty>(e).Should().BeFalse("these status changes must exercise the previous-state key comparison");
                    AnimationTimer timer = Records.GetCold<AnimationTimer>(e);
                    MobileClock clock = Records.GetCold<MobileClock>(e);

                    AnimFreeze.On = frozen;
                    if (frozen) new MobileAnimationAdvanceSystem().TryRun(world, m).Should().BeTrue();
                    else world.Ecs.Animation.Update(world, m, e);

                    // Check before drawing: frozen preparation itself must repair the slots.
                    Array.ConvertAll(FreezeEquipment(e), slot => slot.Layer).Should().Equal(layers);
                    world.Ecs.Animation.Rebuilds.Should().Be(rebuilds + 1);
                    Records.GetCold<EquipmentSlots>(e).Version.Should().NotBe(version);
                    Records.GetCold<AnimationTimer>(e).Should().BeEquivalentTo(timer);
                    Records.GetCold<MobileClock>(e).Should().BeEquivalentTo(clock);
                    if (!frozen)
                    {
                        expectedState = Records.GetCold<AnimationState>(e);
                        expectedSlots = FreezeEquipment(e);
                    }
                    Records.GetCold<AnimationState>(e).Should().BeEquivalentTo(expectedState);
                    FreezeEquipment(e).Should().BeEquivalentTo(expectedSlots, options => options.WithStrictOrdering());

                    foreach (bool drawingFrozen in new[] { frozen, false })
                    {
                        AnimFreeze.On = drawingFrozen;
                        world.Ecs.Animation.Update(world, m, e);
                        Array.ConvertAll(FreezeEquipment(e), slot => slot.Layer).Should().Equal(layers);
                        FreezeEquipment(e).Should().BeEquivalentTo(expectedSlots, options => options.WithStrictOrdering());
                        Records.GetCold<AnimationState>(e).Should().BeEquivalentTo(expectedState);
                        world.Ecs.Animation.Rebuilds.Should().Be(rebuilds + 1);
                    }
                }
            }
            finally { AnimFreeze.On = saved; }
        }

        [Fact]
        public void AnimFreeze_Initialization_Preserves_The_First_Draws_Random_Selection()
        {
            using var seam = FreezeAssets(random: true);
            World world = BuildPlayer(out _);
            Mobile m = world.GetOrCreateMobile(0x3ABFD);
            world.Writer.SetMobileBody(m, 0xD0, 0, Flags.None, true, true, Direction.North);
            m.SetAnimation(5, fromServer: true);
            world.Ecs.Mirror.TryGetEntity(m.Serial, out Record e).Should().BeTrue();
            var before = RandomHelper.Save();
            world.Ecs.Animation.Update(world, m, e);
            byte group = Records.GetCold<AnimationState>(e).Group;
            group.Should().BeOneOf((byte)5, (byte)6);
            var afterDraw = RandomHelper.Save();
            afterDraw.Should().NotBe(before);
            RandomHelper.Restore(in before);
            bool saved = AnimFreeze.On;
            try
            {
                AnimFreeze.On = true;
                var source = new LiveAdvanceSource(seam.Game.UO.Animations, seam.Game.UO.FileManager.Animations);
                new MobileAnimationAdvanceSystem().TryRun(world, m, in source).Should().BeTrue();
                RandomHelper.Save().Should().Be(before, "supplemental preparation must leave randomness for the draw");
                Records.GetCold<AnimationState>(e).Group.Should().Be(group);
                world.Ecs.Animation.Update(world, m, e);
                Records.GetCold<AnimationState>(e).Group.Should().Be(group);
                RandomHelper.Save().Should().Be(afterDraw, "the actual draw still consumes its one normal selection");
            }
            finally
            {
                AnimFreeze.On = saved;
                RandomHelper.Restore(in before);
            }
        }

        [Fact]
        public void AnimFreeze_Initialization_Does_Not_Cache_Target_Highlights_Before_Drawing()
        {
            using var seam = FreezeAssets();
            World world = BuildPlayer(out _);
            Mobile m = world.GetOrCreateMobile(0x3ABFD);
            world.Writer.SetMobileBody(m, 0xD0, 0, Flags.None, true, true, Direction.North);
            m.NotorietyFlag = NotorietyFlag.Innocent;
            world.Ecs.Mirror.TryGetEntity(m.Serial, out Record e).Should().BeTrue();
            bool saved = AnimFreeze.On;
            try
            {
                AnimFreeze.On = true;
                var source = new LiveAdvanceSource(seam.Game.UO.Animations, seam.Game.UO.FileManager.Animations);
                new MobileAnimationAdvanceSystem().TryRun(world, m, in source).Should().BeTrue();
                // Macros run after world update and can change the target in this same frame/tick.
                world.TargetManager.LastAttack = m.Serial;
                world.Ecs.Animation.Update(world, m, e);
                Records.GetCold<MobileRenderState>(e).OverrideHue.Should().Be(0x5A);
            }
            finally { AnimFreeze.On = saved; }
        }

        [Fact]
        public void AnimFreeze_Refreshes_A_Dismount_While_Holding_Expired_Timers_And_A_Nonzero_Frame()
        {
            using var seam = FreezeAssets();
            World world = BuildPlayer(out _);
            Mobile m = world.GetOrCreateMobile(0x3ABFD);
            world.Writer.SetMobileBody(m, 0x190, 0, Flags.None, true, true, Direction.East);
            world.Writer.Equip(MOUNT_ITEM, ETHEREAL, Layer.Mount, m.Serial, 0, out _, out _).Should().NotBeNull();
            world.Ecs.Mirror.TryGetEntity(m.Serial, out Record e).Should().BeTrue();
            ref AnimationTimer timer = ref Records.GetCold<AnimationTimer>(e);
            timer.Frame = 7;
            timer.AnimDue = Time.Ticks - 1;
            timer.IdleDue = Time.Ticks - 1;
            world.Ecs.PushClock(m);
            world.Ecs.Animation.Update(world, m, e);
            Records.GetCold<AnimationState>(e).MountBody.Should().Be(0xC0);
            world.Writer.RemoveWorldItem(world.Items.Get(MOUNT_ITEM), out _);
            AnimationTimer held = Records.GetCold<AnimationTimer>(e);
            MobileClock clock = Records.GetCold<MobileClock>(e);
            bool saved = AnimFreeze.On;
            try
            {
                AnimFreeze.On = true;
                var source = new LiveAdvanceSource(seam.Game.UO.Animations, seam.Game.UO.FileManager.Animations);
                new MobileAnimationAdvanceSystem().TryRun(world, m, in source).Should().BeTrue();
                AnimationState state = Records.GetCold<AnimationState>(e);
                state.Body.Should().Be(0x190);
                state.Group.Should().Be(4);
                state.Frame.Should().Be(7);
                state.MountBody.Should().Be(0);
                state.MountGroup.Should().Be(0);
                state.MountOffsetY.Should().Be(0);
                (state.Flags & (AnimStateFlags.Mounted | AnimStateFlags.MountDrawn)).Should().Be(0);
                Records.GetCold<AnimationTimer>(e).Should().BeEquivalentTo(held);
                Records.GetCold<MobileClock>(e).Should().BeEquivalentTo(clock);
            }
            finally { AnimFreeze.On = saved; }
        }

        [Fact]
        public void A_Frozen_Mobile_Holds_Its_Frame_And_Resumes_When_Cleared()
        {
            using var seam = FreezeAssets();
            World world = BuildT5b(T5bStart.Repeating, out uint serial);
            var player = TestPlayer.Create(world, OTHER + 100);
            typeof(World).GetProperty(nameof(World.Player))!.SetValue(world, player);
            world.Mobiles.Add(player);
            world.Ecs.Sync(player);
            Mobile m = world.Mobiles.Get(serial);
            FakeAdvanceSource src = T5bDataOf(T5bData.People);
            bool saved = AnimFreeze.On;

            try
            {
                AnimFreeze.On = true;
                string held = Describe(m);

                for (int i = 0; i < 100; i++)
                {
                    Time.Ticks += 37;
                    NewUpdateNoSteps(world, m, src).Should().BeTrue();
                    Describe(m).Should().Be(held, "frame {0} while frozen", i);
                }

                AnimFreeze.On = false;
                int changed = 0;

                for (int i = 0; i < 100; i++)
                {
                    string before = Describe(m);
                    Time.Ticks += 37;
                    NewUpdateNoSteps(world, m, src).Should().BeTrue();
                    changed += Describe(m) != before ? 1 : 0;
                }

                changed.Should().BeGreaterThan(0, "the animation resumes once the freeze is cleared");
            }
            finally
            {
                AnimFreeze.On = saved;
            }
        }
    }
}
#endif
