using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Game.Scenes;
using ClassicUO.UnitTests.Game.UI;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes;

[Collection(nameof(DepthModelSwitchCollection))]
public class EffectMobileCameraTests
{
    [Fact]
    public void EveryScenePreparationSuppliesTheSnappedCameraForRendererParity()
    {
        int sites = 0;
        foreach (var method in typeof(GameScene).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
        {
            if (method.GetMethodBody() == null) continue;
            var calls = MiniMapDrawGuardTests.CalledMethods(method).ToArray();
            if (!calls.Contains("RenderList.PrepareEffectMobileOrder") && !calls.Contains("RenderLists.PrepareEffectMobileOrder")) continue;
            sites++;
            Assert.Contains("GameScene.EffectOrderCameraKey", calls);
        }
        Assert.Equal(3, sites);
    }

    [Fact]
    public void DisabledPreparationDoesNotReadTheCamera()
    {
        bool? previous = EffectMobileOrder.OverrideForTests;
        try
        {
            EffectMobileOrder.OverrideForTests = false;
            // No scene constructor: the camera is absent. Reading it on the off path throws.
            var scene = (GameScene)RuntimeHelpers.GetUninitializedObject(typeof(GameScene));
            var key = typeof(GameScene).GetMethod("EffectOrderCameraKey", BindingFlags.NonPublic | BindingFlags.Instance)!;
            Assert.Equal(0u, key.Invoke(scene, [800, 600]));
        }
        finally { EffectMobileOrder.OverrideForTests = previous; }
    }
}
