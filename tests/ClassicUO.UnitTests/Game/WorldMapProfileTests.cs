using System.Text.Json;
using ClassicUO.Configuration;
using ClassicUO.Game.UI.Gumps;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    /// <summary>
    /// worldmap-audit W-11: the world map's "show marker icons" toggle is kept in the profile (WorldMapShowMarkerIcons).
    /// Default true (the behaviour before it was saved); a profile written before the key existed loads as true.
    /// </summary>
    public sealed class WorldMapProfileTests
    {
        [Fact]
        public void Show_Marker_Icons_Defaults_On_And_Round_Trips()
        {
            new Profile().WorldMapShowMarkerIcons.Should().BeTrue();

            var profile = new Profile { WorldMapShowMarkerIcons = false };
            string json = JsonSerializer.Serialize(profile, ProfileJsonContext.DefaultToUse.Profile);

            json.Should().Contain("\"world_map_show_marker_icons\"");
            JsonSerializer.Deserialize(json, ProfileJsonContext.DefaultToUse.Profile).WorldMapShowMarkerIcons.Should().BeFalse();

            string old = json.Replace("\"world_map_show_marker_icons\"", "\"world_map_show_marker_icons_removed\"");
            JsonSerializer.Deserialize(old, ProfileJsonContext.DefaultToUse.Profile).WorldMapShowMarkerIcons.Should().BeTrue();
        }

        [Fact]
        public void Name_Style_Defaults_To_The_Plate_And_Round_Trips()
        {
            WorldMapLabels.StyleOf(new Profile().WorldMapNameStyle).Should().Be(MapNameStyle.Plate);

            var profile = new Profile { WorldMapNameStyle = (int) MapNameStyle.Classic };
            string json = JsonSerializer.Serialize(profile, ProfileJsonContext.DefaultToUse.Profile);

            json.Should().Contain("\"world_map_name_style\": 3");
            Read(json).Should().Be(MapNameStyle.Classic);
            Read(json.Replace("\"world_map_name_style\": 3", "\"world_map_name_style\": 77")).Should().Be(MapNameStyle.Plate);
            Read(json.Replace("\"world_map_name_style\"", "\"world_map_name_style_removed\"")).Should().Be(MapNameStyle.Plate);

            static MapNameStyle Read(string text) =>
                WorldMapLabels.StyleOf(JsonSerializer.Deserialize(text, ProfileJsonContext.DefaultToUse.Profile).WorldMapNameStyle);
        }
    }
}
