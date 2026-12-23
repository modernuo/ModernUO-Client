// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace ClassicUO.UnitTests.Graphics
{
    public sealed class FnaTypesTests
    {
        // Textures, targets and passes come from GfxDevice. A target set or cleared behind it would leave it with a wrong current
        // target. The name alone is a use.
        [Fact]
        public void The_Client_Makes_No_Textures_Targets_Or_Passes_With_Fna()
        {
            string src = Source();
            var uses = new List<string>();

            foreach (string project in new[] { "ClassicUO.Client", "ClassicUO.Renderer" })
            {
                foreach (string file in Directory.EnumerateFiles(Path.Combine(src, project), "*.cs", SearchOption.AllDirectories))
                {
                    string name = Path.GetRelativePath(src, file).Replace('\\', '/');

                    if (name.Contains("/obj/") || name.Contains("/bin/"))
                    {
                        continue;
                    }

                    // texts are not uses: two files compare FNA's error messages
                    if (File.ReadLines(file).Any(l => !l.TrimStart().StartsWith("//") && Regex.IsMatch(Regex.Replace(l, "\"[^\"]*\"", ""), @"\b(Texture2D|RenderTarget2D|IFnaTexture|SetRenderTargets?|ClearOptions)\b|GraphicsDevice\.(Clear\(|Viewport)")))
                    {
                        uses.Add(name);
                    }
                }
            }

            Assert.Empty(uses);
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
    }
}
