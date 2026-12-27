using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using ClassicUO.Game.UI.Gumps.WorldMapTiles;
using ClassicUO.Graphics;
using ClassicUO.UnitTests.Graphics;
using ClassicUO.UnitTests.TestSupport;
using ClassicUO.Utility.Logging;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.WorldMapTiles
{
    // The store against a fake builder and fake textures. Unless a test says otherwise the workers run on command, on the
    // test's thread (RunWorkers), so what the game thread does "meanwhile" is done from inside the builder.
    [Collection("CachePool")] // one test reads the global log
    public class MapTileStoreTests
    {
        [Fact]
        public void Finished_Tile_Wakes_The_Loop_Once_And_Uploads_Next_Frame()
        {
            using var rig = new Rig();
            rig.Store.Request([Key(3, 4)]);
            rig.Wakes.Should().Be(0);
            rig.Store.HasReady.Should().BeFalse();

            rig.RunWorkers();

            rig.Wakes.Should().Be(1);
            rig.Store.HasReady.Should().BeTrue();
            rig.Store.TryGet(Key(3, 4), out _).Should().BeFalse("textures are written on the game thread");

            rig.Store.UploadReady().Should().Be(1);
            rig.Store.HasReady.Should().BeFalse();
            rig.Store.TryGet(Key(3, 4), out GfxTexture texture).Should().BeTrue();
            rig.Textures.FirstPixel[texture].Should().Be(To565(FakeTiles.Color(Key(3, 4))));

            rig.Store.Request([Key(3, 4)]);
            rig.RunWorkers();
            rig.Store.UploadReady().Should().Be(0);
            rig.Wakes.Should().Be(1);
            rig.Tiles.Built.Should().Equal(Key(3, 4));
            rig.Pool.Outstanding.Should().Be(0);
        }

        [Fact]
        public void At_Most_Two_Uploads_Per_Call()
        {
            using var rig = new Rig();
            MapTileKey[] keys = Row(5);
            rig.Store.Request(keys);
            rig.RunWorkers();

            // finished pictures waiting for the game thread are 1 MB each: the workers stop at four
            rig.Tiles.Built.Should().HaveCount(4);
            rig.Wakes.Should().Be(1, "the loop is awake until the last one is taken");

            rig.Store.UploadReady().Should().Be(2);
            rig.Store.HasReady.Should().BeTrue();
            rig.RunWorkers();
            rig.Store.UploadReady().Should().Be(2);
            rig.Store.UploadReady().Should().Be(1);
            rig.Store.UploadReady().Should().Be(0);
            keys.Should().OnlyContain(k => rig.Has(k));
            rig.Tiles.Built.Should().Equal(keys);
        }

        [Fact]
        public void A_New_Request_Drops_Tiles_Not_Started()
        {
            using var rig = new Rig();
            rig.Store.Request(Row(3));
            rig.Store.Request([Key(9, 9)]);
            rig.RunWorkers();

            rig.Tiles.Built.Should().Equal(Key(9, 9));
        }

        [Fact]
        public void Tile_From_The_Old_Facet_Is_Dropped_After_Reset()
        {
            using var rig = new Rig();
            rig.Store.Request([Key(0, 0), Key(1, 0)]);
            FakeTiles old = rig.Tiles;
            old.During = _ =>
            {
                old.During = null;
                rig.Store.Reset(1, true);
                old.Closed.Should().BeFalse("a worker still uses it");
            };
            rig.RunWorkers();

            old.Built.Should().Equal(Key(0, 0));
            old.Closed.Should().BeTrue();
            rig.Wakes.Should().Be(0);
            rig.Store.UploadReady().Should().Be(0);
            rig.Pool.Outstanding.Should().Be(0);
            rig.Tiles.Facet.Should().Be(1);
            rig.Tiles.Gargoyle.Should().BeTrue();

            var key = new MapTileKey(1, 0, 0, 0, true);
            rig.Store.Request([key]);
            rig.RunWorkers();
            rig.Store.UploadReady();
            rig.Has(key).Should().BeTrue();
            rig.Has(Key(0, 0)).Should().BeFalse();
        }

        [Fact]
        public void Reset_Drops_Finished_Tiles_And_Keeps_Their_Textures_For_The_Next_Facet()
        {
            using var rig = new Rig();
            rig.Store.Request(Row(3));
            rig.RunWorkers();
            rig.Store.UploadReady().Should().Be(2);
            rig.Store.Reset(1, false);

            rig.Pool.Outstanding.Should().Be(0);
            rig.Store.HasReady.Should().BeFalse();
            rig.Has(Key(0, 0)).Should().BeFalse();
            rig.Textures.Released.Should().Be(0);

            rig.Store.Request([Key(0, 0) with { Facet = 1 }, Key(1, 0) with { Facet = 1 }]);
            rig.RunWorkers();
            rig.Store.UploadReady().Should().Be(2);
            rig.Textures.Created.Should().Be(2);
        }

        [Fact]
        public void Dispose_While_Building_Drops_The_Result_And_Returns_Its_Buffers()
        {
            using var rig = new Rig();
            rig.Store.Request(Row(3));
            rig.RunWorkers();
            rig.Store.UploadReady();
            rig.Store.Request([Key(7, 7)]);
            rig.Tiles.During = _ => rig.Store.Dispose();
            rig.RunWorkers();

            rig.Tiles.Closed.Should().BeTrue();
            rig.Pool.Outstanding.Should().Be(0);
            rig.Textures.Released.Should().Be(rig.Textures.Created).And.Be(2);
            rig.Wakes.Should().Be(1, "nothing wakes the loop for a closed map");
            rig.Store.UploadReady().Should().Be(0);
            rig.Store.TryGet(Key(0, 0), out _).Should().BeFalse();
            rig.Store.Request(Row(2));
            rig.RunWorkers();
            rig.Tiles.Built.Should().HaveCount(4);
        }

        // One worker inside a coarse tile, the other inside a 1:1 tile and first to look for more work: the state while a view
        // loads. The second worker runs inside the first one's build.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Closing_While_One_Worker_Is_On_A_Coarse_Tile_Leaves_The_Other_Nothing(bool dispose)
        {
            using var rig = new Rig();
            MapTileKey coarse = new(0, 3, 0, 0, false);
            FakeTiles old = rig.Tiles;
            var order = new List<int>();
            old.During = key =>
            {
                order.Add(key.Level);

                if (key.Level == 3)
                {
                    rig.RunWorkers();
                    order.Add(-3);
                }
                else if (dispose)
                {
                    rig.Store.Dispose();
                }
                else
                {
                    rig.Store.Reset(1, true);
                }
            };
            string log = Logged(() =>
            {
                rig.Store.Request([coarse, Key(0, 0), Key(1, 0)], default, 3);
                rig.RunWorkers();
            });

            order.Should().Equal([3, 0, -3], "the second worker ends inside the first one's build");
            log.Should().NotContain("world map");
            old.Closed.Should().BeTrue();
            old.UsedAfterClose.Should().BeFalse();
            rig.Pool.Outstanding.Should().Be(0);

            if (!dispose)
            {
                // both workers are free again
                MapTileKey[] next = [coarse with { Facet = 1, Gargoyle = true }, .. Row(3).Select(k => k with { Facet = 1, Gargoyle = true })];
                int inside = 0, most = 0;
                rig.Tiles.During = _ =>
                {
                    most = Math.Max(most, ++inside);
                    rig.RunWorkers();
                    inside--;
                };
                rig.Show(next);
                next.Should().OnlyContain(k => rig.Has(k));
                most.Should().Be(2);
            }
        }

        [Fact]
        public void A_Worker_That_Fails_Outside_A_Build_Stops_Is_Logged_Once_And_Is_Started_Again()
        {
            var started = new Queue<IThreadPoolWorkItem>();
            var pool = new TrackingPool();
            var textures = new FakeTextures(true);
            using var store = new MapTileStore(new FakeBuilder(_ => { }), textures, () => throw new InvalidOperationException("no wake"), 8 << 19, pool, started.Enqueue);
            store.Reset(0, false);
            MapTileKey[] keys = Row(6);
            int runs = 0;
            string log = Logged(() =>
            {
                store.Request(keys);

                do
                {
                    while (started.TryDequeue(out IThreadPoolWorkItem worker))
                    {
                        worker.Execute();
                        (++runs).Should().BeLessThan(50);
                    }
                } while (store.UploadReady() != 0);
            });

            log.Split('\n').Count(l => l.Contains("no wake")).Should().Be(1);
            keys.All(k => store.TryGet(k, out GfxTexture _)).Should().BeTrue();
            store.Dispose();
            pool.Outstanding.Should().Be(0);
            pool.BadReturns.Should().Be(0);
        }

        [Fact]
        public void Over_The_Cap_The_Least_Recently_Used_Hidden_Tile_Goes()
        {
            using var rig = new Rig(capTiles: 3);
            rig.Show(Key(0, 0));
            rig.Show(Key(1, 0));
            rig.Show(Key(2, 0));
            rig.Show(Key(0, 0)); // seen again: (1, 0) is now the oldest
            rig.Show(Key(3, 0), Key(0, 0));

            rig.Has(Key(1, 0)).Should().BeFalse();
            rig.Has(Key(0, 0)).Should().BeTrue();
            rig.Has(Key(2, 0)).Should().BeTrue();
            rig.Has(Key(3, 0)).Should().BeTrue();
            rig.Textures.Created.Should().Be(3, "the dropped tile's texture is reused");
            rig.Textures.Released.Should().Be(0);

            rig.Tiles.Built.Clear();
            rig.Show(Key(1, 0));
            rig.Tiles.Built.Should().Equal(Key(1, 0));
        }

        [Fact]
        public void More_Wanted_Tiles_Than_The_Cap_Keep_The_First_Ones()
        {
            using var rig = new Rig(capTiles: 2);
            rig.Show(Row(5));

            rig.Has(Key(0, 0)).Should().BeTrue();
            rig.Has(Key(1, 0)).Should().BeTrue();
            rig.Tiles.Built.Should().HaveCount(2);
            rig.Textures.Created.Should().Be(2);
        }

        [Fact]
        public void Visible_Tiles_Over_The_Cap_Fall_Back_To_The_Next_Coarser_Level()
        {
            using var rig = new Rig();
            // 0.75 is the worst zoom of level 0
            MapView view = View(new Point(3840, 2160), new Point(3500, 2000), 0.75f, true) with { FacetSize = new Point(200000, 200000), Center = new Point(100000, 100000) };
            MapTileView.Count(view, 0).Should().BeGreaterThan(64);
            rig.Store.FitLevel(view, 0).Should().Be(1);

            MapView small = view with { Area = new Rectangle(4, 4, 1000, 800) };
            rig.Store.FitLevel(small, 0).Should().Be(0);

            // Along a pan the count crosses the cap; the level must not go back and forth.
            var levels = new List<int>();
            bool under = false, over = false;

            for (int width = 2400; width < 3800 && !(under && over); width += 8)
            {
                under = over = false;
                levels.Clear();

                for (int step = 0; step < 64; step++)
                {
                    MapView moved = view with { Area = new Rectangle(4, 4, width, 1600), Center = new Point(100000 + step * 16, 100000) };
                    bool fits = MapTileView.Count(moved, 0) + MapTileView.Count(moved, 3) <= 64;
                    under |= fits;
                    over |= !fits;
                    levels.Add(rig.Store.FitLevel(moved, 0));
                }
            }

            (under && over).Should().BeTrue("the pan crosses the cap");
            levels.Zip(levels.Skip(1)).Count(p => p.First != p.Second).Should().BeLessThanOrEqualTo(1);
            levels.Last().Should().Be(1);
        }

        // One pool thread that takes work in the order it was queued: the least a machine can have.
        [Theory]
        [InlineData(0, 1)]
        [InlineData(3, 6)] // a coarse tile takes many builds, one region each
        public void Other_Queued_Work_Gets_A_Turn_Between_Two_Builds(int level, int steps)
        {
            using var rig = new Rig();
            var order = new List<string>();
            rig.Tiles.Steps = steps;
            rig.Tiles.During = _ =>
            {
                if (order.Count == 0)
                {
                    rig.Queue(() => order.Add("other"));
                }

                order.Add("build");
            };
            rig.Store.Request(Row(steps == 1 ? 4 : 1).Select(k => k with { Level = (sbyte)level }).ToArray());
            rig.RunWorkers();

            order.Count(o => o == "build").Should().BeGreaterThanOrEqualTo(4);
            order.IndexOf("other").Should().BeInRange(1, 2, "each worker was queued before it at most once");
        }

        // It never covers the coarser tile underneath. A view that stands still asks for the same tiles in every frame, and
        // that must not build it over and over: only a changed request tries again.
        [Fact]
        public void A_Tile_That_Cannot_Be_Built_Stays_Away_Until_A_Changed_Request()
        {
            using var rig = new Rig();
            MapTileKey under = Key(0, 0) with { Level = 3 }, broken = Key(5, 6);
            bool failing = true;
            rig.Tiles.During = key =>
            {
                if (failing && key == broken)
                {
                    throw new InvalidDataException("broken region");
                }
            };
            int Tries() => rig.Tiles.Built.Count(k => k == broken);

            string log = Logged(() =>
            {
                for (int frame = 0; frame < 20; frame++)
                {
                    rig.Show(under, broken);
                }

                Tries().Should().Be(1);
                rig.Has(broken).Should().BeFalse("black would hide the tile underneath");
                rig.Has(under).Should().BeTrue();

                for (int frame = 0; frame < 20; frame++)
                {
                    rig.Show(under, broken, Key(6, 6));
                }

                Tries().Should().Be(2);
            });

            log.Split('\n').Count(l => l.Contains("broken region")).Should().Be(1);
            rig.Pool.Outstanding.Should().Be(0);

            failing = false;
            rig.Show(under, broken);
            rig.Has(broken).Should().BeTrue();
            Tries().Should().Be(3);
        }

        [Fact]
        public void A_Coarse_Tile_That_Fails_Halfway_Keeps_Its_Picture_And_Goes_On_Later()
        {
            using var rig = new Rig();
            MapTileKey key = Key(0, 0) with { Level = 3 };
            rig.Tiles.Steps = 4;
            rig.Tiles.During = _ =>
            {
                if (rig.Tiles.Built.Count == 3)
                {
                    throw new InvalidDataException("broken region");
                }
            };
            Logged(() => rig.Show(key));

            rig.Has(key).Should().BeTrue("its first picture is right");
            rig.Textures.Writes.Should().Be(1);
            rig.Tiles.Built.Should().HaveCount(3);

            rig.Show(key, Key(1, 0));
            rig.Tiles.Shown.Take(4).Should().Equal([0, 1, 2, 2], "the failed build left no note of a picture");
            rig.Tiles.Built.Count(k => k == key).Should().Be(4);
            rig.Pool.Outstanding.Should().Be(0);
        }

        [Fact]
        public void A_Failed_Tile_On_Screen_Does_Not_Keep_The_Second_Worker_Off_The_Coarse_Ones()
        {
            using var rig = new Rig();
            MapTileKey left = Key(0, 0) with { Level = 3 }, right = left with { X = 1 };
            int inside = 0, most = 0;
            rig.Tiles.During = key =>
            {
                if (key.Level == 0)
                {
                    throw new InvalidDataException("broken region");
                }

                most = Math.Max(most, ++inside);
                rig.RunWorkers();
                inside--;
            };
            Logged(() => rig.Show(left, right, Key(0, 0)));

            most.Should().Be(2);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void A_Tile_Without_A_Texture_Is_Tried_Again_After_A_Changed_Request(bool create)
        {
            using var rig = new Rig();
            MapTileKey under = Key(0, 0) with { Level = 3 }, tile = Key(5, 6);
            rig.Show(under);
            (create ? ref rig.Textures.FailCreate : ref rig.Textures.FailWrite) = true;

            string log = Logged(() =>
            {
                for (int frame = 0; frame < 20; frame++)
                {
                    rig.Show(under, tile);
                }
            });

            rig.Has(tile).Should().BeFalse();
            rig.Has(under).Should().BeTrue();
            rig.Textures.Failures.Should().Be(1, "not in every frame");
            rig.Tiles.Built.Count(k => k == tile).Should().Be(1);
            log.Split('\n').Count(l => l.Contains("could not be uploaded")).Should().Be(1);

            rig.Textures.FailCreate = rig.Textures.FailWrite = false;
            rig.Show(under, tile, Key(6, 6));
            rig.Has(tile).Should().BeTrue();
            rig.Pool.Outstanding.Should().Be(0);
            rig.Store.Dispose();
            rig.Textures.Released.Should().Be(rig.Textures.Created);
        }

        // Each step of it would bring another picture to fail with.
        [Fact]
        public void A_Coarse_Tile_Without_A_Texture_Is_Not_Built_On()
        {
            using var rig = new Rig();
            MapTileKey key = Key(0, 0) with { Level = 3 };
            rig.Tiles.Steps = 50;
            rig.Tiles.During = _ => rig.Store.UploadReady();
            rig.Textures.FailWrite = true;
            Logged(() => rig.Show(key));

            rig.Textures.Failures.Should().Be(1);
            rig.Tiles.Built.Should().HaveCount(2, "the build that ran meanwhile was the last");

            rig.Textures.FailWrite = false;
            rig.Show(key, Key(1, 0));
            rig.Has(key).Should().BeTrue();
            rig.Tiles.Built.Count(k => k == key).Should().Be(50);
            rig.Pool.Outstanding.Should().Be(0);
        }

        [Fact]
        public void Coarse_Tile_Shows_Pictures_While_It_Is_Built()
        {
            using var rig = new Rig();
            MapTileKey key = Key(0, 0) with { Level = 3 };
            rig.Tiles.Steps = 5;
            rig.Store.Request([key]);
            rig.RunWorkers();

            // the worker went on to the end; the last picture replaced the first one, which was never uploaded
            rig.Tiles.Built.Should().HaveCount(5);
            rig.Tiles.PicturesAsked.Should().Be(1);
            rig.Wakes.Should().Be(1);
            rig.Store.UploadReady().Should().Be(1);
            rig.Pool.Outstanding.Should().Be(0);

            // taken during the next step, which was started without a picture: every other step shows one, all in one texture
            MapTileKey second = key with { X = 1 };
            rig.Tiles.Built.Clear();
            rig.Tiles.During = _ => rig.Store.UploadReady();
            rig.Store.Request([second]);
            rig.RunWorkers();
            rig.Store.UploadReady();
            rig.Textures.Created.Should().Be(2);
            rig.Textures.Writes.Should().Be(1 + 3);
            rig.Pool.Outstanding.Should().Be(0);
        }

        // The builder gives a picture only when it has something new, so it must know when the last one never got on screen.
        [Fact]
        public void A_Lost_Picture_Is_Asked_For_Again()
        {
            using var rig = new Rig();
            MapTileKey key = Key(0, 0) with { Level = 3 };
            rig.Tiles.Steps = 4;
            rig.Tiles.During = _ =>
            {
                rig.Tiles.During = null;
                rig.Store.Request([]); // off screen while its first picture is built
            };
            rig.Store.Request([key]);
            rig.RunWorkers();
            rig.Store.UploadReady().Should().Be(0, "half a picture that nobody sees");
            rig.Tiles.Shown.Should().Equal(0);

            rig.Store.Request([key]);
            rig.RunWorkers();
            rig.Tiles.Shown.Should().Equal(0, 0, 2, 3);
        }

        [Fact]
        public void Without_16_Bit_Textures_The_Pixels_Stay_Whole_And_Half_As_Many_Fit()
        {
            using var rig = new Rig(capTiles: 4, is16Bit: false);
            rig.Show(Row(4));

            rig.Textures.Created.Should().Be(2);
            rig.Store.TryGet(Key(0, 0), out GfxTexture texture).Should().BeTrue();
            rig.Textures.FirstPixel[texture].Should().Be(FakeTiles.Color(Key(0, 0)));
        }

        [Fact]
        public void Conversion_To_565_Rounds_To_Nearest()
        {
            var pixels = new uint[256];

            for (uint v = 0; v < 256; v++)
            {
                pixels[v] = 0xFF000000u | v << 16 | (255 - v) << 8 | v;
            }

            MapTileStore.ToBgr565(pixels);
            ReadOnlySpan<ushort> packed = System.Runtime.InteropServices.MemoryMarshal.Cast<uint, ushort>(pixels);

            for (int v = 0; v < 256; v++)
            {
                int five = (int)Math.Round(v * 31 / 255.0), six = (int)Math.Round((255 - v) * 63 / 255.0);
                packed[v].Should().Be((ushort)(five << 11 | six << 5 | five), $"value {v}");
            }
        }

        [Fact]
        public void Steady_State_Allocates_Nothing()
        {
            using var rig = new Rig();
            var keys = new MapTileKey[64];
            MapView view = View(new Point(1000, 800), new Point(1495, 1629), 1f, true);
            Point center = view.Center;

            void Frame()
            {
                MapView now = view with { Center = center };
                int level = rig.Store.FitLevel(now, 0);
                int count = MapTileView.Collect(now, level, keys.AsSpan(0, MapTileView.Count(now, level)));
                rig.Store.Request(keys.AsSpan(0, count), now.Center);
                rig.Store.UploadReady();

                for (int i = 0; i < count; i++)
                {
                    rig.Store.TryGet(keys[i], out _);
                }
            }

            for (int i = 0; i < 40; i++)
            {
                Frame();
                rig.RunWorkers();
            }

            AllocationAssert.Zero(Frame, operationsPerBatch: 50);

            // Panning over tiles that come and go: entries, textures and pixel buffers are reused.
            int step = 0;
            AllocationAssert.Zero(() =>
            {
                center = new Point(1495 + step++ % 200 * 32, 1629);
                Frame();
            }, perCallSetup: rig.RunWorkers, operationsPerBatch: 400);
        }

        // Real workers: whatever the interleaving, buffers come back once and nothing is used after it was closed.
        [Fact]
        public void Reset_And_Dispose_Race_Two_Workers()
        {
            var pool = new TrackingPool();
            var opened = new List<FakeTiles>();
            var random = new Random(4);
            long end = Stopwatch.GetTimestamp() + 2 * Stopwatch.Frequency;
            int rounds = 0, uploads = 0;

            string log = Logged(() =>
            {
                // two seconds, and on a slow machine as long as it takes to have raced at all
                while (Stopwatch.GetTimestamp() is long now && (now < end || ((rounds <= 10 || uploads <= 10) && now < end + 30 * Stopwatch.Frequency)))
                {
                    rounds++;
                    var textures = new FakeTextures(true);
                    var store = new MapTileStore(new FakeBuilder(t => { opened.Add(t); t.Steps = 3; t.Spin = true; }), textures, () => { }, 8 << 19, pool);
                    store.Reset(0, false);
                    var keys = new MapTileKey[6];

                    for (int i = 0, n = random.Next(1, 60); i < n; i++)
                    {
                        for (int k = 0; k < keys.Length; k++)
                        {
                            keys[k] = new MapTileKey(opened[^1].Facet, (sbyte)(random.Next(4) switch { 0 => 0, 1 => 1, 2 => 3, _ => random.Next(-3, 0) }), (short)random.Next(12), 0, opened[^1].Gargoyle);
                        }

                        store.Request(keys, default, random.Next(7), random.Next(1, 9));
                        Thread.SpinWait(random.Next(2000));
                        uploads += store.UploadReady();

                        if (random.Next(6) == 0)
                        {
                            store.Reset(random.Next(3), random.Next(2) == 0);
                        }
                    }

                    store.Dispose();
                    textures.Released.Should().Be(textures.Created);
                }

                SpinWait.SpinUntil(() => pool.Outstanding == 0 && opened.All(t => t.Closed), 5000);
            });

            log.Should().NotContain("a tile worker failed", "the worker loop catches and logs what a test would otherwise see").And.NotContain("could not be built");
            pool.Outstanding.Should().Be(0);
            pool.BadReturns.Should().Be(0);
            opened.Should().OnlyContain(t => t.Closed && !t.UsedAfterClose);
            opened.Max(t => t.MostAtOnce).Should().BeLessThanOrEqualTo(2);
            rounds.Should().BeGreaterThan(10);
            uploads.Should().BeGreaterThan(10);
        }

        internal static string Logged(Action action)
        {
            TextWriter console = Console.Out;
            using var text = new StringWriter();

            try
            {
                Console.SetOut(text);
                Log.Stop();
                Log.Start(LogTypes.All);
                action();
                Log.Flush();

                return text.ToString();
            }
            finally
            {
                Log.Stop();
                Console.SetOut(console);
            }
        }

        private static MapTileKey Key(int x, int y) => new(0, 0, (short)x, (short)y, false);

        private static MapTileKey[] Row(int count) => Enumerable.Range(0, count).Select(x => Key(x, 0)).ToArray();

        private static MapView View(Point size, Point center, float zoom, bool rotated) =>
            new(0, false, new Point(7168, 4096), center, new Rectangle(4, 4, size.X - 8, size.Y - 8), zoom, rotated);

        private static uint To565(uint pixel)
        {
            var one = new[] { pixel, 0u };
            MapTileStore.ToBgr565(one);

            return one[0] & 0xFFFF;
        }

        internal sealed class Rig : IDisposable
        {
            private readonly Queue<IThreadPoolWorkItem> _started = new();
            private FakeTiles _tiles;

            public readonly TrackingPool Pool = new();
            public readonly FakeTextures Textures;
            public readonly MapTileStore Store;
            public int Wakes;

            public FakeTiles Tiles => _tiles;

            public Rig(int capTiles = 64, bool is16Bit = true)
            {
                Textures = new FakeTextures(is16Bit);
                Store = new MapTileStore(new FakeBuilder(t => _tiles = t), Textures, () => Wakes++, (long)capTiles << 19, Pool, _started.Enqueue);
                Store.Reset(0, false);
            }

            /// <summary>Other work for the same pool thread.</summary>
            public void Queue(Action work) => _started.Enqueue(new OtherWork(work));

            private sealed class OtherWork(Action work) : IThreadPoolWorkItem
            {
                public void Execute() => work();
            }

            public void RunWorkers()
            {
                while (_started.TryDequeue(out IThreadPoolWorkItem worker))
                {
                    worker.Execute();
                }
            }

            public void Show(params MapTileKey[] keys)
            {
                Store.Request(keys);

                do
                {
                    RunWorkers();
                } while (Store.UploadReady() != 0);
            }

            public bool Has(MapTileKey key) => Store.TryGet(key, out GfxTexture texture) && texture != null;

            public void Dispose() => Store.Dispose();
        }

        internal sealed class FakeBuilder : IMapTileBuilder
        {
            private readonly Action<FakeTiles> _opened;

            public FakeBuilder(Action<FakeTiles> opened) => _opened = opened;

            public IMapFacetTiles Open(int facet, bool gargoyle)
            {
                var tiles = new FakeTiles { Facet = facet, Gargoyle = gargoyle };
                _opened(tiles);

                return tiles;
            }
        }

        internal sealed class FakeTiles : IMapFacetTiles
        {
            private readonly Dictionary<MapTileKey, int> _done = new();
            private int _inside;

            public int Facet, Steps = 1, PicturesAsked, MostAtOnce;
            public bool Gargoyle, Spin;
            public volatile bool Closed, UsedAfterClose;
            public Action<MapTileKey> During;
            public readonly List<long> Shown = new();
            public readonly List<MapTileKey> Built = new(4096);

            public static uint Color(MapTileKey key) => 0xFF000000u | (uint)(key.X * 9 & 0xFF) << 8 | (uint)(key.Y * 17 & 0xFF);

            public MapTileStep Build(in MapTileKey key, Point center, bool wantPicture, ref long shown, Span<uint> pixels)
            {
                int inside = Interlocked.Increment(ref _inside);
                UsedAfterClose |= Closed;
                int steps;

                lock (_done)
                {
                    MostAtOnce = Math.Max(MostAtOnce, inside);

                    if (Built.Count < Built.Capacity)
                    {
                        Built.Add(key);
                    }

                    _done.TryGetValue(key, out steps);
                    _done[key] = ++steps;
                    PicturesAsked += wantPicture ? 1 : 0;

                    if (Steps > 1 && !Spin)
                    {
                        Shown.Add(shown);
                    }

                    shown = steps;
                }

                try
                {
                    During?.Invoke(key);

                    if (Spin)
                    {
                        Thread.SpinWait(key.X * 100);
                    }

                    pixels[0] = pixels[^1] = Color(key);
                    UsedAfterClose |= Closed;

                    return steps % Steps == 0 ? MapTileStep.Finished : wantPicture ? MapTileStep.Picture : MapTileStep.None;
                }
                finally
                {
                    Interlocked.Decrement(ref _inside);
                }
            }

            public void Expect(ReadOnlySpan<MapTileKey> onScreen) => UsedAfterClose |= Closed;

            public void GiveUp(in MapTileKey key) => UsedAfterClose |= Closed;

            public void Dispose()
            {
                UsedAfterClose |= Closed || Volatile.Read(ref _inside) != 0;
                Closed = true;
            }
        }

        internal sealed class FakeTextures : IMapTileTextures
        {
            public int Created, Released, Writes, Failures;
            public bool FailCreate, FailWrite;
            public readonly Dictionary<GfxTexture, uint> FirstPixel = new();

            public FakeTextures(bool is16Bit) => Is16Bit = is16Bit;

            public bool Is16Bit { get; }

            public GfxTexture Create()
            {
                FailIf(FailCreate);
                Created++;

                return TestTexture.New();
            }

            public void Write(GfxTexture texture, uint[] pixels)
            {
                FailIf(FailWrite);
                Writes++;
                FirstPixel[texture] = Is16Bit ? pixels[0] & 0xFFFF : pixels[0];
            }

            public void Release(GfxTexture texture) => Released++;

            private void FailIf(bool failing)
            {
                if (failing)
                {
                    Failures++;

                    throw new InvalidOperationException("no texture");
                }
            }
        }
    }

    /// <summary>Counts what is out, and returns of arrays that are not.</summary>
    internal sealed class TrackingPool : ArrayPool<uint>
    {
        private readonly HashSet<uint[]> _out = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<int, Stack<uint[]>> _free = new();

        public int BadReturns;

        public int Outstanding
        {
            get
            {
                lock (_out)
                {
                    return _out.Count;
                }
            }
        }

        public long OutstandingLength
        {
            get
            {
                lock (_out)
                {
                    long length = 0;

                    foreach (uint[] array in _out)
                    {
                        length += array.Length;
                    }

                    return length;
                }
            }
        }

        public override uint[] Rent(int minimumLength)
        {
            lock (_out)
            {
                uint[] array = _free.TryGetValue(minimumLength, out Stack<uint[]> free) && free.Count != 0 ? free.Pop() : new uint[minimumLength];
                _out.Add(array);

                return array;
            }
        }

        public override void Return(uint[] array, bool clearArray = false)
        {
            lock (_out)
            {
                if (!_out.Remove(array))
                {
                    BadReturns++;

                    return;
                }

                if (!_free.TryGetValue(array.Length, out Stack<uint[]> free))
                {
                    _free[array.Length] = free = new Stack<uint[]>();
                }

                Array.Fill(array, 0xDEADBEEF); // a use after the return shows
                free.Push(array);
            }
        }
    }
}
