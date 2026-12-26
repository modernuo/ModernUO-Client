// SPDX-License-Identifier: BSD-2-Clause

extern alias sdl3core;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ClassicUO.Graphics;
using ClassicUO.Graphics.SdlGpu;
using ClassicUO.UnitTests.Ecs;
using Xunit;
using SDL = sdl3core::SDL3.SDL;

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>
    /// ClassicUO.Graphics.SdlGpu embeds committed shaders made from src/ClassicUO.Graphics/Shaders/HueSprite.hlsl, so a build
    /// needs no compiler. These tests catch a source edited without regenerating, and bindings that are not the ones
    /// SDL_CreateGPUShader documents: a driver would not say so, it would draw nothing or garbage.
    /// </summary>
    public sealed class SdlGpuShaderTests
    {
        internal const string Regenerate = "dotnet build src/ClassicUO.Graphics.SdlGpu -p:CompileSdlGpuShaders=true (docs/dev/runbook.md, Shader toolchain)";

        private const SdlGpuShaderStage Vertex = SdlGpuShaderStage.Vertex;
        private const SdlGpuShaderStage Fragment = SdlGpuShaderStage.Fragment;
        private const SdlGpuShaderFormat Spirv = SdlGpuShaderFormat.Spirv;
        private const SdlGpuShaderFormat Dxil = SdlGpuShaderFormat.Dxil;
        private const SdlGpuShaderFormat Dxbc = SdlGpuShaderFormat.Dxbc;
        private const SdlGpuShaderFormat Msl = SdlGpuShaderFormat.Msl;

        private static readonly GfxProgram[] _programs = [GfxProgram.Hue, GfxProgram.HueInstanced, GfxProgram.LandClip, GfxProgram.LandSurface];
        private static readonly SdlGpuShaderStage[] _stages = [Vertex, Fragment];
        private static readonly (SdlGpuShaderFormat Format, string Extension)[] _formats = [(Spirv, ".spv"), (Dxil, ".dxil"), (Dxbc, ".dxbc"), (Msl, ".msl")];

        private static string Compiled => Path.Combine(WriteSiteScanner.FindRepoRoot(), "src", "ClassicUO.Graphics.SdlGpu", "Shaders", "compiled");

        private static IEnumerable<(GfxProgram Program, SdlGpuShaderStage Stage)> All => from p in _programs from s in _stages select (p, s);

        private static string Text(GfxProgram program, SdlGpuShaderStage stage) => Encoding.UTF8.GetString(SdlGpuShaders.Get(program, stage, Msl).Code);

        private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        [Fact]
        public void Compiled_MatchesItsSource()
        {
            string sourceFile = Path.Combine(WriteSiteScanner.FindRepoRoot(), "src", "ClassicUO.Graphics", "Shaders", "HueSprite.hlsl");
            // without CR, so CRLF and LF checkouts agree
            string source = Hash(Encoding.UTF8.GetBytes(File.ReadAllText(sourceFile).Replace("\r", "")));
            string[] names = All.Select(s => SdlGpuShaders.Get(s.Program, s.Stage, Spirv).EntryPoint).Distinct().ToArray();

            Assert.Equal
            (
                names.SelectMany(n => _formats.Select(f => n + f.Extension).Append(n + ".sha256")).Order(StringComparer.Ordinal),
                Directory.GetFiles(Compiled).Select(Path.GetFileName).Order(StringComparer.Ordinal)
            );

            foreach (string name in names)
            {
                string[] stored = File.ReadAllLines(Path.Combine(Compiled, name + ".sha256"));

                Assert.True(stored.Length == 5, $"{name}.sha256: five lines of hash and file name expected; regenerate with {Regenerate}");
                Assert.True(stored[0] == source + "  HueSprite.hlsl", $"HueSprite.hlsl changed since {name} was compiled; regenerate with {Regenerate}");
                Assert.Equal(_formats.Select(f => Hash(File.ReadAllBytes(Path.Combine(Compiled, name + f.Extension))) + "  " + name + f.Extension), stored.Skip(1));
            }
        }

        [Fact]
        public void EveryProgram_HasAllFourFormats()
        {
            foreach ((GfxProgram program, SdlGpuShaderStage stage) in All)
            {
                foreach ((SdlGpuShaderFormat format, string extension) in _formats)
                {
                    SdlGpuShader shader = SdlGpuShaders.Get(program, stage, format);

                    Assert.Equal(File.ReadAllBytes(Path.Combine(Compiled, shader.EntryPoint + extension)), shader.Code);
                    Assert.Equal(format == Spirv ? 0x07230203u : format == Msl ? BitConverter.ToUInt32("#pra"u8) : BitConverter.ToUInt32("DXBC"u8), BitConverter.ToUInt32(shader.Code));
                }

                Assert.Contains($"{(stage == Vertex ? "vertex" : "fragment")} {SdlGpuShaders.Get(program, stage, Msl).EntryPoint}_out {SdlGpuShaders.Get(program, stage, Msl).EntryPoint}(", Text(program, stage));
                Assert.DoesNotContain("\r", Text(program, stage));
            }

            Assert.Throws<NotSupportedException>(() => SdlGpuShaders.Get(GfxProgram.HueGeo, Vertex, Spirv)); // depth_model is not ported
            Assert.Throws<NotSupportedException>(() => SdlGpuShaders.Get(GfxProgram.Hue, Vertex, (SdlGpuShaderFormat)SDL.SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_METALLIB));
        }

        [Fact]
        public void StagesAndFormats_HaveSdlsNumbers()
        {
            Assert.Equal((int)SDL.SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_VERTEX, (int)Vertex);
            Assert.Equal((int)SDL.SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_FRAGMENT, (int)Fragment);
            Assert.Equal((uint)SDL.SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV, (uint)Spirv);
            Assert.Equal((uint)SDL.SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL, (uint)Dxil);
            Assert.Equal((uint)SDL.SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXBC, (uint)Dxbc);
            Assert.Equal((uint)SDL.SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL, (uint)Msl);
        }

        [Fact]
        public void UniformBlock_MatchesGfxUniforms()
        {
            string[] expected = typeof(GfxUniforms).GetFields().Select(f => $"{f.Name} {Marshal.OffsetOf<GfxUniforms>(f.Name)}").ToArray();
            Assert.Equal(7, expected.Length);

            foreach ((GfxProgram program, SdlGpuShaderStage stage) in All)
            {
                Assert.Equal(expected, SpirvMembers(SdlGpuShaders.Get(program, stage, Spirv).Code));
                Assert.Equal(expected, DxbcMembers(SdlGpuShaders.Get(program, stage, Dxbc).Code));

                // in Metal the struct's layout follows from its members: the same types as GfxUniforms has
                Assert.Contains
                (
                    """
                    struct type_Uniforms
                    {
                        float4x4 MatrixTransform;
                        float4x4 WorldMatrix;
                        float2 ViewportSize;
                        float Brightlight;
                        float CircleOfTransparencyRadius;
                        float GeoCam;
                        float LandCameraQ;
                    };
                    """.Replace("\r", ""), Text(program, stage)
                );
            }
        }

        [Fact]
        public void Spirv_UsesSdlsDescriptorSets()
        {
            foreach ((GfxProgram program, SdlGpuShaderStage stage) in All)
            {
                SdlGpuShader shader = SdlGpuShaders.Get(program, stage, Spirv);
                var expected = Textures(shader.Samplers).Select(n => $"set 2 binding {n}").Append(stage == Vertex ? "set 1 binding 0" : "set 3 binding 0");

                // a texture and its sampler are one variable
                Assert.Equal(expected.Order(), SpirvBindings(shader.Code).Order());
            }
        }

        [Fact]
        public void Dxil_UsesSdlsRegisterSpaces()
        {
            foreach ((GfxProgram program, SdlGpuShaderStage stage) in All)
            {
                foreach (SdlGpuShaderFormat format in new[] { Dxil, Dxbc })
                {
                    SdlGpuShader shader = SdlGpuShaders.Get(program, stage, format);
                    string[] found = format == Dxil ? DxilBindings(shader.Code) : DxbcBindings(shader.Code);
                    var expected = Textures(shader.Samplers).SelectMany(n => new[] { $"t{n} space2", $"s{n} space2" }).Append(stage == Vertex ? "b0 space1" : "b0 space3");

                    Assert.Equal(expected.Order(), found.Order());
                }
            }
        }

        [Fact]
        public void Msl_UsesSdlsBindingOrder()
        {
            foreach ((GfxProgram program, SdlGpuShaderStage stage) in All)
            {
                string text = Text(program, stage);
                uint samplers = SdlGpuShaders.Get(program, stage, Msl).Samplers;

                // The uniforms from 0. SDL puts the vertex buffers from 14 on and describes them in the pipeline, so the shader
                // takes its vertex by attributes and names no other buffer.
                Assert.Equal(["constant type_Uniforms& Uniforms [[buffer(0)]]"], Regex.Matches(text, @"[^,(]*\[\[buffer\(\d+\)\]\]").Select(m => m.Value.Trim()));
                Assert.Equal(stage == Vertex, text.Contains("[[attribute(0)]]"));
                Assert.Contains(" in [[stage_in]]", text);

                Assert.Equal(Textures(samplers).Select(n => $"texture2d<float> {Slot(n)} [[texture({n})]]"), Regex.Matches(text, @"texture2d<float> \w+ \[\[texture\(\d+\)\]\]").Select(m => m.Value));
                Assert.Equal(Textures(samplers), Regex.Matches(text, @"\[\[sampler\((\d+)\)\]\]").Select(m => uint.Parse(m.Groups[1].Value)));
            }

            static string Slot(uint n) => n switch { 0 => "Art", 1 => "Hues", 2 => "Lights", _ => "Land" };
        }

        [Fact]
        public void VertexInputs_AreNumberedByLocation()
        {
            foreach (GfxProgram program in _programs)
            {
                // the 48-byte vertex; or the corner and the 44-byte instance, whose bytes come as SDL's UBYTE4, integers
                string[] types = program == GfxProgram.HueInstanced ? ["float2", "float4", "float4", "float2", "uint4"] : ["float3", "float3", "float3", "float3"];

                Assert.Equal
                (
                    types.Select((t, n) => $"{t} {n}"),
                    Regex.Matches(Text(program, Vertex), @"(\w+) \w+ \[\[attribute\((\d+)\)\]\];").Select(m => m.Groups[1].Value + " " + m.Groups[2].Value)
                );

                // SDL's Direct3D 12 driver calls every input TEXCOORD and numbers it by the location
                string[] semantics = types.Select((_, n) => $"TEXCOORD{n}").ToArray();
                Assert.Equal(semantics, Signature(Part(SdlGpuShaders.Get(program, Vertex, Dxbc).Code, "ISGN"), 24, 0));
                Assert.Equal(semantics, Signature(Part(SdlGpuShaders.Get(program, Vertex, Dxil).Code, "ISG1"), 32, 4));
            }
        }

        // equal depths decide the order, so a vertex must get the same position in every program
        [Fact]
        public void EveryVertexShader_HasAnInvariantPosition()
        {
            foreach (GfxProgram program in _programs)
            {
                Assert.Contains("float4 gl_Position [[position, invariant]];", Text(program, Vertex));

                byte[] code = SdlGpuShaders.Get(program, Vertex, Spirv).Code;
                uint position = Decorations(code, 11 /* BuiltIn */).Single(d => d.Value == 0 /* Position */).Id;
                Assert.Contains(Decorations(code, 18 /* Invariant */), d => d.Id == position);
            }
        }

        // Windows refuses unsigned DXIL outside its developer mode
        [Fact]
        public void Dxil_IsSigned()
        {
            foreach ((GfxProgram program, SdlGpuShaderStage stage) in All)
            {
                Assert.Contains(SdlGpuShaders.Get(program, stage, Dxil).Code.AsSpan(4, 16).ToArray(), b => b != 0);
            }
        }

        private static IEnumerable<uint> Textures(uint count) => Enumerable.Range(0, (int)count).Select(n => (uint)n);

        private static uint U32(ReadOnlySpan<byte> data, uint offset) => BinaryPrimitives.ReadUInt32LittleEndian(data[(int)offset..]);

        private static string Name(ReadOnlySpan<byte> data, uint offset)
        {
            ReadOnlySpan<byte> tail = data[(int)offset..];
            return Encoding.ASCII.GetString(tail[..tail.IndexOf((byte)0)]);
        }

        // DXIL and DXBC: one container of named parts
        private static byte[] Part(byte[] code, string name)
        {
            for (uint i = 0; i < U32(code, 28); i++)
            {
                uint at = U32(code, 32 + i * 4);

                if (Encoding.ASCII.GetString(code, (int)at, 4) == name)
                {
                    return code.AsSpan((int)at + 8, (int)U32(code, at + 4)).ToArray();
                }
            }

            throw new InvalidDataException($"The container has no part {name}");
        }

        private static string[] Signature(byte[] part, uint stride, uint nameAt) =>
            Enumerable.Range(0, (int)U32(part, 0))
                .Select(n => 8 + (uint)n * stride + nameAt)
                .Select(at => Name(part, U32(part, at)) + U32(part, at + 4))
                .ToArray();

        // PSV0, what the driver itself checks a root signature against: size and runtime info, count, size of a binding, bindings
        private static string[] DxilBindings(byte[] code)
        {
            byte[] part = Part(code, "PSV0");
            uint at = 4 + U32(part, 0);
            uint count = U32(part, at);
            uint size = U32(part, at + 4);

            return Enumerable.Range(0, (int)count)
                .Select(n => at + 8 + (uint)n * size)
                .Select(b => (Type: U32(part, b), Space: U32(part, b + 4), Lower: U32(part, b + 8), Upper: U32(part, b + 12)))
                .Select(b => $"{b.Type switch { 1 => "s", 2 => "b", 3 => "t", _ => "?" }}{(b.Lower == b.Upper ? b.Lower : "?")} space{b.Space}")
                .ToArray();
        }

        // RDEF of shader model 5.1: 40 bytes a binding
        private static string[] DxbcBindings(byte[] code)
        {
            byte[] part = Part(code, "RDEF");
            uint first = U32(part, 12);

            return Enumerable.Range(0, (int)U32(part, 8))
                .Select(n => first + (uint)n * 40)
                .Select(b => $"{U32(part, b + 4) switch { 0 => "b", 2 => "t", 3 => "s", _ => "?" }}{U32(part, b + 20)} space{U32(part, b + 32)}")
                .ToArray();
        }

        private static string[] DxbcMembers(byte[] code)
        {
            byte[] part = Part(code, "RDEF");
            Assert.Equal(1u, U32(part, 0));
            uint buffer = U32(part, 4);
            uint first = U32(part, buffer + 8);

            return Enumerable.Range(0, (int)U32(part, buffer + 4))
                .Select(n => first + (uint)n * 40)
                .Select(v => $"{Name(part, U32(part, v))} {U32(part, v + 4)}")
                .ToArray();
        }

        private static IEnumerable<uint[]> Instructions(byte[] code)
        {
            uint[] words = MemoryMarshal.Cast<byte, uint>(code).ToArray();

            for (int i = 5; i < words.Length; i += (int)(words[i] >> 16))
            {
                yield return words[i..(i + (int)(words[i] >> 16))];
            }
        }

        private static (uint Id, uint Value)[] Decorations(byte[] code, uint decoration) =>
            Instructions(code)
                .Where(w => (w[0] & 0xffff) == 71 /* OpDecorate */ && w[2] == decoration)
                .Select(w => (w[1], w.Length > 3 ? w[3] : 0))
                .ToArray();

        private static string[] SpirvBindings(byte[] code)
        {
            var sets = Decorations(code, 34 /* DescriptorSet */).ToDictionary(d => d.Id, d => d.Value);

            return Decorations(code, 33 /* Binding */).Select(b => $"set {sets[b.Id]} binding {b.Value}").ToArray();
        }

        private static string[] SpirvMembers(byte[] code)
        {
            uint block = Decorations(code, 2 /* Block */).Single().Id;
            uint[][] all = Instructions(code).ToArray();

            return all.Where(w => (w[0] & 0xffff) == 6 /* OpMemberName */ && w[1] == block)
                .OrderBy(w => w[2])
                .Select
                (
                    w =>
                    {
                        uint offset = all.Single(d => (d[0] & 0xffff) == 72 /* OpMemberDecorate */ && d[1] == block && d[2] == w[2] && d[3] == 35 /* Offset */)[4];

                        return $"{Name(MemoryMarshal.AsBytes(w.AsSpan(3)), 0)} {offset}";
                    }
                )
                .ToArray();
        }
    }
}
