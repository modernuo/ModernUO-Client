using System;
using System.IO;
using System.Security.Cryptography;
using ClassicUO.Assets;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

public sealed class RenderStaticAdmissionTests
{
    [Theory]
    [InlineData("valid")]
    [InlineData("schema2")]
    [InlineData("empty")]
    [InlineData("length")]
    [InlineData("hash")]
    [InlineData("source")]
    [InlineData("schema")]
    [InlineData("policy")]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("dependency")]
    [InlineData("malformed")]
    [InlineData("unadvertised")]
    public void Families_Are_Admitted_Independently_And_Checked_Against_Inventory(string damage)
    {
        string root = Path.Combine(Path.GetTempPath(), "render-static-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "render"));
        try
        {
            var manifest = new Manifest { RenderMetadata = [] };
            var statics = new RenderStaticTable([new(42, RenderContext.World,
                new() { Fields = StaticVisualFields.LightEnabled, LightEnabled = false })]);
            var seasons = new RenderSeasonTable([new(GraphicKind.Static, 42, 3,
                new(SeasonVisualFields.Replacement | SeasonVisualFields.Visible, 0, true))]);
            if (damage == "empty") statics = RenderStaticTable.Empty;
            if (damage == "schema2") statics = new([new(42, RenderContext.World,
                new() { Fields = StaticVisualFields.PhaseEligible, PhaseEligible = true })]);
            Write(RenderStaticFile.FileName, RenderStaticFile.Table(statics, new string('a', 64), damage == "dependency"
                ? new RenderMetadataDependency[] { new(RenderDependencyKind.ArtContent, 42, new string('c', 64)) } : []));
            Write(RenderSeasonFile.FileName, RenderSeasonFile.Table(seasons, new string('b', 64)));
            string path = Path.Combine(root, RenderStaticFile.FileName);
            switch (damage)
            {
                case "length": File.AppendAllText(path, "bad"); break;
                case "hash": manifest.RenderMetadata[0].Sha256 = new string('0', 64); break;
                case "source": manifest.RenderMetadata[0].SourceSetSha256 = new string('0', 64); break;
                case "schema": manifest.RenderMetadata[0].Schema = 2; break;
                case "policy": manifest.RenderMetadata[0].Policy = 2; break;
                case "missing": File.Delete(path); break;
                case "duplicate": manifest.RenderMetadata.Add(manifest.RenderMetadata[0]); break;
                case "unadvertised": manifest.RenderMetadata.RemoveAt(0); break;
                case "malformed":
                    byte[] bytes = File.ReadAllBytes(path); bytes[0] = 0; File.WriteAllBytes(path, bytes);
                    manifest.RenderMetadata[0].Sha256 = manifest.Files[0].Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
                    break;
            }
            bool admitted = damage is "valid" or "empty" or "schema2";
            var result = RenderStaticAdmission.Load(root, manifest, RenderMetadata.Empty, out bool hasStatics,
                out bool hasSeasons, out string reason);
            Assert.Equal(admitted, hasStatics);
            Assert.True(hasSeasons);
            Assert.Equal(!admitted && damage != "unadvertised", reason != null);
            Assert.Equal(damage == "valid", result.Statics.Find(42, RenderContext.World).Has(StaticVisualFields.LightEnabled));
            Assert.Equal(damage == "schema2", result.Statics.Find(42, RenderContext.World).PhaseEligible);
            Assert.True(result.ResolveSeason(GraphicKind.Static, 42, 3).HasReplacement);
            Assert.Equal((ushort)0, result.ResolveSeason(GraphicKind.Static, 42, 3).Replacement);
            if (damage == "valid")
            {
                ManifestFileIo.Write(Path.Combine(root, "manifest.json"), manifest);
                using var pack = PackAssets.OpenForTests(root);
                Assert.True(pack.RenderStaticsPresent);
                Assert.True(pack.RenderSeasonsPresent);
                File.AppendAllText(path, "changed beneath owner");
                Assert.True(pack.RenderMetadata.Statics.Find(42, RenderContext.World).Has(StaticVisualFields.LightEnabled));
            }

            void Write(string path, RenderMetadataTable table)
            {
                byte[] bytes = RenderMetadataFile.Encode(table);
                File.WriteAllBytes(Path.Combine(root, path), bytes);
                string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                manifest.Files.Add(new() { Path = path, Size = bytes.Length, Sha256 = hash });
                manifest.RenderMetadata.Add(new() { Path = path, Sha256 = hash, SourceSetSha256 = table.SourceSetSha256,
                    Schema = table.Schema, Policy = 1, Dependencies = new(table.Dependencies.ToArray()) });
            }
        }
        finally { Directory.Delete(root, true); }
    }
}
