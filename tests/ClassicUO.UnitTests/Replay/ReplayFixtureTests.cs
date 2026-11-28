// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using ClassicUO.Assets;
using ClassicUO.Replay;
using ClassicUO.UnitTests.TestSupport;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public class ReplayFixtureTests
{
    private static ReplayFixtureSpec Spec(string name, string effects = "opaque", bool reverse = false) =>
        ReplayFixtureBuilder.Describe(ReplaySceneManifest.M1Cases().Single(c =>
            c.Suite == "r01" && c.Scene == name && c.EffectList == effects), reverse);

    [Fact]
    public void EveryR01CaseAndEffectListPresent()
    {
        var cases = ReplaySceneManifest.M1Cases().Where(c => c.Suite == "r01").ToArray();
        Assert.Equal(34, cases.Length);
        foreach (var id in cases)
        {
            var spec = ReplayFixtureBuilder.Describe(id);
            Assert.Equal(id, spec.Case);
            Assert.Equal(id.Scene == "ranks" ? 7 : 2, spec.Bodies.Count);
            Assert.Equal(id.Scene == "effects-off" ? 0 : 1, spec.Effects.Count);
            Assert.All(spec.Effects, e => Assert.Equal(id.EffectList == "transparent" ? 178 : 255, e.Alpha));
            Assert.Equal(ReplayFreezePolicy.All, spec.Freeze);
            Assert.True(spec.Shadows && spec.StaticShadows);
            Assert.All(spec.Bodies, b => Assert.Equal(0, b.Frame));
            Assert.Equal(ReplayPixelPolicy.Exact8, spec.Case.PixelPolicy);
        }
    }

    [Theory]
    [InlineData("same-tile")]
    [InlineData("adjacent")]
    [InlineData("x-wrap")]
    [InlineData("behind")]
    [InlineData("ahead")]
    [InlineData("ranks")]
    public void OrderCasesUseOrdinaryDistinctHues(string name)
    {
        var s = Spec(name);
        Assert.Equal(Enumerable.Range(2, s.Bodies.Count).Select(i => (ushort)i), s.Bodies.Select(b => b.Hue));
        Assert.All(s.Bodies, b => { Assert.Equal(ReplayFixtureMaterial.Opaque, b.Material); Assert.Equal(255, b.Alpha); });
    }

    [Fact]
    public void InsertionPermutationsPreserveIdentityAndGeometry()
    {
        var normal = Spec("ranks"); var reverse = Spec("ranks", reverse: true);
        Assert.Equal(Enumerable.Range(0, 7), normal.Bodies.Select(b => b.Ordinal));
        Assert.Equal(Enumerable.Range(0, 7).Reverse(), reverse.Bodies.Select(b => b.Ordinal));
        Assert.Equal(normal.Bodies, reverse.Bodies.Reverse());
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.Describe(normal.Case with { Scene = "unknown" }));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.Describe(normal.Case with { Suite = "g2" }));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.Describe(normal.Case with { EffectList = "off" }));
    }

    [Fact]
    public void X95To96WrapUsesEqualPrimaryDepth()
    {
        var s = Spec("x-wrap"); var a = s.Bodies[0]; var b = s.Bodies[1];
        Assert.Equal(95, a.X); Assert.Equal(96, b.X);
        Assert.Equal(a.X + a.Y, b.X + b.Y);
        Assert.Equal(a.Z, b.Z); Assert.Equal(a.PriorityOffset, b.PriorityOffset);
        Assert.True(s.RequiresTrimmedOverlap && s.RequiresUnpromotedKeys);
        Assert.NotEmpty(s.Effects);
    }

    [Theory]
    [InlineData("opaque")]
    [InlineData("transparent")]
    public void OrdinaryAdjacentDoesNotReuseWrapBoundary(string list)
    {
        var s = Spec("adjacent", list);
        Assert.Equal(94, s.Bodies[0].X);
        Assert.Equal(95, s.Bodies[1].X);
        Assert.Equal(s.Bodies[0].X + s.Bodies[0].Y, s.Bodies[1].X + s.Bodies[1].Y);
        Assert.True(s.RequiresTrimmedOverlap);
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateArt(s,
            Art() with { Graphic = 6, SeasonGraphic = 6, Width = 44, OriginalWidth = 44 }));
    }

    [Theory]
    [InlineData("same-tile")]
    [InlineData("spectral")]
    [InlineData("transparent-effect")]
    public void NonWrapEffectRetainsCoincidentBodyControl(string name)
    {
        foreach (string list in new[] { "opaque", "transparent" })
        {
            var s = Spec(name, list);
            Assert.Equal(s.Bodies[0].X, s.Effects[0].X);
            Assert.Equal(s.Bodies[0].Y, s.Effects[0].Y);
            Assert.Equal(-2, s.Effects[0].Z);
            Assert.Equal(0, s.Effects[0].PriorityAnchorOrdinal);
            Assert.Equal(3, s.Effects[0].Blend);
        }
    }

    [Fact]
    public void BakedAlphaTiledataMakesBothBodiesTranslucent()
    {
        var s = Spec("baked-alpha");
        Assert.All(s.Bodies, b => Assert.Equal(ReplayFixtureMaterial.Alpha, b.Material));
        Assert.All(s.Bodies, b => Assert.Equal(ReplayFixtureRoute.BakedAlpha, b.Route));
        Assert.Equal(255, s.Bodies[0].Alpha);
        Assert.Equal(178, s.Bodies[1].Alpha);
        Assert.True(s.BakeTranslucentAlpha);
    }

    [Theory]
    [InlineData("behind", -1)]
    [InlineData("ahead", 1)]
    [InlineData("same-tile", 0)]
    public void PrimaryAheadBehindAndRankControls(string name, int delta)
    {
        var s = Spec(name);
        Assert.Equal(delta, s.Bodies[1].Z - s.Bodies[0].Z);
        Assert.Equal(delta, s.Bodies[1].PriorityOffset - s.Bodies[0].PriorityOffset);
        Assert.Equal(s.Bodies[0].X, s.Bodies[1].X);
    }

    private static ReplayFixtureMaterialSample Opaque => new(ReplayFixtureMaterial.Opaque, ReplayFixtureBlend.Opaque, true, false);
    private static ReplayFixtureMaterialSample Spectral => new(ReplayFixtureMaterial.Spectral, ReplayFixtureBlend.Premultiplied, false, false, true);

    [Fact]
    public void SpectralMaterialPathMatches()
    {
        var s = Spec("spectral");
        Assert.Equal((ushort)0x4001, s.Bodies[1].Hue);
        ReplayFixtureBuilder.ValidateMaterial(s.Bodies[1], Spectral with { DepthWrite = true }, Spectral);
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateMaterial(s.Bodies[1], Spectral, Opaque));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateMaterial(s.Bodies[1], Opaque, Opaque));
    }

    [Fact]
    public void LegacySpectralMeshFlagLossRejected()
    {
        var b = Spec("spectral").Bodies[1];
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateMaterial(b, Opaque with { Mesh = true }, Spectral));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateMaterial(b, Spectral with { DepthWrite = true }, Spectral with { DepthWrite = true }));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateMaterial(b, Spectral with { Mesh = true, DepthWrite = true }, Spectral));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateMaterial(b, Spectral with { DepthWrite = true }, Spectral with { GpuReplacement = false }));
    }

    private static ReplayFixtureArt Art(TileFlag flags = TileFlag.None) =>
        new(0x100, flags, 20, false, false, 64, 64, 0, 0, 64, 64) { SeasonGraphic = 0x100, SeasonVisible = true };

    [Fact]
    public void SeasonResolutionCannotBeOmittedOrInvisible()
    {
        var s = Spec("same-tile");
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateArt(s,
            new ReplayFixtureArt(0x100, TileFlag.None, 20, false, false, 64, 64, 0, 0, 64, 64)));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateArt(s,
            new ReplayFixtureArt(0x100, TileFlag.None, 20, false, false, 64, 64, 0, 0, 64, 64) { SeasonVisible = true }));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateArt(s, Art() with { SeasonVisible = false }));
    }

    [Fact]
    public void FadedDynamicControlRequiresActualReplacement()
    {
        var body = Spec("faded").Bodies[1];
        Assert.Equal(ReplayFixtureRoute.Dynamic, body.Route);
        Assert.True(body.RequiresGpuReplacement);
        var legacy = new ReplayFixtureMaterialSample(ReplayFixtureMaterial.Alpha, ReplayFixtureBlend.Premultiplied, true, false);
        var gpu = new ReplayFixtureMaterialSample(ReplayFixtureMaterial.Alpha, ReplayFixtureBlend.Premultiplied, false, false, true);
        ReplayFixtureBuilder.ValidateMaterial(body, legacy, gpu);
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateMaterial(body, legacy with { Mesh = true }, gpu));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateMaterial(body, legacy, gpu with { GpuReplacement = false }));
    }

    [Fact]
    public void CrossArmOverlapRequiresOneCommonScoredPixel()
    {
        byte[] left = { 255, 0 }, right = { 0, 255 };
        ReplayFixtureBuilder.ValidateOverlap(left, left, left, left);
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateOverlap(left, left, right, right));
    }

    [Fact]
    public void ShaderPromotionCannotHideBehindUnchangedSubmittedKey()
    {
        ReplayFixtureBuilder.ValidateUnpromotedKey(128, 128, 128);
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateUnpromotedKey(128, 128, 255));
    }

    [Fact]
    public void SeasonSafeShadowArt()
    {
        var s = Spec("shadow-clamp-low");
        ReplayFixtureBuilder.ValidateArt(s, Art(TileFlag.Foliage | TileFlag.MultiMovable));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateArt(s, Art(TileFlag.Foliage)));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateArt(s, Art()));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateArt(s, Art(TileFlag.Foliage | TileFlag.MultiMovable) with { SeasonGraphic = 0x101 }));
    }

    [Fact]
    public void StrictMeshAndTranslucentEligibility()
    {
        ReplayFixtureBuilder.ValidateArt(Spec("strict-meshed"), Art());
        ReplayFixtureBuilder.ValidateArt(Spec("baked-alpha"), Art(TileFlag.Translucent));
        foreach (var flag in new[] { TileFlag.Internal, TileFlag.Animation, TileFlag.Foliage })
            Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateArt(Spec("strict-meshed"), Art(flag)));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateArt(Spec("strict-meshed"), Art() with { Tree = true }));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateArt(Spec("baked-alpha"), Art()));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateArt(Spec("faded"), Art(TileFlag.Translucent)));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateArt(Spec("cot-hole"), Art() with { Height = 5 }));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateArt(Spec("same-tile"), Art(TileFlag.Internal)));
    }

    [Fact]
    public void TrimmedArtHasSharedOpaquePixels()
    {
        var s = Spec("x-wrap");
        ReplayFixtureBuilder.ValidateArt(s, Art());
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateArt(s, Art() with { Graphic = 6, SeasonGraphic = 6, Width = 44, OriginalWidth = 44 }));
        byte[] a = { 255, 0, 255, 0 }, b = { 0, 255, 0, 255 };
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateOverlap(a, b, a, b));
        b[2] = 255;
        ReplayFixtureBuilder.ValidateOverlap(a, b, a, b);
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateOverlap(Array.Empty<byte>(), Array.Empty<byte>(), Array.Empty<byte>(), Array.Empty<byte>()));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateOverlap(a, new byte[3], a, a));
    }

    [Theory]
    [InlineData("opaque")]
    [InlineData("transparent")]
    public void LateBodyPromotionCannotMaskWrap(string list)
    {
        Assert.True(Spec("x-wrap", list).RequiresUnpromotedKeys);
        ReplayFixtureBuilder.ValidateUnpromotedKey(128, 128, 128);
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateUnpromotedKey(128, 255, 255));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateUnpromotedKey(255, 255, 255));
    }

    [Theory]
    [InlineData("shadow-clamp-low", 1)]
    [InlineData("shadow-clamp-high", 0)]
    public void ClampParityDepthSupportedByBothProjections(string name, float endpoint)
    {
        var s = Spec(name);
        Assert.Equal(0, s.PairedDepthOffset);
        Assert.Single(s.Endpoints);
        Assert.Equal(endpoint, s.Endpoints[0].WindowDepth);
        Assert.True(s.Endpoints[0].GpuOnly);
        Assert.NotEqual(s.Case.Key, s.Endpoints[0].EvidenceId);
        ReplayFixtureBuilder.ValidatePairedDepth(0.5f, 0.6f);
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidatePairedDepth(0.5f, 1.1f));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidatePairedDepth(float.NaN, 0.5f));
    }

    [Theory]
    [InlineData(0f, true, 0f)]
    [InlineData(1f, false, 1f)]
    public void GpuEndpointRequiresOpaqueControl(float test, bool wrote, float stored)
    {
        var sample = new ReplayFixtureEndpointSample(test, 1, stored, test, wrote, false, 255, true, 3);
        ReplayFixtureBuilder.ValidateEndpoint(test, sample);
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateEndpoint(test, sample with { BodyWrote = !wrote }));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateEndpoint(test, sample with { SharedCoveredPixels = 0 }));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateEndpoint(test, sample with { ShadowPassed = true }));
    }

    [Fact]
    public void FadedControlCannotProveOpaqueClamp()
    {
        var s = new ReplayFixtureEndpointSample(0, 1, 0, 0, true, false, 178, true, 1);
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateEndpoint(0, s));
        Assert.Throws<InvalidDataException>(() => ReplayFixtureBuilder.ValidateEndpoint(0, s with { Alpha = 255, DepthWrite = false }));
    }

    [Fact]
    public void GpuEndpointIsNotLegacyPixelPair()
    {
        var endpoints = ReplaySceneManifest.M1Cases().Where(c => c.Suite == "r01")
            .SelectMany(c => ReplayFixtureBuilder.Describe(c).Endpoints).ToArray();
        Assert.Equal(4, endpoints.Length);
        Assert.Equal(4, endpoints.Select(e => e.EvidenceId).Distinct().Count());
        Assert.All(endpoints, e => Assert.True(e.GpuOnly));
        Assert.Equal(2, endpoints.Count(e => e.WindowDepth == 0));
        Assert.Equal(2, endpoints.Count(e => e.WindowDepth == 1));
    }

    [Fact]
    public void AuthoredDeclarationsMatchEveryCaseWithoutClaimingPackBinding()
    {
        string path = Path.Combine(Ecs.WriteSiteScanner.FindRepoRoot(), "tests/RenderReplayCorpus/v1/r01/scenes.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        Assert.Equal(1, root.GetProperty("schema").GetInt32());
        Assert.False(root.GetProperty("executable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("packBinding").ValueKind);
        Assert.Equal("Synthetic", root.GetProperty("provenance").GetString());
        Assert.Equal("Exact8", root.GetProperty("pixelPolicy").GetString());
        var scenes = root.GetProperty("cases").EnumerateArray().ToArray();
        Assert.Equal(34, scenes.Length);
        Assert.Equal(34, scenes.Select(s => s.GetProperty("id").GetString()).Distinct().Count());
        foreach (var id in ReplaySceneManifest.M1Cases().Where(c => c.Suite == "r01"))
        {
            var s = scenes.Single(s => s.GetProperty("id").GetString() == id.Key);
            var spec = ReplayFixtureBuilder.Describe(id);
            Assert.Equal(spec.Bodies.Count, s.GetProperty("bodies").GetArrayLength());
            Assert.Equal(spec.Effects.Count, s.GetProperty("effects").GetArrayLength());
            for (int i = 0; i < spec.Bodies.Count; i++)
            {
                var body = s.GetProperty("bodies")[i]; var expected = spec.Bodies[i];
                Assert.Equal(expected.X, body.GetProperty("x").GetInt32());
                Assert.Equal(expected.Y, body.GetProperty("y").GetInt32());
                Assert.Equal(expected.Z, body.GetProperty("z").GetInt32());
                Assert.Equal(expected.Hue, body.GetProperty("hue").GetUInt16());
                Assert.Equal(expected.Alpha, body.GetProperty("alpha").GetByte());
                Assert.Equal(expected.Material.ToString(), body.GetProperty("material").GetString());
                Assert.Equal(expected.Ordinal, body.GetProperty("ordinal").GetInt32());
                Assert.Equal("body", body.GetProperty("artRole").GetString());
                Assert.Equal(expected.PriorityOffset, body.GetProperty("priorityOffset").GetInt32());
                Assert.Equal(expected.Route.ToString(), body.GetProperty("route").GetString());
                Assert.Equal(expected.Frame, body.GetProperty("frame").GetInt32());
                Assert.Equal(expected.RequiresGpuReplacement, body.GetProperty("requiresGpuReplacement").GetBoolean());
            }
            for (int i = 0; i < spec.Effects.Count; i++)
            {
                var effect = s.GetProperty("effects")[i]; var expected = spec.Effects[i];
                Assert.Equal(expected.Ordinal, effect.GetProperty("ordinal").GetInt32());
                Assert.Equal("effect", effect.GetProperty("artRole").GetString());
                Assert.Equal(expected.X, effect.GetProperty("x").GetInt32());
                Assert.Equal(expected.Y, effect.GetProperty("y").GetInt32());
                Assert.Equal(expected.Z, effect.GetProperty("z").GetInt32());
                Assert.Equal(expected.Alpha, effect.GetProperty("alpha").GetByte());
                Assert.Equal(expected.Frame, effect.GetProperty("frame").GetByte());
                Assert.Equal("ScreenMore", effect.GetProperty("blend").GetString());
                Assert.Equal(3, expected.Blend);
                Assert.Equal(expected.PriorityAnchorOrdinal, effect.GetProperty("priorityAnchorOrdinal").GetInt32());
            }
            Assert.Equal(spec.Endpoints.Count, s.GetProperty("endpoints").GetArrayLength());
            for (int i = 0; i < spec.Endpoints.Count; i++)
            {
                var endpoint = s.GetProperty("endpoints")[i]; var expected = spec.Endpoints[i];
                Assert.Equal(expected.EvidenceId, endpoint.GetProperty("evidenceId").GetString());
                Assert.Equal(expected.WindowDepth, endpoint.GetProperty("windowDepth").GetSingle());
                Assert.Equal(expected.GpuOnly, endpoint.GetProperty("gpuOnly").GetBoolean());
                Assert.True(endpoint.GetProperty("requiresOpaqueDepthWrite").GetBoolean());
                Assert.True(endpoint.GetProperty("requiresSharedBodyShadowMask").GetBoolean());
            }
            Assert.Equal(spec.Freeze.ToString(), s.GetProperty("freeze").GetString());
            Assert.Equal("Winter", s.GetProperty("season").GetString());
            Assert.Equal(spec.Shadows, s.GetProperty("shadows").GetBoolean());
            Assert.Equal(spec.StaticShadows, s.GetProperty("staticShadows").GetBoolean());
            Assert.Equal(spec.CotEnabled, s.GetProperty("cotEnabled").GetBoolean());
            Assert.Equal(spec.CotRadius, s.GetProperty("cotRadius").GetInt32());
            Assert.Equal(spec.CotType, s.GetProperty("cotType").GetInt32());
            Assert.Equal(spec.PairedDepthOffset, s.GetProperty("pairedDepthOffset").GetInt32());
            Assert.Equal(spec.RequiresTrimmedOverlap, s.GetProperty("requiresTrimmedOverlap").GetBoolean());
            Assert.Equal(spec.RequiresUnpromotedKeys, s.GetProperty("requiresUnpromotedKeys").GetBoolean());
            Assert.Equal(spec.BakeTranslucentAlpha, s.GetProperty("bakeTranslucentAlpha").GetBoolean());
        }
    }

    [Fact]
    public void NoDirectEntityWrites()
    {
        using var module = Mono.Cecil.ModuleDefinition.ReadModule(typeof(ReplayFixtureBuilder).Assembly.Location);
        foreach (var type in module.Types.Where(t => t.Namespace == "ClassicUO.Replay" && t.Name.StartsWith("ReplayFixture", StringComparison.Ordinal)))
            foreach (var method in type.Methods.Where(m => m.HasBody))
                foreach (var instruction in method.Body.Instructions)
                {
                    if (instruction.Operand is Mono.Cecil.MemberReference member && member.DeclaringType != null)
                        Assert.False(member.DeclaringType.Namespace.StartsWith("ClassicUO.Game", StringComparison.Ordinal), member.FullName);
                }
    }

    [Fact]
    public void CotAndFractionalAlphaControlsRemainDistinct()
    {
        Assert.Equal(new[] { 8, 400, 80 }, new[] { Spec("cot-opaque").CotRadius, Spec("cot-hole").CotRadius, Spec("cot-faded-ring").CotRadius });
        Assert.True(Spec("cot-hole").CotEnabled);
        Assert.False(Spec("same-tile").CotEnabled);
        Assert.Equal(178, Spec("faded").Bodies[1].Alpha);
        Assert.Equal(ReplayFixtureMaterial.Alpha, Spec("baked-alpha").Bodies[1].Material);
    }

    [Fact]
    public void EligibilityPredicatesAllocateNothingAfterWarmup()
    {
        var spec = Spec("strict-meshed"); var art = Art();
        byte[] mask = { 0, 255 };
        AllocationAssert.Zero(() =>
        {
            ReplayFixtureBuilder.ValidateArt(spec, art);
            ReplayFixtureBuilder.ValidateMaterial(spec.Bodies[0], Opaque with { Mesh = true }, Opaque with { Mesh = true });
            ReplayFixtureBuilder.ValidateOverlap(mask, mask, mask, mask);
            ReplayFixtureBuilder.ValidateUnpromotedKey(128, 128, 128);
            ReplayFixtureBuilder.ValidatePairedDepth(0.4f, 0.6f);
        }, operationsPerBatch: 100);
    }
}
#endif
