using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Uo.Pack;

namespace Uo.Converter.Tests;

internal static class RenderPoseTestPack
{
    public static void Write(string pack, int page, uint pixel = 0xFFFFFFFF, bool shiftFrames = false)
    {
        string anim = Path.Combine(pack, "anim"); Directory.CreateDirectory(anim);
        var bodies = new AnimBodyEntry[201];
        bodies[200] = new() { ActionCount = 1, SourceBody = 200, AliasBody = AnimConst.NoBody, CorpseBody = AnimConst.NoBody };
        var dirs = new AnimDirEntry[8]; dirs[0] = new() { FrameCount = 1, FirstFrame = shiftFrames ? 1U : 0U };
        var sprite = new SpriteEntry { Page = (ushort)page, X = (ushort)(page + 1), Y = 2, W = 3, H = 2, OrigW = 5, OrigH = 4, TrimX = 1, TrimY = 1 };
        var frame = new AnimFrameEntry { Sprite = sprite, CenterX = 1, CenterY = -2 };
        AnimTableFile.Write(Path.Combine(anim, AnimTableFile.FileName), bodies, dirs,
            shiftFrames ? [new() { Sprite = SpriteEntry.Absent }, frame] : [frame]);
        var pixels = new uint[256 * 256];
        for (int y = 0; y < 2; y++) for (int x = 0; x < 3; x++) pixels[(y + sprite.Y) * 256 + sprite.X + x] = pixel;
        AtlasPage.Write(PackConst.PagePath(anim, page), 256, 1, PixelFormat.Rgba8, MemoryMarshal.AsBytes(pixels.AsSpan()), false);
        var manifest = new Manifest();
        foreach (string path in Directory.GetFiles(pack, "*.bin", SearchOption.AllDirectories))
        {
            byte[] bytes = File.ReadAllBytes(path);
            manifest.Files.Add(new() { Path = Path.GetRelativePath(pack, path).Replace('\\', '/'), Size = bytes.Length, Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)) });
        }
        ManifestFileIo.Write(Path.Combine(pack, "manifest.json"), manifest);
    }
}
