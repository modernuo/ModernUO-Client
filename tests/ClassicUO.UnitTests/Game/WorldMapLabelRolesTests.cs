using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Managers;
using ClassicUO.Game.UI.Gumps;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    /// <summary>Which of the world map's loops draws a character: once in the new styles, as often as ever in Classic.</summary>
    [Collection("PlayerStateGlobals")]
    public sealed class WorldMapLabelRolesTests
    {
        private static readonly MapNameStyle[] NewStyles = { MapNameStyle.Plate, MapNameStyle.Outline, MapNameStyle.PlateAndOutline };

        private static IEnumerable<(MapPerson Person, bool ShowParty, bool ShowMobiles)> Everyone()
        {
            for (int bits = 0; bits < 1 << 9; bits++)
            {
                bool Bit(int i) => (bits >> i & 1) != 0;
                var p = new MapPerson(Bit(0), Bit(1), Bit(2), Bit(3), Bit(4), Bit(5), Bit(6));

                // in view means known, a guild entry is an entry, and the player always sees himself
                if (p.InView && !p.Known || p.GuildEntry && !p.HasEntry || p.Self && !p.InView)
                {
                    continue;
                }

                yield return (p, Bit(7), Bit(8));
            }
        }

        // The conditions of the three loops and the last draw before there was a choice; frozen here on purpose.
        private static List<MapLabelDraws> OldLoops(MapPerson p, bool _showPartyMembers, bool _showMobiles)
        {
            var drawn = new List<MapLabelDraws>();

            if (_showMobiles && p.Known && !p.Self)
            {
                if (!p.Ally)
                {
                    drawn.Add(MapLabelDraws.Mobile);
                }
                else
                {
                    if (p.InView)
                    {
                        if (p.HasEntry)
                        {
                        }
                        else
                        {
                            drawn.Add(MapLabelDraws.Mobile);
                        }
                    }
                    else
                    {
                        if (p.HasEntry && p.GuildEntry)
                        {
                            drawn.Add(MapLabelDraws.MobileEntry);
                        }
                    }
                }
            }

            if (p.HasEntry)
            {
                if (p.GuildEntry && !p.InParty)
                {
                    drawn.Add(MapLabelDraws.Guild);
                }
            }

            if (_showPartyMembers)
            {
                if (p.InParty)
                {
                    if (p.Known && p.InView)
                    {
                        drawn.Add(MapLabelDraws.Party);
                    }
                    else
                    {
                        if (p.HasEntry && !p.GuildEntry)
                        {
                            drawn.Add(MapLabelDraws.PartyEntry);
                        }
                    }
                }
            }

            if (p.Self)
            {
                drawn.Add(MapLabelDraws.Own);
            }

            return drawn;
        }

        // the flags are numbered in the order the loops run
        private static List<MapLabelDraws> Drawn(MapNameStyle style, MapPerson p, bool showParty, bool showMobiles)
        {
            MapLabelDraws draws = WorldMapLabelRoles.DrawnBy(style, in p, showParty, showMobiles);

            return Enum.GetValues<MapLabelDraws>().Where(d => d != MapLabelDraws.None && draws.HasFlag(d)).ToList();
        }

        [Fact]
        public void Classic_Draws_As_Often_And_In_The_Same_Order_As_Before()
        {
            foreach ((MapPerson p, bool showParty, bool showMobiles) in Everyone())
            {
                Drawn(MapNameStyle.Classic, p, showParty, showMobiles).Should().Equal(OldLoops(p, showParty, showMobiles), $"{p}, party {showParty}, mobiles {showMobiles}");
            }
        }

        [Fact]
        public void The_New_Styles_Draw_Everyone_Classic_Shows_Exactly_Once()
        {
            foreach ((MapPerson p, bool showParty, bool showMobiles) in Everyone())
            {
                bool shown = OldLoops(p, showParty, showMobiles).Count > 0;
                bool missedBefore = p.InParty && p.GuildEntry && !p.InView;

                foreach (MapNameStyle style in NewStyles)
                {
                    List<MapLabelDraws> now = Drawn(style, p, showParty, showMobiles);
                    string because = $"{style}: {p}, party {showParty}, mobiles {showMobiles}";

                    now.Count.Should().BeLessThanOrEqualTo(1, because);

                    if (shown || missedBefore)
                    {
                        now.Should().ContainSingle(because);
                    }
                }
            }
        }

        // Nobody but an ally in view has his entry renewed: for the others it stays behind for 2 to 3 seconds, at the old place.
        [Fact]
        public void An_Entry_Left_Behind_Changes_Nothing_For_Someone_In_View()
        {
            foreach ((MapPerson p, bool showParty, bool showMobiles) in Everyone())
            {
                if (!p.InView || p.Ally || !showMobiles)
                {
                    continue;
                }

                MapPerson gone = p with { HasEntry = false, GuildEntry = false };

                foreach (MapNameStyle style in NewStyles)
                {
                    WorldMapLabelRoles.DrawnBy(style, in p, showParty, showMobiles)
                        .Should().Be(WorldMapLabelRoles.DrawnBy(style, in gone, showParty, showMobiles), $"{style}: {p}, party {showParty}");
                }
            }
        }

        [Theory]
        // self, known, in view, ally, party, entry, guild entry; show party, show mobiles
        [InlineData("self, guild, no party", "1111011", true, true, "Own", "Guild, Own")]
        [InlineData("self, party", "1110100", true, true, "Own", "Party, Own")]
        [InlineData("self, both", "1111111", true, true, "Own", "Party, Own")]
        [InlineData("party in view, not an ally", "0110100", true, true, "Party", "Mobile, Party")]
        [InlineData("party in view, ally, no entry", "0111100", true, true, "Party", "Mobile, Party")]
        [InlineData("the same, party hidden", "0111100", false, true, "Mobile", "Mobile")]
        [InlineData("party far, unknown to the client", "0000110", true, true, "PartyEntry", "PartyEntry")]
        [InlineData("both, far, unknown to the client", "0000111", true, true, "PartyEntry", "None")]
        [InlineData("the same, party hidden", "0000111", false, true, "Guild", "None")]
        [InlineData("guild in view", "0111011", true, true, "Guild", "Guild")]
        [InlineData("guild far, still known", "0101011", true, true, "Guild", "MobileEntry, Guild")]
        [InlineData("guild far, mobiles hidden", "0000011", true, false, "Guild", "Guild")]
        [InlineData("guild in view, criminal", "0110011", true, true, "Mobile", "Mobile, Guild")]
        [InlineData("the same, entry gone", "0110000", true, true, "Mobile", "Mobile")]
        [InlineData("the same, mobiles hidden", "0110011", true, false, "Guild", "Guild")]
        [InlineData("both, in view, criminal", "0110111", true, true, "Party", "Mobile, Party")]
        [InlineData("the same, entry gone", "0110100", true, true, "Party", "Mobile, Party")]
        [InlineData("guild far, criminal", "0100011", true, true, "Guild", "Mobile, Guild")]
        [InlineData("stranger", "0110000", true, true, "Mobile", "Mobile")]
        [InlineData("stranger, mobiles hidden", "0110000", true, false, "None", "None")]
        public void Names_The_Loop(string who, string bits, bool showParty, bool showMobiles, string now, string classic)
        {
            bool Bit(int i) => bits[i] == '1';
            var p = new MapPerson(Bit(0), Bit(1), Bit(2), Bit(3), Bit(4), Bit(5), Bit(6));

            WorldMapLabelRoles.DrawnBy(MapNameStyle.Plate, in p, showParty, showMobiles).ToString().Should().Be(now, who);
            WorldMapLabelRoles.DrawnBy(MapNameStyle.Classic, in p, showParty, showMobiles).ToString().Should().Be(classic, who);
        }

        [Theory]
        // in party, guild entry, show party; own name, own bar, group name, group bar -> name, bar, hue
        [InlineData(false, false, true, false, false, true, true, false, false, 0)]
        [InlineData(true, false, true, false, false, true, true, true, true, 0x34)]
        [InlineData(true, false, false, false, false, true, true, false, false, 0)]
        [InlineData(false, true, true, false, false, true, true, true, true, 0x44)]
        [InlineData(false, true, false, false, false, true, false, true, false, 0x44)]
        [InlineData(false, true, true, false, false, false, true, false, true, 0)]
        [InlineData(true, true, true, false, false, true, true, true, true, 0x34)]
        [InlineData(true, true, true, true, false, true, true, true, true, 0)]
        [InlineData(false, true, true, true, true, false, false, true, true, 0)]
        public void The_Own_Label_Takes_In_The_Group_Options(bool party, bool guild, bool showParty, bool ownName, bool ownBar, bool groupName, bool groupBar,
            bool name, bool bar, int hue)
        {
            var self = new MapPerson(true, true, true, guild, party, guild, guild);

            foreach (MapNameStyle style in NewStyles)
            {
                WorldMapLabelRoles.Own(style, in self, showParty, ownName, ownBar, groupName, groupBar, out bool n, out bool b, out ushort h);
                (n, b, (int) h).Should().Be((name, bar, hue));
            }

            // Classic: its own options alone, the loops draw the rest
            WorldMapLabelRoles.Own(MapNameStyle.Classic, in self, showParty, ownName, ownBar, groupName, groupBar, out bool cn, out bool cb, out ushort ch);
            (cn, cb, (int) ch).Should().Be((ownName, ownBar, 0));
        }

        // ------------------------------------------------------------------------------------------------ unknown health

        [Fact]
        public void Only_Classic_Draws_A_Bar_For_Unknown_Health()
        {
            foreach (MapNameStyle style in Enum.GetValues<MapNameStyle>())
            {
                WorldMapLabelRoles.ShowsBar(style, true, true).Should().BeTrue();
                WorldMapLabelRoles.ShowsBar(style, true, false).Should().Be(style == MapNameStyle.Classic);
                WorldMapLabelRoles.ShowsBar(style, false, true).Should().BeFalse();
            }
        }

        [Fact]
        public void An_Entry_Tells_Unknown_Health_From_None()
        {
            PropertyInfo current = typeof(ProfileManager).GetProperty(nameof(ProfileManager.CurrentProfile))!;
            Profile oldProfile = ProfileManager.CurrentProfile;
            uint oldTicks = Time.Ticks;
            bool counted = false;

            try
            {
                current.SetValue(null, new Profile { WorldMapShowParty = true });
                WorldMapGump.NoteOpened(ref counted);
                WorldMapEntityManager map = new World().WMapManager;
                Time.Ticks = 50_000;

                // a party position: no health in the packet
                map.AddOrUpdate(1, 10, 10, 0, 0, false, "a", true, healthKnown: false);
                map.GetEntity(1).Health.Should().Be(WMapEntity.HEALTH_UNKNOWN);
                map.GetEntity(1).HP.Should().Be(0);

                // a guild position of a dead one
                map.AddOrUpdate(2, 10, 10, 0, 0, true, "b", true);
                map.GetEntity(2).Health.Should().Be(0);

                // in both, the two packets take turns: the bar must not blink
                map.AddOrUpdate(3, 10, 10, 80, 0, true, "c", true);
                map.AddOrUpdate(3, 10, 10, 0, 0, false, "c", true, healthKnown: false);
                map.GetEntity(3).Health.Should().Be(80);
                map.GetEntity(3).HP.Should().Be(0); // what Classic draws

                // he dies: the guild packet's 0 counts at once, and the party packet after it does not hide it
                Time.Ticks += 250;
                map.AddOrUpdate(3, 10, 10, 0, 0, true, "c", true);
                map.GetEntity(3).Health.Should().Be(0);
                map.AddOrUpdate(3, 10, 10, 0, 0, false, "c", true, healthKnown: false);
                map.GetEntity(3).Health.Should().Be(0);

                // he leaves the guild: only party packets now, and the old value goes after the limit
                map.AddOrUpdate(3, 10, 10, 60, 0, true, "c", true);

                for (uint waited = 250; waited <= WMapEntity.HEALTH_KEPT_MS + 250; waited += 250)
                {
                    Time.Ticks += 250;
                    map.AddOrUpdate(3, 10, 10, 0, 0, false, "c", true, healthKnown: false);
                    map.GetEntity(3).Health.Should().Be(waited <= WMapEntity.HEALTH_KEPT_MS ? 60 : WMapEntity.HEALTH_UNKNOWN);
                }

                // he leaves the party instead: every guild packet has the health
                foreach (int health in new[] { 40, 0, 100 })
                {
                    Time.Ticks += 250;
                    map.AddOrUpdate(3, 10, 10, health, 0, true, "c", true);
                    map.GetEntity(3).Health.Should().Be(health);
                }
            }
            finally
            {
                Time.Ticks = oldTicks;
                WorldMapGump.NoteClosed(ref counted);
                current.SetValue(null, oldProfile);
            }
        }
    }
}
