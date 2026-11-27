using Xunit;

namespace ClassicUO.UnitTests.Game.Map;

public class RenderGroupIndexTests
{
    [Fact]
    public void Explicit_group_directory_exists_before_any_consumer_can_group_neighbours()
        => Assert.NotNull(typeof(ClassicUO.Game.World).Assembly.GetType("ClassicUO.Game.Map.RenderGroupIndex"));
}
