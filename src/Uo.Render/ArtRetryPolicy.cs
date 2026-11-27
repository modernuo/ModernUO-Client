namespace Uo.Render;

/// <summary>Retry uses measured current demand, sustained margin and bounded exponential backoff, never an allocation probe.</summary>
public sealed class ArtRetryPolicy
{
    public const int SustainedFrames = 120;
    public const int MarginNumerator = 4, MarginDenominator = 5;
    public const int InitialBackoffMs = 5000, MaximumBackoffMs = 60000, StableRecoveryMs = 30000;
    public long NotBeforeMs { get; private set; }
    public int FittingFrames { get; private set; }
#if MUOC_DEVTOOLS
    public int FailureCount => _failures;
#endif
    int _failures, _scene, _capacity;
    long _recoveredAt = -1;

    public void FellBack(long nowMs)
    {
        if (_recoveredAt >= 0 && nowMs - _recoveredAt >= StableRecoveryMs) _failures = 0;
        _recoveredAt = -1;
        _failures = Math.Min(5, _failures + 1);
        NotBeforeMs = nowMs + Math.Min(MaximumBackoffMs, InitialBackoffMs << (_failures - 1));
        FittingFrames = 0;
    }

    public bool Observe(int required, int capacity, bool complete, long nowMs, int scene)
    {
        if (scene != _scene || capacity != _capacity) FittingFrames = 0;
        _scene = scene; _capacity = capacity;
        if (!complete || capacity <= 0 || required > (long)capacity * MarginNumerator / MarginDenominator)
        {
            FittingFrames = 0;
            return false;
        }
        FittingFrames = Math.Min(SustainedFrames, FittingFrames + 1);
        return FittingFrames == SustainedFrames && nowMs >= NotBeforeMs;
    }

    public void Recovered(long nowMs) { _recoveredAt = nowMs; FittingFrames = 0; }
}
