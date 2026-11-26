namespace Uo.Render;

public enum ArtFallbackReason
{
    None, AllowanceExceeded, PeakAllowanceExceeded, LayerLimit, GrowthAllocationFailed, GrowthRecoveryTimeout, WorldRecordingUnsupported, AllowanceChanged
}

public enum ArtCapacityState { Ready, Loading, Grew, FallbackRequired }

public readonly record struct ArtGrowthPlan(int TargetLayers, ArtFallbackReason Reason);

public readonly record struct ArtCapacityOutcome(ArtCapacityState State, ArtFallbackReason Reason,
    int RequiredPages, int MissingPages, int Layers, int TargetLayers, long RequiredBytes, long LiveBytes, long RetiringBytes);

/// <summary>Provisional per-client art sub-budget (owner 2026-11-26); excludes staging, animations and render targets.</summary>
public sealed class ArtAllowance
{
    public const long LowSteadyBytes = 256L << 20;
    public const long MediumSteadyBytes = 320L << 20;
    public const long HighSteadyBytes = 512L << 20;
    public const long TransientReserveBytes = 256L << 20;
    // Vulkan's guaranteed minimum; no backend-specific larger array is assumed.
    public const int ValidatedLayerLimit = 256;
    public const int RecoveryDeadlineMs = 1500;

    public long SteadyBytes { get; }
    public long PeakBytes { get; }
    public long PageBytes { get; }
    public int MaxLayers { get; }
    readonly int _logicalLimit;
    public int LayerLimit => _logicalLimit;

    public ArtAllowance(long steadyBytes, long reserveBytes, long pageBytes, int logicalCount, int layerLimit = ValidatedLayerLimit)
    {
        if (pageBytes <= 0 || steadyBytes < pageBytes || reserveBytes < 0 || logicalCount <= 0 || layerLimit <= 0)
            throw new ArgumentOutOfRangeException(nameof(steadyBytes), "Art allowance must admit at least one page");
        PeakBytes = checked(steadyBytes + reserveBytes);
        SteadyBytes = steadyBytes;
        PageBytes = pageBytes;
        _logicalLimit = Math.Min(logicalCount, layerLimit);
        MaxLayers = (int)Math.Min(_logicalLimit, steadyBytes / pageBytes);
    }

    public ArtGrowthPlan Plan(int required, int currentLayers, long retiringBytes)
    {
        if (required <= currentLayers) return new(currentLayers, ArtFallbackReason.None);
        if (required > MaxLayers)
            return new(required, required > _logicalLimit ? ArtFallbackReason.LayerLimit : ArtFallbackReason.AllowanceExceeded);
        long live = checked(currentLayers * PageBytes + retiringBytes);
        int target = GrowthPolicy.NextFor(currentLayers, MaxLayers, required);
        if (checked(live + target * PageBytes) <= PeakBytes) return new(target, ArtFallbackReason.None);
        if (checked(live + required * PageBytes) <= PeakBytes) return new(required, ArtFallbackReason.None);
        return new(required, ArtFallbackReason.PeakAllowanceExceeded);
    }
}
