#if CUO_DEVTOOLS
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;
using ClassicUO.Configuration;
using ClassicUO.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed class ReplayScheduleSwitchTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StartupControlIsDefaultOffAndExcludedFromRecordedInventory(bool enabled)
    {
        var property = typeof(Settings).GetProperty("ReplaySchedule");
        Assert.NotNull(property);
        var settings = new Settings();
        Assert.Equal(false, property.GetValue(settings));
        Assert.Equal("replay_schedule", property.GetCustomAttribute<JsonPropertyNameAttribute>().Name);
        var before = ReplayAdmission.CaptureSettings(settings);
        property.SetValue(settings, enabled);
        Assert.Equal(before, ReplayAdmission.CaptureSettings(settings));
        Assert.Contains("replay_schedule", ReplayAdmission.ExcludedSettings);
        Assert.True(ReplaySettingClassifications.Classify("replay_schedule"));
        Assert.DoesNotContain(before, s => s.Key == "replay_schedule");
    }
}
#endif
