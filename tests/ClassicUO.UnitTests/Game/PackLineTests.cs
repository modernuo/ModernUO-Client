using System;
using System.IO;
using ClassicUO.Game;
using ClassicUO.Game.Managers;
using ClassicUO.Game.UI.Controls;
using ClassicUO.Game.UI.Gumps.Login;
using ClassicUO.Resources;
using ClassicUO.UnitTests.Network.Packets;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    // The pack's line of the login screens: a dark strip at the top edge of the login background.
    [Collection("SpanBuffersCollection")]
    public sealed class PackLineTests : IDisposable
    {
        private readonly GameSeam _seam = new();

        public void Dispose()
        {
            PackNotices.StartLine = null;
            PackNotices.FilesLine = null;
            _seam.Dispose();
        }

        private static PackLineGump Strip(string text, string version = "7.0.103.0")
        {
            GameSeam.UseVersion(version);

            return new PackLineGump(new World(), text);
        }

        [Theory]
        [InlineData("7.0.103.0", 640)] // the whole background
        [InlineData("7.0.13.0", 551)] // the old background has its quit button at x 555 of the top edge
        public void The_Strip_Lies_At_The_Top_Edge(string version, int width)
        {
            var strip = Strip("The asset pack is not signed.", version);

            (strip.X, strip.Y, strip.Width).Should().Be((0, 0, width));
            strip.LayerOrder.Should().Be(UILayer.Over);
        }

        [Fact]
        public void It_Is_Dark_Behind_Light_Text_And_As_High_As_Its_Text()
        {
            var one = Strip("one");
            var three = Strip("one\ntwo\nthree");

            var back = one.Children[0].Should().BeOfType<AlphaBlendControl>().Subject;
            back.Alpha.Should().BeGreaterThanOrEqualTo(0.85f);
            (back.X, back.Y, back.Width, back.Height).Should().Be((0, 0, one.Width, one.Height));
            var text = one.Children[1].Should().BeOfType<Label>().Subject;
            text.Hue.Should().Be((ushort)0xFFFF);
            one.Height.Should().Be(text.Height + 2 * text.Y);
            (three.Height - one.Height).Should().Be(three.Children[1].Height - text.Height).And.BeGreaterThan(0);
        }

        [Fact]
        public void A_Long_Line_Is_Wrapped_Inside_The_Strip()
        {
            var strip = Strip(string.Join(' ', System.Linq.Enumerable.Repeat("pack", 60)));
            Control text = strip.Children[1];

            (text.X + text.Width).Should().BeLessThanOrEqualTo(strip.Width);
            text.Height.Should().BeGreaterThan(Strip("pack").Children[1].Height);
        }

        [Fact]
        public void It_Lets_Clicks_Through_And_Cannot_Be_Moved_Or_Closed()
        {
            var strip = Strip("one\ntwo");
            Control hit = null;

            for (int x = 1; x < strip.Width; x += 37)
            {
                for (int y = 1; y < strip.Height; y += 5)
                {
                    strip.HitTest(x, y, ref hit);
                }
            }

            hit.Should().BeNull();
            strip.CanMove.Should().BeFalse();
            strip.CanCloseWithRightClick.Should().BeFalse();
            strip.CanCloseWithEsc.Should().BeFalse();
        }

        [Fact]
        public void Every_Step_Of_The_Login_Has_The_Same_Strip()
        {
            string scene = File.ReadAllText(Path.Combine(Ecs.WriteSiteScanner.FindRepoRoot(), "src", "ClassicUO.Client",
                "Game", "Scenes", "LoginScene.cs"));
            int start = scene.IndexOf("internal void ShowPackLine()", StringComparison.Ordinal);
            string method = scene[start..scene.IndexOf("internal void ShowPackBox(", StringComparison.Ordinal)];

            method.Should().Contain("new PackLineGump(_world, line)").And.NotContain("CurrentLoginStep");
        }

        // both say how to repair: once is enough, and the two fit the strip better
        [Fact]
        public void Two_Warnings_Run_On_And_Say_The_Repair_Once()
        {
            PackNotices.StartLine = $"The signature does not fit. {ResGeneral.PackSignatureRepair}";
            PackNotices.FilesLine = $"Files differ. {ResGeneral.PackSignatureRepair}";

            PackNotices.LoginLine.Should().Be($"The signature does not fit. Files differ. {ResGeneral.PackSignatureRepair}");

            PackNotices.StartLine = "The pack is not signed.";
            PackNotices.LoginLine.Should().Be($"The pack is not signed. Files differ. {ResGeneral.PackSignatureRepair}");
        }
    }
}
