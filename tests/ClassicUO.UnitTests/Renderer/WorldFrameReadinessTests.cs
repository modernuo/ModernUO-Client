using ClassicUO.Renderer;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

public class WorldFrameReadinessTests
{
    [Fact]
    public void OnlyLookupsInsideCandidateAffectReadinessAndNextFrameStartsFresh()
    {
        WorldFrameReadiness.Miss(); // speculative work outside a candidate
        WorldFrameReadiness.Begin();
        Assert.False(WorldFrameReadiness.Incomplete);
        WorldFrameReadiness.Miss(); // required async direction / retained substitute
        Assert.False(WorldFrameReadiness.End());
        WorldFrameReadiness.Begin();
        Assert.True(WorldFrameReadiness.End()); // intentionally absent/no-draw entries do not call Miss
        Assert.False(WorldFrameReadiness.Active);
    }
}
