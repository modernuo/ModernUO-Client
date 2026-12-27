// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Utility;
using ClassicUO.Utility.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Uo.Pack;

namespace ClassicUO.Assets
{
    /// <summary>
    /// The per-user note of the last complete check of a pack folder (<see cref="PackFileCheck"/>): a later check hashes a
    /// file outside <see cref="PackFileCheck.AlwaysHashed"/> only when its size or time is not the noted one. An edit that
    /// restores both is not found there; that gap is accepted for the size of those files.
    ///
    /// Layout: &lt;folder&gt;/&lt;pack folder's hash&gt;-&lt;manifest's sha256&gt;.note, written after a complete match only,
    /// by replacing, and ending in a hash of its own text. Whatever is wrong with a note means hashing, and so does a folder
    /// that cannot be used. One client at a time hashes what no note covers (.inuse, held exclusively); the others wait and
    /// then read its note. A process that dies releases the lock, and nobody waits longer than <see cref="LockWait"/>.
    /// </summary>
    public sealed class PackCheckNote
    {
        public const int Kept = 8;
        private const string Extension = ".note", FirstLine = "uopack-checked 1", LastLine = "sha256 ";
        private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(50);

        private readonly string _folder, _root, _manifest, _path;

        /// <summary>Of the last <see cref="Run"/>: files outside the fairness group that were hashed and that the note
        /// spared.</summary>
        public int RestHashed, RestSkipped;

        // Well over a whole pack on a hard disk. A client that waited this long hashes for itself.
        internal TimeSpan LockWait { get; set; } = TimeSpan.FromSeconds(60);

        internal Func<string, FileStream> OpenLock { get; set; } = folder => SharedTableCache.OpenLock(folder, exclusive: true);

        /// <summary>Every file the last <see cref="Run"/> listed, whatever its result.</summary>
        public IReadOnlyList<PackFileStamp> Listing { get; private set; } = [];

        public PackCheckNote(string folder, string packRoot, ReadOnlySpan<byte> manifestSha256)
        {
            _folder = folder;
            _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(packRoot));
            _manifest = Convert.ToHexStringLower(manifestSha256);
            string key = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? _root.ToUpperInvariant() : _root;
            string rootHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 16));
            _path = Path.Combine(folder, rootHash + "-" + _manifest + Extension);
        }

        /// <summary>pack-checks, beside the art layouts.</summary>
        public static string DefaultFolder()
        {
            string shared = Path.TrimEndingDirectorySeparator(Path.GetFullPath(SharedTableCache.DefaultRoot()));

            return string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CUO_SHARED_CACHE_DIR"))
                ? Path.Combine(Path.GetDirectoryName(shared), "pack-checks")
                : shared + "-pack-checks";
        }

        /// <summary><see cref="PackFileCheck.Run"/> over the pack folder, with the note. It blocks: not for the main
        /// thread.</summary>
        /// <exception cref="OperationCanceledException">Cancelled: there is no result and no note.</exception>
        public PackFileReport Run(Manifest manifest, CancellationToken ct)
        {
            RestHashed = RestSkipped = 0;
            Listing = [];
            // The stamps are from the listing, before any hashing: a file written meanwhile differs from the note next time.
            var seen = new List<PackFileStamp>();
            var listing = new List<PackFileStamp>();
            var noted = Read();
            FileStream held = null;
            bool locked = false;

            try
            {
                var report = PackFileCheck.Run(_root, manifest, stamp =>
                {
                    seen.Add(stamp);

                    if (!noted.Contains(stamp) && !locked)
                    {
                        // once: another client may be hashing this now, and its note then covers it
                        held = Lock(ct);
                        locked = true;
                        noted = Read();
                    }

                    if (noted.Contains(stamp))
                    {
                        RestSkipped++;

                        return true;
                    }

                    RestHashed++;

                    return false;
                }, ct, listing);
                Listing = listing;

                if (report.State == PackFileState.Match)
                {
                    Write(seen);
                }

                return report;
            }
            finally
            {
                held?.Dispose();
            }
        }

        // Null when there is none to be had: the folder cannot be used, or another client held it for too long.
        private FileStream Lock(CancellationToken ct)
        {
            try
            {
                Directory.CreateDirectory(_folder);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return null;
            }

            var waited = Stopwatch.StartNew();

            while (true)
            {
                try
                {
                    return OpenLock(_folder);
                }
                catch (UnauthorizedAccessException)
                {
                    return null;
                }
                catch (IOException e)
                {
                    // Only a holder is worth waiting for; a lock that cannot be made, as on a read-only mount, never will be.
                    if (!HeldByAnother(e) || waited.Elapsed >= LockWait)
                    {
                        return null;
                    }
                }

                ct.WaitHandle.WaitOne(Poll);
                ct.ThrowIfCancellationRequested();
            }
        }

        // Windows: a sharing or lock violation. Elsewhere .NET gives the errno of the refused flock, EWOULDBLOCK.
        private static bool HeldByAnother(IOException e) =>
            OperatingSystem.IsWindows() ? (e.HResult & 0xFFFF) is 32 or 33 : e.HResult == (OperatingSystem.IsLinux() ? 11 : 35);

        // The noted files, none when the note is missing, cannot be read, or is not wholly what Write made for this pack.
        private HashSet<PackFileStamp> Read()
        {
            var none = new HashSet<PackFileStamp>();
            string text;

            try
            {
                text = AtomicFile.ReadAllText(_path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return none;
            }

            int last = text.LastIndexOf("\n" + LastLine, StringComparison.Ordinal) + 1;

            if (last == 0 || text.Substring(last) != LastLine + HashOf(text.Substring(0, last)) + "\n")
            {
                return none;
            }

            string[] lines = text.Substring(0, last - 1).Split('\n');
            var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

            if (lines.Length < 3 || lines[0] != FirstLine || !string.Equals(lines[1], _root, comparison) || lines[2] != _manifest)
            {
                return none;
            }

            var files = new HashSet<PackFileStamp>();

            for (int i = 3; i < lines.Length; i++)
            {
                string[] parts = lines[i].Split('\t', 3);

                if (parts.Length != 3 ||
                    !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out long size) ||
                    !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long ticks))
                {
                    return none;
                }

                files.Add(new PackFileStamp(parts[2], size, ticks));
            }

            return files;
        }

        private void Write(List<PackFileStamp> files)
        {
            var text = new StringBuilder();
            text.Append(FirstLine).Append('\n').Append(_root).Append('\n').Append(_manifest).Append('\n');

            foreach (var f in files)
            {
                text.Append(CultureInfo.InvariantCulture, $"{f.Size}\t{f.WrittenUtcTicks}\t{f.Path}\n");
            }

            string sum = HashOf(text.ToString());
            text.Append(LastLine).Append(sum).Append('\n');

            try
            {
                Directory.CreateDirectory(_folder);
                AtomicFile.WriteAllText(_path, text.ToString());
                Prune();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Log.Warn($"[pack] the note of the file check was not written ({e.Message}); the next start hashes everything");
            }
        }

        private static string HashOf(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

        // The most recently written notes stay. Temp files that old are a crashed writer's.
        private void Prune()
        {
            var folder = new DirectoryInfo(_folder);
            var old = folder.GetFiles("*" + Extension)
                .Where(f => !string.Equals(f.FullName, Path.GetFullPath(_path), StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Skip(Kept - 1)
                .Concat(folder.GetFiles("*.tmp")
                    .Where(f => DateTime.UtcNow - f.LastWriteTimeUtc > SharedTableCache.StaleTempAge));

            foreach (var file in old.ToList())
            {
                try
                {
                    file.Delete();
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
