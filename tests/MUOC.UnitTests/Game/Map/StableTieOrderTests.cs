using System;
using System.Collections.Generic;
using System.Linq;
using MUOC.Assets;
using MUOC.Game;
using MUOC.Game.GameObjects;
using MUOC.Game.Map;
using MUOC.Game.Scenes;
using MUOC.UnitTests.Ecs;
using Xunit;

namespace MUOC.UnitTests.Game.Map
{
    /// <summary>stable_tie_order on one tile: flat items of equal priority lie in an order that their arrival does not change.</summary>
    [Collection("ChunkStaticTileDataCollection")] // Chunk.StaticTileData is process-wide
    public sealed class StableTieOrderTests : IDisposable
    {
        // the flags of wooden boards 0x4AE, wooden plank 0x7C9 (one high), alchemical symbol 0x1822, and a plain item
        private const ushort Boards = 1, Plank = 2, Symbol = 3, Plain = 4;

        private readonly StaticTiles[] _saved = Chunk.StaticTileData;
        private readonly World _world = new World();
        private readonly Chunk _chunk;

        public StableTieOrderTests()
        {
            var data = new StaticTiles[0x10000];
            data[Boards].Flags = (TileFlag)0x2201;
            data[Plank].Flags = (TileFlag)0x6201;
            data[Plank].Height = 1;
            data[Symbol].Flags = (TileFlag)0x4201;
            Chunk.StaticTileData = data;
            _chunk = new Chunk(_world);
        }

        public void Dispose()
        {
            StableTieOrder.OverrideForTests = null;
            Chunk.StaticTileData = _saved;
        }

        private Item NewItem(uint serial, ushort graphic, sbyte z = 15)
        {
            Item item = _world.GetOrCreateItem(serial);
            item.TestSetGraphic(graphic);
            item.Z = z;
            return item;
        }

        private List<GameObject> Place(IEnumerable<GameObject> arrivals)
        {
            foreach (GameObject o in arrivals)
            {
                _chunk.AddGameObject(o, 0, 0);
            }

            return Walk();
        }

        private List<GameObject> Walk()
        {
            var list = new List<GameObject>();

            for (GameObject o = TileWalk.Begin(_chunk, 0, out TileWalk w); o != null; o = w.Next())
            {
                list.Add(o);
            }

            return list;
        }

        private static IEnumerable<T[]> Permutations<T>(T[] items) =>
            items.Length <= 1
                ? new[] { items }
                : items.SelectMany((x, i) => Permutations(items.Where((_, j) => j != i).ToArray()).Select(p => p.Prepend(x).ToArray()));

        [Fact]
        public void Floor_Lies_Under_The_Symbols_In_Every_Arrival_Order()
        {
            StableTieOrder.OverrideForTests = true;
            // the boards have the highest serial, as on the reported tile
            Item low = NewItem(0x4001D64D, Symbol), high = NewItem(0x4014C456, Symbol), boards = NewItem(0x40F5B5EB, Boards);

            foreach (Item[] arrival in Permutations(new[] { low, high, boards }))
            {
                Assert.Equal(new GameObject[] { boards, low, high }, Place(arrival));
                Assert.False(TileOrder.CheckIndex(_chunk, 0, 0).Failed);
                Assert.Equal(0, TileOrder.CheckIndex(_chunk, 0, 0).FlatTies);
            }
        }

        [Fact]
        public void Off_The_Arrival_Decides_And_The_Checker_Counts_It()
        {
            StableTieOrder.OverrideForTests = false;
            Item symbol = NewItem(0x4001D64D, Symbol), boards = NewItem(0x40F5B5EB, Boards);

            Assert.Equal(new GameObject[] { boards, symbol }, Place(new[] { boards, symbol }));
            Assert.Equal(0, TileOrder.CheckIndex(_chunk, 0, 0).FlatTies);
            Assert.Equal(new GameObject[] { symbol, boards }, Place(new[] { symbol, boards }));
            Assert.Equal(1, TileOrder.CheckIndex(_chunk, 0, 0).FlatTies);
            Assert.False(TileOrder.CheckIndex(_chunk, 0, 0).Failed);
        }

        [Fact]
        public void Raised_Planks_Lie_Under_Everything_Of_Their_Priority()
        {
            StableTieOrder.OverrideForTests = true;
            Item dropped = NewItem(0x40000001, Plain), plank = NewItem(0x40000002, Plank);

            Assert.Equal(new GameObject[] { plank, dropped }, Place(new[] { dropped, plank }));
            Assert.Equal(dropped.PriorityZ, plank.PriorityZ);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void The_Item_Dropped_Last_Still_Lies_On_Top(bool on)
        {
            StableTieOrder.OverrideForTests = on;
            Item a = NewItem(0x40000001, Plain), b = NewItem(0x40000002, Plain);

            Assert.Equal(new GameObject[] { b, a }, Place(new[] { b, a }));
            Assert.Equal(new GameObject[] { a, b }, Place(new[] { b }));
        }

        [Fact]
        public void Map_Statics_Stay_Under_Items_Of_Their_Priority()
        {
            StableTieOrder.OverrideForTests = true;
            Item boards = NewItem(0x40000001, Boards), symbol = NewItem(0x40000002, Symbol), dropped = NewItem(0x40000003, Plain, 14);
            var ground = new Static(_world) { Graphic = Symbol, Z = 15 };

            // also when the map piece is read again after the items arrived
            Assert.Equal(new GameObject[] { ground, boards, symbol, dropped }, Place(new GameObject[] { dropped, symbol, boards, ground }));
        }

        [Fact]
        public void Switching_While_Items_Lie_There_Keeps_The_Index_Sound()
        {
            StableTieOrder.OverrideForTests = false;
            Item symbol = NewItem(0x40000001, Symbol), boards = NewItem(0x40000002, Boards), dropped = NewItem(0x40000003, Plain, 14);
            Place(new[] { symbol, boards, dropped });

            StableTieOrder.OverrideForTests = true;
            Assert.Equal(new GameObject[] { boards, symbol, dropped }, Place(new[] { dropped, symbol, boards }));

            StableTieOrder.OverrideForTests = false;
            symbol.RemoveFromTile();
            Assert.Equal(2, Walk().Count);
            Assert.False(TileOrder.CheckIndex(_chunk, 0, 0).Failed);
        }
    }
}
