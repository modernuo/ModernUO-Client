using ClassicUO.Utility.Logging;
using Xunit;

namespace ClassicUO.UnitTests.Utility
{
    public class WarnOnceTests
    {
        [Fact]
        public void FirstWarn_OncePerKey_AndBounded()
        {
            Log.ResetWarnOnce();
            Assert.True(Log.FirstWarn(1, 5));
            Assert.False(Log.FirstWarn(1, 5));
            Assert.True(Log.FirstWarn(2, 5));

            int fresh = 0;

            for (uint k = 100; k < 5000; k++)
            {
                if (Log.FirstWarn(9, k))
                {
                    fresh++;
                }
            }

            Assert.True(fresh <= 512);
            Log.ResetWarnOnce();
        }
    }
}
