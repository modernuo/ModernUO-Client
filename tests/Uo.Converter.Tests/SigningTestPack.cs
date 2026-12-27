using System.Security.Cryptography;
using Uo.Pack;

namespace Uo.Converter.Tests;

/// <summary>A temporary folder with the least client a partial conversion loads, a pack folder, throwaway keys, and the
/// command with its output captured. Tests that use it belong to <see cref="ConverterStateCollection"/>.</summary>
internal sealed class SigningTestPack : IDisposable
{
    public const string Password = "throwaway-test-password";

    public readonly string Root = Path.Combine(Path.GetTempPath(), $"uo_sign_{Guid.NewGuid():N}");
    public readonly string Pack, PasswordFile;
    private readonly string? _environment = Environment.GetEnvironmentVariable("UO_PACK_KEY_PASSWORD");

    public SigningTestPack()
    {
        Pack = At("pack");
        Directory.CreateDirectory(Pack);
        PasswordFile = At("password.txt");
        File.WriteAllText(PasswordFile, Password + Environment.NewLine);
        Environment.SetEnvironmentVariable("UO_PACK_KEY_PASSWORD", null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("UO_PACK_KEY_PASSWORD", _environment);
        PublishedPacks.Configure([]);
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { }
    }

    public string At(params string[] parts) => Path.Combine([Root, .. parts]);

    public string Signature => Path.Combine(Pack, PackSignature.FileName);
    public string Manifest => Path.Combine(Pack, "manifest.json");

    public static (int Exit, string Out, string Error) Run(params string[] args)
    {
        TextWriter stdout = Console.Out, stderr = Console.Error;
        using var output = new StringWriter();
        using var errors = new StringWriter();
        Console.SetOut(output);
        Console.SetError(errors);
        try { return (ConverterCommand.Run(args), output.ToString(), errors.ToString()); }
        finally
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
        }
    }

    /// <summary>A new key file under the test's folder, with its fingerprint.</summary>
    public (string File, string Fingerprint) Key(string name = "key.pem", string? password = Password)
    {
        string file = At("keys", name);
        Directory.CreateDirectory(At("keys"));
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        System.IO.File.WriteAllText(file, password == null
            ? key.ExportPkcs8PrivateKeyPem()
            : key.ExportEncryptedPkcs8PrivateKeyPem(password, new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 1000)));
        return (file, PackSignature.Fingerprint(key.ExportSubjectPublicKeyInfo()));
    }

    /// <summary>The arguments of a conversion of some stages from a client of empty tables.</summary>
    public string[] Convert(string stages = "layers", params string[] more)
    {
        string uo = At("uo");
        if (!Directory.Exists(uo))
        {
            Directory.CreateDirectory(uo);
            void Source(string name, int size) => File.WriteAllBytes(Path.Combine(uo, name), new byte[size]);
            Source("tiledata.mul", 512 * 964 + 2048 * 1316);
            Source("art.mul", 16);
            File.WriteAllBytes(Path.Combine(uo, "artidx.mul"), Enumerable.Repeat((byte)0xFF, 12 * 0x14000).ToArray());
            Source("hues.mul", 708 * 375);
            Source("radarcol.mul", 0x28000);
            Source("texmaps.mul", 0x10000);
            Source("texidx.mul", 0x10000);
        }
        return ["--uo", uo, "--client-version", "7.0.50.0", "--out", Pack, "--debug", At("debug"), "--only", stages, .. more];
    }

    public PackSignatureResult Verify(params string[] trusted) =>
        PackSignature.Verify(SHA256.HashData(File.ReadAllBytes(Manifest)), File.ReadAllBytes(Signature), trusted);
}
