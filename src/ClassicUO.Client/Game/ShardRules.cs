// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Configuration;
using ClassicUO.Game.Data;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Network;

namespace ClassicUO.Game
{
    /// <summary>
    /// What the shard of the current connection forbids (0xF0 0x51, version 1, u32 of forbidden bits; unknown bits are
    /// ignored, no answer). The profile keeps the player's choice, only its effect is off: everything that draws or
    /// toggles these options asks here. Main thread only. No message: the profile decides, as without this class.
    /// </summary>
    internal static class ShardRules
    {
        public const byte SubCommand = 0x51;
        private const byte Version = 1;
        private const uint Vegetation = 1, Stumps = 2;

        private static uint _forbidden;
        private static NetClient _from;

        public static bool VegetationForbidden => (_forbidden & Vegetation) != 0;
        public static bool StumpsForbidden => (_forbidden & Stumps) != 0;

        public static bool HidesVegetation(Profile profile) => profile != null && profile.HideVegetation && !VegetationForbidden;

        public static bool StumpsTrees(Profile profile) => profile != null && profile.TreeToStumps && !StumpsForbidden;

        /// <returns>False: the shard does not allow the option, and the profile is as it was.</returns>
        public static bool ToggleVegetation(Profile profile)
        {
            if (VegetationForbidden)
            {
                return false;
            }

            profile.HideVegetation = !profile.HideVegetation;

            return true;
        }

        /// <returns>False: the shard does not allow the option, and the profile is as it was.</returns>
        public static bool ToggleStumps(Profile profile)
        {
            if (StumpsForbidden)
            {
                return false;
            }

            profile.TreeToStumps = !profile.TreeToStumps;

            return true;
        }

        /// <param name="p">Behind the sub-command.</param>
        public static void Message(NetClient socket, ref NetReader p)
        {
            if (p.Remaining != 5 || p.ReadByte() != Version)
            {
                return;
            }

            _from = socket;
            Set(p.ReadUInt32() & (Vegetation | Stumps));
        }

        /// <summary>The client that got the message started or ended a connection.</summary>
        public static void ConnectionReset(NetClient socket)
        {
            if (socket == _from)
            {
                _from = null;
                Set(0);
            }
        }

        /// <summary>Tests.</summary>
        public static void Forget()
        {
            _from = null;
            _forbidden = 0;
        }

        // a change takes the way of a click in the options
        private static void Set(uint forbidden)
        {
            if (forbidden == _forbidden)
            {
                return;
            }

            _forbidden = forbidden;
            StaticFilters.CleanTreeTextures();
            Client.Game?.GetScene<GameScene>()?.ShardRulesChanged();
            UIManager.GetGump<OptionsGump>()?.ShowShardRules();
        }
    }
}
