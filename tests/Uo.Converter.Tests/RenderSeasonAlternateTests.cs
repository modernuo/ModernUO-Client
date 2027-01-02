using System;
using System.IO;
using System.Linq;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

/// <summary>The alternate season art: the seed rows, the schema 2 rows and what an install keeps of them.</summary>
public class RenderSeasonAlternateTests
{
    private const byte Spring = 0, Summer = 1, Fall = 2, Winter = 3, Desolation = 4;

    // cases of ClassicUO's NewLegacySeasonTests and SeasonalGraphicsTests, by tr1age; 0: no row
    [Theory]
    [InlineData(Spring, 0x0C9E, 0xA676)]
    [InlineData(Summer, 0x0C9E, 0)]
    [InlineData(Fall, 0x0C9E, 0xA65C)]
    [InlineData(Fall, 0x0CE9, 0x0CE9)]
    [InlineData(Fall, 0x0CEA, 0x0CEA)]
    [InlineData(Fall, 0x0D3F, 0)]
    [InlineData(Fall, 0x0CDB, 0xA660)]
    [InlineData(Winter, 0x0C9E, 0xA669)]
    [InlineData(Winter, 0x0CD7, 0xA604)]
    [InlineData(Winter, 0x0CD9, 0xA605)]
    [InlineData(Winter, 0x0CE9, 0x1777)]
    [InlineData(Winter, 0x12B5, 0xA6F3)]
    [InlineData(Winter, 0x12B6, 0xA6F4)]
    [InlineData(Winter, 0x12BD, 0xA6FB)]
    [InlineData(Winter, 0x0D2F, 0x0001)]
    [InlineData(Desolation, 0x0C9E, 0)]
    public void Seed_has_the_new_legacy_art(byte season, int graphic, int expected)
    {
        var facts = RenderSeasonSeed.Seasons().Find(GraphicKind.Static, (ushort)graphic, season);
        Assert.Equal(expected != 0, facts.HasAlternateReplacement);
        Assert.Equal(expected, facts.AlternateReplacement);
    }

    [Theory]
    [InlineData(0x0CD7, true)]
    [InlineData(0x0CD9, true)]
    [InlineData(0xA604, true)]
    [InlineData(0xA605, true)]
    [InlineData(0x30A5, false)]
    [InlineData(0x30A6, true)]
    [InlineData(0x30AE, true)]
    [InlineData(0x30AF, false)]
    [InlineData(0x0CDB, false)]
    public void Only_evergreens_keep_their_foliage_in_winter(int graphic, bool evergreen)
    {
        var seed = RenderSeasonSeed.Seasons();
        Assert.Equal(evergreen, seed.Find(GraphicKind.Static, (ushort)graphic, Winter).AlternateVisible);
        Assert.False(seed.Find(GraphicKind.Static, (ushort)graphic, Winter).HasVisible);
        Assert.False(seed.Find(GraphicKind.Static, (ushort)graphic, Desolation).HasAlternateVisible);
    }

    [Fact]
    public void Seed_has_167_replacements_and_13_evergreens()
    {
        var rows = RenderSeasonSeed.Seasons().Rows.ToArray();
        Assert.Equal(167, rows.Count(r => r.Facts.HasAlternateReplacement));
        Assert.Equal(13, rows.Count(r => r.Facts.HasAlternateVisible));
        Assert.DoesNotContain(rows, r => r.Facts.HasAlternate && r.Kind != GraphicKind.Static);
    }

    [Fact]
    public void Schema_2_only_with_alternate_fields_and_round_trips()
    {
        RenderSeasonRecord plain = new(GraphicKind.Static, 1, Winter, new(SeasonVisualFields.Replacement, 2, false));
        Assert.Equal(1, RenderSeasonFile.Table(new([plain]), new string('a', 64)).Schema);

        RenderSeasonRecord[] rows = [plain,
            new(GraphicKind.Static, 2, Winter, new(SeasonVisualFields.AlternateReplacement, 0, false, 0, false)),
            new(GraphicKind.Static, 3, Winter, new(SeasonVisualFields.AlternateVisible, 0, false, 0, true)),
            new(GraphicKind.Static, 4, Winter, new((SeasonVisualFields)15, 5, true, 0xFFFF, false))];
        var table = RenderSeasonFile.Table(new(rows), new string('a', 64));
        Assert.Equal(2, table.Schema);
        Assert.Equal(12 * rows.Length, table.Rows.Length);
        var read = RenderSeasonFile.Read(RenderSeasonFile.Decode(RenderMetadataFile.Encode(table)));
        Assert.Equal(rows, read.Rows.ToArray());
        Assert.True(read.HasAlternates);
    }

    [Theory]
    [InlineData(1, 4, 4)]   // schema 1 with an alternate field
    [InlineData(1, 8, 1)]
    [InlineData(2, 10, 2)]  // not a boolean
    [InlineData(2, 11, 1)]  // the reserved byte
    [InlineData(2, 4, 16)]  // an unknown field
    public void Bad_rows_are_rejected(int schema, int at, byte value)
    {
        var table = RenderSeasonFile.Table(new([new(GraphicKind.Static, 1, Winter, new(SeasonVisualFields.AlternateReplacement, 0, false))]), new string('a', 64));
        byte[] row = table.Rows.ToArray();
        if (schema == 1) row[4] = 1;
        row[at] = value;
        Assert.Throws<InvalidDataException>(() => RenderSeasonFile.Read(new(table.Family, (ushort)schema, table.Stride, table.SourceSetSha256, row, [])));
    }

    [Fact]
    public void Unused_alternate_values_are_rejected()
    {
        Assert.Throws<InvalidDataException>(() => new RenderSeasonTable([new(GraphicKind.Static, 1, 0, new(SeasonVisualFields.Visible, 0, true, 5))]));
        Assert.Throws<InvalidDataException>(() => new RenderSeasonTable([new(GraphicKind.Static, 1, 0, new(SeasonVisualFields.Visible, 0, true, 0, true))]));
        Assert.Throws<InvalidDataException>(() => new RenderSeasonTable([new(GraphicKind.Land, 1, 0, new(SeasonVisualFields.AlternateReplacement, 0, false, 0x4000))]));
    }

    [Fact]
    public void Json_changes_and_clears_alternate_fields()
    {
        var table = RenderSeasonFile.Read(RenderSeasonJson.Parse("""
            {"renderMetadata":1,"kind":"seasons","records":[
            {"kind":"static","graphic":"0x0C9E","season":2,"alternateReplacement":"0x0C9F","alternateVisible":false},
            {"kind":"static","graphic":"0x0CD7","season":3,"clear":["alternateReplacement","alternateVisible"]}]}
            """, RenderSeasonSeed.Seasons()));
        var ohii = table.Find(GraphicKind.Static, 0x0C9E, Fall);
        Assert.Equal((0x0D3F, 0x0C9F, true, false), (ohii.Replacement, ohii.AlternateReplacement, ohii.HasAlternateVisible, ohii.AlternateVisible));
        Assert.Equal(default, table.Find(GraphicKind.Static, 0x0CD7, Winter));
        Assert.Equal(table.Rows.ToArray(), RenderSeasonFile.Read(RenderSeasonJson.Parse(RenderSeasonJson.Export(table))).Rows.ToArray());
    }

    [Fact]
    public void Art_that_is_missing_or_changes_what_blocks_is_left_out()
    {
        const SeasonVisualFields both = SeasonVisualFields.Replacement | SeasonVisualFields.AlternateReplacement;
        static RenderSeasonRecord Row(ushort g, SeasonVisualFacts f) => new(GraphicKind.Static, g, Fall, f);
        // graphics from 100 on block; 90 and 190 have no art
        var admitted = RenderSeasonAdmit.Admit(new([
                Row(100, new(both, 110, false, 120)),
                Row(101, new(both, 110, false, 20)),                            // would not block
                Row(102, new(SeasonVisualFields.AlternateReplacement, 0, false, 190)), // no art
                Row(103, new(both, 10, false, 190)),                            // no art, and the stock one would not block
                Row(104, new(both, 10, false, 10)),                             // the stock one
                Row(5, new(both, 90, false, 5)),                                // the map's own
                Row(6, new(SeasonVisualFields.AlternateReplacement | SeasonVisualFields.AlternateVisible, 0, false, 190, true))]),
            (_, g) => g is not (90 or 190), (_, g) => g >= 100, out var counts);

        Assert.Equal(new AlternateCounts(3, 3, 1), counts);
        SeasonVisualFacts Of(ushort g) => admitted.Find(GraphicKind.Static, g, Fall);
        Assert.Equal(120, Of(100).AlternateReplacement);
        Assert.Equal(new(SeasonVisualFields.Replacement, 110, false), Of(101));
        Assert.Equal(default, Of(102));
        Assert.Equal(103, Of(103).AlternateReplacement);
        Assert.Equal(10, Of(104).AlternateReplacement);
        Assert.Equal(5, Of(5).AlternateReplacement);
        Assert.Equal(new(SeasonVisualFields.AlternateVisible, 0, false, 0, true), Of(6));
    }

    [Fact]
    public void A_pack_is_judged_by_its_own_art_and_tile_data()
    {
        string root = Directory.CreateTempSubdirectory("cuo-season-alternates-").FullName;
        try
        {
            var seed = RenderSemanticConvert.Prepare("render-seasons", null);
            Assert.Equal(1, RenderSeasonAdmit.AdmitForPack(seed, root, out string report).Schema);
            Assert.Contains("no art or no tile data", report);

            Directory.CreateDirectory(Path.Combine(root, "art"));
            var art = new SpriteEntry[PackConst.StaticSpriteBase + 0x10000];
            art[PackConst.StaticSpriteBase + 0xA65C] = SpriteEntry.Absent;
            SpriteTable.Write(Path.Combine(root, "art", "sprites.bin"), art);
            var statics = new StaticTileInfo[PackConst.StaticTileCount];
            statics[0x0C9E].Flags = statics[0xA676].Flags = statics[0xA669].Flags = 0x40;
            statics[0xA681].Flags = 0x40;
            TileDataFile.Write(Path.Combine(root, TableConst.TileDataFile), new LandTileInfo[PackConst.LandTileCount], statics, []);

            var table = RenderSeasonAdmit.AdmitForPack(seed, root, out report);
            Assert.StartsWith("165 alternate season graphics; left out: 1 without art in this install, 1 that", report);
            var seasons = RenderSeasonFile.Read(table);
            Assert.Equal(0x0C9E, seasons.Find(GraphicKind.Static, 0x0C9E, Fall).AlternateReplacement); // the tree, not brambles
            Assert.False(seasons.Find(GraphicKind.Static, 0x0C84, Spring).HasAlternateReplacement);

            RenderSemanticConvert.Build(root, [table]);
            RenderSemanticConvert.Verify(root, RenderMetadataFamily.Seasons, RenderSeasonAdmit.AdmitForPack(seed, root, out _));
            Assert.Equal(2, ManifestFileIo.Read(Path.Combine(root, "manifest.json")).RenderMetadata!.Single().Schema);
        }
        finally { Directory.Delete(root, true); }
    }
}
