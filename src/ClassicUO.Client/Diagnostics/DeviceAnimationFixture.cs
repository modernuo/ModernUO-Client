// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using Uo.Pack;

namespace ClassicUO.DevTools;

internal readonly record struct DeviceAnimationChoice(ushort Body, byte Action, ushort Page);

internal static class DeviceAnimationSelector
{
    internal static DeviceAnimationChoice[] Select(AnimBodyEntry[] bodies, AnimDirEntry[] dirs, AnimFrameEntry[] frames,
        Func<ushort, byte> idleAction, int count)
    {
        if (count is < 3 or > 64) throw new ArgumentOutOfRangeException(nameof(count));
        if (bodies == null || dirs == null || frames == null || idleAction == null) throw new ArgumentException("CURRENT animation tables are required");
        var choices = new List<DeviceAnimationChoice>(count);
        var pages = new HashSet<ushort>();
        for (int b = 1; b < bodies.Length && b <= ushort.MaxValue && choices.Count < count; b++)
        {
            ref readonly var body = ref bodies[b];
            if (!body.HasFrames || body.AliasBody != ushort.MaxValue || body.Type is not (AnimType.Monster or AnimType.Animal or AnimType.SeaMonster)) continue;
            byte action = idleAction((ushort)b);
            if (action >= body.ActionCount) continue;
            long start = body.FirstDir + (long)action * 8;
            if (start < 0 || start + 8 > dirs.Length) continue;
            ushort page = ushort.MaxValue;
            bool valid = true;
            for (int d = 0; d < 8 && valid; d++)
            {
                ref readonly var dir = ref dirs[(int)start + d];
                if (dir.FrameCount == 0 || (long)dir.FirstFrame + dir.FrameCount > frames.Length) { valid = false; break; }
                for (int f = 0; f < dir.FrameCount; f++)
                {
                    ref readonly var sprite = ref frames[dir.FirstFrame + f].Sprite;
                    if (!sprite.Present || sprite.W == 0 || sprite.H == 0) { valid = false; break; }
                    if (page == ushort.MaxValue) page = sprite.Page;
                    else if (page != sprite.Page) { valid = false; break; }
                }
            }
            if (valid && page != ushort.MaxValue && pages.Add(page)) choices.Add(new((ushort)b, action, page));
        }
        if (choices.Count != count) throw new InvalidOperationException($"CURRENT has only {choices.Count} eligible distinct single-page idle bodies; {count} required");
        return choices.ToArray();
    }
}

internal sealed class DeviceBodyLease
{
    private readonly World _world;
    private readonly Mobile _mobile;
    private readonly uint _incarnation;
    internal readonly ushort Original;
    private ushort _last;
    internal ushort Current => _mobile.Graphic;

    internal DeviceBodyLease(World world, Mobile mobile)
    {
        if (world == null || mobile == null || !ReferenceEquals(mobile.World, world) || !ReferenceEquals(world.Get(mobile.Serial), mobile))
            throw new InvalidOperationException("Animation fixture requires a current world mobile");
        _world = world; _mobile = mobile; _incarnation = mobile.Incarnation;
        Original = _last = mobile.Graphic;
    }

    private bool Owns => ReferenceEquals(_world.Get(_mobile.Serial), _mobile) && _mobile.Incarnation == _incarnation && _mobile.Graphic == _last;

    internal void Set(ushort body)
    {
        if (!Owns) throw new InvalidOperationException("Animation fixture mobile identity/body changed externally");
        _world.Writer.SetMobileGraphic(_mobile, body, false);
        if (_mobile.Graphic != body) throw new InvalidOperationException("WorldWriter refused the local animation body");
        _last = body;
    }

    internal bool Restore()
    {
        if (!Owns) return false;
        _world.Writer.SetMobileGraphic(_mobile, Original, false);
        _last = Original;
        return _mobile.Graphic == Original;
    }
}

internal static class DeviceAnimationFixture
{
    private static readonly bool Enabled = Environment.GetEnvironmentVariable("CUO_DEVICE_ANIM") == "1";
    private static readonly string OutputPath = Environment.GetEnvironmentVariable("CUO_DEVICE_ANIM_OUT");
    private static World _world;
    private static DeviceBodyLease _lease;
    private static DeviceAnimationChoice[] _choices;
    private static int _index;
    private static StreamWriter _rows;
    private static long _expires;

    internal static void Install(World world)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(OutputPath)) throw new InvalidOperationException("CUO_DEVICE_ANIM=1 and CUO_DEVICE_ANIM_OUT are required");
        if (_lease != null) throw new InvalidOperationException("Restore the animation fixture first");
        var player = world.Player ?? throw new InvalidOperationException("Animation fixture requires a player");
        AnimGroupInput input = player.GetAnimGroupInput();
        if (input.Walking || input.HasSteps || input.FromServer || input.Mounted || input.Flying || input.Dead || input.WarMode)
            throw new InvalidOperationException("Animation fixture requires a still, alive, unmounted player outside combat/server animation");
        var anims = Client.Game.UO.FileManager.Animations;
        var choices = DeviceAnimationSelector.Select(anims.PackBodies, anims.PackDirs, anims.PackFrames,
            body => MobileInputRules.AnimationBody(body) == body ? Mobile.GetGroupForAnimation(player, body, true) : byte.MaxValue, 8);
        if (_rows == null)
        {
            string path = Path.GetFullPath(OutputPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            _rows = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            _rows.WriteLine("monotonic_ticks,phase,index,body,action,page,original_body,current_body,restored");
        }
        _world = world; _lease = new DeviceBodyLease(world, player); _choices = choices;
        _expires = Environment.TickCount64 + 180000;
        try { Select(0); }
        catch { Restore(false); throw; }
    }

    internal static void Next(bool first)
    {
        if (_lease == null) throw new InvalidOperationException("No animation fixture installed");
        Select(first ? 0 : (_index + 1) % _choices.Length);
    }

    private static void Select(int index)
    {
        _index = index;
        var choice = _choices[index];
        _lease.Set(choice.Body);
        Write("selected", false);
        DeviceAdapterControl.Event("anim-body-selected", choice.Body, choice.Page);
        Loop.VisualDue.Now(Loop.VisualSource.Driver);
    }

    internal static void Restore(bool strict)
    {
        if (_lease == null) return;
        bool restored = _lease.Restore();
        Write(restored ? "restored" : "restore-failed", restored);
        DeviceAdapterControl.Event(restored ? "anim-body-restored" : "anim-body-restore-failed", _lease.Original, _lease.Current);
        if (restored) { _lease = null; _world = null; _choices = null; }
        else if (strict) throw new InvalidOperationException("Original animation body could not be restored; quarantine remains");
    }

    internal static void CheckLifetime(World world)
    {
        if (_lease == null) return;
        if (!ReferenceEquals(world, _world) || !_world.InGame) { Restore(false); return; }
        if (Environment.TickCount64 < _expires) return;
        Restore(false);
        throw new TimeoutException("Animation body fixture exceeded 180 seconds");
    }

    private static void Write(string phase, bool restored)
    {
        var choice = _choices[_index];
        _rows.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{Stopwatch.GetTimestamp()},{phase},{_index},{choice.Body},{choice.Action},{choice.Page},{_lease.Original},{_lease.Current},{(restored ? 1 : 0)}"));
        _rows.Flush();
    }
}
#endif
