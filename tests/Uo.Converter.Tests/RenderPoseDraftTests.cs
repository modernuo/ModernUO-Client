using Uo.Pack;
using Xunit;
using System.Text.Json;
using System.Buffers.Binary;
using System.IO.Compression;

namespace Uo.Converter.Tests;

public class RenderPoseDraftTests
{
    [Fact]
    public void MirroredWorldDirectionDraftReflectsCandidatePixelCenter()
    {
        string dir = Path.Combine(Path.GetTempPath(), "pose-draft-mirror-" + Guid.NewGuid());
        try
        {
            var pixels = new uint[20]; pixels[16] = 0xFFFFFFFF;
            var source = new RenderPoseContent([new(new(200, 0, 7, PoseKind.Live, 0), 5, 4, 1, -2, pixels, true)]);
            RenderPoseDraft.Write(dir, source);
            using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "poses.draft.json")));
            var anchor = json.RootElement.GetProperty("records")[0].GetProperty("anchors").GetProperty("contact");
            Assert.Equal(3, anchor[0].GetInt32()); Assert.Equal(3, anchor[1].GetInt32());
            byte[] png = File.ReadAllBytes(Directory.GetFiles(dir, "*.png").Single());
            using var compressed = new MemoryStream();
            for (int at = 8; at < png.Length;)
            {
                int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
                if (System.Text.Encoding.ASCII.GetString(png, at + 4, 4) == "IDAT") compressed.Write(png, at + 8, length);
                at += 12 + length;
            }
            compressed.Position = 0;
            using var z = new ZLibStream(compressed, CompressionMode.Decompress);
            var image = new byte[(10 * 4 + 1) * 4]; z.ReadExactly(image);
            int row = 3 * 41 + 1;
            Assert.Equal(0, image[row + 1 * 4 + 3]);
            Assert.Equal(255, image[row + 3 * 4 + 3]);
            Assert.Equal(255, image[row + 8 * 4]);
            Assert.Equal(0, image[row + 8 * 4 + 1]);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void DraftIsDeterministicCarriesProvenanceAndNeverPublishes()
    {
        string root = Path.Combine(Path.GetTempPath(), "pose-draft-" + Guid.NewGuid());
        string a = Path.Combine(root, "a"), b = Path.Combine(root, "b");
        try
        {
            var s = RenderPoseCompilationTests.Source();
            RenderPoseDraft.Write(a, s); RenderPoseDraft.Write(b, s);
            Assert.Equal(File.ReadAllBytes(Path.Combine(a, "poses.draft.json")), File.ReadAllBytes(Path.Combine(b, "poses.draft.json")));
            foreach (string file in Directory.GetFiles(a))
                Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(Path.Combine(b, Path.GetFileName(file))));
            string json = File.ReadAllText(Path.Combine(a, "poses.draft.json"));
            Assert.Contains("draft", json); Assert.Contains("confidence", json); Assert.Contains(s.BodyHash(200)!, json);
            Assert.Contains("algorithmSha256", json); Assert.True(File.Exists(Path.Combine(a, "index.html")));
            Assert.NotEmpty(Directory.GetFiles(a, "*.png"));
            Assert.Empty(Directory.GetFiles(a, "*.bin", SearchOption.AllDirectories));
            Assert.False(File.Exists(Path.Combine(a, "manifest.json")));
            File.WriteAllText(Path.Combine(a, "poses.json"), "reviewed sentinel");
            Assert.Throws<InvalidOperationException>(() => RenderPoseDraft.Write(a, s));
            Assert.Equal("reviewed sentinel", File.ReadAllText(Path.Combine(a, "poses.json")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
