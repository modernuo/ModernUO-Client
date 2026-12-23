#if CUO_DEVTOOLS
using System;
using System.Globalization;
using ClassicUO.Game;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Game.UI.Gumps.WorldMapTiles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;
using Command = ClassicUO.Game.EcsSessionDriver.MapCommand;
using Verb = ClassicUO.Game.EcsSessionDriver.MapVerb;

namespace ClassicUO.UnitTests.Ecs;

public class EcsSessionDriverMapTests
{
    private static Command? Parse(string line) =>
        EcsSessionDriver.TryParseMap(line.Split(' ', StringSplitOptions.RemoveEmptyEntries), out Command command) ? command : null;

    [Fact]
    public void Reads_Each_Command()
    {
        CultureInfo before = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE"); // a decimal comma
            Parse("size 1000 800").Should().Be(new Command(Verb.Size, 1000, 800));
            Parse("zoom 0.125").Should().Be(new Command(Verb.Zoom, 0));
            Parse("zoom 1").Should().Be(new Command(Verb.Zoom, 4));
            Parse("zoom 8").Should().Be(new Command(Verb.Zoom, 9));
            Parse("center 4000 1629").Should().Be(new Command(Verb.Center, 4000, 1629));
            Parse("flip on").Should().Be(new Command(Verb.Flip, 1));
            Parse("flip off").Should().Be(new Command(Verb.Flip));
            Parse("style plate").Should().Be(new Command(Verb.Style, (int) MapNameStyle.Plate));
            Parse("style outline").Should().Be(new Command(Verb.Style, (int) MapNameStyle.Outline));
            Parse("style both").Should().Be(new Command(Verb.Style, (int) MapNameStyle.PlateAndOutline));
            Parse("style classic").Should().Be(new Command(Verb.Style, (int) MapNameStyle.Classic));
            Parse("facet 4").Should().Be(new Command(Verb.Facet, 4));
            Parse("drag -1200 0 120").Should().Be(new Command(Verb.Drag, -1200, 0, 120));
            Parse("wait").Should().Be(new Command(Verb.Wait, Seconds: 60));
            Parse("wait 2.5").Should().Be(new Command(Verb.Wait, Seconds: 2.5));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("zoom")]
    [InlineData("zoom 3")]
    [InlineData("zoom 0,5")]
    [InlineData("size 1000")]
    [InlineData("size 0 800")]
    [InlineData("center 1 2 3")]
    [InlineData("center a 2")]
    [InlineData("flip")]
    [InlineData("flip 1")]
    [InlineData("style")]
    [InlineData("style 1")]
    [InlineData("style other")]
    [InlineData("facet -1")]
    [InlineData("drag 10 10")]
    [InlineData("drag 10 10 0")]
    [InlineData("wait 0")]
    [InlineData("wait NaN")]
    [InlineData("wait 1 2")]
    [InlineData("open")]
    public void Refuses_Anything_Else(string line) => Parse(line).Should().BeNull();

    [Fact]
    public void Drag_Is_Even_And_Ends_On_Its_Target()
    {
        var total = new Point(-1000, 7);
        Point last = Point.Zero;

        for (int step = 1; step <= 120; step++)
        {
            Point at = EcsSessionDriver.DragAt(total, step, 120);
            (last.X - at.X).Should().BeInRange(8, 9);
            (at.Y - last.Y).Should().BeInRange(0, 1);
            last = at;
        }

        last.Should().Be(total);
    }

    // The mouse path the drag uses turns pixels into cells: the pixels chosen must bring the cells asked for.
    [Theory]
    [InlineData(1f, false)]
    [InlineData(1f, true)]
    [InlineData(0.5f, true)]
    [InlineData(0.125f, true)]
    [InlineData(4f, false)]
    [InlineData(8f, true)]
    public void Drag_Pixels_Move_The_Centre_By_The_Cells_Asked_For(float zoom, bool flip)
    {
        Point pixels = WorldMapGump.DragPixels(1200, -640, zoom, flip);
        Point moved = WorldMapGump.RotatePoint(pixels.X, pixels.Y, 1f / zoom, -1, flip ? 45f : 0f);
        int slack = 2 + (int) (1 / zoom);
        (-moved.X).Should().BeInRange(1200 - slack, 1200 + slack);
        (-moved.Y).Should().BeInRange(-640 - slack, -640 + slack);
    }
}
#endif
