#if MUOC_DEVTOOLS
using Xunit;

namespace MUOC.UnitTests.Replay;

// The dedicated gate variant includes shared-facade auditing without changing ordinary client IL.
internal sealed class ReplayPoolAuditFactAttribute : FactAttribute
{
    public ReplayPoolAuditFactAttribute()
    {
#if !MUOC_REPLAY_POOL_AUDIT
        Skip = "Replay pool gate requires -p:MuocReplayPoolAudit=true";
#endif
    }
}
#endif
