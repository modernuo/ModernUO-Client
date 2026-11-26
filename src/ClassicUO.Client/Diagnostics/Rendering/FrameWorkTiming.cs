#if CUO_DEVTOOLS
// Reports CPU elapsed work alongside unavailable GPU timestamps; control: CUO_FRAMESTATS=1.
// Lifetime: LONG-LIVED telemetry; keep until SDL_GPU exposes usable duration queries.
using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace ClassicUO.Rendering.Diagnostics;

internal static class FrameWorkTiming
{
    internal readonly record struct Summary(double Average, double P50, double P95, double P99);

    internal static Summary Measure(ReadOnlySpan<float> first, ReadOnlySpan<float> second, int count, Span<float> scratch, bool subtract)
    {
        if (count == 0) return default;
        double sum = 0;
        for (int i = 0; i < count; i++)
        {
            // Pair each frame's phases before sorting: subtracting independent quantiles loses their correlation.
            float value = subtract ? first[i] - second[i] : first[i] + second[i];
            scratch[i] = value;
            sum += value;
        }
        scratch = scratch[..count];
        scratch.Sort();
        return new Summary(sum / count, scratch[count / 2], scratch[(int)(count * 0.95)], scratch[(int)(count * 0.99)]);
    }

    [Conditional("CUO_DEVTOOLS")]
    internal static void Append(StringBuilder text, StringBuilder json, float[] frame, float[] present,
        float[] update, float[] draw, int count, float[] scratch, bool phasesOn)
    {
        // This SDL fork has fences but no timestamp API. Fence wait latency includes scheduling/queue overhead;
        // neither these CPU elapsed phases nor uncapped whole-frame throughput measure isolated world GPU time.
        text.Append("  GPU timestamps unavailable (SDL_GPU); work quantiles are CPU elapsed, excluding Present\n");
        json.Append(",\"gpu_timing\":\"unsupported_sdl_gpu_timestamp_api\",\"work_quantiles\":{");
        Write(text, json, "frame_no_present", Measure(frame, present, count, scratch, subtract: true));
        if (phasesOn)
        {
            json.Append(',');
            Write(text, json, "cpu_work", Measure(update, draw, count, scratch, subtract: false));
        }
        json.Append('}');
    }

    private static void Write(StringBuilder text, StringBuilder json, string name, Summary stats)
    {
        var inv = CultureInfo.InvariantCulture;
        text.Append(inv, $"  {name,-24} {stats.Average,7:0.000}  {stats.P50,7:0.000}  {stats.P95,7:0.000}  {stats.P99,7:0.000}  (ms)\n");
        json.Append(inv, $"\"{name}\":[{stats.Average:0.0000},{stats.P50:0.0000},{stats.P95:0.0000},{stats.P99:0.0000}]");
    }
}
#endif
