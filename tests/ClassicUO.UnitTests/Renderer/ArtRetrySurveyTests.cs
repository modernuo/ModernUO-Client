using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassicUO.Game.Scenes;
using ClassicUO.Renderer;
using Uo.Pack;
using Uo.Render;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class ArtRetrySurveyTests
{
    static void Set(object o, string name, object value) => o.GetType().GetField(name,
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(o, value);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SurveySeparatesNamespacesDeduplicatesAndForgetsDepartedArt(bool indexed)
    {
        var pack = (PackSet)RuntimeHelpers.GetUninitializedObject(typeof(PackSet));
        Set(pack, "Sprites", new[] { new SpriteEntry { Page = 2, W = 1, H = 1 }, SpriteEntry.Absent });
        Set(pack, "Texmaps", new[] { new SpriteEntry { Page = 3, W = 1, H = 1 } });
        Set(pack, "TexPageBase", 10);
        Set(pack, "AnimIndexed", indexed);
        Set(pack, "AnimPageBase", 4);
        Set(pack, "AnimFrames", new[] { new AnimFrameEntry { Sprite = new SpriteEntry { Page = 0, W = 1, H = 1 } } });
        var pages = (PageResidency)RuntimeHelpers.GetUninitializedObject(typeof(PageResidency));
        Set(pages, "<Allowance>k__BackingField", new ArtAllowance(1000, 1000, 10, 40));
        Set(pages, "_chainBytes", 10); Set(pages, "LogicalCount", 40);
        var survey = new ArtRetrySurvey(pack, pages);
        survey.Begin();
        survey.Record(0); survey.Record(0); survey.Record(1);
        survey.Record(PackSpriteMap.Texmap); survey.Record(PackSpriteMap.AnimFrame);
        Assert.Equal(indexed ? new[] { 2, 13 } : new[] { 2, 13, 4 }, survey.Demand.Pages.ToArray());
        Assert.True(survey.Complete);
        Assert.Equal(6, survey.Capacity(60));
        survey.Begin(); survey.Record(0);
        Assert.Equal(new[] { 2 }, survey.Demand.Pages.ToArray());
        survey.Record(99);
        Assert.False(survey.Complete);
        var camera = new WorldCamera { Zoom = 1, ViewportWidth = 600, ViewportHeight = 400 };
        survey.FreshViewBlocks(camera, 1);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            survey.Begin(); survey.Record(0); survey.Record(PackSpriteMap.Texmap);
            survey.FreshViewBlocks(camera, 1);
        }
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }
}
