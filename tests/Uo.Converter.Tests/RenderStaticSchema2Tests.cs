using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderStaticSchema2Tests
{
    public static TheoryData<string, string, string> Fields => new()
    {
        { "effectOrigin", "[-31,17]", "[0,0]" },
        { "effectPivot", "[23,-19]", "[0,0]" },
        { "contactAlignment", "[-7,11]", "[0,0]" },
        { "cotExtent", "[-2,14]", "[0,0]" },
        { "roofRole", "\"cutoffCover\"", "\"none\"" },
        { "shadowCaster", "\"classicSilhouette\"", "\"default\"" },
        { "shadowOrigin", "[-3,13]", "[0,0]" },
        { "phaseEligible", "true", "false" }
    };

    private static string Input(string record) => "{\"renderMetadata\":1,\"kind\":\"statics\",\"records\":[" + record + "]}";

    [Theory]
    [MemberData(nameof(Fields))]
    public void New_fields_compile_round_trip_and_clear_independently(string name, string value, string zero)
    {
        var encoded = RenderStaticJson.Parse(Input($$"""{"graphic":42,"context":"effect","{{name}}":{{value}}} """));
        Assert.Equal(2, encoded.Schema);
        Assert.Equal(80U, encoded.Stride);
        var table = RenderStaticFile.Read(encoded);
        Assert.Equal(default, table.Find(42, RenderContext.World));
        var first = table.Find(42, RenderContext.Effect);
        Assert.NotEqual(StaticVisualFields.None, first.Fields);
        Assert.Equal(RenderMetadataFile.Encode(encoded), RenderMetadataFile.Encode(RenderStaticJson.Parse(RenderStaticJson.Export(table))));
        using var json = JsonDocument.Parse(RenderStaticJson.Export(table));
        using var expected = JsonDocument.Parse(value);
        Assert.True(JsonElement.DeepEquals(expected.RootElement, json.RootElement.GetProperty("records")[0].GetProperty(name)));

        var cleared = RenderStaticFile.Read(RenderStaticJson.Parse(Input($$"""{"graphic":42,"context":"effect","clear":["{{name}}"]}"""), table));
        var clear = cleared.Find(42, RenderContext.Effect);
        Assert.Equal(StaticVisualFields.None, clear.Fields);
        Assert.Equal(first.Fields, clear.ClearFields);
        Assert.Equal(clear, first.Overlay(clear));
        var explicitZero = RenderStaticFile.Read(RenderStaticJson.Parse(Input($$"""{"graphic":42,"context":"effect","{{name}}":{{zero}}}"""), cleared)).Find(42, RenderContext.Effect);
        Assert.Equal(first.Fields, explicitZero.Fields);
        Assert.Equal(StaticVisualFields.None, explicitZero.ClearFields);
        Assert.NotEqual(clear, explicitZero);
        Assert.Equal(explicitZero, clear.Overlay(explicitZero));
    }

    [Theory]
    [InlineData("effectOrigin", "[32768,0]")]
    [InlineData("effectPivot", "[0,-32769]")]
    [InlineData("contactAlignment", "[1]")]
    [InlineData("cotExtent", "[8,-1]")]
    [InlineData("roofRole", "\"unknown\"")]
    [InlineData("shadowCaster", "\"unknown\"")]
    [InlineData("shadowOrigin", "[1,2,3]")]
    [InlineData("phaseEligible", "0")]
    public void Invalid_new_values_are_refused(string name, string value) =>
        Assert.Throws<InvalidDataException>(() => RenderStaticJson.Parse(Input($$"""{"graphic":1,"{{name}}":{{value}}}""")));

    [Theory]
    [MemberData(nameof(Fields))]
    public void New_fields_reject_null_duplicate_keys_and_overlapping_clear(string name, string value, string zero)
    {
        Assert.Throws<InvalidDataException>(() => RenderStaticJson.Parse(Input($$"""{"graphic":1,"{{name}}":null}""")));
        Assert.Throws<InvalidDataException>(() => RenderStaticJson.Parse(Input($$"""{"graphic":1,"{{name}}":{{value}},"{{name}}":{{zero}}}""")));
        Assert.Throws<InvalidDataException>(() => RenderStaticJson.Parse(Input($$"""{"graphic":1,"{{name}}":{{value}},"clear":["{{name}}"]}""")));
        Assert.Throws<InvalidDataException>(() => RenderStaticJson.Parse(Input($$"""{"graphic":1,"clear":["{{name}}","{{name}}"]}""")));
    }

    [Fact]
    public void Schema1_defaults_keep_the_original_layout_and_install_free_schema2_cli_verifies()
    {
        var defaults = RenderStaticJson.Parse(RenderStaticJson.Export(RenderStaticSeed.Statics()));
        Assert.Equal(1,defaults.Schema);
        Assert.Equal(52U,defaults.Stride);
        string root = Path.Combine(Path.GetTempPath(), "static-schema2-cli-" + Guid.NewGuid().ToString("N"));
        string input = Path.Combine(root,"input"), pack = Path.Combine(root,"pack");
        try
        {
            Directory.CreateDirectory(input);
            File.WriteAllText(Path.Combine(input,"statics.json"),Input("""{"graphic":42,"context":"effect","effectPivot":[-4,7],"shadowCaster":"never"}"""));
            var built = RenderSemanticBuildTests.Cli("--uo",Path.Combine(root,"no-install"),"--only","render-statics","--out",pack,"--render-metadata",input);
            Assert.True(built.Code == 0,built.Output);
            var verified = RenderSemanticBuildTests.Cli("--uo",Path.Combine(root,"no-install"),"--only","render-statics","--out",pack,"--render-metadata",input,"--verify-only");
            Assert.True(verified.Code == 0,verified.Output);
            Assert.Equal(2,RenderStaticFile.Decode(File.ReadAllBytes(Path.Combine(pack,RenderStaticFile.FileName))).Schema);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root,true); }
    }

    [Fact]
    public void Schema2_build_load_and_verify_use_actual_custom_input()
    {
        string pack = Path.Combine(Path.GetTempPath(), "static-schema2-" + Guid.NewGuid().ToString("N"));
        try
        {
            var expected = RenderStaticJson.Parse(Input("""{"graphic":42,"context":"effect","effectOrigin":[-4,7],"effectPivot":[12,13],"contactAlignment":[0,0],"cotExtent":[-2,8],"roofRole":"roofComponent","shadowCaster":"never","shadowOrigin":[2,4],"phaseEligible":false}"""));
            RenderSemanticConvert.Build(pack, [expected]);
            RenderSemanticConvert.Verify(pack, RenderMetadataFamily.Statics, expected);
            RenderSemanticConvert.Verify(pack, RenderMetadataFamily.Statics);
            var loaded = RenderStaticFile.Load(Path.Combine(pack, RenderStaticFile.FileName), out var reason);
            Assert.Null(reason);
            Assert.Equal(RenderStaticFile.Read(expected).Rows.ToArray(), loaded.Rows.ToArray());
            var different = RenderStaticJson.Parse(Input("""{"graphic":42,"context":"effect","effectOrigin":[0,0]}"""));
            Assert.Throws<InvalidDataException>(() => RenderSemanticConvert.Verify(pack, RenderMetadataFamily.Statics, different));
        }
        finally { if (Directory.Exists(pack)) Directory.Delete(pack, true); }
    }
}
