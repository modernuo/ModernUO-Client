// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Resources;
using System;
using Uo.Pack;

namespace ClassicUO.Network
{
    /// <summary>
    /// pack_report: a shard asks which asset pack the client uses (0xF0 0x50, version 1) and gets the SHA-256 of the
    /// manifest with the state of the file check (<see cref="PackFilesWatch"/>): at once, and once more at the end when
    /// the check was still running. One question per connection. No question, or the switch off: no byte. Main thread only.
    /// An answer never says "match" for a folder that is not as the check listed it: at the question the folder is listed
    /// again, and what ends a check is final (<see cref="PackFilesWatch"/>).
    /// </summary>
    internal static class PackReport
    {
        public const byte SubCommand = 0x50;
        private const byte Version = 1;

        private static NetClient _asker;
        private static int _generation;
        private static bool _waiting, _untold;

        /// <param name="p">Behind the sub-command.</param>
        /// <returns>True when an answer was sent.</returns>
        public static bool Question(NetClient socket, ref NetReader p)
        {
            byte[] hash = PackFilesWatch.ManifestSha256;

            if (Settings.GlobalSettings?.PackReport != true || hash == null || p.Remaining != 1 || p.ReadByte() != Version ||
                socket == _asker && socket.ConnectionGeneration == _generation)
            {
                return false;
            }

            _asker = socket;
            _generation = socket.ConnectionGeneration;
            _untold = false;

            // a file patched or edited after the check: compare again
            if (PackFilesWatch.State is PackFileState.Match or PackFileState.Differ && PackFilesWatch.ChangedSinceCheck())
            {
                PackFilesWatch.CheckAgain();
            }

            // one read: the worker may set "not checked" at any time, and only a "running" answer is followed by another
            PackFileState state = PackFilesWatch.State;
            _waiting = state == PackFileState.Running;
            socket.Send_PackReport(state, hash);

            return true;
        }

        /// <summary>After an answer: the player is told, before the game is entered only then (<see cref="EnteredGame"/>),
        /// because nothing shows a message earlier.</summary>
        public static void Tell(bool inGame, Action<string> print)
        {
            _untold = !inGame;

            if (inGame)
            {
                print(ResGeneral.PackReportSent);
            }
        }

        /// <summary>Each time the game is entered: an answer that this connection got during the login is told now.</summary>
        public static void EnteredGame(NetClient socket, Action<string> print)
        {
            bool tell = _untold && socket == _asker && socket.ConnectionGeneration == _generation;
            _untold = false;

            if (tell)
            {
                print(ResGeneral.PackReportSent);
            }
        }

        /// <summary>The check ended: the second answer, if the connection that asked is still there.</summary>
        public static void Finished()
        {
            if (!_waiting)
            {
                return;
            }

            _waiting = false;
            byte[] hash = PackFilesWatch.ManifestSha256;

            if (Settings.GlobalSettings?.PackReport != true || hash == null || !_asker.IsConnected ||
                _asker.ConnectionGeneration != _generation)
            {
                return;
            }

            _asker.Send_PackReport(PackFilesWatch.State, hash);
        }

        /// <summary>
        /// Once per update. A result the main thread did not get (<see cref="PackFilesWatch.Start"/>) leaves the state at
        /// not checked without a call of <see cref="Finished"/>.
        /// </summary>
        public static void Poll()
        {
            if (_waiting && PackFilesWatch.State == PackFileState.NotChecked)
            {
                Finished();
            }
        }

        /// <summary>Tests.</summary>
        public static void Forget()
        {
            _asker = null;
            _waiting = _untold = false;
        }
    }
}
