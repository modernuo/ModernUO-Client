using System.Security.Cryptography;
using System.Text.Json.Nodes;
using FluentAssertions;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

/// <summary>What a signed pack may hold, and what a command refuses before it changes anything.</summary>
[Collection(ConverterStateCollection.Name)]
public sealed class PackSigningGapTests : IDisposable
{
    private readonly SigningTestPack _t = new();
    private readonly (string File, string Fingerprint) _key;

    public PackSigningGapTests() => _key = _t.Key();

    public void Dispose() => _t.Dispose();

    private static (int Exit, string Out, string Error) Run(params string[] args) => SigningTestPack.Run(args);

    private string[] With() => ["--sign-key", _key.File, "--sign-key-password-file", _t.PasswordFile];

    private void Ok(params string[] args)
    {
        var run = Run(args);
        run.Exit.Should().Be(0, run.Out + run.Error);
    }

    private void SignedPack() => Ok([.. _t.Convert(), .. With()]);

    private (int Exit, string Out, string Error) SignOnly() => Run(["--sign-only", "--out", _t.Pack, .. With()]);

    private Dictionary<string, string> Files() => Directory.GetFiles(_t.Pack, "*", SearchOption.AllDirectories)
        .ToDictionary(p => p, p => Convert.ToHexString(File.ReadAllBytes(p)));

    private void AssertNotPublishable((int Exit, string Out, string Error) run, string name)
    {
        run.Exit.Should().Be(2, run.Out + run.Error);
        run.Error.Should().Contain(name).And.Contain("do not publish").And.NotContain(SigningTestPack.Password)
            .And.NotContain("PRIVATE KEY");
        File.Exists(_t.Signature).Should().BeFalse();
    }

    // ---------------------------------------------------------------- secrets

    [Theory]
    [InlineData("key", "stray.bin")]
    [InlineData("password", "stray.bin")]
    [InlineData("key", "Thumbs.db")] // no part of the pack, yet in the folder that is handed out
    public void A_copy_of_a_secret_in_the_folder_is_never_signed(string which, string name)
    {
        Ok(_t.Convert());
        File.Copy(which == "key" ? _key.File : _t.PasswordFile, Path.Combine(_t.Pack, name));

        AssertNotPublishable(Run([.. _t.Convert("hues"), .. With()]), name);
        AssertNotPublishable(SignOnly(), name);
    }

    [Fact]
    public void A_hard_link_to_the_key_is_never_signed()
    {
        Ok(_t.Convert());
        File.CreateHardLink(Path.Combine(_t.Pack, "linked.bin"), _key.File);

        AssertNotPublishable(Run([.. _t.Convert("hues"), .. With()]), "linked.bin");
    }

    [Fact]
    public void A_secret_as_a_loose_input_is_refused_at_the_start()
    {
        SignedPack();
        var args = _t.Convert("loose");
        File.Copy(_t.PasswordFile, _t.At("uo", MiscConst.LooseFiles[0]));
        var before = Files();

        var run = Run([.. args, .. With()]);

        run.Exit.Should().Be(1, run.Out + run.Error);
        run.Error.Should().Contain(MiscConst.LooseFiles[0]).And.NotContain(SigningTestPack.Password);
        Files().Should().BeEquivalentTo(before);
    }

    [Fact]
    public void A_stage_refused_for_a_secret_leaves_no_signature_in_the_folder()
    {
        SignedPack();
        File.Copy(_key.File, Path.Combine(_t.Pack, "Thumbs.db"));

        AssertNotPublishable(Run(["--only", "render-clips", "--out", _t.Pack, .. With()]), "Thumbs.db");
    }

    [Fact]
    public void A_published_pack_with_a_secret_is_only_refused()
    {
        SignedPack();
        File.Copy(_key.File, Path.Combine(_t.Pack, "Thumbs.db"));
        var before = Files();

        var run = Run(["--only", "render-clips", "--out", _t.Pack, "--packs-root", _t.Root, .. With()]);

        run.Exit.Should().Be(2, run.Out + run.Error);
        run.Error.Should().Contain("Thumbs.db").And.Contain("do not publish");
        Files().Should().BeEquivalentTo(before);
    }

    // ---------------------------------------------------------------- one parser

    [Theory]
    [InlineData("--only", "--verify-only", "--expect-key", "FINGERPRINT")] // the stage is missing
    [InlineData("--only", "hues,artt")]
    [InlineData("--only", "")]
    [InlineData("--only", "hues", "--frobnicate")]
    [InlineData("--only", "hues", "stray")]
    [InlineData("--only", "hues", "--debug")]
    [InlineData("--only", "hues", "--packs-root", "--verify-only")]
    [InlineData("--only", "hues", "--only", "art")]
    [InlineData("--only", "hues", "--anims-only")]
    public void Arguments_that_cannot_be_read_change_nothing(params string[] more)
    {
        SignedPack();
        var before = Files();
        string[] args = _t.Convert();
        args = [.. args.Take(Array.IndexOf(args, "--only")), .. more.Select(a => a == "FINGERPRINT" ? _key.Fingerprint : a)];

        var run = Run(args);

        run.Exit.Should().Be(1, run.Out + run.Error);
        run.Error.Should().NotBeEmpty();
        Files().Should().BeEquivalentTo(before);
    }

    [Theory]
    [InlineData("--export-layer-rules", "--expect-key")]
    [InlineData("--export-layer-rules", "--sign-key")]
    [InlineData("--export-light-classes", "--expect-key")]
    [InlineData("--export-layer-rules", "--verify-only")]
    [InlineData("--export-layer-rules", "--only")]
    [InlineData("--export-layer-rules", "--anims-only")]
    [InlineData("--export-layer-rules", "--export-layer-rules")]
    [InlineData("--export-light-classes", "--export-light-classes")]
    public void An_export_takes_no_option_that_it_would_ignore(string export, string option)
    {
        SignedPack();
        string target = _t.At("export.json");
        string[] more = option switch
        {
            "--expect-key" => ["--verify-only", "--expect-key", _key.Fingerprint],
            "--sign-key" => With(),
            "--only" => ["--only", "hues"],
            _ when option == export => [option, _t.At("second.json")],
            _ => [option],
        };

        var run = Run(["--out", _t.Pack, export, target, .. more]);

        run.Exit.Should().Be(1, run.Out + run.Error);
        File.Exists(target).Should().BeFalse();
    }

    // ---------------------------------------------------------------- the manifest

    private void EditManifest(Action<JsonObject> edit)
    {
        var manifest = JsonNode.Parse(File.ReadAllText(_t.Manifest))!.AsObject();
        edit(manifest);
        File.WriteAllText(_t.Manifest, manifest.ToJsonString());
    }

    [Theory]
    [InlineData("no files")]
    [InlineData("version")]
    [InlineData("twice")]
    [InlineData("null files")]
    [InlineData("null entry")]
    [InlineData("outside")]
    [InlineData("null facets")]
    [InlineData("null facet")]
    [InlineData("body policy")]
    [InlineData("null remodels")]
    public void A_manifest_that_no_converter_writes_is_neither_signed_nor_verified(string how)
    {
        Ok(_t.Convert());
        if (how is "no files" or "null files")
            foreach (string file in Directory.GetFiles(_t.Pack))
                if (Path.GetFileName(file) != "manifest.json") File.Delete(file);
        EditManifest(m =>
        {
            var files = m["files"]!.AsArray();
            switch (how)
            {
                case "no files": m.Remove("files"); break;
                case "null files": m["files"] = null; break;
                case "version": m["version"] = 999; break;
                case "twice": files.Add(files[0]!.DeepClone()); break;
                case "null entry": files.Add((JsonNode?)null); break;
                case "null facets": m["facets"] = null; break;
                case "null facet": m["facets"] = new JsonArray((JsonNode?)null); break;
                case "body policy": m["bodies"] = new JsonObject { ["policy"] = 999 }; break;
                case "null remodels": m["bodies"] = new JsonObject { ["policy"] = BodyChoices.CurrentPolicy, ["remodels"] = null }; break;
                case "outside":
                    var entry = files[0]!.DeepClone();
                    entry["path"] = "../elsewhere.bin";
                    files.Add(entry);
                    break;
            }
        });

        var sign = SignOnly();
        sign.Exit.Should().Be(2, sign.Out + sign.Error);
        sign.Error.Should().Contain("manifest");
        File.Exists(_t.Signature).Should().BeFalse();
        var verify = Run("--verify-files", "--out", _t.Pack);
        verify.Exit.Should().Be(2, verify.Out + verify.Error);
        var roundTrip = Run([.. _t.Convert(), "--verify-only"]);
        roundTrip.Exit.Should().NotBe(0, roundTrip.Out + roundTrip.Error);
    }

    [Fact]
    public void A_manifest_without_a_version_is_one_of_today()
    {
        Ok(_t.Convert());
        EditManifest(m => m.Remove("version"));

        SignOnly().Exit.Should().Be(0);
        Ok("--verify-files", "--out", _t.Pack);
    }

    /// <summary>Every command that reads the manifest of an existing pack.</summary>
    [Theory]
    [InlineData("partial")]
    [InlineData("full")]
    [InlineData("verify only")]
    [InlineData("render-statics")]
    [InlineData("render-statics verify")]
    [InlineData("render-groups")]
    [InlineData("render-placement-patches")]
    [InlineData("render-clips")]
    [InlineData("render-poses")]
    [InlineData("previous")]
    [InlineData("sign only")]
    [InlineData("verify files")]
    public void A_cut_off_manifest_is_refused_in_words(string command)
    {
        SignedPack();
        string text = File.ReadAllText(_t.Manifest);
        File.WriteAllText(_t.Manifest, text[..(text.IndexOf("\"files\"", StringComparison.Ordinal) + 40)]);
        var before = Files();
        string[] convert = _t.Convert();
        string[] full = [.. convert.Take(Array.IndexOf(convert, "--only"))];
        string metadata = _t.At("metadata");
        Directory.CreateDirectory(metadata);

        var run = Run(command switch
        {
            "partial" => convert,
            "full" => full,
            "verify only" => [.. full, "--verify-only"],
            "render-statics" => ["--out", _t.Pack, "--only", "render-statics"],
            "render-statics verify" => ["--out", _t.Pack, "--only", "render-statics", "--verify-only"],
            "render-groups" or "render-placement-patches" => ["--out", _t.Pack, "--only", command, "--render-metadata", metadata],
            "render-clips" => ["--only", "render-clips", "--out", _t.Pack],
            "render-poses" => ["--only", "render-poses", "--out", _t.Pack, "--verify-only"],
            "previous" => [.. _t.Convert("art").Select(a => a == _t.Pack ? _t.At("other") : a), "--previous", _t.Pack],
            "sign only" => ["--sign-only", "--out", _t.Pack, .. With()],
            _ => ["--verify-files", "--out", _t.Pack],
        });

        run.Exit.Should().Be(1, run.Out + run.Error);
        run.Error.Should().Contain("manifest.json").And.Contain("cut off");
        Files().Should().BeEquivalentTo(before);
        Directory.Exists(_t.At("other")).Should().BeFalse();
    }

    // ---------------------------------------------------------------- the debug folder

    [Theory]
    [InlineData("", false)]
    [InlineData("debug", false)]
    [InlineData("debug", true)]
    [InlineData("a/../debug/pngs", true)]
    public void A_debug_folder_in_the_pack_is_refused_before_any_work(string below, bool verifyOnly)
    {
        SignedPack();
        var before = Files();
        string[] args = _t.Convert("hues");
        args[Array.IndexOf(args, "--debug") + 1] = Path.Combine(_t.Pack, below);
        args[Array.IndexOf(args, "--uo") + 1] = _t.At("no-install"); // not looked at yet
        if (verifyOnly) args = [.. args, "--verify-only", "--expect-key", _key.Fingerprint];

        var run = Run(args);

        run.Exit.Should().Be(1, run.Out + run.Error);
        run.Error.Should().Contain("--debug").And.Contain(_t.Pack);
        Files().Should().BeEquivalentTo(before);
        Directory.Exists(Path.Combine(_t.Pack, "debug")).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_folder_of_animation_previews_that_is_the_pack_is_refused_before_any_work(bool verifyOnly)
    {
        SignedPack();
        string pack = _t.At("stage", "anim"), preview = Path.Combine(pack, "preview.png");
        Directory.CreateDirectory(_t.At("stage"));
        Directory.Move(_t.Pack, pack);
        File.WriteAllText(preview, "stays");
        string[] args = _t.Convert("anims");
        args[Array.IndexOf(args, "--out") + 1] = pack;
        args[Array.IndexOf(args, "--debug") + 1] = _t.At("stage");
        args[Array.IndexOf(args, "--uo") + 1] = _t.At("no-install"); // not looked at yet
        if (verifyOnly) args = [.. args, "--verify-only", "--expect-key", _key.Fingerprint];

        var run = Run(args);

        run.Exit.Should().Be(1, run.Out + run.Error);
        run.Error.Should().Contain("--debug").And.Contain(pack);
        File.Exists(preview).Should().BeTrue();
        Directory.GetFileSystemEntries(_t.At("stage")).Should().Equal(pack);
    }

    [Fact]
    public void A_debug_folder_that_only_begins_like_the_pack_is_taken()
    {
        string[] args = _t.Convert();
        args[Array.IndexOf(args, "--debug") + 1] = _t.Pack + "-debug";

        Ok([.. args, .. With()]);
    }

    // ---------------------------------------------------------------- clearing the old output

    [Fact]
    public void A_blocked_file_of_the_old_output_is_refused_in_words()
    {
        if (!OperatingSystem.IsWindows()) return; // elsewhere an open file can be deleted
        SignedPack();
        string[] args = _t.Convert();
        args = [.. args.Take(Array.IndexOf(args, "--only")), "--no-maps", "--no-anims", "--no-gumps", "--no-fonts", "--no-cliloc",
            "--no-speech", "--no-sounds", "--no-music"];
        using var held = new FileStream(Path.Combine(_t.Pack, LayerRulesConst.FileName), FileMode.Open, FileAccess.Read, FileShare.None);

        var run = Run(args);

        run.Exit.Should().Be(1, run.Out + run.Error);
        run.Error.Should().Contain(LayerRulesConst.FileName);
        File.Exists(_t.Signature).Should().BeFalse();
    }

    [Fact]
    public void An_ignored_file_in_the_manifest_or_the_loose_folder_fails_no_verification()
    {
        Ok(_t.Convert("loose,layers"));
        EditManifest(m =>
        {
            var entry = m["files"]!.AsArray()[0]!.DeepClone();
            entry["path"] = "desktop.ini";
            m["files"]!.AsArray().Add(entry);
        });
        Directory.CreateDirectory(Path.Combine(_t.Pack, MiscConst.LooseDir));
        File.WriteAllBytes(Path.Combine(_t.Pack, MiscConst.LooseDir, "desktop.ini"), [1]);

        Ok("--verify-files", "--out", _t.Pack);
        Ok([.. _t.Convert("loose,layers"), "--verify-only"]);
        Ok(_t.Convert("loose"));
    }

    // ---------------------------------------------------------------- partial stages

    [Theory]
    [InlineData("render-clips")]
    [InlineData("render-poses,render-profiles")]
    public void A_stage_that_keeps_the_list_compares_it_before_it_changes_a_signed_pack(string stages)
    {
        SignedPack();
        File.WriteAllBytes(Path.Combine(_t.Pack, "extra.bin"), [1]);
        var before = Files();

        var run = Run(["--only", stages, "--out", _t.Pack, .. With()]);

        run.Exit.Should().Be(2, run.Out + run.Error);
        run.Error.Should().Contain("extra.bin");
        Files().Should().BeEquivalentTo(before);
    }

    [Theory]
    [InlineData("render-clips")]
    [InlineData("render-poses,render-profiles")]
    [InlineData("render-items")]
    [InlineData("lightclass")]
    public void A_published_destination_is_refused_in_words(string stages)
    {
        SignedPack();
        var before = Files();
        string[] args = stages == "lightclass" ? _t.Convert(stages) : ["--only", stages, "--out", _t.Pack];

        var run = Run([.. args, "--packs-root", _t.Root]);

        run.Exit.Should().Be(1, run.Out + run.Error);
        run.Error.Should().Contain("published");
        Files().Should().BeEquivalentTo(before);
    }

    [Theory]
    [InlineData("render-clips", "render/clips.bin")]
    [InlineData("lightclass", null)]
    public void A_blocked_output_file_is_refused_in_words(string stage, string? file)
    {
        SignedPack();
        Directory.CreateDirectory(Path.Combine(_t.Pack, file ?? LightClassFile.FileName));
        string[] args = stage == "lightclass" ? _t.Convert(stage) : ["--only", stage, "--out", _t.Pack];

        var run = Run(args);

        run.Exit.Should().Be(1, run.Out + run.Error);
        run.Error.Should().NotBeEmpty();
    }

    // ---------------------------------------------------------------- the key file

    [Fact]
    public void A_failed_write_of_a_key_file_leaves_no_part_of_it()
    {
        string file = _t.At("keys", "new.pem");

        var write = () => PackOutputFiles.WriteNewPrivate(file, stream =>
        {
            stream.Write("half"u8);
            throw new IOException("disk full");
        });

        write.Should().Throw<IOException>().WithMessage("disk full");
        File.Exists(file).Should().BeFalse();
    }

    [Fact]
    public void A_key_file_that_exists_stays_when_the_write_is_refused()
    {
        var write = () => PackOutputFiles.WriteNewPrivate(_key.File, "other"u8);

        write.Should().Throw<IOException>();
        File.ReadAllText(_key.File).Should().Contain("PRIVATE KEY");
    }

    // ---------------------------------------------------------------- paths

    [Theory]
    [InlineData(true, false, StringComparison.OrdinalIgnoreCase)]
    [InlineData(false, true, StringComparison.OrdinalIgnoreCase)]
    [InlineData(false, false, StringComparison.Ordinal)]
    public void Paths_ignore_case_where_the_file_system_does(bool windows, bool macOs, StringComparison expected) =>
        PublishedPacks.PathComparisonFor(windows, macOs).Should().Be(expected);
}
