using ClassicUO.Utility.Logging;
using Xunit;

namespace ClassicUO.UnitTests.Utility
{
    public class WarnOnceTests
    {
        // sites 6 and 7 are used by no production caller, so parallel tests don't race on them
        [Fact]
        public void FirstWarn_OncePerKey()
        {
            Log.ResetWarnOnce(6);
            Assert.True(Log.FirstWarn(6, 5));
            Assert.False(Log.FirstWarn(6, 5));
            Assert.True(Log.FirstWarn(6, 6));
            Log.ResetWarnOnce(6);
        }

        [Fact]
        public void FloodingSite_IsBounded_AndDoesNotStarveOthers()
        {
            Log.ResetWarnOnce(7);
            Log.ResetWarnOnce(5);
            int fresh = 0;

            for (uint k = 0; k < 5000; k++)
            {
                if (Log.FirstWarn(7, k))
                {
                    fresh++;
                }
            }

            Assert.Equal(128, fresh);
            Assert.Equal(5000 - 128, Log.WarnSuppressed(7));
            Assert.True(Log.FirstWarn(5, 1));
            Log.ResetWarnOnce(7);
            Log.ResetWarnOnce(5);
        }
    }
}
