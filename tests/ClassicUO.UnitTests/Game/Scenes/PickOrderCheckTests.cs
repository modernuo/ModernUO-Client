// SPDX-License-Identifier: BSD-2-Clause

#if CUO_DEVTOOLS
using System;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.OrderDiagnostics;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes
{
    // CUO_PICK_ORDER_CHECK (PickOrderCheck): both pick chains run through a walk; the final picks are compared once per walk,
    // a pair that stays in conflict is logged once, and the summary counts walks and picks with the switch state
    [Collection(nameof(PickDrawnOrderCollection))]
    public sealed class PickOrderCheckTests : IDisposable
    {
        private readonly World _world = new World();

        public PickOrderCheckTests()
        {
            PickOrderCheck.Reset();
            PickOrderCheck.OverrideForTests = true;
        }

        public void Dispose()
        {
            PickOrderCheck.Reset();
            PickDrawnOrder.OverrideForTests = null;
            PickDrawnOrder.BeginWalk();
            SelectedObject.Object = null;
        }

        private Static NewStatic(ushort x, ushort y)
        {
            var s = new Static(_world) { Graphic = 0x0080, X = x, Y = y, Z = 5 };
            s.PriorityZ = 6;

            return s;
        }

        private static GameObject Walk(params GameObject[] hits)
        {
            SelectedObject.Object = null;
            PickDrawnOrder.BeginWalk();

            foreach (GameObject o in hits)
            {
                PickDrawnOrder.Pick(o);
            }

            PickDrawnOrder.EndWalk();

            return SelectedObject.Object as GameObject;
        }

        [Fact]
        public void Matching_Picks_Count_Walks_And_Picks_Without_A_Mismatch()
        {
            PickDrawnOrder.OverrideForTests = false;
            Static near = NewStatic(50, 60), ahead = NewStatic(51, 60);

            Assert.Same(ahead, Walk(near, ahead));
            Assert.Same(ahead, Walk(ahead, near));
            Assert.Null(Walk());

            Assert.Equal(2, PickOrderCheck.Frames);
            Assert.Equal(4, PickOrderCheck.Picks);
            Assert.Equal(0, PickOrderCheck.MismatchFrames);
            Assert.Equal(0, PickOrderCheck.ChainErrors);
            Assert.Equal(0, PickOrderCheck.Logged);
        }

        // a transparent custom-house piece after a static on its tile: the bare key picks the piece, the drawn depth the static
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_Stuck_Conflict_Counts_Every_Walk_And_Logs_Once(bool switchOn)
        {
            PickDrawnOrder.OverrideForTests = switchOn;
            Static st = NewStatic(50, 60);
            var piece = new Multi(_world) { Graphic = 0x0090, X = 50, Y = 60, Z = 5, State = CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_TRANSPARENT };
            piece.PriorityZ = 6;

            for (int i = 0; i < 5; i++)
            {
                Assert.Same(switchOn ? st : piece, Walk(st, piece));
            }

            Assert.Equal(5, PickOrderCheck.Frames);
            Assert.Equal(10, PickOrderCheck.Picks);
            Assert.Equal(5, PickOrderCheck.MismatchFrames);
            Assert.Equal(1, PickOrderCheck.DistinctPairs);
            Assert.Equal(1, PickOrderCheck.Logged);
            Assert.Equal(0, PickOrderCheck.ChainErrors);
            Assert.Equal($"[pick-order] summary pick_drawn_order={(switchOn ? "on" : "off")} walks 5 picks 10 mismatched walks 5 (pairs 1) chain errors 0",
                PickOrderCheck.Summary(switchOn));
        }

        // a selection changed outside the pick chain (here before the walk ends) is not the switch's pick: a CHAIN error
        [Fact]
        public void Selection_Off_The_Chain_Is_A_Chain_Error()
        {
            PickDrawnOrder.OverrideForTests = false;
            Static near = NewStatic(50, 60), ahead = NewStatic(51, 60), other = NewStatic(52, 60);

            SelectedObject.Object = null;
            PickDrawnOrder.BeginWalk();
            PickDrawnOrder.Pick(near);
            PickDrawnOrder.Pick(ahead);
            SelectedObject.Object = other;
            PickDrawnOrder.EndWalk();

            Assert.Equal(1, PickOrderCheck.ChainErrors);
            Assert.Equal(0, PickOrderCheck.MismatchFrames);
            Assert.Equal(1, PickOrderCheck.Logged);
            Assert.EndsWith("chain errors 1", PickOrderCheck.Summary(false));
        }

        [Fact]
        public void Check_Off_Counts_Nothing()
        {
            PickOrderCheck.OverrideForTests = false;
            PickDrawnOrder.OverrideForTests = false;
            Static st = NewStatic(50, 60);
            var piece = new Multi(_world) { Graphic = 0x0090, X = 50, Y = 60, Z = 5, State = CUSTOM_HOUSE_MULTI_OBJECT_FLAGS.CHMOF_TRANSPARENT };
            piece.PriorityZ = 6;

            Assert.Same(piece, Walk(st, piece));
            Assert.Equal(0, PickOrderCheck.Frames);
            Assert.Equal(0, PickOrderCheck.MismatchFrames);
        }
    }
}
#endif
