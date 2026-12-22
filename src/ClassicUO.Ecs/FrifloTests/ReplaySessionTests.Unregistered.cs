#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Threading;
using ClassicUO.Renderer;
using ClassicUO.Utility;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Network;
using ClassicUO.Replay;
using ClassicUO.UnitTests.TestSupport;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

// The library takes components of any type; the own store's component types are a closed set, so its records cannot hold one
// the replay codec does not know.
public sealed partial class ReplaySessionTests
{
    private struct UnregisteredReplayComponent : ClassicUO.Ecs.IRecordData { public long Timer; }

    [Fact]
    public void UnknownRequiredSemanticComponentRejected()
    {
        using var fixture = new SessionFixture();
        var recording = Recording();
        using var session = new ReplaySession();
        session.Reset(recording.Header, recording.Options(1)); session.Reach(recording.Selector);
        Assert.True(session.World.Player.TryRecord(out var entity));
        Records.Set(entity, new UnregisteredReplayComponent { Timer = 19 });
        Assert.Throws<InvalidDataException>(() => Capture(session));
    }
}
#endif
