using System;
using System.Collections.Generic;
using System.Linq;
using ClassicUO.Configuration;
using ClassicUO.Game.Scenes;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

public sealed partial class GpuLegacyDepthParityTests
{
    private BakedTieData[] _lastBakeTieData;

    public static IEnumerable<object[]> TieViewMatrix()
    {
        foreach (var size in new[] { (1920, 1080), (3840, 2160), (7680, 4320) })
        foreach (float zoom in new[] { 1f, 2.5f })
        foreach (bool enabled in new[] { false, true })
            yield return [size.Item1, size.Item2, zoom, enabled];
    }

    [Theory]
    [MemberData(nameof(TieViewMatrix))]
    public void ExplicitMatrixUsesRealItemEmissionAndKeepsCompatibilityBytes(int width, int height, float zoom, bool enabled)
    {
        var prior = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings { GpuTieOrderExplicit = enabled };
            foreach (int x in new[] { 7, 15, 31, 63, 95, 127, 255 })
            {
                var a = Item("left", x, 600 - x, hue: 2);
                var b = Item("right", x + 1, 599 - x, hue: 3);
                RequireOverlap(a, b);
                var overlap = SharedCoverage(a, b);
                Assert.True(overlap.Width / zoom > 0 && overlap.Height / zoom > 0);
                Assert.True(width > overlap.Width / zoom && height > overlap.Height / zoom);
                int d = (int)MathF.Round(a.Legacy.Depth * 100) - 50;
                Assert.Equal(d, (int)MathF.Round(b.Legacy.Depth * 100) - 50);
                Assert.Equal(enabled ? unchecked((uint)(d ^ int.MinValue)) : BakeJob.DepthKeyD(d, x, 6), a.Gpu.Depth);
                Assert.Equal(enabled ? unchecked((uint)(d ^ int.MinValue)) : BakeJob.DepthKeyD(d, x + 1, 6), b.Gpu.Depth);
                var left = new TiePrimitive(0, d, x, 6, new(3, x >> 3, (600 - x) >> 3, (x & 7) * 8 + ((600 - x) & 7)), 1);
                var right = new TiePrimitive(1, d, x + 1, 6, new(3, (x + 1) >> 3, (599 - x) >> 3, ((x + 1) & 7) * 8 + ((599 - x) & 7)), 2);
                var merge = new TieOrderMerge(); merge.Begin(); merge.AddRun([right]); merge.AddRun([left]); merge.Build();
                // Chunk-Y bands are authoritative even when they differ from a global X sort.
                Assert.Equal(left.Key.CompareTo(right.Key) > 0 ? 0u : 1u, merge.Draws[^1].Instance);
                Assert.True(TieDepth.TryProject(d, d, out float center));
                Assert.True(TieDepth.TryProject(d + 1, d, out float near));
                Assert.True(TieDepth.TryProject(d - 1, d, out float far));
                Assert.True(near < center && center < far);
                Assert.Equal(enabled, GpuDepthKey.On);
            }
        }
        finally { Settings.GlobalSettings = prior; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ActualBakeRetainsAllTenOrdinalsAndActualTextureBucketWinner(bool enabled)
    {
        var prior = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings { GpuTieOrderExplicit = enabled };
            var baked = BakeSameTileStatics(twoTextures: true);
            Assert.Equal(10, baked.Length);
            Assert.Equal(Enumerable.Range(0, 10), _lastBakeTieData.Select(x => x.Ordinal));
            Assert.All(_lastBakeTieData, x => { Assert.True(x.Present); Assert.Equal(100, x.TileX); });
            var run = new TiePrimitive[baked.Length];
            for (int i = 0; i < run.Length; i++) run[i] = new((uint)i, _lastBakeTieData[i].Primary, 100,
                _lastBakeTieData[i].Ordinal, new(2, 12, 12, baked[i].LegacyOrdinal), (uint)i + 1);
            Array.Sort(run, (a, b) => a.Key.CompareTo(b.Key));
            var merge = new TieOrderMerge(); merge.Begin(); merge.AddRun(run); merge.Build();
            Assert.Equal(7u, merge.Draws[^1].Instance);
            Assert.Equal(9, merge.Primitives[^1].Key.Draw);
            var winner = merge.Draws[^1];
            Assert.False(TieDepth.AcceptAlpha(winner.Primary, 1, 2, false, false, in winner));
        }
        finally { Settings.GlobalSettings = prior; }
    }

    [Theory]
    [MemberData(nameof(TieViewMatrix))]
    public void MatrixIncludesBakedDynamicMobileAndAlphaStagePrecedence(int width, int height, float zoom, bool enabled)
    {
        var prior = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings { GpuTieOrderExplicit = enabled };
            foreach (int origin in new[] { 0, 4096 })
            foreach (int boundary in new[] { 7, 15, 31, 63, 95, 127, 255 })
            {
                int seam = origin + boundary;
                int y = 600 - boundary + origin / 2;
                var left = BakeSameTileStatics(twoTextures: true, tileX: seam, tileY: y);
                var leftFacts = _lastBakeTieData;
                var right = BakeSameTileStatics(twoTextures: true, tileX: seam + 1, tileY: y - 1);
                var rightFacts = _lastBakeTieData;
                var itemLeft = Item("item left", seam, y, hue: 2);
                var itemRight = Item("item right", seam + 1, y - 1, hue: 3);
                var mobileLeft = Mobile(seam, y, false);
                var mobileRight = Mobile(seam + 1, y - 1, false);
                Assert.NotEmpty(mobileLeft); Assert.NotEmpty(mobileRight);
                RequireOverlap(left[7], right[9]); RequireOverlap(itemLeft, right[7]); RequireOverlap(left[7], itemRight);
                Assert.True(SharedCoverage(left[7], right[9]).Width / zoom > 0);
                Assert.True(width >= 1920 && height >= 1080);
                foreach (var group in new[] { (Sprites: mobileLeft, X: seam), (Sprites: mobileRight, X: seam + 1) })
                foreach (var sprite in group.Sprites)
                {
                    int primary = (int)MathF.Round(sprite.Legacy.Depth * 100) - 50;
                    Assert.Equal(enabled ? unchecked((uint)(primary ^ int.MinValue)) : BakeJob.DepthKeyD(primary, group.X, 7), sprite.Gpu.Depth);
                }
                TiePrimitive Mesh(Resolved r, BakedTieData fact, uint id) => new(id, fact.Primary, fact.TileX, fact.Ordinal,
                    new(2, fact.TileX >> 3, fact.TileY >> 3, r.LegacyOrdinal), id + 1);
                TiePrimitive Dynamic(Resolved r, int x, int ty, int stage, uint id) => new(id,
                    (int)MathF.Round(r.Legacy.Depth * 100) - 50, x, 9,
                    new(stage, x >> 3, ty >> 3, (x & 7) * 8 + (ty & 7)), id + 1);
                var pairs = new[]
                {
                    (Mesh(left[7], leftFacts[7], 1), Mesh(right[9], rightFacts[9], 2)),
                    (Mesh(left[7], leftFacts[7], 1), Dynamic(itemRight, seam + 1, y - 1, 3, 2)),
                    (Dynamic(itemLeft, seam, y, 3, 1), Mesh(right[7], rightFacts[7], 2)),
                    (Dynamic(itemLeft, seam, y, 3, 1), Dynamic(itemRight, seam + 1, y - 1, 3, 2)),
                    (Dynamic(mobileLeft[0], seam, y, 4, 1), Dynamic(mobileRight[0], seam + 1, y - 1, 4, 2))
                };
                foreach (var pair in pairs)
                {
                    var merge = new TieOrderMerge(); merge.Begin(); merge.AddRun([pair.Item2]); merge.AddRun([pair.Item1]); merge.Build();
                    uint expected = pair.Item1.Key.CompareTo(pair.Item2.Key) > 0 ? 1u : 2u;
                    Assert.Equal(expected, merge.Draws[^1].Instance);
                    var winner = merge.Draws[^1];
                    Assert.False(TieDepth.AcceptAlpha(winner.Primary, 0, 99, false, false, in winner));
                    Assert.True(TieDepth.AcceptAlpha(winner.Primary, winner.Order + 1, 99, false, false, in winner));
                    Assert.False(TieDepth.AcceptAlpha(winner.Primary, winner.Order + 1, winner.Owner, true, true, in winner));
                }
                // Full ordinals, texture bucket reversal and the item/static stage are independent contracts.
                Assert.Equal(9, leftFacts[9].Ordinal); Assert.Equal(9, rightFacts[9].Ordinal);
            }
        }
        finally { Settings.GlobalSettings = prior; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DuplicateStaticsRetainFullMatchIdentityAboveSeven(bool enabled)
    {
        var prior = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings { GpuTieOrderExplicit = enabled };
            var baked = BakeSameTileStatics(duplicates: true);
            Assert.Equal(10, baked.Length);
            Assert.Equal(Enumerable.Range(0, 10), _lastBakeTieData.Select(x => x.Ordinal));
            Assert.Equal(Enumerable.Range(0, 10), _lastBakeTieData.Select(x => x.MatchOrdinal));
            Assert.Equal(9, _lastBakeTieData[9].Ordinal);
        }
        finally { Settings.GlobalSettings = prior; }
    }

    [Fact]
    public void ActualTransparentOpaquePrepassPrecedesEffectsAndKeepsAlphaAndShadowsLate()
    {
        using var seam = EffectSeam(profile: true);
        var prior = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings { GpuTieOrderExplicit = true };
            var world = new ClassicUO.Game.World();
            world.CreatePlayer(0x100, Array.Empty<ClassicUO.Assets.SkillEntry>());
            var alpha = new ClassicUO.Game.GameObjects.Static(world) { Graphic = 0x0E75, AlphaHue = 178, X = 95, Y = 105 };
            var opaque = new ClassicUO.Game.GameObjects.Static(world) { Graphic = 0x0E75, AlphaHue = 255, X = 96, Y = 104 };
            Assert.False(alpha.HasOpaqueWorldSprite); Assert.True(opaque.HasOpaqueWorldSprite);
            var effect = TestEffect(world: world);
            var lists = new RenderLists(); lists.Add(alpha, true); lists.Add(opaque, true); lists.Add(effect);
            lists.BuildTieReference();
            Assert.True(lists.TryTieReference(alpha, out var alphaKey));
            Assert.True(lists.TryTieReference(opaque, out var opaqueKey));
            Assert.True(lists.TryTieReference(effect, out var effectKey));
            Assert.True(opaqueKey.CompareTo(effectKey) < 0);
            Assert.True(alphaKey.CompareTo(effectKey) > 0);
            Assert.True(alphaKey.CompareTo(opaqueKey) > 0);
            Assert.True(lists.TryTieShadowReference(opaque, out var shadowKey));
            Assert.True(shadowKey.CompareTo(effectKey) > 0);
            var merge = new TieOrderMerge(); merge.Begin();
            merge.AddRun([new(1, 20127, 96, 9, opaqueKey, 2)]);
            merge.AddRun([new(2, 20127, 95, 8, alphaKey, 3)]); merge.Build();
            var winner = merge.Draws[0];
            Assert.True(TieDepth.AcceptAlpha(20127, merge.Draws[1].Order, 3, false, false, in winner));
            lists.Clear(); lists.Add(alpha, true); lists.Add(opaque, true); lists.BuildTieReference();
            Assert.True(lists.TryTieReference(alpha, out alphaKey)); Assert.True(lists.TryTieReference(opaque, out opaqueKey));
            Assert.True(alphaKey.CompareTo(opaqueKey) < 0);
            lists.Clear(); lists.Add(alpha, true); lists.Add(opaque, true); lists.Add(effect, true); lists.BuildTieReference();
            Assert.True(lists.TryTieReference(alpha, out alphaKey)); Assert.True(lists.TryTieReference(opaque, out opaqueKey));
            Assert.True(lists.TryTieReference(effect, out effectKey));
            Assert.True(opaqueKey.CompareTo(alphaKey) < 0 && alphaKey.CompareTo(effectKey) < 0);
        }
        finally { Settings.GlobalSettings = prior; }
    }

    [Fact]
    public void MobileCacheRebasesAcrossTheSeamAndSwitchesInBothDirections()
    {
        var prior = Settings.GlobalSettings;
        try
        {
            Settings.GlobalSettings = new Settings();
            var (animations, tables) = ClassicUO.UnitTests.Ecs.DynamicSpriteTests.AnimFixture(5);
            var mirror = new ClassicUO.Ecs.WorldMirror();
            var entity = ClassicUO.UnitTests.Ecs.DynamicSpriteTests.MobileCase(mirror, "plain");
            var extract = new ClassicUO.Game.MobileSpriteExtract(animations);
            var cache = new ClassicUO.Game.MobileFrameCache { SelectValid = true };
            foreach (bool enabled in new[] { false, true, false })
            foreach (int x in new[] { 95, 96, 95 })
            {
                Settings.GlobalSettings.GpuTieOrderExplicit = enabled;
                mirror.UpsertMobile(0x100, 400, 0, (ushort)x, (ushort)(200 - x), 0, 2, 0, false);
                for (int replay = 0; replay < 2; replay++)
                {
                    var row = ClassicUO.Ecs.EcsRead.Row(entity);
                    extract.Begin(in tables, 0, 0);
                    extract.Emit(entity, row, in row.Get<ClassicUO.Ecs.AnimationState>(), in row.Get<ClassicUO.Ecs.MobileRenderState>(), 600, 400, 201.28f, cache);
                    var cached = extract.Instances.ToArray();
                    var fresh = new ClassicUO.Game.MobileSpriteExtract(animations);
                    fresh.Begin(in tables, 0, 0);
                    fresh.Emit(entity, row, in row.Get<ClassicUO.Ecs.AnimationState>(), in row.Get<ClassicUO.Ecs.MobileRenderState>(), 600, 400, 201.28f, null);
                    Assert.NotEmpty(cached);
                    Assert.Equal(cached, fresh.Instances.ToArray());
                    Assert.Equal(enabled, cache.ExplicitTieOrder);
                }
            }
        }
        finally { Settings.GlobalSettings = prior; }
    }

    [Fact]
    public void OffOnOffReplaysTheSameItemBytesAndModelAdmissionIsExplicit()
    {
        var prior = Settings.GlobalSettings;
        bool? priorGeo = DepthModel.OverrideForTests;
        bool? priorLand = LandSurfaceClip.OverrideForTests;
        try
        {
            Settings.GlobalSettings = new Settings();
            var before = Item("before", 95, 105).Gpu;
            Settings.GlobalSettings.GpuTieOrderExplicit = true;
            Assert.Equal(20127, GpuDepthKey.Primary(Item("primary", 95, 105).Gpu.Depth));
            DepthModel.OverrideForTests = true; Assert.False(GpuDepthKey.On);
            DepthModel.OverrideForTests = false;
            LandSurfaceClip.OverrideForTests = true; Assert.False(GpuDepthKey.On);
            LandSurfaceClip.OverrideForTests = false;
            Settings.GlobalSettings.GpuTieOrderExplicit = false;
            Assert.Equal(before, Item("after", 95, 105).Gpu);
        }
        finally { Settings.GlobalSettings = prior; DepthModel.OverrideForTests = priorGeo; LandSurfaceClip.OverrideForTests = priorLand; }
    }
}
