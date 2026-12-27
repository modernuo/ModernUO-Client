using System.Security.Cryptography;
using Uo.Pack;

namespace Uo.Converter;

/// <summary>
/// The signing options of one command. They are taken before every other argument, and the keys are loaded before any
/// work starts, so a wrong password costs seconds. A command on a pack ends with <see cref="Complete"/>: a written pack is
/// signed, a verified one has its signature shown. --create-pack-key, --sign-only and --verify-files are whole commands
/// and end here.
/// </summary>
public sealed class PackSigningRun : IDisposable
{
    // Commands that write no pack, so there is nothing to sign.
    private static readonly string[] NothingToSign =
    [
        "--verify-only", "--gump-report", "--audio-report", "--export-layer-rules", "--export-light-classes",
        "--export-render-metadata", "--export-render-visual-defaults", "--draft-render-metadata", "--bench-bc7",
        "--bench-chunked", "--anim-report", "--compare-bodies", "--compare-indexed", "--filter-ref",
    ];

    private readonly string _pack;
    private readonly List<ECDsa> _keys = [];
    private readonly List<(long Size, byte[] Sha256)> _secrets = [];
    private bool _verifyOnly;
    private string? _expected;

    // Both as the command found them: a conversion removes the signature before it changes the first file.
    private bool _wasSigned;
    private byte[]? _previous;

    private PackSigningRun(string pack) => _pack = pack;

    /// <summary>Takes the signing options out of <paramref name="options"/>; <paramref name="args"/> is the rest. False:
    /// the command ends here, with <paramref name="exit"/> (it was one of the whole commands, or it was refused).</summary>
    public static bool TryStart(IReadOnlyList<CommandLine.Option> options, out string[] args, out PackSigningRun run, out int exit)
    {
        run = null!;
        args = [];
        exit = 1;
        var rest = new List<string>();
        var names = new HashSet<string>();
        var keyFiles = new List<string>();
        string? create = null, passwordFile = null, expected = null, pack = null, only = null;
        bool noPassword = false, signOnly = false, verifyFiles = false;
        PackSigningRun? started = null;
        try
        {
            foreach (var (name, values) in options)
            {
                switch (name)
                {
                    case "--create-pack-key": create = values[0]; break;
                    case "--sign-key": keyFiles.Add(values[0]); break;
                    case "--sign-key-password-file": passwordFile = values[0]; break;
                    case "--no-key-password": noPassword = true; break;
                    case "--sign-only": signOnly = true; break;
                    case "--verify-files": verifyFiles = true; break;
                    case "--expect-key": expected = values[0]; break;
                    default:
                        if (name == "--out") pack = values[0];
                        if (name == "--only") only = values[0];
                        if (!names.Add(name) && NothingToSign.Contains(name) && name != "--verify-only")
                            throw new PackKeyException($"{name} is given twice");
                        rest.Add(name);
                        rest.AddRange(values);
                        break;
                }
            }

            RefuseIgnored(names, keyFiles.Count > 0 || expected != null || signOnly || verifyFiles);
            if (noPassword && passwordFile != null)
                throw new PackKeyException("--no-key-password and --sign-key-password-file exclude each other");
            if (create != null)
            {
                if (rest.Count > 0 || keyFiles.Count > 0 || signOnly || verifyFiles || expected != null)
                    throw new PackKeyException("--create-pack-key stands alone");
                Console.WriteLine(PackKeys.Create(create, passwordFile, noPassword));
                exit = 0;
                return false;
            }
            if (keyFiles.Count == 0 && (noPassword || passwordFile != null))
                throw new PackKeyException("a password option without --sign-key or --create-pack-key");
            if (keyFiles.Count > 2)
                throw new PackKeyException("--sign-key is given at most twice");

            if (expected != null && !IsFingerprint(expected))
                throw new PackKeyException($"--expect-key takes a fingerprint, p256:<64 hex>, not {expected}");
            started = new PackSigningRun(pack ?? "")
            {
                _verifyOnly = names.Contains("--verify-only"), _expected = expected,
            };
            if (signOnly || verifyFiles)
            {
                string command = signOnly ? "--sign-only" : "--verify-files";
                if (signOnly && verifyFiles || names.Count != 1 || !names.Contains("--out"))
                    throw new PackKeyException($"{command} takes --out <pack dir> and no other command or stage");
                if (signOnly && (keyFiles.Count == 0 || expected != null))
                    throw new PackKeyException("--sign-only takes --sign-key, and no --expect-key");
                if (verifyFiles && keyFiles.Count > 0)
                    throw new PackKeyException("--verify-files writes nothing and takes no --sign-key");
                if (signOnly) PublishedPacks.EnsureOutputDir(started._pack); // before a password is asked for
            }
            else if (expected != null && !started._verifyOnly)
                throw new PackKeyException("--expect-key goes with --verify-only or --verify-files");

            if (keyFiles.Count > 0)
                started.LoadKeys(names, keyFiles, passwordFile, noPassword);
            started.Remember();

            if (signOnly || verifyFiles)
            {
                exit = signOnly ? started.Sign() : started.VerifyFiles();
                started.Dispose();
                return false;
            }

            // These stages add to the manifest's list instead of listing the folder again, so a folder that does not fit
            // it could not be signed afterwards: found now, nothing has changed.
            if (keyFiles.Count > 0 && only?.Split(',').Any(KeepsTheList) == true && Directory.Exists(started._pack) &&
                (exit = started.CompareBeforeChange()) != 0)
            {
                started.Dispose();
                return false;
            }

            args = rest.ToArray();
            run = started;
            exit = 0;
            return true;
        }
        catch (Exception e) when (e is PackKeyException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            started?.Dispose();
            Console.Error.WriteLine(e.Message);
            exit = 1;
            return false;
        }
    }

    private static bool KeepsTheList(string stage) => stage is "render-clips" or "render-poses" or "render-profiles" or "render-placement-patches";

    /// <summary>A command that writes one report or export and ends would drop these without a word.</summary>
    private static void RefuseIgnored(HashSet<string> names, bool signing)
    {
        if (names.Contains("--anims-only") && names.Contains("--only"))
            throw new PackKeyException("--anims-only and --only exclude each other");
        var commands = NothingToSign.Where(n => n != "--verify-only" && names.Contains(n)).ToArray();
        if (commands.Length == 0) return;
        if (commands.Length > 1)
            throw new PackKeyException($"{commands[0]} and {commands[1]} are two commands; give one");
        if (signing || names.Contains("--verify-only") || names.Contains("--only") || names.Contains("--anims-only"))
            throw new PackKeyException($"{commands[0]} writes no pack: it takes no --only, --anims-only, --verify-only, --sign-key or --expect-key");
    }

    private void LoadKeys(HashSet<string> names, List<string> keyFiles, string? passwordFile, bool noPassword)
    {
        if (names.Contains("--verify-only"))
            throw new PackKeyException("--sign-key does not go with --verify-only, which writes no pack");
        if (_pack.Length == 0)
            throw new PackKeyException("--sign-key needs --out <pack dir>");
        // The conversion lists every file of its output: a secret in there would be published with the pack.
        string pack = PublishedPacks.Canonical(_pack);
        string[] secrets = passwordFile == null ? [.. keyFiles] : [.. keyFiles, passwordFile];
        foreach (string file in secrets)
            if (PublishedPacks.IsSameOrUnder(PublishedPacks.Canonical(file), pack))
                throw new PackKeyException($"{file} is inside the pack {_pack}; keep keys and passwords outside");

        var seen = new HashSet<string>();
        foreach (string file in keyFiles)
        {
            var key = PackKeys.Load(file, passwordFile, noPassword);
            _keys.Add(key);
            if (!seen.Add(PackSignature.Fingerprint(key.ExportSubjectPublicKeyInfo())))
                throw new PackKeyException("--sign-key names the same key twice");
        }

        // A copy or a hard link of one of these has its bytes, wherever it lies and whatever its name is.
        foreach (string file in secrets)
        {
            using var stream = File.OpenRead(file);
            _secrets.Add((stream.Length, SHA256.HashData(stream)));
        }
    }

    /// <summary>The first of these files that holds the bytes of a key or password file of this command; null when none
    /// does, and always without a key. Names that are null are skipped.</summary>
    public string? FindSecret(IEnumerable<string?> files)
    {
        if (_secrets.Count == 0) return null;
        foreach (string? file in files)
        {
            if (file == null) continue;
            using var stream = File.OpenRead(file);
            long length = stream.Length;
            if (!_secrets.Any(s => s.Size == length)) continue;
            byte[] sha256 = SHA256.HashData(stream);
            if (_secrets.Any(s => s.Size == length && s.Sha256.AsSpan().SequenceEqual(sha256))) return file;
        }
        return null;
    }

    /// <summary>Every file in the folder, those that no manifest lists too: the folder is what gets handed out.</summary>
    private bool HoldsASecret()
    {
        var all = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false, MaxRecursionDepth = 16 };
        if (FindSecret(Directory.EnumerateFiles(_pack, "*", all)) is not { } found) return false;
        Console.Error.WriteLine($"not signed: {Path.GetRelativePath(_pack, found)} in {_pack} is a copy of, or a link to, a key or password file of this command; do not publish this folder");
        return true;
    }

    private static bool IsFingerprint(string text) =>
        text.Length == 69 && text.StartsWith("p256:", StringComparison.Ordinal) && text.AsSpan(5).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;

    private string SignaturePath => Path.Combine(_pack, PackSignature.FileName);

    private void Remember()
    {
        if (_pack.Length == 0 || !File.Exists(SignaturePath)) return;
        _wasSigned = true;
        if (_keys.Count > 0) _previous = ReadSignature();
    }

    // One byte more than a signature file may have, so that a larger one is still seen as damaged.
    private byte[] ReadSignature()
    {
        using var file = File.OpenRead(SignaturePath);
        var bytes = new byte[PackSignature.MaxFileBytes + 1];
        return bytes[..file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false)];
    }

    /// <summary>The last step of a command on a pack: signs it when a key was given and the command passed; a
    /// --verify-only run shows the signature.</summary>
    public int Complete(int exit)
    {
        if (_keys.Count > 0) return exit == 0 ? Sign() : exit;
        if (!_verifyOnly) return exit;
        try
        {
            var snapshot = ReadManifest();
            return ShowSignature(snapshot.Sha256) || exit != 0 ? exit : 2;
        }
        catch (Exception e) when (Unreadable(e))
        {
            Console.Error.WriteLine(e.Message);
            return exit != 0 ? exit : 1;
        }
    }

    private ManifestSnapshot ReadManifest() => ManifestFileIo.ReadSnapshot(Path.Combine(_pack, PackOutputFiles.ManifestFile));

    private static bool Unreadable(Exception e) =>
        e is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException;

    private PackFileReport CompareFiles(Manifest manifest) => PackFileCheck.Run(_pack, manifest, _ => false, CancellationToken.None);

    private static string Describe(PackFileReport files) =>
        $"{files.Problems} file(s) differ from the manifest, the first is {files.FirstProblem}";

    // The converter's rule for a manifest. A pack whose files fit a manifest it would not write is no usable pack.
    private static bool Usable(Manifest manifest, out string problem)
    {
        try
        {
            RenderMetadataConvert.ValidateManifest(manifest);
            problem = "";
            return true;
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException)
        {
            problem = $"{PackOutputFiles.ManifestFile}: {e.Message}";
            return false;
        }
    }

    /// <summary>0 when the folder could be signed as it is, else the exit code, with the reason printed.</summary>
    private int CompareBeforeChange()
    {
        try
        {
            if (HoldsASecret())
            {
                // As Sign() does. A published pack is immutable: there the command is only refused.
                if (PublishedPacks.FindProtectedRoot(_pack) == null) PackOutputFiles.DeleteSignature(_pack);
                return 2;
            }
            string path = Path.Combine(_pack, PackOutputFiles.ManifestFile);
            var manifest = File.Exists(path) ? ReadManifest().Manifest : new Manifest();
            if (!Usable(manifest, out string problem))
            {
                Console.Error.WriteLine($"nothing was changed: {problem}");
                return 2;
            }
            var files = CompareFiles(manifest);
            if (files.State == PackFileState.Match) return 0;
            Console.Error.WriteLine($"nothing was changed: {Describe(files)}, so the result could not be signed");
            return 2;
        }
        catch (Exception e) when (Unreadable(e))
        {
            Console.Error.WriteLine($"nothing was changed: {e.Message}");
            return 1;
        }
    }

    /// <summary>--verify-files: the files and the signature, with no install and the code the client uses.</summary>
    private int VerifyFiles()
    {
        try
        {
            var snapshot = ReadManifest();
            if (!Usable(snapshot.Manifest, out string problem))
            {
                Console.Error.WriteLine(problem);
                return 2;
            }
            var files = CompareFiles(snapshot.Manifest);
            if (files.State == PackFileState.Match) Console.WriteLine($"files: all {snapshot.Manifest.Files.Count} match the manifest");
            else Console.Error.WriteLine(Describe(files));
            return ShowSignature(snapshot.Sha256) && files.State == PackFileState.Match ? 0 : 2;
        }
        catch (Exception e) when (Unreadable(e))
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }

    /// <summary>Prints who signed. False: the expected key did not sign this manifest, or without one, the pack holds a
    /// signature that is damaged or does not fit. An unsigned pack is a normal pack.</summary>
    private bool ShowSignature(byte[] manifestSha256)
    {
        if (!File.Exists(SignaturePath))
        {
            Console.WriteLine("signature: none, the pack is unsigned");
            if (_expected == null) return true;
            Console.Error.WriteLine($"expected a signature by {_expected}: the pack is unsigned");
            return false;
        }

        byte[] bytes = ReadSignature();
        var named = PackSignature.NamedKeys(bytes);
        bool fits = true;
        foreach (string key in named)
        {
            bool valid = PackSignature.Verify(manifestSha256, bytes, [key]).State == PackSignatureState.Valid;
            fits &= valid;
            Console.WriteLine(valid ? $"signature: by {key}" : $"signature: names {key} and does not fit this manifest");
        }
        if (named.Count == 0)
        {
            var state = PackSignature.Verify(manifestSha256, bytes, []).State;
            fits = state == PackSignatureState.Unsigned;
            Console.WriteLine(fits ? "signature: none of a known kind" : "signature: manifest.sig is damaged");
        }

        if (_expected == null) return fits;
        var result = PackSignature.Verify(manifestSha256, bytes, [_expected]);
        if (result.State == PackSignatureState.Valid) return true;
        Console.Error.WriteLine($"expected a signature by {_expected}: {result.State}");
        return false;
    }

    /// <summary>True when <paramref name="signature"/> holds good signatures of these keys and no other: signing again
    /// would only change its random numbers.</summary>
    private bool Holds(byte[] signature, byte[] manifestSha256)
    {
        if (PackSignature.NamedKeys(signature).Count != _keys.Count) return false;
        foreach (var key in _keys)
            if (PackSignature.Verify(manifestSha256, signature, [PackSignature.Fingerprint(key.ExportSubjectPublicKeyInfo())]).State != PackSignatureState.Valid)
                return false;
        return true;
    }

    private int Sign()
    {
        try
        {
            // First: a folder with a secret in it gets no signature and keeps none.
            if (HoldsASecret())
            {
                PackOutputFiles.DeleteSignature(_pack);
                return 2;
            }
            var snapshot = ReadManifest();
            if (!Usable(snapshot.Manifest, out string problem))
            {
                Console.Error.WriteLine($"not signed: {problem}");
                return 2;
            }
            // Whatever the command verified, a signature goes only on a manifest that fits every file of the folder.
            var files = CompareFiles(snapshot.Manifest);
            if (files.State != PackFileState.Match)
            {
                Console.Error.WriteLine($"not signed: {Describe(files)}");
                return 2;
            }

            ReplacingFile.WriteAllBytes(SignaturePath,
                _previous != null && Holds(_previous, snapshot.Sha256) ? _previous : PackSignature.Sign(snapshot.Sha256, _keys));
            foreach (var key in _keys)
                Console.WriteLine($"signed with {PackSignature.Fingerprint(key.ExportSubjectPublicKeyInfo())}");
            return 0;
        }
        catch (Exception e) when (Unreadable(e))
        {
            Console.Error.WriteLine($"not signed: {e.Message}");
            return 1;
        }
    }

    /// <summary>Says when the command leaves a pack that was signed without its signature, however it ended.</summary>
    public void Dispose()
    {
        if (_wasSigned && !File.Exists(SignaturePath))
            Console.WriteLine("the pack is now unsigned: its signature was removed (sign it with --sign-key, or later with --sign-only)");
        _wasSigned = false;
        foreach (var key in _keys) key.Dispose();
        _keys.Clear();
    }
}
