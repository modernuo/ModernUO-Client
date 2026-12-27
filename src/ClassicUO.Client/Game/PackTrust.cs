// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Configuration;
using ClassicUO.Resources;
using ClassicUO.Utility.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Uo.Pack;

namespace ClassicUO.Game
{
    internal enum PackSignatureMode { Off, Warn, Require }

    /// <param name="GoOn">False: the client does not start, and <paramref name="Refusal"/> says why.</param>
    /// <param name="Line">A warning for a client that starts, else null.</param>
    internal readonly record struct PackTrustDecision(bool GoOn, string Line, string Refusal);

    /// <summary>pack_signature and pack_keys (settings.json): whether the client starts with the pack it found.</summary>
    internal static class PackTrust
    {
        /// <param name="unknown">The word is none of off, warn and require: it counts as warn.</param>
        public static PackSignatureMode ParseMode(string word, out bool unknown)
        {
            unknown = false;

            switch (word?.Trim().ToLowerInvariant())
            {
                case null or "" or "off": return PackSignatureMode.Off;
                case "warn": return PackSignatureMode.Warn;
                case "require": return PackSignatureMode.Require;
                default:
                    unknown = true;

                    return PackSignatureMode.Warn;
            }
        }

        /// <summary>No text names a key: a player should get keys from the shard, not from the pack that failed.</summary>
        public static PackTrustDecision Decide(PackSignatureMode mode, PackSignatureResult result, IReadOnlyCollection<string> keys, string settingsFile = "settings.json")
        {
            var start = new PackTrustDecision(true, null, null);

            if (mode == PackSignatureMode.Off)
            {
                return start;
            }

            bool noKeys = keys.Count == 0;
            (string problem, string remedy) = result.State switch
            {
                // require with an empty list refuses every pack, a signed one too
                _ when noKeys && (mode == PackSignatureMode.Require || result.State == PackSignatureState.UnknownKey) =>
                    (string.Format(ResGeneral.PackSignatureNoKeys, settingsFile), ResGeneral.PackSignatureAddKey),
                PackSignatureState.Valid => (null, null),
                PackSignatureState.Unsigned => (ResGeneral.PackSignatureMissing, ResGeneral.PackSignatureRepair),
                PackSignatureState.Malformed => (ResGeneral.PackSignatureDamaged, ResGeneral.PackSignatureRepair),
                PackSignatureState.UnknownKey => (ResGeneral.PackSignatureUnknownKey, ResGeneral.PackSignatureGetKey),
                _ => (ResGeneral.PackSignatureWrong, ResGeneral.PackSignatureRepair)
            };

            if (problem == null)
            {
                return start;
            }

            string text = $"{problem} {remedy}";

            return mode == PackSignatureMode.Warn
                ? new PackTrustDecision(true, text, null)
                : new PackTrustDecision(false, null, $"{text} {string.Format(ResGeneral.PackSignaturePlayAnyway, settingsFile)}");
        }

        /// <summary>
        /// The check at start, on the hash of the manifest bytes the client goes on to use. With pack_signature off,
        /// manifest.sig is not opened and nothing is logged.
        /// </summary>
        /// <param name="readSignature">Tests: the file's bytes, null when there is none.</param>
        public static PackTrustDecision CheckAtStart(Settings settings, string packPath, byte[] manifestSha256, Func<string, byte[]> readSignature = null)
        {
            PackNotices.StartLine = null;
            PackSignatureMode mode = ParseMode(settings.PackSignatureSetting, out bool unknown);

            if (unknown)
            {
                Log.Warn($"pack_signature '{settings.PackSignatureSetting}' is not off, warn or require; using warn");
            }

            if (mode == PackSignatureMode.Off)
            {
                return new PackTrustDecision(true, null, null);
            }

            string[] keys = (settings.PackKeys ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()).ToArray();
            PackSignatureResult result;

            try
            {
                byte[] file = (readSignature ?? ReadSignature)(Path.Combine(packPath, PackSignature.FileName));
                result = file == null ? new(PackSignatureState.Unsigned, null) : PackSignature.Verify(manifestSha256, file, keys);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"{PackSignature.FileName} cannot be read: {e.Message}");
                result = new(PackSignatureState.Malformed, null);
            }

            Log.Trace($"Asset pack signature: {result.State} {result.Key} (pack_signature={mode}, {keys.Length} key(s) trusted)");

            PackTrustDecision decision = Decide(mode, result, keys, Path.GetFileName(Settings.GetSettingsFilepath()));

            if (decision.Line != null)
            {
                Log.Warn(decision.Line);
                PackNotices.StartLine = decision.Line;
            }

            return decision;
        }

        // One byte more than Verify takes, so a larger file is refused without being read whole. A patcher may replace the
        // file while it is read.
        private static byte[] ReadSignature(string path)
        {
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var bytes = new byte[PackSignature.MaxFileBytes + 1];

                return bytes[..file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false)];
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
        }
    }
}
