namespace ClassicUO.Renderer;

/// <summary>Readiness transaction for a cold renderer; speculative pending work is never an input.</summary>
public sealed class WorldRecovery
{
    public bool Active { get; private set; }
    public bool Loading { get; private set; }
    public int AllocationFailures { get; private set; }
    long _since;
    bool _wasLoading;

    public void Begin(long nowMs, bool haveFrame)
    {
        Active = true;
        Loading = !haveFrame;
        AllocationFailures = 0;
        _since = nowMs;
    }

    public void Resize() { if (Active) Loading = true; }

    public bool AllocationFailed()
    {
        Loading = true;
        return ++AllocationFailures < 2;
    }

    public bool EndAttempt(bool complete, long nowMs)
    {
        if (complete) { _wasLoading = Loading; Active = Loading = false; return true; }
        if (nowMs - _since >= DeadlineMs) Loading = true;
        return false;
    }

    /// <summary>The frame of the attempt that ended it was lost: as if that attempt had not been complete, with a new deadline.</summary>
    public void Reopen(long nowMs)
    {
        Active = true;
        _since = nowMs;
        Loading = _wasLoading;
    }

    // Kept independent of Uo.Render: the host supplies the art policy's recovery deadline.
    public int DeadlineMs { get; set; } = 1500;
}
