using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using MUOC.UnitTests.Ecs;
using Xunit;

namespace MUOC.UnitTests.Renderer;

public class LegacyShaderIdentityTests
{
    // Complete shader blobs (including CTAB) from 4def78d34, before land_surface_clip.
    // The pixel shaders are pinned again with the Gradient circle of transparency and its faint floors; the vertex shaders are still the original ones.
    // Pin each pass binding, so a correct blob hidden elsewhere in the effect cannot satisfy this test.
    [Theory]
    [InlineData("HueTechnique", 0, "3e60ae82652c9776965052f24e6aff523aacf1a8f5b2effc0daf34f87d326aed", "ae8549c2eedf0f53963572a0374d849a47faaaebaf9eecdf30c718f31f722db4")]
    [InlineData("HueInstancedTechnique", 0, "3e60ae82652c9776965052f24e6aff523aacf1a8f5b2effc0daf34f87d326aed", "4c4032cb9801be8eb00df298b8efc2eeb3b57b7036dcaab1fbdda8ec0feeb76d")]
    [InlineData("HueGeoTechnique", 0, "c5d804ab8ca0728a550bb6e07e11fcb527e2dddb27c0fffcdb4cbd7da994d16c", "bc51700d6a062d0f60ab6415cdd4df09e79d04725db11f6113ceac1046b99c14")]
    public void OriginalTechniqueBytecodeIsIdenticalToPreFeatureBase(string technique, int pass, string pixelHash, string vertexHash)
    {
        var shaders = ReadShaders();
        Assert.Equal(pixelHash, Convert.ToHexStringLower(SHA256.HashData(shaders[(technique, pass, 1)])));
        Assert.Equal(vertexHash, Convert.ToHexStringLower(SHA256.HashData(shaders[(technique, pass, 0)])));
    }

    [Theory]
    [InlineData("HueLandClipTechnique")]
    [InlineData("LandSurfaceTechnique")]
    public void LandTechniquesStillHaveBothCompiledStages(string technique)
    {
        var shaders = ReadShaders();
        Assert.Equal(0xFFFF0300u, BitConverter.ToUInt32(shaders[(technique, 0, 1)]));
        Assert.Equal(0xFFFE0300u, BitConverter.ToUInt32(shaders[(technique, 0, 0)]));
    }

    private static Dictionary<(string Technique, int Pass, int State), byte[]> ReadShaders()
    {
        using var stream = File.OpenRead(Path.Combine(WriteSiteScanner.FindRepoRoot(), "src/MUOC.Renderer/shaders/IsometricWorld.fxc"));
        using var reader = new BinaryReader(stream, Encoding.ASCII);
        // The fx_2_0 container layout follows MojoShader's effect parser. Offsets in the
        // value/name table are relative to byte 8; large objects identify their pass/state.
        Assert.Equal(0xFEFF0901u, reader.ReadUInt32());
        long structures = 8 + reader.ReadUInt32();
        stream.Position = structures;
        int parameters = reader.ReadInt32(), techniques = reader.ReadInt32();
        reader.ReadUInt32(); reader.ReadUInt32();
        for (int i = 0; i < parameters; i++)
        {
            stream.Position += 12;
            int annotations = reader.ReadInt32();
            stream.Position += annotations * 8;
        }
        var names = new string[techniques];
        for (int i = 0; i < techniques; i++)
        {
            uint name = reader.ReadUInt32();
            int annotations = reader.ReadInt32(), passes = reader.ReadInt32();
            long next = stream.Position;
            stream.Position = 8 + name;
            int length = reader.ReadInt32();
            names[i] = Encoding.ASCII.GetString(reader.ReadBytes(length)).TrimEnd('\0');
            stream.Position = next + annotations * 8;
            for (int p = 0; p < passes; p++)
            {
                reader.ReadUInt32();
                int passAnnotations = reader.ReadInt32(), states = reader.ReadInt32();
                stream.Position += passAnnotations * 8 + states * 16;
            }
        }
        int small = reader.ReadInt32(), large = reader.ReadInt32();
        for (int i = 0; i < small; i++)
        {
            reader.ReadUInt32();
            int length = reader.ReadInt32();
            stream.Position += (length + 3) & ~3;
        }
        var result = new Dictionary<(string, int, int), byte[]>();
        for (int i = 0; i < large; i++)
        {
            int technique = reader.ReadInt32(), pass = reader.ReadInt32();
            reader.ReadUInt32();
            int state = reader.ReadInt32();
            Assert.Equal(0u, reader.ReadUInt32()); // compiled shader, no standalone preshader
            int length = reader.ReadInt32();
            byte[] bytes = reader.ReadBytes(length);
            Assert.Equal(length, bytes.Length);
            result.Add((names[technique], pass, state), bytes);
            stream.Position += (-length) & 3;
        }
        Assert.Equal(stream.Length, stream.Position);
        return result;
    }
}
