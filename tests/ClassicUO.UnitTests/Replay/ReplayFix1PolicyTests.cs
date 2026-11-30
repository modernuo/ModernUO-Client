#if CUO_DEVTOOLS
using System;
using System.Linq;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.Managers;
using ClassicUO.Replay;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed partial class ReplaySessionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RecordedMovementPolicyResetsAndRestoresBothPriorValues(bool prior, bool pinned)
    {
        using var fixture = new SessionFixture();
        var source = Recording();
        var header = source.Header with { Profile = source.Header.Profile.Select(v => v.Key == "FastRotation" ? v with { Value = pinned ? "true" : "false" } : v).ToArray() };
        source = RewriteHeader(source, header);
        bool original = MovementSpeed.FastRotation;
        float originalScale = UIManager.ContainerScale;
        try
        {
            MovementSpeed.FastRotation = prior;
            UIManager.ContainerScale = .73f;
            using (var session = new ReplaySession())
            {
                for (ulong generation = 1; generation <= 2; generation++)
                {
                    session.Reset(source.Header, source.Options(generation)); session.Reach(source.Selector);
                    Assert.Equal(pinned, MovementSpeed.FastRotation);
                    Assert.Equal(ProfileManager.CurrentProfile.ContainersScale / 100f, UIManager.ContainerScale);
                    MovementSpeed.FastRotation = !pinned;
                }
            }
            Assert.Equal(prior, MovementSpeed.FastRotation);
            Assert.Equal(.73f, UIManager.ContainerScale);
        }
        finally { MovementSpeed.FastRotation = original; UIManager.ContainerScale = originalScale; }
    }

    [Fact]
    public void ProfileActionsUpdateEffectiveMovementAndContainerPolicy()
    {
        using var fixture = new SessionFixture(); var source = Recording();
        using var session = new ReplaySession(); session.Reset(source.Header, source.Options(1)); session.Reach(source.Selector);
        uint rotation = (uint)Array.FindIndex(source.Header.Profile, v => v.Key == "FastRotation");
        uint scale = (uint)Array.FindIndex(source.Header.Profile, v => v.Key == "ContainersScale");
        Assert.NotEqual(uint.MaxValue, rotation); Assert.NotEqual(uint.MaxValue, scale);
        foreach (bool enabled in new[] { true, false })
        {
            ApplyAction(session.Actions, enabled ? 100UL : 101UL, new(ReplayActionKind.Profile, 0, 0, 0, rotation, 0, enabled ? 1 : 0, 0, 0, 0));
            Assert.Equal(enabled, MovementSpeed.FastRotation);
            Assert.Equal(enabled ? Constants.TURN_DELAY_FAST : Constants.TURN_DELAY, MovementSpeed.TurnDelay);
        }
        ApplyAction(session.Actions, 102, new(ReplayActionKind.Profile, 0, 0, 0, scale, 0, 125, 0, 0, 0));
        Assert.Equal(1.25f, UIManager.ContainerScale);
    }

    private static SessionRecording RewriteHeader(SessionRecording source, ReplayHeader header)
    {
        using var input = new System.IO.MemoryStream(source.Bytes, false);
        using var reader = ReplayReader.Open(input, new());
        using var output = new System.IO.MemoryStream();
        using (var writer = new ReplayWriter(output, header, new()))
        {
            while (reader.ReadNext(out var e)) writer.Append(e);
            writer.Complete();
        }
        byte[] bytes = output.ToArray();
        return source with { Header = header, Bytes = bytes, Selector = source.Selector with { RecordingSha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)) } };
    }
}
#endif
