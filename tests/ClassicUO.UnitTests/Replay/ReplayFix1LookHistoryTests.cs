#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Reflection;
using ClassicUO.Game;
using ClassicUO.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed partial class ReplaySessionTests
{
    [Theory]
    [InlineData("HoldSince")]
    [InlineData("HoldCapped")]
    [InlineData("FirstSightSince")]
    [InlineData("FirstSightCapped")]
    [InlineData("EverComplete")]
    [InlineData("EmitIncomplete")]
    public void MobileLookHistoryChangesDigestAndBlocksPrepareMutation(string field)
    {
        using var fixture = new SessionFixture(); var source = Recording(skipped: false);
        using var session = new ReplaySession();
        int draws = 0;
        session.Reset(source.Header, source.Options(1) with
        {
            Prepare = (owner, _) =>
            {
                var cache = owner.World.Player.FrameCache ??= MobileFrameCache.Rent();
                var before = owner.CaptureInput();
                var member = typeof(MobileFrameCache).GetField(field);
                member.SetValue(cache, member.FieldType == typeof(bool) ? true : member.FieldType == typeof(byte) ? (object)(byte)1 : 123u);
                Assert.NotEqual(before, owner.CaptureInput());
                return true;
            },
            Draw = (_, _) => draws++
        });
        var error = Assert.Throws<InvalidDataException>(() => session.Reach(source.Selector));
        Assert.Contains("preparation advanced semantic state", error.Message);
        Assert.Equal(0, draws);
    }

    [Fact]
    public void MobileCacheReuseClearsLookHoldAndFirstSightHistory()
    {
        using var clock = new ReplayClock(ReplayClockTests.Header(), ReplayClockMode.Replay);
        var cache = MobileFrameCache.Rent();
        cache.HoldSince = cache.FirstSightSince = 123;
        cache.HoldCapped = cache.FirstSightCapped = cache.EverComplete = true;
        cache.EmitIncomplete = 2;
        MobileFrameCache.Return(cache);
        Assert.Equal(0u, cache.HoldSince); Assert.Equal(0u, cache.FirstSightSince);
        Assert.False(cache.HoldCapped); Assert.False(cache.FirstSightCapped); Assert.False(cache.EverComplete);
        Assert.Equal(0, cache.EmitIncomplete);
    }

    [Fact]
    public void PresentedLookIdentitySurvivesHoldAndChangesThePrepareDigest()
    {
        using var fixture = new SessionFixture(); var source = Recording();
        using var session = new ReplaySession(); var options = source.Options(1);
        session.Reset(source.Header, options with { Policy = options.Policy with { Mode = ReplayPlaybackMode.Parity } }); session.Reach(source.Selector);
        var cache = session.World.Player.FrameCache ??= MobileFrameCache.Rent();
        var extract = new MobileSpriteExtract(Client.Game.UO.FileManager.Animations);
        var before = session.CaptureInput();
        StoreLook(extract, cache, false, 0x190);
        var first = session.CaptureInput();
        Assert.NotEqual(before, first);
        StoreLook(extract, cache, true, 0x190);
        Assert.True(first.SameSemanticInput(session.CaptureInput()));
        var oldLook = cache.ReplayPresentedLook;
        StoreLook(extract, cache, false, 0x191);
        Assert.NotEqual(first, session.CaptureInput());
        cache.ActivatePosePick(true); // replaying the old retained Legacy look must restore its identity.
        Assert.Equal(oldLook, cache.ReplayPresentedLook);
        Assert.NotEqual(first, session.CaptureInput()); // the alternate retained look still affects a later renderer action.
    }

    private static void StoreLook(MobileSpriteExtract extract, MobileFrameCache cache, bool legacy, ushort body)
    {
        const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
        var sprites = (DynamicSprite[])typeof(MobileSpriteExtract).GetField("_sel", fields).GetValue(extract);
        sprites[0] = new DynamicSprite { Kind = DynamicSpriteKind.Animation, Body = body, Id = body, Frame = 2, X = 10, Y = 20, SrcH = 40 };
        typeof(MobileSpriteExtract).GetField("_selCount", fields).SetValue(extract, 1);
        typeof(MobileSpriteExtract).GetMethod("StorePosePick", fields).Invoke(extract, new object[] { cache, 10, 20, legacy, false });
    }

    [Fact]
    public void LookHistoryIsReproducedByDrawnPrefixAcrossArms()
    {
        using var fixture = new SessionFixture(); fixture.InstallFootprint(); var source = DrawHistoryRecording();
        var expected = new System.Collections.Generic.List<ReplayInputDigest>();
        using var session = new ReplaySession();
        for (ulong arm = 1; arm <= 2; arm++)
        {
            var options = source.Options(arm);
            var extract = new MobileSpriteExtract(Client.Game.UO.FileManager.Animations);
            bool legacy = arm == 2;
            session.Reset(source.Header, options with { Policy = options.Policy with { Mode = ReplayPlaybackMode.Parity,
                Renderer = legacy ? Uo.Replay.ReplayRenderer.Legacy : Uo.Replay.ReplayRenderer.Gpu }, Prepare = (_, _) => true, Draw = (owner, schedule) =>
            {
                var cache = owner.World.Player.FrameCache ??= MobileFrameCache.Rent();
                if (schedule.DrawCount == 1)
                {
                    typeof(MobileSpriteExtract).GetMethod("FirstSightWait", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { cache });
                    StoreLook(extract, cache, legacy, 0x190);
                    typeof(MobileSpriteExtract).GetMethod("LookComplete", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { cache });
                    Assert.True(cache.EverComplete);
                }
                else if (schedule.DrawCount == 3)
                {
                    var retained = cache.ReplayPresentedLook;
                    Assert.True((bool)typeof(MobileSpriteExtract).GetMethod("HoldLook", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { cache }));
                    cache.ActivatePosePick(legacy);
                    Assert.Equal(retained, cache.ReplayPresentedLook); Assert.NotEqual(0u, cache.HoldSince);
                }
                else
                {
                    StoreLook(extract, cache, legacy, 0x191);
                    typeof(MobileSpriteExtract).GetMethod("LookComplete", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { cache });
                    Assert.Equal(0u, cache.HoldSince);
                }
            } });
            using var stream = new MemoryStream(source.Bytes, false); using var reader = Uo.Replay.ReplayReader.Open(stream, new());
            int frame = 0;
            while (reader.ReadNext(out var e))
            {
                if (e.Kind == Uo.Replay.ReplayEventKind.EndWorld) break;
                session.Apply(e);
                if (e.Kind != Uo.Replay.ReplayEventKind.FrameEnd) continue;
                var digest = session.CaptureInput();
                if (arm == 1) expected.Add(digest); else Assert.True(expected[frame].SameSemanticInput(digest));
                frame++;
            }
            Assert.Equal(5, frame);
        }
    }

    [Fact]
    public void WarmLookIdentityAndHistoryCaptureAllocateNothing()
    {
        var records = new[] { new DynamicSprite { Body = 0x190, Id = 3, SrcH = 40 } };
        var kinds = new byte[1]; var adds = new float[1];
        var bytes = new ReplayCanonicalBuffer(256); var cache = new MobileFrameCache();
        ClassicUO.UnitTests.TestSupport.AllocationAssert.Zero(() =>
        {
            cache.ReplayPresentedLook = ReplayMobileLook.Capture(records, kinds, adds, 0, 0);
            bytes.Clear(); ReplayMobileLook.Write(bytes, cache);
        });
    }

    [Fact]
    public void PrepareCannotInvalidateTheRetainedLook()
    {
        using var fixture = new SessionFixture(); var source = Recording(skipped: false);
        using var session = new ReplaySession(); int draws = 0;
        session.Reset(source.Header, source.Options(1) with
        {
            Prepare = (owner, _) => { owner.World.Player.FrameCache.Invalidate(); return true; },
            Draw = (_, _) => draws++
        });
        using var stream = new MemoryStream(source.Bytes, false); using var reader = Uo.Replay.ReplayReader.Open(stream, new());
        while (reader.ReadNext(out var e))
        {
            if (e.Kind != Uo.Replay.ReplayEventKind.DrawBoundary) { session.Apply(e); continue; }
            var cache = session.World.Player.FrameCache ??= MobileFrameCache.Rent();
            StoreLook(new MobileSpriteExtract(Client.Game.UO.FileManager.Animations), cache, false, 0x190);
            cache.EmitValid = true; cache.Count = 1;
            // ReplayEvent is a ref struct, so materialize the payload for the assertion delegate.
            var payload = e.Payload.ToArray(); ulong sequence = e.Sequence, time = e.TimeUs, frame = e.FrameId;
            var error = Assert.Throws<InvalidDataException>(() => session.Apply(new Uo.Replay.ReplayEvent(
                Uo.Replay.ReplayEventKind.DrawBoundary, sequence, time, frame, Uo.Replay.ReplayPhase.Draw, payload)));
            Assert.Contains("preparation advanced semantic state", error.Message); Assert.Equal(0, draws);
            return;
        }
        Assert.Fail("recording had no draw boundary");
    }

    [Fact]
    public void ExactLookHistoryRetainsBackendAvailability()
    {
        var hash = new ReplayHash(1, 2, 3, 4);
        var emitOnly = new MobileFrameCache { ReplayPresentedLook = hash, ReplayEmitLook = hash, EmitValid = true, Count = 1 };
        var legacyOnly = new MobileFrameCache { ReplayPresentedLook = hash, ReplayLegacyLook = hash, LegacyValid = true, LegacyCount = 1 };
        var both = new MobileFrameCache { ReplayPresentedLook = hash, ReplayEmitLook = hash, ReplayLegacyLook = hash,
            EmitValid = true, LegacyValid = true, Count = 1, LegacyCount = 1 };
        var bytes = new ReplayCanonicalBuffer(256);
        ReplayMobileLook.Write(bytes, emitOnly); var first = bytes.Written.ToArray();
        bytes.Clear(); ReplayMobileLook.Write(bytes, legacyOnly);
        Assert.NotEqual(first, bytes.Written.ToArray());
        bytes.Clear(); ReplayMobileLook.Write(bytes, both);
        Assert.NotEqual(first, bytes.Written.ToArray());
    }

    [Fact]
    public void InactiveCacheResetKeepsLiveHistory()
    {
        Assert.False(ClassicUO.Utility.ReplayClockSource.Active);
        var cache = new MobileFrameCache { FirstSightSince = 123, HoldCapped = true, FirstSightCapped = true, EverComplete = true };
        cache.Reset();
        Assert.Equal(123u, cache.FirstSightSince);
        Assert.True(cache.HoldCapped); Assert.True(cache.FirstSightCapped); Assert.True(cache.EverComplete);
    }
}
#endif
