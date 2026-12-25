using FluentAssertions;
using Uo.Pack;
using Xunit;
using static Uo.Converter.Tests.FixedPlacesTestPack;

namespace Uo.Converter.Tests;

/// <summary>Runs the converter's command in this process. The command expects a process of its own and leaves its options in
/// static fields (--only maps in Verify.Only, for example), so they are put back for the tests that follow.</summary>
internal static class ConverterCommand
{
    private static readonly System.Reflection.FieldInfo[] Options =
        new[] { typeof(Verify), typeof(AnimConvert), typeof(TextConvert), typeof(GumpConvert), typeof(ClientLoad) }
            .SelectMany(t => t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            .Where(f => !f.IsInitOnly && !f.IsLiteral).ToArray();

    public static int Run(params string[] args)
    {
        int result = 0;
        KeepOptions(() => result = (int)typeof(BodyPlan).Assembly.EntryPoint!.Invoke(null, [args])!);
        return result;
    }

    public static void KeepOptions(Action run)
    {
        var values = Options.Select(f => f.GetValue(null)).ToArray();
        string[] off = [.. Verify.Off], skip = [.. TextConvert.ClilocSkip];
        // ConvertOptions and the results of Verify belong to the execution context
        try { ExecutionContext.Run(ExecutionContext.Capture()!, _ => run(), null); }
        finally
        {
            for (int i = 0; i < Options.Length; i++) Options[i].SetValue(null, values[i]);
            Verify.Off.Clear();
            Verify.Off.UnionWith(off);
            TextConvert.ClilocSkip.Clear();
            TextConvert.ClilocSkip.UnionWith(skip);
        }
    }
}

/// <summary>--previous and --created without an install.</summary>
[Collection(ConverterStateCollection.Name)]
public sealed class FixedPlacesCommandTests : IDisposable
{
    private readonly FixedPlacesTestPack _t = new();
    public void Dispose() => _t.Dispose();

    [Fact]
    public void Manifest_without_created_reads_and_writes()
    {
        var path = _t.Dir("manifest.json");
        ManifestFileIo.Write(path, new Manifest());
        File.ReadAllText(path).Should().NotContainEquivalentOf("created");
        ManifestFileIo.Read(path).Created.Should().BeNull();
        ManifestFileIo.Write(path, new Manifest { Created = new DateTime(2026, 12, 23, 1, 2, 3, DateTimeKind.Utc) });
        File.ReadAllText(path).Should().Contain("\"created\": \"2026-12-23T01:02:03Z\"");
    }

    [Fact]
    public void An_old_manifest_with_created_still_reads()
    {
        var path = _t.Dir("manifest.json");
        File.WriteAllText(path, "{\"version\":1,\"created\":\"2026-12-18T08:06:42.0336902Z\",\"files\":[]}");
        ManifestFileIo.Read(path).Created!.Value.Year.Should().Be(2026);
    }

    [Fact]
    public void A_refused_previous_pack_leaves_the_output_untouched()
    {
        var o = _t.Dir("out");
        Directory.CreateDirectory(Path.Combine(o, "art"));
        File.WriteAllText(Path.Combine(o, "art", "page_0000.bin"), "earlier output");
        WriteManifest(o);
        var before = Hashes(Path.Combine(o, "art"));
        foreach (var previous in new[] { _t.Dir("nothing"), o })
        {
            ConverterCommand.Run("--uo", _t.Dir("no-install"), "--out", o, "--debug", _t.Dir("debug"), "--previous", previous).Should().Be(1);
            Hashes(Path.Combine(o, "art")).Should().BeEquivalentTo(before);
            File.Exists(Path.Combine(o, "manifest.json")).Should().BeTrue();
        }
    }

    [Fact]
    public void Running_the_command_leaves_no_options_behind()
    {
        int threads = ConvertOptions.Threads;
        ConverterCommand.KeepOptions(() =>
        {
            Verify.Only = ["art"];
            Verify.Maps = false;
            Verify.Off.Add("music");
            AnimConvert.Bodies = [400];
            TextConvert.Raw = true;
            TextConvert.ClilocSkip.Add("deu");
            GumpConvert.Raw = true;
            ClientLoad.MapDiffs = false;
            ConvertOptions.Threads = threads + 1;
        });
        Verify.Only.Should().BeNull();
        Verify.Maps.Should().BeTrue();
        Verify.Off.Should().BeEmpty();
        AnimConvert.Bodies.Should().BeNull();
        TextConvert.Raw.Should().BeFalse();
        TextConvert.ClilocSkip.Should().BeEmpty();
        GumpConvert.Raw.Should().BeFalse();
        ClientLoad.MapDiffs.Should().BeTrue();
        ConvertOptions.Threads.Should().Be(threads);
    }

    [Fact]
    public void A_bad_created_time_is_refused() =>
        ConverterCommand.Run("--uo", _t.Dir("no-install"), "--out", _t.Dir("out"), "--created", "yesterday").Should().Be(1);
}

/// <summary>The whole command on a real install: all art and texmaps, and a few bodies.</summary>
[Collection(ConverterStateCollection.Name)]
public sealed class FixedPlacesCommandInstallTests : IDisposable
{
    private readonly FixedPlacesTestPack _t = new();

    public FixedPlacesCommandInstallTests()
    {
        ConvertOptions.PageSize = PackConst.PageSize;
        ConvertOptions.AnimPageSizeOverride = 1024;
        ConvertOptions.ChunkBytes = ChunkedFile.DefaultChunkBytes;
    }

    public void Dispose() => _t.Dispose();

    private int Convert(string name, string stages, string bodies, int threads, string? previous)
    {
        string[] args = ["--uo", ClassicUoFactAttribute.Dir, "--out", _t.Dir(name), "--debug", _t.Dir("debug"), "--only", stages, "--bodies", bodies, "--threads", $"{threads}"];
        return ConverterCommand.Run(previous == null ? args : [.. args, "--previous", _t.Dir(previous)]);
    }

    private Dictionary<string, string> All(string name) =>
        Directory.GetFiles(_t.Dir(name), "*", SearchOption.AllDirectories).ToDictionary(p => Path.GetRelativePath(_t.Dir(name), p), p => System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p))));

    [ClassicUoFact]
    public void A_pack_of_art_alone_is_converted_and_gets_its_debug_pictures()
    {
        Convert("a", "art,tiledata", "400", 8, null).Should().Be(0);
        Directory.Exists(Path.Combine(_t.Dir("a"), "tex")).Should().BeFalse();
        File.Exists(Path.Combine(_t.Dir("debug"), "static_0E75_backpack.png")).Should().BeTrue();
        File.Exists(Path.Combine(_t.Dir("debug"), "tex_0003.png")).Should().BeFalse();
    }

    [ClassicUoFact]
    public void A_release_made_twice_is_identical_and_leaves_the_previous_pack_unchanged()
    {
        const string stages = "art,tex,tiledata,hues,anims";
        Convert("a", stages, "95,400", 8, null).Should().Be(0);
        var a = All("a");

        Convert("b", stages, "9,95,400", 8, "a").Should().Be(0);
        Convert("c", stages, "9,95,400", 3, "a").Should().Be(0);
        var b = All("b");
        All("c").Should().BeEquivalentTo(b, "same input and same previous pack: every file, the manifest too");
        foreach (var (file, hash) in a)
            if (file.StartsWith("art") || file.StartsWith("tex") || Path.GetFileName(file).StartsWith("page_")) b[file].Should().Be(hash, file);
        b.Count.Should().BeGreaterThan(a.Count, "body 9 has new pages");

        // the documented way to build a pack from parts: hard links to the published pack, then --only
        foreach (var file in a.Keys)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_t.Dir("d"), file))!);
            File.CreateHardLink(Path.Combine(_t.Dir("d"), file), Path.Combine(_t.Dir("a"), file));
        }
        Convert("d", "art,anims", "9,95,400", 8, "a").Should().Be(0);
        All("a").Should().BeEquivalentTo(a);
        All("d").Should().BeEquivalentTo(b);
    }
}
