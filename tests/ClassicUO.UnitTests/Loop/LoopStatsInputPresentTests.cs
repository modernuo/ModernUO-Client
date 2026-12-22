// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Loop;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Loop
{
    [CollectionDefinition(nameof(LoopStatsCollection), DisableParallelization = true)]
    public sealed class LoopStatsCollection
    {
    }

    [Collection(nameof(LoopStatsCollection))]
    public class LoopStatsInputPresentTests
    {
        const uint Key = 0x300;

        public LoopStatsInputPresentTests()
        {
            // hand over anything pending, then drop it; time 0 records nothing
            LoopStats.NoteUpdateStart(0);
            LoopStats.NoteInputUnseen();
            LoopStats.InputToPresent.Clear();
        }

        [Fact]
        public void Records_Oldest_Input_Once()
        {
            LoopStats.NoteInputEvent(Key, 1_000_000);
            LoopStats.NoteInputEvent(Key, 3_000_000);
            LoopStats.NoteUpdateStart(4_000_000);
            LoopStats.NoteInputDraw();
            LoopStats.NoteInputPresent(9_000_000);
            LoopStats.NoteInputPresent(20_000_000); // the next frame has no input
            LoopStats.InputToPresent.Count.Should().Be(1);
            LoopStats.InputToPresent.MaxUs.Should().Be(8000);
        }

        [Fact]
        public void Input_That_Changes_Nothing_Is_Dropped()
        {
            LoopStats.NoteInputEvent(Key, 1_000_000);
            LoopStats.NoteUpdateStart(2_000_000);
            LoopStats.NoteInputUnseen();
            LoopStats.NoteInputDraw();
            LoopStats.NoteInputPresent(5_000_000_000);
            LoopStats.InputToPresent.Count.Should().Be(0);
        }

        [Fact]
        public void Input_During_A_Draw_Belongs_To_The_Next_Frame()
        {
            LoopStats.NoteInputEvent(Key, 1_000_000);
            LoopStats.NoteUpdateStart(2_000_000);
            LoopStats.NoteInputDraw();
            LoopStats.NoteInputEvent(Key, 3_000_000);
            LoopStats.NoteInputPresent(4_000_000);
            LoopStats.NoteUpdateStart(5_000_000);
            LoopStats.NoteInputDraw();
            LoopStats.NoteInputPresent(9_000_000);
            LoopStats.InputToPresent.Count.Should().Be(2);
            LoopStats.InputToPresent.MaxUs.Should().Be(6000);
        }

        // several Updates before the frame (an fps cap, or a frame pending on the present-on-change interval)
        [Fact]
        public void Oldest_Input_Wins_Over_Updates_Before_The_Frame()
        {
            LoopStats.NoteInputEvent(Key, 1_000_000);
            LoopStats.NoteUpdateStart(2_000_000);
            LoopStats.NoteInputEvent(Key, 3_000_000);
            LoopStats.NoteUpdateStart(4_000_000);
            LoopStats.NoteInputDraw();
            LoopStats.NoteInputPresent(9_000_000);
            LoopStats.InputToPresent.Count.Should().Be(1);
            LoopStats.InputToPresent.MaxUs.Should().Be(8000);
        }

        [Fact]
        public void A_Frame_That_Was_Not_Presented_Passes_Its_Input_To_The_Next()
        {
            LoopStats.NoteInputEvent(Key, 1_000_000);
            LoopStats.NoteUpdateStart(2_000_000);
            LoopStats.NoteInputDraw(); // no present
            LoopStats.NoteInputEvent(Key, 3_000_000);
            LoopStats.NoteUpdateStart(4_000_000);
            LoopStats.NoteInputDraw();
            LoopStats.NoteInputPresent(9_000_000);
            LoopStats.NoteInputDraw();
            LoopStats.NoteInputPresent(20_000_000);
            LoopStats.InputToPresent.Count.Should().Be(1);
            LoopStats.InputToPresent.MaxUs.Should().Be(8000);
        }

        [Fact]
        public void An_Unpresented_Input_Is_Dropped_When_No_Frame_Follows()
        {
            LoopStats.NoteInputEvent(Key, 1_000_000);
            LoopStats.NoteUpdateStart(2_000_000);
            LoopStats.NoteInputDraw(); // no present
            LoopStats.NoteUpdateStart(3_000_000);
            LoopStats.NoteInputUnseen();
            LoopStats.NoteInputDraw();
            LoopStats.NoteInputPresent(5_000_000_000);
            LoopStats.InputToPresent.Count.Should().Be(0);
        }
    }
}
