using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MUOC.Graphics;
using MUOC.Graphics.Fna;
using MUOC.Graphics.Gles;
using MUOC.UnitTests.Ecs;
using Microsoft.Xna.Framework.Graphics;
using Xunit;

namespace MUOC.UnitTests.Graphics
{
    /// <summary>
    /// MUOC.Graphics.Gles embeds committed GLSL ES text made from src/MUOC.Graphics/Shaders/HueSprite.hlsl, so a
    /// build needs no shader compiler. These tests catch a source edited without regenerating, and text that no longer fits what
    /// the device feeds it.
    /// </summary>
    public sealed class GlesShaderTests
    {
        private const string Regenerate = "dotnet build src/MUOC.Graphics.Gles -p:CompileGlesShaders=true (docs/dev/runbook.md, Shader toolchain)";

        private static readonly GlesShaders _shaders = GlesShaders.Load();

        // the source is shared with MUOC.Graphics.SdlGpu
        private static string Folder => Path.Combine(WriteSiteScanner.FindRepoRoot(), "src", "MUOC.Graphics", "Shaders");

        private static (string Name, string Text)[] All =>
        [
            ("QuadVertex", _shaders.QuadVertex), ("InstanceVertex", _shaders.InstanceVertex), ("HuePixel", _shaders.HuePixel)
        ];

        // as ShaderBundleTests: sha256 of the UTF-8 text with CR removed, so CRLF and LF checkouts agree
        private static string Hash(string path) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(File.ReadAllText(path).Replace("\r", "")))).ToLowerInvariant();

        [Fact]
        public void CompiledGles_MatchesItsSource()
        {
            string compiled = Path.Combine(WriteSiteScanner.FindRepoRoot(), "src", "MUOC.Graphics.Gles", "Shaders", "compiled");
            string source = Hash(Path.Combine(Folder, "HueSprite.hlsl"));

            Assert.Equal(All.Select(s => s.Name + ".glsl").Order(), Directory.GetFiles(compiled, "*.glsl").Select(Path.GetFileName).Order());

            foreach ((string name, string text) in All)
            {
                string file = Path.Combine(compiled, name + ".glsl");
                string[] stored = File.ReadAllText(file + ".sha256").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);

                Assert.True(stored.Length == 4, $"{name}.glsl.sha256: two lines of hash and file name expected; regenerate with {Regenerate}");
                Assert.True(stored[0] == source && stored[1] == "HueSprite.hlsl", $"HueSprite.hlsl changed since {name}.glsl was made; regenerate with {Regenerate}");
                Assert.True(stored[2] == Hash(file) && stored[3] == name + ".glsl", $"{name}.glsl is not what the last regenerate wrote; regenerate with {Regenerate}");

                // the embedded text is the committed one, with the LF endings .gitattributes holds
                Assert.DoesNotContain("\r", text);
                Assert.Equal(File.ReadAllText(file), text);
            }
        }

        [Fact]
        public void Shaders_AreVersion300Es_WithHighPrecision()
        {
            foreach ((string name, string text) in All)
            {
                Assert.True(text.StartsWith("#version 300 es\n", StringComparison.Ordinal), name);
                Assert.DoesNotContain("mediump", text);
                Assert.DoesNotContain("lowp", text);
            }

            // a fragment shader has no default float precision of its own, and mediump picks wrong hues on some drivers
            Assert.Contains("precision highp float;", _shaders.HuePixel);
            Assert.Contains("precision highp int;", _shaders.HuePixel);
        }

        [Fact]
        public void UniformBlock_MatchesGfxUniforms()
        {
            string source = File.ReadAllText(Path.Combine(Folder, "HueSprite.hlsl"));
            string block = Regex.Match(source, @"cbuffer\s+Uniforms\b[^{]*\{(.*?)\};", RegexOptions.Singleline).Groups[1].Value;

            Assert.NotEmpty(block);
            block = block.Replace("BACKEND_UNIFORMS", Regex.Match(source, @"#define BACKEND_UNIFORMS (float TargetSign;)").Groups[1].Value);

            int offset = 0;
            var members = Regex.Matches(block, @"^\s*(?:row_major\s+)?(float4x4|float4|float2|float)\s+(\w+)\s*;", RegexOptions.Multiline)
                .Select
                (
                    m =>
                    {
                        int size = m.Groups[1].Value switch { "float4x4" => 64, "float4" => 16, "float2" => 8, _ => 4 };

                        // HLSL packing: a member does not straddle a 16-byte register
                        if (offset % 16 != 0 && offset % 16 + size > 16)
                        {
                            offset += 16 - offset % 16;
                        }

                        var member = (Name: m.Groups[2].Value, Offset: offset);
                        offset += size;

                        return member;
                    }
                )
                .ToArray();

            string[] shared = ["MatrixTransform", "WorldMatrix", "ViewportSize", "Brightlight", "CircleOfTransparencyRadius", "CircleOfTransparencyCentre"];

            Assert.Equal(shared.Concat(["TargetSign", "HalfPixel", "InverseRadius"]), members.Select(m => m.Name));

            foreach ((string name, int at) in members.Take(shared.Length))
            {
                Assert.Equal((int)Marshal.OffsetOf<GfxUniforms>(name), at);
            }

            // the device copies GfxUniforms up to GeoCam (no program of ours reads past it) and then writes its own values
            Assert.Equal((int)Marshal.OffsetOf<GfxUniforms>(nameof(GfxUniforms.GeoCam)), members[shared.Length].Offset);
            int registers = members[^1].Offset / 16 + 1;
            string sign = $"type_Uniforms[{members[shared.Length].Offset / 16}].{"xyzw"[members[shared.Length].Offset % 16 / 4]}";

            foreach ((string name, string text) in All)
            {
                string[] uniforms = Regex.Matches(text, @"^uniform\s+(?!(?:highp\s+)?sampler2D\b)(.*);$", RegexOptions.Multiline)
                    .Select(m => m.Groups[1].Value)
                    .ToArray();

                Assert.Equal(new[] { $"vec4 type_Uniforms[{registers}]" }, uniforms.Select(u => u.Replace("highp ", "")));

                int[] used = Regex.Matches(text, @"(?<!vec4 )type_Uniforms\[(\d+)\]").Select(m => int.Parse(m.Groups[1].Value)).Distinct().ToArray();

                Assert.NotEmpty(used);
                Assert.All(used, i => Assert.InRange(i, 0, registers - 1));

                // both vertex shaders turn targets upside down by the backend's register
                Assert.Equal(name != "HuePixel", text.Contains(sign));
            }

            // the texture slots 0, 1 and 2 are found by these names
            Assert.Equal
            (
                new[] { "Art", "Hues", "Lights" },
                Regex.Matches(_shaders.HuePixel, @"^uniform\s+(?:highp\s+)?sampler2D\s+(\w+);$", RegexOptions.Multiline).Select(m => m.Groups[1].Value).Order()
            );
            Assert.DoesNotContain("sampler", _shaders.QuadVertex);
            Assert.DoesNotContain("sampler", _shaders.InstanceVertex);
        }

        [Fact]
        public void VertexInputs_MatchTheLayouts()
        {
            Assert.Equal(48, FnaStates.QuadVertex.VertexStride);
            Assert.Equal(44, FnaStates.SpriteInstance.VertexStride);

            // attribute locations follow the element order; an instanced draw has the corner stream first
            Assert.Equal(Inputs(FnaStates.QuadVertex.GetVertexElements()), Inputs(_shaders.QuadVertex));
            Assert.Equal
            (
                Inputs(FnaStates.Corner.GetVertexElements().Concat(FnaStates.SpriteInstance.GetVertexElements()).ToArray()),
                Inputs(_shaders.InstanceVertex)
            );
        }

        [Fact]
        public void BothVertexShaders_PassWhatThePixelShaderTakes()
        {
            string[] taken = Varyings(_shaders.HuePixel, "in");

            Assert.Equal(4, taken.Length);
            Assert.Equal(taken, Varyings(_shaders.QuadVertex, "out"));
            Assert.Equal(taken, Varyings(_shaders.InstanceVertex, "out"));
        }

        [Fact]
        public void BothVertexShaders_HaveInvariantPosition()
        {
            Assert.Matches(new Regex("^invariant gl_Position;$", RegexOptions.Multiline), _shaders.QuadVertex);
            Assert.Matches(new Regex("^invariant gl_Position;$", RegexOptions.Multiline), _shaders.InstanceVertex);
            // GLSL ES 3.00 refuses it in a fragment shader
            Assert.DoesNotContain("invariant", _shaders.HuePixel);
        }

        // FNA draws with IsometricWorld.fx and HueSprite.hlsl is its port: nothing else shows that only one of them changed
        [Fact]
        public void ThePort_WasCheckedAgainstTheShaderOfFna()
        {
            string fx = Hash(Path.Combine(WriteSiteScanner.FindRepoRoot(), "src", "MUOC.Renderer", "shaders", "IsometricWorld.fx"));
            string file = Path.Combine(Folder, "IsometricWorld.fx.sha256");

            Assert.True(File.ReadAllText(file).Split(' ')[0] == fx,
                "IsometricWorld.fx changed. If a technique other than HueGeoTechnique did, change HueSprite.hlsl too and regenerate " +
                $"both backends' shaders with {Regenerate} and {SdlGpuShaderTests.Regenerate}. Then write this hash to {file}: {fx}");
        }

        [Fact]
        public void TheCentreOfTheCircle_IsDroppedBeforeTheRoot()
        {
            string beforeRoot = _shaders.HuePixel.Substring(0, _shaders.HuePixel.IndexOf("inversesqrt(", StringComparison.Ordinal));

            // a distance of about 0 instead, which is inside the circle
            Assert.Matches(new Regex(@"if \(_\d+ == 0\.0\)\s*\{\s*_\d+ = 9\.99\d+e\+37;\s*\}\s*else\s*\{[^;]*$"), beforeRoot);
        }

        private static string[] Varyings(string text, string direction) =>
            Regex.Matches(text, $@"^{direction} (?:highp )?(\w+) (v\d);$", RegexOptions.Multiline)
                .Select(m => m.Groups[2].Value + " " + m.Groups[1].Value)
                .Order()
                .ToArray();

        private static string[] Inputs(string text) =>
            Regex.Matches(text, @"^layout\(location = (\d+)\) in (?:highp )?(\w+) (\w+);$", RegexOptions.Multiline)
                .Select(m => $"{m.Groups[1].Value} {m.Groups[2].Value} {m.Groups[3].Value}")
                .Order()
                .ToArray();

        private static string[] Inputs(VertexElement[] elements) =>
            elements.Select
                (
                    (e, location) =>
                    {
                        string type = e.VertexElementFormat switch
                        {
                            VertexElementFormat.Vector2 => "vec2",
                            VertexElementFormat.Vector3 => "vec3",
                            VertexElementFormat.Vector4 or VertexElementFormat.Byte4 => "vec4",
                            _ => throw new InvalidOperationException(e.VertexElementFormat.ToString())
                        };

                        string semantic = e.VertexElementUsage switch
                        {
                            VertexElementUsage.Position => "POSITION",
                            VertexElementUsage.Normal => "NORMAL",
                            VertexElementUsage.TextureCoordinate => "TEXCOORD",
                            _ => throw new InvalidOperationException(e.VertexElementUsage.ToString())
                        };

                        return $"{location} {type} in_var_{semantic}{e.UsageIndex}";
                    }
                )
                .Order()
                .ToArray();
    }
}
