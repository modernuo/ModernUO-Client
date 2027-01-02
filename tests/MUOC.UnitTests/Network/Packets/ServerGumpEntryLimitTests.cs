using System;
using System.Collections.Generic;
using System.Linq;
using MUOC.Game;
using MUOC.Game.UI.Controls;
using MUOC.Game.UI.Gumps;
using MUOC.UnitTests.TestSupport;
using FluentAssertions;
using Xunit;

namespace MUOC.UnitTests.Network.Packets
{
    // A 0xB1 reply carries at most 239 characters per entry, so a server gump's field must not take more while typing or
    // pasting. Both server-gump parsers (gump_layout_v2 on and off).
    [Collection(nameof(SpanBuffersCollection))]
    public sealed class ServerGumpEntryLimitTests : IDisposable
    {
        private const uint PLAYER = OutgoingPacketTests.PLAYER;

        private readonly GameSeam _seam = new();
        private readonly World _world;

        public ServerGumpEntryLimitTests()
        {
            _world = new World();
            _world.CreatePlayer(PLAYER, new List<MUOC.Assets.SkillEntry>());
        }

        public void Dispose()
        {
            GumpLayoutSwitch.OverrideForTests = null;
            _seam.Dispose();
        }

        private StbTextBox Open(bool v2, string entry, string line)
        {
            GumpLayoutSwitch.OverrideForTests = v2;
            Gump gump = GumpFactory.OpenServerGump(_world, 0x200, 0x0765_4398, 0, 0, entry, new[] { line });

            return gump.Children.OfType<StbTextBox>().Single(b => !b.IsDisposed);
        }

        private const string Plain = "{ textentry 10 10 300 40 0 7 0 }";

        private static string Limited(int size) => $"{{ textentrylimited 10 10 300 40 0 7 0 {size} }}";

        public static IEnumerable<object[]> Fields() =>
            from v2 in new[] { false, true }
            from f in new (string Entry, int Cap)[]
            {
                (Plain, 239), (Limited(0), 239), (Limited(-1), 239), (Limited(1000), 239), (Limited(239), 239), (Limited(20), 20)
            }
            select new object[] { v2, f.Entry, f.Cap };

        [Theory]
        [MemberData(nameof(Fields))]
        public void Pasting_Stops_At_What_The_Reply_Carries(bool v2, string entry, int cap)
        {
            StbTextBox box = Open(v2, entry, "");

            box.InvokeTextInput(new string('a', 300));
            box.InvokeTextInput("b");

            box.Text.Should().Be(new string('a', cap));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_Longer_Server_Text_Is_Shown_Whole_And_Takes_No_More(bool v2)
        {
            string line = new string('a', 250);
            StbTextBox box = Open(v2, Plain, line);
            box.Text.Should().Be(line);

            box.InvokeTextInput("b");

            box.Text.Should().Be(line);
        }
    }
}
