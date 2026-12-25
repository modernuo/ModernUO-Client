using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using ClassicUO.Assets;
using ClassicUO.Utility;
using FluentAssertions;
using Uo.Pack;
using Xunit;
using Outcome = ClassicUO.Assets.ArtLayoutCache.Outcome;

namespace ClassicUO.UnitTests.Assets
{
    // art_layout_cache (ArtLayoutCache): built in the background, used from the next start on, retired when damaged, safe
    // with several clients and packs, and the pack itself is never written.
    public sealed class ArtLayoutCacheTests : IDisposable
    {
        private const int Side = 128, Mips = 2, G = PackConst.Gutter;
        private readonly string _tmp = Path.Combine(Path.GetTempPath(), "cuo-art-layout-" + Guid.NewGuid().ToString("N"));
        private readonly List<IDisposable> _dispose = new List<IDisposable>();

        private string Root => Path.Combine(_tmp, "cache");

        public ArtLayoutCacheTests() => Directory.CreateDirectory(_tmp);

        public void Dispose()
        {
            foreach (var d in Enumerable.Reverse(_dispose))
            {
                d.Dispose();
                (d as ArtLayoutCache)?.Wait(); // on a busy machine it still holds files after Dispose
            }

            Directory.Delete(_tmp, true);
        }

        // Even ids first, then the odd ones on later pages, as a pack that was updated in place
        private string MakePack(string name, int sprites = 300, bool stray = true)
        {
            string root = Path.Combine(_tmp, name), art = Path.Combine(root, "art");
            Directory.CreateDirectory(art);
            var table = new SpriteEntry[sprites];
            var ids = Enumerable.Range(0, sprites);
            var pages = new List<(SkylinePacker Packer, ushort[] Texels)>();

            foreach (int id in stray ? ids.OrderBy(i => i % 2).ThenBy(i => i) : ids)
            {
                int w = 12 + id % 5, h = 10 + id % 7, x = 0, y = 0;

                if (pages.Count == 0 || !pages[^1].Packer.TryInsert(w + 2 * G, h + 2 * G, out x, out y))
                {
                    pages.Add((new SkylinePacker(Side, Side), new ushort[AtlasPage.ChainBytes(Side, Mips, PixelFormat.B5G5R5A1) / 2]));
                    pages[^1].Packer.TryInsert(w + 2 * G, h + 2 * G, out x, out y).Should().BeTrue();
                }

                for (int cy = 0; cy < h + 2 * G; cy++)
                {
                    for (int cx = 0; cx < w + 2 * G; cx++)
                    {
                        int sx = Math.Clamp(cx - G, 0, w - 1), sy = Math.Clamp(cy - G, 0, h - 1);
                        pages[^1].Texels[(y + cy) * Side + x + cx] = (ushort)(0x8000 | ((id * 331 + sy * 37 + sx * 5) & 0x7FFF));
                    }
                }

                table[id] = new SpriteEntry
                {
                    Page = (ushort)(pages.Count - 1), X = (ushort)(x + G), Y = (ushort)(y + G), W = (ushort)w, H = (ushort)h,
                    OrigW = (ushort)w, OrigH = (ushort)h
                };
            }

            for (int p = 0; p < pages.Count; p++)
            {
                AtlasPage.Write(PackConst.PagePath(art, p), Side, Mips, PixelFormat.B5G5R5A1, MemoryMarshal.AsBytes(pages[p].Texels.AsSpan()), FileKind.ChunkedZstd);
            }

            SpriteTable.Write(Path.Combine(art, "sprites.bin"), table);
            WriteManifest(root, name);

            return root;
        }

        private static void WriteManifest(string root, string note) => ManifestFileIo.Write(Path.Combine(root, "manifest.json"), new Manifest
        {
            Files = Directory.GetFiles(Path.Combine(root, "art")).Select(f => new ManifestFile
            {
                Path = "art/" + Path.GetFileName(f), Size = new FileInfo(f).Length,
                Sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)))
            }).Append(new ManifestFile { Path = note }).ToList()
        });

        private UOFileManager LoadArt(PackAssets pack)
        {
            var files = new UOFileManager(ClientVersion.CV_7090, "", pack);
            files.Arts.Load();

            return files;
        }

        private static uint[][] GetAll(ArtLoader arts) => Enumerable.Range(0, arts.Count).Select(i => arts.GetArt((uint)i, null).Pixels.ToArray()).ToArray();

        private static bool Same(uint[][] a, uint[][] b) => a.Length == b.Length && a.Zip(b).All(p => p.First.AsSpan().SequenceEqual(p.Second));

        private (PackAssets Pack, ArtLayoutCache Cache) Start(string root)
        {
            var pack = PackAssets.OpenForTests(root);
            // the client's lowest priority gets no processor time while other test classes keep every core busy
            var cache = new ArtLayoutCache(pack, Root) { PriorityForTests = ThreadPriority.Normal };
            _dispose.Add(pack);
            _dispose.Add(cache);
            cache.Open();

            return (pack, cache);
        }

        private Outcome BuildOnce(string root)
        {
            var (_, cache) = Start(root);
            cache.StartBackgroundWork(TimeSpan.Zero);
            var res = cache.Wait();
            cache.Dispose();

            return res;
        }

        // Until the work has written the file: the limit is only there to end a test that would hang.
        private static void WaitForFile(ArtLayoutCache cache, string path)
        {
            var clock = Stopwatch.StartNew();

            while (!File.Exists(path))
            {
                cache.Result.Should().Be(Outcome.None, "the work goes on until {0} is there", path);
                clock.Elapsed.Should().BeLessThan(TimeSpan.FromMinutes(5));
                Thread.Sleep(1);
            }
        }

        // Dispose waits for the work to stop, but gives up after 2 s so as not to hold up the exit. What the work ended with
        // is known when its thread is done.
        private static Outcome Exit(ArtLayoutCache cache)
        {
            var clock = Stopwatch.StartNew();
            cache.Dispose();
            var (atOnce, took) = (cache.Result, clock.Elapsed);
            var res = cache.Wait();

            if (took < TimeSpan.FromSeconds(1.9))
            {
                atOnce.Should().Be(res, "Dispose returned after {0}, before it may give up", took);
            }

            return res;
        }

        private Outcome CheckedStart(string root)
        {
            var (_, cache) = Start(root);
            cache.StartBackgroundWork(TimeSpan.Zero);

            return cache.Wait();
        }

        private static uint[][] Decode(PackAssets pack) => SpriteTable.Read(Path.Combine(pack.ArtDir, "sprites.bin")).Select(e =>
        {
            var px = new uint[e.OrigW * e.OrigH];
            PackSprites.DecodeColor(pack.Art, in e, px);

            return px;
        }).ToArray();

        private static Dictionary<string, (long, DateTime, string)> Snapshot(string dir) => new DirectoryInfo(dir)
            .EnumerateFiles("*", SearchOption.AllDirectories)
            .ToDictionary(f => f.FullName, f => (f.Length, f.LastWriteTimeUtc, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f.FullName)))));

        private string LayoutFolder => Directory.GetDirectories(Root).Single();

        [Fact]
        public void The_first_start_builds_and_the_next_one_reads_the_same_sprites_from_the_layout()
        {
            string root = MakePack("p");
            var before = Snapshot(root);
            var (pack, cache) = Start(root);
            cache.StartBackgroundWork(TimeSpan.Zero);
            cache.Wait().Should().Be(Outcome.Built);
            pack.ArtDir.Should().Be(Path.Combine(root, "art"), "a running client keeps its layout");
            var expected = Decode(pack);

            var (next, second) = Start(root);
            next.ArtDir.Should().Be(second.Folder);
            second.StartBackgroundWork(TimeSpan.Zero);
            second.Wait().Should().Be(Outcome.InUse);
            Decode(next).Should().BeEquivalentTo(expected, o => o.WithStrictOrdering());
            ArtLayout.Strays(SpriteTable.Read(Path.Combine(next.ArtDir, "sprites.bin"))).Should().Be(0);
            Snapshot(root).Should().BeEquivalentTo(before, "the pack is only read");
        }

        [Fact]
        public void A_pack_in_id_order_gets_no_layout_and_no_folder()
        {
            BuildOnce(MakePack("p", stray: false)).Should().Be(Outcome.NotNeeded);
            Directory.Exists(Root).Should().BeFalse();
        }

        [Fact]
        public void Another_pack_does_not_use_the_layout()
        {
            BuildOnce(MakePack("a")).Should().Be(Outcome.Built);
            string b = MakePack("b");
            Start(b).Pack.ArtDir.Should().Be(Path.Combine(b, "art"));
        }

        [Theory]
        [InlineData("sprites.bin")]
        [InlineData("page_0000.bin")]
        [InlineData("layout.txt")]
        public void A_short_or_missing_file_means_the_pack_is_used_and_the_layout_is_built_again(string file)
        {
            string root = MakePack("p");
            BuildOnce(root);
            string path = Path.Combine(LayoutFolder, file);
            File.WriteAllBytes(path, File.ReadAllBytes(path)[..^5]);

            var (pack, cache) = Start(root);
            pack.ArtDir.Should().Be(Path.Combine(root, "art"));
            cache.StartBackgroundWork(TimeSpan.Zero);
            cache.Wait().Should().Be(Outcome.Built);
            Start(root).Pack.ArtDir.Should().Be(cache.Folder);
        }

        [Fact]
        public void A_changed_byte_is_found_in_the_background_and_the_next_start_uses_the_pack()
        {
            string root = MakePack("p");
            BuildOnce(root);
            string page = PackConst.PagePath(LayoutFolder, 1);
            var bytes = File.ReadAllBytes(page);
            bytes[^9] ^= 0x40;
            File.WriteAllBytes(page, bytes);

            var (pack, cache) = Start(root);
            var arts = LoadArt(pack).Arts;
            cache.StartBackgroundWork(TimeSpan.Zero);
            cache.Wait().Should().Be(Outcome.Damaged);
            Same(GetAll(arts), GetAll(LoadArt(PackAssets.OpenForTests(root)).Arts)).Should().BeTrue("sprites come from the pack at once");
            cache.Dispose();
            Start(root).Pack.ArtDir.Should().Be(Path.Combine(root, "art"));
        }

        [Fact]
        public void The_art_loader_reads_the_layout_and_falls_back_to_the_pack_when_its_files_go_away()
        {
            string root = MakePack("p");
            var expected = GetAll(LoadArt(PackAssets.OpenForTests(root)).Arts);
            BuildOnce(root);
            var (pack, cache) = Start(root);
            var arts = LoadArt(pack).Arts;
            arts.PackSpriteEntries.Should().Equal(SpriteTable.Read(Path.Combine(cache.Folder, "sprites.bin")));
            Same(GetAll(arts), expected).Should().BeTrue();
            pack.ArtLayoutDamaged.Should().BeFalse();

            pack.Art.Clear();
            foreach (string page in Directory.GetFiles(cache.Folder, "page_*.bin"))
            {
                File.Delete(page);
            }

            Same(GetAll(arts), expected).Should().BeTrue("the pack has them all");
            pack.ArtLayoutDamaged.Should().BeTrue();

            arts.LeaveBrokenLayout();
            pack.ArtDir.Should().Be(Path.Combine(root, "art"));
            arts.PackSpriteEntries.Should().Equal(SpriteTable.Read(Path.Combine(root, "art", "sprites.bin")), "a Gpu world made now names the pack's pages");
            Same(GetAll(arts), expected).Should().BeTrue();
        }

        [Fact]
        public void A_Gpu_world_leaves_a_layout_that_misses_a_page_and_keeps_a_whole_one()
        {
            string root = MakePack("p");
            BuildOnce(root);
            var (pack, cache) = Start(root);
            var arts = LoadArt(pack).Arts;
            arts.LeaveBrokenLayout();
            pack.ArtDir.Should().Be(cache.Folder);
            Uo.Render.PackSet.PageFiles(pack.ArtDir).Should().OnlyContain(f => f.StartsWith(cache.Folder)).And.HaveCountGreaterThan(3);

            File.Delete(PackConst.PagePath(cache.Folder, 2));
            arts.LeaveBrokenLayout();
            pack.ArtDir.Should().Be(Path.Combine(root, "art"));
        }

        [Fact]
        public void Art_that_is_not_what_the_manifest_lists_gives_no_layout()
        {
            string root = MakePack("p");
            string page = PackConst.PagePath(Path.Combine(root, "art"), 1);
            var good = File.ReadAllBytes(page);
            using (var s = AtlasPage.OpenChain(page, out var h)) // another picture in a sound page: it decodes without an error
            {
                var chain = new byte[h.DataBytes];
                s.ReadExactly(chain);
                chain[5000] ^= 4;
                s.Dispose();
                AtlasPage.Write(page, Side, Mips, PixelFormat.B5G5R5A1, chain, FileKind.ChunkedZstd);
            }

            BuildOnce(root).Should().Be(Outcome.Failed);
            Start(root).Pack.ArtDir.Should().Be(Path.Combine(root, "art"));
            File.WriteAllBytes(page, good); // repaired
            BuildOnce(root).Should().Be(Outcome.Built);
        }

        [Fact]
        public void A_pack_updated_since_the_client_started_gives_no_layout()
        {
            string root = MakePack("p");
            var (_, cache) = Start(root);
            WriteManifest(root, "next release");
            cache.StartBackgroundWork(TimeSpan.Zero);
            cache.Wait().Should().Be(Outcome.Failed);
            File.Exists(Path.Combine(cache.Folder, ArtLayoutCache.DoneFile)).Should().BeFalse();
        }

        [Fact]
        public void Exiting_in_the_middle_of_a_build_leaves_no_layout()
        {
            string root = MakePack("p", sprites: 6000);
            var (_, cache) = Start(root);
            cache.StartBackgroundWork(TimeSpan.Zero);
            WaitForFile(cache, PackConst.PagePath(cache.Folder, 0));
            Exit(cache).Should().Be(Outcome.Cancelled);
            Start(root).Pack.ArtDir.Should().Be(Path.Combine(root, "art"));
        }

        [Fact]
        public void Only_one_client_builds()
        {
            string root = MakePack("p");
            var clients = Enumerable.Range(0, 4).Select(_ => Start(root).Cache).ToList();
            clients.ForEach(c => c.StartBackgroundWork(TimeSpan.Zero));
            clients.Select(c => c.Wait()).Count(o => o == Outcome.Built).Should().Be(1);
            clients.Select(c => c.Result).Should().OnlyContain(o => o == Outcome.Built || o == Outcome.BusyElsewhere);
            CheckedStart(root).Should().Be(Outcome.InUse);
        }

        [Fact]
        public void A_client_that_exits_leaves_no_layout_behind_and_the_next_one_builds()
        {
            string root = MakePack("p");
            var (_, cache) = Start(root);
            cache.StartBackgroundWork(TimeSpan.FromMinutes(5));
            Exit(cache).Should().Be(Outcome.Cancelled);
            BuildOnce(root).Should().Be(Outcome.Built);
        }

        [Fact]
        public void Leftovers_of_a_crashed_builder_are_replaced()
        {
            string root = MakePack("p");
            var (_, cache) = Start(root);
            Directory.CreateDirectory(cache.Folder);
            string temp = Path.Combine(cache.Folder, ".page_0001.bin.0123.replacing.tmp");
            File.WriteAllText(temp, "x");
            File.WriteAllText(PackConst.PagePath(cache.Folder, 0), "half a page");
            cache.StartBackgroundWork(TimeSpan.Zero);
            cache.Wait().Should().Be(Outcome.Built);
            File.Exists(temp).Should().BeFalse();
            CheckedStart(root).Should().Be(Outcome.InUse);
        }

        [Fact]
        public void A_damaged_pack_gives_no_layout()
        {
            string root = MakePack("p");
            string page = PackConst.PagePath(Path.Combine(root, "art"), 1);
            File.WriteAllBytes(page, File.ReadAllBytes(page)[..^40]);
            BuildOnce(root).Should().Be(Outcome.Failed);
            Start(root).Pack.ArtDir.Should().Be(Path.Combine(root, "art"));
        }

        [Fact]
        public void The_layouts_of_older_packs_go_except_the_last_one_and_those_in_use()
        {
            string[] packs = { MakePack("a"), MakePack("b"), MakePack("c"), MakePack("d") };
            Directory.CreateDirectory(Path.Combine(Root, "keep me"));
            BuildOnce(packs[0]);
            var (_, used) = Start(packs[0]);
            used.StartBackgroundWork(TimeSpan.Zero);
            used.Wait().Should().Be(Outcome.InUse);

            foreach (string p in packs.Skip(1))
            {
                Thread.Sleep(20); // the last use is a file time
                BuildOnce(p);
            }

            // d is the current pack, c the last one before it, a is in use; b is gone
            Directory.GetDirectories(Root).Length.Should().Be(4);
            Start(packs[1]).Pack.ArtDir.Should().Be(Path.Combine(packs[1], "art"));
            Decode(Start(packs[0]).Pack).Length.Should().Be(300);
        }

#if CUO_DEVTOOLS
        [Fact]
        public void The_checker_reports_a_layout_that_differs()
        {
            string root = MakePack("p");
            BuildOnce(root);
            var (pack, _) = Start(root);
            var check = new ArtLayoutCheck(pack);
            var table = SpriteTable.Read(Path.Combine(pack.ArtDir, "sprites.bin"));
            var px = Decode(pack);

            for (uint i = 0; i < table.Length; i++)
            {
                check.Compare(i, in table[i], px[i]);
            }

            (check.Checked, check.Mismatches).Should().Be((table.Length, 0));
            px[7][3] ^= 1;
            check.Compare(7, in table[7], px[7]);
            check.Mismatches.Should().Be(1);
        }
#endif
    }
}
