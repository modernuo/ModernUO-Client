// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    public sealed class FnaReferenceTests
    {
        // Every project file, and shared .props or .targets, that may name FNA.Core.csproj. The list may only shrink: a project
        // that needs the basic types references src/Uo.Xna, one that needs SDL's bindings src/Uo.Sdl3.
        private static readonly string[] _allowed =
        {
            "src/ClassicUO.Client/ClassicUO.Client.csproj",
            "src/ClassicUO.Graphics.Fna/ClassicUO.Graphics.Fna.csproj"
        };

        private static string Root([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", ".."));

        private static string Slashes(string path) => path.Replace('\\', '/');

        [Fact]
        public void OnlyTheseProjects_ReferenceFna()
        {
            string root = Root();
            string[] found = new[] { "src", "tests", "tools", "research", "build" }
                .Select(folder => Path.Combine(root, folder)).Where(Directory.Exists)
                .SelectMany(ProjectFiles)
                .Where(file => ReferencesFna(XDocument.Load(file)))
                .Select(file => Slashes(Path.GetRelativePath(root, file)))
                .OrderBy(file => file, StringComparer.Ordinal).ToArray();

            // equal, not a subset: a project that stops using FNA leaves the list, so it cannot come back unseen
            Assert.Equal(_allowed, found);
        }

        // without the generated ones that a restore writes to obj
        private static IEnumerable<string> ProjectFiles(string folder) =>
            Directory.EnumerateFiles(folder).Where(f => Path.GetExtension(f) is ".csproj" or ".props" or ".targets")
                .Concat(Directory.EnumerateDirectories(folder).Where(d => Path.GetFileName(d) is not ("bin" or "obj")).SelectMany(ProjectFiles));

        // by name, because a shared file may be written with the old MSBuild namespace
        private static bool ReferencesFna(XDocument project) =>
            project.Descendants().Where(e => e.Name.LocalName == "ProjectReference")
                .Any(r => Slashes((string)r.Attribute("Include") ?? "").EndsWith("/FNA.Core.csproj", StringComparison.OrdinalIgnoreCase));

        [Theory]
        [InlineData("<Project><ItemGroup><ProjectReference Include=\"..\\external\\FNA\\FNA.Core.csproj\" /></ItemGroup></Project>", true)]
        [InlineData("<Project><ItemGroup><ProjectReference Include=\"$(Root)/external/FNA/FNA.Core.csproj\" /></ItemGroup></Project>", true)]
        [InlineData("<Project xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\"><ItemGroup><ProjectReference Include=\"../FNA/FNA.Core.csproj\" /></ItemGroup></Project>", true)]
        [InlineData("<Project><ItemGroup><ProjectReference Include=\"..\\Uo.Sdl3\\Uo.Sdl3.csproj\" /></ItemGroup></Project>", false)]
        public void TheScan_SeesAReference(string project, bool seen) => Assert.Equal(seen, ReferencesFna(XDocument.Parse(project)));

        [Theory]
        [InlineData("ClassicUO.Graphics")]
        [InlineData("ClassicUO.Graphics.SdlGpu")]
        [InlineData("ClassicUO.IO")]
        [InlineData("ClassicUO.Renderer")]
        [InlineData("ClassicUO.Utility")]
        [InlineData("Uo.Render")]
        [InlineData("Uo.Sdl3")]
        [InlineData("Uo.Xna")]
        public void TheCompiledAssembly_DoesNotReferenceFna(string name)
        {
            using ModuleDefinition module = ModuleDefinition.ReadModule(Path.Combine(AppContext.BaseDirectory, name + ".dll"));

            Assert.DoesNotContain(module.AssemblyReferences, r => r.Name == "FNA");
        }

        // One copy of SDL's bindings, for FNA and for us: with a second one the compiler could not tell them apart, and each
        // needs its own import resolver. (cuo and ClassicUO.Graphics.Fna import a few functions that the bindings lack.)
        [Fact]
        public void TheSdlBindings_AreInOneAssembly()
        {
            var defining = new List<string>();

            foreach (ModuleDefinition module in ManagedModules())
            {
                using (module)
                {
                    if (module.GetType("SDL3.SDL") != null)
                    {
                        defining.Add(module.Assembly.Name.Name);
                    }
                }
            }

            Assert.Equal(new[] { "Uo.Sdl3" }, defining);
        }

        // Outside Windows .NET does not find SDL3 by the name in the imports. The assembly with the imports maps them in its own
        // module initializer, which the runtime runs before the first call into the assembly and NativeAOT before Main. So no
        // way into the program (client, viewer, tests) can come too late or forget it.
        [Fact]
        public void TheBindings_AreMapped_BeforeTheFirstCall()
        {
            using ModuleDefinition module = ModuleDefinition.ReadModule(Path.Combine(AppContext.BaseDirectory, "Uo.Sdl3.dll"));
            MethodDefinition[] mapping = module.GetTypes().SelectMany(t => t.Methods)
                .Where(m => m.HasBody && m.Body.Instructions.Any(i => i.Operand is MethodReference { Name: "SetDllImportResolver" })).ToArray();

            MethodDefinition method = Assert.Single(mapping);
            Assert.Contains(method.CustomAttributes, a => a.AttributeType.Name == "ModuleInitializerAttribute");
            TypeReference own = Assert.Single(method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldtoken).Select(i => (TypeReference)i.Operand));
            Assert.Same(module, own.Scope);
        }

        private static IEnumerable<ModuleDefinition> ManagedModules()
        {
            foreach (string file in Directory.GetFiles(AppContext.BaseDirectory, "*.dll"))
            {
                ModuleDefinition module;

                try
                {
                    module = ModuleDefinition.ReadModule(file);
                }
                catch (BadImageFormatException)
                {
                    continue; // native
                }

                yield return module;
            }
        }

        // The imports that our renderer needs in another form than FNA's file has them are SDL3-CS's own, from its file for
        // .NET 8. Two take pointers, which neither file has.
        [Fact]
        public void OurExtraImports_AreThoseOfSdl3Cs()
        {
            string root = Root();
            string core = Text(Path.Combine(root, "external", "FNA", "lib", "SDL3-CS", "SDL3", "SDL3.Core.cs"));
            string[] ours = Text(Path.Combine(root, "src", "Uo.Sdl3", "SdlNative.cs")).Split('\n').Select(line => line.Trim())
                .Where(line => line.StartsWith("public static partial ")).ToArray();

            Assert.NotEmpty(ours);
            Assert.All(ours.Where(line => !line.Contains('*')), line => Assert.Contains("\t" + line + "\n", core));
            Assert.Equal(2, ours.Count(line => line.Contains('*')));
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
