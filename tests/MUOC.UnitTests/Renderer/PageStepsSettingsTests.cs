using System;
using System.Reflection;
using MUOC.Configuration;
using MUOC.Game.Scenes;
using Xunit;

namespace MUOC.UnitTests.Renderer;

[Collection(nameof(ProcessEnvironmentCollection))]
public class PageStepsSettingsTests
{
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(false, "1")]
    [InlineData(true, "0")]
    [InlineData(false, "invalid")]
    public void RendererSnapshotsSettingAndOnlyDeveloperBuildsHonorOverride(bool setting, string value)
    {
        Settings before = Settings.GlobalSettings;
        string env = Environment.GetEnvironmentVariable("MUOC_GPU_PAGE_STEPS");
        try
        {
            Settings.GlobalSettings = new Settings { GpuPageSteps = setting };
            Environment.SetEnvironmentVariable("MUOC_GPU_PAGE_STEPS", value);
            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
            var renderer = typeof(GpuWorldRenderer).GetConstructors(members)[0].Invoke([null, null]);
            var field = typeof(GpuWorldRenderer).GetField("_pageSteps", members);
            Assert.NotNull(field);
            bool expected = setting;
#if MUOC_DEVTOOLS
            expected = value switch { "1" => true, "0" => false, _ => setting };
#endif
            Assert.Equal(expected, field.GetValue(renderer));
            Settings.GlobalSettings.GpuPageSteps = !setting;
            Environment.SetEnvironmentVariable("MUOC_GPU_PAGE_STEPS", expected ? "0" : "1");
            Assert.Equal(expected, field.GetValue(renderer));
        }
        finally
        {
            Settings.GlobalSettings = before;
            Environment.SetEnvironmentVariable("MUOC_GPU_PAGE_STEPS", env);
        }
    }
}
