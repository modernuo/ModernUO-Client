// SPDX-License-Identifier: BSD-2-Clause

#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Linq;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.UnitTests.Network.Packets;
using ClassicUO.Utility.Logging;
using Xunit;

namespace ClassicUO.UnitTests.Ecs
{
    // DevBench's ecsdump: the same text in the builds of both record stores, for a mobile, a worn, a contained and a deleted item.
    public partial class MirrorParityTests
    {
        [Fact]
        public void The_Inspector_Shows_A_Record_The_Same_Way_In_Both_Stores() => InItsOwnProcess(nameof(ProbeInspector));

        public static void ProbeInspector()
        {
            const uint CHEST = ITEM + 0x100;
            using var s = new Session("inspector", new Coverage());
            Login(s, Session.PLAYER);
            s.Send(Mobile(MOB, 0x190, X + 1, Y, Outfit(0, 3)));
            s.Send(Item(CHEST, BAG_GRAPHIC, X, Y + 1, 0, 1, 0, 0));
            s.Send(Contents(CHEST, Enumerable.Range(0, 3).Select(i => (CHEST + 1 + (uint)i, (ushort)(0xF00 + i), 1 + i))));
            s.Send(new PacketBuilder(0x1D, false).U32(CHEST + 1));

            s.Frames(3);

            string text = Dump(s.World, "nearest", $"{ITEM + 1:X8}", $"0x{CHEST:X8}", $"{CHEST + 2:X8}", $"{CHEST + 1:X8}", "nothing");
            Assert.Equal(INSPECTED.ReplaceLineEndings("\n"), text);
        }

        private static string Dump(World world, params string[] records)
        {
            TextWriter console = Console.Out;
            using var output = new StringWriter();

            try
            {
                Console.SetOut(output);
                Log.Stop();
                Log.Start(LogTypes.Info);

                foreach (string record in records)
                {
                    EcsInspector.Dump(world, record);
                }

                Assert.True(Log.Flush());
            }
            finally
            {
                Log.Stop();
                Console.SetOut(console);
            }

            return string.Join('\n', output.ToString().Split('\n').Where(l => l.Contains("[ecsdump]")).Select(l => l[l.IndexOf("[ecsdump]", StringComparison.Ordinal)..].TrimEnd()));
        }

        private const string INSPECTED = """
            [ecsdump] ===== 0x00000100 (nearest) legacy=Mobile ecs=entity 5
            [ecsdump] legacy: g=0x0190 hue=0x83EA (61,100,0) dir=1 flags=0x00 player=False dead=False female=False human=True mounted=False running=False noto=Ally animIndex=2 animBody=0x0190
            [ecsdump] ecs: Serial=0x00000100 Graphic=0x0190 Hue=0x83EA Position=(61,100,0) Facing=1 Flags=0x00 tags=[Tags: [#MobileTag]]
            [ecsdump] MobileInputs (pushed): flags=Human body=0x0190 facing=1 noto=2 hueBits=None lastStep=0 walkDelay=150 pushes=3
            [ecsdump] MobileInputs (computed from the Mobile now): flags=Human body=0x0190 facing=1 noto=2 hueBits=None lastStep=0 walkDelay=150 -> same as pushed
            [ecsdump] AnimationState: flags=Human, Mirror, Visible, Shadow body=0x0190 serverGroup=255 facing=1 dir=2 group=4 frame=2 mount(group=0 body=0x0000 offY=0) sit=(0,0) nextFrame=100430
            [ecsdump] legacy animation: body=0x0190 animIndex=2 group=4 mounted=False lastChange=100430
            [ecsdump] MobileRenderState: overrideHue=0x0000 alpha=180 offset=(0,0)
            [ecsdump] EquipmentSlots: count=3 cloakAnchor=3 version=3 dirty=False mounted=False mount=0x00000000(g=0x0000 anim=0x0000 hue=0x0000) hand1(present=False light=False anim=0x0000) hand2(present=False light=False anim=0x0000) lightItems=0
            [ecsdump]   slot 0: item=0x40000102 layer=5 g=0x1502 anim=0x01F6 drawBody=0x01F6 hue=0x0000 conv=0x0000 group=255 bits=None | legacy g=0x1502 hue=0x0000 layer=5 container=0x00000100
            [ecsdump]   slot 1: item=0x40000101 layer=4 g=0x1501 anim=0x01F5 drawBody=0x01F6 hue=0x0010 conv=0x0035 group=255 bits=Converted | legacy g=0x1501 hue=0x0010 layer=4 container=0x00000100
            [ecsdump]   slot 2: item=0x40000100 layer=3 g=0x1500 anim=0x01F4 drawBody=0x01F4 hue=0x0000 conv=0x0000 group=255 bits=PartialHue | legacy g=0x1500 hue=0x0000 layer=3 container=0x00000100
            [ecsdump] indexed equipment:  0x40000100(g=0x1500 layer=3) 0x40000101(g=0x1501 layer=4) 0x40000102(g=0x1502 layer=5) | contents: none
            [ecsdump] ===== 0x40000101 (40000101) legacy=Item ecs=entity 7
            [ecsdump] legacy: g=0x1501 hue=0x0010 (0,0,0) dir=0 flags=0x00
            [ecsdump] ecs: Serial=0x40000101 Graphic=0x1501 Hue=0x0010 Position=(0,0,0) Facing=0 Flags=0x00 Amount=1 Layer=4 ChildStamp=5 EquippedOn(parent=0x00000100 layer=4) tags=[Tags: [#ItemTag]]
            [ecsdump] legacy item: container=0x00000100 layer=4 amount=1 multi=False corpse=False
            [ecsdump] indexed equipment: none | contents: none
            [ecsdump] ===== 0x40000200 (0x40000200) legacy=Item ecs=entity 9
            [ecsdump] legacy: g=0x0E75 hue=0x0000 (60,101,0) dir=0 flags=0x00
            [ecsdump] ecs: Serial=0x40000200 Graphic=0x0E75 Hue=0x0000 Position=(60,101,0) Facing=0 Flags=0x00 Amount=1 Layer=0 ChildStamp=0 tags=[Tags: [#ItemTag, #OnGround]]
            [ecsdump] legacy item: container=0xFFFFFFFF layer=0 amount=1 multi=False corpse=False
            [ecsdump] indexed equipment: none | contents:  0x40000202(g=0x0F01) 0x40000203(g=0x0F02)
            [ecsdump] ===== 0x40000202 (40000202) legacy=Item ecs=entity 11
            [ecsdump] legacy: g=0x0F01 hue=0x0000 (20,30,0) dir=0 flags=0x00
            [ecsdump] ecs: Serial=0x40000202 Graphic=0x0F01 Hue=0x0000 Position=(20,30,0) Facing=0 Flags=0x00 Amount=2 Layer=0 ChildStamp=8 ContainedIn(0x40000200) tags=[Tags: [#ItemTag]]
            [ecsdump] legacy item: container=0x40000200 layer=0 amount=2 multi=False corpse=False
            [ecsdump] indexed equipment: none | contents: none
            [ecsdump] ===== 0x40000201 (40000201) legacy=none ecs=none
            [ecsdump] nothing: no such serial
            """;
    }
}
#endif
