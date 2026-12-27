// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Configuration;
using ClassicUO.Game;
using Uo.Pack;

namespace ClassicUO.Network
{
    /// <summary>
    /// pack_report: a shard asks which asset pack the client uses (0xF0 0x50, version 1) and gets the SHA-256 of the
    /// manifest with the state of the file check (<see cref="PackFilesWatch"/>): at once, and once more at the end when
    /// the check was still running. One question per connection. No question, or the switch off: no byte. Main thread only.
    /// </summary>
    internal static class PackReport
    {
        public const byte SubCommand = 0x50;
        private const byte Version = 1;

        private static NetClient _asker;
        private static int _generation;
        private static bool _waiting;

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

            // a file patched or edited after the check: compare again
            if (PackFilesWatch.State is PackFileState.Match or PackFileState.Differ && PackFilesWatch.ChangedSinceCheck())
            {
                PackFilesWatch.CheckAgain();
            }

            _waiting = PackFilesWatch.State == PackFileState.Running;
            socket.Send_PackReport(PackFilesWatch.State, hash);

            return true;
        }

        /// <summary>The check ended: the second answer, if the connection that asked is still there.</summary>
        public static void Finished()
        {
            if (!_waiting)
            {
                return;
            }

            _waiting = false;

            if (_asker.IsConnected && _asker.ConnectionGeneration == _generation)
            {
                _asker.Send_PackReport(PackFilesWatch.State, PackFilesWatch.ManifestSha256);
            }
        }

        /// <summary>Tests.</summary>
        public static void Forget()
        {
            _asker = null;
            _waiting = false;
        }
    }
}
