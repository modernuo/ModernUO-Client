using System.Runtime.CompilerServices;
using ClassicUO.Configuration;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.UnitTests.TestSupport;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public sealed class TieReferenceStageTests
{
    [Fact]
    public void ActualRenderListRoutingDefinesFadeAndLandStagesWithoutMeshRebuild()
    {
        var prior = Settings.GlobalSettings;
        var geo = DepthModel.OverrideForTests;
        var landMode = LandSurfaceClip.OverrideForTests;
        try
        {
            Settings.GlobalSettings = new Settings { GpuTieOrderExplicit = true };
            DepthModel.OverrideForTests = false; LandSurfaceClip.OverrideForTests = false;
            var lists = new RenderLists();
            var fading = (Static)RuntimeHelpers.GetUninitializedObject(typeof(Static));
            fading.X = 95; fading.Y = 105; fading.TileSeq = 8; fading.AlphaHue = 178;
            fading.InChunkMesh = true; fading.MeshSpriteIndex = 9;
            var flat = (Land)RuntimeHelpers.GetUninitializedObject(typeof(Land));
            flat.X = 96; flat.Y = 104;
            var stretched = (Land)RuntimeHelpers.GetUninitializedObject(typeof(Land));
            stretched.X = 95; stretched.Y = 105; stretched.IsStretched = true;
            lists.Add(fading, true); lists.Add(flat); lists.Add(stretched); lists.BuildTieReference();
            Assert.True(lists.TryTieReference(fading, out var fade));
            Assert.Equal(LegacyTieStage.Transparent, fade.Stage);
            Assert.True(lists.TryTieReference(flat, out var flatKey));
            Assert.True(lists.TryTieReference(stretched, out var stretchedKey));
            Assert.Equal(LegacyTieStage.FlatLand, flatKey.Stage);
            Assert.Equal(LegacyTieStage.StretchedLand, stretchedKey.Stage);
            Assert.True(stretchedKey.CompareTo(flatKey) > 0);
            Assert.Equal(LegacyTieStage.MeshStatics, GpuWorldRenderer.ObjectTieKey(fading, LegacyTieStage.Statics).Stage);
            Assert.Equal(LegacyTieStage.Preview, GpuWorldRenderer.ObjectTieKey(fading, LegacyTieStage.Preview, mesh: false).Stage);
            AllocationAssert.Zero(() => lists.BuildTieReference());
            lists.Clear(); lists.Add(fading); lists.BuildTieReference();
            Assert.True(lists.TryTieReference(fading, out var ordinary));
            Assert.Equal(LegacyTieStage.Statics, ordinary.Stage);
            Assert.True(fading.InChunkMesh);
            Assert.Equal(9, fading.MeshSpriteIndex);
            lists.Clear();
            var caster = (Static)RuntimeHelpers.GetUninitializedObject(typeof(Static));
            caster.InChunkMesh = true; caster.MeshSpriteIndex = 3;
            var first = (Static)RuntimeHelpers.GetUninitializedObject(typeof(Static)); first.X = 96; first.Y = 104;
            var last = (Static)RuntimeHelpers.GetUninitializedObject(typeof(Static)); last.X = 95; last.Y = 105;
            lists.Add(first, true); lists.RecordTieMeshShadow(caster); lists.Add(last, true); lists.BuildTieReference();
            Assert.True(lists.TryTieReference(first, out var firstKey)); Assert.Equal(0, firstKey.Draw);
            Assert.True(lists.TryTieShadowReference(caster, out var shadowKey)); Assert.Equal(1, shadowKey.Draw);
            Assert.True(lists.TryTieReference(last, out var lastKey)); Assert.Equal(2, lastKey.Draw);
            Assert.False(lists.TryTieReference(caster, out _));
            Assert.True(lastKey.CompareTo(firstKey) > 0);
            AllocationAssert.Zero(() => lists.BuildTieReference());
            lists.Clear(); lists.RecordTieMeshShadow(caster); lists.AddMeshShadow(caster); lists.Add(last, true);
            lists.BuildTieReference();
            Assert.False(lists.TryTieReference(caster, out _));
            Assert.True(lists.TryTieShadowReference(caster, out var directShadow)); Assert.Equal(0, directShadow.Draw);
            Assert.True(lists.TryTieReference(last, out var afterShadow)); Assert.Equal(1, afterShadow.Draw);
        }
        finally { Settings.GlobalSettings = prior; DepthModel.OverrideForTests = geo; LandSurfaceClip.OverrideForTests = landMode; }
    }
}
