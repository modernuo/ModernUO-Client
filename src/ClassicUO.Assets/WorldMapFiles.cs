// SPDX-License-Identifier: BSD-2-Clause

using System.IO;
using System.Linq;

namespace ClassicUO.Assets
{
    /// <summary>
    /// The files the world map reads from Data/Client beside the client. They are loose files: with loose_files off there
    /// are none. userMarkers.usr (the player's own markers) and MapsCache (written by the client) are not among them.
    /// </summary>
    public static class WorldMapFiles
    {
        public static string DataFolder(string clientFolder) => Path.Combine(clientFolder, "Data", "Client");

        public static string IconFolder(string clientFolder) => Path.Combine(DataFolder(clientFolder), "MapIcons");

        public static string[] Markers(string clientFolder, bool looseFiles) =>
            List(DataFolder(clientFolder), looseFiles, "*.map", "*.csv", "*.xml");

        public static string[] Zones(string clientFolder, bool looseFiles) =>
            List(DataFolder(clientFolder), looseFiles, "*.zones.json");

        public static string[] CursorIcons(string clientFolder, bool looseFiles) =>
            List(IconFolder(clientFolder), looseFiles, "*.cur", "*.ico");

        public static string[] ImageIcons(string clientFolder, bool looseFiles) =>
            List(IconFolder(clientFolder), looseFiles, "*.png", "*.jpg");

        private static string[] List(string folder, bool looseFiles, params string[] patterns) =>
            looseFiles && Directory.Exists(folder)
                ? patterns.SelectMany(pattern => Directory.GetFiles(folder, pattern)).Distinct().ToArray()
                : [];
    }
}
