#if CUO_DEVTOOLS
using System;
using System.Reflection;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Replay;
using Uo.Replay;
using Xunit;
namespace ClassicUO.UnitTests.Replay;
public sealed partial class ReplaySessionTests
{
    [Fact]
    public void ReviewPinnedProfileMustDetermineTurnDeadline()
    {
        using var fixture = new SessionFixture(); fixture.InstallFootprint();
        var recording = Recording(normalized: true);
        bool previous = MovementSpeed.FastRotation;
        try
        {
            ReplayInputDigest first = default;
            long firstDeadline = 0;
            foreach (bool ambient in new[] { false, true })
            {
                MovementSpeed.FastRotation = ambient;
                using var session = new ReplaySession();
                session.Reset(recording.Header, recording.Options(1)); session.Reach(recording.Selector);
                Assert.False(ProfileManager.CurrentProfile.FastRotation);
                var input = session.CaptureInput();
                if (ambient) Assert.Equal(first, input); else first = input;
                ApplyAction(session.Actions, 100, new(ReplayActionKind.Turn, 0, 0, 0, 1, 0, 2, 0, 0, 0));
                long deadline = session.World.Player.Walker.LastStepRequestTime;
                Console.WriteLine($"ambient={ambient} pinned={ProfileManager.CurrentProfile.FastRotation} deadline={deadline}");
                if (ambient) Assert.Equal(firstDeadline, deadline); else firstDeadline = deadline;
            }
        }
        finally { MovementSpeed.FastRotation = previous; }
    }

    [Fact]
    public void ReviewLookHoldDecisionMustAffectSemanticDigest()
    {
        using var fixture = new SessionFixture(); var recording = Recording();
        using var session = new ReplaySession(); session.Reset(recording.Header, recording.Options(1)); session.Reach(recording.Selector);
        var cache = session.World.Player.FrameCache ??= MobileFrameCache.Rent();
        var hold = typeof(MobileSpriteExtract).GetMethod("HoldLook", BindingFlags.NonPublic | BindingFlags.Static);
        cache.HoldSince = Time.Ticks; cache.HoldCapped = false;
        Assert.True((bool)hold.Invoke(null, new object[] { cache }));
        var before = session.CaptureInput();
        cache.HoldCapped = true;
        Assert.False((bool)hold.Invoke(null, new object[] { cache }));
        var after = session.CaptureInput();
        Assert.NotEqual(before, after);
    }
}
#endif
