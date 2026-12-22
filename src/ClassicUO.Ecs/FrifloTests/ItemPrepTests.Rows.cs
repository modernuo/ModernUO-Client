#if CUO_DEVTOOLS
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.UnitTests.Ecs;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes
{
    // In the library's build the draw row is a copy the mirror has to keep up to date. In the own store it is a view of the
    // record, which cannot disagree with the getters.
    public sealed partial class ItemPrepTests
    {
        [Fact]
        public void The_Checker_Counts_A_Row_That_Disagrees_With_The_Getters()
        {
            var world = new World();
            _tiles = Tiles();
            Item it = world.GetOrCreateItem(ITEM0);
            it.TestSetGraphic(0x0200);
            world.Ecs.Sync(it);
            it.TryScalarEntity(out Record e).Should().BeTrue();

            // a row the mirror did not write (the case the checker exists for)
            Records.Get<ClassicUO.Ecs.ItemDrawRow>(e).Graphic = Item.CORPSE_GRAPHIC;

            ushort g = ItemPrep.Read(it, _tiles, false, out bool locked);
            ItemPrep.Compare(it, _tiles, g, locked);
            ItemPrep.Mismatches.Should().Be(1, "the row read disagrees, the used (getter) read does not");

            g = ItemPrep.Read(it, _tiles, true, out locked);
            ItemPrep.Compare(it, _tiles, g, locked);
            ItemPrep.Mismatches.Should().Be(3, "with the switch on both the used and the row read disagree");
        }
    }
}
#endif
