using System;
using System.IO;
using System.Linq;
using System.Reflection;
using ClassicUO.UnitTests.Ecs;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class GeoAlphaDepthTests
{
    private static readonly Lazy<Func<float, bool, float?>> FragmentDepth = new(CompileFragmentDepth);

    [Theory]
    [InlineData(1300f, 1f, true)]  // review reproduction: raw -0.02 against clear
    [InlineData(1300f, .2f, true)] // and against a farther opaque surface
    [InlineData(1300f, 2.98023223876953125e-8f, true)] // smallest positive .5 - float below .5
    [InlineData(1300f, 0f, false)] // unequal surfaces clamped to zero are not a tie
    [InlineData(1250f, 1f, true)]  // exact near endpoint
    [InlineData(1250f, 0f, false)]
    [InlineData(-1300f, 1f, false)] // far saturation cannot win strict testing
    [InlineData(-1250f, 1f, false)]
    [InlineData(0f, .5f, true)] // interior geometric ties still pass
    [InlineData(0f, .4f, false)]
    public void LateAlphaPreservesStrictWinsAtSaturation(float surface, float stored, bool expected)
    {
        // Execute the production PSMainGeo depth/discard body, then the inclusive D32 pipeline comparison.
        float? depth = FragmentDepth.Value(surface, true);
        Assert.Equal(expected, depth.HasValue && depth.Value <= stored);
    }

    [Theory]
    [InlineData(1300f, 0f)]
    [InlineData(-1300f, 1f)]
    [InlineData(0f, .5f)]
    public void OtherGeoFragmentsKeepTheirOriginalDepth(float surface, float expected)
    {
        // Opaque, baked alpha, shadows and effects do not carry FLAG_ALPHA_TIE.
        Assert.Equal(expected, FragmentDepth.Value(surface, false));
    }

    private static Func<float, bool, float?> CompileFragmentDepth()
    {
        // This scalar HLSL body is also valid C# after substituting discard and the float literal suffixes.
        // Execute its actual branches, rather than maintaining a second copy of the saturation policy.
        // Geometry and colour are supplied at the function boundary; this is not a GPU/driver test.
        string shader = File.ReadAllText(Path.Combine(WriteSiteScanner.FindRepoRoot(), "src", "Uo.Render", "Shaders", "sprite.hlsl"));
        int start = shader.IndexOf('{', shader.IndexOf("float4 PSMainGeo(", StringComparison.Ordinal));
        int end = start, braces = 0;
        do
        {
            if (shader[end] == '{') braces++;
            if (shader[end] == '}') braces--;
            end++;
        } while (braces != 0);
        string body = shader[start..end].Replace("discard;", "throw new Discard();");
        body = System.Text.RegularExpressions.Regex.Replace(body, @"\b(\d+\.\d+)(?![\w.])", "$1f");
        string source = $$"""
            using System;
            public static class Probe
            {
                const uint FLAG_ALPHA_TIE = 0x2000000u;
                struct VSOut
                {
                    public (uint x, uint y) hueFlags;
                    public (float x, float y) geoB;
                    public float surface;
                }
                sealed class Discard : Exception { }
                static float GeoDepth(VSOut i) => i.surface;
                static float PSMain(VSOut i) => 0;
                static float saturate(float x) => Math.Clamp(x, 0f, 1f);
                static float asfloat(uint x) => BitConverter.UInt32BitsToSingle(x);
                static float PSMainGeo(VSOut i, out float depthOut) {{body}}
                public static float? Run(float surface, bool alphaTie)
                {
                    var i = new VSOut { surface = surface, geoB = (0f, 1f / 2500f),
                        hueFlags = (0u, alphaTie ? FLAG_ALPHA_TIE : 0u) };
                    try { PSMainGeo(i, out float depth); return depth; }
                    catch (Discard) { return null; }
                }
            }
            """;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("GeoDepthProbe", new[] { CSharpSyntaxTree.ParseText(source) }, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var assembly = new MemoryStream();
        var result = compilation.Emit(assembly);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return Assembly.Load(assembly.ToArray()).GetType("Probe")!.GetMethod("Run")!
            .CreateDelegate<Func<float, bool, float?>>();
    }
}
