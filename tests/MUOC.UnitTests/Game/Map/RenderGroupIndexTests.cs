using Xunit;

namespace MUOC.UnitTests.Game.Map;

public class RenderGroupIndexTests
{
    [Fact]
    public void Explicit_group_directory_exists_before_any_consumer_can_group_neighbours()
        => Assert.NotNull(typeof(MUOC.Game.World).Assembly.GetType("MUOC.Game.Map.RenderGroupIndex"));
}
