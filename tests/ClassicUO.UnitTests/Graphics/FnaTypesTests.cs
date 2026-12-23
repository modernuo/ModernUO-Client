// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    public sealed class FnaTypesTests
    {
        private const string Xna = "Microsoft.Xna.Framework.Graphics.", Manager = "Microsoft.Xna.Framework.GraphicsDeviceManager";

        // every module of ours next to the tests but the backend itself; also those that use nothing of FNA today
        private static List<ModuleDefinition> Modules()
        {
            var modules = Directory.GetFiles(AppContext.BaseDirectory, "*.dll")
                .Where(f => Path.GetFileName(f) is var name && (name == "cuo.dll" || name.StartsWith("ClassicUO.") || name.StartsWith("Uo.")))
                .Where(f => Path.GetFileName(f) is not ("ClassicUO.Graphics.Fna.dll" or "ClassicUO.UnitTests.dll"))
                .Select(ModuleDefinition.ReadModule).ToList();

            // those that reference FNA
            foreach (string name in new[] { "cuo", "ClassicUO.Renderer", "ClassicUO.Graphics", "ClassicUO.IO", "ClassicUO.Utility" })
            {
                Assert.Contains(modules, m => m.Assembly.Name.Name == name);
            }

            return modules;
        }

        // Textures, targets, passes, states and draws go through GfxDevice, the device itself through FnaHost. Read from the
        // compiled code, so it does not matter what a variable is called. It sees the variant it was built with.
        [Fact]
        public void Only_The_Backend_Uses_Fnas_Device()
        {
            foreach (ModuleDefinition module in Modules())
            {
                string name = module.Assembly.Name.Name;
                string[] types = module.GetTypeReferences().Select(t => t.FullName).ToArray();
                string[] graphics = types.Where(t => t.StartsWith(Xna)).Select(t => t.Substring(Xna.Length)).ToArray();

                Assert.Empty(graphics.Select(t => $"{name}: {t}")); // no allow list: nothing is left
                // the backend's own view of a texture or the device
                Assert.DoesNotContain(types, t => t.StartsWith("ClassicUO.Graphics.Fna.IFna"));
                Assert.DoesNotContain("Microsoft.Xna.Framework.FNALoggerEXT", types);
                // calls past FNA, for which an IntPtr is enough
                Assert.DoesNotContain(module.ModuleReferences, r => r.Name.Contains("FNA3D", StringComparison.OrdinalIgnoreCase));
                module.Dispose();
            }
        }

        // files whose text may name the namespace; every other one of src, tests and tools may not, not even in an unused using
        private static readonly (string Path, string Reason)[] Files =
        {
            ("src/ClassicUO.Graphics.Fna/", "the backend"),
            ("tests/ClassicUO.UnitTests/Graphics/FakeFnaDevice.cs", "the backend's device in the tests"),
            ("tests/ClassicUO.UnitTests/Graphics/FnaGfxDeviceTests.cs", "tests the backend"),
            ("tests/ClassicUO.UnitTests/Graphics/FnaImageTests.cs", "compares the backend's PNG reader with FNA's"),
            ("tests/ClassicUO.UnitTests/Graphics/GfxStateTableTests.cs", "compares the backend's states with FNA's"),
            ("tests/ClassicUO.UnitTests/Graphics/FnaTypesTests.cs", "this test"),
            ("tests/ClassicUO.UnitTests/Game/Scenes/GpuLegacyDepthParityTests.cs", "reads the depth states the backend sends"),
            ("tests/ClassicUO.UnitTests/Renderer/ArtReviewRegressionTests.cs", "tests the backend's check of a target's parts")
        };

        // Read from the source text: it sees all variants, tests and tools, and usings that the compiler drops. Comments may.
        [Fact]
        public void Only_The_Fna_Backend_Names_Xna_Graphics()
        {
            string root = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(root, "ClassicUO.sln"))) root = Directory.GetParent(root)!.FullName;

            string[] naming = new[] { "src", "tests", "tools" }
                .SelectMany(folder => Sources(Path.Combine(root, folder)))
                .Where(f => File.ReadLines(f).Any(line => line.Split("//")[0].Contains(Xna.TrimEnd('.'))))
                .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).ToArray();

            Assert.Empty(naming.Where(f => !Files.Any(a => f.StartsWith(a.Path))));
            // an entry that is not needed any more goes
            Assert.Empty(Files.Where(a => !naming.Any(f => f.StartsWith(a.Path))).Select(a => a.Path));
        }

        private static IEnumerable<string> Sources(string folder) =>
            Directory.EnumerateFiles(folder).Where(f => Path.GetExtension(f) is ".cs" or ".csproj" or ".props" or ".targets")
                .Concat(Directory.EnumerateDirectories(folder).Where(d => Path.GetFileName(d) is not ("bin" or "obj")).SelectMany(Sources));

        // The game makes the manager and hands it to the host; phase 2 replaces both. The full name of a member has the types of
        // its signature and its generic arguments in it.
        [Fact]
        public void Only_The_Games_Constructor_Names_The_Device_Manager()
        {
            foreach (ModuleDefinition module in Modules())
            {
                TypeDefinition[] types = module.GetTypes().ToArray();
                string[] users = types.SelectMany(t => t.Methods).Where(Uses).Select(m => m.FullName).ToArray();
                Assert.Equal(module.Assembly.Name.Name == "cuo" ? new[] { "System.Void ClassicUO.GameController::.ctor()" } : Array.Empty<string>(), users);
                Assert.DoesNotContain(types, t => Named(t.BaseType) || t.Interfaces.Any(i => Named(i.InterfaceType)) || t.Fields.Any(Named)
                    || t.Properties.Any(Named) || t.Events.Any(Named));
                module.Dispose();
            }

            static bool Uses(MethodDefinition m) => Named(m) || m.HasBody &&
                (m.Body.Variables.Any(v => Named(v.VariableType)) || m.Body.Instructions.Any(i => i.Operand is MemberReference r && Named(r)));

            static bool Named(MemberReference r) => r?.FullName.Contains(Manager) == true;
        }
    }
}
