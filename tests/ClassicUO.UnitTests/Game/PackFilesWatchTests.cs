using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Resources;
using FluentAssertions;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    // The check of the pack's files after the start (pack_signature, pack_report): its thread, its one result and the
    // messages. No window is opened: the message box and the system message are delegates.
    [Collection("CachePool")]
    public sealed class PackFilesWatchTests : IDisposable
    {
        private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

        private readonly string _root = Path.Combine(Path.GetTempPath(), "cuo-packwatch-" + Guid.NewGuid().ToString("N"));
        private readonly BlockingCollection<Action> _posted = new();
        private readonly List<(PackSignatureMode Mode, PackFileReport Report)> _arrived = new();
        private readonly List<string> _printed = new(), _boxes = new();
        private readonly Settings _global = Settings.GlobalSettings;

        public PackFilesWatchTests()
        {
            Directory.CreateDirectory(Pack);
            PackNotices.StartLine = null;
            PackNotices.FilesLine = null;
        }

        public void Dispose()
        {
            PackFilesWatch.Stop();
            PackNotices.StartLine = null;
            PackNotices.FilesLine = null;
            Settings.GlobalSettings = _global;

            try { Directory.Delete(_root, true); } catch (IOException) { }
        }

        private string Pack => Path.Combine(_root, "pack");
        private string Notes => Path.Combine(_root, "notes");

        private ManifestSnapshot WritePack()
        {
            var manifest = new Manifest { SourceClientVersion = "7.0.103.0" };

            foreach (var (path, content) in new[] { ("art/page.bin", "art"), ("gumps/page.bin", "gump") })
            {
                string file = Path.Combine(Pack, path);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, content);
                byte[] bytes = File.ReadAllBytes(file);
                manifest.Files.Add(new ManifestFile { Path = path, Size = bytes.Length, Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)) });
            }

            string json = Path.Combine(Pack, "manifest.json");
            ManifestFileIo.Write(json, manifest);

            return ManifestFileIo.ReadSnapshot(json);
        }

        private void Start(Settings settings, ManifestSnapshot snapshot) =>
            PackFilesWatch.Start(settings, Pack, snapshot, Post, (mode, report) => _arrived.Add((mode, report)), Notes);

        private bool Post(Action action)
        {
            _posted.Add(action);

            return true;
        }

        private void RunPosted()
        {
            _posted.TryTake(out Action action, Long).Should().BeTrue("the worker hands its result over");
            PackFilesWatch.Worker?.Join(Long).Should().BeTrue();
            action();
        }

        [Fact]
        public void The_Defaults_Start_No_Thread_And_Open_Nothing()
        {
            var snapshot = WritePack();

            Start(new Settings(), snapshot);

            PackFilesWatch.Worker.Should().BeNull();
            PackFilesWatch.State.Should().Be(PackFileState.NotChecked);
            _posted.Should().BeEmpty();
            Directory.Exists(Notes).Should().BeFalse();
        }

        [Theory]
        [InlineData("warn", false)]
        [InlineData("require", false)]
        [InlineData("off", true)]
        public void The_Result_Reaches_The_Main_Thread_Once(string mode, bool report)
        {
            var snapshot = WritePack();

            Start(new Settings { PackSignatureSetting = mode, PackReport = report }, snapshot);

            // The worker may have finished already, and a finished thread throws when asked for IsBackground.
            var state = PackFilesWatch.Worker.ThreadState;
            (state & (ThreadState.Background | ThreadState.Stopped)).Should().NotBe((ThreadState)0);
            PackFilesWatch.State.Should().Be(PackFileState.Running);
            _arrived.Should().BeEmpty();

            RunPosted();

            PackFilesWatch.State.Should().Be(PackFileState.Match);
            PackFilesWatch.Listing.Select(f => f.Path).Should().BeEquivalentTo("art/page.bin", "gumps/page.bin");
            _arrived.Should().ContainSingle().Which.Report.State.Should().Be(PackFileState.Match);
            _posted.Should().BeEmpty();
        }

        [Fact]
        public void A_Changed_File_Is_Reported_And_The_Listing_Stays()
        {
            var snapshot = WritePack();
            File.WriteAllText(Path.Combine(Pack, "art", "page.bin"), "ART");

            Start(new Settings { PackSignatureSetting = "warn" }, snapshot);
            RunPosted();

            PackFilesWatch.State.Should().Be(PackFileState.Differ);
            PackFilesWatch.Listing.Should().HaveCount(2);
            _arrived.Single().Report.FirstProblem.Should().Be("art/page.bin");
        }

        [Fact]
        public void The_Order_Of_A_Listing_Is_No_Change()
        {
            var a = new PackFileStamp("a", 1, 1);
            var b = new PackFileStamp("b", 2, 2);

            PackFilesWatch.SameFiles(new[] { b, a }, new[] { a, b }).Should().BeTrue();
            PackFilesWatch.SameFiles(new[] { a }, new[] { a, b }).Should().BeFalse();
            PackFilesWatch.SameFiles(new[] { a, b }, new[] { a }).Should().BeFalse();
            PackFilesWatch.SameFiles(new[] { b with { Size = 3 }, a }, new[] { a, b }).Should().BeFalse();
            PackFilesWatch.SameFiles(new[] { b, a with { WrittenUtcTicks = 3 } }, new[] { a, b }).Should().BeFalse();
        }

        [Fact]
        public void The_Client_Ends_During_The_Check()
        {
            var snapshot = WritePack();
            // another client holds the lock, so the worker is in the middle of its check
            Directory.CreateDirectory(Notes);
            using FileStream held = SharedTableCache.OpenLock(Notes, exclusive: true);
            Start(new Settings { PackSignatureSetting = "warn" }, snapshot);
            Thread worker = PackFilesWatch.Worker;
            worker.Join(200).Should().BeFalse();

            PackFilesWatch.Stop();

            worker.IsAlive.Should().BeFalse();
            _posted.Should().BeEmpty();
            PackFilesWatch.State.Should().Be(PackFileState.NotChecked);
        }

        [Fact]
        public void A_Result_That_Arrives_After_The_End_Is_Dropped()
        {
            var snapshot = WritePack();
            Start(new Settings { PackSignatureSetting = "warn" }, snapshot);
            _posted.TryTake(out Action action, Long).Should().BeTrue();

            PackFilesWatch.Stop();
            action();

            _arrived.Should().BeEmpty();
            PackFilesWatch.State.Should().Be(PackFileState.NotChecked);
        }

        [Fact]
        public void A_Refused_Hand_Over_Ends_As_Not_Checked()
        {
            var snapshot = WritePack();
            var refused = new List<Action>();

            PackFilesWatch.Start(new Settings { PackSignatureSetting = "warn" }, Pack, snapshot,
                action => { refused.Add(action); return false; }, (mode, report) => _arrived.Add((mode, report)), Notes);
            PackFilesWatch.Worker.Join(Long).Should().BeTrue();

            refused.Should().ContainSingle();
            PackFilesWatch.State.Should().Be(PackFileState.NotChecked);
            PackFilesWatch.Listing.Should().BeEmpty();
            _arrived.Should().BeEmpty();
        }

        // ---- messages ----

        [Fact]
        public void A_Box_Shown_Just_Before_The_Login_Ends_Is_Closed()
        {
            var login = new PackLoginBox();
            int shown = 0, closed = 0;
            Func<Action> show = () => { shown++; return () => closed++; };

            PackNotices.Arrived(PackSignatureMode.Require, new PackFileReport(PackFileState.Differ, 1, "art/page.bin"), false,
                _printed.Add, _ => login.Show(show));
            login.Close();

            (shown, closed).Should().Be((1, 1));
            PackNotices.EnteredGame(_printed.Add);
            _printed.Should().Equal(PackNotices.FilesLine);

            login.Show(show); // a result after the login ended

            shown.Should().Be(1);
        }

        [Fact]
        public void A_Box_That_Is_Out_Of_Date_Is_Closed_And_A_Later_One_Opens()
        {
            var login = new PackLoginBox();
            int shown = 0, closed = 0;
            Func<Action> show = () => { shown++; return () => closed++; };
            login.Show(show);

            login.Show(null);
            (shown, closed).Should().Be((1, 1));

            login.Show(show);
            (shown, closed).Should().Be((2, 1));
        }

        [Fact]
        public void The_Login_Scene_Owns_The_Box_And_The_Line()
        {
            string client = Path.Combine(Ecs.WriteSiteScanner.FindRepoRoot(), "src", "ClassicUO.Client");
            string scene = File.ReadAllText(Path.Combine(client, "Game", "Scenes", "LoginScene.cs"));
            string screen = File.ReadAllText(Path.Combine(client, "Game", "PackScreen.cs"));

            screen.Should().NotContain("UIManager.Add").And.Contain("ShowPackBox").And.Contain("ShowPackLine");
            int unload = scene.IndexOf("public override void Unload()", StringComparison.Ordinal);
            int update = scene.IndexOf("public override void Update()", StringComparison.Ordinal);
            scene[unload..update].Should().Contain("_packBox.Close()").And.Contain("_packLine?.Dispose()");
            // at the start of the screen and again at every step of the login
            scene[..unload].Should().Contain("ShowPackLine();");
            scene[update..].Should().Contain("ShowPackLine();");
        }


        private void Arrive(PackSignatureMode mode, bool inGame, PackFileReport report = null) =>
            PackNotices.Arrived(mode, report ?? new PackFileReport(PackFileState.Differ, 3, "art/page.bin"), inGame, _printed.Add, _boxes.Add);

        [Theory]
        [InlineData(PackSignatureMode.Warn, false, false, false)]
        [InlineData(PackSignatureMode.Warn, true, true, false)]
        [InlineData(PackSignatureMode.Require, false, false, true)]
        [InlineData(PackSignatureMode.Require, true, true, false)]
        public void A_Difference_Is_Told_Where_The_Player_Is(object mode, bool inGame, bool printed, bool box)
        {
            Arrive((PackSignatureMode) mode, inGame);

            string line = PackNotices.FilesLine;
            line.Should().Contain("3").And.Contain("art/page.bin").And.Contain(ResGeneral.PackSignatureRepair);
            PackNotices.LoginLine.Should().Be(line);
            _printed.Should().Equal(printed ? new[] { line } : Array.Empty<string>());
            _boxes.Should().Equal(box ? new[] { line } : Array.Empty<string>());
        }

        [Fact]
        public void A_Difference_Found_Before_The_Game_Is_Told_In_The_Game()
        {
            Arrive(PackSignatureMode.Warn, inGame: false);

            PackNotices.EnteredGame(_printed.Add);

            _printed.Should().Equal(PackNotices.FilesLine);
        }

        [Fact]
        public void A_Match_And_A_Report_Alone_Tell_Nothing()
        {
            Arrive(PackSignatureMode.Off, inGame: false);
            Arrive(PackSignatureMode.Require, inGame: false, new PackFileReport(PackFileState.Match, 0, null));
            PackNotices.EnteredGame(_printed.Add);

            PackNotices.LoginLine.Should().BeNull();
            _printed.Should().BeEmpty();
            _boxes.Should().BeEmpty();
        }

        [Fact]
        public void The_Login_Screen_Shows_Both_Warnings()
        {
            PackNotices.StartLine = "signature";
            Arrive(PackSignatureMode.Warn, inGame: false);

            PackNotices.LoginLine.Should().Be("signature " + PackNotices.FilesLine);
        }

        [Theory]
        [InlineData(PackSignatureMode.Warn)]
        [InlineData(PackSignatureMode.Require)]
        public void A_Match_Takes_The_Earlier_Difference_Back(object mode)
        {
            PackNotices.StartLine = "signature";
            Arrive((PackSignatureMode) mode, inGame: false);

            Arrive((PackSignatureMode) mode, inGame: false, new PackFileReport(PackFileState.Match, 0, null));

            PackNotices.FilesLine.Should().BeNull();
            PackNotices.LoginLine.Should().Be("signature");
            _printed.Clear();
            PackNotices.EnteredGame(_printed.Add);
            _printed.Should().BeEmpty();
        }

        // ---- art_layout_cache ----

        [Theory]
        [InlineData("off", false, true)]
        [InlineData("warn", false, false)]
        [InlineData("require", false, false)]
        [InlineData("off", true, false)]
        public void The_Art_Layout_Cache_Is_Not_Used_While_The_Pack_Is_Checked(string mode, bool report, bool used)
        {
            Settings.GlobalSettings = new Settings { ArtLayoutCache = true, PackSignatureSetting = mode, PackReport = report };

            ArtLayoutSetup.On.Should().Be(used);
        }
    }
}
