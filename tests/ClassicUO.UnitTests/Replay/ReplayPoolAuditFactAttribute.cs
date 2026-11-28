#if CUO_DEVTOOLS
using Xunit;

namespace ClassicUO.UnitTests.Replay;

// The dedicated gate variant includes shared-facade auditing without changing ordinary client IL.
internal sealed class ReplayPoolAuditFactAttribute : FactAttribute
{
    public ReplayPoolAuditFactAttribute()
    {
#if !CUO_REPLAY_POOL_AUDIT
        Skip = "Replay pool gate requires -p:CuoReplayPoolAudit=true";
#endif
    }
}
#endif
