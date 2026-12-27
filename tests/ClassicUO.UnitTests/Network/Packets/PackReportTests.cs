using System;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Network;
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

        public PackReportTests()
        {
            Directory.CreateDirectory(Pack);
            Settings.GlobalSettings = new Settings { PackReport = true };
            PackReport.Forget();
        }

        public void Dispose()
        {
            PackFilesWatch.Stop();
            PackReport.Forget();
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
                _posted.Add(action);

                return !_refuse;
            }, (_, _) => { }, Path.Combine(_root, "notes"));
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
