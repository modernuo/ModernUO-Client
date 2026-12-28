// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Assets;
using ClassicUO.Resources;
using ClassicUO.Utility.Logging;
using System;
using System.IO;

namespace ClassicUO.Game
{
    /// <summary>The first load of the assets: a pack file that is missing, cannot be read or is damaged (an update that did
    /// not finish) is told to the player with what to do. The client then ends; an error in the program is left alone.</summary>
    internal static class PackLoad
    {
        /// <param name="box">Shows a message box.</param>
        public static void Run(string packPath, Action load, Action<string> box)
        {
            try
            {
                load();
            }
            catch (Exception e) when (Text(e, packPath) != null)
            {
                string text = Text(e, packPath);
                Log.Error($"{text} [{e.Message}]");
                box(text);

                throw;
            }
        }

        private static string Text(Exception e, string packPath)
        {
            string file = PackAssets.FileOf(e, packPath);

            return e switch
            {
                // these name the file themselves
                FileNotFoundException missing when file != null || missing.FileName == null => $"{e.Message} {ResGeneral.PackSignatureRepair}",
                _ when file != null => $"{string.Format(ResGeneral.PackFileUnusable, file)} {ResGeneral.PackSignatureRepair}",
                // a pack of another format, or a file outside the pack: repairing the pack would not help
                IOException or InvalidDataException or UnauthorizedAccessException => e.Message,
                _ => null
            };
        }
    }
}
