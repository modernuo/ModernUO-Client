// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Resources;
using ClassicUO.Utility.Logging;
using System;
using Uo.Pack;

namespace ClassicUO.Game
{
    /// <summary>What the checks of the pack have to tell the player. Main thread only.</summary>
    internal static class PackNotices
    {
        /// <summary>The warning of the check at start (pack_signature=warn), null when there is none.</summary>
        public static string StartLine;

        /// <summary>That files of the pack differ, null while none is known to.</summary>
        public static string FilesLine;

        /// <summary>The result for a folder that changes each time it is checked: no file can be named.</summary>
        public static readonly PackFileReport StillChanging = new(PackFileState.Differ, 0, null);

        /// <summary>The line of the login screen, null when there is nothing to say. Two warnings run on as one text, which
        /// says how to repair once: the strip then stays short.</summary>
        public static string LoginLine
        {
            get
            {
                if (StartLine == null || FilesLine == null)
                {
                    return StartLine ?? FilesLine;
                }

                string start = StartLine.EndsWith(ResGeneral.PackSignatureRepair, StringComparison.Ordinal)
                    ? StartLine[..^ResGeneral.PackSignatureRepair.Length].TrimEnd()
                    : StartLine;

                return start + " " + FilesLine;
            }
        }

        /// <summary>
        /// The result of the check of the files. With pack_signature off (pack_report alone) the player is told nothing.
        /// </summary>
        /// <param name="print">A system message in the game.</param>
        /// <param name="box">A message box on the login screen (require); null closes it.</param>
        public static void Arrived(PackSignatureMode mode, PackFileReport report, bool inGame, Action<string> print, Action<string> box)
        {
            // a check that starts again takes the earlier line back; its own result is then told once
            if (report.State != PackFileState.Differ && FilesLine != null)
            {
                FilesLine = null;
                box(null);
            }

            if (mode == PackSignatureMode.Off || report.State != PackFileState.Differ)
            {
                return;
            }

            string what = report.FirstProblem == null
                ? ResGeneral.PackFilesChanging
                : string.Format(ResGeneral.PackFilesDiffer, report.Problems, report.FirstProblem);
            FilesLine = $"{what} {ResGeneral.PackSignatureRepair}";
            Log.Warn(FilesLine);

            if (inGame)
            {
                print(FilesLine);
            }
            else if (mode == PackSignatureMode.Require)
            {
                box(FilesLine);
            }
        }

        /// <summary>Each time the game is entered: a result that came earlier was only on the login screen.</summary>
        public static void EnteredGame(Action<string> print)
        {
            if (FilesLine != null)
            {
                print(FilesLine);
            }
        }
    }
}
