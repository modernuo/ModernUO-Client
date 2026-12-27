// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    public sealed class FnaTypesTests
    {
        private const string Xna = "Microsoft.Xna.Framework.Graphics.";

        // every module of ours next to the tests but the backend itself; also those that use nothing of FNA today
        private static List<ModuleDefinition> Modules()
        {
            var modules = Directory.GetFiles(AppContext.BaseDirectory, "*.dll")
                .Where(f => Path.GetFileName(f) is var name && (name == "cuo.dll" || name.StartsWith("ClassicUO.") || name.StartsWith("Uo.")))
                .Where(f => Path.GetFileName(f) is not ("ClassicUO.Graphics.Fna.dll" or "ClassicUO.UnitTests.dll"))
                .Select(ModuleDefinition.ReadModule).ToList();

            // those that use FNA or its basic types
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

        // files whose text may name the namespace; every other one of src, tests, tools and build may not, not even in an unused using
        private static readonly (string Path, string Reason)[] Files =
        {
            ("src/ClassicUO.Graphics.Fna/", "the backend"),
            ("src/Uo.Xna/", "the interface that Color implements is declared there"),
            ("tests/ClassicUO.UnitTests/Graphics/FakeFnaDevice.cs", "the backend's device in the tests"),
            ("tests/ClassicUO.UnitTests/Graphics/FnaGfxDeviceTests.cs", "tests the backend"),
            ("tests/ClassicUO.UnitTests/Graphics/ImagesTests.cs", "compares our reader of pictures with FNA's"),
            ("tests/ClassicUO.UnitTests/Graphics/GfxStateTableTests.cs", "compares the backend's states with FNA's"),
            ("tests/ClassicUO.UnitTests/Graphics/GlesShaderTests.cs", "compares the shader inputs with the backend's vertex layouts"),
            ("tests/ClassicUO.UnitTests/Graphics/FnaTypesTests.cs", "this test"),
            ("tests/ClassicUO.UnitTests/Game/Scenes/GpuLegacyDepthParityTests.cs", "reads the depth states the backend sends"),
            ("tests/ClassicUO.UnitTests/Renderer/ArtReviewRegressionTests.cs", "tests the backend's check of a target's parts")
        };

        // files that may have the library's name as a whole string, which is what loading it takes
        private static readonly (string Path, string Reason)[] LibraryFiles =
        {
            ("src/ClassicUO.Graphics.Fna/", "the backend"),
            ("src/ClassicUO.Graphics/NativeLibraries.cs", "has the file names of every native library"),
            ("src/ClassicUO.Client/Diagnostics.cs", "looks for the module in the process's list"),
            ("src/ClassicUO.Client/GpuDeviceLost.cs", "names the source of a loss in the log"),
            ("tests/ClassicUO.UnitTests/Graphics/NativeLibrariesTests.cs", "tests the file names"),
            ("tests/ClassicUO.UnitTests/Graphics/FnaTypesTests.cs", "this test"),
            ("tests/ClassicUO.UnitTests/PlatformSupportTests.cs", "loads every bundled library")
        };

        // The namespace, also behind an alias of one of its parents (Xna.Graphics.Texture2D, M.Xna.Framework.Graphics).
        private static readonly Regex Namespace = new Regex(
            @"Framework\.Graphics\b|=\s*(global::)?Microsoft(\.Xna(\.Framework)?)?\s*;|<Using(?=[^>]*""Microsoft(\.Xna(\.Framework)?)?"")(?=[^>]*\bAlias\b)");

        private static readonly Regex Library = new Regex(@"""(lib)?FNA3D(\.[^""\s]*)?""", RegexOptions.IgnoreCase);

        // Read from the source text: it sees all variants, tests and tools, and usings that the compiler drops. Comments may.
        [Fact]
        public void Only_The_Fna_Backend_Names_Xna_Graphics() => CheckNaming(Namespace, Files);

        [Fact]
        public void Only_The_Fna_Backend_Names_The_Library() => CheckNaming(Library, LibraryFiles);

        [Theory]
        [InlineData("using Microsoft.Xna.Framework.Graphics;", true)]
        [InlineData("global using Texture = Microsoft.Xna.Framework.Graphics.Texture2D;", true)]
        [InlineData("using Xna = Microsoft.Xna.Framework;", true)]
        [InlineData("using Xna = global::Microsoft.Xna.Framework;", true)]
        [InlineData("using M = Microsoft;", true)]
        [InlineData("<Using Include=\"Microsoft.Xna.Framework\" Alias=\"Xna\" />", true)]
        [InlineData("<Using Alias=\"Xna\" Include=\"Microsoft.Xna.Framework\" />", true)]
        [InlineData("<Using Include=\"Microsoft.Xna.Framework.Graphics\" />", true)]
        [InlineData("<Using Include=\"Microsoft.Xna.Framework\" />", false)]
        [InlineData("using Microsoft.Xna.Framework;", false)]
        [InlineData("using Vector2 = Microsoft.Xna.Framework.Vector2;", false)]
        [InlineData("using ClassicUO.Graphics;", false)]
        [InlineData("// as Microsoft.Xna.Framework.Graphics does", false)]
        public void The_Check_Sees_The_Namespace(string line, bool seen) => Assert.Equal(seen, Names(Namespace, line));

        [Theory]
        [InlineData("[LibraryImport(\"FNA3D\")]", true)]
        [InlineData("NativeLibrary.Load(\"libFNA3D.so.0\");", true)]
        [InlineData("NativeLibrary.Load(\"FNA3D.dll\");", true)]
        [InlineData("Log.Info(\"FNA3D has no answer\");", false)]
        public void The_Check_Sees_The_Library(string line, bool seen) => Assert.Equal(seen, Names(Library, line));

        private static bool Names(Regex name, string line) => name.IsMatch(line.Split("//")[0]);

        private static void CheckNaming(Regex name, (string Path, string Reason)[] allowed)
        {
            string root = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(root, "ClassicUO.sln"))) root = Directory.GetParent(root)!.FullName;

            string[] naming = new[] { "src", "tests", "tools", "build" }
                .SelectMany(folder => Sources(Path.Combine(root, folder)))
                .Where(f => File.ReadLines(f).Any(line => Names(name, line)))
                .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).ToArray();

            Assert.Empty(naming.Where(f => !allowed.Any(a => f.StartsWith(a.Path))));
            // an entry that is not needed any more goes
            Assert.Empty(allowed.Where(a => !naming.Any(f => f.StartsWith(a.Path))).Select(a => a.Path));
        }

        private static IEnumerable<string> Sources(string folder) =>
            Directory.EnumerateFiles(folder).Where(f => Path.GetExtension(f) is ".cs" or ".csproj" or ".props" or ".targets")
                .Concat(Directory.EnumerateDirectories(folder).Where(d => Path.GetFileName(d) is not ("bin" or "obj")).SelectMany(Sources));

        private static readonly string[] OldHost = { "Game", "GameTime", "GameWindow", "GraphicsDeviceManager" };

        // where FNA's game, its window, its clock and its manager may be named
        private static readonly string[] OldHostUsers =
        {
            "ClassicUO.Host.FnaGameHost", // Host/FnaGameHost.cs, all of it
            "ClassicUO.Graphics.Fna.FnaManagerDevice",
            "ClassicUO.Graphics.Fna.FnaHost::.ctor", // takes the manager
            "ClassicUO.Graphics.Fna.FnaLibraries::Init" // FNA's assembly
        };

        // The old host is one file and the device it brings along; phase 2 deletes both. The full name of a member has the types
        // of its signature and its generic arguments in it.
        [Fact]
        public void Only_The_Old_Host_Names_Game_And_The_Device_Manager()
        {
            var users = new List<string>();
            List<ModuleDefinition> modules = Modules();
            modules.Add(ModuleDefinition.ReadModule(typeof(ClassicUO.Graphics.Fna.FnaHost).Assembly.Location));

            foreach (ModuleDefinition module in modules)
            {
                foreach (TypeDefinition type in module.GetTypes())
                {
                    if (Named(type.BaseType) || type.Interfaces.Any(i => Named(i.InterfaceType)) || type.Fields.Any(Named)
                        || type.Properties.Any(Named) || type.Events.Any(Named))
                    {
                        users.Add(type.FullName);
                    }

                    users.AddRange(type.Methods.Where(Uses).Select(m => $"{type.FullName}::{m.Name}"));
                }

                module.Dispose();
            }

            Assert.Empty(users.Where(u => !OldHostUsers.Any(allowed => Within(u, allowed))));
            // an entry that is not needed any more goes
            Assert.Empty(OldHostUsers.Where(allowed => !users.Any(u => Within(u, allowed))));

            // the type or member itself, or what is inside it
            static bool Within(string user, string allowed) => user == allowed || user.StartsWith(allowed) && user[allowed.Length] is '/' or ':';

            static bool Uses(MethodDefinition m) => Named(m) || m.HasBody &&
                (m.Body.Variables.Any(v => Named(v.VariableType)) || m.Body.Instructions.Any(i => i.Operand is MemberReference r && Named(r)));

            static bool Named(MemberReference r) => r != null && OldHost.Any(t => NamesType(r.FullName, "Microsoft.Xna.Framework." + t));
        }

        // whole names: Game is also the start of GameTime
        private static bool NamesType(string text, string type)
        {
            for (int at = text.IndexOf(type, StringComparison.Ordinal); at >= 0; at = text.IndexOf(type, at + 1, StringComparison.Ordinal))
            {
                int end = at + type.Length;

                if (end == text.Length || !(char.IsLetterOrDigit(text[end]) || text[end] is '_' or '.' or '`'))
                {
                    return true;
                }
            }

            return false;
        }

        [Theory]
        [InlineData("Microsoft.Xna.Framework.Game", true)]
        [InlineData("System.Void Microsoft.Xna.Framework.Game::Tick()", true)]
        [InlineData("System.Void A::B(Microsoft.Xna.Framework.Game,System.Int32)", true)]
        [InlineData("System.Collections.Generic.List`1<Microsoft.Xna.Framework.Game>", true)]
        [InlineData("Microsoft.Xna.Framework.GameComponent", false)]
        public void The_Check_Sees_The_Game(string name, bool seen) => Assert.Equal(seen, NamesType(name, "Microsoft.Xna.Framework.Game"));
    }
}
