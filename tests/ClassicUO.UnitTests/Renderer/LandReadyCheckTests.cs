#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.Reflection;
using ClassicUO.Game;
using ClassicUO.Game.Map;
using ClassicUO.Rendering.Diagnostics;
using Xunit;

namespace ClassicUO.UnitTests.Renderer;

[Collection("AnimationRolls")]
public sealed class LandReadyCheckTests
{
    [Fact]
    public void CapReleaseIsCountedOnceAndExpiredHoldsAreRejected()
    {
        var lines = new List<string>();
        var check = new LandReadyCheck(true, lines.Add);
        void Frame(uint now, bool held, bool release = false)
        {
            check.BeginFrame();
            check.ObserveResident(1, 1, null, null, true);
            check.ObserveDecision(true, 1, held, now, now, release);
        }
        Frame(100, true);
        Frame(349, true);
        Frame(350, false, true);
        Assert.Equal(0, check.Mismatches);
        Assert.Contains(lines, l => l.Contains("cap_releases=1") && l.Contains("mismatches=0"));
        Frame(366, false);
        Assert.Equal(0, check.Mismatches);
        Frame(382, true); // an expired episode may not restart its hold
        Assert.Equal(1, check.Mismatches);
        Frame(398, false, true); // or count expiry on every pending frame
        Assert.Equal(2, check.Mismatches);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ReplayScheduleCountsPendingEvenWhenOrdinaryLoadingIsSynchronous(bool incremental, bool replaySchedule)
    {
        var check = new LandReadyCheck(true, _ => { });
        bool queues = incremental || replaySchedule;
        check.BeginFrame();
        check.ObserveResident(1, 1, null, null, queues);
        check.ObserveDecision(true, queues ? 1 : 0, queues, 1);
        Assert.Equal(0, check.Mismatches);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndependentResidentSlotsCheckReadyPendingAndOutOfMapLookups(bool enabled)
    {
        var world = new World();
        var map = new Map(world, 0, 2, 2);
        var resident = Chunk.Create(world, 0, 0);
        var slots = (Chunk[])typeof(Map).GetField("_terrainChunks", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(map)!;
        slots[0] = resident;
        var lines = new List<string>();
        var check = new LandReadyCheck(true, lines.Add);
        try
        {
            check.BeginFrame();
            check.ObserveLookup(map, 0, 0, resident);
            check.ObserveLookup(map, 0, 1, null);
            check.ObserveLookup(map, -1, 0, null);
            check.ObserveDecision(enabled, 1, enabled, 1);
            Assert.Equal(0, check.Mismatches);
            Assert.Contains(lines, l => l.Contains("mismatches=0"));

            resident.ArtPending = true;
            check.BeginFrame();
            check.ObserveLookup(map, 0, 0, null);
            check.ObserveDecision(enabled, 1, enabled, 2);
            Assert.Equal(0, check.Mismatches);
            check.ObserveLookup(map, 0, 0, resident); // returning an unpublished resident is wrong
            Assert.Equal(1, check.Mismatches);
            check.ObserveDecision(enabled, 0, false, 3); // counter cannot conceal it
            Assert.Equal(2, check.Mismatches);
        }
        finally
        {
            slots[0] = null;
            resident.Destroy();
            map.Destroy();
        }
    }
}
#endif
