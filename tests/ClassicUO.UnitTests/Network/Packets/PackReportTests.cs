using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Managers;
using ClassicUO.Network;
using ClassicUO.Resources;
using ClassicUO.Utility;
using FluentAssertions;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Network.Packets
{
    // 0xF0 0x50: a shard asks about the asset pack (pack_report). Exact bytes; no question or switch off, no byte.
    [Collection(nameof(SpanBuffersCollection))]
    public sealed class PackReportTests : IDisposable
    {
        private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

        private readonly string _root = Path.Combine(Path.GetTempPath(), "cuo-packreport-" + Guid.NewGuid().ToString("N"));
        private readonly BlockingCollection<Action> _posted = new();
        private readonly Settings _global = Settings.GlobalSettings;
        private bool _refuse;
        private string _sha;
        private ManualResetEventSlim _hold;
        private readonly List<string> _boxes = new(), _printed = new(); // a null box closes the one that is open
        private bool _inGame;

        public PackReportTests()
        {
            Directory.CreateDirectory(Pack);
            Settings.GlobalSettings = new Settings { PackReport = true };
            PackReport.Forget();
            PackNotices.StartLine = PackNotices.FilesLine = null;
        }

        public void Dispose()
        {
            PackFilesWatch.Stop();
            PackReport.Forget();
            PackNotices.StartLine = PackNotices.FilesLine = null;
            Settings.GlobalSettings = _global;

            try { Directory.Delete(_root, true); } catch (IOException) { }
        }

        private string Pack => Path.Combine(_root, "pack");
        private string Page => Path.Combine(Pack, "art", "page.bin");

        private void Start()
        {
            var manifest = new Manifest { SourceClientVersion = "7.0.103.0" };
            Directory.CreateDirectory(Path.GetDirectoryName(Page)!);

            if (!File.Exists(Page))
            {
                File.WriteAllText(Page, "art");
            }

            byte[] bytes = "art"u8.ToArray();
            manifest.Files.Add(new ManifestFile { Path = "art/page.bin", Size = bytes.Length, Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)) });
            string json = Path.Combine(Pack, "manifest.json");
            ManifestFileIo.Write(json, manifest);
            var snapshot = ManifestFileIo.ReadSnapshot(json);
            _sha = Convert.ToHexString(snapshot.Sha256);

            PackFilesWatch.Start(Settings.GlobalSettings, Pack, snapshot, action =>
            {
                _hold?.Wait(Long);
                _posted.Add(action);

                return !_refuse;
            }, (mode, report) => PackNotices.Arrived(mode, report, _inGame, _printed.Add, _boxes.Add), Path.Combine(_root, "notes"));
        }

        private void RunPosted()
        {
            _posted.TryTake(out Action action, Long).Should().BeTrue("the worker hands its result over");
            PackFilesWatch.Worker?.Join(Long).Should().BeTrue();
            action();
        }

        private void Checked()
        {
            Start();
            RunPosted();
        }

        // the worker's result, not yet run on the main thread
        private Action Held()
        {
            _posted.TryTake(out Action action, Long).Should().BeTrue("the worker hands its result over");
            PackFilesWatch.Worker?.Join(Long).Should().BeTrue();

            return action;
        }

        private void Touch(int minutes) => File.SetLastWriteTimeUtc(Page, new DateTime(2030, 1, 1, 0, minutes, 0, DateTimeKind.Utc));

        private string Answer(int state) => $"F0002650010{state}{_sha}";

        private static void Ask(NetClient client, params byte[] body)
        {
            var p = new NetReader(body);
            PackReport.Question(client, ref p);
        }

        private static string Sent(NetClient client, OutgoingPacketTests.CaptureSocket socket)
        {
            client.Flush();
            string hex = Convert.ToHexString(socket.Bytes.ToArray());
            socket.Bytes.Clear();

            return hex;
        }

        // as OutgoingPacketTests.Connected does, on the same client
        private static OutgoingPacketTests.CaptureSocket Reconnect(NetClient client)
        {
            var socket = new OutgoingPacketTests.CaptureSocket();
            client.Disconnect(); // Connect and Disconnect start a new ConnectionGeneration
            client.AttachSocket(socket);
            client.EndHandshake(client.BeginGameHandshake(1));
            client.Flush();
            socket.Bytes.Clear();

            return socket;
        }

        [Fact]
        public void A_Matching_Pack_Is_Answered_With_38_Bytes()
        {
            Checked();
            var (client, socket) = OutgoingPacketTests.Connected();

            Ask(client, 1);

            string sent = Sent(client, socket);
            sent.Should().Be(Answer(2));
            sent.Length.Should().Be(38 * 2);
        }

        [Fact]
        public void A_Changed_Pack_Is_Answered_As_Differing()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Page)!);
            File.WriteAllText(Page, "ART");
            Checked();
            var (client, socket) = OutgoingPacketTests.Connected();

            Ask(client, 1);

            Sent(client, socket).Should().Be(Answer(3));
        }

        [Fact]
        public void A_Check_That_Gave_No_Result_Is_Answered_As_Not_Checked()
        {
            _refuse = true;
            Start();
            PackFilesWatch.Worker.Join(Long).Should().BeTrue();
            var (client, socket) = OutgoingPacketTests.Connected();

            Ask(client, 1);

            Sent(client, socket).Should().Be(Answer(0));
        }

        [Fact]
        public void While_The_Check_Runs_State_One_And_Then_One_Final_Answer()
        {
            Start();
            var (client, socket) = OutgoingPacketTests.Connected();

            Ask(client, 1);
            Sent(client, socket).Should().Be(Answer(1));

            RunPosted();
            Sent(client, socket).Should().Be(Answer(2));

            PackReport.Finished();
            Ask(client, 1);
            Sent(client, socket).Should().BeEmpty();
        }

        [Fact]
        public void Without_A_Question_Nothing_Is_Sent()
        {
            var (client, socket) = OutgoingPacketTests.Connected();

            Checked();
            PackReport.Finished();

            Sent(client, socket).Should().BeEmpty();
        }

        [Fact]
        public void With_The_Switch_Off_Nothing_Is_Sent()
        {
            Checked();
            Settings.GlobalSettings.PackReport = false;
            var (client, socket) = OutgoingPacketTests.Connected();

            Ask(client, 1);

            Sent(client, socket).Should().BeEmpty();
        }

        [Theory]
        [InlineData(new byte[0])]
        [InlineData(new byte[] { 0 })]
        [InlineData(new byte[] { 2 })]
        [InlineData(new byte[] { 1, 0 })]
        public void Another_Version_Or_Length_Is_No_Question(byte[] body)
        {
            Checked();
            var (client, socket) = OutgoingPacketTests.Connected();

            Ask(client, body);
            Sent(client, socket).Should().BeEmpty();

            Ask(client, 1);
            Sent(client, socket).Should().Be(Answer(2));
        }

        [Fact]
        public void A_Second_Question_Is_Ignored_And_A_New_Connection_Starts_Afresh()
        {
            Checked();
            var (client, socket) = OutgoingPacketTests.Connected();
            Ask(client, 1);
            Sent(client, socket);

            Ask(client, 1);
            Sent(client, socket).Should().BeEmpty();

            var next = Reconnect(client);
            Ask(client, 1);

            Sent(client, next).Should().Be(Answer(2));
        }

        [Fact]
        public void No_Final_Answer_After_A_Disconnect()
        {
            Start();
            var (client, socket) = OutgoingPacketTests.Connected();
            Ask(client, 1);
            Sent(client, socket);

            var next = Reconnect(client);
            RunPosted();

            Sent(client, next).Should().BeEmpty();
            Sent(client, socket).Should().BeEmpty();
        }

        [Fact]
        public void A_File_Changed_After_The_Check_Is_Found_At_The_Question()
        {
            Checked();
            File.WriteAllText(Page, "ARTS");
            var (client, socket) = OutgoingPacketTests.Connected();

            Ask(client, 1);
            Sent(client, socket).Should().Be(Answer(1));

            RunPosted();
            Sent(client, socket).Should().Be(Answer(3));
        }

        [Fact]
        public void A_File_Changed_While_The_Check_Ran_Is_Not_Answered_As_Matching()
        {
            Start();
            Action first = Held();
            File.WriteAllText(Page, "ARTS");
            var (client, socket) = OutgoingPacketTests.Connected();

            Ask(client, 1);
            Sent(client, socket).Should().Be(Answer(1));

            first();
            Sent(client, socket).Should().BeEmpty("the folder is not as that check saw it");

            RunPosted();
            Sent(client, socket).Should().Be(Answer(3));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_Folder_That_Still_Changes_After_The_Second_Check_Is_Answered_As_Differing(bool askedAfterTheFirst)
        {
            Start();
            var (client, socket) = OutgoingPacketTests.Connected();
            Action first = Held();

            if (askedAfterTheFirst)
            {
                first();
                Touch(1);
                Ask(client, 1); // the second check
            }
            else
            {
                Ask(client, 1);
                Touch(1);
                first();
            }

            Sent(client, socket).Should().Be(Answer(1));

            Action second = Held();
            Touch(2);
            second();

            Sent(client, socket).Should().Be(Answer(3));
            PackFilesWatch.State.Should().NotBe(PackFileState.Running, "no third check");
        }

        // the shard, the kept state and the player get one and the same result
        [Theory]
        [InlineData("warn")]
        [InlineData("require")]
        public void The_Second_Result_Is_Out_Of_Date_And_All_Are_Told_That_The_Pack_Differs(string mode)
        {
            Settings.GlobalSettings.PackSignatureSetting = mode;
            Start();
            var (client, socket) = OutgoingPacketTests.Connected();
            Action first = Held();
            Ask(client, 1);
            Touch(1);
            first();
            Sent(client, socket).Should().Be(Answer(1));
            PackNotices.FilesLine.Should().BeNull();

            Action second = Held(); // it matches
            Touch(2);
            second();

            Sent(client, socket).Should().Be(Answer(3));
            PackFilesWatch.State.Should().Be(PackFileState.Differ);
            PackNotices.FilesLine.Should().Be($"{ResGeneral.PackFilesChanging} {ResGeneral.PackSignatureRepair}");
            _boxes.Should().Equal(mode == "require" ? new[] { PackNotices.FilesLine } : Array.Empty<string>());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void A_Difference_That_Is_Repaired_Meanwhile_Is_Told_To_Nobody(bool asked)
        {
            Settings.GlobalSettings.PackSignatureSetting = "require";
            Settings.GlobalSettings.PackReport = asked;
            Directory.CreateDirectory(Path.GetDirectoryName(Page)!);
            File.WriteAllText(Page, "half");
            Start();
            var (client, socket) = OutgoingPacketTests.Connected();
            Action first = Held();
            Ask(client, 1);
            File.WriteAllText(Page, "art");
            first();

            Sent(client, socket).Should().Be(asked ? Answer(1) : "");
            PackFilesWatch.State.Should().Be(PackFileState.Running);
            PackNotices.FilesLine.Should().BeNull();
            _boxes.Should().BeEmpty();

            RunPosted();

            Sent(client, socket).Should().Be(asked ? Answer(2) : "");
            PackFilesWatch.State.Should().Be(PackFileState.Match);
            PackNotices.FilesLine.Should().BeNull();
            _boxes.Should().BeEmpty();
        }

        // the login screen has told of a difference; the file is then changed and the shard asks
        private string DifferAndAskAgain(string mode, string content, NetClient client)
        {
            Settings.GlobalSettings.PackSignatureSetting = mode;
            PackNotices.StartLine = "signature";
            Directory.CreateDirectory(Path.GetDirectoryName(Page)!);
            File.WriteAllText(Page, "half");
            Checked();
            string line = PackNotices.FilesLine;
            line.Should().NotBeNull();
            File.WriteAllText(Page, content);

            Ask(client, 1);

            PackNotices.LoginLine.Should().Be("signature", "only the result about the files is out of date");
            _boxes.Should().Equal(mode == "require" ? new[] { line, null } : new string[] { null });

            return line;
        }

        [Theory]
        [InlineData("warn", false)]
        [InlineData("warn", true)]
        [InlineData("require", false)]
        [InlineData("require", true)]
        public void A_Warning_Of_A_Pack_That_Is_Repaired_Since_Is_Withdrawn(string mode, bool enterDuringTheCheck)
        {
            var (client, socket) = OutgoingPacketTests.Connected();
            DifferAndAskAgain(mode, "art", client);
            _boxes.Clear();

            if (enterDuringTheCheck)
            {
                _inGame = true;
                PackNotices.EnteredGame(_printed.Add);
            }

            RunPosted();

            if (!enterDuringTheCheck)
            {
                PackNotices.EnteredGame(_printed.Add);
            }

            Sent(client, socket).Should().Be(Answer(1) + Answer(2));
            _printed.Should().BeEmpty();
            _boxes.Should().BeEmpty();
            PackNotices.LoginLine.Should().Be("signature");
        }

        [Theory]
        [InlineData("warn", false)]
        [InlineData("warn", true)]
        [InlineData("require", false)]
        [InlineData("require", true)]
        public void A_Pack_That_Still_Differs_Is_Told_Once(string mode, bool enterDuringTheCheck)
        {
            var (client, socket) = OutgoingPacketTests.Connected();
            string line = DifferAndAskAgain(mode, "other", client);
            _boxes.Clear();

            if (enterDuringTheCheck)
            {
                _inGame = true;
                PackNotices.EnteredGame(_printed.Add);
            }

            RunPosted();

            if (!enterDuringTheCheck)
            {
                PackNotices.EnteredGame(_printed.Add);
            }

            Sent(client, socket).Should().Be(Answer(1) + Answer(3));
            _printed.Should().Equal(line);
            _boxes.Should().Equal(mode == "require" && !enterDuringTheCheck ? new[] { line } : Array.Empty<string>());
        }

        // ---- the note to the player ----

        [Fact]
        public void An_Answer_In_The_Game_Is_Told_At_Once_And_Not_Again()
        {
            Checked();
            var (client, _) = OutgoingPacketTests.Connected();
            var told = new List<string>();
            Ask(client, 1);

            PackReport.Tell(true, told.Add);
            PackReport.EnteredGame(client, told.Add);

            told.Should().Equal(ResGeneral.PackReportSent);
        }

        [Fact]
        public void An_Answer_During_The_Login_Is_Told_Once_On_Entering_The_Game()
        {
            Checked();
            var (client, socket) = OutgoingPacketTests.Connected();
            var told = new List<string>();
            Ask(client, 1);
            PackReport.Tell(false, told.Add);
            Sent(client, socket).Should().Be(Answer(2), "the answer does not wait");
            told.Should().BeEmpty();

            PackReport.EnteredGame(client, told.Add);
            PackReport.EnteredGame(client, told.Add);

            told.Should().Equal(ResGeneral.PackReportSent);
        }

        [Fact]
        public void The_Note_Ends_With_The_Connection()
        {
            Checked();
            var (client, _) = OutgoingPacketTests.Connected();
            var told = new List<string>();
            Ask(client, 1);
            PackReport.Tell(false, told.Add);

            Reconnect(client);
            PackReport.EnteredGame(client, told.Add);

            told.Should().BeEmpty();
        }

        [Fact]
        public void The_Handlers_Keep_The_Note_And_Show_It()
        {
            Checked();
            using var seam = new GameSeam(); // no game scene
            var journal = new List<string>();
            EventHandler<MessageEventArgs> heard = (_, e) => journal.Add(e.Text);
            var world = new World();
            world.MessageManager.MessageReceived += heard;

            PacketPipe.Deliver(world, SpanBufferMode.New, PipeRead.Max, false, new byte[] { 0xF0, 0x00, 0x05, 0x50, 0x01 });

            journal.Should().BeEmpty("nobody would see it");
            string login = File.ReadAllText(Path.Combine(Ecs.WriteSiteScanner.FindRepoRoot(), "src", "ClassicUO.Client",
                "Network", "PacketHandlers", "PacketHandlers.Login.cs"));
            login.IndexOf("PackReport.EnteredGame(NetClient.Socket", StringComparison.Ordinal)
                .Should().BeGreaterThan(login.IndexOf("Client.Game.SetScene(scene)", StringComparison.Ordinal));
        }

        [Fact]
        public void A_Refused_Hand_Over_Answers_The_Open_Question_As_Not_Checked()
        {
            _refuse = true;
            using var hold = _hold = new ManualResetEventSlim();
            Start();
            var (client, socket) = OutgoingPacketTests.Connected();
            Ask(client, 1);
            PackReport.Poll();
            Sent(client, socket).Should().Be(Answer(1));

            hold.Set();
            PackFilesWatch.Worker.Join(Long).Should().BeTrue();
            Sent(client, socket).Should().BeEmpty("nothing is sent from the worker");

            PackReport.Poll();
            Sent(client, socket).Should().Be(Answer(0));

            PackReport.Poll();
            Sent(client, socket).Should().BeEmpty();
        }

        // the worker sets "not checked" at any time: two reads could send 0 and still wait, then send 0 again
        [Fact]
        public void The_First_Answer_And_The_Wait_Use_One_Read_Of_The_State()
        {
            string source = File.ReadAllText(Path.Combine(Ecs.WriteSiteScanner.FindRepoRoot(), "src", "ClassicUO.Client",
                "Network", "PackReport.cs"));
            int start = source.IndexOf("public static bool Question(", StringComparison.Ordinal);
            string question = source[start..source.IndexOf("public static void Finished()", StringComparison.Ordinal)];
            string afterRecheck = question[question.IndexOf("CheckAgain();", StringComparison.Ordinal)..];

            System.Text.RegularExpressions.Regex.Matches(afterRecheck, @"PackFilesWatch\.State\b").Count.Should().Be(1);
        }

        [Fact]
        public void The_Main_Loop_Looks_For_A_Refused_Hand_Over()
        {
            File.ReadAllText(Path.Combine(Ecs.WriteSiteScanner.FindRepoRoot(), "src", "ClassicUO.Client", "GameController.cs"))
                .Should().Contain("PackReport.Poll();");
        }

        [Fact]
        public void With_The_Switch_Turned_Off_While_Waiting_There_Is_No_Final_Answer()
        {
            Start();
            var (client, socket) = OutgoingPacketTests.Connected();
            Ask(client, 1);
            Sent(client, socket);

            Settings.GlobalSettings.PackReport = false;
            RunPosted();

            Sent(client, socket).Should().BeEmpty();
        }

        [Theory]
        [InlineData(SpanBufferMode.Old)]
        [InlineData(SpanBufferMode.New)]
        public void The_Question_Comes_Through_The_Packet_Table(SpanBufferMode mode)
        {
            Checked();
            using var seam = new GameSeam();
            var world = new World();

            var result = PacketPipe.Deliver(world, mode, PipeRead.Max, false, new byte[] { 0xF0, 0x00, 0x05, 0x50, 0x01 });

            Convert.ToHexString(result.Sent).Should().Be(Answer(2));
        }

        [Fact]
        public void The_Other_Sub_Commands_Are_As_Before()
        {
            Checked();
            using var seam = new GameSeam();
            var world = new World();

            var result = PacketPipe.Deliver(world, SpanBufferMode.New, PipeRead.Max, false, new byte[] { 0xF0, 0x00, 0x04, 0x00 });

            result.Sent.Should().BeEmpty();
            result.Disconnects.Should().Be(0);
            result.Packets.Should().Be(1);
        }
    }
}
