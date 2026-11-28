using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderPoseInstallTests
{
    [Fact]
    public async Task InstallDraftBoundsRawBodyPlanProbesBeforePixelAllocation()
    {
        string root = Path.Combine(Path.GetTempPath(), "pose-install-budget-" + Guid.NewGuid());
        try
        {
            Directory.CreateDirectory(root);
            Mul(root, "anim", 9, 0x7FFF, 5000); Mul(root, "anim2", 3, 0x03E0);
            File.WriteAllText(Path.Combine(root, "Bodyconv.def"), "9 3 -1 -1 -1\n");
            var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (string s in new[] { typeof(RenderPoseJson).Assembly.Location, "--uo", root, "--client-version", "7.0.100.0", "--bodies", "9", "--draft-render-metadata", Path.Combine(root, "draft") }) info.ArgumentList.Add(s);
            using var p = Process.Start(info)!; var stdout = p.StandardOutput.ReadToEndAsync(); var stderr = p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2));
            Assert.NotEqual(0, p.ExitCode); Assert.Contains("raw animation decode budget", await stdout + await stderr);
            Assert.False(Directory.Exists(Path.Combine(root, "draft")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void InstallDraftUsesBodyChoicesAndRequiresResolvedAliasWithoutOtherAssets()
    {
        string root = Path.Combine(Path.GetTempPath(), "pose-install-" + Guid.NewGuid());
        try
        {
            Directory.CreateDirectory(root);
            Mul(root, "anim", 9, 0x7FFF); Mul(root, "anim2", 3, 0x03E0);
            File.WriteAllText(Path.Combine(root, "Bodyconv.def"), "11 3 -1 -1 -1\n");
            File.WriteAllText(Path.Combine(root, "Body.def"), "11 {9} 0\n");
            File.WriteAllText(Path.Combine(root, "aos.json"), "{\"preset\":\"aos\"}");
            File.WriteAllText(Path.Combine(root, "t2a.json"), "{\"preset\":\"t2a\"}");
            var converted = Draft("aos", "11", "converted");
            Assert.True(converted.Code == 0, converted.Output);
            Assert.Equal(new byte[] { 0, 255, 0, 255 }, FirstPixel(Path.Combine(root, "converted")));
            var alias = Draft("t2a", "11", "alias");
            Assert.NotEqual(0, alias.Code); Assert.Contains("alias", alias.Output);
            Assert.False(Directory.Exists(Path.Combine(root, "alias")));
            var resolved = Draft("t2a", "9", "resolved");
            Assert.True(resolved.Code == 0, resolved.Output);
            Assert.Equal(new byte[] { 255, 255, 255, 255 }, FirstPixel(Path.Combine(root, "resolved")));
            Assert.Empty(Directory.GetFiles(root, "*.bin", SearchOption.AllDirectories));

            (int Code, string Output) Draft(string preset, string body, string destination)
            {
                var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
                foreach (string s in new[] { typeof(RenderPoseJson).Assembly.Location, "--uo", root, "--client-version", "7.0.100.0", "--body-choices", Path.Combine(root, preset + ".json"),
                    "--bodies", body, "--draft-render-metadata", Path.Combine(root, destination) }) info.ArgumentList.Add(s);
                // A fresh process is required: the existing raw animation importer caches file handles by file number.
                using var p = Process.Start(info)!; var stdout = p.StandardOutput.ReadToEndAsync(); var stderr = p.StandardError.ReadToEndAsync();
                Assert.True(p.WaitForExit(120000)); return (p.ExitCode, stdout.Result + stderr.Result);
            }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static void Mul(string root, string name, int body, ushort color, short width = 1)
    {
        using var data = new MemoryStream();
        using (var w = new BinaryWriter(data, System.Text.Encoding.UTF8, true))
        {
            for (int i = 0; i < 256; i++) w.Write(i == 1 ? color : (ushort)0);
            w.Write(1U); w.Write(8U); w.Write((short)0); w.Write((short)0); w.Write(width); w.Write((short)1);
            w.Write(0x003FF001U); w.Write((byte)1); w.Write(0x7FFF7FFFU);
        }
        byte[] block = data.ToArray(); File.WriteAllBytes(Path.Combine(root, name + ".mul"), block);
        using var index = new BinaryWriter(File.Create(Path.Combine(root, name + ".idx")));
        for (int i = 0; i < 12 * 110; i++)
        {
            bool present = i >= body * 110 && i < body * 110 + 10;
            index.Write(present ? 0 : -1); index.Write(present ? block.Length : -1); index.Write(-1);
        }
    }

    private static byte[] FirstPixel(string directory)
    {
        byte[] png = File.ReadAllBytes(Directory.GetFiles(directory, "*.png").Order(StringComparer.Ordinal).First());
        using var compressed = new MemoryStream();
        for (int at = 8; at < png.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            if (System.Text.Encoding.ASCII.GetString(png, at + 4, 4) == "IDAT") compressed.Write(png, at + 8, length);
            at += 12 + length;
        }
        compressed.Position = 0; using var z = new ZLibStream(compressed, CompressionMode.Decompress);
        byte[] row = new byte[9]; z.ReadExactly(row); return row[1..5];
    }
}
