using System.Security.Cryptography;
using Uo.Pack;

namespace Uo.Converter;

/// <summary>
/// The signing options of one command. They are taken before every other argument, and the keys are loaded before any
/// work starts, so a wrong password costs seconds. A command that wrote a pack ends with <see cref="Complete"/>.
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

    private PackSigningRun(string pack) => _pack = pack;

    /// <summary>Takes the signing options out of <paramref name="args"/>. False: the command ends here, with
    /// <paramref name="exit"/> (it created a key, or it was refused).</summary>
    public static bool TryStart(ref string[] args, out PackSigningRun run, out int exit)
    {
        run = null!;
        exit = 1;
        var rest = new List<string>(args.Length);
        var keyFiles = new List<string>();
        string? create = null, passwordFile = null;
        bool noPassword = false;
        PackSigningRun? started = null;
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                string option = args[i];
                string Value(string[] all) => i + 1 < all.Length && !all[i + 1].StartsWith("--", StringComparison.Ordinal)
                    ? all[++i]
                    : throw new PackKeyException($"{option} needs a value");
                switch (option)
                {
                    case "--create-pack-key" when create == null: create = Value(args); break;
                    case "--sign-key": keyFiles.Add(Value(args)); break;
                    case "--sign-key-password-file" when passwordFile == null: passwordFile = Value(args); break;
                    case "--no-key-password": noPassword = true; break;
                    case "--create-pack-key" or "--sign-key-password-file": throw new PackKeyException($"{option} is given twice");
                    default: rest.Add(option); break;
                }
            }

            if (noPassword && passwordFile != null)
                throw new PackKeyException("--no-key-password and --sign-key-password-file exclude each other");
            if (create != null)
            {
                if (rest.Count > 0 || keyFiles.Count > 0)
                    throw new PackKeyException($"--create-pack-key stands alone, not with {rest.FirstOrDefault() ?? "--sign-key"}");
                Console.WriteLine(PackKeys.Create(create, passwordFile, noPassword));
                exit = 0;
                return false;
            }
            if (keyFiles.Count == 0 && (noPassword || passwordFile != null))
                throw new PackKeyException("a password option without --sign-key or --create-pack-key");
            if (keyFiles.Count > 2)
                throw new PackKeyException("--sign-key is given at most twice");

            int at = rest.LastIndexOf("--out");
            started = new PackSigningRun(at >= 0 && at + 1 < rest.Count ? rest[at + 1] : "");
            if (keyFiles.Count > 0)
                started.LoadKeys(rest, keyFiles, passwordFile, noPassword);

            args = rest.ToArray();
            run = started;
            exit = 0;
            return true;
        }
        catch (Exception e) when (e is PackKeyException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            started?.Dispose();
            Console.Error.WriteLine(e.Message);
            return false;
        }
    }

    private void LoadKeys(List<string> rest, List<string> keyFiles, string? passwordFile, bool noPassword)
    {
        if (rest.FirstOrDefault(NothingToSign.Contains) is { } option)
            throw new PackKeyException($"--sign-key does not go with {option}, which writes no pack");
        if (_pack.Length == 0)
            throw new PackKeyException("--sign-key needs --out <pack dir>");
        // The conversion lists every file of its output: a secret in there would be published with the pack.
        string pack = PublishedPacks.Canonical(_pack);
        foreach (string file in passwordFile == null ? keyFiles : [.. keyFiles, passwordFile])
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
    }

    /// <summary>The last step of a command on a pack: signs it when a key was given and the command passed.</summary>
    public int Complete(int exit) => exit != 0 || _keys.Count == 0 ? exit : Sign();

    private int Sign()
    {
        try
        {
            var snapshot = ManifestFileIo.ReadSnapshot(Path.Combine(_pack, PackOutputFiles.ManifestFile));
            // Whatever the command verified, a signature goes only on a manifest that fits every file of the folder.
            var files = PackFileCheck.Run(_pack, snapshot.Manifest, _ => false, CancellationToken.None);
            if (files.State != PackFileState.Match)
            {
                Console.Error.WriteLine($"not signed: {files.Problems} file(s) differ from the manifest, the first is {files.FirstProblem}");
                return 2;
            }

            ReplacingFile.WriteAllBytes(Path.Combine(_pack, PackSignature.FileName), PackSignature.Sign(snapshot.Sha256, _keys));
            foreach (var key in _keys)
                Console.WriteLine($"signed with {PackSignature.Fingerprint(key.ExportSubjectPublicKeyInfo())}");
            return 0;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException)
        {
            Console.Error.WriteLine($"not signed: {e.Message}");
            return 1;
        }
    }

    public void Dispose()
    {
        foreach (var key in _keys) key.Dispose();
        _keys.Clear();
    }
}
