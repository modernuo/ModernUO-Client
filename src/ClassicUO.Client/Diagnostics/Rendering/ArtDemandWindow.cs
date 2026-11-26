#if CUO_DEVTOOLS
// FrameStats art demand peaks include held frames; no release state or environment controls. Lifetime: LONG-LIVED telemetry.
using System;

namespace ClassicUO.DevTools.Diagnostics.Rendering;

internal sealed class ArtDemandWindow
{
    internal int PeakRequiredPages, StarvedFrames, Fallbacks, Retries;
    internal long PeakRequiredBytes, PeakLiveBytes, PeakRetiringBytes;

    internal void Record(int pages, long bytes, long liveBytes, long retiringBytes, bool starved)
    {
        PeakRequiredPages = Math.Max(PeakRequiredPages, pages);
        PeakRequiredBytes = Math.Max(PeakRequiredBytes, bytes);
        PeakLiveBytes = Math.Max(PeakLiveBytes, liveBytes);
        PeakRetiringBytes = Math.Max(PeakRetiringBytes, retiringBytes);
        if (starved) StarvedFrames++;
    }

    internal void Reset()
    {
        PeakRequiredPages = StarvedFrames = Fallbacks = Retries = 0;
        PeakRequiredBytes = PeakLiveBytes = PeakRetiringBytes = 0;
    }
}
#endif
