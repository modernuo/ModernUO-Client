using System;
using System.IO;
using System.Linq;
using System.Reflection;
using ClassicUO.Assets;
using ClassicUO.Game;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Renderer;
using ClassicUO.UnitTests.Assets;
using ClassicUO.UnitTests.Game.UI;
using ClassicUO.UnitTests.Network.Packets;
using FluentAssertions;
using Uo.Buffers;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    // The minimap keeps a blank copy of its gump art (5010 small, 5011 large) and draws the map into the texels that are
    // 0xFF080808. That copy comes from the pack, not from the atlas texture. These tests compare it
    // with the array Gump decodes for the atlas upload. The device counts as lost while the copy is made: tests have no
    // device, and building it must not need one.
    [Collection("SpanBuffersCollection")]
    public sealed class MiniMapArtTests : IDisposable
    {
        private const uint Small = 5010, Large = 5011;
        private const uint MapTexel = 0xFF080808;
        private const ushort TestHue = 3;
        private const ushort Red = 0xFC00; // 1555 texel

        private static readonly FieldInfo _blankField =
            typeof(MiniMapGump).GetField("_blankGumpsPixels", BindingFlags.Static | BindingFlags.NonPublic)!;
        private static readonly FieldInfo _lastMapField =
            typeof(MiniMapGump).GetField("_lastMap", BindingFlags.Instance | BindingFlags.NonPublic)!;

        private readonly GameSeam _seam = new();
        private readonly uint[][] _blank = (uint[][])_blankField.GetValue(null)!;
        private readonly uint[][] _oldBlank;
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "cuo-minimapart-" + Guid.NewGuid().ToString("N"));

        public MiniMapArtTests()
        {
            Directory.CreateDirectory(_dir);
            _oldBlank = (uint[][])_blank.Clone();
            Array.Clear(_blank);
        }

        public void Dispose()
        {
            GpuSuspend.Exit();
            _oldBlank.CopyTo(_blank, 0);
            _seam.Game.UO.FileManager.Gumps.Dispose();
            _seam.Dispose();
            Directory.Delete(_dir, true);
        }

        // a frame of random colours with transparent gaps around the texels the map is drawn into
        private static ushort[] Art(int width, int height, int seed)
        {
            var rng = new Random(seed);
            var texels = new ushort[width * height];

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    bool inner = x >= 8 && y >= 8 && x < width - 8 && y < height - 8;
                    texels[y * width + x] = inner ? (ushort)0x8421 : rng.Next(3) == 0 ? (ushort)0 : (ushort)(0x8000 | rng.Next(0x8000));
                }
            }

            texels[0] = Red;

            return texels;
        }

        private void LoadStore(ushort layout, ushort hue)
        {
            var writer = new RecordStoreWriter((int)Large + 1);

            foreach (var (id, w, h) in new[] { (Small, 70, 50), (Large, 131, 90) })
            {
                byte[] raw = GumpCodec.Encode(layout, Art(w, h, (int)id), w, h);
                int record = writer.Add(raw, (uint)raw.Length, StoreConst.CodecRaw, (ushort)w, (ushort)h, layout);
                writer.Slots[id] = new StoreSlot { Record = (uint)record + 1, Arg = hue };
            }

            string path = Path.Combine(_dir, StoreConst.GumpsFile);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            writer.Write(path, StoreConst.MagicGumps, 0);
            _seam.Game.UO.FileManager.Gumps.LoadStore(path);
        }

        private void LoadHues()
        {
            var groups = new HuesGroup[1];

            for (int e = 0; e < 8; e++)
            {
                for (int c = 0; c < 32; c++)
                {
                    groups[0].Entries[e].ColorTable[c] = (ushort)(((31 - c) << 10) | (e << 5) | c);
                }
            }

            HuesLoader hues = _seam.Game.UO.FileManager.Hues;
            typeof(HuesLoader).GetProperty(nameof(HuesLoader.HuesRange))!.SetValue(hues, groups);
            typeof(HuesLoader).GetProperty(nameof(HuesLoader.HuesCount))!.SetValue(hues, 8);
        }

        // the array Gump uploads to the atlas (UploadDecoded passes it on; the synchronous path makes the same loader call)
        private (uint[] Pixels, int Width, int Height) Uploaded(uint graphic)
        {
            var job = new FirstSightDecoder.Job { Index = graphic };
            _seam.Game.UO.Gumps.DecodeOnWorker(job).Should().BeTrue();
            uint[] pixels = job.Pixels.AsSpan(0, job.Width * job.Height).ToArray();
            BufferPool.ReturnShared(job.Pixels);

            return (pixels, job.Width, job.Height);
        }

        private void CompareWithAtlas(bool large)
        {
            var (expected, width, height) = Uploaded(large ? Large : Small);
            int index = large ? 1 : 0;

            expected.Should().Contain(0u, "the art has transparent texels").And.Contain(MapTexel, "the map is drawn into these");

            GpuSuspend.Enter();
            var gump = new MiniMapGump(new World());
            gump.ToggleSize(large);

            _blank[index].Should().NotBeNull("the blank map is pack data and needs no device");
            _blank[index].AsSpan().SequenceEqual(expected).Should().BeTrue("the blank map is what the atlas holds");
            _blank[index + 2].AsSpan().SequenceEqual(expected).Should().BeTrue("the working copy starts as the blank map");
            _blank[index + 2].Should().NotBeSameAs(_blank[index]);
            gump.Width.Should().Be(width);
            gump.Height.Should().Be(height);
        }

        [Theory]
        [InlineData(false, GumpCodec.LayoutTexels)]
        [InlineData(true, GumpCodec.LayoutTexels)]
        [InlineData(false, GumpCodec.LayoutRle)]
        [InlineData(true, GumpCodec.LayoutRle)]
        public void Blank_Map_Pixels_From_The_Pack_Equal_The_Atlas_Pixels(bool large, ushort layout)
        {
            LoadStore(layout, hue: 0);
            CompareWithAtlas(large);
            // both sides come from the same decode, so the colour order is checked against a fixed value (R in the low byte)
            _blank[large ? 1 : 0][0].Should().Be(0xFF0000FFu);
        }

        // gump.def may replace a gump by another one with a hue; the converter stores the hue with the id
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_Hued_Replacement_Gump_Has_The_Atlas_Pixels(bool large)
        {
            LoadStore(GumpCodec.LayoutTexels, hue: 0);
            uint graphic = large ? Large : Small;
            uint[] plain = _seam.Game.UO.FileManager.Gumps.GetGump(graphic).Pixels.ToArray();
            LoadHues();
            // the map texels keep their colour, so the comparison still sees them
            _seam.Game.UO.FileManager.Hues.HuesRange[0].Entries[TestHue - 1].ColorTable[1] = 0x0421;
            _seam.Game.UO.FileManager.Gumps.PackStore.Slots[graphic].Arg = TestHue;
            _seam.Game.UO.FileManager.Gumps.GetGump(graphic).Pixels.SequenceEqual(plain).Should().BeFalse("the hue applies");

            CompareWithAtlas(large);
        }

        [MiniMapPackTheory]
        [InlineData(false)]
        [InlineData(true)]
        public void The_Installed_Packs_Blank_Map_Equals_The_Atlas_Pixels(bool large)
        {
            _seam.Game.UO.FileManager.Gumps.LoadStore(Path.Combine(TileDrawOracleTests.PackDir(), StoreConst.GumpsFile));
            CompareWithAtlas(large);
        }

        [Fact]
        public void The_Blank_Maps_Are_Built_Once()
        {
            LoadStore(GumpCodec.LayoutTexels, hue: 0);
            GpuSuspend.Enter();
            var gump = new MiniMapGump(new World());
            gump.ToggleSize(false);
            gump.ToggleSize(true);
            uint[][] first = _blank.ToArray();
            first.Should().NotContainNulls();

            gump.ToggleSize(false);
            gump.ToggleSize(true);

            for (int i = 0; i < first.Length; i++)
            {
                _blank[i].Should().BeSameAs(first[i]);
            }
        }

        [Fact]
        public void A_Size_Change_While_The_Device_Is_Lost_Has_The_Map_Drawn_Again_Afterwards()
        {
            LoadStore(GumpCodec.LayoutTexels, hue: 0);
            GpuSuspend.Enter();
            var gump = new MiniMapGump(new World());
            _lastMapField.SetValue(gump, 0);

            gump.ToggleSize(true);

            // Update rewrites the texture through CreateMap when the last map differs; the blank buffers no longer say so
            _lastMapField.GetValue(gump).Should().Be(-1);
        }

        [Fact]
        public void An_Open_Map_Is_Drawn_Again_After_The_Device_Was_Lost()
        {
            GpuSuspend.Enter();
            var gump = new MiniMapGump(new World());
            _lastMapField.SetValue(gump, 0);

            gump.Update();

            _lastMapField.GetValue(gump).Should().Be(-1);
        }

        // the device is live here: a size change threw on the missing texture
        [Fact]
        public void A_Pack_Without_The_Gump_Builds_No_Blank_Map()
        {
            var gump = new MiniMapGump(new World()) { Width = 70, Height = 50 };

            gump.ToggleSize(true);

            _blank.Should().OnlyContain(p => p == null);
            gump.Width.Should().Be(0);
            gump.Height.Should().Be(0);
            gump.Contains(5, 5).Should().BeFalse();
        }

        [Fact]
        public void The_Minimap_Never_Reads_A_Texture_Back()
        {
            var called = typeof(MiniMapGump)
                .GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(m => m.GetMethodBody() != null)
                .SelectMany(MiniMapDrawGuardTests.CalledMethods)
                .ToList();

            called.Should().Contain("GfxDevice.Update", "the scan sees texture calls");
            called.Should().NotContain("GfxDevice.ReadPixels");
            called.Should().NotContain(n => n.StartsWith("Texture2D.", StringComparison.Ordinal));
        }
    }

    /// <summary>Runs when a pack is installed (CUO_TEST_PACK, else the current one).</summary>
    public sealed class MiniMapPackTheoryAttribute : TheoryAttribute
    {
        public MiniMapPackTheoryAttribute()
        {
            if (!File.Exists(Path.Combine(TileDrawOracleTests.PackDir(), StoreConst.GumpsFile)))
            {
                Skip = "no pack with gumps found (CUO_TEST_PACK)";
            }
        }
    }
}
