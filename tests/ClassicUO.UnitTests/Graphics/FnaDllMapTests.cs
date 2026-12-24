// SPDX-License-Identifier: BSD-2-Clause

extern alias sdl3core;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Xml.Linq;
using ClassicUO.Graphics.Fna;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    public sealed class FnaDllMapTests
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
            Assert.Equal(file, FnaDllMap.FileName(library, os));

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
            Assert.Equal(first, FnaDllMap.NeededFirst(library, os));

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
                    Assert.Equal((string)map.Attribute("target"), FnaDllMap.FileName((string)map.Attribute("dll"), os));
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
                Assert.True(File.Exists(Path.Combine(Root(), "external", folder, FnaDllMap.FileName(library, os))), $"{library} on {os}");
            }
        }

        [Fact]
        public void The_Gpu_Renderer_Names_The_Same_Sdl()
        {
            Assert.Equal(FnaDllMap.FileName("SDL3", "linux"), Uo.Render.SdlLibrary.FileName(false));
            Assert.Equal(FnaDllMap.FileName("SDL3", "osx"), Uo.Render.SdlLibrary.FileName(true));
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

                    if (methods.Any(m => m.PInvokeInfo is { } import && FnaDllMap.FileName(import.Module.Name, "linux") != null))
                    {
                        needed.Add(module.Assembly.Name.Name);
                    }

                    // FNA's own, which FnaDllMap.Init allows for; this test's module also sets some, to see them refused
                    if (module.Assembly.Name.Name is not ("FNA" or "ClassicUO.UnitTests"))
                    {
                        mapped.AddRange(methods.Where(m => m.HasBody).SelectMany(Mapped));
                    }
                }
            }

            Assert.Contains("cuo", needed);
            Assert.Contains("FNA", needed);
            Assert.Equal(needed.Order(), mapped.Order());
        }

        // the assemblies that a method sets a resolver for, each written as typeof(X).Assembly
        private static IEnumerable<string> Mapped(MethodDefinition method)
        {
            Instruction[] code = method.Body.Instructions.ToArray();
            int calls = code.Count(i => i.Operand is MethodReference m && (m.Name == "SetDllImportResolver" ||
                m.Name == "Map" && m.DeclaringType.Name == nameof(FnaDllMap)));

            // Map itself passes on its parameter
            if (calls == 0 || method.Name == "Map" && method.DeclaringType.Name == nameof(FnaDllMap))
            {
                return [];
            }

            string[] assemblies = code.Where(i => i.OpCode == OpCodes.Ldtoken && i.Next?.Next?.Operand is MethodReference { Name: "get_Assembly" })
                .Select(i => ((TypeReference)i.Operand).Scope is ModuleDefinition own ? own.Assembly.Name.Name : ((TypeReference)i.Operand).Scope.Name).ToArray();
            Assert.True(calls == assemblies.Length, $"{method.FullName}: {calls} resolvers, {assemblies.Length} assemblies");
            // it has to run by itself, or be the one that Main calls
            Assert.True(method.CustomAttributes.Any(a => a.AttributeType.Name == "ModuleInitializerAttribute") ||
                method.Name == nameof(FnaDllMap.Init) && method.DeclaringType.Name == nameof(FnaDllMap), $"{method.FullName} is not run at start");

            return assemblies;
        }

        [Fact]
        public void The_Client_Maps_Fna_At_Start()
        {
            using ModuleDefinition client = ModuleDefinition.ReadModule(typeof(GameController).Assembly.Location);
            MethodDefinition boot = client.GetType("ClassicUO.Bootstrap").Methods.Single(m => m.Name == "Boot");

            Assert.Single(boot.Body.Instructions, i => i.Operand is MethodReference { Name: nameof(FnaDllMap.Init) } m
                && m.DeclaringType.Name == nameof(FnaDllMap));
        }

        // Tests load further copies of the renderer that share SDL3-CS. Only one may map it: outside Windows a second resolver throws
        // in the copy's module initializer.
        [Fact]
        public void A_Second_Copy_Of_The_Renderer_Leaves_Sdl3_Cs_To_The_First()
        {
            Assert.True(Owns(typeof(Uo.Render.SdlLibrary)));

            var context = new AssemblyLoadContext("second-renderer", isCollectible: true);

            try
            {
                using var file = new MemoryStream(File.ReadAllBytes(typeof(Uo.Render.SdlLibrary).Assembly.Location));
                Type copy = context.LoadFromStream(file).GetType(typeof(Uo.Render.SdlLibrary).FullName, true);
                Assert.NotSame(typeof(Uo.Render.SdlLibrary), copy);
                RuntimeHelpers.RunModuleConstructor(copy.Module.ModuleHandle);
                Assert.False(Owns(copy));
            }
            finally
            {
                context.Unload();
            }

            static bool Owns(Type library) => (bool)library.GetProperty("OwnsSdl3Cs", System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        }

        // The same at run time, where the resolvers are set
        [Fact]
        public void The_Assemblies_With_Imports_Have_A_Resolver_Where_One_Is_Needed()
        {
            // a module's initializer runs at its first use
            foreach (Type type in new[] { typeof(FnaDllMap), typeof(Uo.Render.SdlLibrary), typeof(GameController) })
            {
                RuntimeHelpers.RunModuleConstructor(type.Module.ModuleHandle);
            }

            FnaDllMap.Init(); // again, after TestEnvironment: it allows for a resolver that is there

            if (!OperatingSystem.IsWindows())
            {
                foreach (System.Reflection.Assembly assembly in new[]
                {
                    typeof(FnaDllMap).Assembly, typeof(Uo.Render.SdlLibrary).Assembly, typeof(GameController).Assembly,
                    typeof(Microsoft.Xna.Framework.Game).Assembly, typeof(sdl3core::SDL3.SDL).Assembly
                })
                {
                    Assert.Throws<InvalidOperationException>(() => NativeLibrary.SetDllImportResolver(assembly, (_, _, _) => IntPtr.Zero));
                }
            }
        }
    }
}
