using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Assets
{
    public sealed class PackFileCheckTests : IDisposable
    {
        private static readonly Func<PackFileStamp, bool> HashAll = static _ => false;
        private static readonly Func<PackFileStamp, bool> SkipAll = static _ => true;

        private readonly string _dir = Path.Combine(Path.GetTempPath(), $"pack_check_{Guid.NewGuid():N}");
        private readonly string _root;
        private readonly Manifest _manifest = new();
        private readonly List<string> _links = [];

        public PackFileCheckTests()
        {
            _root = Path.Combine(_dir, "pack");
            Directory.CreateDirectory(_root);
        }

        public void Dispose()
        {
            // a junction is removed by itself, so that the clean-up never goes through it
            foreach (string link in _links)
                if (new DirectoryInfo(link) is { Exists: true } folder) folder.Delete();
            try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        }

        private string Full(string relative) => Path.Combine(_root, relative);

        private string Put(string relative, params byte[] bytes)
        {
            string path = Full(relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        /// <summary>A file of the pack: written and listed.</summary>
        private void Add(string relative, params byte[] bytes)
        {
            Put(relative, bytes);
            Name(relative, bytes);
        }

        /// <summary>A manifest entry, with or without a file.</summary>
        private void Name(string path, byte[] bytes) => _manifest.Files.Add(new ManifestFile
        {
            Path = path, Size = bytes.Length, Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)),
        });

        private PackFileReport Run(Func<PackFileStamp, bool> skipHash = null) =>
            PackFileCheck.Run(_root, _manifest, skipHash ?? HashAll, CancellationToken.None);

        private static PackFileReport Differs(int problems, string first) => new(PackFileState.Differ, problems, first);

        private static readonly PackFileReport Matches = new(PackFileState.Match, 0, null);

        [Fact]
        public void The_Files_Of_The_Manifest_Match()
        {
            Add("hues_raw.bin", 1, 2, 3);
            Add("art/page_0000.bin", 4);
            Add("anim/anim.bin");

            Run().Should().Be(Matches);
        }

        [Fact]
        public void The_Same_Size_With_Other_Content_Differs()
        {
            Add("art/page_0000.bin", 1, 2, 3);
            Put("art/page_0000.bin", 1, 2, 4);

            Run().Should().Be(Differs(1, "art/page_0000.bin"));
        }

        [Fact]
        public void Another_Size_Differs_Without_A_Hash()
        {
            Add("anim/anim.bin", 1, 2, 3);
            Put("anim/anim.bin", 1, 2, 3, 4);

            Run(SkipAll).Should().Be(Differs(1, "anim/anim.bin"));
        }

        [Fact]
        public void A_Missing_File_Differs()
        {
            Add("a.bin", 1);
            Add("art/b.bin", 2);
            File.Delete(Full("art/b.bin"));

            Run().Should().Be(Differs(1, "art/b.bin"));
        }

        [Fact]
        public void An_Extra_File_Differs()
        {
            Add("a.bin", 1);
            Put("layerrules.bin", 1);
            Put("art/page_9999.bin", 1);
            Put("loose/x.def", 1);

            Run().Should().Be(Differs(3, "art/page_9999.bin"));
        }

        [WindowsFact]
        public void A_Hidden_Extra_File_Is_Listed()
        {
            File.SetAttributes(Put("loose/x.def", 1), FileAttributes.Hidden | FileAttributes.System);

            PackFileCheck.List(_root).Select(s => s.Path).Should().Equal("loose/x.def");
            File.SetAttributes(Full("loose/x.def"), FileAttributes.Normal);
        }

        [Fact]
        public void Files_That_Are_No_Part_Of_A_Pack_Are_Ignored()
        {
            Add("a.bin", 1);
            Put("manifest.json", 1);
            Put("manifest.sig", 1);
            Put("desktop.ini", 1);
            Put("art/Desktop.ini", 1);
            Put("art/Thumbs.db", 1);
            Put(".DS_Store", 1);
            Put("art/.page_0000.bin.0123.replacing.tmp", 1);

            PackFileCheck.List(_root).Select(s => s.Path).Should().Equal("a.bin");
            Run().Should().Be(Matches);
        }

        [Fact]
        public void A_Signature_Name_In_A_Subfolder_Is_An_Extra_File()
        {
            Put("loose/manifest.sig", 1);

            Run().Should().Be(Differs(1, "loose/manifest.sig"));
        }

        [Fact]
        public void The_Listing_Gives_Sizes_And_Times()
        {
            var time = new DateTime(2026, 1, 2, 3, 4, 6, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(Put("art/a.bin", 1, 2, 3), time);

            PackFileCheck.List(_root).Should().Equal(new PackFileStamp("art/a.bin", 3, time.Ticks));
        }

        // creating a link needs a privilege on Windows
        [LinuxFact]
        public void A_Linked_File_Has_The_Size_Of_Its_Target()
        {
            byte[] bytes = [1, 2, 3, 4, 5];
            File.WriteAllBytes(Path.Combine(_dir, "shared.bin"), bytes);
            File.CreateSymbolicLink(Full("a.bin"), Path.Combine(_dir, "shared.bin"));
            Name("a.bin", bytes);

            PackFileCheck.List(_root).Should().ContainSingle().Which.Size.Should().Be(5);
            Run().Should().Be(Matches);
        }

        [Theory]
        [InlineData("../outside.bin")]
        [InlineData("art/../../outside.bin")]
        [InlineData("/outside.bin")]
        [InlineData("C:/outside.bin")]
        [InlineData("art\\..\\..\\outside.bin")]
        [InlineData("")]
        public void A_Path_That_Leaves_The_Pack_Is_Refused(string path)
        {
            byte[] bytes = [7];
            File.WriteAllBytes(Path.Combine(_dir, "outside.bin"), bytes);
            Name(path, bytes);

            Run().Should().Be(Differs(1, path));
        }

        [Fact]
        public void Letter_Case_Counts_Where_The_File_System_Says_So()
        {
            Put("art/A.bin", 1);
            Name("art/a.bin", [1]);

            Run().Should().Be(OperatingSystem.IsLinux() ? Differs(2, "art/a.bin") : Matches);
        }

        [Theory]
        [InlineData("tiledata.bin", true)]
        [InlineData("art/page_0000.bin", true)]
        [InlineData("tex/texmaps.bin", true)]
        [InlineData("map/0/r_0_0.bin", true)]
        [InlineData("loose/x.def", true)]
        [InlineData("animx/a.bin", true)]
        [InlineData("anim/anim.bin", false)]
        [InlineData("gumps/page_0000.bin", false)]
        [InlineData("text/cliloc.bin", false)]
        [InlineData("audio/sounds.bin", false)]
        public void The_Fairness_Group_Is_All_But_Animations_Gumps_Text_And_Audio(string path, bool always)
        {
            PackFileCheck.AlwaysHashed(path).Should().Be(always);
        }

        [Fact]
        public void Only_Files_Outside_The_Fairness_Group_May_Be_Skipped()
        {
            Add("anim/anim.bin", 1);
            Add("art/a.bin", 1);
            Put("anim/anim.bin", 2);
            var asked = new List<string>();
            Func<PackFileStamp, bool> skip = stamp =>
            {
                asked.Add(stamp.Path);
                return true;
            };

            Run(skip).Should().Be(Matches);
            Put("art/a.bin", 2);
            Run(skip).Should().Be(Differs(1, "art/a.bin"));
            asked.Should().OnlyContain(p => p == "anim/anim.bin");
        }

        [Fact]
        public void Cancelling_Stops_The_Check()
        {
            Add("gumps/a.bin", 1);
            Add("gumps/b.bin", 1);
            using var cancel = new CancellationTokenSource();

            Action run = () => PackFileCheck.Run(_root, _manifest, _ =>
            {
                cancel.Cancel();
                return false;
            }, cancel.Token);

            run.Should().Throw<OperationCanceledException>();
        }

        [Fact]
        public void A_File_That_Vanishes_During_The_Run_Is_Missing()
        {
            Add("gumps/a.bin", 1);

            Run(stamp =>
            {
                File.Delete(Full(stamp.Path));
                return false;
            }).Should().Be(Differs(1, "gumps/a.bin"));
        }

        [Fact]
        public void A_File_Held_Open_For_Writing_Is_Read()
        {
            Add("a.bin", 1);
            using var writer = new FileStream(Full("a.bin"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);

            Run().Should().Be(Matches);
        }

        [Fact]
        public void A_File_Of_Several_Blocks_Is_Hashed_Whole()
        {
            var bytes = new byte[3 * (1 << 20) + 17];
            new Random(5).NextBytes(bytes);
            Add("a.bin", bytes);

            Run().Should().Be(Matches);
            bytes[^1] ^= 1;
            Put("a.bin", bytes);
            Run().Should().Be(Differs(1, "a.bin"));
        }

        [Fact]
        public void A_Missing_Pack_Folder_Differs()
        {
            Add("a.bin", 1);
            Directory.Delete(_root, recursive: true);

            Run().Should().Be(Differs(2, "."));
            Action list = () => PackFileCheck.List(_root);
            list.Should().Throw<IOException>("a part of a listing is not the listing");
        }

        [Fact]
        public void A_Folder_That_Cannot_Be_Listed_Differs()
        {
            Add("a.bin", 1);
            LinkFolder("art", Path.Combine(_dir, "gone"));

            Run().Should().Be(Differs(1, "art"));
        }

        [LinuxFact]
        public void A_Folder_Without_Read_Permission_Differs()
        {
            Add("art/a.bin", 1);
            if (OperatingSystem.IsWindows()) return;
            File.SetUnixFileMode(Full("art"), UnixFileMode.None);
            try { Run().State.Should().Be(PackFileState.Differ); }
            finally { File.SetUnixFileMode(Full("art"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
        }

        [Fact]
        public void A_Manifest_Without_Files_Or_With_An_Empty_Entry_Differs()
        {
            _manifest.Files = null;
            Run().Should().Be(Differs(1, "manifest.json"));

            _manifest.Files = [null];
            Run().Should().Be(Differs(1, "manifest.json"));

            _manifest.Files = [new ManifestFile { Path = null }];
            Run().Should().Be(Differs(1, "manifest.json"));
        }

        [Fact]
        public void A_Folder_Below_The_Depth_Limit_Is_A_Problem()
        {
            string deepest = string.Join('/', Enumerable.Repeat("d", 16));
            Add(deepest + "/a.bin", 1);
            Run().Should().Be(Matches);

            Put(deepest + "/d/extra.bin", 1);

            Run().Should().Be(Differs(1, deepest + "/d"));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        public void A_Link_That_Leads_Back_Is_A_Problem_And_Ends(int links)
        {
            Add("art/a.bin", 1);
            for (int i = 0; i < links; i++) LinkFolder($"art/back{i}", _root);

            PackFileReport report = Run();

            report.Should().Be(Differs(links, "art/back0"));
        }

        [Fact]
        public void Two_Folders_That_Link_To_Each_Other_End()
        {
            Add("a/a.bin", 1);
            Add("b/b.bin", 1);
            LinkFolder("a/x", Full("b"));
            LinkFolder("b/y", Full("a"));

            Run().State.Should().Be(PackFileState.Differ);
        }

        [Fact]
        public void A_Linked_Folder_Is_Followed()
        {
            Directory.CreateDirectory(Path.Combine(_dir, "shared"));
            File.WriteAllBytes(Path.Combine(_dir, "shared", "a.bin"), [1]);
            LinkFolder("art", Path.Combine(_dir, "shared"));
            Name("art/a.bin", [1]);

            Run().Should().Be(Matches);
        }

        [Theory]
        [InlineData("desktop.ini")]
        [InlineData("art/Thumbs.db")]
        [InlineData(".DS_Store")]
        [InlineData("manifest.json")]
        [InlineData("manifest.sig")]
        [InlineData("art/.page_0000.bin.0123.replacing.tmp")]
        public void A_Listed_File_That_Is_No_Part_Of_A_Pack_Is_Ignored(string path)
        {
            Add("a.bin", 1);
            Name(path, [1]);

            Run().Should().Be(Matches);
            Put(path, 2);
            Run().Should().Be(Matches);
        }

        [Fact]
        public void The_Manifest_Name_Follows_The_Signature_Letter_Case_Rule()
        {
            Put("Manifest.json", 1);

            PackOutputFiles.IsNoPartOfAPack("Manifest.json").Should().Be(PackOutputFiles.IsSignature("Manifest.sig"));
            Run().Should().Be(OperatingSystem.IsLinux() ? Differs(1, "Manifest.json") : Matches);
        }

        [WindowsFact]
        public async Task A_File_Can_Be_Replaced_While_It_Is_Hashed()
        {
            var bytes = new byte[64 << 20];
            string path = Put("art/a.bin", bytes);
            Name("art/a.bin", bytes);
            string next = Path.Combine(_dir, "next.bin");

            bool replaced = false;
            for (int attempt = 0; attempt < 20 && !replaced; attempt++)
            {
                File.WriteAllBytes(next, bytes);
                Task<PackFileReport> check = Task.Run(() => Run());
                while (!check.IsCompleted && !replaced)
                {
                    if (!IsOpen(path)) continue;
                    File.Replace(next, path, Path.Combine(_dir, "old.bin"));
                    replaced = true;
                }
                await check;
            }

            replaced.Should().BeTrue("the file was never seen open");

            static bool IsOpen(string file)
            {
                try
                {
                    using var alone = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
                    return false;
                }
                catch (IOException) { return true; }
            }
        }

        /// <summary>A junction on Windows, which needs no privilege; a symbolic link elsewhere.</summary>
        private void LinkFolder(string relative, string target)
        {
            string link = Full(relative);
            Directory.CreateDirectory(Path.GetDirectoryName(link)!);
            if (!OperatingSystem.IsWindows())
            {
                Directory.CreateSymbolicLink(link, target);
                return;
            }
            bool missing = !Directory.Exists(target);
            if (missing) Directory.CreateDirectory(target);
            var start = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.GetFullPath(link)}\" \"{target}\"")
            {
                CreateNoWindow = true, RedirectStandardOutput = true,
            };
            using (var process = Process.Start(start)!)
            {
                process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                process.ExitCode.Should().Be(0);
            }
            _links.Add(link);
            if (missing) Directory.Delete(target);
        }

        [Fact]
        public void No_Allocation_Per_File_Block()
        {
            Add("a.bin", new byte[16]);
            var small = _manifest.Files[0];
            long one = Least();

            var bytes = new byte[32 << 20];
            Put("a.bin", bytes);
            _manifest.Files.Remove(small);
            Name("a.bin", bytes);
            long many = Least();

            (many - one).Should().BeLessThan(4096, "32 blocks of 1 MiB share one buffer");

            // the least of a few runs: a first run of a path also pays for what is made once
            long Least() => Enumerable.Range(0, 5).Min(_ => Allocated());

            long Allocated()
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                PackFileReport report = Run();
                long after = GC.GetAllocatedBytesForCurrentThread();
                report.State.Should().Be(PackFileState.Match);
                return after - before;
            }
        }
    }
}
