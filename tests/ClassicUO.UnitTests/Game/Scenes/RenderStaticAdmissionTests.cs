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
    [InlineData(false)]
    [InlineData(true)]
    public void Families_Are_Admitted_Independently_And_Checked_Against_Inventory(bool corrupt)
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
            Write(RenderStaticFile.FileName, RenderStaticFile.Table(statics, new string('a', 64)));
            Write(RenderSeasonFile.FileName, RenderSeasonFile.Table(seasons, new string('b', 64)));
            if (corrupt) File.AppendAllText(Path.Combine(root, RenderStaticFile.FileName), "bad");
            var result = RenderStaticAdmission.Load(root, manifest, RenderMetadata.Empty, out bool hasStatics,
                out bool hasSeasons, out string reason);
            Assert.Equal(!corrupt, hasStatics);
            Assert.True(hasSeasons);
            Assert.Equal(corrupt, reason != null);
            Assert.Equal(!corrupt, result.Statics.Find(42, RenderContext.World).Has(StaticVisualFields.LightEnabled));
            Assert.True(result.ResolveSeason(GraphicKind.Static, 42, 3).HasReplacement);
            Assert.Equal((ushort)0, result.ResolveSeason(GraphicKind.Static, 42, 3).Replacement);

            void Write(string path, RenderMetadataTable table)
            {
                byte[] bytes = RenderMetadataFile.Encode(table);
                File.WriteAllBytes(Path.Combine(root, path), bytes);
                string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                manifest.Files.Add(new() { Path = path, Size = bytes.Length, Sha256 = hash });
                manifest.RenderMetadata.Add(new() { Path = path, Sha256 = hash, SourceSetSha256 = table.SourceSetSha256,
                    Schema = 1, Policy = 1, Dependencies = [] });
            }
        }
        finally { Directory.Delete(root, true); }
    }
}
