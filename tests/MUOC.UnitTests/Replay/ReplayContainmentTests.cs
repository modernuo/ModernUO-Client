using MUOC.Configuration;
using Mono.Cecil;
using Xunit;

namespace MUOC.UnitTests.Replay;

public class ReplayContainmentTests
{
    [Fact]
    public void ReplayContractsFollowClientBuildVariant()
    {
        using var module = ModuleDefinition.ReadModule(typeof(Settings).Assembly.Location);
#if MUOC_DEVTOOLS
        Assert.Contains(module.AssemblyReferences, x => x.Name == "Uo.Replay");
        Assert.Contains(module.Types, x => x.FullName == "MUOC.Replay.ReplaySceneManifest");
#else
        Assert.DoesNotContain(module.AssemblyReferences, x => x.Name == "Uo.Replay");
        Assert.DoesNotContain(module.Types, x => x.Namespace == "MUOC.Replay");
#endif
    }
}
