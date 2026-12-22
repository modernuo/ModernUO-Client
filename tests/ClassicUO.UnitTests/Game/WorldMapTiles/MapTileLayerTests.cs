using System;
using System.Collections.Generic;
using System.Linq;
using ClassicUO.Game.UI.Gumps.WorldMapTiles;
using ClassicUO.UnitTests.TestSupport;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.WorldMapTiles
{
    // What the world map gump does with its tiles, without the gump: the store is real, its builder and textures are fakes and
    // the workers run on command. A frame is Choose (Draw), the workers, Update.
    [Collection("CachePool")]
    public class MapTileLayerTests
    {
        private readonly Xunit.Abstractions.ITestOutputHelper _output;

        public MapTileLayerTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

        private const float WorstZoom = 0.75f; // of the 1:1 level

        private static readonly Point Felucca = new(7168, 4096);
        private static readonly Point Small = new(1000, 800), Large = new(2560, 1440);

        [Theory]
        [InlineData(1f, false, true), InlineData(1f, true, true), InlineData(0.75f, false, true), InlineData(0.75f, true, true)]
        [InlineData(0.5f, true, true), InlineData(0.25f, false, true), InlineData(0.75f, false, false), InlineData(0.75f, true, false)]
        [InlineData(2f, true, true), InlineData(8f, false, true), InlineData(4f, true, false)]
        public void Dragging_Across_Felucca_And_Back_Never_Shows_Empty_Ground(float zoom, bool rotated, bool is16Bit)
        {
            using var rig = new Layer(is16Bit, ground: true);
            var view = (Size: Small, Zoom: zoom, Rotated: rotated);
            rig.Settle(new Point(400, 2000), view);
            int empty = 0, pending = 0;

            foreach (int x in Enumerable.Range(0, 21).Concat(Enumerable.Range(0, 21).Reverse()))
            {
                // 300 cells a frame: faster than two uploads a frame can follow
                rig.Layers.Choose(new Point(400 + x * 300, 2000), Area(view.Size), zoom, rotated, out _);

                foreach (MapTileKey key in rig.Layers.Over)
                {
                    if (!rig.Has(key))
                    {
                        pending++;
                        int up = 3 - key.Level;
                        empty += rig.Has(key with { Level = 3, X = (short)(key.X >> up), Y = (short)(key.Y >> up) }) ? 0 : 1;
                    }
                }

                rig.Store.RunWorkers();
                rig.Update();
            }

            empty.Should().Be(0);

            if (zoom >= WorstZoom)
            {
                pending.Should().BeGreaterThan(0, "the drag outruns the uploads, or the test shows nothing");
            }
        }

        // The part of them that is off screen is what a pan needs next.
        [Theory, InlineData(true), InlineData(false)]
        public void All_Coarse_Tiles_Stay_Loaded_However_Many_Are_On_Screen(bool is16Bit)
        {
            foreach (Point size in new[] { Small, new Point(1920, 1080), Large })
            {
                using var rig = new Layer(is16Bit);

                foreach (int x in new[] { 1500, 1700, 1900, 5500 })
                {
                    rig.Settle(new Point(x, 2000), (size, WorstZoom, true));
                    rig.Has(new MapTileKey(0, 3, 0, 0, false)).Should().BeTrue($"{size} at {x}");
                    rig.Has(new MapTileKey(0, 3, 1, 0, false)).Should().BeTrue($"{size} at {x}");
                }
            }
        }

        [Theory]
        [InlineData(1000, 800, 1f, 32), InlineData(1000, 800, 0.75f, 32), InlineData(1000, 800, 0.125f, 32), InlineData(1000, 800, 8f, 32)]
        [InlineData(2560, 1440, 1f, 64), InlineData(2560, 1440, 0.75f, 64), InlineData(400, 400, 1f, 32)]
        [InlineData(1000, 800, 2f, 32), InlineData(1000, 800, 4f, 32), InlineData(2560, 1440, 2f, 64), InlineData(2560, 1440, 8f, 64)]
        public void Textures_Stay_Under_The_Limit_Of_The_Window(int width, int height, float zoom, int most)
        {
            using var rig = new Layer(ground: true);

            foreach (bool rotated in new[] { false, true })
            {
                rig.Drag((new Point(width, height), zoom, rotated));
                _output.WriteLine($"{width} x {height} at {zoom}, turned {rotated}: {rig.Textures} textures, {rig.Textures * 0.5} MB");
                rig.Textures.Should().BeLessThanOrEqualTo(most, "tiles of 512 KB");
            }
        }

        // world_map_ground_textures

        [Theory, InlineData(1.5f, 0), InlineData(2f, -1), InlineData(4f, -2), InlineData(6f, -3), InlineData(8f, -3)]
        public void Detail_Levels_Only_With_Ground_Textures(float zoom, int level)
        {
            foreach (bool ground in new[] { false, true })
            {
                using var rig = new Layer(ground: ground);
                rig.Settle(new Point(2300, 1800), (Small, zoom, false));
                rig.Layers.Over.ToArray().Should().OnlyContain(k => k.Level == (ground ? level : 0));
                rig.Layers.Between.Length.Should().Be(ground && level < 0 ? MapTileView.Count(View(Small, zoom), 0) : 0);
                rig.Store.Tiles.Built.Min(k => k.Level).Should().Be((sbyte)(ground ? level : 0));
            }
        }

        [Fact]
        public void One_To_One_Tiles_Show_Until_The_Detail_Tiles_Are_There()
        {
            using var rig = new Layer(ground: true);
            var center = new Point(2300, 1800);
            rig.Settle(center, (Small, 1f, false));
            int uploads = rig.Store.Textures.Writes;

            rig.Layers.Choose(center, Area(Small), 4f, false, out _);
            rig.Layers.Between.Length.Should().BeGreaterThan(0);
            rig.Layers.Between.ToArray().Should().OnlyContain(k => k.Level == 0 && rig.Has(k), "they were on screen at 1:1");
            rig.Layers.Over.ToArray().Should().NotContain(k => rig.Has(k));

            rig.Store.RunWorkers();
            rig.Update();
            rig.Layers.Over.ToArray().Count(k => rig.Has(k)).Should().Be(2, "both uploads of the frame");
            (rig.Store.Textures.Writes - uploads).Should().Be(2);
        }

        [Fact]
        public void Detail_Views_Build_What_Is_On_Screen_First_And_The_Ring_Last()
        {
            using var rig = new Layer(ground: true);
            rig.Settle(new Point(2300, 1800), (Small, 8f, false));
            List<MapTileKey> built = rig.Store.Tiles.Built;
            int between = rig.Layers.Between.Length, over = rig.Layers.Over.Length;

            built[0].Should().Be(new MapTileKey(0, 3, 0, 0, false));
            built.Skip(1).Take(between).Should().BeEquivalentTo(rig.Layers.Between.ToArray());
            built.Skip(1 + between).Take(over).Should().BeEquivalentTo(rig.Layers.Over.ToArray());
            built[1 + between + over].Should().Be(new MapTileKey(0, 3, 1, 0, false));
            built.Skip(2 + between + over).Should().NotBeEmpty().And.OnlyContain(k => k.Level == -3);
        }

        [Fact]
        public void Detail_Tiles_That_Do_Not_Fit_Fall_Back_To_The_Next_Coarser_Level()
        {
            int coarser = 0;

            foreach (float zoom in new[] { 2f, 4f, 6f, 8f })
            {
                // 32 tiles of 1 MB, two of them the coarsest
                using var rig = new Layer(is16Bit: false, ground: true);
                rig.Settle(new Point(2300, 1800), (Large, zoom, true));
                int level = MapTileView.LevelFor(zoom, true);

                while (MapTileView.Count(View(Large, zoom, true), level) + 2 > 32)
                {
                    level++;
                    coarser++;
                }

                rig.Layers.Over.ToArray().Should().OnlyContain(k => k.Level == level && rig.Has(k), $"zoom {zoom}");
                rig.Textures.Should().BeLessThanOrEqualTo(32);
            }

            coarser.Should().BeGreaterThan(0, "or the test shows nothing");
        }

        [Fact]
        public void Tiles_Under_The_Detail_Never_Take_Its_Room()
        {
            foreach (Point size in new[] { Small, new Point(1920, 1080), Large })
            foreach (float zoom in new[] { 2f, 4f, 6f, 8f })
            foreach (bool rotated in new[] { false, true })
            {
                using var rig = new Layer(ground: true);

                for (int step = 0; step < 12; step++)
                {
                    rig.Settle(new Point(2500 + step * 37, 1700 + step * 23), (size, zoom, rotated));
                    rig.Layers.Over[0].Level.Should().Be((sbyte)MapTileView.LevelFor(zoom, true), $"{size} at {zoom}");
                    rig.Layers.Over.ToArray().Concat(rig.Layers.Under.ToArray()).Should().OnlyContain(k => rig.Has(k));
                }
            }
        }

        [Fact]
        public void Textures_Go_When_The_Window_Shrinks_Or_The_Zoom_Changes()
        {
            using var rig = new Layer();
            rig.Drag((Large, WorstZoom, true));
            int large = rig.Textures;
            large.Should().BeGreaterThan(32);

            rig.Settle(new Point(3000, 2000), (Small, WorstZoom, true));
            int small = rig.Textures;
            small.Should().BeLessThanOrEqualTo(32);

            rig.Settle(new Point(3000, 2000), (Small, 8f, true));
            rig.Textures.Should().BeLessThan(small);
        }

        [Fact]
        public void Asks_For_The_Coarse_Tiles_First_And_The_Ring_Last()
        {
            using var rig = new Layer();
            var view = (Size: Small, Zoom: 1f, Rotated: false);
            rig.Settle(new Point(2300, 1800), view);
            List<MapTileKey> built = rig.Store.Tiles.Built;
            int visible = rig.Layers.Over.Length;

            built[0].Should().Be(new MapTileKey(0, 3, 0, 0, false));
            built.Skip(1).Take(visible).Should().BeEquivalentTo(rig.Layers.Over.ToArray());
            built[visible + 1].Should().Be(new MapTileKey(0, 3, 1, 0, false), "the facet's other coarse tile");
            MapTileKey[] ring = built.Skip(visible + 2).ToArray();

            // the tiles beside the ones on screen, no others
            var around = new HashSet<MapTileKey>();

            foreach (MapTileKey key in rig.Layers.Over)
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                around.Add(key with { X = (short)(key.X + dx), Y = (short)(key.Y + dy) });
            }

            around.ExceptWith(rig.Layers.Over.ToArray());
            ring.Should().BeEquivalentTo(around);
        }

        [Fact]
        public void The_Ring_Neither_Coarsens_The_View_Nor_Takes_Its_Room()
        {
            foreach (Point size in new[] { Small, new Point(1920, 1080), Large })
            foreach (float zoom in new[] { 0.25f, 0.5f, 0.75f, 1f, 1.5f, 8f })
            foreach (bool rotated in new[] { false, true })
            {
                using var rig = new Layer();

                for (int step = 0; step < 12; step++)
                {
                    rig.Settle(new Point(2500 + step * 97, 1700 + step * 61), (size, zoom, rotated));
                    rig.Layers.Over[0].Level.Should().Be((sbyte)MapTileView.LevelFor(zoom, false), $"{size} at {zoom}");
                    rig.Layers.Over.ToArray().Concat(rig.Layers.Under.ToArray()).Should().OnlyContain(k => rig.Has(k));
                }
            }
        }

        [Fact]
        public void Tiles_On_Screen_Overtake_Waiting_Ring_Tiles()
        {
            using var rig = new Layer();
            var view = (Size: Small, Zoom: 1f, Rotated: false);
            var center = new Point(2300, 1800);

            // stop as soon as only ring tiles are left: some wait for their upload
            do
            {
                rig.Layers.Choose(center, Area(view.Size), view.Zoom, view.Rotated, out _);
                rig.Store.RunWorkers();
                rig.Update();
            } while (!rig.Layers.Over.ToArray().All(k => rig.Has(k)));

            rig.Store.RunWorkers();
            rig.Layers.HasReady.Should().BeTrue();

            rig.Layers.Choose(new Point(4600, 2900), Area(view.Size), view.Zoom, view.Rotated, out _);
            int before = rig.Layers.Over.ToArray().Concat(rig.Layers.Under.ToArray()).Count(k => rig.Has(k));
            rig.Store.RunWorkers();
            rig.Update();

            rig.Layers.Over.ToArray().Concat(rig.Layers.Under.ToArray()).Count(k => rig.Has(k)).Should().Be(before + 2, "both uploads of the frame");
        }

#if CUO_DEVTOOLS
        // map wait of the session driver
        [Fact]
        public void State_Tells_When_The_First_The_Visible_And_All_Tiles_Are_There()
        {
            using var layer = new Layer();
            layer.Layers.State().Visible.Should().BeFalse("nothing is asked for yet");
            layer.Layers.Choose(new Point(4000, 1629), new Rectangle(4, 4, 1000, 800), 1f, false, out _);
            MapDrawState state = layer.Layers.State();
            (state.First || state.Visible || state.All).Should().BeFalse();

            bool first = false, visible = false;
            int draw = 0;

            for (; draw < 1000 && !state.All; draw++)
            {
                layer.Store.RunWorkers();
                layer.Layers.Update(false, draw, false);
                state = layer.Layers.State();
                (state.First || !first).Should().BeTrue();
                (state.Visible || !visible).Should().BeTrue();
                (state.First || !state.Visible).Should().BeTrue();
                (state.Visible || !state.All).Should().BeTrue();
                first = state.First;
                visible = state.Visible;
            }

            state.All.Should().BeTrue();
            layer.Layers.HasReady.Should().BeFalse();
            state.TextureBytes.Should().Be(state.Tiles * 512L * 512 * 2);
            state.OtherBytes.Should().Be(0, "the fake builder keeps nothing and no buffer is out");
        }
#endif

        // Two coarse tiles on screen, none of the view's: one worker fills in the coarse ones, the other builds the view's from
        // the centre, and only then joins it.
        [Fact]
        public void One_Worker_At_Most_On_Coarse_Tiles_While_Tiles_On_Screen_Are_Missing()
        {
            using var rig = new Layer();
            var started = new List<MapTileKey>();
            rig.Store.Tiles.During = key =>
            {
                started.Add(key);

                if (started.Count == 1)
                {
                    rig.Store.RunWorkers(); // the second worker, while the first is in its tile
                }

                rig.Update(); // makes room for the next picture
            };
            rig.Layers.Choose(new Point(4000, 1629), Area(Small), 1f, false, out _);
            rig.Store.RunWorkers();

            MapTileKey[] coarse = rig.Layers.Under.ToArray(), view = rig.Layers.Over.ToArray();
            coarse.Should().HaveCount(2);
            view.Length.Should().BeGreaterThan(3);
            started.Take(2 + view.Length).Should().Equal(view.Prepend(coarse[0]).Append(coarse[1]));
        }

        [Fact]
        public void Both_Workers_Build_Coarse_Tiles_When_The_View_Is_Coarse()
        {
            using var rig = new Layer();
            var started = new List<MapTileKey>();
            rig.Store.Tiles.During = key =>
            {
                started.Add(key);

                if (started.Count == 1)
                {
                    rig.Store.RunWorkers();
                    started.Should().HaveCount(2, "the second worker does not wait for the first");
                }
            };
            rig.Layers.Choose(new Point(4000, 1629), Area(Small), 0.125f, false, out _);
            rig.Store.RunWorkers();

            started.Should().Equal(rig.Layers.Over.ToArray()).And.HaveCount(2);
        }

        [Fact]
        public void Uploads_Once_Per_Draw_And_Keeps_The_Loop_Awake_Only_For_That()
        {
            using var rig = new Layer();
            rig.Layers.Choose(new Point(2300, 1800), Area(Small), 1f, false, out _);
            rig.Layers.Waiting(1, false).Should().BeFalse();
            rig.Store.RunWorkers();

            rig.Layers.Waiting(1, false).Should().BeTrue();
            rig.Layers.Waiting(1, true).Should().BeFalse("the device is lost");
            rig.Layers.Update(false, 1, true).Should().BeFalse();
            rig.Layers.Update(false, 1, false).Should().BeTrue();
            rig.Store.Textures.Writes.Should().Be(2);

            // minimised: no draw comes, however many Updates do
            rig.Store.RunWorkers();
            rig.Layers.HasReady.Should().BeTrue();
            rig.Layers.Update(false, 1, false).Should().BeFalse();
            rig.Store.Textures.Writes.Should().Be(2);
            rig.Layers.Waiting(1, false).Should().BeFalse("only a draw lets the next upload happen");

            rig.Layers.Waiting(2, false).Should().BeTrue();
            rig.Layers.Update(false, 2, false).Should().BeTrue();
            rig.Store.Textures.Writes.Should().Be(4);
        }

        [Fact]
        public void A_Race_Change_Starts_Over()
        {
            using var rig = new Layer();
            rig.Settle(new Point(2300, 1800), (Small, 1f, false));
            FakeTilesOf(rig).Gargoyle.Should().BeFalse();

            rig.Layers.Update(true, 1000, false).Should().BeTrue("the next frame asks for the new tiles");
            rig.Layers.Gargoyle.Should().BeTrue();
            FakeTilesOf(rig).Gargoyle.Should().BeTrue();
            rig.Layers.Update(true, 1001, false).Should().BeFalse();
            rig.Layers.Choose(new Point(2300, 1800), Area(Small), 1f, false, out _);
            rig.Layers.Over.ToArray().Should().OnlyContain(k => k.Gargoyle && !rig.Has(k));
        }

        [Fact]
        public void Drawn_State_Changes_With_Every_Upload_And_The_Race()
        {
            using var rig = new Layer();
            rig.Layers.Choose(new Point(2300, 1800), Area(Small), 1f, false, out _);
            rig.Store.RunWorkers();
            int state = rig.Layers.DrawnState;
            rig.Update();
            rig.Layers.DrawnState.Should().NotBe(state);
            state = rig.Layers.DrawnState;
            rig.Layers.Show(0, Felucca, true);
            rig.Layers.DrawnState.Should().NotBe(state);
        }

        [Fact]
        public void A_Missing_Facet_Shows_Nothing()
        {
            using var rig = new Layer();
            rig.Layers.Show(1, Point.Zero, false);
            rig.Layers.Choose(new Point(10, 10), Area(Small), 1f, false, out _).Should().BeFalse();
        }

        [Theory, InlineData(1f), InlineData(4f)]
        public void Steady_And_Panning_Frames_Allocate_Nothing(float zoom)
        {
            using var rig = new Layer(ground: true);
            var view = (Size: Small, Zoom: zoom, Rotated: true);
            rig.Drag(view);
            rig.Settle(new Point(1500, 1700), view);
            int step = 0;
            var center = new Point(1500, 1700);

            void Frame()
            {
                rig.Layers.Choose(center, Area(view.Size), view.Zoom, view.Rotated, out _);
                rig.Update();
            }

            AllocationAssert.Zero(Frame, operationsPerBatch: 50);
            AllocationAssert.Zero(() =>
            {
                center = new Point(1500 + step++ % 100 * 32, 1700);
                Frame();
            }, perCallSetup: rig.Store.RunWorkers, operationsPerBatch: 400);
        }

        private static MapTileStoreTests.FakeTiles FakeTilesOf(Layer rig) => rig.Store.Tiles;

        private static MapView View(Point size, float zoom, bool rotated = false) =>
            new(0, false, Felucca, new Point(2300, 1800), Area(size), zoom, rotated);

        private static Rectangle Area(Point size) => new(4, 4, size.X - 8, size.Y - 8);

        private sealed class Layer : IDisposable
        {
            private int _draw;
            public readonly MapTileStoreTests.Rig Store;
            public readonly MapTileLayer Layers;

            public Layer(bool is16Bit = true, bool ground = false)
            {
                Store = new MapTileStoreTests.Rig(is16Bit: is16Bit);
                Layers = new MapTileLayer(Store.Store, ground);
                Layers.Show(0, Felucca, false);
            }

            public int Textures => Store.Textures.Created - Store.Textures.Released;

            public bool Has(MapTileKey key) => Store.Has(key);

            public void Update() => Layers.Update(Layers.Gargoyle, ++_draw, false);

            public void Settle(Point center, (Point Size, float Zoom, bool Rotated) view)
            {
                int writes;

                do
                {
                    writes = Store.Textures.Writes;
                    Layers.Choose(center, Area(view.Size), view.Zoom, view.Rotated, out _);
                    Store.RunWorkers();
                    Update();
                } while (Store.Textures.Writes != writes);
            }

            public void Drag((Point Size, float Zoom, bool Rotated) view)
            {
                for (int x = 0; x <= Felucca.X; x += 256)
                {
                    Settle(new Point(x, 1000), view);
                }

                for (int x = Felucca.X; x >= 0; x -= 256)
                {
                    Settle(new Point(x, 3000), view);
                }
            }

            public void Dispose() => Layers.Dispose();
        }
    }
}
