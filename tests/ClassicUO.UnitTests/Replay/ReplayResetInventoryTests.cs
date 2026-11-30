#if CUO_DEVTOOLS
using System.IO;
using ClassicUO.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed class ReplayResetInventoryTests
{
    private sealed class NewOwner { internal static object Unreviewed = new(); }

    [Fact]
    public void NewStaticOwnerFieldRequiresAnExplicitResetDisposition()
    {
        Assert.Throws<InvalidDataException>(() => ReplayResetAudit.RequireStaticFields(typeof(NewOwner), ""));
        ReplayResetAudit.RequireStaticFields(typeof(NewOwner), "Unreviewed:System.Object");
    }

    [Fact]
    public void SessionResetInventoryMatchesCompiledOwners() => ReplayResetAudit.RequireInventory();
}
#endif
