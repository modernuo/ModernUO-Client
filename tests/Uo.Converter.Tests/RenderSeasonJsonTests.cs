using System;
using System.Collections.Generic;
using System.IO;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public class RenderSeasonJsonTests
{
    [Fact]
    public void Duplicate_keys_and_length_caps_are_rejected()
    {
        Assert.Throws<InvalidDataException>(()=>RenderSeasonJson.Parse("""{"renderMetadata":1,"kind":"seasons","records":[]}"""+new string(' ',RenderMetadataFile.MaxBytes)));
        Assert.Throws<InvalidDataException>(()=>RenderSeasonJson.Parse("""{"renderMetadata":1,"kind":"seasons","records":[{"kind":"land","graphic":0,"season":0},{"kind":"land","graphic":0,"season":0}]}"""));
    }

    [Fact]
    public void Every_graphic_in_both_namespaces_and_five_seasons_matches_frozen_defaults()
    {
        var expected = new Dictionary<(GraphicKind,byte,ushort),ushort>();
        foreach (string line in FrozenStaticLists.Seasons.Split('\n'))
        {
            var s=line.Trim().Split(',');
            byte season=(byte)Array.IndexOf(new[]{"spring","summer","fall","winter","desolation"},s[0]);
            ushort Id(string x) => x.StartsWith("0x") ? Convert.ToUInt16(x[2..],16) : ushort.Parse(x);
            expected[(s[1]=="static" ? GraphicKind.Static : GraphicKind.Land,season,Id(s[2]))]=Id(s[3]);
        }
        // corrected since: two spring flowers, and three winter graphics that blocked unlike the map's
        expected[(GraphicKind.Static,0,0x0CAE)]=expected[(GraphicKind.Static,0,0x0CB5)]=0x0C4A;
        foreach (var (season,graphic) in new (byte,ushort)[]{(0,0x0C4A),(3,0x0CE9),(3,0x0C99),(3,0x0CAC)}) Assert.True(expected.Remove((GraphicKind.Static,season,graphic)));
        // and the winter land that did
        foreach (var (graphic,replacement) in SeasonDefaults.ReplacedWinterLand) { Assert.True(expected.Remove((GraphicKind.Land,3,graphic),out ushort was)); Assert.Equal(replacement,was); }
        var seed=RenderSeasonSeed.Seasons();
        var compiled=RenderSeasonFile.Read(RenderSeasonJson.Parse(RenderSeasonJson.Export(seed)));
        foreach (GraphicKind kind in new[]{GraphicKind.Land,GraphicKind.Static})
        for (byte season=0;season<5;season++)
        for (int g=0;g<=(kind==GraphicKind.Land ? 0x3FFF : 0xFFFF);g++)
        {
            var f=compiled.Find(kind,(ushort)g,season);
            expected.TryGetValue((kind,season,(ushort)g),out ushort replace);
            Assert.Equal(replace!=0,f.HasReplacement);
            Assert.Equal(replace,f.Replacement);
            Assert.False(f.HasVisible); // legacy foliage visibility depends on canonical flags/movability
        }
    }

    [Fact]
    public void Explicit_zero_visibility_and_clear_are_distinct_from_absence()
    {
        var t=RenderSeasonJson.Parse("""{"renderMetadata":1,"kind":"seasons","records":[{"kind":"static","graphic":0,"season":3,"replacement":0,"visible":false},{"kind":"land","graphic":0,"season":3,"replacement":12}]}""");
        var rows=RenderSeasonFile.Read(t);
        Assert.True(rows.Find(GraphicKind.Static,0,3).HasReplacement);
        Assert.True(rows.Find(GraphicKind.Static,0,3).HasVisible);
        Assert.False(rows.Find(GraphicKind.Static,0,3).Visible);
        Assert.Equal(12,rows.Find(GraphicKind.Land,0,3).Replacement);
        Assert.Equal(RenderMetadataFile.Encode(t),RenderMetadataFile.Encode(RenderSeasonJson.Parse(RenderSeasonJson.Export(rows))));
        var cleared=RenderSeasonFile.Read(RenderSeasonJson.Parse("""{"renderMetadata":1,"kind":"seasons","records":[{"kind":"static","graphic":0,"season":3,"clear":["replacement"]}]}""",rows));
        Assert.False(cleared.Find(GraphicKind.Static,0,3).HasReplacement);
        Assert.True(cleared.Find(GraphicKind.Static,0,3).HasVisible);
    }

    [Theory]
    [InlineData("{\"kind\":\"land\",\"graphic\":16384,\"season\":0}")]
    [InlineData("{\"kind\":\"land\",\"graphic\":0,\"season\":0,\"replacement\":16384}")]
    [InlineData("{\"kind\":\"item\",\"graphic\":0,\"season\":0}")]
    [InlineData("{\"kind\":\"static\",\"graphic\":0,\"season\":5}")]
    [InlineData("{\"kind\":\"static\",\"graphic\":0,\"season\":0,\"replacement\":null}")]
    public void Invalid_season_keys_and_values_are_rejected(string row) => Assert.Throws<InvalidDataException>(()=>RenderSeasonJson.Parse("{\"renderMetadata\":1,\"kind\":\"seasons\",\"records\":["+row+"]}"));
}
