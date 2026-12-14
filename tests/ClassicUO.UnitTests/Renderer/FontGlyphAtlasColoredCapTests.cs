using ClassicUO.Renderer;
using Xunit;

namespace ClassicUO.UnitTests.Renderer
{
    public class FontGlyphAtlasColoredCapTests
    {
        [Fact]
        public void ColoredCache_StaysBelowCap()
        {
            using var atlas = new FontGlyphAtlas(null, null) { MaxColoredEntries = 64 };

            for (uint i = 1; i <= 1000; i++)
            {
                atlas.AddColoredForTest(i, 0xFF000000u | i, GlyphAtlasEntry.Empty);
                Assert.True(atlas.CachedColoredGlyphs <= 64);
            }
        }
    }
}
