#if CUO_DEVTOOLS
using System.IO;
using ClassicUO.Configuration;
using ClassicUO.Replay;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

[Collection("CachePool")]
public class ReplayCacheSettingTests
{
    [Theory]
    [InlineData("mobile_frame_cache_128", false)]
    [InlineData("mobile_frame_cache_128", true)]
    [InlineData("page_reserve_topup", false)]
    [InlineData("page_reserve_topup", true)]
    public void Pure_Cache_Settings_Roundtrip_Through_Admission_And_Recording_Without_Changing_Common_State(string key, bool enabled)
    {
        var setting = new ReplaySetting(key, ReplayValueType.Boolean, enabled ? "true" : "false");
        var settings = new Settings();
        var profile = new Profile();
        var bytes = new ReplayCanonicalBuffer();
        ReplayConfigurationCodec.WriteCommon(bytes, settings, profile);
        byte[] before = bytes.Written.ToArray();
        ReplayRuntimeSettings.Apply(settings, setting);
        var inventory = ReplayAdmission.CaptureSettings(settings);
        Assert.Contains(setting, inventory);
        Assert.False(ReplaySettingClassifications.Classify(key));
        var restored = ReplayRuntimeSettings.Settings(inventory);
        Assert.Contains(setting, ReplayAdmission.CaptureSettings(restored));
        bytes.Clear();
        ReplayConfigurationCodec.WriteCommon(bytes, settings, profile);
        Assert.Equal(before, bytes.Written.ToArray());

        var header = ReplayCaptureTests.Header() with { Settings = new[] { setting } };
        using var output = new MemoryStream();
        using (var sink = new ReplayRecordingSink(output, header, ReplayCaptureTests.Length))
        {
            sink.Server(ReplayCaptureTests.Entry(), 0, 0, 1);
            sink.EndFrame(0, 1);
            sink.Complete(0);
        }
        output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        Assert.Equal(new[] { setting }, reader.Header.Settings);
        reader.ValidateComplete();
    }
}
#endif
