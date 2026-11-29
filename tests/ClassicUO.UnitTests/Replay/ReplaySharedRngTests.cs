#if CUO_DEVTOOLS
using System;
using System.Linq;
using System.Reflection;
using ClassicUO.Utility;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed partial class ReplayOfflineHostTests
{
    [Fact]
    public void ReplayStartsFromDeclaredMainStreamWords()
    {
        var helper = typeof(RandomHelper).GetField("_state", BindingFlags.Static | BindingFlags.NonPublic);
        object previous = helper.GetValue(null);
        var declared = new RandomHelper.State(41, 42, 43, 44);
        try
        {
            helper.SetValue(null, declared);
            int[] expected = Enumerable.Range(0, 16).Select(_ => RandomHelper.GetValue()).ToArray();
            helper.SetValue(null, previous);
            var header = Header(0x1B);
            var main = header.RngStreams[0] with { S0 = 41, S1 = 42, S2 = 43, S3 = 44 };
            _host = new ClassicUO.Replay.ReplayOfflineHost(_world);
            _host.Begin(header with { RngStreams = new[] { main with { Id = 7, S0 = 99 }, main } });
            Assert.Equal(declared, helper.GetValue(null));
            Assert.Equal(expected, Enumerable.Range(0, 16).Select(_ => RandomHelper.GetValue()).ToArray());
            _host.End();
            Assert.Equal(previous, helper.GetValue(null));
        }
        finally { _host?.End(); helper.SetValue(null, previous); }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void ReplayRejectsAnUnavailableOrUnsupportedMainRng(int kind)
    {
        var header = Header(0x1B);
        var main = header.RngStreams[0];
        var streams = kind switch
        {
            0 => Array.Empty<Uo.Replay.ReplayRngStream>(),
            1 => new[] { main with { Id = 1 } },
            2 => new[] { main with { Algorithm = "unknown" } },
            3 => new[] { main with { S0 = 0, S1 = 0, S2 = 0, S3 = 0 } },
            _ => new[] { main, main }
        };
        _host = new ClassicUO.Replay.ReplayOfflineHost(_world);
        Assert.Throws<System.IO.InvalidDataException>(() => _host.Begin(header with { RngStreams = streams }));
        Assert.Null(ClassicUO.Replay.ReplayOfflineHost.Active);
    }

    [Fact]
    public void Rereview3_SharedSeedSourceMustBePreserved() =>
        ReplayCpuProbe.Run(typeof(ReplayOfflineHostTests), nameof(ProbeRereview3SharedRng));

    [Fact]
    public void Rereview3_UnseededNextLiveRandomMustBePreserved() =>
        ReplayCpuProbe.Run(typeof(ReplayOfflineHostTests), nameof(ProbeRereview3UnseededRng));

    public static void ProbeRereview3SharedRng()
    {
        using var fixture=new ReplayOfflineHostTests();
        fixture.CheckSharedSeedSource(true);
    }

    public static void ProbeRereview3UnseededRng()
    {
        using var fixture=new ReplayOfflineHostTests();
        fixture.CheckSharedSeedSource(false);
    }

    private void CheckSharedSeedSource(bool seeded)
    {
        const BindingFlags sf=BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
        RandomHelper.GetValue(); // previous live helper is already seeded
        var helper=typeof(RandomHelper).GetField("_state",sf);
        if(!seeded)helper.SetValue(null,Activator.CreateInstance(helper.FieldType));
        object previousHelper=helper.GetValue(null);
        Random.Shared.NextInt64();
        var local=typeof(Random).GetNestedTypes(BindingFlags.NonPublic)
            .SelectMany(t=>t.GetFields(sf)).Single(f=>f.Name=="t_random");
        object generator=local.GetValue(null);
        Assert.NotNull(generator);
        var words=generator.GetType().GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
        object[] original=words.Select(f=>f.GetValue(generator)).ToArray();
        string before=StaticStateFingerprint.Of(generator);
        long expectedNext=seeded ? Random.Shared.NextInt64() : RandomHelper.GetValue();
        for(int i=0;i<words.Length;i++) words[i].SetValue(generator,original[i]);
        helper.SetValue(null,previousHelper);
        try
        {
            Start(0x1B,0x65); Enter();
            _host.Dispatch(new byte[]{0x65,0,10,20},2);
            _host.End();
            Assert.Equal(previousHelper,helper.GetValue(null));
            Assert.Same(generator, local.GetValue(null));
            Assert.Equal(original, words.Select(f => f.GetValue(generator)).ToArray());
            string after=StaticStateFingerprint.Of(generator);
            long actualNext=seeded ? Random.Shared.NextInt64() : RandomHelper.GetValue();
            Console.WriteLine($"HELPER RESTORED: True; seeded={seeded}; Random.Shared {generator.GetType().FullName}: {before}->{after}; expected next {expectedNext}, actual next {actualNext}");
            Assert.Equal(before,after); // desired isolation assertion; expected to expose the seed-source leak
            Assert.Equal(expectedNext, actualNext);
        }
        finally
        {
            _host?.End();
            for(int i=0;i<words.Length;i++)words[i].SetValue(generator,original[i]);
            helper.SetValue(null,previousHelper);
        }
    }
}
#endif
