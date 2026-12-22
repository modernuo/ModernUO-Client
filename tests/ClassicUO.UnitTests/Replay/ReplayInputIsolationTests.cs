#if CUO_DEVTOOLS
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Input;
using ClassicUO.Replay;
using ClassicUO.UnitTests.Network.Packets;
using Uo.Replay;
using Xunit;

namespace ClassicUO.UnitTests.Replay;

public sealed partial class ReplayOfflineHostTests
{
    [Theory]
    [InlineData(false, 0)] [InlineData(true, 0)]
    [InlineData(false, 1)] [InlineData(true, 1)]
    [InlineData(false, 2)] [InlineData(true, 2)]
    [InlineData(false, 3)] [InlineData(true, 3)]
    [InlineData(false, 4)] [InlineData(true, 4)]
    [InlineData(false, 5)] [InlineData(true, 5)]
    public void InputOwnersRestoreThroughAllExitPaths(bool previous, int fault)
    {
        var fields = new[] { typeof(Mouse), typeof(Keyboard) }
            .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            .Where(f => !f.IsLiteral && !f.IsInitOnly).ToArray();
        object[] original = fields.Select(f => f.GetValue(null)).ToArray();
        var clear = typeof(World).GetField("_effectManager", BindingFlags.Instance | BindingFlags.NonPublic);
        object manager = clear.GetValue(_world), scene = null, queue = null;
        FieldInfo queueField = null;
        try
        {
            // Nondefault previous inputs must neither affect replay nor be overwritten on any exit.
            foreach (var field in fields.Where(f => f.FieldType == typeof(bool))) field.SetValue(null, previous);
            Mouse.Position = new Microsoft.Xna.Framework.Point(137, 231);
            Mouse.LastLeftButtonClickTime = 123456;
            var seeded = fields.Select(f => f.GetValue(null)).ToArray();
            _host = new ReplayOfflineHost(_world);
            if (fault == 5)
            {
                var header = Header(0x1B);
                Assert.Throws<OverflowException>(() => _host.Begin(header with { Geometry = header.Geometry with { Width = uint.MaxValue } }));
            }
            else
            {
                _host.Begin(Header(0x1B, 0x6C, 0x11));
                Assert.False(Mouse.CancelDoubleClick);
                Assert.False(Keyboard.Shift);
                Enter();
                _host.Dispatch(new PacketBuilder(0x6C, false).U8(0).U32(0x1234).U8(0).Zero(12).Build(), 2);
                _host.ApplyAutomatic(new ReplayAction(ReplayActionKind.AutomaticCallback, ReplayActionOrigin.Automatic,
                    ReplayCallbackId.TargetResponse, 2, Player, 0, 0x1234, 0, 0, 0), 3, new byte[4]);
                Assert.True(Mouse.CancelDoubleClick);
                if (fault == 1) Assert.Throws<InvalidDataException>(() => _host.Dispatch(new PacketBuilder(0x11, true).Build(), 4));
                scene = _seam.Game.Scene;
                queueField = scene.GetType().GetField("_useItemQueue", BindingFlags.Instance | BindingFlags.NonPublic);
                queue = queueField.GetValue(scene);
                if (fault is 2 or 4) clear.SetValue(_world, null);
                if (fault is 3 or 4) queueField.SetValue(scene, null);
            }
            var error = Xunit.Record.Exception(() => _host.End());
            if (fault is 2 or 3 or 4) Assert.NotNull(error); else Assert.Null(error);
            Assert.Equal(seeded, fields.Select(f => f.GetValue(null)).ToArray());
            if (scene != null)
            {
                object runs = scene.GetType().GetField("_legacyItemRuns", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(scene);
                Assert.Empty((Array)runs.GetType().GetField("_runs", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(runs));
            }
            _host.End();
        }
        finally
        {
            clear.SetValue(_world, manager);
            if (scene != null) queueField.SetValue(scene, queue);
            _host?.End();
            for (int i = 0; i < fields.Length; i++) fields[i].SetValue(null, original[i]);
        }
    }
}
#endif
