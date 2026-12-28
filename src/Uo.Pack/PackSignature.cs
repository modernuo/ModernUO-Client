using System.Security.Cryptography;
using System.Text.Json;

namespace Uo.Pack;

public enum PackSignatureState { Unsigned, Malformed, UnknownKey, Invalid, Valid }

/// <param name="Key">The fingerprint of the key the state is about, null when there is none.</param>
public readonly record struct PackSignatureResult(PackSignatureState State, string? Key);

/// <summary>
/// manifest.sig: ECDSA P-256 with SHA-256 signatures over a pack's manifest.json. The signed message is
/// "UOPACK-MANIFEST-1\n" followed by the SHA-256 of the manifest's bytes; the prefix keeps a signature from being used
/// for anything else. The manifest holds the hash of every other file, so it covers the whole pack. A key is named by
/// its fingerprint, and the public key in the file is used only when its own fingerprint is one the caller trusts.
/// </summary>
public static class PackSignature
{
    public const string FileName = "manifest.sig";

    /// <summary>The largest file that <see cref="Verify"/> reads.</summary>
    public const int MaxFileBytes = 8 * 1024;

    private const string Algorithm = "ecdsa-p256-sha256";
    private const int Version = 1, MaxSignatures = 4, HashBytes = 32, SignatureBytes = 64;

    private static ReadOnlySpan<byte> Prefix => "UOPACK-MANIFEST-1\n"u8;

    // The one DER encoding of a P-256 SubjectPublicKeyInfo with an uncompressed point, up to the point's X and Y. Checking
    // the bytes is the same on every system, unlike the curve's name, and gives each key one fingerprint.
    private static ReadOnlySpan<byte> P256Head =>
    [
        0x30, 0x59, 0x30, 0x13, 0x06, 0x07, 0x2A, 0x86, 0x48, 0xCE, 0x3D, 0x02, 0x01, 0x06, 0x08, 0x2A, 0x86, 0x48, 0xCE, 0x3D,
        0x03, 0x01, 0x07, 0x03, 0x42, 0x00, 0x04,
    ];

    private const int P256PointBytes = 64;

    public static string Fingerprint(ReadOnlySpan<byte> subjectPublicKeyInfo) =>
        "p256:" + Convert.ToHexStringLower(SHA256.HashData(subjectPublicKeyInfo));

    /// <summary>The bytes of a manifest.sig with one signature per private key. ECDSA signatures hold a random number, so
    /// two calls give different bytes.</summary>
    public static byte[] Sign(ReadOnlySpan<byte> manifestSha256, IReadOnlyList<ECDsa> keys)
    {
        if (keys.Count is < 1 or > MaxSignatures)
            throw new ArgumentException($"a pack takes 1 to {MaxSignatures} signatures, not {keys.Count}", nameof(keys));
        var message = Message(manifestSha256);
        var file = new PackSignatureFile { Version = Version, Signatures = new(keys.Count) };
        foreach (var key in keys)
        {
            byte[] publicKey = key.ExportSubjectPublicKeyInfo();
            if (!IsP256(publicKey)) throw new ArgumentException("a pack is signed with a P-256 key", nameof(keys));
            file.Signatures.Add(new PackSignatureEntry
            {
                Algorithm = Algorithm,
                Key = Fingerprint(publicKey),
                PublicKey = Convert.ToBase64String(publicKey),
                Signature = Convert.ToBase64String(key.SignData(message, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)),
            });
        }
        return JsonSerializer.SerializeToUtf8Bytes(file, PackJsonContext.Default.PackSignatureFile);
    }

    /// <summary>
    /// Checks a manifest.sig. The result does not depend on the order of its entries. Any good signature by a trusted key
    /// is <see cref="PackSignatureState.Valid"/>. Without one: <see cref="PackSignatureState.Invalid"/> (a trusted key's
    /// signature that does not fit), else <see cref="PackSignatureState.Malformed"/> (a damaged entry), else
    /// <see cref="PackSignatureState.UnknownKey"/>, else <see cref="PackSignatureState.Unsigned"/> (no signature of an
    /// algorithm known here). A file that is damaged as a whole (no JSON, another version, too large, too many entries, a
    /// property given twice) is <see cref="PackSignatureState.Malformed"/>. Never throws for any file content. A missing
    /// file is the caller's case.
    /// </summary>
    public static PackSignatureResult Verify(ReadOnlySpan<byte> manifestSha256, ReadOnlySpan<byte> sigFile, IReadOnlyCollection<string> trusted)
    {
        var message = Message(manifestSha256);
        var malformed = new PackSignatureResult(PackSignatureState.Malformed, null);
        if (sigFile.Length > MaxFileBytes) return malformed;

        try
        {
            using var document = JsonDocument.Parse(sigFile.ToArray(), new JsonDocumentOptions { AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number ||
                !version.TryGetInt32(out int number) || number != Version ||
                !root.TryGetProperty("signatures", out var signatures) || signatures.ValueKind != JsonValueKind.Array ||
                signatures.GetArrayLength() > MaxSignatures)
                return malformed;

            // Each holds the first fingerprint in ordinal order, so that the key named does not depend on the order either.
            string? valid = null, invalid = null, unknown = null;
            bool damaged = false;
            foreach (var entry in signatures.EnumerateArray())
            {
                string? algorithm = Text(entry, "algorithm");
                if (algorithm != null && algorithm != Algorithm) continue;
                if (algorithm == null || Text(entry, "key") is not { } claimed ||
                    Decode(Text(entry, "publicKey")) is not { } publicKey || !IsP256(publicKey) ||
                    Decode(Text(entry, "signature")) is not { Length: SignatureBytes } signature)
                {
                    damaged = true;
                    continue;
                }

                string fingerprint = Fingerprint(publicKey);
                bool trustedKey = trusted.Contains(fingerprint, StringComparer.OrdinalIgnoreCase);
                if (!string.Equals(claimed, fingerprint, StringComparison.OrdinalIgnoreCase))
                {
                    // The entry names one key and holds another.
                    if (trustedKey) First(ref invalid, fingerprint);
                    else if (trusted.Contains(claimed, StringComparer.OrdinalIgnoreCase)) First(ref invalid, claimed.ToLowerInvariant());
                    else damaged = true;
                }
                else if (!trustedKey) First(ref unknown, fingerprint);
                else if (Fits(publicKey, message, signature)) First(ref valid, fingerprint);
                else First(ref invalid, fingerprint);
            }

            if (valid != null) return new(PackSignatureState.Valid, valid);
            if (invalid != null) return new(PackSignatureState.Invalid, invalid);
            if (damaged) return malformed;
            if (unknown != null) return new(PackSignatureState.UnknownKey, unknown);
            return new(PackSignatureState.Unsigned, null);
        }
        // InvalidOperationException: a string that is not UTF-8.
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return malformed; }
    }

    /// <summary>The fingerprints that a manifest.sig claims, one per entry of the known algorithm; none for a damaged file.
    /// A claim says nothing: <see cref="Verify"/> tells whether that key signed.</summary>
    public static IReadOnlyList<string> NamedKeys(ReadOnlySpan<byte> sigFile)
    {
        var keys = new List<string>();
        if (sigFile.Length > MaxFileBytes) return keys;
        try
        {
            using var document = JsonDocument.Parse(sigFile.ToArray(), new JsonDocumentOptions { AllowDuplicateProperties = false });
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("signatures", out var signatures) && signatures.ValueKind == JsonValueKind.Array &&
                signatures.GetArrayLength() <= MaxSignatures)
                foreach (var entry in signatures.EnumerateArray())
                    if (Text(entry, "algorithm") == Algorithm && Text(entry, "key") is { } key)
                        keys.Add(key);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { keys.Clear(); }
        return keys;
    }

    private static void First(ref string? kept, string fingerprint)
    {
        if (kept == null || string.CompareOrdinal(fingerprint, kept) < 0) kept = fingerprint;
    }

    private static string? Text(JsonElement entry, string name) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static byte[] Message(ReadOnlySpan<byte> manifestSha256)
    {
        if (manifestSha256.Length != HashBytes)
            throw new ArgumentException($"a SHA-256 has {HashBytes} bytes, not {manifestSha256.Length}", nameof(manifestSha256));
        return [.. Prefix, .. manifestSha256];
    }

    private static bool IsP256(ReadOnlySpan<byte> publicKey) =>
        publicKey.Length == P256Head.Length + P256PointBytes && publicKey.StartsWith(P256Head);

    private static byte[]? Decode(string? base64)
    {
        if (base64 == null) return null;
        var bytes = new byte[base64.Length]; // base64 decodes to less than its length
        return Convert.TryFromBase64String(base64, bytes, out int length) ? bytes[..length] : null;
    }

    private static bool Fits(byte[] publicKey, byte[] message, byte[] signature)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(publicKey, out _);
            return key.VerifyData(message, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        // Windows reports a point that is not on the curve as an unsupported platform.
        catch (Exception e) when (e is CryptographicException or PlatformNotSupportedException) { return false; }
    }
}

internal sealed class PackSignatureFile
{
    public int Version { get; set; }
    public List<PackSignatureEntry>? Signatures { get; set; }
}

internal sealed class PackSignatureEntry
{
    public string? Algorithm { get; set; }
    public string? Key { get; set; }
    public string? PublicKey { get; set; }
    public string? Signature { get; set; }
}
