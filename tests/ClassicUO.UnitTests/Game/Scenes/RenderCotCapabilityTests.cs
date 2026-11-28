#if CUO_DEVTOOLS
// Regression probes ported from the T12 review.
using System;
using System.Reflection;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.UnitTests.TestSupport;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Map;
using ClassicUO.Game.Scenes;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection("SpanBuffersCollection")]
public sealed class RenderCotCapabilityTests
{
    [Fact]
    public void Reused_Static_Records_The_New_Creation_Tile_Independently()
    {
        using var session = new RenderStaticIntegrationTests.Session(true);
        session.Metadata(new RenderMetadata([], [new(42, RenderContext.World,
            new() { Fields = StaticVisualFields.CotExtent, CotExtent = new(-3, 30) })], []));
        var data = session.Seam.Game.UO.FileManager.TileData.StaticData;
        data[42].Height = 1;
        var world = new World();
        var source = Static.Create(world, 42, 0, 0);
        source.Z = 20;
        Assert.False(ClassicUO.Rendering.Diagnostics.RenderRoofMetadataCheck.ReferenceTransparent(source, 5));
        data[42].Height = 20;
        Assert.Same(source, Static.Create(world, 42, 0, 0, source));
        source.Z = 20;
        typeof(Static).GetField("_canBeTransparent", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(source, 0);
        Assert.False(source.TransparentTest(5));
        Assert.True(ClassicUO.Rendering.Diagnostics.RenderRoofMetadataCheck.ReferenceTransparent(source, 5));
    }

    public static IEnumerable<object[]> Seasons()
    {
        foreach (bool enabled in new[] { false, true })
        foreach (bool groups in new[] { false, true })
        foreach (bool multi in new[] { false, true })
        foreach (bool startsInFall in new[] { false, true })
        // no row, authored replacement, visibility-only row, seasons family not admitted
        for (int mode = 0; mode < 4; mode++)
        // extent, eligibility, exemption, clear
        for (int cot = 0; cot < 4; cot++)
            yield return new object[] { enabled, groups, multi, startsInFall, mode, cot };
    }

    [Theory]
    [MemberData(nameof(Seasons))]
    public void ReferenceRetainsCanonicalSeasonCapability(bool enabled, bool groups, bool multi,
        bool startsInFall, int mode, int cot)
    {
        using var session = new RenderStaticIntegrationTests.Session(enabled);
        Settings.GlobalSettings.RenderGroupMetadata = groups;
        Season initial = startsInFall ? Season.Fall : Season.Summer;
        Season current = startsInFall ? Season.Summer : Season.Fall;
        var facts = cot switch
        {
            0 => new StaticVisualFacts { Fields = StaticVisualFields.CotExtent, CotExtent = new(-3, 30) },
            1 => new StaticVisualFacts { Fields = StaticVisualFields.Cot, Cot = CotOverride.Eligible },
            2 => new StaticVisualFacts { Fields = StaticVisualFields.Cot, Cot = CotOverride.Exempt },
            _ => new StaticVisualFacts { ClearFields = StaticVisualFields.CotExtent }
        };
        RenderSeasonRecord[] seasons = mode == 0 ? [] :
            [new(GraphicKind.Static, 0x0C84, (byte)current,
                mode == 2 ? new(SeasonVisualFields.Visible, 0, true)
                    : new(SeasonVisualFields.Replacement, startsInFall ? (ushort)0x0C84 : (ushort)0x1B22, false))];
        session.Metadata(new RenderMetadata([], [new(0x0C84, RenderContext.World, facts)], seasons));
        if (mode == 3)
            typeof(PackAssets).GetField("<RenderSeasonsPresent>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(session.Seam.Game.UO.FileManager.Pack, false);
        var data = session.Seam.Game.UO.FileManager.TileData.StaticData;
        data[0x0C84].Height = 20; data[0x0C84].Flags = 0;
        data[0x1B22].Height = 1; data[0x1B22].Flags = 0;
        var world = new World();
        typeof(World).GetProperty(nameof(World.Season)).SetValue(world, initial);
        GameObject source = multi ? Multi.Create(world, 0x0C84) : Static.Create(world, 0x0C84, 0, 0);
        source.Z = 20;
        Assert.Equal(startsInFall ? 0x1B22 : 0x0C84, source.Graphic);
        typeof(World).GetProperty(nameof(World.Season)).SetValue(world, current);
        source.UpdateGraphicBySeason();
        Assert.Equal(startsInFall ? 0x0C84 : 0x1B22, source.Graphic);
        bool authoredReplacement = enabled && mode == 1;
        bool capability = authoredReplacement ? startsInFall : !startsInFall;
        bool expected = capability && !(enabled && cot == 2);
        Assert.Equal(expected, source.TransparentTest(5));
        Assert.Equal(expected, ClassicUO.Rendering.Diagnostics.RenderRoofMetadataCheck.ReferenceTransparent(source, 5));
        if (enabled && cot is 0 or 1 && !authoredReplacement)
        {
            source.GetType().GetField("_canBeTransparent", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(source, capability ? 0 : 1);
            Assert.Equal(!expected, source.TransparentTest(5));
            Assert.Equal(expected, ClassicUO.Rendering.Diagnostics.RenderRoofMetadataCheck.ReferenceTransparent(source, 5));
        }
        AllocationAssert.Zero(() => ClassicUO.Rendering.Diagnostics.RenderRoofMetadataCheck.ReferenceTransparent(source, 5));
    }
}
#endif
