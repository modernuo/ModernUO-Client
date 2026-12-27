using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ClassicUO.UnitTests.Ecs;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Renderer
{
    /// <summary>
    /// Uo.Render embeds committed shader binaries (src/Uo.Render/Shaders/compiled), so a build needs no dxc. These tests catch
    /// a shader source edited without regenerating the binaries, and a build that lost a binary. The Metal ones are text, and no
    /// Mac runs these tests, so what SDL and the renderer expect of them is read in that text.
    /// </summary>
    public class ShaderBundleTests
    {
        private const string Regenerate = "dotnet build src/Uo.Render -p:CompileShaders=true (docs/dev/runbook.md, Shader toolchain)";

        [Theory]
        [InlineData(0u, 0u, 0u)]
        [InlineData(1u, 0u, 1u)]
        [InlineData(0u, 1u, 2u)]
        [InlineData(1u, 1u, 3u)]
        public void FrameModesShareTheFinalUniformWord(uint opaqueFirst, uint gradient, uint encoded)
        {
            var uniforms = new global::Uo.Render.FrameUniforms { LateOpaqueFirst = opaqueFirst, CotGradient = gradient };
            Assert.Equal(160, System.Runtime.InteropServices.Marshal.SizeOf<global::Uo.Render.FrameUniforms>());
            Assert.Equal(156, System.Runtime.InteropServices.Marshal.OffsetOf<global::Uo.Render.FrameUniforms>("WorldModes").ToInt32());
            Assert.Equal(encoded, uniforms.WorldModes);
            uniforms.LateOpaqueFirst = 1u - opaqueFirst;
            Assert.Equal(gradient, uniforms.CotGradient);
            uniforms.CotGradient = 1u - gradient;
            Assert.Equal(1u - opaqueFirst, uniforms.LateOpaqueFirst);
        }

        [Fact]
        public void CompiledShaders_MatchTheirSource()
        {
            string shaders = Path.Combine(WriteSiteScanner.FindRepoRoot(), "src", "Uo.Render", "Shaders");
            string[] sources = Directory.GetFiles(shaders, "*.hlsl");

            sources.Should().NotBeEmpty();

            foreach (string source in sources)
            {
                string name = Path.GetFileName(source);
                string hashFile = Path.Combine(shaders, "compiled", name + ".sha256");

                File.Exists(hashFile).Should().BeTrue($"{name} has no compiled shaders; regenerate with {Regenerate}");

                // the same hash the regenerate target writes: sha256 of the UTF-8 text with CR removed (CRLF and LF checkouts agree)
                string text = File.ReadAllText(source).Replace("\r", "");
                string actual = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
                string[] stored = File.ReadAllLines(hashFile);

                stored[0].Should().Be(actual + "  " + name, $"Shaders/{name} changed since its compiled shaders were made; regenerate with {Regenerate} and commit Shaders/compiled");

                // then the hash of each compiled file (there is one source): made together, and none missing or left over
                string[] files = Directory.GetFiles(Path.Combine(shaders, "compiled")).Where(f => f != hashFile).OrderBy(f => f, StringComparer.Ordinal).ToArray();
                stored.Skip(1).Should().Equal(files.Select(f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))).ToLowerInvariant() + "  " + Path.GetFileName(f)));
            }

            sources.Should().ContainSingle("the hash file of each source lists all compiled files");
        }

        [Fact]
        public void UoRender_EmbedsDxilAndSpirv()
        {
            string[] names = typeof(global::Uo.Render.Renderer).Assembly.GetManifestResourceNames();

            names.Should().Contain(new[] { "sprite_vs.dxil", "sprite_ps.dxil", "sprite_vs.spv", "sprite_ps.spv" });

            // every variant in both formats: D3D12 takes DXIL, Vulkan (the client's Gpu path) takes SPIR-V
            var dxil = names.Where(n => n.EndsWith(".dxil")).Select(Path.GetFileNameWithoutExtension).OrderBy(n => n);
            var spirv = names.Where(n => n.EndsWith(".spv")).Select(Path.GetFileNameWithoutExtension).OrderBy(n => n);
            spirv.Should().Equal(dxil);

            global::Uo.Render.Renderer.SpirvShadersEmbedded.Should().BeTrue();
        }

        [Fact]
        public void EveryVariant_HasMsl()
        {
            string[] names = typeof(global::Uo.Render.Renderer).Assembly.GetManifestResourceNames();

            names.Where(n => n.EndsWith(".msl")).Select(Path.GetFileNameWithoutExtension).Order()
                .Should().Equal(names.Where(n => n.EndsWith(".spv")).Select(Path.GetFileNameWithoutExtension).Order());

            // and the renderer creates each of them, so the tests below see them all
            Shaders().Select(s => s.Name).Order().Should().Equal(names.Where(n => n.EndsWith(".msl")).Select(Path.GetFileNameWithoutExtension).Order());

            foreach (Shader shader in Shaders())
            {
                shader.Msl.Should().StartWith("#pragma clang").And.NotContain("\r");
            }
        }

        // SDL looks the function up by this name, in the text as SPIRV-Cross wrote it
        [Fact]
        public void EntryPoint_IsTheTranslatedName()
        {
            foreach (Shader shader in Shaders())
            {
                Regex.Matches(shader.Msl, @"^(vertex|fragment) \w+ (\w+)\(", RegexOptions.Multiline).Select(m => m.Groups[1].Value + " " + m.Groups[2].Value)
                    .Should().Equal(new[] { (shader.Vertex ? "vertex " : "fragment ") + shader.Entry }, shader.Name);
            }
        }

        // SDL_CreateGPUShader: [[buffer]] uniform buffers, then storage buffers; [[texture]] and [[sampler]] the sampled textures.
        // Which buffer has which number is in the SPIR-V, where the sets keep them apart.
        [Fact]
        public void Msl_UsesSdlsBindingOrder()
        {
            foreach (Shader shader in Shaders())
            {
                var expected = new List<string>();

                foreach ((string name, uint set, uint binding) in SpirvBindings(shader.Spirv))
                {
                    if (set == (shader.Vertex ? 1 : 3))
                    {
                        binding.Should().BeLessThan(shader.Uniforms, $"{shader.Name}, {name}");
                        expected.Add($"constant {name} [[buffer({binding})]]");
                    }
                    else if (binding < shader.Samplers)
                    {
                        set.Should().Be(2, $"{shader.Name}, {name}");
                        expected.Add($"texture {name} [[texture({binding})]]");
                        expected.Add($"sampler {name}Smplr [[sampler({binding})]]");
                    }
                    else
                    {
                        set.Should().Be(shader.Vertex ? 0u : 2u, $"{shader.Name}, {name}");
                        (binding - shader.Samplers).Should().BeLessThan(shader.StorageBuffers, $"{shader.Name}, {name}");
                        expected.Add($"device {name} [[buffer({binding - shader.Samplers + shader.Uniforms})]]");
                    }
                }

                string parameters = Regex.Match(shader.Msl, @"^(?:vertex|fragment) \w+ \w+\((.*)\)$", RegexOptions.Multiline).Groups[1].Value;
                Regex.Matches(parameters, @"(?:const )?(constant|device|texture|sampler)[^,\[]*?(\w+) (\[\[(?:buffer|texture|sampler)\(\d+\)\]\])")
                    .Select(m => $"{m.Groups[1].Value} {m.Groups[2].Value} {m.Groups[3].Value}").Order()
                    .Should().Equal(expected.Order(), shader.Name);
                Regex.Matches(parameters, @"\[\[(?:buffer|texture|sampler)\(").Count.Should().Be(expected.Count, shader.Name);
            }
        }

        // Metal lays a struct out by its members' types; the renderer writes the buffers as the other formats read them.
        [Fact]
        public void Msl_ReadsTheBuffersAsTheOtherFormatsDo()
        {
            var sizes = new Dictionary<string, int>();

            foreach (Shader shader in Shaders())
            {
                Dictionary<string, string[]> spirv = SpirvStructs(shader.Spirv);

                foreach (Match match in Regex.Matches(shader.Msl, @"^struct ((?!spv|type_StructuredBuffer|type_ByteAddressBuffer)\w+(?<!_in|_out))\n\{\n(.*?)^\};", RegexOptions.Multiline | RegexOptions.Singleline))
                {
                    string name = match.Groups[1].Value;
                    var offsets = new List<string>();
                    int at = 0, alignment = 0;

                    foreach (Match member in Regex.Matches(match.Groups[2].Value, @"^    (\w+) (\w+);$", RegexOptions.Multiline))
                    {
                        (int size, int align) = member.Groups[1].Value switch
                        {
                            "int" or "uint" or "float" => (4, 4),
                            "int2" or "uint2" or "float2" => (8, 8),
                            "Instance" => (32, 4),
                            string type => throw new InvalidDataException($"{shader.Name}: the test does not know the layout of {type}")
                        };
                        at = (at + align - 1) / align * align;
                        offsets.Add($"{member.Groups[2].Value} {at}");
                        at += size;
                        alignment = Math.Max(alignment, align);
                    }

                    offsets.Should().HaveCount(match.Groups[2].Value.Count(c => c == '\n'), name).And.Equal(spirv[name], $"{shader.Name}, {name}");
                    sizes[name] = (at + alignment - 1) / alignment * alignment;
                }
            }

            sizes["Instance"].Should().Be(Marshal.SizeOf<global::Uo.Render.SpriteInstance>());
            sizes["type_Frame"].Should().Be(Marshal.SizeOf<global::Uo.Render.FrameUniforms>());
            sizes["type_LandFrame"].Should().Be(UniformSize("LandUniforms"));
            sizes["type_TieFrame"].Should().Be(UniformSize("TieUniforms"));
            sizes["TieEntry"].Should().Be(Marshal.SizeOf<global::Uo.Render.TieDraw>());
#if CUO_DEVTOOLS
            sizes["CotProbeInput"].Should().Be(Marshal.SizeOf<global::Uo.Render.CotProbeInput>());
#endif

            static int UniformSize(string name) =>
                Marshal.SizeOf(typeof(global::Uo.Render.Renderer).GetNestedType(name, BindingFlags.NonPublic));
        }

        // The land surface, the land's colour and the objects are drawn by different programs over the same pixels. The arithmetic
        // of the position is written out (spvFMul and the like) so that Metal does not fuse it in one and not in the other, and
        // it has to be the same arithmetic in all of them.
        [Fact]
        public void DepthOutput_IsInvariant()
        {
            var values = new Dictionary<string, int>();
            var positions = new Dictionary<string, string>();

            foreach (Shader shader in Shaders())
            {
                if (shader.Entry == "VSMain")
                {
                    shader.Msl.Should().Contain("    float4 gl_Position [[position, invariant]];", shader.Name);
                    string msl = shader.Msl;

                    // the one meant difference: with depth_model on, sprite_vsgeo draws every sprite, and it first takes a mobile
                    // layer's anchor mark (LIGHT_GEOMOB) out of the light word
                    if (shader.Name == "sprite_vsgeo")
                    {
                        const string GeoMob = @"(= \w+) & 4294926335u;";
                        Regex.Matches(msl, GeoMob).Count.Should().Be(1);
                        msl = Regex.Replace(msl, GeoMob, "$1;");
                    }

                    positions.Add(shader.Name, PositionCalculation(msl, values));
                }

                // all others keep the depth of the vertices, and early depth testing
                shader.Msl.Contains("[[depth(").Should().Be(shader.Name == "sprite_psgeo", shader.Name);
            }

            positions.Keys.Should().BeEquivalentTo("sprite_vs", "sprite_vsgeo", "sprite_vslandclip", "sprite_vslandsurface", "sprite_vstie");
            positions["sprite_vs"].Should().StartWith("spvFMul(").And.ContainAll("Instances._m0[gi]", "Frame.CamPx", "Frame.CamFrac", "Frame.Scale", "Frame.InvViewport");

            foreach ((string name, string position) in positions)
            {
                position.Should().Be(positions["sprite_vs"], name);
            }
        }

        // The x and y of a vertex's position, written as one expression of the program's inputs: a temporary is put in where it is
        // used, a variable with several assignments becomes the number (the same in all programs, by "values") of the list of them
        // with their conditions, and the instance number, which the programs find in different ways, is gi.
        private static string PositionCalculation(string msl, Dictionary<string, int> values)
        {
            string index = Regex.Match(msl, @"Instances\._m0\[((?>[^\[\]]+|\[(?<open>)|\](?<-open>))+)\]").Groups[1].Value;
            msl = Regex.Replace(msl, $@"(?<![\w.]){Regex.Escape(index)}(?!\w)", "gi");

            var assignments = new Dictionary<string, List<(string Member, string Value, string[] Conditions)>>();
            var blocks = new Stack<string>();
            string previous = "", lastIf = "";
            bool body = false;

            foreach (string line in msl.Split('\n').Select(l => l.Trim()))
            {
                body |= line.StartsWith("vertex ", StringComparison.Ordinal);

                if (line == "{")
                {
                    blocks.Push(previous == "else" ? "!" + lastIf : previous.StartsWith("if (", StringComparison.Ordinal) ? previous[3..] : "");
                }
                else if (line.StartsWith('}') && blocks.Count > 0)
                {
                    string closed = blocks.Pop();
                    lastIf = closed.StartsWith('(') ? closed : lastIf;
                }
                else if (body || line.StartsWith("constant ", StringComparison.Ordinal))
                {
                    Match match = Regex.Match(line, @"^(?:[\w:]+(?:<[^=]*>)? )*(\w+)((?:\.\w+)*) = (.+);$");

                    if (match.Success && match.Groups[1].Value != "gi")
                    {
                        if (!assignments.TryGetValue(match.Groups[1].Value, out var list))
                        {
                            assignments.Add(match.Groups[1].Value, list = new());
                        }

                        list.Add((match.Groups[2].Value, match.Groups[3].Value, blocks.Where(c => c.Length > 0).ToArray()));
                    }
                }

                previous = line;
            }

            var known = new Dictionary<string, string>();

            string position = assignments["out"].Single(a => a.Member == ".gl_Position").Value;
            string x = assignments[position].Select(a => Regex.Match(a.Value, @"^float4\((\w+)\.x, -\1\.y, ")).Single(m => m.Success).Groups[1].Value;

            return Expand(x);

            string Expand(string expression) =>
                SingleParentheses(Regex.Replace(expression, @"(?<![\w.])[A-Za-z_]\w*", m => assignments.ContainsKey(m.Value) ? Value(m.Value) : m.Value));

            // ((a)) is (a): how many a value gets depends on whether it went through a temporary
            static string SingleParentheses(string text)
            {
                for (var open = new Stack<int>(); ; open.Clear())
                {
                    int closedAt = -1, closedFrom = -1, i = 0;

                    for (; i < text.Length; i++)
                    {
                        if (text[i] == '(')
                        {
                            open.Push(i);
                        }
                        else if (text[i] == ')')
                        {
                            int from = open.Pop();

                            if (closedFrom == from + 1 && closedAt == i - 1)
                            {
                                break;
                            }

                            (closedFrom, closedAt) = (from, i);
                        }
                    }

                    if (i == text.Length)
                    {
                        return text;
                    }

                    text = text.Remove(closedAt, 1).Remove(closedFrom, 1);
                }
            }

            string Value(string name)
            {
                if (known.TryGetValue(name, out string value))
                {
                    return value;
                }

                known[name] = "loop"; // a variable that is assigned from itself
                var list = assignments[name];

                if (list.Count == 1 && list[0].Member.Length == 0)
                {
                    value = Expand(list[0].Value);

                    // parentheses, unless it is one name, call or constructor
                    value = Regex.IsMatch(value, @"^[^ (]*(\((?>[^()]+|\((?<open>)|\)(?<-open>))*\))?[^ ()]*$") ? value : $"({value})";
                }
                else
                {
                    string[] assigned = list.Select(a => $"{a.Member} = {Expand(a.Value)}").ToArray();
                    string all = string.Join("; ", list.Select((a, i) => $"{assigned[i]} when {string.Join(" and ", a.Conditions.Select(Expand))}"));

                    // the same whole value on every path is that value
                    if (assigned.Distinct().Count() == 1 && list[0].Member.Length == 0)
                    {
                        value = assigned[0][3..];
                    }
                    else
                    {
                        if (!values.TryGetValue(all, out int number))
                        {
                            values.Add(all, number = values.Count);
                        }

                        value = $"#{number}";
                    }
                }

                return known[name] = value;
            }
        }

        // uvw.z is an interpolated page number: sampling rounds it, and a chip may give 4.9999998 for 5, so a cut must round too
        [Fact]
        public void Msl_RoundsThePageNumber()
        {
            foreach (Shader shader in Shaders().Where(s => !s.Vertex && s.Name.StartsWith("sprite_", StringComparison.Ordinal)))
            {
                Regex.Matches(shader.Msl, @"\bu?int\(in\.in_var_TEXCOORD0\.z[^)]*\)").Select(m => m.Value).Distinct()
                    .Should().Equal(new[] { "int(in.in_var_TEXCOORD0.z + 0.5)" }, shader.Name);
            }
        }

        // Metal refuses a pipeline whose pixel shader reads what its vertex shader does not write, or in another type
        [Theory]
        [InlineData("sprite_vs", "sprite_ps")]
        [InlineData("sprite_vsgeo", "sprite_psgeo")]
        [InlineData("sprite_vslandclip", "sprite_pslandclip")]
        [InlineData("sprite_vslandclip", "sprite_ps")]
        [InlineData("sprite_vslandsurface", "sprite_pslandsurface")]
        [InlineData("sprite_vstie", "sprite_pstieopaque")]
        [InlineData("sprite_vstie", "sprite_pstiealpha")]
#if CUO_DEVTOOLS
        [InlineData("cot_probe_vs", "cot_probe_ps")]
#endif
        public void MslStages_FitTogether(string vertex, string fragment)
        {
            string[] written = Varyings(vertex, "out"), read = Varyings(fragment, "in");

            read.Should().NotBeEmpty().And.BeSubsetOf(written);

            static string[] Varyings(string name, string direction)
            {
                Shader shader = Shaders().Single(s => s.Name == name);
                string body = Regex.Match(shader.Msl, $@"^struct {shader.Entry}_{direction}\n\{{\n(.*?)^\}};", RegexOptions.Multiline | RegexOptions.Singleline).Groups[1].Value;

                return Regex.Matches(body, @"(\w+) \w+ \[\[user\((locn\d+)\)").Select(m => m.Groups[2].Value + " " + m.Groups[1].Value).ToArray();
            }
        }

        // Metal's and Vulkan's instance and vertex numbers contain the draw's first ones, Direct3D's do not. The renderer passes its
        // offsets in the uniforms instead.
        [Fact]
        public void EveryDraw_StartsAtInstanceAndVertexZero()
        {
            string source = RendererSource();
            MatchCollection draws = Regex.Matches(source, @"(?:SDL_DrawGPU\w+|DrawFramePrimitives<\w+>)\((?!IntPtr).*?\);", RegexOptions.Singleline);

            draws.Count.Should().Be(9);
            draws.Select(m => m.Value).Where(d => !d.EndsWith(", 0, 0);")).Should().Equal("SDL_DrawGPUPrimitives(pass, vertexCount, instanceCount, firstVertex, firstInstance);" /* what DrawFramePrimitives is given */);
        }

        private sealed record Shader(string Name, string Entry, bool Vertex, uint Samplers, uint StorageBuffers, uint Uniforms)
        {
            public string Msl => Encoding.UTF8.GetString(Resource(Name + ".msl"));

            public uint[] Spirv => MemoryMarshal.Cast<byte, uint>(Resource(Name + ".spv")).ToArray();
        }

        private static byte[] Resource(string name)
        {
            using Stream stream = typeof(global::Uo.Render.Renderer).Assembly.GetManifestResourceStream(name);
            stream.Should().NotBeNull(name);
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);

            return bytes;
        }

        private static string RendererSource() =>
            string.Concat(Directory.GetFiles(Path.Combine(WriteSiteScanner.FindRepoRoot(), "src", "Uo.Render"), "*.cs").Order(StringComparer.Ordinal).Select(File.ReadAllText));

        // as the renderer creates them: what it tells SDL is what SDL binds
        private static Shader[] Shaders() =>
            Regex.Matches(RendererSource(), @"CreateShader\(""(\w+)"", ""(\w+)"", SDL_GPUShaderStage\.SDL_GPU_SHADERSTAGE_(VERTEX|FRAGMENT), (\d+), (\d+), (\d+)\)")
                .Select(m => new Shader(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value == "VERTEX", uint.Parse(m.Groups[4].Value), uint.Parse(m.Groups[5].Value), uint.Parse(m.Groups[6].Value)))
#if !CUO_DEVTOOLS
                .Where(s => !s.Name.StartsWith("cot_probe"))
#endif
                .ToArray();

        private static IEnumerable<uint[]> Instructions(uint[] words)
        {
            for (int i = 5; i < words.Length; i += (int)(words[i] >> 16))
            {
                yield return words[i..(i + (int)(words[i] >> 16))];
            }
        }

        private static string Text(ReadOnlySpan<uint> words)
        {
            ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(words);

            return Encoding.UTF8.GetString(bytes[..bytes.IndexOf((byte)0)]);
        }

        private static Dictionary<uint, string> SpirvNames(uint[] words) =>
            Instructions(words).Where(w => (w[0] & 0xffff) == 5 /* OpName */).ToDictionary(w => w[1], w => Text(w.AsSpan(2)).Replace('.', '_'));

        private static (string Name, uint Set, uint Binding)[] SpirvBindings(uint[] words)
        {
            Dictionary<uint, string> names = SpirvNames(words);
            uint[][] decorations = Instructions(words).Where(w => (w[0] & 0xffff) == 71 /* OpDecorate */).ToArray();
            var sets = decorations.Where(w => w[2] == 34 /* DescriptorSet */).ToDictionary(w => w[1], w => w[3]);

            return decorations.Where(w => w[2] == 33 /* Binding */).Select(w => (names[w[1]], sets[w[1]], w[3])).ToArray();
        }

        private static Dictionary<string, string[]> SpirvStructs(uint[] words)
        {
            Dictionary<uint, string> names = SpirvNames(words);
            var members = Instructions(words).Where(w => (w[0] & 0xffff) == 6 /* OpMemberName */).ToDictionary(w => (w[1], w[2]), w => Text(w.AsSpan(3)));

            return Instructions(words).Where(w => (w[0] & 0xffff) == 72 /* OpMemberDecorate */ && w[3] == 35 /* Offset */ && members.ContainsKey((w[1], w[2])))
                .GroupBy(w => names[w[1]])
                .ToDictionary(g => g.Key, g => g.OrderBy(w => w[2]).Select(w => $"{members[(w[1], w[2])]} {w[4]}").ToArray());
        }
    }
}
