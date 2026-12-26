// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Mono.Cecil;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    public sealed class FnaReferenceTests
    {
        // Every project that may name FNA.Core.csproj. The list may only shrink: a project that needs the basic types
        // references src/Uo.Xna.
        private static readonly string[] _allowed =
        {
            "src/ClassicUO.Client/ClassicUO.Client.csproj",
            "src/ClassicUO.Graphics.Fna/ClassicUO.Graphics.Fna.csproj",
            "src/ClassicUO.IO/ClassicUO.IO.csproj",
            "src/ClassicUO.Renderer/ClassicUO.Renderer.csproj",
            "src/ClassicUO.Utility/ClassicUO.Utility.csproj"
        };

        private static string Root([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", ".."));

        private static string Slashes(string path) => path.Replace('\\', '/');

        [Fact]
        public void OnlyTheseProjects_ReferenceFna()
        {
            string root = Root();
            string[] found = new[] { "src", "tests", "tools", "research" }
                .Select(folder => Path.Combine(root, folder)).Where(Directory.Exists)
                .SelectMany(folder => Directory.GetFiles(folder, "*.csproj", SearchOption.AllDirectories))
                .Where(project => XDocument.Load(project).Descendants("ProjectReference").Any(r => Slashes((string)r.Attribute("Include") ?? "").EndsWith("/FNA.Core.csproj", StringComparison.OrdinalIgnoreCase)))
                .Select(project => Slashes(Path.GetRelativePath(root, project)))
                .OrderBy(project => project, StringComparer.Ordinal).ToArray();

            // equal, not a subset: a project that stops using FNA leaves the list, so it cannot come back unseen
            Assert.Equal(_allowed, found);
        }

        [Theory]
        [InlineData("ClassicUO.Graphics")]
        [InlineData("Uo.Xna")]
        public void TheCompiledAssembly_DoesNotReferenceFna(string name)
        {
            using ModuleDefinition module = ModuleDefinition.ReadModule(Path.Combine(AppContext.BaseDirectory, name + ".dll"));

            Assert.DoesNotContain(module.AssemblyReferences, r => r.Name == "FNA");
        }

        // An FNA update that changes one of the files we copied must reach the copy too. external/Directory.Build.targets
        // breaks the build when such a file is gone from FNA's compile list; this is the other half, its content.
        [Fact]
        public void OurCopies_AreFnasSources()
        {
            string root = Root();
            string ours = Path.Combine(root, "src", "Uo.Xna");
            string[] moved = XDocument.Load(Path.Combine(root, "external", "Directory.Build.targets")).Descendants("UoXnaSource")
                .Select(item => Slashes((string)item.Attribute("Include"))).OrderBy(path => path, StringComparer.Ordinal).ToArray();
            string[] copied = Directory.GetFiles(ours, "*.cs", SearchOption.AllDirectories)
                .Select(file => Slashes(Path.GetRelativePath(ours, file)))
                .Where(path => !path.StartsWith("obj/") && !path.StartsWith("bin/")).Select(path => "src/" + path)
                .OrderBy(path => path, StringComparer.Ordinal).ToArray();

            Assert.NotEmpty(moved);
            Assert.Equal(moved, copied);
            Assert.All(moved, path => Assert.Equal(Text(Path.Combine(root, "external", "FNA", path)), Text(Path.Combine(ours, path.Substring("src/".Length)))));
        }

        // git may check the two repositories out with different line ends
        private static string Text(string file) => File.ReadAllText(file).Replace("\r\n", "\n");
    }
}
