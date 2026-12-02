#if MUOC_DEVTOOLS
namespace Uo.Render.Diagnostics;

public readonly record struct TieCheckCounts(long Frames, long Observations, long Mismatches, long EqualKeyIdentities);

/// <summary>Frame deltas, split by actual encoding; raw transition mismatches are retained.</summary>
public struct TieCheckAccounting
{
    public TieCheckCounts Off, Transition, EffectiveOn, Interval;
    private byte _mode;
    private bool _started;
    public string Category => _mode == 2 ? "effective-on" : _mode == 1 ? "transition" : "off";
    private static TieCheckCounts Add(in TieCheckCounts a, in TieCheckCounts b) =>
        new(a.Frames + b.Frames, a.Observations + b.Observations, a.Mismatches + b.Mismatches,
            a.EqualKeyIdentities + b.EqualKeyIdentities);

    public void Record(bool requested, bool effective, long observations, long mismatches, long equalKeyIdentities)
    {
        byte mode = effective ? (byte)2 : requested ? (byte)1 : (byte)0;
        if (!_started || mode != _mode) Interval = default;
        _started = true;
        _mode = mode;
        var delta = new TieCheckCounts(1, observations, mismatches, equalKeyIdentities);
        Interval = Add(in Interval, in delta);
        if (mode == 2) EffectiveOn = Add(in EffectiveOn, in delta);
        else if (mode == 1) Transition = Add(in Transition, in delta);
        else Off = Add(in Off, in delta);
    }
}
#endif
