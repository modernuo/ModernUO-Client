namespace Uo.Render;

/// <summary>A capacity episode cannot be released by the ordinary streaming/settle timeout.</summary>
public sealed class ArtRecovery
{
    public bool Active { get; private set; }
    public ArtFallbackReason Reason { get; private set; }
    long _since;

    public bool Observe(bool enabled, bool shortage, int missing, ArtFallbackReason failure, long nowMs)
    {
        if (!enabled) return false;
        if (Reason != ArtFallbackReason.None) return true;
        if (failure != ArtFallbackReason.None) { Reason = failure; Active = true; return true; }
        if (shortage && !Active) { Active = true; _since = nowMs; }
        if (!Active) return false;
        if (missing == 0) { Active = false; return false; }
        if (nowMs - _since >= ArtAllowance.RecoveryDeadlineMs) Reason = ArtFallbackReason.GrowthRecoveryTimeout;
        return true;
    }
}
