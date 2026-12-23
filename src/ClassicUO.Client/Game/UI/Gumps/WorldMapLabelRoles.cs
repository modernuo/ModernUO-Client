// SPDX-License-Identifier: BSD-2-Clause

using System;

namespace ClassicUO.Game.UI.Gumps
{
    /// <summary>What the map knows about a character when it decides who draws its label.</summary>
    internal readonly record struct MapPerson
    (
        bool Self,
        // The client has the mobile.
        bool Known,
        // It is within the view range too.
        bool InView,
        bool Ally,
        bool InParty,
        // There is a map entry, from a party or guild position packet or the local pass.
        bool HasEntry,
        // The entry is a guild one.
        bool GuildEntry
    );

    /// <summary>The places that draw a character, in the order they run.</summary>
    [Flags]
    internal enum MapLabelDraws
    {
        None = 0,
        /// <summary>The mobiles loop, from the mobile.</summary>
        Mobile = 1,
        /// <summary>The mobiles loop, from the map entry.</summary>
        MobileEntry = 2,
        /// <summary>The guild loop.</summary>
        Guild = 4,
        /// <summary>The party loop, from the mobile.</summary>
        Party = 8,
        /// <summary>The party loop, from the map entry.</summary>
        PartyEntry = 16,
        /// <summary>The player's own label, last.</summary>
        Own = 32
    }

    internal static class WorldMapLabelRoles
    {
        internal const ushort PARTY_HUE = 0x0034;
        internal const ushort GUILD_HUE = 0x0044;

        /// <summary>Who draws this character. Classic may draw it more than once, or miss a guild mate who is in the party too and
        /// far away. The other styles draw it once: two see-through plates on top of each other would be darker than one.</summary>
        internal static MapLabelDraws DrawnBy(MapNameStyle style, in MapPerson p, bool showParty, bool showMobiles)
        {
            if (style == MapNameStyle.Classic)
            {
                return Classic(in p, showParty, showMobiles);
            }

            if (p.Self)
            {
                return MapLabelDraws.Own;
            }

            if (p.InParty && showParty)
            {
                if (p.InView)
                {
                    return MapLabelDraws.Party;
                }

                if (p.HasEntry)
                {
                    return MapLabelDraws.PartyEntry;
                }
            }

            // Someone in view who is not an ally, a criminal guild mate for one: nothing renews his entry, so it would show him
            // where he was until it is removed.
            if (showMobiles && p.InView && !p.Ally)
            {
                return MapLabelDraws.Mobile;
            }

            if (p.GuildEntry)
            {
                return MapLabelDraws.Guild;
            }

            return showMobiles && p.Known && (!p.Ally || p.InView && !p.HasEntry) ? MapLabelDraws.Mobile : MapLabelDraws.None;
        }

        // as the loops always decided
        private static MapLabelDraws Classic(in MapPerson p, bool showParty, bool showMobiles)
        {
            MapLabelDraws draws = p.Self ? MapLabelDraws.Own : MapLabelDraws.None;

            if (showMobiles && p.Known && !p.Self)
            {
                if (!p.Ally || p.InView && !p.HasEntry)
                {
                    draws |= MapLabelDraws.Mobile;
                }
                else if (!p.InView && p.GuildEntry)
                {
                    draws |= MapLabelDraws.MobileEntry;
                }
            }

            if (p.GuildEntry && !p.InParty)
            {
                draws |= MapLabelDraws.Guild;
            }

            if (showParty && p.InParty)
            {
                if (p.InView)
                {
                    draws |= MapLabelDraws.Party;
                }
                else if (p.HasEntry && !p.GuildEntry)
                {
                    draws |= MapLabelDraws.PartyEntry;
                }
            }

            return draws;
        }

        /// <summary>What the player's own label shows. Drawn once, it also stands for the party's or the guild's label of the
        /// player, so their options count too. <paramref name="groupHue"/> is 0 when the name has its notoriety hue.</summary>
        internal static void Own
        (
            MapNameStyle style,
            in MapPerson self,
            bool showParty,
            bool playerName,
            bool playerBar,
            bool groupName,
            bool groupBar,
            out bool name,
            out bool bar,
            out ushort groupHue
        )
        {
            bool party = style != MapNameStyle.Classic && self.InParty && showParty;
            bool guild = style != MapNameStyle.Classic && !party && self.GuildEntry;

            name = playerName || (party || guild) && groupName;
            bar = playerBar || (party || guild) && groupBar;
            groupHue = playerName || !name ? (ushort) 0 : party ? PARTY_HUE : GUILD_HUE;
        }

        /// <summary>A bar for health the client does not know would look like a dead character's. Classic has always drawn it.</summary>
        internal static bool ShowsBar(MapNameStyle style, bool wanted, bool healthKnown) =>
            wanted && (healthKnown || style == MapNameStyle.Classic);
    }
}
