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
/// are optional and used as soon as they exist. manifest.json, the signature and files that a system or a writer leaves
/// behind are no part of a pack.
/// </summary>
public static class PackFileCheck
{
    private const int BlockBytes = 1 << 20;

    private static readonly StringComparer Paths =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>The files that are hashed at every check, because changing them gives an advantage in play: all but the
    /// animations, gumps, text and audio.</summary>
    public static bool AlwaysHashed(string path) =>
        !(path.StartsWith("anim/", StringComparison.Ordinal) || path.StartsWith("gumps/", StringComparison.Ordinal) ||
          path.StartsWith("text/", StringComparison.Ordinal) || path.StartsWith("audio/", StringComparison.Ordinal));

    /// <summary>The files of a pack folder with their sizes and times, from one listing of the folder.</summary>
    public static List<PackFileStamp> List(string root)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        int prefix = Path.EndsInDirectorySeparator(full) ? full.Length : full.Length + 1;
        // Hidden files are read by name like any other, so none is skipped.
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false, MaxRecursionDepth = 16 };

        var list = new List<PackFileStamp>();
        foreach (var file in new DirectoryInfo(full).EnumerateFiles("*", options))
        {
            string path = file.FullName[prefix..].Replace('\\', '/');
            if (NoPartOfAPack(path)) continue;
            // A link is listed with its own size and time; the client reads the target's.
            var read = (file.Attributes & FileAttributes.ReparsePoint) != 0 &&
                       file.ResolveLinkTarget(returnFinalTarget: true) is FileInfo { Exists: true } target ? target : file;
            list.Add(new(path, read.Length, read.LastWriteTimeUtc.Ticks));
        }
        return list;
    }

    /// <summary>
    /// Checks every file of <paramref name="m"/> and looks for others. <paramref name="skipHash"/> is asked only for a
    /// file outside <see cref="AlwaysHashed"/> that has the manifest's size; true takes it as unchanged. A file that cannot
    /// be read is a problem, not an error.
    /// </summary>
    /// <exception cref="OperationCanceledException">Cancelled: there is no result.</exception>
    public static PackFileReport Run(string root, Manifest m, Func<PackFileStamp, bool> skipHash, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var found = new Dictionary<string, PackFileStamp>(Paths);
        var extra = new List<string>();
        foreach (var stamp in List(root))
            if (!found.TryAdd(stamp.Path, stamp))
                extra.Add(stamp.Path);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var block = new byte[BlockBytes];
        var listed = new HashSet<string>(Paths);
        var problems = new List<string>();

        foreach (var file in m.Files)
        {
            ct.ThrowIfCancellationRequested();
            string path = file?.Path ?? "";
            if (PackOutputFiles.IsSignature(path)) continue;
            listed.Add(path);
            // Only a path the listing gave is opened, so a manifest cannot name a file outside the pack.
            if (!found.TryGetValue(path, out var stamp) || stamp.Size != file!.Size ||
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

    private static bool NoPartOfAPack(string path)
    {
        var name = Path.GetFileName(path.AsSpan());
        return path == PackOutputFiles.ManifestFile || PackOutputFiles.IsSignature(path) || ReplacingFile.IsTempFile(path) ||
               name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase) ||
               name.Equals(".DS_Store", StringComparison.OrdinalIgnoreCase);
    }

    private static bool Matches(string path, string sha256, IncrementalHash hash, byte[] block, CancellationToken ct)
    {
        Span<byte> actual = stackalloc byte[SHA256.HashSizeInBytes];
        try
        {
            // Sharing everything: a patcher is never blocked.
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
