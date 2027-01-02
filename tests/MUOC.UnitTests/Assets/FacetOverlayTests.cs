using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MUOC.Assets;
using MUOC.Game.UI.Gumps;
using MUOC.UnitTests.Buffers;
using MUOC.Utility;
using FluentAssertions;
using Uo.Buffers;
using Uo.Pack;
using Uo.Render;
using Xunit;

namespace MUOC.UnitTests.Assets
{
    // Facet overlays (pack revision 1.7, docs/dev/pack-format.md): an overlay region's inherit marker, wholly inherited
    // regions, an empty block over a base block, the base rules, and the composed lookups of MapLoader, Uo.Render's Region
    // and FacetRegions (incl. the region-edge neighbour a land stretch reads).
    [Collection(nameof(LargeBufferPoolCollection))] // one test counts the buffers out of the pool
    public sealed class FacetOverlayTests : IDisposable
    {
        // three regions wide (64 + 64 + 2 blocks), one high
        private const int BlocksX = 130, BlocksY = 64;
        private readonly string _pack = Path.Combine(Path.GetTempPath(), "cuo-facet-overlay-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_pack))
            {
                Directory.Delete(_pack, true);
            }
        }

        private static FacetInfo Info(int index, int? baseFacet = null, List<int[]> inherited = null) => new FacetInfo
        {
            Index = index, Width = BlocksX * 8, Height = BlocksY * 8, BlocksX = BlocksX, BlocksY = BlocksY, Base = baseFacet, InheritedRegions = inherited
        };

        // a block whose land ids and statics encode (tag, bx, by)
        private static BlockData Block(int tag, int bx, int by, int statics = 1)
        {
            var land = new LandCell[64];

            for (int c = 0; c < 64; c++)
            {
                land[c] = new LandCell { TileId = (ushort)(tag * 1000 + bx), Z = (sbyte)(by - 30) };
            }

            var st = Enumerable.Range(0, statics).Select(i => new StaticCell { Graphic = (ushort)(tag * 100 + i + 1), X = (byte)i, Y = 3, Z = (sbyte)by, Hue = (ushort)bx }).ToArray();

            return new BlockData(land, st);
        }

        private static int Width(int rx) => Math.Min(64, BlocksX - rx * 64);

        private void WriteRegion(int facet, int rx, Func<int, int, BlockData> block, bool compress = true)
        {
            int w = Width(rx);
            var blocks = new BlockData[w * BlocksY];

            for (int by = 0; by < BlocksY; by++)
            {
                for (int bx = 0; bx < w; bx++)
                {
                    blocks[by * w + bx] = block(rx * 64 + bx, by);
                }
            }

            var dir = FacetOverlay.FacetDir(_pack, facet);
            Directory.CreateDirectory(dir);
            var header = new RegionHeader { Facet = (ushort)facet, Rx = (ushort)rx, Ry = 0, BlocksW = (ushort)w, BlocksH = BlocksY };
            RegionFile.Write(PackConst.RegionPath(dir, rx, 0), in header, blocks, compress);
        }

        // Facet 0: every block tag 1. Facet 1 (overlay): region 0 has its own block at (5, 7), an empty block at (6, 7) and
        // its own block at the region's right edge (63, 10); region 1 is wholly inherited (no file); region 2 has its own
        // block at (129, 63). Everything else inherits.
        private static bool Own(int bx, int by) => (bx, by) is (5, 7) or (63, 10) or (129, 63);

        private Manifest BuildPack()
        {
            for (int rx = 0; rx < 3; rx++)
            {
                WriteRegion(0, rx, (bx, by) => Block(1, bx, by));
            }

            WriteRegion(1, 0, (bx, by) => Own(bx, by) ? Block(2, bx, by, 3) : (bx, by) == (6, 7) ? default : BlockData.Inherit);
            WriteRegion(1, 2, (bx, by) => Own(bx, by) ? Block(2, bx, by, 3) : BlockData.Inherit, compress: false);

            var manifest = new Manifest { Facets = [Info(0), Info(1, 0, [[1, 0]])] };
            WriteManifest(manifest);
            FacetFileIo.Write(FacetOverlay.FacetDir(_pack, 0), manifest.Facets[0]);
            FacetFileIo.Write(FacetOverlay.FacetDir(_pack, 1), manifest.Facets[1]);

            return manifest;
        }

        // lists the region files on disk, as the converter's manifest stage does, except those <paramref name="without"/> names
        private void WriteManifest(Manifest manifest, params string[] without)
        {
            manifest.Files.Clear();

            foreach (var path in Directory.EnumerateFiles(Path.Combine(_pack, "map"), "r_*.bin", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(_pack, path).Replace('\\', '/');

                if (!without.Contains(rel))
                {
                    manifest.Files.Add(new ManifestFile { Path = rel, Size = new FileInfo(path).Length, Sha256 = "" });
                }
            }

            ManifestFileIo.Write(Path.Combine(_pack, "manifest.json"), manifest);
        }

        // what facet 1 must read as
        private static BlockData Expected(int bx, int by) => Own(bx, by) ? Block(2, bx, by, 3) : (bx, by) == (6, 7) ? default : Block(1, bx, by);

        private static void ShouldMatch(in BlockData actual, in BlockData expected, string because)
        {
            actual.IsInherited.Should().BeFalse(because);

            if (expected.IsEmpty)
            {
                actual.IsEmpty.Should().BeTrue(because);

                return;
            }

            actual.IsEmpty.Should().BeFalse(because);
            actual.Land.Should().Equal(expected.Land, because);
            actual.Statics.Should().Equal(expected.Statics, because);
        }

        private static readonly (int Bx, int By)[] Probes = [(0, 0), (5, 7), (6, 7), (7, 7), (63, 10), (64, 10), (63, 11), (100, 30), (127, 63), (128, 0), (129, 63)];

        [Fact]
        public void Inherit_Marker_Round_Trips_And_Is_Distinct_From_Empty()
        {
            BuildPack();
            var (header, blocks) = RegionFile.Read(PackConst.RegionPath(FacetOverlay.FacetDir(_pack, 1), 0, 0));
            header.Facet.Should().Be(1);
            blocks[7 * 64 + 0].IsInherited.Should().BeTrue();
            blocks[7 * 64 + 0].IsEmpty.Should().BeTrue("an inherited block has no cells of its own");
            blocks[7 * 64 + 6].IsInherited.Should().BeFalse("offset 0 is an empty block, not inherited");
            blocks[7 * 64 + 6].IsEmpty.Should().BeTrue();
            blocks[7 * 64 + 5].IsEmpty.Should().BeFalse();

            // the raw offset table holds the sentinel
            var logical = RegionFile.Decompress(File.ReadAllBytes(PackConst.RegionPath(FacetOverlay.FacetDir(_pack, 1), 0, 0)));
            int table = StructIo.SizeOf<FileHeader>() + StructIo.SizeOf<RegionHeader>();
            BitConverter.ToUInt32(logical, table).Should().Be(FacetOverlay.InheritOffset);
            BitConverter.ToUInt32(logical, table + (7 * 64 + 6) * 4).Should().Be(0u);
        }

        [Fact]
        public void FacetRegions_Composes_Overlay_Blocks_And_Inherited_Regions()
        {
            var manifest = BuildPack();
            var regions = new FacetRegions(_pack, manifest.Facets);

            for (int rx = 0; rx < 3; rx++)
            {
                var (h, blocks) = regions.Read(1, rx, 0);
                h.Facet.Should().Be(1, "the composed header names the overlay");
                h.BlocksW.Should().Be((ushort)Width(rx));

                for (int by = 0; by < BlocksY; by++)
                {
                    for (int bx = 0; bx < h.BlocksW; bx++)
                    {
                        ShouldMatch(blocks[by * h.BlocksW + bx], Expected(rx * 64 + bx, by), $"block {rx * 64 + bx},{by}");
                    }
                }
            }

            regions.SourcePath(1, 1, 0).Should().Be(PackConst.RegionPath(FacetOverlay.FacetDir(_pack, 0), 1, 0));
            regions.SourcePath(1, 0, 0).Should().Be(PackConst.RegionPath(FacetOverlay.FacetDir(_pack, 1), 0, 0));
        }

        [Fact]
        public void Missing_Overlay_Region_Not_Listed_Is_An_Error_Not_A_Blank()
        {
            var manifest = BuildPack();
            File.Delete(PackConst.RegionPath(FacetOverlay.FacetDir(_pack, 1), 2, 0));
            var regions = new FacetRegions(_pack, manifest.Facets);
            var read = () => regions.Read(1, 2, 0);
            read.Should().Throw<InvalidDataException>().WithMessage("*not listed in inheritedRegions*");

            var fm = OpenMaps();
            var lookup = () => fm.Maps.TryGetBlock(1, 129, 63, out _);
            lookup.Should().Throw<InvalidDataException>().WithMessage("*convert the pack again*");

            var region = new Region();
            FacetOverlay.RegionSource(manifest.Facets[1], FacetOverlay.FacetDir(_pack, 1), FacetOverlay.FacetDir(_pack, 0), 2, 0, out var path, out var basePath);
            var parse = () => region.Parse(path, basePath);
            parse.Should().Throw<InvalidDataException>();
        }

        [Fact]
        public void MapLoader_Refuses_At_Open_An_Overlay_Whose_Region_Files_Are_Not_In_The_Manifest()
        {
            var manifest = BuildPack();
            WriteManifest(manifest, "map/1/r_2_0.bin");
            var open = () => OpenMaps();
            open.Should().Throw<InvalidDataException>().WithMessage("*map/1/r_2_0.bin*convert the pack again*");

            WriteManifest(manifest, "map/0/r_0_0.bin");
            open.Should().Throw<InvalidDataException>().WithMessage("*map/0/r_0_0.bin*base region*convert the pack again");

            WriteManifest(manifest);
            open.Should().NotThrow();
        }

        [Fact]
        public void MapLoader_Reads_An_Out_Of_Range_Block_Offset_As_No_Block()
        {
            WriteRegion(0, 0, (bx, by) => Block(1, bx, by), compress: false);
            var manifest = new Manifest { Facets = [Info(0)] };
            FacetFileIo.Write(FacetOverlay.FacetDir(_pack, 0), manifest.Facets[0]);
            WriteManifest(manifest);
            var path = PackConst.RegionPath(FacetOverlay.FacetDir(_pack, 0), 0, 0);
            var bytes = File.ReadAllBytes(path);
            int table = StructIo.SizeOf<FileHeader>() + StructIo.SizeOf<RegionHeader>();
            BitConverter.GetBytes(0xFFFFFFFFu).CopyTo(bytes, table);
            BitConverter.GetBytes((uint)bytes.Length - 8).CopyTo(bytes, table + 4); // no whole block fits behind it
            File.WriteAllBytes(path, bytes);

            var maps = OpenMaps().Maps;
            maps.TryGetBlock(0, 0, 0, out _).Should().BeFalse();
            maps.GetLandZ(0, 0, 0).Should().Be((sbyte)-125);
            maps.TryGetBlock(0, 1, 0, out _).Should().BeFalse();
            maps.TryGetBlock(0, 2, 0, out _).Should().BeTrue("the next block is intact");
        }

        private static void ReadFacet(string root, int facet)
        {
            var read = typeof(PackSet).GetMethod("ReadFacet", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

            try { read.Invoke(null, [root, facet]); }
            catch (System.Reflection.TargetInvocationException e) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw(); }
        }

        [Fact]
        public void PackSet_ReadFacet_Refuses_A_Bad_Overlay()
        {
            BuildPack();
            ReadFacet(_pack, 1); // a good overlay reads

            File.Delete(PackConst.RegionPath(FacetOverlay.FacetDir(_pack, 1), 2, 0));
            var missing = () => ReadFacet(_pack, 1);
            missing.Should().Throw<InvalidDataException>().WithMessage("*region 2,0 has no file*convert the pack again");

            BuildPack();
            var f1 = Info(1, 0, [[1, 0]]);
            f1.Width += 8;
            f1.BlocksX++;
            FacetFileIo.Write(FacetOverlay.FacetDir(_pack, 1), f1);
            var size = () => ReadFacet(_pack, 1);
            size.Should().Throw<InvalidDataException>().WithMessage("*differs from base facet 0*convert the pack again");
        }

        [Theory]
        [InlineData("self")]
        [InlineData("chain")]
        [InlineData("size")]
        [InlineData("absent")]
        [InlineData("unsorted")]
        [InlineData("range")]
        [InlineData("orphan-list")]
        public void Base_Rules_Are_Refused(string rule)
        {
            var f0 = Info(0);
            var f1 = Info(1, 0);
            var f2 = Info(2);
            var facets = new List<FacetInfo> { f0, f1, f2 };

            switch (rule)
            {
                case "self": f1.Base = 1; break;
                case "chain": f0.Base = 2; break;
                case "size": f1.Width += 8; f1.BlocksX++; break;
                case "absent": f1.Base = 4; break;
                case "unsorted": f1.InheritedRegions = [[1, 0], [0, 0]]; break;
                case "range": f1.InheritedRegions = [[3, 0]]; break;
                case "orphan-list": f2.InheritedRegions = [[0, 0]]; break;
            }

            var validate = () => FacetOverlay.Validate(facets);
            validate.Should().Throw<InvalidDataException>().WithMessage("*convert the pack again*");
        }

        [Fact]
        public void Base_Rules_Accept_Self_Contained_And_Valid_Overlays()
        {
            FacetOverlay.Validate([Info(0), Info(1, 0, [[0, 0], [1, 0], [2, 0]]), Info(2)]);
            FacetOverlay.IsInherited(Info(1, 0, [[0, 0], [2, 0]]), 2, 0).Should().BeTrue();
            FacetOverlay.IsInherited(Info(1, 0, [[0, 0], [2, 0]]), 1, 0).Should().BeFalse();
            FacetOverlay.IsInherited(Info(1, null, null), 0, 0).Should().BeFalse();
            FacetOverlay.SortedRegions([(2, 0), (0, 1), (0, 0), (2, 0)]).Select(p => (p[0], p[1])).Should().Equal((0, 0), (0, 1), (2, 0));
        }

        [Fact]
        public void FacetInfo_Json_Omits_Overlay_Fields_On_Self_Contained_Facets()
        {
            Directory.CreateDirectory(_pack);
            FacetFileIo.Write(_pack, Info(0));
            File.ReadAllText(Path.Combine(_pack, FacetFileIo.FileName)).Should().NotContain("base").And.NotContain("inherited");
            FacetFileIo.Write(_pack, Info(1, 0, [[1, 0]]));
            var back = FacetFileIo.Read(_pack);
            back.Base.Should().Be(0);
            back.InheritedRegions.Should().ContainSingle().Which.Should().Equal(1, 0);
        }

        private UOFileManager OpenMaps()
        {
            var fm = new UOFileManager(ClientVersion.CV_7090, _pack, PackAssets.OpenForTests(_pack));
            fm.Maps.Load();

            return fm;
        }

        [Fact]
        public void MapLoader_Reads_The_Overlay_Composed_Including_Region_Edges()
        {
            BuildPack();
            var fm = OpenMaps();
            var maps = fm.Maps;

            foreach (var (bx, by) in Probes)
            {
                var expected = Expected(bx, by);
                bool found = maps.TryGetBlock(1, bx, by, out var block);
                found.Should().Be(!expected.IsEmpty, $"block {bx},{by}");

                if (found)
                {
                    block.Land.ToArray().Should().Equal(expected.Land, $"block {bx},{by}");
                    block.Statics.ToArray().Should().Equal(expected.Statics, $"block {bx},{by}");
                }

                // land z of the neighbouring block's first cell (x + 8), as the stretch reads across the block edge
                var next = bx + 1 < BlocksX ? Expected(bx + 1, by) : default;
                maps.GetLandZ(1, (bx + 1) * 8, by * 8).Should().Be(next.IsEmpty ? (sbyte)-125 : next.Land[0].Z, $"neighbour of block {bx},{by}");
                maps.GetLandZ(1, bx * 8 + 7, by * 8).Should().Be(expected.IsEmpty ? (sbyte)-125 : expected.Land[7].Z);
                maps.TryGetBlock(0, bx, by, out var baseBlock).Should().BeTrue();
                baseBlock.Land[0].TileId.Should().Be((ushort)(1000 + bx), "the base facet is unchanged");
            }

            // the world map's uncached read composes too
            var region = maps.ReadRegion(1, 0, 0);
            region.TryGetBlock(5, 7, out var own).Should().BeTrue();
            own.Land[0].TileId.Should().Be((ushort)(2000 + 5));
            region.TryGetBlock(6, 7, out _).Should().BeFalse("an empty overlay block blanks the base block");
            region.TryGetBlock(0, 0, out var inherited).Should().BeTrue();
            inherited.Land[0].TileId.Should().Be((ushort)1000);
            maps.ReleaseRegion(region);
        }

        [Fact]
        public void The_World_Map_Image_Gives_Every_Region_Buffer_Back()
        {
            BuildPack();
            var fm = OpenMaps();
            typeof(HuesLoader).GetProperty(nameof(HuesLoader.RadarCol)).SetValue(fm.Hues, Enumerable.Repeat((ushort)0x1234, 0x8000).ToArray());
            var pixels = new uint[(BlocksX * 8 + 2) * (BlocksY * 8 + 2)];
            LargeBufferPool.UseStats before = LargeBufferPool.StatsOf(LargeUse.Region);
            long rents = LargeBufferPool.Rents;

            MUOC.UnitTests.Game.WorldMapTiles.WholeFacetImage.Build(fm.Maps, fm.Hues, 0, false, pixels, new sbyte[pixels.Length]);

            pixels.Count(p => p != 0).Should().Be(BlocksX * 8 * BlocksY * 8, "every cell is drawn");
            (LargeBufferPool.Rents - rents).Should().BeGreaterThanOrEqualTo(2, "the two whole regions are large enough for the pool");
            LargeBufferPool.StatsOf(LargeUse.Region).OutCount.Should().Be(before.OutCount);
        }

        [Fact]
        public void MapLoader_Shares_A_Wholly_Inherited_Region_With_The_Base()
        {
            BuildPack();
            var maps = OpenMaps().Maps;
            int before = maps.SyncLoads;
            maps.TryGetBlock(0, 70, 3, out _).Should().BeTrue();
            maps.TryGetBlock(1, 70, 3, out var block).Should().BeTrue();
            block.Land[0].TileId.Should().Be((ushort)1070);
            (maps.SyncLoads - before).Should().Be(1, "region 1 of the overlay is the base's cached region");
        }

        [Fact]
        public void Render_Region_Parses_The_Overlay_Composed_Including_Region_Edges()
        {
            var manifest = BuildPack();
            string dir1 = FacetOverlay.FacetDir(_pack, 1), dir0 = FacetOverlay.FacetDir(_pack, 0);

            for (int rx = 0; rx < 3; rx++)
            {
                FacetOverlay.RegionSource(manifest.Facets[1], dir1, dir0, rx, 0, out var path, out var basePath);
                var region = new Region { Rx = rx };
                region.Parse(path, basePath);
                region.BlocksW.Should().Be(Width(rx));

                foreach (var (bx, by) in Probes.Where(p => p.Bx / 64 == rx))
                {
                    var expected = Expected(bx, by);
                    uint offset = region.BlockOffset(bx - rx * 64, by);
                    (offset == 0).Should().Be(expected.IsEmpty, $"block {bx},{by}");

                    if (offset != 0)
                    {
                        region.Land(offset).ToArray().Should().Equal(expected.Land, $"block {bx},{by}");
                        region.Statics(offset).ToArray().Should().Equal(expected.Statics, $"block {bx},{by}");
                    }
                }

                region.ReleaseData();
            }
        }

        [Fact]
        public void ComposeInto_Rejects_A_Base_Of_Another_Size()
        {
            BuildPack();
            var overlay = RegionFile.Decompress(File.ReadAllBytes(PackConst.RegionPath(FacetOverlay.FacetDir(_pack, 1), 0, 0)));
            var other = RegionFile.Decompress(File.ReadAllBytes(PackConst.RegionPath(FacetOverlay.FacetDir(_pack, 0), 2, 0)));
            byte[] dest = null;
            var compose = () => FacetOverlay.ComposeInto(overlay, other, ref dest);
            compose.Should().Throw<InvalidDataException>();
        }
    }
}
