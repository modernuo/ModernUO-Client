// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ClassicUO.Graphics;
using ClassicUO.Graphics.Fna;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    public sealed class FnaBridgeTests
    {
        // The uses of FnaBridge that are left, per file. A number may only go down: lower it with the code. A new use needs a
        // reason why the interface cannot do it.
        private static readonly Dictionary<string, int> Budget = new()
        {
            // the draws until the batcher draws through the interface (task 4)
            ["ClassicUO.Renderer/Batcher2D.DeviceSeam.cs"] = 1,
            ["ClassicUO.Renderer/Batcher2D.LandSubmission.cs"] = 2,
            ["ClassicUO.Renderer/Batcher2D.Resident.cs"] = 1,
            ["ClassicUO.Renderer/Diagnostics/Rendering/LandBatchCheck.cs"] = 1,
            // the hue and light tables, bound once at startup
            ["ClassicUO.Client/Client.cs"] = 2,
            // draws of a target, until the targets change (task 5)
            ["ClassicUO.Renderer/Batcher2D.Targets.cs"] = 2
        };

        [Fact]
        public void The_Uses_Of_The_Bridge_Only_Go_Down()
        {
            string src = Source();
            var found = new Dictionary<string, int>();

            foreach (string file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
            {
                string name = Path.GetRelativePath(src, file).Replace('\\', '/');

                if (name.Contains("/obj/") || name.Contains("/bin/") || name.EndsWith("/FnaBridge.cs"))
                {
                    continue;
                }

                int uses = File.ReadLines(file).Where(l => !l.TrimStart().StartsWith("//")).Sum(l => Regex.Count(l, @"\bFnaBridge\s*\.|\bIFnaTexture\b"));

                // the backend itself unwraps its own textures
                if (uses != 0 && !name.StartsWith("ClassicUO.Graphics.Fna/"))
                {
                    found[name] = uses;
                }
            }

            Assert.Equal(Budget.OrderBy(p => p.Key, StringComparer.Ordinal), found.OrderBy(p => p.Key, StringComparer.Ordinal));
        }

        // our textures come from GfxDevice; the client's FNA types that are left are render targets
        [Fact]
        public void Only_The_Fna_Project_Makes_Textures_Of_Fna()
        {
            string src = Source();
            var made = new List<string>();

            foreach (string project in new[] { "ClassicUO.Client", "ClassicUO.Renderer" })
            {
                foreach (string file in Directory.EnumerateFiles(Path.Combine(src, project), "*.cs", SearchOption.AllDirectories))
                {
                    if (Regex.IsMatch(File.ReadAllText(file), @"\bnew\s+([\w.]+\.)?Texture2D\s*\(|\bTexture2D\s*\.\s*FromStream\b"))
                    {
                        made.Add(Path.GetRelativePath(src, file));
                    }
                }
            }

            Assert.Empty(made);
        }

        private static string Source()
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                string src = Path.Combine(dir.FullName, "src");

                if (Directory.Exists(Path.Combine(src, "ClassicUO.Renderer")))
                {
                    return src;
                }
            }

            throw new DirectoryNotFoundException("src");
        }

        [Fact]
        public void Native_Gives_The_Texture_Of_Fna()
        {
            using var device = new FnaGfxDevice(new FakeFnaDevice(), false);
            GfxTexture texture = device.CreateTexture(4, 8, GfxFormat.Rgba8);

            Assert.Same(((IFnaTexture)texture).Native, FnaBridge.Native(texture));
            Assert.Null(FnaBridge.Native(null));
        }

        // runs and recorded passes compare by reference, so a target needs one wrapper for its life
        [Fact]
        public void Wrap_Gives_One_Texture_Per_Target_That_Follows_Its_Disposal()
        {
            var fna = new FakeFnaDevice();
            var target = fna.CreateTarget(16, 8, Microsoft.Xna.Framework.Graphics.SurfaceFormat.Color,
                Microsoft.Xna.Framework.Graphics.DepthFormat.None, 0, Microsoft.Xna.Framework.Graphics.RenderTargetUsage.PreserveContents);

            GfxTexture texture = FnaBridge.Wrap(target);

            Assert.Same(texture, FnaBridge.Wrap(target));
            Assert.Same(target, FnaBridge.Native(texture));
            Assert.Equal((16, 8, false), (texture.Width, texture.Height, texture.IsDisposed));
            FakeFnaDevice.MarkDisposed(target);
            Assert.True(texture.IsDisposed);
            Assert.Null(FnaBridge.Wrap(null));
        }
    }
}
