using System.Collections.Generic;
using ClassicUO.Game.UI.Gumps;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    public class ChatHistoryCapTests
    {
        [Fact]
        public void History_KeepsNewest_AtCap()
        {
            var h = new List<int>();

            for (int i = 0; i < 500; i++)
            {
                SystemChatControl.AddToHistory(h, i, 200);
            }

            Assert.Equal(200, h.Count);
            Assert.Equal(300, h[0]);
            Assert.Equal(499, h[^1]);
        }
    }
}
