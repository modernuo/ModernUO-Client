// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using ClassicUO.Graphics.Fna;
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

        // A resolver is per assembly, and a second one for the same assembly throws. .NET needs none on Windows.
        [Fact]
        public void The_Assemblies_With_Imports_Have_A_Resolver_Where_One_Is_Needed()
        {
            _ = FnaDllMap.FileName("FNA3D", "linux");
            _ = Uo.Render.SdlLibrary.FileName(false);

            if (!OperatingSystem.IsWindows())
            {
                foreach (System.Reflection.Assembly assembly in new[] { typeof(FnaDllMap).Assembly, typeof(Uo.Render.SdlLibrary).Assembly })
                {
                    Assert.Throws<InvalidOperationException>(() => NativeLibrary.SetDllImportResolver(assembly, (_, _, _) => IntPtr.Zero));
                }
            }
        }
    }
}
