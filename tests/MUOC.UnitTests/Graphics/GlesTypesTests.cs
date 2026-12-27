using System.IO;
using System.Linq;
using MUOC.Graphics.Gles;
using MUOC.UnitTests.Ecs;
using Mono.Cecil;
using Xunit;

namespace MUOC.UnitTests.Graphics
{
    public sealed class GlesTypesTests
    {
        // The backend stays when FNA goes: it uses the interface and the math types in its signatures, and nothing else.
        // SDL (our own bindings) is named in one file only, which another window system would replace.
        [Fact]
        public void TheProject_NamesNoFnaGraphicsType()
        {
            using ModuleDefinition module = ModuleDefinition.ReadModule(typeof(GlesGfxDevice).Assembly.Location);
            string[] types = module.GetTypeReferences().Select(t => t.FullName).ToArray();

            Assert.Contains("MUOC.Graphics.GfxDevice", types);
            Assert.Empty(types.Where(t => t.StartsWith("Microsoft.Xna.")).Except(new[]
            {
                "Microsoft.Xna.Framework.Rectangle", "Microsoft.Xna.Framework.Vector2", "Microsoft.Xna.Framework.Vector4", "Microsoft.Xna.Framework.Matrix"
            }));
            Assert.DoesNotContain(types, t => t.StartsWith("MUOC.Graphics.Fna"));
            Assert.Empty(module.ModuleReferences.Where(r => r.Name.Length != 0)); // no DllImport

            // the text too: a using that the compiler drops, or one behind a condition
            string folder = Path.Combine(WriteSiteScanner.FindRepoRoot(), "src", "MUOC.Graphics.Gles");
            string[] sources = Directory.GetFiles(folder, "*.cs");
            Assert.NotEmpty(sources);

            foreach ((string file, string line) in sources.SelectMany(f => File.ReadLines(f).Select(l => (Path.GetFileName(f), l.Split("//")[0]))))
            {
                Assert.DoesNotContain("Framework" + ".Graphics", line); // in two parts for FnaTypesTests

                if (file != "IGlWindowSystem.cs")
                {
                    Assert.DoesNotContain("SDL", line);
                }
            }
        }
    }
}
