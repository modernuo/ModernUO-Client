using System.Diagnostics;
using System.Security.Cryptography;
using FluentAssertions;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public sealed class UnixFactAttribute : FactAttribute
{
    public UnixFactAttribute()
    {
        if (OperatingSystem.IsWindows()) Skip = "file modes are not a Windows feature";
    }
}

/// <summary>--create-pack-key and signing a conversion with --sign-key.</summary>
[Collection(ConverterStateCollection.Name)]
public sealed class PackKeyTests : IDisposable
{
    private readonly SigningTestPack _t = new();
    public void Dispose() => _t.Dispose();

    private (int Exit, string Out, string Error) Create(string file, params string[] more) =>
        SigningTestPack.Run(["--create-pack-key", file, .. more]);

    private string[] Sign(string key) => _t.Convert("layers", "--sign-key", key, "--sign-key-password-file", _t.PasswordFile);

    [Fact]
    public void A_created_key_signs_a_conversion()
    {
        string file = _t.At("keys", "shard.pem");
        var created = Create(file, "--sign-key-password-file", _t.PasswordFile);
        created.Exit.Should().Be(0, created.Error);
        string fingerprint = created.Out.Trim();
        fingerprint.Should().MatchRegex("^p256:[0-9a-f]{64}$");
        File.ReadAllText(file).Should().StartWith("-----BEGIN ENCRYPTED PRIVATE KEY-----");

        var signed = SigningTestPack.Run(Sign(file));

        signed.Exit.Should().Be(0, signed.Error);
        signed.Out.Should().Contain(fingerprint);
        _t.Verify(fingerprint).State.Should().Be(PackSignatureState.Valid);
    }

    [Fact]
    public void Two_keys_give_two_signatures()
    {
        var a = _t.Key("a.pem");
        var b = _t.Key("b.pem");

        var signed = SigningTestPack.Run([.. Sign(a.File), "--sign-key", b.File]);

        signed.Exit.Should().Be(0, signed.Error);
        _t.Verify(a.Fingerprint).State.Should().Be(PackSignatureState.Valid);
        _t.Verify(b.Fingerprint).State.Should().Be(PackSignatureState.Valid);
    }

    [Fact]
    public void The_password_can_come_from_the_environment()
    {
        var key = _t.Key();
        Environment.SetEnvironmentVariable("UO_PACK_KEY_PASSWORD", SigningTestPack.Password);

        var signed = SigningTestPack.Run(_t.Convert("layers", "--sign-key", key.File));

        signed.Exit.Should().Be(0, signed.Error);
        _t.Verify(key.Fingerprint).State.Should().Be(PackSignatureState.Valid);
    }

    [Fact]
    public void A_key_without_a_password_needs_the_option()
    {
        var key = _t.Key(password: null);

        var refused = SigningTestPack.Run(_t.Convert("layers", "--sign-key", key.File));
        refused.Exit.Should().Be(1);
        refused.Error.Should().Contain("--no-key-password");
        File.Exists(_t.Manifest).Should().BeFalse("nothing was converted");

        var signed = SigningTestPack.Run(_t.Convert("layers", "--sign-key", key.File, "--no-key-password"));
        signed.Exit.Should().Be(0, signed.Error);
        _t.Verify(key.Fingerprint).State.Should().Be(PackSignatureState.Valid);
    }

    [Fact]
    public void A_key_is_created_without_a_password_only_when_asked()
    {
        string file = _t.At("keys", "plain.pem");

        Create(file, "--no-key-password").Exit.Should().Be(0);

        File.ReadAllText(file).Should().StartWith("-----BEGIN PRIVATE KEY-----");
    }

    [Fact]
    public void An_existing_file_is_not_overwritten()
    {
        var key = _t.Key();
        string before = File.ReadAllText(key.File);

        var created = Create(key.File, "--sign-key-password-file", _t.PasswordFile);

        created.Exit.Should().Be(1);
        created.Error.Should().Contain("exists");
        File.ReadAllText(key.File).Should().Be(before);
    }

    private void AssertRefusedPlace(string file, string reason, params string[] more)
    {
        var created = Create(file, ["--sign-key-password-file", _t.PasswordFile, .. more]);
        created.Exit.Should().Be(1);
        created.Error.Should().Contain(reason);
        File.Exists(file).Should().BeFalse();
    }

    [Fact]
    public void No_key_is_created_in_a_pack()
    {
        File.WriteAllText(_t.Manifest, "{}");

        AssertRefusedPlace(Path.Combine(_t.Pack, "art", "key.pem"), "inside a pack");
    }

    [Fact]
    public void No_key_is_created_in_a_published_packs_root()
    {
        Directory.CreateDirectory(_t.At("published"));

        AssertRefusedPlace(_t.At("published", "key.pem"), "published", "--packs-root", _t.At("published"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void No_key_is_created_in_a_git_checkout(bool folder)
    {
        Directory.CreateDirectory(_t.At("repo", "sub"));
        if (folder) Directory.CreateDirectory(_t.At("repo", ".git"));
        else File.WriteAllText(_t.At("repo", ".git"), "gitdir: elsewhere"); // a worktree or submodule

        AssertRefusedPlace(_t.At("repo", "sub", "key.pem"), "git");
    }

    [Theory]
    [InlineData("--sign-key")]
    [InlineData("--sign-key-password-file")]
    public void A_key_or_password_file_in_the_output_pack_is_refused(string option)
    {
        var key = _t.Key();
        string inside = Path.Combine(_t.Pack, "secret");
        File.Copy(option == "--sign-key" ? key.File : _t.PasswordFile, inside);
        string[] args = option == "--sign-key" ? Sign(inside) : _t.Convert("layers", "--sign-key", key.File, option, inside);

        var run = SigningTestPack.Run(args);

        run.Exit.Should().Be(1);
        run.Error.Should().Contain("inside the pack");
        File.Exists(_t.Manifest).Should().BeFalse();
    }

    [Fact]
    public void A_wrong_password_stops_before_anything_is_changed()
    {
        var key = _t.Key(password: "another-password");
        File.WriteAllBytes(_t.Signature, [1, 2, 3]);

        var run = SigningTestPack.Run(Sign(key.File));

        run.Exit.Should().Be(1);
        run.Error.Should().Contain("password");
        File.ReadAllBytes(_t.Signature).Should().Equal(1, 2, 3);
        File.Exists(_t.Manifest).Should().BeFalse();
    }

    [Fact]
    public void A_file_that_is_no_private_key_is_refused()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        foreach (string pem in new[] { "text", key.ExportSubjectPublicKeyInfoPem(), other.ExportPkcs8PrivateKeyPem() })
        {
            File.WriteAllText(_t.At("bad.pem"), pem);

            SigningTestPack.Run(_t.Convert("layers", "--sign-key", _t.At("bad.pem"), "--no-key-password")).Exit.Should().Be(1);

            File.Exists(_t.Manifest).Should().BeFalse();
        }
    }

    /// <summary>A process of its own with a redirected input: it has no console to ask at.</summary>
    [Fact]
    public void No_password_and_no_console_is_an_error_and_does_not_wait()
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (string arg in new[] { typeof(BodyPlan).Assembly.Location, "--create-pack-key", _t.At("asked.pem") })
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        _ = process.StandardOutput.ReadToEndAsync();

        bool exited = process.WaitForExit(60_000); // the input stays open: a read would never return
        if (!exited) process.Kill();

        exited.Should().BeTrue();
        process.ExitCode.Should().Be(1, error.Result);
        error.Result.Should().Contain("UO_PACK_KEY_PASSWORD");
        File.Exists(_t.At("asked.pem")).Should().BeFalse();
    }

    [Fact]
    public void A_failed_verify_gives_no_signature()
    {
        var key = _t.Key();
        Directory.CreateDirectory(Path.Combine(_t.Pack, "render"));
        File.WriteAllBytes(Path.Combine(_t.Pack, "render", "items.bin"), [1, 2, 3]);

        var run = SigningTestPack.Run(Sign(key.File));

        run.Exit.Should().Be(2);
        File.Exists(_t.Signature).Should().BeFalse();
    }

    [Theory]
    [InlineData("--verify-only")]
    [InlineData("--gump-report")]
    public void Signing_is_refused_with_a_command_that_writes_no_pack(string option)
    {
        var key = _t.Key();
        File.WriteAllBytes(_t.Signature, [1, 2, 3]);

        var run = SigningTestPack.Run([.. Sign(key.File), option]);

        run.Exit.Should().Be(1);
        run.Error.Should().Contain(option);
        File.ReadAllBytes(_t.Signature).Should().Equal(1, 2, 3);
    }

    [Fact]
    public void A_password_option_without_a_key_is_refused()
    {
        SigningTestPack.Run(_t.Convert("layers", "--no-key-password")).Exit.Should().Be(1);
        SigningTestPack.Run(_t.Convert("layers", "--sign-key-password-file", _t.PasswordFile)).Exit.Should().Be(1);
        File.Exists(_t.Manifest).Should().BeFalse();
    }

    [Fact]
    public void The_output_holds_neither_password_nor_private_key()
    {
        var key = _t.Key();
        var wrong = _t.Key("wrong.pem", "another-password");
        Environment.SetEnvironmentVariable("UO_PACK_KEY_PASSWORD", SigningTestPack.Password);
        var runs = new[]
        {
            SigningTestPack.Run(_t.Convert("layers", "--sign-key", key.File)),
            SigningTestPack.Run(_t.Convert("layers", "--sign-key", wrong.File)),
            Create(_t.At("keys", "new.pem")),
        };
        string output = string.Concat(runs.Select(r => r.Out + r.Error));

        output.Should().NotContain(SigningTestPack.Password).And.NotContain("PRIVATE KEY");
        foreach (string file in new[] { key.File, wrong.File, _t.At("keys", "new.pem") })
            foreach (string line in File.ReadAllLines(file).Where(l => !l.StartsWith('-')))
                output.Should().NotContain(line);
    }

    [UnixFact]
    public void A_created_key_is_readable_by_its_owner_only()
    {
        Create(_t.At("keys", "k.pem"), "--no-key-password").Exit.Should().Be(0);

        if (!OperatingSystem.IsWindows())
            File.GetUnixFileMode(_t.At("keys", "k.pem")).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}
