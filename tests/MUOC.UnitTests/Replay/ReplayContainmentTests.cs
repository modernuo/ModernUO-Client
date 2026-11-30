using MUOC.Configuration;
using MUOC.Utility;
using System.Linq;
using Mono.Cecil;
using Xunit;

namespace MUOC.UnitTests.Replay;

public class ReplayContainmentTests
{
    [Fact]
    public void SharedClockAdaptersAndRngCodecFollowBuildVariant()
    {
#if MUOC_DEVTOOLS
        const bool expected = true;
#else
        const bool expected = false;
#endif
        using var utility = ModuleDefinition.ReadModule(typeof(RandomHelper).Assembly.Location);
        using var gpu = ModuleDefinition.ReadModule(typeof(Uo.Render.WorldRenderer).Assembly.Location);
        Assert.Equal(expected, utility.GetType("MUOC.Utility.ReplayClockSource") != null);
        Assert.Equal(expected, gpu.GetType("Uo.Render.ReplayRenderClock") != null);
        var random = utility.GetType("MUOC.Utility.RandomHelper");
        Assert.Equal(expected, random.Methods.Any(m => m.Name == "ExportState"));
        Assert.Equal(expected, random.Methods.Any(m => m.Name == "ImportState"));
    }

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
