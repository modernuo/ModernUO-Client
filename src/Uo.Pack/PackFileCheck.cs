using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Uo.Pack;

/// <summary>The values are the state byte of the pack report packet.</summary>
public enum PackFileState { NotChecked, Running, Match, Differ }

/// <param name="Problems">Files that differ, are missing or are not in the manifest.</param>
/// <param name="FirstProblem">The path of the first of them, null when there is none.</param>
public sealed record PackFileReport(PackFileState State, int Problems, string? FirstProblem);

/// <param name="Path">Relative to the pack's root, with '/'.</param>
public readonly record struct PackFileStamp(string Path, long Size, long WrittenUtcTicks);

/// <summary>
/// Compares a pack folder with its manifest. A file that the manifest does not name counts too: several files of a pack
/// are optional and used as soon as they exist. <see cref="PackOutputFiles.IsNoPartOfAPack"/> says what is not counted.
/// Links are followed, as the client follows them when it reads: the report is about the bytes the client uses.
/// </summary>
public static class PackFileCheck
{
    private const int BlockBytes = 1 << 20;

    // Folder levels below the root. A pack has three; what lies deeper is a problem, never left out in silence.
    private const int MaxDepth = 16;

    private static readonly StringComparer Paths =
        StringComparer.FromComparison(PublishedPacks.PathComparisonFor(OperatingSystem.IsWindows(), OperatingSystem.IsMacOS()));

    /// <summary>The files that are hashed at every check, because changing them gives an advantage in play: all but the
    /// animations, gumps, text and audio.</summary>
    public static bool AlwaysHashed(string path) =>
        !(path.StartsWith("anim/", StringComparison.Ordinal) || path.StartsWith("gumps/", StringComparison.Ordinal) ||
          path.StartsWith("text/", StringComparison.Ordinal) || path.StartsWith("audio/", StringComparison.Ordinal));

    /// <summary>The files of a pack folder with their sizes and times, from one listing of the folder.</summary>
    /// <exception cref="IOException">A part of the folder could not be listed: what is there is not known.</exception>
    public static List<PackFileStamp> List(string root)
    {
        var (files, unlisted) = Listing(root);
        return unlisted.Count == 0 ? files : throw new IOException($"cannot list {unlisted[0]} in {root}");
    }

    /// <summary>The files, and the paths of everything that could not be listed ("." for the root): folders that cannot be
    /// read, that lie too deep or that a link leads back into, and entries without readable metadata.</summary>
    private static (List<PackFileStamp> Files, List<string> Unlisted) Listing(string root)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        // Hidden files are read by name like any other, so none is skipped.
        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
        var files = new List<PackFileStamp>();
        var unlisted = new List<string>();
        // Real: where this folder and those above it are, so that a link back into one of them ends the walk.
        var folders = new Stack<(DirectoryInfo Folder, string Prefix, string[] Real)>();
        folders.Push((new DirectoryInfo(full), "", [full]));

        while (folders.TryPop(out var next))
        {
            var (folder, prefix, real) = next;
            try
            {
                foreach (var entry in folder.EnumerateFileSystemInfos("*", options))
                {
                    string path = prefix + entry.Name;
                    try
                    {
                        bool link = (entry.Attributes & FileAttributes.ReparsePoint) != 0;
                        if (entry is DirectoryInfo sub)
                        {
                            string? target = link ? sub.ResolveLinkTarget(returnFinalTarget: true)?.FullName : null;
                            if (real.Length > MaxDepth || target != null && LeadsBack(real, target))
                                unlisted.Add(path);
                            else
                                folders.Push((sub, path + "/", [.. real, target ?? Path.Combine(real[^1], sub.Name)]));
                        }
                        else if (!PackOutputFiles.IsNoPartOfAPack(path))
                        {
                            // A link is listed with its own size and time; the client reads the target's.
                            var file = (FileInfo)entry;
                            var read = link && file.ResolveLinkTarget(returnFinalTarget: true) is FileInfo { Exists: true } t ? t : file;
                            files.Add(new(path, read.Length, read.LastWriteTimeUtc.Ticks));
                        }
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { unlisted.Add(path); }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                unlisted.Add(prefix.Length == 0 ? "." : prefix[..^1]);
            }
        }

        unlisted.Sort(StringComparer.Ordinal);
        return (files, unlisted);
    }

    // A loop, not a lambda: its closure would be a type under this class's name, which the release guard reads as a checker.
    private static bool LeadsBack(string[] real, string target)
    {
        foreach (string above in real)
            if (PublishedPacks.IsSameOrUnder(above, target))
                return true;
        return false;
    }

    /// <summary>
    /// Checks every file of <paramref name="m"/> and looks for others. <paramref name="skipHash"/> is asked only for a
    /// file outside <see cref="AlwaysHashed"/> that has the manifest's size; true takes it as unchanged. A file that cannot
    /// be read or listed is a problem, not an error, and so is a manifest without its list of files.
    /// </summary>
    /// <param name="listing">When given, receives every file that was listed, as <see cref="List"/> gives them.</param>
    /// <exception cref="OperationCanceledException">Cancelled: there is no result.</exception>
    public static PackFileReport Run(string root, Manifest m, Func<PackFileStamp, bool> skipHash, CancellationToken ct,
        List<PackFileStamp>? listing = null)
    {
        ct.ThrowIfCancellationRequested();
        if (m.Files == null) return new(PackFileState.Differ, 1, PackOutputFiles.ManifestFile);
        var found = new Dictionary<string, PackFileStamp>(Paths);
        var extra = new List<string>();
        var (files, problems) = Listing(root); // what could not be listed comes first
        listing?.AddRange(files);
        foreach (var stamp in files)
            if (!found.TryAdd(stamp.Path, stamp))
                extra.Add(stamp.Path);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var block = new byte[BlockBytes];
        var listed = new HashSet<string>(Paths);

        foreach (var file in m.Files)
        {
            ct.ThrowIfCancellationRequested();
            if (file?.Path is not { } path)
            {
                problems.Add(PackOutputFiles.ManifestFile);
                continue;
            }
            if (PackOutputFiles.IsNoPartOfAPack(path)) continue;
            listed.Add(path);
            // Only a path the listing gave is opened: a manifest cannot name a path outside the listing.
            if (!found.TryGetValue(path, out var stamp) || stamp.Size != file.Size ||
                !((!AlwaysHashed(stamp.Path) && skipHash(stamp)) || Matches(Path.Combine(root, stamp.Path), file.Sha256 ?? "", hash, block, ct)))
                problems.Add(path);
        }

        foreach (string path in found.Keys)
            if (!listed.Contains(path))
                extra.Add(path);
        extra.Sort(StringComparer.Ordinal);
        problems.AddRange(extra);

        return problems.Count == 0
            ? new(PackFileState.Match, 0, null)
            : new(PackFileState.Differ, problems.Count, problems[0]);
    }

    private static bool Matches(string path, string sha256, IncrementalHash hash, byte[] block, CancellationToken ct)
    {
        Span<byte> actual = stackalloc byte[SHA256.HashSizeInBytes];
        try
        {
            // All sharing: a patcher can write, delete or File.Replace the file meanwhile. On Windows File.Move with
            // overwrite onto it still fails while it is open.
            using SafeFileHandle file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                FileOptions.SequentialScan);
            long offset = 0;
            for (int read; (read = RandomAccess.Read(file, block, offset)) > 0; offset += read)
            {
                ct.ThrowIfCancellationRequested();
                hash.AppendData(block, 0, read);
            }

            hash.GetHashAndReset(actual);
            Span<byte> expected = stackalloc byte[SHA256.HashSizeInBytes];
            return Convert.FromHexString(sha256, expected, out _, out int written) == System.Buffers.OperationStatus.Done &&
                   written == expected.Length && actual.SequenceEqual(expected);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Drops what a half-read file left in the hash.
            hash.GetHashAndReset(actual);
            return false;
        }
    }
}
