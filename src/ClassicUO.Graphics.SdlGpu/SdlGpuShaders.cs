// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;

namespace ClassicUO.Graphics.SdlGpu
{
    /// <summary>SDL_GPUShaderStage, with its numbers.</summary>
    internal enum SdlGpuShaderStage
    {
        Vertex = 0,
        Fragment = 1
    }

    /// <summary>SDL_GPUShaderFormat, with its numbers: the formats we have.</summary>
    internal enum SdlGpuShaderFormat : uint
    {
        Spirv = 1 << 1,
        Dxbc = 1 << 2,
        Dxil = 1 << 3,
        Msl = 1 << 4
    }

    /// <summary>The uniform block of the shaders. Compared as bytes, so it must have no padding.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct SdlGpuUniforms
    {
        public GfxUniforms Values;

        /// <summary>0.5 / ViewportSize and 1 / CircleOfTransparencyRadius, divided here because a GPU's division is not exact.
        /// </summary>
        public Vector2 HalfPixel;
        public float InverseRadius;
        private Vector3 _end;

        public SdlGpuUniforms(in GfxUniforms values)
        {
            Values = values;
            HalfPixel = new Vector2(0.5f / values.ViewportSize.X, 0.5f / values.ViewportSize.Y);
            InverseRadius = values.CircleOfTransparencyRadius > 0 ? 1f / values.CircleOfTransparencyRadius : 0; // not used without a circle
            _end = default;
        }
    }

    /// <summary>What SDL_CreateGPUShader takes. Every shader has one uniform buffer, <see cref="SdlGpuUniforms"/> in slot 0 of its
    /// stage, and no storage.</summary>
    /// <param name="Samplers">The texture slots from 0 that the shader reads; those of <see cref="GfxDevice.Bind"/>.</param>
    internal readonly record struct SdlGpuShader(string EntryPoint, byte[] Code, uint Samplers);

    /// <summary>
    /// The programs of <see cref="GfxProgram"/> but HueGeo, made from ClassicUO.Graphics/Shaders/HueSprite.hlsl and committed:
    /// SPIR-V for Vulkan, DXIL for Direct3D 12, DXBC for its chips without shader model 6, MSL for Metal.
    /// </summary>
    internal static class SdlGpuShaders
    {
        /// <summary>Reads the shader from the assembly; for the creation of pipelines, not for a frame.</summary>
        /// <exception cref="NotSupportedException">There is no such program or format.</exception>
        public static SdlGpuShader Get(GfxProgram program, SdlGpuShaderStage stage, SdlGpuShaderFormat format)
        {
            bool vertex = stage == SdlGpuShaderStage.Vertex;

            (string name, uint samplers) = program switch
            {
                GfxProgram.Hue => vertex ? ("QuadVertex", 0u) : ("HuePixel", 3u),
                GfxProgram.HueInstanced => vertex ? ("InstanceVertex", 0u) : ("HuePixel", 3u),
                GfxProgram.LandClip => vertex ? ("LandClipVertex", 0u) : ("LandClipPixel", 4u),
                // of the pixel's colour it keeps the alpha only, which no hue table has a part in
                GfxProgram.LandSurface => vertex ? ("LandSurfaceVertex", 0u) : ("LandSurfacePixel", 1u),
                _ => throw new NotSupportedException($"The SDL_GPU backend has no program {program}")
            };

            string extension = format switch
            {
                SdlGpuShaderFormat.Spirv => ".spv",
                SdlGpuShaderFormat.Dxil => ".dxil",
                SdlGpuShaderFormat.Dxbc => ".dxbc",
                SdlGpuShaderFormat.Msl => ".msl",
                _ => throw new NotSupportedException($"The SDL_GPU backend has no shaders in the format {format}")
            };

            using Stream stream = typeof(SdlGpuShaders).Assembly.GetManifestResourceStream(name + extension)
                ?? throw new InvalidOperationException($"The shader {name}{extension} is not embedded.");

            byte[] code = new byte[stream.Length];
            stream.ReadExactly(code);

            return new SdlGpuShader(name, code, samplers);
        }
    }
}
