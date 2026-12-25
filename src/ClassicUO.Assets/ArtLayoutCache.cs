// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Utility.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using Uo.Pack;

namespace ClassicUO.Assets
{
    /// <summary>
    /// art_layout_cache: the pack's art laid out again in id order (<see cref="ArtLayout"/>), in a per-user folder. Built in
    /// the background while the game runs and read from the next start on. The pack is never written, so its updater can
    /// check and repair it as if this did not exist.
    ///
    /// Layout: &lt;root&gt;/&lt;pack key&gt;-&lt;<see cref="ArtLayout.Version"/>&gt;/ with the pages, sprites.bin and
    /// <see cref="DoneFile"/>. That file is written last and names every file with its size and SHA-256; a folder without a
    /// valid one is not used. Each client holds a shared lock on .inuse while it reads a layout, and one builder at a time
    /// holds .building. A layout is a function of the pack and the version, so a rebuild replaces files with equal ones.
    ///
    /// Any failure leaves the client on the pack's own art. A page that goes bad or missing under a running client does too,
    /// for the sprites it decodes (<see cref="ArtLoader.GetArt"/>); the Gpu world misses the page's art until the next start.
    /// </summary>
    public sealed class ArtLayoutCache : IDisposable
    {
        public const string DoneFile = "layout.txt", BuildLockFile = ".building";
        /// <summary>Fewer sprites than this out of place are not worth a layout.</summary>
        public const int MinStrays = 50;
        /// <summary>No layout is built when the disk would keep less than this free.</summary>
        public const long MinFreeBytes = 1L << 30;

        public enum Outcome { None, InUse, Damaged, NotNeeded, Unsupported, BusyElsewhere, NoSpace, Built, Cancelled, Failed }

        private readonly PackAssets _pack;
        private readonly CancellationTokenSource _cancel = new CancellationTokenSource();
        private readonly string _root;
        private string _packKey;
        private List<DoneEntry> _files;
        private FileStream _lock;
        private Thread _thread;
        private bool _disposed;

        public ArtLayoutCache(PackAssets pack, string root)
        {
            _pack = pack;
            _root = root;
        }

        /// <summary>This pack's layout folder (null before <see cref="Open"/>).</summary>
        public string Folder { get; private set; }
        /// <summary>What <see cref="Open"/> found, then what the background work ended with.</summary>
        public Outcome Result { get; private set; }
        internal int MinStraysForTests { get; set; } = MinStrays;
        internal ThreadPriority PriorityForTests { get; set; } = ThreadPriority.Lowest;

        /// <summary>Beside the shared table cache, not in it: that one deletes the folders of all other packs at start.</summary>
        public static string DefaultRoot()
        {
            string shared = Path.TrimEndingDirectorySeparator(Path.GetFullPath(SharedTableCache.DefaultRoot()));

            return string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CUO_SHARED_CACHE_DIR"))
                ? Path.Combine(Path.GetDirectoryName(shared), "art-layouts")
                : shared + "-art-layouts";
        }

        /// <summary>
        /// Points the pack's art at this pack's layout when a finished one is there. Call it before the first art read.
        /// Page contents are checked later, in the background work.
        /// </summary>
        public bool Open()
        {
            try
            {
                _packKey = SharedTableCache.PackKeyOf(_pack.PathOf("manifest.json"));
                Folder = Path.Combine(_root, _packKey + "-" + ArtLayout.Version);

                if (!File.Exists(Path.Combine(Folder, DoneFile)))
                {
                    return false;
                }

                _lock = SharedTableCache.OpenLock(Folder, exclusive: false);
                var files = ReadDone(); // again under the lock

                if (files == null || files.Any(f => !HasSize(f)) || !HashMatches(files.Find(f => f.Name == "sprites.bin")))
                {
                    Retire("its files do not match");
                    ReleaseLock();

                    return false;
                }

                _pack.UseArtDir(Folder);
                Result = Outcome.InUse;
                _files = files;

                return true;
            }
            catch (Exception e)
            {
                Log.Warn($"[art-layout] cannot use '{Folder}' ({e.Message}); art comes from the pack");
                ReleaseLock();

                return false;
            }
        }

        /// <summary>
        /// After the assets are loaded. A layout in use is compared with its hashes: when it is damaged, sprites come from the
        /// pack at once and the next start builds a new one. Without a layout, one is built after
        /// <paramref name="buildDelay"/> when the pack needs it.
        /// </summary>
        public void StartBackgroundWork(TimeSpan buildDelay)
        {
            if (Folder == null || _thread != null)
            {
                return;
            }

            if (Result == Outcome.InUse)
            {
                RunInBackground(Verify);

                return;
            }

            RunInBackground(() => _cancel.Token.WaitHandle.WaitOne(buildDelay) ? Outcome.Cancelled : Build());
        }

        /// <summary>Tests: waits for the background work.</summary>
        internal Outcome Wait()
        {
            _thread?.Join();

            return Result;
        }

        private void RunInBackground(Func<Outcome> work)
        {
            _thread = new Thread(() =>
            {
                try
                {
                    Result = work();
                }
                catch (OperationCanceledException)
                {
                    Result = Outcome.Cancelled;
                }
                catch (Exception e) // all: the client runs without a layout, but not past an exception on a thread
                {
                    Log.Warn($"[art-layout] '{Folder}': {e.Message}");
                    Result = Outcome.Failed;
                }

                try
                {
                    DeleteOthers();
                }
                catch (Exception e)
                {
                    Log.Trace($"[art-layout] old layouts not deleted: {e.Message}");
                }
            })
            {
                IsBackground = true,
                Name = "art layout",
                Priority = PriorityForTests
            };
            _thread.Start();
        }

        private Outcome Build()
        {
            string artDir = _pack.PathOf("art");
            var before = Stamp(artDir);
            var table = SpriteTable.Read(Path.Combine(artDir, "sprites.bin"));
            int strays = ArtLayout.Strays(table);

            if (strays < MinStraysForTests)
            {
                return Outcome.NotNeeded;
            }

            PageHeader page;
            using (AtlasPage.OpenChain(PackConst.PagePath(artDir, 0), out page))
            {
            }

            if (page.Format != PixelFormat.B5G5R5A1 || page.Width != page.Height)
            {
                return Outcome.Unsupported;
            }

            Directory.CreateDirectory(Folder);
            _lock ??= SharedTableCache.OpenLock(Folder, exclusive: false);

            FileStream building;

            try
            {
                building = new FileStream(Path.Combine(Folder, BuildLockFile), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return Outcome.BusyElsewhere;
            }

            using (building)
            {
                if (File.Exists(Path.Combine(Folder, DoneFile)))
                {
                    return Outcome.BusyElsewhere; // another client finished it since this one started
                }

                foreach (string temp in Directory.EnumerateFiles(Folder, ReplacingFile.TempPattern))
                {
                    File.Delete(temp); // a crashed builder's: this one holds the build lock
                }

                long packBytes = new DirectoryInfo(artDir).EnumerateFiles().Sum(f => f.Length);

                if (new DriveInfo(Path.GetFullPath(Folder)).AvailableFreeSpace < MinFreeBytes + packBytes * 3 / 2)
                {
                    Log.Info($"[art-layout] not built: less than {(MinFreeBytes + packBytes * 3 / 2) >> 20} MiB free");

                    return Outcome.NoSpace;
                }

                CheckPackArt(before);
                var clock = Stopwatch.StartNew();
                var plan = ArtLayout.Create(table, page.Width);
                ArtLayout.Build(artDir, plan, Folder, page.Width, page.MipCount, ChunkedFile.DefaultChunkBytes, _cancel.Token);

                // an update of the pack during the build: the layout may hold art of both versions
                if (SharedTableCache.PackKeyOf(_pack.PathOf("manifest.json")) != _packKey || !Stamp(artDir).SequenceEqual(before))
                {
                    throw new InvalidDataException("the pack changed during the build");
                }

                WriteDone(plan.Pages.Length);
                Log.Info($"[art-layout] built {plan.Pages.Length} pages in {clock.ElapsedMilliseconds} ms ({strays} sprites were out of place); used from the next start");

                return Outcome.Built;
            }
        }

        // Art that is not what the manifest lists (damaged, or an update that stopped half way) would stay in the layout after
        // the pack is repaired, since the layout is keyed by the manifest.
        private void CheckPackArt(List<(string Name, long Bytes, DateTime)> files)
        {
            var listed = _pack.Manifest.Files.ToDictionary(f => f.Path, f => f.Sha256, StringComparer.Ordinal);

            foreach (var (name, _, _) in files)
            {
                _cancel.Token.ThrowIfCancellationRequested();

                if (!listed.TryGetValue("art/" + name, out string sha))
                {
                    if (name == "sprites.bin" || name.StartsWith("page_", StringComparison.Ordinal))
                    {
                        throw new InvalidDataException($"art/{name} is not in the pack's manifest");
                    }
                }
                else if (HashOf(Path.Combine(_pack.PathOf("art"), name)) != sha)
                {
                    throw new InvalidDataException($"art/{name} is not the file the pack's manifest lists; no layout is built");
                }
            }
        }

        private static List<(string Name, long Bytes, DateTime Written)> Stamp(string dir) =>
            new DirectoryInfo(dir).EnumerateFiles().Select(f => (f.Name, f.Length, f.LastWriteTimeUtc)).OrderBy(f => f.Name, StringComparer.Ordinal).ToList();

        private readonly record struct DoneEntry(string Name, long Bytes, string Sha256);

        private string FirstLine => $"art-layout {ArtLayout.Version} {_packKey}";

        private void WriteDone(int pages)
        {
            var lines = new List<string> { FirstLine };

            foreach (string path in Enumerable.Range(0, pages).Select(p => PackConst.PagePath(Folder, p)).Append(Path.Combine(Folder, "sprites.bin")))
            {
                _cancel.Token.ThrowIfCancellationRequested();
                lines.Add($"{HashOf(path)} {new FileInfo(path).Length.ToString(CultureInfo.InvariantCulture)} {Path.GetFileName(path)}");
            }

            using var fs = ReplacingFile.Create(Path.Combine(Folder, DoneFile));
            fs.Write(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', lines) + "\n"));
            fs.Commit();
        }

        // null: written by another version, for another pack, or damaged
        private List<DoneEntry> ReadDone()
        {
            string[] lines = File.ReadAllLines(Path.Combine(Folder, DoneFile));

            if (lines.Length < 3 || lines[0] != FirstLine)
            {
                return null;
            }

            var res = new List<DoneEntry>(lines.Length - 1);

            for (int i = 1; i < lines.Length; i++)
            {
                string[] f = lines[i].Split(' ');
                string expected = i == lines.Length - 1 ? "sprites.bin" : Path.GetFileName(PackConst.PagePath(Folder, i - 1));

                if (f.Length != 3 || f[2] != expected || !long.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out long bytes))
                {
                    return null;
                }

                res.Add(new DoneEntry(f[2], bytes, f[0]));
            }

            return res;
        }

        private bool HasSize(DoneEntry f)
        {
            var info = new FileInfo(Path.Combine(Folder, f.Name));

            return info.Exists && info.Length == f.Bytes;
        }

        private bool HashMatches(DoneEntry f) => HashOf(Path.Combine(Folder, f.Name)) == f.Sha256;

        private static string HashOf(string path)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);

            return Convert.ToHexStringLower(SHA256.HashData(fs));
        }

        private Outcome Verify()
        {
            foreach (var f in _files)
            {
                _cancel.Token.ThrowIfCancellationRequested();

                if (!HasSize(f) || !HashMatches(f))
                {
                    _pack.ArtLayoutDamaged = true;
                    Retire($"{f.Name} is damaged");

                    return Outcome.Damaged;
                }
            }

            File.SetLastWriteTimeUtc(Path.Combine(Folder, SharedTableCache.LockFileName), DateTime.UtcNow); // for DeleteOthers

            return Outcome.InUse;
        }

        private void Retire(string why)
        {
            Log.Warn($"[art-layout] '{Folder}' is not used again: {why}. A new one is built.");
            File.Delete(Path.Combine(Folder, DoneFile));
        }

        // Keeps the layout used last of the other packs (a player who switches between two shards); deletes the rest unless
        // a client uses them.
        private void DeleteOthers()
        {
            if (!Directory.Exists(_root))
            {
                return;
            }

            var others = new DirectoryInfo(_root).EnumerateDirectories()
                .Where(d => !string.Equals(d.Name, Path.GetFileName(Folder), StringComparison.OrdinalIgnoreCase) && IsLayoutFolder(d.Name))
                .OrderByDescending(d => File.Exists(Path.Combine(d.FullName, DoneFile)))
                .ThenByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d.FullName, SharedTableCache.LockFileName)))
                .ToList();

            foreach (var d in others.Skip(1))
            {
                SharedTableCache.TryDeleteFolder(d.FullName);
            }
        }

        // <32 hex digits>-<version>: nothing else in the folder is ours to delete
        private static bool IsLayoutFolder(string name) =>
            name.Length > 33 && name[32] == '-' && name.AsSpan(0, 32).IndexOfAnyExcept("0123456789abcdef") < 0 && name.AsSpan(33).IndexOfAnyExceptInRange('0', '9') < 0;

        private void ReleaseLock()
        {
            _lock?.Dispose();
            _lock = null;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _cancel.Cancel();
            _thread?.Join(TimeSpan.FromSeconds(2)); // it stops within one page; a background thread does not hold up the exit
            ReleaseLock();
        }
    }
}
