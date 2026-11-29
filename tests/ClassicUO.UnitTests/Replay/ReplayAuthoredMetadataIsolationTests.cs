#if CUO_DEVTOOLS
using System;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using ClassicUO.Game.Map;
using ClassicUO.Replay;
using Uo.Pack;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed partial class ReplayOfflineHostTests
{
    internal static void ExerciseAuthoredGroupFacts()
    {
        var template = new RenderGroupTemplate(1, new[] { new RenderGroupMember(1, 0, 0, 0, RenderGroupRole.Component, 0) });
        var catalog = new RenderGroupCatalog(new[] { template });
        var land = new LandCell[64];
        var statics = new[] { new StaticCell { Graphic = 1, X = 4, Y = 0 } };
        byte[] digest = new byte[32];
        RenderPlacementSource.WriteHash(land, statics, digest);
        string hash = Convert.ToHexStringLower(digest);
        var key = new PlacementKey(0, 100, 120, 0, 1, 0);
        var placements = new RenderPlacementSet(0, catalog, new[] { new RenderPlacementRecord(key, 1, 1, 0, hash) });
        var index = new RenderGroupIndex(catalog, placements, true, _ => hash);
        Assert.True(index.Admitted);
        Assert.True(index.ReferencesBlock(key.Block));
        var empty = RenderGroupIndex.LoadValidated(string.Empty, 64, true, (_, _) => false, out string reason);
        Assert.False(empty.Admitted);
        Assert.Contains("unsupported facet", reason);
    }

    [Fact]
    public void AuthoredMetadataDiagnosticsAreIsolated() => ReplayCpuProbe.Run(typeof(ReplayOfflineHostTests), nameof(ProbeAuthoredMetadataDiagnostics),
        ("CUO_RENDER_GROUP_CHECK", "1"), ("CUO_RENDER_PLACEMENT_CHECK", "1"), ("CUO_RENDER_ROOF_CHECK", "1"));

    public static void ProbeAuthoredMetadataDiagnostics()
    {
        using var fixture = new ReplayOfflineHostTests();
        var owners = new[]
        {
            typeof(ClassicUO.RenderDiagnostics.RenderGroupIndexCheck),
            typeof(ClassicUO.RenderDiagnostics.RenderPlacementPatchCheck),
            typeof(ClassicUO.Rendering.Diagnostics.RenderRoofMetadataCheck)
        };
        var counters = owners.Select(t => t.GetField("_checks", BindingFlags.Static | BindingFlags.NonPublic)).ToArray();
        var fields = owners.SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.NonPublic))
            .Where(f => !f.IsInitOnly && !f.IsLiteral).ToArray();
        foreach (bool fault in new[] { false, true })
        {
            foreach (var field in fields) field.SetValue(null, 101L);
            try
            {
                using var models = new ReplayStaticModels(new ReplayRngStream(1, "primary", "xoshiro256**", 1, 0, 1, 2, 3, 4));
                foreach (var field in fields) Assert.Equal(0L, field.GetValue(null));
                var groups = new RenderGroupIndex(RenderGroupCatalog.Empty, new RenderPlacementSet(0, RenderGroupCatalog.Empty, []), false, _ => null);
                groups.TryResolve(new PlacementKey(0, 100, 120, 0, 1, 0), out _);
                var session = RenderGroupSession.For(new object(), new object());
                var patches = new RenderPlacementPatchIndex(RenderMetadata.Empty, RenderPlacementPatchSet.Empty, false, _ => default, session);
                patches.Find(new PlacementKey(0, 100, 120, 0, 1, 0));
                ClassicUO.Game.Scenes.RenderRoofFacts.IsRoof(null, false);
                foreach (var field in counters) Assert.True((long)field.GetValue(null) > 0, "Enabled checker did not count: " + field.DeclaringType.FullName);
                if (fault) throw new ApplicationException("replay fault");
            }
            catch (ApplicationException) when (fault) { }
            foreach (var field in fields) Assert.Equal(101L, field.GetValue(null));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlacementHashScratchPreservesPendingLiveBytes(bool fault)
    {
        var field = typeof(RenderPlacementSource).GetField("_hasher", BindingFlags.Static | BindingFlags.NonPublic);
        object previous = field.GetValue(null);
        using var live = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] prefix = { 1, 2, 3, 4 };
        live.AppendData(prefix);
        field.SetValue(null, live);
        IncrementalHash replay = null;
        try
        {
            try
            {
                using var models = new ReplayStaticModels(new ReplayRngStream(1, "primary", "xoshiro256**", 1, 0, 1, 2, 3, 4));
                Assert.Null(field.GetValue(null));
                byte[] digest = new byte[32];
                RenderPlacementSource.WriteHash(new LandCell[64], Array.Empty<StaticCell>(), digest);
                // Version + 64 canonical zero land cells + zero static count.
                byte[] canonical = new byte[200]; canonical[0] = 1;
                Assert.Equal(SHA256.HashData(canonical), digest);
                replay = (IncrementalHash)field.GetValue(null);
                Assert.NotSame(live, replay);
                if (fault) throw new ApplicationException("replay fault");
            }
            catch (ApplicationException) when (fault) { }
            Assert.Same(live, field.GetValue(null));
            Assert.Equal(SHA256.HashData(prefix), live.GetHashAndReset());
            Assert.NotNull(replay);
            Assert.Throws<ObjectDisposedException>(() => replay.AppendData(prefix));
        }
        finally { field.SetValue(null, previous); }
    }
}
#endif
