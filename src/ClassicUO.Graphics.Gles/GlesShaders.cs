// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using System.Text;

namespace ClassicUO.Graphics.Gles
{
    /// <summary>
    /// The GLSL ES 3.00 text of the programs that run by default, HueTechnique and HueInstancedTechnique of IsometricWorld.fx:
    /// two vertex shaders and the pixel shader both use. Made from ClassicUO.Graphics/Shaders/HueSprite.hlsl and
    /// committed; see there for what a device has to give them.
    /// </summary>
    internal sealed class GlesShaders
    {
        /// <summary>The vertex shader of <see cref="GfxProgram.Hue"/>.</summary>
        public string QuadVertex { get; private init; }

        /// <summary>The vertex shader of <see cref="GfxProgram.HueInstanced"/>.</summary>
        public string InstanceVertex { get; private init; }

        public string HuePixel { get; private init; }

        public static GlesShaders Load() =>
            new GlesShaders { QuadVertex = Read("QuadVertex"), InstanceVertex = Read("InstanceVertex"), HuePixel = Read("HuePixel") };

        private static string Read(string name)
        {
            using Stream stream = typeof(GlesShaders).Assembly.GetManifestResourceStream(name + ".glsl")
                ?? throw new InvalidOperationException($"The shader {name}.glsl is not embedded.");

            using var reader = new StreamReader(stream, Encoding.UTF8);

            return reader.ReadToEnd();
        }
    }
}
