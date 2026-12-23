#if CUO_DEVTOOLS
using System;
using System.Linq;
using System.Reflection;
using ClassicUO.Game;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Replay;
using ClassicUO.Utility;
using ClassicUO.UnitTests.Network.Packets;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed partial class ReplayOfflineHostTests
{
    [Fact]
    public void Rereview3_SeededAndUnseededRngAndParserAllExits() =>
        ReplayCpuProbe.Run(typeof(ReplayOfflineHostTests), nameof(ProbeRereview3Owners));

    public static void ProbeRereview3Owners()
    {
        for (int fault=0; fault<=5; fault++)
        foreach (bool seeded in new[] { false, true })
        {
            using var fixture = new ReplayOfflineHostTests();
            fixture.CheckRereview3Owners(fault, seeded);
        }
    }

    private void CheckRereview3Owners(int fault, bool seeded)
    {
        const BindingFlags sf=BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
        const BindingFlags inf=BindingFlags.Instance|BindingFlags.NonPublic;
        var rng=typeof(RandomHelper).GetField("_state",sf);
        object originalRng=rng.GetValue(null);
        var parser=typeof(GumpLayout).GetFields(sf).Where(f=>!f.IsLiteral).ToArray();
        object[] originalParser=parser.Select(f=>f.GetValue(null)).ToArray();
        var clear=typeof(World).GetField("_effectManager",inf);
        object manager=clear.GetValue(_world),scene=null,queue=null;
        FieldInfo qf=null;
        try
        {
            object state=Activator.CreateInstance(rng.FieldType);
            if(seeded)
            {
                ulong word=101;
                foreach(var f in rng.FieldType.GetFields(BindingFlags.Instance|sf)) f.SetValue(state,word++);
            }
            rng.SetValue(null,state);
            GumpLayout.Parse("{ page 3 }{ button 11 22 33 44 1 0 8 }");
            object[] saved=parser.Select(f=>f.GetValue(null)).ToArray();
            string[] content=saved.Select(x=>StaticStateFingerprint.Of(x)).ToArray();
            _host=new ReplayOfflineHost(_world);
            if(fault==5)
            {
                var header=Header(0x1B);
                Assert.Throws<OverflowException>(()=>_host.Begin(header with { Geometry=header.Geometry with { Width=uint.MaxValue } }));
            }
            else
            {
                Start(0x1B,0xB0,0x11); Enter();
                RandomHelper.GetValue();
                _host.Dispatch(ServerGump(Player,99,"{ page 0 }{ button 1 2 3 4 1 0 7 }"),2);
                Assert.NotEqual(state,rng.GetValue(null));
                for(int i=0;i<parser.Length;i++)
                {
                    Assert.NotSame(saved[i],parser[i].GetValue(null));
                    Assert.Equal(content[i],StaticStateFingerprint.Of(saved[i]));
                }
                if(fault==1) Assert.Throws<System.IO.InvalidDataException>(()=>_host.Dispatch(new PacketBuilder(0x11,true).Build(),3));
                scene=_seam.Game.Scene; qf=scene.GetType().GetField("_useItemQueue",inf); queue=qf.GetValue(scene);
                if(fault is 2 or 4) clear.SetValue(_world,null);
                if(fault is 3 or 4) qf.SetValue(scene,null);
            }
            var error=Xunit.Record.Exception(()=>_host.End());
            if(fault is 2 or 3 or 4) Assert.NotNull(error); else Assert.Null(error);
            Assert.Equal(state,rng.GetValue(null));
            for(int i=0;i<parser.Length;i++)
            {
                Assert.Same(saved[i],parser[i].GetValue(null));
                Assert.Equal(content[i],StaticStateFingerprint.Of(saved[i]));
            }
            _host.End(); _host.Dispose();
            Console.WriteLine($"RESTORE PASS: fault={fault}, seeded={seeded}, exact RNG value and parser reference/content");
        }
        finally
        {
            clear.SetValue(_world,manager); if(scene!=null)qf.SetValue(scene,queue);
            _host?.End(); rng.SetValue(null,originalRng);
            for(int i=0;i<parser.Length;i++)parser[i].SetValue(null,originalParser[i]);
        }
    }
}
#endif
