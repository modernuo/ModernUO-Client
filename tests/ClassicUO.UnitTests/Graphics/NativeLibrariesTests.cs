// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    public sealed class NativeLibrariesTests
    {
        private static string Root()
        {
            string root = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(root, "ClassicUO.sln"))) root = Directory.GetParent(root)!.FullName;

            return root;
        }

        [Theory]
        [InlineData("FNA3D", "windows", "FNA3D.dll")]
        [InlineData("FNA3D", "linux", "libFNA3D.so.0")]
        [InlineData("FNA3D", "osx", "libFNA3D.0.dylib")]
        [InlineData("SDL3", "windows", "SDL3.dll")]
        [InlineData("SDL3", "linux", "libSDL3.so.0")]
        [InlineData("SDL3", "osx", "libSDL3.0.dylib")]
        [InlineData("d3d11.dll", "linux", null)]
        public void A_Library_Has_A_File_Per_System(string library, string os, string file) =>
            Assert.Equal(file, NativeLibraries.FileName(library, os));

        [Theory]
        [InlineData("FNA3D", "linux", "libSDL3.so.0")]
        [InlineData("FNA3D", "osx", "libSDL3.0.dylib")]
        [InlineData("FAudio", "linux", "libSDL3.so.0")]
        [InlineData("FAudio", "osx", "libSDL3.0.dylib")]
        [InlineData("FNA3D", "windows", null)]
        [InlineData("FAudio", "windows", null)]
        [InlineData("SDL3", "linux", null)]
        [InlineData("SDL3", "osx", null)]
        [InlineData("dav1dfile", "linux", null)]
        public void Sdl_Is_Loaded_Before_What_Links_It_Outside_Windows(string library, string os, string first) =>
            Assert.Equal(first, NativeLibraries.NeededFirst(library, os));

        // FNA's app.config is the FNA.dll.config of a build: the same names, whichever of the two maps FNA's own imports
        [Fact]
        public void The_Names_Are_Those_Of_Fnas_Own_Map()
        {
            XElement[] maps = XDocument.Load(Path.Combine(Root(), "external", "FNA", "app.config")).Descendants("dllmap").ToArray();
            Assert.NotEmpty(maps);

            foreach (XElement map in maps)
            {
                Assert.All(map.Attributes(), a => Assert.Contains(a.Name.LocalName, new[] { "dll", "os", "target" }));

                foreach (string os in ((string)map.Attribute("os")).Split(','))
                {
                    Assert.Equal((string)map.Attribute("target"), NativeLibraries.FileName((string)map.Attribute("dll"), os));
                }
            }
        }

        [Theory]
        [InlineData("windows", "x64")]
        [InlineData("linux", "lib64")]
        [InlineData("osx", "osx")]
        public void The_Files_Are_The_Ones_The_Client_Ships(string os, string folder)
        {
            foreach (string library in new[] { "FNA3D", "SDL3", "FAudio" })
            {
                Assert.True(File.Exists(Path.Combine(Root(), "external", folder, NativeLibraries.FileName(library, os))), $"{library} on {os}");
            }
        }

        [Fact]
        public void The_Bindings_Name_The_Same_Sdl()
        {
            Assert.Equal(NativeLibraries.FileName("SDL3", "linux"), SDL3.SdlLibrary.FileName(false));
            Assert.Equal(NativeLibraries.FileName("SDL3", "osx"), SDL3.SdlLibrary.FileName(true));
        }

        // The resolver is set only outside Windows, so its choice is tested by itself, with the name the compiled imports use
        [Theory]
        [InlineData(false, "libSDL3.so.0")]
        [InlineData(true, "libSDL3.0.dylib")]
        public void The_Bindings_Resolver_Maps_Their_Imports_And_Nothing_Else(bool macOS, string file)
        {
            using ModuleDefinition module = ModuleDefinition.ReadModule(Path.Combine(AppContext.BaseDirectory, "Uo.Sdl3.dll"));
            string imported = Assert.Single(module.ModuleReferences).Name;

            Assert.Equal(file, SDL3.SdlLibrary.FileFor(imported, macOS));
            Assert.Null(SDL3.SdlLibrary.FileFor("FNA3D", macOS));
        }

        // Our own project has no imports: its calls go through the bindings, which map themselves before their first call
        // (FnaReferenceTests.TheBindings_AreMapped_BeforeTheFirstCall)
        [Fact]
        public void BeforeTheFirstSdlCall_TheLibraryIsMapped()
        {
            using ModuleDefinition module = ModuleDefinition.ReadModule(typeof(NativeLibraries).Assembly.Location);

            Assert.Empty(module.ModuleReferences);
            Assert.Contains(module.AssemblyReferences, r => r.Name == "Uo.Sdl3");
        }

        // Read from the compiled code, because no resolver is set on Windows: a missing one would show only on Linux and macOS, as a
        // DllNotFoundException, and a second one for an assembly as an InvalidOperationException at start.
        [Fact]
        public void Every_Assembly_That_Imports_A_Mapped_Library_Gets_One_Resolver()
        {
            var needed = new List<string>();
            var mapped = new List<string>();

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

                using (module)
                {
                    MethodDefinition[] methods = module.GetTypes().SelectMany(t => t.Methods).ToArray();

                    if (methods.Any(m => m.PInvokeInfo is { } import && NativeLibraries.FileName(import.Module.Name, "linux") != null))
                    {
                        needed.Add(module.Assembly.Name.Name);
                    }

                    // FNA's own, which FnaLibraries.Init allows for; this test's module also sets some, to see them refused
                    if (module.Assembly.Name.Name is not ("FNA" or "ClassicUO.UnitTests"))
                    {
                        mapped.AddRange(methods.Where(m => m.HasBody).SelectMany(Mapped));
                    }
                }
            }

            Assert.Contains("cuo", needed);
            Assert.Contains("FNA", needed);
            Assert.Contains("Uo.Sdl3", needed);
            Assert.Equal(needed.Order(), mapped.Order());
        }

        // the assemblies that a method sets a resolver for, each written as typeof(X).Assembly
        private static IEnumerable<string> Mapped(MethodDefinition method)
        {
            Instruction[] code = method.Body.Instructions.ToArray();
            int calls = code.Count(i => i.Operand is MethodReference m && (m.Name == "SetDllImportResolver" ||
                m.Name == "Map" && m.DeclaringType.Name == nameof(NativeLibraries)));

            // Map itself passes on its parameter
            if (calls == 0 || method.Name == "Map" && method.DeclaringType.Name == nameof(NativeLibraries))
            {
                return [];
            }

            string[] assemblies = code.Where(i => i.OpCode == OpCodes.Ldtoken && i.Next?.Next?.Operand is MethodReference { Name: "get_Assembly" })
                .Select(i => ((TypeReference)i.Operand).Scope is ModuleDefinition own ? own.Assembly.Name.Name : ((TypeReference)i.Operand).Scope.Name).ToArray();
            Assert.True(calls == assemblies.Length, $"{method.FullName}: {calls} resolvers, {assemblies.Length} assemblies");
            // it has to run by itself, or be the one that Main calls
            Assert.True(method.CustomAttributes.Any(a => a.AttributeType.Name == "ModuleInitializerAttribute") ||
                method.Name == nameof(FnaLibraries.Init) && method.DeclaringType.Name == nameof(FnaLibraries), $"{method.FullName} is not run at start");

            return assemblies;
        }

        [Fact]
        public void The_Client_Maps_Fna_At_Start()
        {
            using ModuleDefinition client = ModuleDefinition.ReadModule(typeof(GameController).Assembly.Location);
            MethodDefinition boot = client.GetType("ClassicUO.Bootstrap").Methods.Single(m => m.Name == "Boot");

            Assert.Single(boot.Body.Instructions, i => i.Operand is MethodReference { Name: nameof(FnaLibraries.Init) } m
                && m.DeclaringType.Name == nameof(FnaLibraries));
        }

        // The same at run time, where the resolvers are set
        [Fact]
        public void The_Assemblies_With_Imports_Have_A_Resolver_Where_One_Is_Needed()
        {
            // a module's initializer runs at its first use
            foreach (Type type in new[] { typeof(FnaLibraries), typeof(SDL3.SdlLibrary), typeof(GameController) })
            {
                RuntimeHelpers.RunModuleConstructor(type.Module.ModuleHandle);
            }

            FnaLibraries.Init(); // again, after TestEnvironment: it allows for a resolver that is there

            if (!OperatingSystem.IsWindows())
            {
                foreach (System.Reflection.Assembly assembly in new[]
                {
                    typeof(FnaLibraries).Assembly, typeof(SDL3.SdlLibrary).Assembly, typeof(GameController).Assembly,
                    typeof(Microsoft.Xna.Framework.Game).Assembly
                })
                {
                    Assert.Throws<InvalidOperationException>(() => NativeLibrary.SetDllImportResolver(assembly, (_, _, _) => IntPtr.Zero));
                }
            }
        }
    }
}
