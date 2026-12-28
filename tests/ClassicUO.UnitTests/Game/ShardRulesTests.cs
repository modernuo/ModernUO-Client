using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.UI.Controls;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Network;
using ClassicUO.Resources;
using ClassicUO.UnitTests.Network.Packets;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    // 0xF0 0x51: a shard forbids "hide vegetation" and "trees to stumps"; the profile keeps the player's choice.
    [Collection("SpanBuffersCollection")]
    public sealed class ShardRulesTests : IDisposable
    {
        private readonly GameSeam _seam = new();
        private readonly Settings _global = Settings.GlobalSettings;

        public ShardRulesTests()
        {
            Settings.GlobalSettings = new Settings();
            ShardRules.Forget();
            Profile.HideVegetation = true;
            Profile.TreeToStumps = true;
        }

        public void Dispose()
        {
            ShardRules.Forget();
            Settings.GlobalSettings = _global;
            _seam.Dispose();
        }

        private static Profile Profile => ProfileManager.CurrentProfile;

        private static void Receive(NetClient client, params byte[] body)
        {
            var p = new NetReader(body);
            ShardRules.Message(client, ref p);
        }

        private static void Forbid(NetClient client, byte bits) => Receive(client, 1, 0, 0, 0, bits);

        private static (bool Vegetation, bool Stumps) Effect() =>
            (ShardRules.HidesVegetation(Profile), ShardRules.StumpsTrees(Profile));

        [Fact]
        public void Without_A_Message_The_Profile_Decides()
        {
            Effect().Should().Be((true, true));
            Profile.HideVegetation = false;
            Profile.TreeToStumps = false;
            Effect().Should().Be((false, false));
            ShardRules.HidesVegetation(null).Should().BeFalse();
            ShardRules.StumpsTrees(null).Should().BeFalse();
        }

        [Theory]
        [InlineData(SpanBufferMode.Old)]
        [InlineData(SpanBufferMode.New)]
        public void The_Message_Comes_Through_The_Packet_Table_And_Is_Not_Answered(SpanBufferMode mode)
        {
            var world = new World();

            var result = PacketPipe.Deliver(world, mode, PipeRead.Max, false,
                new byte[] { 0xF0, 0x00, 0x09, 0x51, 0x01, 0x00, 0x00, 0x00, 0x03 });

            Effect().Should().Be((false, false));
            result.Sent.Should().BeEmpty();
            result.Disconnects.Should().Be(0);
        }

        [Theory]
        [InlineData(1, false, true)]
        [InlineData(2, true, false)]
        [InlineData(3, false, false)]
        public void Each_Bit_Forbids_Its_Option(byte bits, bool vegetation, bool stumps)
        {
            var (client, _) = OutgoingPacketTests.Connected();

            Forbid(client, bits);

            Effect().Should().Be((vegetation, stumps));
            ShardRules.VegetationForbidden.Should().Be(!vegetation);
            ShardRules.StumpsForbidden.Should().Be(!stumps);
        }

        [Fact]
        public void Unknown_Bits_Are_Ignored()
        {
            var (client, _) = OutgoingPacketTests.Connected();

            Receive(client, 1, 0xFF, 0xFF, 0xFF, 0xFC);
            Effect().Should().Be((true, true));

            Receive(client, 1, 0x80, 0, 0, 1);
            Effect().Should().Be((false, true));
        }

        [Theory]
        [InlineData(new byte[0])]
        [InlineData(new byte[] { 1 })]
        [InlineData(new byte[] { 1, 0, 0, 0 })]
        [InlineData(new byte[] { 1, 0, 0, 0, 3, 0 })]
        [InlineData(new byte[] { 0, 0, 0, 0, 3 })]
        [InlineData(new byte[] { 2, 0, 0, 0, 3 })]
        public void Another_Version_Or_Length_Changes_Nothing(byte[] body)
        {
            var (client, _) = OutgoingPacketTests.Connected();
            Receive(client, body);
            Effect().Should().Be((true, true));

            Forbid(client, 3);
            Receive(client, body);
            Effect().Should().Be((false, false));
        }

        [Fact]
        public void A_Later_Message_Replaces_The_Former()
        {
            var (client, _) = OutgoingPacketTests.Connected();

            Forbid(client, 3);
            Forbid(client, 2);
            Effect().Should().Be((true, false));
            Forbid(client, 0);
            Effect().Should().Be((true, true));
        }

        [Fact]
        public void A_Disconnect_Leaves_Nothing_Forbidden()
        {
            var (client, _) = OutgoingPacketTests.Connected();
            Forbid(client, 3);

            client.Disconnect();

            Effect().Should().Be((true, true));
        }

        [Fact]
        public void A_Lost_Connection_And_A_New_One_Start_Afresh()
        {
            var (client, _) = OutgoingPacketTests.Connected();
            Forbid(client, 3);

            client.ProtocolError();
            Effect().Should().Be((true, true));

            client.AttachSocket(new OutgoingPacketTests.CaptureSocket());
            Forbid(client, 3);
            client.EndHandshake(client.BeginGameHandshake(1));
            Effect().Should().Be((false, false));
        }

        [Fact]
        public void Another_Clients_Reset_Keeps_The_Rule()
        {
            var (client, _) = OutgoingPacketTests.Connected();
            var (other, _) = OutgoingPacketTests.Connected();
            Forbid(client, 3);

            other.Disconnect();

            Effect().Should().Be((false, false));
        }

        [Fact]
        public void The_Profile_Keeps_The_Players_Choice()
        {
            var (client, _) = OutgoingPacketTests.Connected();

            Forbid(client, 3);
            Effect();

            Profile.HideVegetation.Should().BeTrue();
            Profile.TreeToStumps.Should().BeTrue();
            client.Disconnect();
            Effect().Should().Be((true, true));
        }

        [Fact]
        public void A_Toggle_Is_Refused_While_Forbidden()
        {
            var (client, _) = OutgoingPacketTests.Connected();

            Forbid(client, 3);
            ShardRules.ToggleVegetation(Profile).Should().BeFalse();
            ShardRules.ToggleStumps(Profile).Should().BeFalse();
            Profile.HideVegetation.Should().BeTrue();
            Profile.TreeToStumps.Should().BeTrue();

            Forbid(client, 0);
            ShardRules.ToggleVegetation(Profile).Should().BeTrue();
            ShardRules.ToggleStumps(Profile).Should().BeTrue();
            Profile.HideVegetation.Should().BeFalse();
            Profile.TreeToStumps.Should().BeFalse();
        }

        [Fact]
        public void A_Forbidden_Option_Draws_Trees_And_Vegetation()
        {
            var (client, _) = OutgoingPacketTests.Connected();
            const ushort tree = 0x0C95;
            ushort stump = Constants.TREE_REPLACE_GRAPHIC;
            Static.DrawnGraphic(tree, true).Should().Be(stump);

            Forbid(client, 3);

            Static.DrawnGraphic(tree, true).Should().Be(tree);
            GameScene.StaticLikeOptionsVisible(false, false, true, true,
                ShardRules.StumpsTrees(Profile), ShardRules.HidesVegetation(Profile)).Should().BeTrue();
        }

        [Fact]
        public void A_Change_Makes_The_Scenes_Caches_Again()
        {
            var (client, _) = OutgoingPacketTests.Connected();
            var scene = new GameScene(new World());
            typeof(GameController).GetProperty("Scene", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .SetValue(_seam.Game, scene);
            var table = typeof(GameScene).GetField("_loTable", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(scene);
            MethodInfo take = table.GetType().GetMethod("Take");
            int Count() => (int)table.GetType().GetProperty("Count").GetValue(table);

            try
            {
                foreach (byte bits in new byte[] { 3, 0 })
                {
                    take.Invoke(table, new object[] { Static.Create(new World(), 1, 0, 0), (byte)0, 1u });
                    scene.UpdateDrawPosition = false;

                    Forbid(client, bits);

                    Count().Should().Be(0);
                    scene.UpdateDrawPosition.Should().BeTrue();
                }

                Forbid(client, 3);
                scene.UpdateDrawPosition = false;
                Forbid(client, 3);
                scene.UpdateDrawPosition.Should().BeFalse("the same rule again changes nothing");

                client.Disconnect();
                scene.UpdateDrawPosition.Should().BeTrue();
            }
            finally
            {
                typeof(GameController).GetProperty("Scene", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .SetValue(_seam.Game, null);
            }
        }

        [Fact]
        public void A_Forbidden_Box_Is_Greyed_With_The_Reason()
        {
            _seam.Resident(0x00D2, 19, 20);
            _seam.Resident(0x00D3, 19, 20);
            var box = new Checkbox(0x00D2, 0x00D3, "Hide vegetation", 0xFF, 0xFFFF) { IsChecked = true };
            int width = box.Width;

            ClassicUO.Game.UI.Gumps.OptionsGump.ShowShardRule(box, "Hide vegetation", true);

            box.IsEnabled.Should().BeFalse();
            box.IsChecked.Should().BeTrue("the player's choice stays shown");
            box.LabelText.Should().Be("Hide vegetation (not allowed on this shard)");
            box.LabelText.Should().Be(string.Format(ResGumps.NotAllowedOnThisShard, "Hide vegetation"));
            box.LabelHue.Should().NotBe((ushort)0xFFFF);
            box.Width.Should().BeGreaterThan(width);

            ClassicUO.Game.UI.Gumps.OptionsGump.ShowShardRule(box, "Hide vegetation", false);

            box.IsEnabled.Should().BeTrue();
            box.LabelText.Should().Be("Hide vegetation");
            box.LabelHue.Should().Be((ushort)0xFFFF);
            box.Width.Should().Be(width);
        }

        // the options window without its constructor: only the two boxes and the profile
        [Fact]
        public void Apply_Of_An_Open_Window_Keeps_A_Choice_The_Shard_Forbids()
        {
            _seam.Resident(0x00D2, 19, 20);
            _seam.Resident(0x00D3, 19, 20);
            Profile.HideVegetation = false;
            Profile.TreeToStumps = false;
            var window = (OptionsGump)RuntimeHelpers.GetUninitializedObject(typeof(OptionsGump));
            Checkbox Box(string field)
            {
                var box = new Checkbox(0x00D2, 0x00D3, field, 0xFF, 0xFFFF) { IsChecked = false };
                typeof(OptionsGump).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(window, box);

                return box;
            }
            Checkbox stumps = Box("_treeToStumps"), vegetation = Box("_hideVegetation");
            typeof(OptionsGump).GetField("_currentProfile", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(window, Profile);
            UIManager.Gumps.AddFirst(window);
            var (client, _) = OutgoingPacketTests.Connected();
            void Apply() => typeof(OptionsGump).GetMethod("ApplyShardOptions", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(window, null);

            try
            {
                // the macros, with the window open
                ShardRules.ToggleStumps(Profile).Should().BeTrue();
                ShardRules.ToggleVegetation(Profile).Should().BeTrue();
                Forbid(client, 3);

                stumps.IsChecked.Should().BeTrue("a greyed box shows the profile's value");
                vegetation.IsChecked.Should().BeTrue();

                stumps.IsChecked = false;
                vegetation.IsChecked = false;
                Apply();

                Profile.TreeToStumps.Should().BeTrue();
                Profile.HideVegetation.Should().BeTrue();

                Forbid(client, 0);
                Apply();

                Profile.TreeToStumps.Should().BeFalse("an allowed box is the player's choice again");
                Profile.HideVegetation.Should().BeFalse();
            }
            finally
            {
                UIManager.Gumps.Remove(window);
            }
        }

        [Fact]
        public void Apply_Writes_The_Two_Options_Only_Through_Their_Own_Step()
        {
            string source = File.ReadAllText(Path.Combine(Ecs.WriteSiteScanner.FindRepoRoot(), "src", "ClassicUO.Client",
                "Game", "UI", "Gumps", "OptionsGump.cs"));

            source.Should().Contain("ApplyShardOptions();");
            Regex.Matches(source, @"_currentProfile\.(TreeToStumps|HideVegetation) = ").Count.Should().Be(2);
        }

        [Fact]
        public void Only_The_Rules_The_Options_And_The_Profile_Read_The_Fields()
        {
            string root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", "..", "..", "src"));
            var access = new Regex(@"(?<!ResGumps)\.\s*(TreeToStumps|HideVegetation)\b|\b(TreeToStumps|HideVegetation)\s*:");
            string[] allowed = { "Profile.cs", "OptionsGump.cs", "ShardRules.cs" };
            string[] files = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(d => d is "bin" or "obj"))
                .ToArray();

            files.Should().Contain(f => Path.GetFileName(f) == "ShardRules.cs");
            files.Where(f => !allowed.Contains(Path.GetFileName(f)) && access.IsMatch(File.ReadAllText(f)))
                .Select(f => Path.GetRelativePath(root, f))
                .Should().BeEmpty();
        }

        private static string ThisFile([CallerFilePath] string path = "") => path;
    }
}
