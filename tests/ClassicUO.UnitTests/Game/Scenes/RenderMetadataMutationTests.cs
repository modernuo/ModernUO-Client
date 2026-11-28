using System.Buffers.Binary;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game.Data;
using Uo.Pack;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class RenderMetadataMutationTests
{
    public static IEnumerable<object[]> Families() => MetadataIntegrationPack.Paths.Keys.Select(f => new object[] { f });

    [Theory]
    [MemberData(nameof(Families))]
    public void A_corrupted_row_is_detected_even_when_inventory_hashes_are_refreshed(string family)
    {
        using var fixture = new MetadataIntegrationPack(3);
        var prior = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings { RenderMetadata = true, RenderGroupMetadata = true };
            Assert.Equal(Expected(family), Observe(fixture, family));
            byte[] bytes = RenderMetadataFile.Encode(fixture.Tables[family]);
            int row = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(28)));
            bytes[row] ^= 1;
            fixture.Write(family, bytes);
            fixture.Save();
            Assert.NotEqual(Expected(family), Observe(fixture, family));
        }
        finally { Settings.GlobalSettings = prior; }
    }

    private static int Expected(string family) => family switch
    {
        "items" => 201, "poses" or "profiles" => 2, "statics" => 1,
        "seasons" => 43, "groups" or "placements" => 7, "placement-patches" => 9, "clips" => 1,
        _ => throw new ArgumentOutOfRangeException(nameof(family))
    };

    private static int Observe(MetadataIntegrationPack fixture, string family)
    {
        using var pack = PackAssets.OpenForTests(fixture.Root);
        var metadata = pack.RenderMetadata;
        if (family == "items") return new RenderFactResolver(metadata, true).MountBody(42, 0);
        if (family is "poses" or "profiles") return metadata.ResolvePose(new(200, 0, 0, PoseKind.Live, 0)).Ground.X;
        if (family == "statics") return (int)metadata.ResolveStatic(42, 42, default).Facing;
        if (family == "seasons") return metadata.ResolveSeason(GraphicKind.Static, 42, 3).Replacement;
        if (family == "clips") return (int)metadata.ResolveClip(42, 42).Profile;
        var (groups, patches) = fixture.Indices(metadata, Settings.GlobalSettings);
        if (family == "placement-patches") return patches.Metadata.ResolveStatic(42, 43, fixture.Key).LightShape;
        var source = new object();
        groups.LoadBlock(fixture.Key.Block, fixture.BlockHash);
        groups.BindSourceObject(source, fixture.Key.Block, 0);
        return RenderGroupFactResolver.TryResolve(groups, source, out var binding) ? (int)binding.Template : 0;
    }
}
