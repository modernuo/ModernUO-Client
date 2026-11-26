#if CUO_DEVTOOLS
using System.Text;
using System.Text.Json;
using ClassicUO.Rendering.Diagnostics;
using Xunit;

namespace ClassicUO.UnitTests.Diagnostics;

public class FrameWorkTimingTests
{
    [Fact]
    public void Quantiles_Pair_Samples_Before_Sorting()
    {
        float[] scratch = new float[4];
        var stats = FrameWorkTiming.Measure([100, 5, 7, 9], [99, 1, 1, 1], 4, scratch, subtract: true);
        Assert.Equal(6, stats.P50);
        Assert.Equal(8, stats.P95);
        Assert.Equal(8, stats.P99);
        Assert.Equal(4.75, stats.Average);
    }

    [Fact]
    public void Cpu_Work_Sums_Update_And_Draw_Per_Frame()
    {
        float[] scratch = new float[4];
        var stats = FrameWorkTiming.Measure([1, 9, 2, 8], [9, 1, 8, 2], 4, scratch, subtract: false);
        Assert.Equal(10, stats.P50);
        Assert.Equal(10, stats.P99);
        Assert.Equal(10, stats.Average);
    }

    [Fact]
    public void Report_Labels_Unsupported_Gpu_Time_And_Reports_Work_Quantiles()
    {
        var text = new StringBuilder();
        var json = new StringBuilder("{\"phases\":{}");
        FrameWorkTiming.Append(text, json, [20, 40], [10, 10], [1, 4], [2, 6], 2, new float[2], true);
        using var report = JsonDocument.Parse(json.Append('}').ToString());
        var root = report.RootElement;
        Assert.Equal("unsupported_sdl_gpu_timestamp_api", root.GetProperty("gpu_timing").GetString());
        var work = root.GetProperty("work_quantiles");
        Assert.Equal(6.5, work.GetProperty("cpu_work")[0].GetDouble());
        Assert.Equal(10, work.GetProperty("cpu_work")[3].GetDouble());
        Assert.Equal(20, work.GetProperty("frame_no_present")[0].GetDouble());
        Assert.Equal(30, work.GetProperty("frame_no_present")[3].GetDouble());
        Assert.Contains("CPU elapsed", text.ToString());
    }
}
#endif
