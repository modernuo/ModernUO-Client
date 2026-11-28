using System;
using System.IO;
using System.Security.Cryptography;
using ClassicUO.Assets;
using ClassicUO.Game.Data;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

public sealed class RenderStaticAdmissionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Pack_Uses_One_Schema2_Source_For_Static_Effect_And_Composed_Consumers(bool rejectStatics, bool rejectSeasons)
    {
        string root = Path.Combine(Path.GetTempPath(), "render-composed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "render"));
        try
        {
            var worldFacts = new StaticVisualFacts { Fields = StaticVisualFields.Chair | StaticVisualFields.PhaseEligible,
                Chair = new(0, -1, 4, -1, 7, 11, true), PhaseEligible = true };
            var effectFacts = new StaticVisualFacts { Fields = StaticVisualFields.EffectOrigin | StaticVisualFields.EffectPivot |
                StaticVisualFields.ContactAlignment | StaticVisualFields.LightEnabled,
                EffectOrigin = new(7, 13), EffectPivot = new(11, 17), ContactAlignment = new(3, 5), LightEnabled = false };
            var manifest = new Manifest { RenderMetadata = [] };
            Write(RenderStaticFile.FileName, RenderStaticFile.Table(new RenderStaticTable([
                new(42, RenderContext.World, worldFacts), new(42, RenderContext.Effect, effectFacts)]), new string('a', 64)), rejectStatics);
            Write(RenderSeasonFile.FileName, RenderSeasonFile.Table(new RenderSeasonTable([
                new(GraphicKind.Static, 42, 3, new(SeasonVisualFields.Replacement, 43, false))]), new string('b', 64)), rejectSeasons);
            ManifestFileIo.Write(Path.Combine(root, "manifest.json"), manifest);
            using var pack = PackAssets.OpenForTests(root);
            Assert.Equal(!rejectStatics, pack.RenderStaticsPresent);
            Assert.Equal(!rejectSeasons, pack.RenderSeasonsPresent);
            var resolver = RenderFactResolver.FromPack(pack, true);
            Assert.Same(pack.RenderMetadata, resolver.Metadata);
            Assert.Same(pack, resolver.Identity);
            Assert.Equal(rejectStatics ? default : worldFacts, resolver.ResolveStatic(42, 42, default).Facts);
            Assert.Equal(rejectStatics ? default : effectFacts, resolver.ResolveEffect(42, 42).Facts);
            Assert.Equal(resolver.ResolveEffect(42, 42).Facts, StaticRenderFacts.Resolve(resolver, 42, 42, default, default, RenderContext.Effect));
            Assert.Equal(!rejectSeasons, resolver.Metadata.ResolveSeason(GraphicKind.Static, 42, 3).HasReplacement);
            var composed = new RenderMetadata(new RenderMetadata(pack.RenderMetadata, RenderPoses.Empty), RenderClips.Empty);
            Assert.Same(pack.RenderMetadata.Statics, composed.Statics);
            Assert.Same(pack.RenderMetadata.Seasons, composed.Seasons);
            File.WriteAllBytes(Path.Combine(root, RenderStaticFile.FileName), []);
            File.WriteAllBytes(Path.Combine(root, RenderSeasonFile.FileName), []);
            Assert.Equal(rejectStatics ? default : effectFacts, resolver.ResolveEffect(42, 42).Facts);
            Assert.False(resolver.WithEnabled(false).ResolveEffect(42, 42).Facts.Has(StaticVisualFields.EffectOrigin));

            void Write(string path, RenderMetadataTable table, bool reject)
            {
                byte[] bytes = RenderMetadataFile.Encode(table);
                File.WriteAllBytes(Path.Combine(root, path), bytes);
                string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                manifest.Files.Add(new() { Path = path, Size = bytes.Length, Sha256 = hash });
                manifest.RenderMetadata.Add(new() { Path = path, Sha256 = reject ? new string('0', 64) : hash,
                    SourceSetSha256 = table.SourceSetSha256, Schema = table.Schema, Policy = 1,
                    Dependencies = new(table.Dependencies.ToArray()) });
            }
        }
        finally { Directory.Delete(root, true); }
    }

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
