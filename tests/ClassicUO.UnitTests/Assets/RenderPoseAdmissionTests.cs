using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using ClassicUO.Assets;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Assets;

public class RenderPoseAdmissionTests
{
    [Theory]
    [InlineData("visual")] [InlineData("valid")] [InlineData("body")] [InlineData("profile")]
    [InlineData("inventory")] [InlineData("capability")] [InlineData("schema")]
    [InlineData("descriptor")] [InlineData("duplicate")] [InlineData("seatedslices")] [InlineData("nullinventory")]
    [InlineData("corpsefootprint")]
    [InlineData("seatedlandmarkcount")] [InlineData("seatedlandmarkheight")] [InlineData("seatedlandmarkx")] [InlineData("seatedlandmarkvalid")]
    public void Startup_admits_the_complete_pair_or_returns_the_same_empty_family(string mutation)
    {
        string root = Path.Combine(Path.GetTempPath(), "t06-admission-" + Guid.NewGuid());
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "anim"));
            Directory.CreateDirectory(Path.Combine(root, "render"));
            var bodies = new AnimBodyEntry[201];
            bodies[200] = new AnimBodyEntry { ActionCount = 1, AliasBody = AnimConst.NoBody };
            var dirs = new AnimDirEntry[8]; dirs[0].FrameCount = dirs[6].FrameCount = 1;
            dirs[0].Flags = AnimDirFlags.Mirrored;
            var frame = new AnimFrameEntry { Sprite = new SpriteEntry { OrigW = 5, OrigH = 4, W = 5, H = 4 }, CenterX = 2, CenterY = -1 };
            AnimTableFile.Write(Path.Combine(root, "anim", AnimTableFile.FileName), bodies, dirs, new[] { frame });
            var pixels = new uint[256 * 256]; Array.Fill(pixels, 0xFFFFFFFF);
            string page = PackConst.PagePath(Path.Combine(root, "anim"), 0);
            AtlasPage.Write(page, 256, 1, PixelFormat.Rgba8, MemoryMarshal.AsBytes(pixels.AsSpan()), false);
            var source = PackRenderPoseSource.FromPack(root, new ushort[] { 200 });
            bool landmarks = mutation.StartsWith("seatedlandmark", StringComparison.Ordinal);
            var landmarkPoints = mutation == "seatedlandmarkcount" ? new[] { new RenderPoint(0, 0), new RenderPoint(0, 1), new RenderPoint(0, 2), new RenderPoint(0, 3) } :
                new[] { new RenderPoint(mutation == "seatedlandmarkx" ? 1 : 0, 0), new RenderPoint(0, 2), new RenderPoint(0, mutation == "seatedlandmarkheight" ? 5 : 4) };
            var profileSet = landmarks ? new RenderProfiles(new[] { new RenderProfile(1, landmarks: landmarkPoints) }) : mutation == "seatedslices" ? new RenderProfiles(new[] { new RenderProfile(1, new[] { new RenderSlice(0, 0, 5, 4, 0, 0) }) }) :
                mutation == "corpsefootprint" ? new RenderProfiles(new[] { new RenderProfile(1, footprint: new[] { new RenderPoint(0, 0), new RenderPoint(256, 0), new RenderPoint(0, 256) }) }) : RenderProfiles.Empty;
            var profiles = RenderPoseFile.ProfilesTable(profileSet, new string('0', 64));
            var poses = RenderPoseFile.PosesTable(new RenderPoses(new[] { new RenderPoseRecord(200, (landmarks || mutation == "seatedslices") ? PoseKind.Seated : mutation == "corpsefootprint" ? PoseKind.Corpse : PoseKind.Live, null, null, null, 0, null,
                new PoseVisualFacts(PoseVisualFields.Ground | (mutation == "visual" ? PoseVisualFields.VisualBodyKind : 0) | (landmarks ? PoseVisualFields.LandmarkProfile : 0) | (mutation == "seatedslices" ? PoseVisualFields.SliceProfile : mutation == "corpsefootprint" ? PoseVisualFields.FootprintProfile : 0), 0, Ground: new RenderPoint(0, 0), SliceProfile: mutation == "seatedslices" ? 1U : 0,
                    FootprintProfile: mutation == "corpsefootprint" ? 1U : 0, LandmarkProfile: landmarks ? 1U : 0, VisualBodyKind: mutation == "visual" ? VisualBodyKind.Human : default)) }, profileSet), new string('0', 64),
                new[] { new RenderMetadataDependency(RenderDependencyKind.BodyContent, 200, source.BodyHash(200)),
                    new RenderMetadataDependency(RenderDependencyKind.Profiles, 0, RenderPoseFile.ProfileHash(profiles)) });
            var manifest = new Manifest();
            Add(RenderPoseFile.PosesPath, poses); Add(RenderPoseFile.ProfilesPath, profiles);
            if (mutation == "body") { Array.Fill(pixels, 0xFF00FF00); AtlasPage.Write(page, 256, 1, PixelFormat.Rgba8, MemoryMarshal.AsBytes(pixels.AsSpan()), false); }
            if (mutation == "profile") File.WriteAllBytes(Path.Combine(root, RenderPoseFile.ProfilesPath), new byte[4]);
            if (mutation == "inventory") manifest.Files.RemoveAt(0);
            if (mutation == "nullinventory") manifest.Files = null;
            if (mutation == "capability") manifest.RenderMetadata.RemoveAt(1);
            if (mutation == "schema") manifest.RenderMetadata[0].Schema = 999;
            if (mutation == "descriptor") manifest.RenderMetadata[0].SourceSetSha256 = new string('1', 64);
            if (mutation == "duplicate") manifest.RenderMetadata.Add(manifest.RenderMetadata[0]);
            var loaded = PackPoseMetadata.Load(root, manifest, out var reason);
            if (mutation is "valid" or "visual" or "seatedlandmarkvalid") { Assert.Null(reason); Assert.Single(loaded.Records.ToArray()); }
            else { Assert.NotNull(reason); Assert.Same(RenderPoses.Empty, loaded); }

            void Add(string path, RenderMetadataTable table)
            {
                byte[] data = RenderMetadataFile.Encode(table); File.WriteAllBytes(Path.Combine(root, path), data);
                string hash = Convert.ToHexStringLower(SHA256.HashData(data));
                manifest.Files.Add(new ManifestFile { Path = path, Size = data.Length, Sha256 = hash });
                manifest.RenderMetadata ??= new();
                manifest.RenderMetadata.Add(new RenderMetadataDescriptor { Path = path, Schema = table.Schema, Policy = 1, Sha256 = hash,
                    SourceSetSha256 = table.SourceSetSha256, Dependencies = table.Dependencies.ToArray().ToList() });
            }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
