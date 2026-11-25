// SPDX-License-Identifier: BSD-2-Clause

using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class CotGradientSelectionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SwitchIsGpuGradientOnly(bool on)
    {
        Assert.Equal(on, CotGradient.Active(on, true, true, 1));
        Assert.False(CotGradient.Active(on, false, true, 1));
        Assert.False(CotGradient.Active(on, true, false, 1));
        Assert.False(CotGradient.Active(on, true, true, 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectionKeepsTreesButExcludesLandAndHiddenRoofs(bool on)
    {
        var i = new SpriteInstance { Whf = SpriteInstance.PackWhf(44, 80, SpriteInstance.FlagZTest),
            Corners = 0u | 20u << 8 | (SpriteInstance.ZCotCapable | SpriteInstance.ZNoCot) << 16 };
        Assert.Equal(on, CotGradient.BakedEligible(i, 5, 100, false, on));
        i.Corners |= SpriteInstance.ZRoof << 16;
        Assert.False(CotGradient.BakedEligible(i, 5, 100, true, on));
        Assert.False(CotGradient.BakedEligible(i, 5, 0, false, on));
        i.Corners |= SpriteInstance.ZLand << 16;
        Assert.False(CotGradient.BakedEligible(i, 5, 100, false, on));
    }

    [Theory]
    [InlineData(-15, 20, false, false)]
    [InlineData(-14, 20, false, true)]
    [InlineData(5, 0, false, false)]
    [InlineData(6, 0, false, false)]
    [InlineData(6, 0, true, true)]
    public void HeightAndCapabilityBoundaries(int z, int height, bool capable, bool expected)
        => Assert.Equal(expected, CotGradient.Eligible(z, height, capable, 5));
}

public class CotGradientCurveTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CentreEdgeExteriorAndDisabledRadius(bool on)
    {
        Assert.Equal(on ? (byte)0 : (byte)255, CotGradient.Alpha(0, 0, 0, 0, 100, on));
        Assert.Equal(on ? (byte)31 : (byte)255, CotGradient.Alpha(50, 0, 0, 0, 100, on));
        Assert.Equal(255, CotGradient.Alpha(100, 0, 0, 0, 100, on));
        Assert.Equal(255, CotGradient.Alpha(101, 0, 0, 0, 100, on));
        Assert.Equal(255, CotGradient.Alpha(0, 0, 0, 0, 0, on));
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(0.5f)]
    [InlineData(1.75f)]
    public void TranslationAndActualScalePreserveAnchorScalar(float scale)
    {
        byte old = CotGradient.Alpha(68, 77 - 44, 20, 30, 100, true);
        Assert.Equal(old, CotGradient.Alpha(68 * scale + 17, 33 * scale - 90,
            20 * scale + 17, 30 * scale - 90, 100 * scale, true));
    }
}

public class CotGradientOpacityTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OrdinaryTranslucencyIsReplacedBeforeOverrides(bool on)
    {
        Assert.Equal(on ? 255 : 178, CotGradient.BaseAlpha(178, on));
        Assert.Equal(on ? 255 : 0, CotGradient.BaseAlpha(0, on)); // a fresh accepted tree between fade ticks
        Assert.Equal(on ? 127 : 89, CotGradient.BaseAlpha(178, on) / 2);
        // Custom-house alpha overrides Gradient; spectral/shadow modes override in Finish.
        Assert.Equal(192, CotGradient.DynamicAlpha(178, on, true, false));
        Assert.Equal(on ? 128 : 89, CotGradient.DynamicAlpha(178, on, false, true));
    }
}

public class CotGradientPassTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LitLandLightBytesAreNeverOpacityOrBlendFlags(bool on)
    {
        var land = new SpriteInstance { Whf = SpriteInstance.PackWhf(44, 44,
            SpriteInstance.FlagLit | SpriteInstance.FlagStretch | SpriteInstance.FlagZTest), Light = 0xAAAAAAAAu };
        Assert.False(CotGradient.BakedEligible(land, 5, 100, false, on));
        Assert.Equal(1, CotGradient.PassMask(land, false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Baked178NormalizesBeforePassClassificationAndModifiersRemainTranslucent(bool on)
    {
        var i = new SpriteInstance { Whf = SpriteInstance.PackWhf(44, 80, SpriteInstance.FlagZTest) };
        i.Alpha = 178;
        Assert.Equal(on ? 3 : 2, CotGradient.PassMask(i, on));
        i.Mode = HueMode.Spectral;
        Assert.Equal(2, CotGradient.PassMask(i, on));
        i.Mode = HueMode.Shadow;
        Assert.Equal(2, CotGradient.PassMask(i, on));
        i.Mode = HueMode.Normal;
        i.Whf = SpriteInstance.PackWhf(44, 80, 0);
        i.Alpha = 192; // custom-house override
        Assert.Equal(2, CotGradient.PassMask(i, on));
        i.Alpha = 128; // preview
        Assert.Equal(2, CotGradient.PassMask(i, on));
    }

}

public class CotGradientWalkOptionsTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ProductionAndCheckerOptionsCoverStaticsAndMultis(bool stumps, bool hideVegetation)
    {
        foreach (bool multi in new[] { false, true })
        foreach (bool movable in new[] { false, true })
        {
            Assert.Equal(!(stumps && (!multi || !movable)),
                ClassicUO.Game.Scenes.GameScene.StaticLikeOptionsVisible(multi, movable, true, false, stumps, hideVegetation));
            Assert.Equal(!(hideVegetation && !movable),
                ClassicUO.Game.Scenes.GameScene.StaticLikeOptionsVisible(multi, movable, false, true, stumps, hideVegetation));
            Assert.True(ClassicUO.Game.Scenes.GameScene.StaticLikeOptionsVisible(multi, movable, false, false, stumps, hideVegetation));
        }
    }
}
