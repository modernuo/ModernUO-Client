using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using ClassicUO.Assets;
using FluentAssertions;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Assets
{
    // The note of the last complete check (PackCheckNote): it may only save work outside the fairness group, any doubt about
    // it means hashing, and several clients share the folder it lies in.
    public sealed class PackCheckNoteTests : IDisposable
    {
        private const string Fair = "art/page_0000.bin", Anim = "anim/anim.bin", Gump = "gumps/page_0000.bin";
        private const int Rest = 3;
        private static readonly PackFileReport Matches = new(PackFileState.Match, 0, null);

        private readonly string _dir = Path.Combine(Path.GetTempPath(), $"pack_note_{Guid.NewGuid():N}");
        private readonly string _root, _notes;
        private readonly Manifest _manifest = new();
        private byte[] _hash = SHA256.HashData([1]);

        public PackCheckNoteTests()
        {
            _root = Path.Combine(_dir, "pack");
            _notes = Path.Combine(_dir, "pack-checks");
            MakePack(_root);
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        }

        private void MakePack(string root)
        {
            _manifest.Files.Clear();

            foreach (string path in new[] { Fair, "hues_raw.bin", Anim, Gump, "text/cliloc.enu" })
                Add(root, path, 1, 2, 3, 4);
        }

        private void Add(string root, string relative, params byte[] bytes)
        {
            string path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            _manifest.Files.RemoveAll(f => f.Path == relative);
            _manifest.Files.Add(new ManifestFile
            {
                Path = relative, Size = bytes.Length, Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)),
            });
        }

        private PackCheckNote Note(string root = null) => new(_notes, root ?? _root, _hash);

        private PackCheckNote Run(PackFileReport expected = null, string root = null)
        {
            var note = Note(root);
            note.Run(_manifest, CancellationToken.None).Should().Be(expected ?? Matches);

            return note;
        }

        private string[] Notes() => Directory.Exists(_notes) ? Directory.GetFiles(_notes, "*.note") : [];

        /// <summary>Other bytes of the same size, with the date the file had.</summary>
        private void EditKeepingDate(string relative)
        {
            string path = Path.Combine(_root, relative);
            var time = File.GetLastWriteTimeUtc(path);
            File.WriteAllBytes(path, [9, 9, 9, 9]);
            File.SetLastWriteTimeUtc(path, time);
        }

        [Fact]
        public void A_Lock_That_Nobody_Holds_Costs_No_Wait()
        {
            var note = Note();
            note.LockWait = TimeSpan.FromSeconds(30);
            int tries = 0;
            note.OpenLock = _ =>
            {
                tries++;

                throw new IOException("Read-only file system");
            };
            var watch = Stopwatch.StartNew();

            note.Run(_manifest, CancellationToken.None).Should().Be(Matches);

            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
            (tries, note.RestHashed).Should().Be((1, Rest));
        }

        [Fact]
        public void The_Listing_Of_The_Last_Run_Is_Kept_Also_When_The_Pack_Differs()
        {
            var note = Run();
            var everything = PackFileCheck.List(_root);
            note.Listing.Should().BeEquivalentTo(everything);

            File.WriteAllBytes(Path.Combine(_root, Fair), [7]);
            note.Run(_manifest, CancellationToken.None).State.Should().Be(PackFileState.Differ);

            note.Listing.Should().BeEquivalentTo(PackFileCheck.List(_root));
        }

        [Fact]
        public void The_Second_Run_Hashes_Only_The_Fairness_Group()
        {
            var first = Run();
            (first.RestHashed, first.RestSkipped).Should().Be((Rest, 0));

            var second = Run();
            (second.RestHashed, second.RestSkipped).Should().Be((0, Rest));
            Notes().Should().ContainSingle();
        }

        [Fact]
        public void A_New_Date_Hashes_The_File_Again()
        {
            Run();
            File.SetLastWriteTimeUtc(Path.Combine(_root, Anim), DateTime.UtcNow.AddHours(-1));

            var next = Run();
            (next.RestHashed, next.RestSkipped).Should().Be((1, Rest - 1));
            Run().RestHashed.Should().Be(0);
        }

        [Fact]
        public void A_New_Size_Hashes_The_File_Again()
        {
            Run();
            var time = File.GetLastWriteTimeUtc(Path.Combine(_root, Anim));
            Add(_root, Anim, 1, 2, 3, 4, 5);
            File.SetLastWriteTimeUtc(Path.Combine(_root, Anim), time);

            Run().RestHashed.Should().Be(1);
        }

        [Fact]
        public void A_New_Manifest_Hashes_Everything_Again()
        {
            Run();
            _hash = SHA256.HashData([2]);

            Run().RestHashed.Should().Be(Rest);
        }

        [Fact]
        public void Each_Pack_Folder_Has_Its_Own_Note()
        {
            Run();
            string other = Path.Combine(_dir, "other");
            MakePack(other);

            Run(root: other).RestHashed.Should().Be(Rest);
            Notes().Should().HaveCount(2);
        }

        [Fact]
        public void The_Note_Of_Another_Pack_Or_Manifest_Under_This_Name_Is_Ignored()
        {
            Run();
            string mine = Notes().Single();
            byte[] good = File.ReadAllBytes(mine);

            string other = Path.Combine(_dir, "other");
            MakePack(other);
            Run(root: other);
            File.Copy(Notes().Single(n => n != mine), mine, overwrite: true);
            MakePack(_root);
            Run().RestHashed.Should().Be(Rest);

            byte[] hash = _hash;
            _hash = SHA256.HashData([2]);
            Run();
            string newer = Notes().Single(n => Path.GetFileName(n).Contains(Convert.ToHexStringLower(_hash)));
            File.WriteAllBytes(newer, good);
            Run().RestHashed.Should().Be(Rest);
            _hash = hash;
        }

        [Theory]
        [InlineData("empty")]
        [InlineData("garbage")]
        [InlineData("cut")]
        [InlineData("changed")]
        [InlineData("longer")]
        public void A_Damaged_Note_Is_Ignored(string damage)
        {
            Run();
            string note = Notes().Single();
            byte[] bytes = File.ReadAllBytes(note);
            File.WriteAllBytes(note, damage switch
            {
                "empty" => [],
                "garbage" => [0, 255, 10, 10, 9, 9],
                "cut" => bytes[..(bytes.Length / 2)],
                "changed" => [.. bytes[..^80], (byte)(bytes[^80] ^ 1), .. bytes[^79..]],
                _ => [.. bytes, .. "x\n"u8],
            });

            Run().RestHashed.Should().Be(Rest);
            Run().RestHashed.Should().Be(0, "the damaged note was replaced");
        }

        [Fact]
        public void A_Fairness_File_With_A_Restored_Date_Is_Still_Found()
        {
            Run();
            EditKeepingDate(Fair);

            Run(new(PackFileState.Differ, 1, Fair));
        }

        // The known gap: outside the fairness group, size and date are trusted after a complete check.
        [Fact]
        public void An_Anim_File_With_A_Restored_Date_Is_Not_Found()
        {
            Run();
            EditKeepingDate(Anim);

            Run().RestSkipped.Should().Be(Rest);
        }

        [Fact]
        public void A_Check_That_Differs_Writes_No_Note()
        {
            File.WriteAllBytes(Path.Combine(_root, Fair), [9, 9, 9, 9]);

            Run(new(PackFileState.Differ, 1, Fair));
            Notes().Should().BeEmpty();
        }

        [Fact]
        public void A_Cancelled_Check_Writes_No_Note()
        {
            Action run = () => Note().Run(_manifest, new CancellationToken(canceled: true));

            run.Should().Throw<OperationCanceledException>();
            Notes().Should().BeEmpty();
        }

        [Fact]
        public void Clients_At_Once_Hash_The_Rest_Once()
        {
            for (int round = 0; round < 5; round++)
            {
                _hash = SHA256.HashData([(byte)round]);
                var clients = Enumerable.Range(0, 4).Select(_ => Note()).ToArray();
                var reports = new PackFileReport[clients.Length];
                using var together = new Barrier(clients.Length);
                var threads = clients.Select((c, i) => new Thread(() =>
                {
                    together.SignalAndWait();
                    reports[i] = c.Run(_manifest, CancellationToken.None);
                })).ToList();
                threads.ForEach(t => t.Start());
                threads.ForEach(t => t.Join());

                reports.Should().OnlyContain(r => r == Matches);
                clients.Sum(c => c.RestHashed).Should().Be(Rest);
                clients.Sum(c => c.RestSkipped).Should().Be(Rest * 3);
            }
        }

        // A process that dies closes its handles: what stays is its lock file and perhaps half a note.
        [Fact]
        public void A_Crashed_Holder_Does_Not_Block()
        {
            Directory.CreateDirectory(_notes);
            File.WriteAllText(Path.Combine(_notes, SharedTableCache.LockFileName), "");
            string temp = Path.Combine(_notes, "x.note.1.tmp");
            File.WriteAllText(temp, "half");
            File.SetLastWriteTimeUtc(temp, DateTime.UtcNow.AddDays(-1));

            var note = Note();
            note.LockWait = TimeSpan.FromMinutes(10);
            var taken = Stopwatch.StartNew();
            note.Run(_manifest, CancellationToken.None).Should().Be(Matches);

            taken.Elapsed.Should().BeLessThan(TimeSpan.FromMinutes(1));
            Notes().Should().ContainSingle();
            File.Exists(temp).Should().BeFalse();
        }

        [Fact]
        public void A_Holder_That_Hangs_Is_Waited_For_Only_So_Long()
        {
            Directory.CreateDirectory(_notes);
            using var held = SharedTableCache.OpenLock(_notes, exclusive: true);
            var note = Note();
            note.LockWait = TimeSpan.FromMilliseconds(200);

            note.Run(_manifest, CancellationToken.None).Should().Be(Matches);
            note.RestHashed.Should().Be(Rest);
        }

        [Fact]
        public void The_Wait_For_Another_Client_Can_Be_Cancelled()
        {
            Directory.CreateDirectory(_notes);
            using var held = SharedTableCache.OpenLock(_notes, exclusive: true);
            var note = Note();
            note.LockWait = TimeSpan.FromMinutes(10);
            using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
            Action run = () => note.Run(_manifest, cancel.Token);

            run.Should().Throw<OperationCanceledException>();
            Notes().Should().BeEmpty();
        }

        // A file where the folder should be: nothing can be made or written there, on any system.
        [Fact]
        public void An_Unwritable_Folder_Means_A_Full_Check()
        {
            File.WriteAllText(_notes, "");

            Run().RestHashed.Should().Be(Rest);
            Run().RestHashed.Should().Be(Rest);
        }

        [Fact]
        public void A_Note_That_Cannot_Be_Written_Is_Not_An_Error()
        {
            Run();
            string note = Notes().Single();
            File.Delete(note);
            Directory.CreateDirectory(note);

            Run().RestHashed.Should().Be(Rest);
            Directory.GetFiles(_notes, "*.tmp").Should().BeEmpty();
        }

        [Fact]
        public void The_Newest_Eight_Notes_Are_Kept()
        {
            var written = new List<string>();

            for (int i = 0; i < 11; i++)
            {
                _hash = SHA256.HashData([(byte)i]);
                Run();
                string note = Notes().Single(n => !written.Contains(n));
                written.Add(note);
                File.SetLastWriteTimeUtc(note, DateTime.UtcNow.AddMinutes(i - 20));
            }

            Notes().Should().BeEquivalentTo(written.TakeLast(PackCheckNote.Kept));
        }

        [Fact]
        public void The_Notes_Lie_Beside_The_Art_Layouts()
        {
            string notes = PackCheckNote.DefaultFolder(), layouts = ArtLayoutCache.DefaultRoot();

            Path.GetDirectoryName(notes).Should().Be(Path.GetDirectoryName(layouts));
            Path.GetFileName(notes).Should().Be(Path.GetFileName(layouts).Replace("art-layouts", "pack-checks"));
        }
    }
}
