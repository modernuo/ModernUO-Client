#if CUO_DEVTOOLS
using System;
using ClassicUO.Ecs;
using ClassicUO.Game;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Ecs;

[Collection("LookPrefetch")]
public partial class DynamicSpriteTests
{
    [Fact]
    public void ReplayIdentityFollowsRealEmissionHoldAndCompletion()
    {
        using var clock = new ReplayClock(ReplayClockTests.Header(), ReplayClockMode.Replay);
        WithHold(true, () =>
        {
            var (anims, tables) = AnimFixture(5);
            var entity = MobileCase(new WorldMirror(), "equipped");
            var pages = new FakeResidency();
            var extract = new MobileSpriteExtract(anims) { PageResidency = pages };
            var cache = new MobileFrameCache { SelectValid = true, SelectGen = 1 };
            var first = EmitCached(extract, in tables, entity, cache);
            Assert.NotEmpty(first); Assert.True(cache.EverComplete);
            var identity = cache.ReplayPresentedLook;
            Assert.NotEqual(default, identity);
            Turn(entity, cache); pages.AllMissing = true;
            AssertSameInstances(first, EmitCached(extract, in tables, entity, cache), "recorded hold");
            Assert.Equal(identity, cache.ReplayPresentedLook); Assert.NotEqual(0u, cache.HoldSince);
            pages.AllMissing = false; cache.SelectGen++;
            EmitCached(extract, in tables, entity, cache);
            Assert.NotEqual(identity, cache.ReplayPresentedLook); Assert.Equal(0u, cache.HoldSince);

            var bytes = new ReplayCanonicalBuffer(256);
            ReplayMobileLook.Write(bytes, cache); var before = bytes.Written.ToArray();
            cache.Invalidate(); bytes.Clear(); ReplayMobileLook.Write(bytes, cache);
            Assert.NotEqual(before, bytes.Written.ToArray());
        });
    }
}
#endif
