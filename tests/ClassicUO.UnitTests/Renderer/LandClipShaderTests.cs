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
