using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using MUOC.Assets;
using MUOC.Configuration;
using MUOC.Game;
using MUOC.Game.Data;
using MUOC.Game.GameObjects;
using MUOC.Game.Managers;
using MUOC.Game.Map;
using MUOC.Game.UI.Gumps;
using MUOC.Network;
using MUOC.Renderer;
using MUOC.UnitTests.Graphics;
using MUOC.UnitTests.Network.Packets;
using MUOC.UnitTests.TestSupport;
using MUOC.Utility;
using FluentAssertions;
using Uo.Pack;
using Xunit;

namespace MUOC.UnitTests.Game.UI
{
    // A house or boat that loads, goes away or gets its tiles late asks the minimap for a redraw
    // (Gump.RequestUpdateContents); the next Update draws it once, with the player standing still.
    [Collection("SpanBuffersCollection")]
    public sealed class MiniMapRedrawTests : IDisposable
    {
        private const ushort SmallMap = 5010;
        private const int Size = 64;
        private const uint MapTexel = 0xFF080808;
        private const uint Boat = 0x4000_0001;
        private const ushort MultiId = 1, Hull = 0x0042;
        private const ushort HullColor = 0x7C00;
        private const ushort PlayerAt = 64;

        private static readonly uint[][] _blank = (uint[][])typeof(MiniMapGump)
            .GetField("_blankGumpsPixels", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

        private const int MapBlocks = 16;

        private readonly GameSeam _seam = new(mapBlocks: MapBlocks);
        private readonly string _facetDir;
        private readonly uint[][] _oldBlank = (uint[][])_blank.Clone();
        private readonly string _store = Path.Combine(Path.GetTempPath(), $"cuo-minimapredraw-{Guid.NewGuid():N}.bin");
        private readonly World _world = new() { WarmupDone = true };
        private readonly MiniMapGump _gump;
        private readonly uint _oldTicks = Time.Ticks;
        private readonly StaticTiles[] _oldChunkTiles = Chunk.StaticTileData;

        public MiniMapRedrawTests()
        {
            UOFileManager files = _seam.Game.UO.FileManager;

            // the seam's facet has no region file; the minimap skips blocks without land
            _facetDir = FacetOverlay.FacetDir(files.Pack.Root, 0);
            Directory.CreateDirectory(_facetDir);
            var land = new BlockData[MapBlocks * MapBlocks];
            Array.Fill(land, new BlockData(new LandCell[64], Array.Empty<StaticCell>()));
            var header = new RegionHeader { BlocksW = MapBlocks, BlocksH = MapBlocks };
            RegionFile.Write(PackConst.RegionPath(_facetDir, 0, 0), in header, land, false);

            Array.Clear(_blank);
            _blank[0] = new uint[Size * Size];
            Array.Fill(_blank[0], MapTexel);
            _blank[2] = (uint[])_blank[0].Clone();

            var texels = new ushort[Size * Size];
            Array.Fill(texels, (ushort)0x8421);
            byte[] raw = GumpCodec.Encode(GumpCodec.LayoutTexels, texels, Size, Size);
            var writer = new RecordStoreWriter(SmallMap + 1);
            writer.Slots[SmallMap] = new StoreSlot
                { Record = (uint)writer.Add(raw, (uint)raw.Length, StoreConst.CodecRaw, Size, Size, GumpCodec.LayoutTexels) + 1 };
            writer.Write(_store, StoreConst.MagicGumps, 0);
            files.Gumps.LoadStore(_store);

            typeof(GameController).GetProperty(nameof(GameController.Gfx), BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(_seam.Game, new RecordingGfxDevice { Record = false });
            _seam.Game.UO.Gumps.SetResidentForTests(SmallMap, TestTexture.New(Size, Size), Size, Size);

            Chunk.StaticTileData = files.TileData.StaticData;
            // a chunk load asks for its texmaps
            typeof(UltimaOnline).GetProperty(nameof(UltimaOnline.Texmaps))!.SetValue(_seam.Game.UO,
                new MUOC.Renderer.Texmaps.Texmap(files.Texmaps, null));

            var radar = new ushort[0x8000];
            radar[0x4000 + Hull] = HullColor;
            typeof(HuesLoader).GetProperty(nameof(HuesLoader.RadarCol))!.SetValue(files.Hues, radar);

            Set(files.Multis, "_multis", new MultiEntry[] { default, new() { FirstComponent = 0, ComponentCount = 1 } });
            Set(files.Multis, "_components", new MultiComponent[] { new() { Graphic = Hull, Flags = MultiComponentFlags.Visible } });

            _world.CreatePlayer(1, new List<SkillEntry>());
            _world.MapIndex = 0;
            _world.Writer.MoveMobile(_world.Player, PlayerAt, PlayerAt, 0);

            _gump = new MiniMapGump(_world);
            UIManager.Gumps.AddLast(_gump);
        }

        public void Dispose()
        {
            GpuSuspend.Exit();
            Chunk.StaticTileData = _oldChunkTiles;
            Time.Ticks = _oldTicks;
            _oldBlank.CopyTo(_blank, 0);
            _seam.Game.UO.FileManager.Gumps.Dispose();
            _seam.Dispose();
            File.Delete(_store);
        }

        private static void Set(object target, string field, object value) =>
            target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

        // the boat's one component loads 3 tiles east of the player
        private static bool HullDrawn => HullAt(3);

        // a tile this far east of the player is the pixel gx = gy = centre + tiles
        private static bool HullAt(int tiles) =>
            _blank[2][(Size / 2 + tiles) * (Size + 1)] == (HuesHelper.Color16To32(HullColor) | 0xFF00_0000);

        private void LoadBoatChunk() => _world.Map.GetChunk(PlayerAt + 3, PlayerAt);

        private Item LoadBoat(uint serial = Boat) =>
            _world.Writer.UpsertWorldItem(serial, MultiId, 0, 1, PlayerAt + 3, PlayerAt, 0, 0, 0, 0, 2, out _, out _);

        // texture uploads of the next Update
        private int Update()
        {
            int before = TextureUploads.Epoch;
            _gump.Update();

            return TextureUploads.Epoch - before;
        }

        [Fact]
        public void A_Multi_That_Loads_Is_Drawn_Without_A_Step()
        {
            LoadBoatChunk();
            Update().Should().Be(1, "the first Update draws the map");
            HullDrawn.Should().BeFalse();

            LoadBoat();

            Update().Should().Be(1);
            HullDrawn.Should().BeTrue();
        }

        [Fact]
        public void A_Multi_That_Is_Removed_Leaves_The_Map()
        {
            LoadBoatChunk();
            LoadBoat();
            Update();
            HullDrawn.Should().BeTrue();

            PacketPipe.Deliver(_world, SpanBufferMode.New, PipeRead.Max, false, new PacketBuilder(0x1D, false).U32(Boat).Build());

            Update().Should().Be(1);
            HullDrawn.Should().BeFalse();
        }

        [Fact]
        public void A_Multi_That_Leaves_The_Range_Leaves_The_Map()
        {
            LoadBoatChunk();
            LoadBoat();
            Update();
            HullDrawn.Should().BeTrue();
            _world.RangeSize.X = PlayerAt + 60;
            _world.RangeSize.Y = PlayerAt;

            _world.SweepItemBeyond(_world.FindItem(Boat));

            _world.FindItem(Boat).Should().BeNull();
            Update().Should().Be(1);
            HullDrawn.Should().BeFalse();
        }

        // 0xF6: the boat one tile east, with the player on deck or not
        private void Sail(uint serial = Boat, bool playerAboard = false)
        {
            var packet = new PacketBuilder(0xF6, true).U32(serial).U8(3).U8((int)Direction.East).U8((int)Direction.East)
                .U16(PlayerAt + 4).U16(PlayerAt).U16(0).U16(playerAboard ? 1 : 0);

            if (playerAboard)
            {
                packet.U32(_world.Player.Serial).U16(PlayerAt + 1).U16(PlayerAt).U16(0);
            }

            var r = PacketPipe.Deliver(_world, SpanBufferMode.New, PipeRead.Max, false, packet.Build());
            r.Disconnects.Should().Be(0, r.Reason);
            r.Packets.Should().Be(1);
        }

        // smooth movement: a frame between steps, then the one that completes the step
        private void FinishSteps(bool smooth)
        {
            if (!smooth)
            {
                return;
            }

            Time.Ticks += 50;
            _world.BoatMovingManager.Update();
            Update().Should().Be(0, "between steps only the boat's offset moves");
            HullDrawn.Should().BeTrue();

            Time.Ticks += 10_000;
            _world.BoatMovingManager.Update();
        }

        private void StartBoats(bool smooth, int boats = 1)
        {
            ProfileManager.CurrentProfile.UseSmoothBoatMovement = smooth;
            Time.Ticks = 1000;
            LoadBoatChunk();

            for (uint i = 0; i < boats; i++)
            {
                LoadBoat(Boat + i);
            }

            Update();
            HullDrawn.Should().BeTrue();
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void A_Boat_That_Sails_Past_A_Standing_Player_Moves_On_The_Map(bool smooth)
        {
            StartBoats(smooth);

            Sail();
            FinishSteps(smooth);

            Update().Should().Be(1);
            HullAt(3).Should().BeFalse("the boat left");
            HullAt(4).Should().BeTrue();
            _world.BoatMovingManager.Update();
            Update().Should().Be(0, "nothing sails");
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Several_Boats_In_One_Frame_Are_One_Redraw(bool smooth)
        {
            StartBoats(smooth, boats: 5);

            for (uint i = 0; i < 5; i++)
            {
                Sail(Boat + i);
            }

            FinishSteps(smooth);

            Update().Should().Be(1);
            HullAt(3).Should().BeFalse();
            HullAt(4).Should().BeTrue();
            Update().Should().Be(0);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void The_Boat_Under_The_Player_And_His_Own_Move_Are_One_Redraw(bool smooth)
        {
            StartBoats(smooth);

            Sail(playerAboard: true);
            FinishSteps(smooth);

            _world.Player.X.Should().Be(PlayerAt + 1);
            Update().Should().Be(1);
            HullAt(3).Should().BeTrue("the boat and the player moved together");
            Update().Should().Be(0);
        }

        [Fact]
        public void The_Placement_Preview_Is_Not_Drawn_But_The_House_Under_It_Is()
        {
            // GameScene.Update flags the preview's components in the frame that loads them, before the gumps update
            LoadBoatChunk();
            Update();
            LoadPreview(Boat + 1);

            Update().Should().Be(1);
            HullDrawn.Should().BeFalse();

            LoadBoat();
            LoadPreview(Boat + 2); // later in the tile's list than the real one

            Update().Should().Be(1);
            HullDrawn.Should().BeTrue();
        }

        private void LoadPreview(uint serial)
        {
            LoadBoat(serial);
            _world.HouseManager.TryGetHouse(serial, out House preview).Should().BeTrue();
            preview.Components.Should().ContainSingle();
            preview.Components[0].IsHousePreview = true;
        }

        [Fact]
        public void A_Multi_Whose_Chunk_Loads_Later_Is_Drawn_Then()
        {
            LoadBoat();
            Update();
            HullDrawn.Should().BeFalse("its chunk is not loaded: the map holds its components back");

            LoadBoatChunk();

            Update().Should().Be(1);
            HullDrawn.Should().BeTrue();
        }

        [Fact]
        public void Many_Multis_In_One_Frame_Are_One_Redraw_And_Then_None()
        {
            LoadBoatChunk();
            Update();

            for (uint i = 0; i < 20; i++)
            {
                LoadBoat(Boat + i);
            }

            Update().Should().Be(1);
            Update().Should().Be(0);
            Update().Should().Be(0);
        }

        [Fact]
        public void A_Redraw_Asked_For_While_The_Device_Is_Lost_Waits_For_It()
        {
            LoadBoatChunk();
            Update();
            GpuSuspend.Enter();
            LoadBoat();
            Update().Should().Be(0);
            Update().Should().Be(0);

            GpuSuspend.Exit();

            Update().Should().Be(1);
            HullDrawn.Should().BeTrue();
        }

        // the land of the whole map is tile 0
        private void WithWinterLand(Action test)
        {
            const ushort snow = 5;
            var winter = (ushort[])typeof(SeasonManager).GetField("_winterLandTile", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            ushort old = winter[0];
            winter[0] = snow;
            _seam.Game.UO.FileManager.Hues.RadarCol[snow] = HullColor;

            try
            {
                test();
            }
            finally
            {
                winter[0] = old;
            }
        }

        [Fact]
        public void A_New_Season_Is_Drawn_Without_A_Step() => WithWinterLand(() =>
        {
            Update();
            HullAt(3).Should().BeFalse();

            _world.UpdateSeasonGraphics(Season.Winter);

            Update().Should().Be(1);
            HullAt(3).Should().BeTrue("the land shows winter's colour");
            Update().Should().Be(0);

            _world.UpdateSeasonGraphics(Season.Summer);

            Update().Should().Be(1);
            HullAt(3).Should().BeFalse();
        });

        [Fact]
        public void A_Redraw_In_Winter_Allocates_Nothing() => WithWinterLand(() =>
        {
            _world.UpdateSeasonGraphics(Season.Winter);
            Update();

            AllocationAssert.Zero(() =>
            {
                _gump.RequestUpdateContents();
                _gump.Update();
            }, operationsPerBatch: 1);
        });

        [Fact]
        public void A_Redraw_Allocates_Nothing()
        {
            LoadBoatChunk();
            LoadBoat();
            Update();
            int before = TextureUploads.Epoch;

            AllocationAssert.Zero(() =>
            {
                _gump.RequestUpdateContents();
                _gump.Update();
            }, operationsPerBatch: 1);

            TextureUploads.Epoch.Should().BeGreaterThan(before, "the measured updates redraw the map");
        }
    }
}
