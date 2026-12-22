using System.Text.Json;
using ClassicUO.Configuration;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Configuration
{
    public class ProfileCompatibilityTests
    {
        [Theory]
        [InlineData("{\"use_x_b_r\":false}", false)]
        [InlineData("{\"use_x_b_r\":true}", true)]
        public void Profile_With_UseXBR_Still_Loads(string json, bool expected) =>
            Load(json).UseXBR.Should().Be(expected);

        private static Profile Load(string json) => JsonSerializer.Deserialize(json, ProfileJsonContext.DefaultToUse.Profile);
    }
}
