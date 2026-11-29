using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer
{
    public class LandClipShaderTests
    {
        [Theory]
        [InlineData("sprite_vslandclip.spv", "sprite_pslandclip.spv")]
        [InlineData("sprite_vslandclip.spv", "sprite_ps.spv")]
        [InlineData("sprite_vslandsurface.spv", "sprite_pslandsurface.spv")]
        public void VulkanStagesHaveMatchingLocationsAndTypes(string vertex, string fragment)
        {
            var outputs = Interface(vertex, 3);
            var inputs = Interface(fragment, 1);
            foreach (var input in inputs)
            {
                Assert.True(outputs.TryGetValue(input.Key, out string type), $"{vertex} lacks location {input.Key}");
                Assert.Equal(input.Value, type);
            }
        }

        [Theory]
        [InlineData("sprite_pslandclip.spv")]
        [InlineData("sprite_pslandsurface.spv")]
        public void LandFragmentShadersNeverOutputDepth(string resource)
        {
            foreach (var instruction in Instructions(resource))
                Assert.False(instruction[0] == 71 && instruction.Length >= 4 && instruction[2] == 11 && instruction[3] == 22,
                    "OpDecorate BuiltIn FragDepth would replace vertex-generated object depth");
        }

        [Fact]
        public void ShadowUsesTheSameSurfacePredicateAsItsCaster()
        {
            string root = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(root, "ClassicUO.sln"))) root = Directory.GetParent(root)!.FullName;
            string gpu = File.ReadAllText(Path.Combine(root, "src/Uo.Render/Shaders/sprite.hlsl"));
            string legacy = File.ReadAllText(Path.Combine(root, "src/ClassicUO.Renderer/shaders/IsometricWorld.fx"));
            string gpuCut = gpu.Split("float4 PSMain(VSOut i)")[1].Split("#endif")[0];
            string legacyCut = legacy.Split("float4 PixelShaderLandClip(")[1].Split("technique HueLandClipTechnique")[0];
            Assert.Contains("discard", gpuCut);
            Assert.Contains("discard", legacyCut);
            Assert.DoesNotContain("MODE_SHADOW", gpuCut);
            Assert.DoesNotContain("SHADOW", legacyCut);
        }

        [Fact]
        public void PromotedObjectTestKeyStaysIndependentOfTheLandVariant()
        {
            string root = ClassicUO.UnitTests.Ecs.WriteSiteScanner.FindRepoRoot();
            string source = File.ReadAllText(Path.Combine(root, "src/Uo.Render/Shaders/sprite.hlsl")).Replace("\r", "");
            Assert.Contains($"#define LEGACY_DEPTH_SECONDARY_MASK {TieDepth.LegacySecondaryMask}u", source);
            source = source.Replace("testDepth |= LEGACY_DEPTH_SECONDARY_MASK;", "testDepth |= 127u;");
            string key = source.Split("uint testDepth = inst.depth;")[1].Split("float depth =")[0];
            Assert.Equal(@"
    if (Pass != 0 && !orderedEffect && mode != MODE_SHADOW && (blendLo != 0 || (lbits & LIGHT_ADDITIVE) != 0 || (LateOpaqueFirst != 0 && (flags & FLAG_ZTEST) == 0)))
        testDepth |= 127u;
    ".Replace("\r", ""), key);
            string land = source.Split("float depth = 0.5 - (float)(int)(testDepth - CamDepth) * DepthScale;")[1].Split("o.pos =")[0];
            Assert.Equal(1, land.Split("depth =").Length - 1);
            Assert.Contains("#ifdef LAND_SURFACE\n    depth =", land);
        }

        [Fact]
        public void CompiledLandPredicateFetchesTheSurfaceAndKillsRejectedFragments()
        {
            // Follow the committed SPIR-V data/control dependencies, rather than just looking
            // for a kill that could belong to an unrelated alpha test.
            var ops = Instructions("sprite_pslandclip.spv").ToArray();
            uint surface = ops.Single(o => o[0] == 71 && o[2] == 33 && o[3] == 3)[1];
            uint loaded = ops.Single(o => o[0] == 61 && o[3] == surface)[2];
            uint image = ops.Single(o => o[0] == 100 && o[3] == loaded)[2];
            uint fetch = ops.Single(o => o[0] == 95 && o[3] == image)[2];
            uint red = ops.Single(o => o[0] == 81 && o[3] == fetch && o[4] == 0)[2];
            var compare = ops.Single(o => o[0] == 186 && o[3] == red);
            var epsilonAdd = ops.Single(o => o[0] == 129 && o[2] == compare[4]);
            uint epsilon = ops.Single(o => o[0] == 43 && o.Length == 4 && o[3] == (uint)BitConverter.SingleToInt32Bits(LandSurface.Epsilon))[2];
            Assert.Contains(epsilon, epsilonAdd.Skip(3));
            var branch = ops.Single(o => o[0] == 250 && o[1] == compare[2]);
            int rejected = Array.FindIndex(ops, o => o[0] == 248 && o[1] == branch[2]);
            Assert.True(rejected >= 0);
            Assert.Equal(252u, ops[rejected + 1][0]);
        }

        private static IEnumerable<uint[]> Instructions(string resource)
        {
            using var stream = typeof(Uo.Render.Renderer).Assembly.GetManifestResourceStream(resource);
            Assert.NotNull(stream);
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            byte[] binary = bytes.ToArray();
            uint[] words = new uint[binary.Length / 4];
            Buffer.BlockCopy(binary, 0, words, 0, binary.Length);
            Assert.Equal(0x07230203u, words[0]);
            for (int i = 5; i < words.Length;)
            {
                int count = (int)(words[i] >> 16);
                Assert.True(count > 0);
                uint[] op = words.AsSpan(i, count).ToArray();
                op[0] &= 0xFFFF;
                yield return op;
                i += count;
            }
        }

        private static Dictionary<uint, string> Interface(string resource, uint storage)
        {
            var locations = new Dictionary<uint, uint>();
            var types = new Dictionary<uint, uint[]>();
            var variables = new Dictionary<uint, uint>();
            foreach (var op in Instructions(resource))
            {
                if (op[0] == 71 && op[2] == 30) locations[op[1]] = op[3];
                if (op[0] is 21 or 22 or 23 or 32) types[op[1]] = op;
                if (op[0] == 59 && op[3] == storage) variables[op[2]] = op[1];
            }
            string Shape(uint id)
            {
                uint[] op = types[id];
                return op[0] switch
                {
                    32 => Shape(op[3]),
                    23 => $"{Shape(op[2])}x{op[3]}",
                    22 => $"float{op[2]}",
                    21 => $"int{op[2]}signed{op[3]}",
                    _ => throw new InvalidDataException()
                };
            }
            return variables.Where(v => locations.ContainsKey(v.Key)).ToDictionary(v => locations[v.Key], v => Shape(v.Value));
        }
    }
}
