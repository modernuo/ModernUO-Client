using FluentAssertions;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

/// <summary>Signing after partial conversions, --sign-only, --verify-files and --expect-key.</summary>
[Collection(ConverterStateCollection.Name)]
public sealed class PackSignCommandTests : IDisposable
{
    private const string Unsigned = "now unsigned";

    private readonly SigningTestPack _t = new();
    private readonly (string File, string Fingerprint) _key;

    public PackSignCommandTests() => _key = _t.Key();

    public void Dispose() => _t.Dispose();

    private string[] With((string File, string Fingerprint) key) => ["--sign-key", key.File, "--sign-key-password-file", _t.PasswordFile];

    private static (int Exit, string Out, string Error) Run(params string[] args) => SigningTestPack.Run(args);

    private void Ok(params string[] args)
    {
        var run = Run(args);
        run.Exit.Should().Be(0, run.Out + run.Error);
    }

    private void SignedPack() => Ok([.. _t.Convert(), .. With(_key)]);

    private (int Exit, string Out, string Error) VerifyFiles(params string[] more) => Run(["--verify-files", "--out", _t.Pack, .. more]);

    private (int Exit, string Out, string Error) SignOnly((string File, string Fingerprint) key) =>
        Run(["--sign-only", "--out", _t.Pack, .. With(key)]);

    private Dictionary<string, string> Files() => Directory.GetFiles(_t.Pack, "*", SearchOption.AllDirectories)
        .ToDictionary(p => p, p => Convert.ToHexString(File.ReadAllBytes(p)));

    [Fact]
    public void A_partial_conversion_without_a_key_leaves_the_pack_unsigned_and_says_so()
    {
        SignedPack();

        var run = Run(_t.Convert("hues"));

        run.Exit.Should().Be(0, run.Out + run.Error);
        run.Out.Should().Contain(Unsigned);
        File.Exists(_t.Signature).Should().BeFalse();
    }

    [Fact]
    public void A_pack_that_was_never_signed_hears_nothing_about_signatures()
    {
        Ok(_t.Convert());

        var run = Run(_t.Convert("hues"));

        (run.Out + run.Error).Should().NotContain(Unsigned).And.NotContain("signature");
    }

    [Fact]
    public void A_stopped_partial_conversion_says_that_the_pack_is_unsigned()
    {
        SignedPack();
        Directory.CreateDirectory(Path.Combine(_t.Pack, LightClassFile.FileName));
        TextWriter stdout = Console.Out;
        using var output = new StringWriter();
        Console.SetOut(output);
        try
        {
            Record.Exception(() => ConverterCommand.Run(_t.Convert("lightclass"))).Should().NotBeNull();
        }
        finally { Console.SetOut(stdout); }

        output.ToString().Should().Contain(Unsigned);
        File.Exists(_t.Signature).Should().BeFalse();
    }

    [Fact]
    public void A_partial_conversion_with_the_key_signs_again()
    {
        SignedPack();

        var run = Run([.. _t.Convert("hues"), .. With(_key)]);

        run.Exit.Should().Be(0, run.Out + run.Error);
        run.Out.Should().NotContain(Unsigned);
        _t.Verify(_key.Fingerprint).State.Should().Be(PackSignatureState.Valid);
    }

    [Fact]
    public void The_same_key_and_an_unchanged_manifest_keep_the_signature_bytes()
    {
        SignedPack();
        byte[] first = File.ReadAllBytes(_t.Signature);

        SignedPack();
        File.ReadAllBytes(_t.Signature).Should().Equal(first, "a second conversion gave the same manifest");
        var only = SignOnly(_key);
        only.Exit.Should().Be(0, only.Error);
        File.ReadAllBytes(_t.Signature).Should().Equal(first);
    }

    [Fact]
    public void Another_key_or_another_manifest_signs_anew()
    {
        SignedPack();
        byte[] first = File.ReadAllBytes(_t.Signature);
        var other = _t.Key("other.pem");

        Ok([.. _t.Convert(), .. With(other)]);
        _t.Verify(other.Fingerprint).State.Should().Be(PackSignatureState.Valid);
        _t.Verify(_key.Fingerprint).State.Should().Be(PackSignatureState.UnknownKey);

        Ok([.. _t.Convert("hues"), .. With(_key)]);
        File.ReadAllBytes(_t.Signature).Should().NotEqual(first);
        _t.Verify(_key.Fingerprint).State.Should().Be(PackSignatureState.Valid);
    }

    [Theory]
    [InlineData("render-items")]
    [InlineData("render-statics")]
    [InlineData("render-poses,render-profiles")]
    public void The_render_metadata_commands_drop_the_signature_or_sign_again(string stages)
    {
        SignedPack();

        var run = Run("--only", stages, "--out", _t.Pack);
        run.Exit.Should().Be(0, run.Out + run.Error);
        run.Out.Should().Contain(Unsigned);
        File.Exists(_t.Signature).Should().BeFalse();

        Ok(["--only", stages, "--out", _t.Pack, .. With(_key)]);
        _t.Verify(_key.Fingerprint).State.Should().Be(PackSignatureState.Valid);
    }

    [Fact]
    public void Expect_key_tells_the_right_signature_from_a_wrong_or_missing_one()
    {
        SignedPack();
        var other = _t.Key("other.pem");
        foreach (string[] command in new[] { new[] { "--verify-files", "--out", _t.Pack }, [.. _t.Convert(), "--verify-only"] })
        {
            var right = Run([.. command, "--expect-key", _key.Fingerprint]);
            right.Exit.Should().Be(0, right.Out + right.Error);
            right.Out.Should().Contain(_key.Fingerprint);

            var wrong = Run([.. command, "--expect-key", other.Fingerprint]);
            wrong.Exit.Should().Be(2);
            wrong.Error.Should().Contain(other.Fingerprint);
        }

        File.Delete(_t.Signature);
        VerifyFiles("--expect-key", _key.Fingerprint).Exit.Should().Be(2);
        Run([.. _t.Convert(), "--verify-only", "--expect-key", _key.Fingerprint]).Exit.Should().Be(2);
    }

    [Fact]
    public void Verify_only_and_verify_files_show_the_signature()
    {
        SignedPack();

        Run([.. _t.Convert(), "--verify-only"]).Out.Should().Contain(_key.Fingerprint);
        var files = VerifyFiles();
        files.Exit.Should().Be(0, files.Error);
        files.Out.Should().Contain(_key.Fingerprint);

        File.Delete(_t.Signature);
        var unsigned = VerifyFiles();
        unsigned.Exit.Should().Be(0, "an unsigned pack is a normal pack");
        unsigned.Out.Should().Contain("unsigned");
    }

    [Theory]
    [InlineData("damaged")]
    [InlineData("other manifest")]
    public void A_signature_that_does_not_hold_fails_verify_files(string how)
    {
        SignedPack();
        if (how == "damaged") File.WriteAllBytes(_t.Signature, [1, 2, 3]);
        else File.AppendAllText(_t.Manifest, " ");

        VerifyFiles().Exit.Should().Be(2);
    }

    [Fact]
    public void Verify_files_needs_no_install_and_changes_nothing()
    {
        SignedPack();
        var before = Files();

        VerifyFiles().Exit.Should().Be(0);
        Files().Should().BeEquivalentTo(before);

        File.WriteAllBytes(Path.Combine(_t.Pack, "extra.bin"), [1]);
        var differs = VerifyFiles();
        differs.Exit.Should().Be(2);
        differs.Error.Should().Contain("extra.bin");
    }

    [Fact]
    public void Verify_files_on_a_folder_without_a_manifest_is_an_error() => VerifyFiles().Exit.Should().Be(1);

    [Fact]
    public void Sign_only_signs_an_unsigned_pack()
    {
        Ok(_t.Convert());

        var run = SignOnly(_key);

        run.Exit.Should().Be(0, run.Error);
        _t.Verify(_key.Fingerprint).State.Should().Be(PackSignatureState.Valid);
    }

    [Fact]
    public void Sign_only_refuses_a_pack_with_a_changed_file()
    {
        SignedPack();
        byte[] signature = File.ReadAllBytes(_t.Signature);
        string file = Path.Combine(_t.Pack, Uo.Pack.LayerRulesConst.FileName);
        File.AppendAllText(file, "x");

        var run = SignOnly(_t.Key("other.pem"));

        run.Exit.Should().Be(2);
        run.Error.Should().Contain(Uo.Pack.LayerRulesConst.FileName);
        File.ReadAllBytes(_t.Signature).Should().Equal(signature, "a refused command changes nothing");
    }

    [Fact]
    public void Sign_only_refuses_a_published_pack()
    {
        Ok(_t.Convert());

        var run = Run(["--sign-only", "--out", _t.Pack, "--packs-root", _t.Root, .. With(_key)]);

        run.Exit.Should().Be(1);
        run.Error.Should().Contain("published");
        File.Exists(_t.Signature).Should().BeFalse();
    }

    [Theory]
    [InlineData("--sign-only")]                                   // no key
    [InlineData("--sign-only", "--verify-files")]
    [InlineData("--sign-only", "--sign-key", "KEY", "--only", "hues")]
    [InlineData("--verify-files", "--sign-key", "KEY")]
    [InlineData("--verify-files", "--only", "hues")]
    [InlineData("--expect-key", "FINGERPRINT")]                   // a conversion
    [InlineData("--verify-files", "--expect-key", "p256:12")]
    public void Options_that_do_not_go_together_are_refused(params string[] options)
    {
        SignedPack();
        var before = Files();
        string[] args = [.. options.Select(o => o == "KEY" ? _key.File : o == "FINGERPRINT" ? _key.Fingerprint : o)];

        var run = Run(["--out", _t.Pack, "--sign-key-password-file", _t.PasswordFile, .. args]);
        if (!args.Contains("--sign-key")) run = Run(["--out", _t.Pack, .. args]);

        run.Exit.Should().Be(1);
        run.Error.Should().NotBeEmpty().And.NotContain("usage");
        Files().Should().BeEquivalentTo(before);
    }

    [Fact]
    public void A_signed_pack_serves_as_the_previous_pack()
    {
        Ok([.. _t.Convert("art,layers"), .. With(_key)]);
        var signed = Files();
        var next = _t.Convert("art", "--previous", _t.Pack);
        next[Array.IndexOf(next, "--out") + 1] = _t.At("next");

        var run = Run(next);

        run.Exit.Should().Be(0, run.Out + run.Error);
        Files().Should().BeEquivalentTo(signed);
        File.Exists(_t.At("next", PackSignature.FileName)).Should().BeFalse();
    }
}
