using System.Collections.Generic;
using ClassicUO.Renderer.Animations;
using Xunit;

namespace ClassicUO.UnitTests.Renderer
{
    public class AnimEvictedPruneTests
    {
        [Fact]
        public void Prune_DropsOldEntriesOnlyAboveThreshold()
        {
            var map = new Dictionary<uint, long>();

            for (uint i = 0; i < 1000; i++)
            {
                map[i] = 0;
            }

            Animations.PruneEvicted(map, 100000, 1000);
            Assert.Equal(1000, map.Count);

            for (uint i = 1000; i < 1100; i++)
            {
                map[i] = 99900;
            }

            Animations.PruneEvicted(map, 100000, 1000);
            Assert.Equal(100, map.Count);
        }
    }
}
