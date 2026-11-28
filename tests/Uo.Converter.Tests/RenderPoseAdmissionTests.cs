using System.Security.Cryptography;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderPoseAdmissionTests
{
    [Fact]
    public void ProfileChangeRefusesPreservedForeignDependentsBeforeAnyOutputWrite()
    {
        string root = Path.Combine(Path.GetTempPath(), "pose-dependency-" + Guid.NewGuid());
        try
        {
            RenderPoseTestPack.Write(root, 0);
            var source = RenderPoseContent.FromPack(root, [200]);
            var original = RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(source), RenderPoseCompilationTests.Profiles, source);
            RenderPoseConvert.Build(root, original, source);
            var dependency = new RenderMetadataDependency(RenderDependencyKind.Profiles, 0, RenderPoseFile.ProfileHash(original.Profiles));
            var foreign = new RenderMetadataTable(RenderMetadataFamily.Groups, 1, 8, new string('0', 64), [], [dependency]);
            byte[] bytes = RenderMetadataFile.Encode(foreign);
            string relative = "render/foreign.bin";
            File.WriteAllBytes(Path.Combine(root, relative), bytes);
            var manifest = ManifestFileIo.Read(Path.Combine(root, "manifest.json"));
            string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            manifest.Files.Add(new() { Path = relative, Size = bytes.Length, Sha256 = hash });
            manifest.RenderMetadata!.Add(new() { Path = relative, Schema = 1, Policy = 1, SourceSetSha256 = foreign.SourceSetSha256, Sha256 = hash, Dependencies = [dependency] });
            ManifestFileIo.Write(Path.Combine(root, "manifest.json"), manifest);
            var before = Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(p => p, File.ReadAllBytes);
            var changed = RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(source),
                RenderPoseCompilationTests.Profiles.Replace("[0,0,5,4,0,0]", "[0,0,5,4,75,0]"), source);
            Assert.Throws<InvalidDataException>(() => RenderPoseConvert.Build(root, changed, source));
            foreach (var (path, content) in before) Assert.Equal(content, File.ReadAllBytes(path));
            Assert.Equal(before.Count, Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length);
            RenderPoseConvert.Build(root, original, source);
            Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(root, relative)));
            Assert.Contains(ManifestFileIo.Read(Path.Combine(root, "manifest.json")).RenderMetadata!, d => d.Path == relative);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void MalformedProfileOrChangedContentDisablesTheWholePoseFamily()
    {
        string root = Path.Combine(Path.GetTempPath(), "pose-fallback-" + Guid.NewGuid());
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "render"));
            var source = RenderPoseCompilationTests.Source();
            var b = RenderPoseJson.Compile(RenderPoseCompilationTests.Poses(source), RenderPoseCompilationTests.Profiles, source);
            File.WriteAllBytes(Path.Combine(root, RenderPoseFile.PosesPath), RenderMetadataFile.Encode(b.Poses));
            byte[] profiles = RenderMetadataFile.Encode(b.Profiles);
            File.WriteAllBytes(Path.Combine(root, RenderPoseFile.ProfilesPath), profiles);
            Assert.NotSame(RenderPoses.Empty, RenderPoseFile.Load(root, source, out var reason)); Assert.Null(reason);
            profiles[60] = 1;
            File.WriteAllBytes(Path.Combine(root, RenderPoseFile.ProfilesPath), profiles);
            Assert.Same(RenderPoses.Empty, RenderPoseFile.Load(root, source, out reason)); Assert.NotNull(reason);
            File.WriteAllBytes(Path.Combine(root, RenderPoseFile.ProfilesPath), RenderMetadataFile.Encode(b.Profiles));
            Assert.Same(RenderPoses.Empty, RenderPoseFile.Load(root, RenderPoseCompilationTests.Source(0xFF000000), out reason)); Assert.NotNull(reason);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
