using System.Security.Cryptography;
using System.Text;
using Uo.Pack;

namespace Uo.Converter;

/// <summary>A refusal about a key, a password or a signature. The message is for the person who runs the command and holds
/// neither a password nor any part of a key.</summary>
public sealed class PackKeyException(string message) : Exception(message);

/// <summary>A shard's own signing key: a password-protected PEM file outside any pack and repository. The password comes
/// from a file, the environment or the console, never from an argument, which other processes can read.</summary>
public static class PackKeys
{
    public const string PasswordVariable = "UO_PACK_KEY_PASSWORD";

    private const int MaxFileBytes = 64 * 1024, Iterations = 600_000;

    /// <summary>Asks for a password without showing it; null when there is no console, so that automation never waits.</summary>
    public static Func<string, string?> Prompt = AskConsole;

    /// <summary>Writes a new P-256 key and returns its fingerprint. Never overwrites.</summary>
    public static string Create(string path, string? passwordFile, bool noPassword)
    {
        string full = Path.GetFullPath(path);
        RefusePlace(full);

        string? password = noPassword ? null : Password(passwordFile, "New password for the key: ");
        if (password != null && passwordFile == null && !FromEnvironment() && Prompt("The same password again: ") != password)
            throw new PackKeyException("the two passwords differ");

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string pem = password == null
            ? key.ExportPkcs8PrivateKeyPem()
            : key.ExportEncryptedPkcs8PrivateKeyPem(password, new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, Iterations));

        PackOutputFiles.WriteNewPrivate(full, Encoding.ASCII.GetBytes(pem));
        return PackSignature.Fingerprint(key.ExportSubjectPublicKeyInfo());
    }

    /// <summary>The private key of a PEM file. The caller disposes it.</summary>
    public static ECDsa Load(string path, string? passwordFile, bool noPassword)
    {
        if (new FileInfo(path) is not { Exists: true, Length: <= MaxFileBytes })
            throw new PackKeyException($"{path}: no key file");
        if (PrivateBlock(File.ReadAllText(path)) is not var (block, encrypted))
            throw new PackKeyException($"{path}: no private key in PEM form (as --create-pack-key writes it)");
        if (encrypted && noPassword)
            throw new PackKeyException($"{path}: the key has a password, --no-key-password does not fit it");
        if (!encrypted && !noPassword)
            throw new PackKeyException($"{path}: the key has no password; say so with --no-key-password");

        var key = ECDsa.Create();
        try
        {
            if (encrypted) key.ImportFromEncryptedPem(block, Password(passwordFile, $"Password of {Path.GetFileName(path)}: "));
            else key.ImportFromPem(block);
            PackSignature.Sign(new byte[SHA256.HashSizeInBytes], [key]); // a P-256 key that can sign, before a long conversion
            return key;
        }
        catch (Exception e) when (e is CryptographicException or ArgumentException or PlatformNotSupportedException)
        {
            key.Dispose();
            throw new PackKeyException(encrypted && e is CryptographicException
                ? $"{path}: wrong password, or the file is damaged"
                : $"{path}: not a P-256 private key");
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    private static (string Block, bool Encrypted)? PrivateBlock(string text)
    {
        for (ReadOnlySpan<char> rest = text; PemEncoding.TryFind(rest, out var found); rest = rest[found.Location.End..])
        {
            var label = rest[found.Label];
            if (label is "ENCRYPTED PRIVATE KEY") return (rest[found.Location].ToString(), true);
            if (label is "PRIVATE KEY" or "EC PRIVATE KEY") return (rest[found.Location].ToString(), false);
        }
        return null;
    }

    private static bool FromEnvironment() => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(PasswordVariable));

    private static string Password(string? passwordFile, string question)
    {
        string? password = passwordFile != null ? File.ReadAllText(passwordFile).TrimEnd('\r', '\n')
            : FromEnvironment() ? Environment.GetEnvironmentVariable(PasswordVariable)
            : Prompt(question);
        if (password == null)
            throw new PackKeyException($"no password: set {PasswordVariable}, give --sign-key-password-file <file>, or say --no-key-password");
        if (password.Length == 0)
            throw new PackKeyException("the password is empty; for a key without one say --no-key-password");
        return password;
    }

    private static string? AskConsole(string question)
    {
        if (Console.IsInputRedirected) return null;
        Console.Error.Write(question);
        var typed = new StringBuilder();
        for (ConsoleKeyInfo key; (key = Console.ReadKey(intercept: true)).Key != ConsoleKey.Enter;)
            if (key.Key != ConsoleKey.Backspace)
            {
                if (key.KeyChar != '\0') typed.Append(key.KeyChar);
            }
            else if (typed.Length > 0) typed.Length--;
        Console.Error.WriteLine();
        return typed.ToString();
    }

    /// <summary>A key must not end up in something that is handed out.</summary>
    private static void RefusePlace(string full)
    {
        if (File.Exists(full) || Directory.Exists(full))
            throw new PackKeyException($"{full} exists; a key is never overwritten");
        string folder = Path.GetDirectoryName(full) ?? throw new PackKeyException($"{full} names no file");
        try
        {
            if (PublishedPacks.FindProtectedRoot(folder) is { } root)
                throw new PackKeyException($"{full} is under the published packs root {root}");
            for (var d = new DirectoryInfo(PublishedPacks.Canonical(folder)); d != null; d = d.Parent)
            {
                if (File.Exists(Path.Combine(d.FullName, PackOutputFiles.ManifestFile)))
                    throw new PackKeyException($"{full} is inside a pack ({d.FullName})");
                string git = Path.Combine(d.FullName, ".git");
                if (Directory.Exists(git) || File.Exists(git))
                    throw new PackKeyException($"{full} is inside a git checkout ({d.FullName})");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { throw new PackKeyException($"cannot tell whether {full} is a safe place for a key: {e.Message}"); }
    }
}
