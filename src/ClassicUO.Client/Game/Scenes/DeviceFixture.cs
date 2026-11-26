// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.Diagnostics;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Configuration;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Scenes;

internal struct DeviceRoutingCounts
{
    internal int Late, Effects, ScanVisits, BodyVisits, EffectVisits, StaticVisits;
    internal long RouteTicks;
    internal long Visits => (long)ScanVisits + BodyVisits + EffectVisits;
    internal long Bound => 3L * Late + Effects;
    internal bool WithinBound => Visits <= Bound;
    internal void Begin(int late, int effects) { this = default; Late = late; Effects = effects; }
    internal void ScanVisit() => ScanVisits++;
    internal void BodyVisit() => BodyVisits++;
    internal void EffectVisit() => EffectVisits++;
}

internal readonly record struct DeviceFixturePair(int BodyX, int BodyY, short BodyPriority);

internal static class DeviceFixtureLayout
{
    internal static DeviceFixturePair Pair(string name, int x, int y)
    {
        int dx = name switch
        {
            "adjacent" or "x-wrap" => 1,
            "same-tile" or "ranks" or "behind" or "ahead" or "spectral" or "faded" or
            "effects-off" or "transparent-effect" or "cot" or "meshed" or "baked-alpha" or
                "shadow-clamp-low" or "shadow-clamp-high" or "cot-opaque" or "cot-hole" or "cot-faded-ring" or "strict-meshed" => 0,
            _ => throw new ArgumentException("Unknown device fixture", nameof(name))
        };
        int bx = x + dx, by = y - dx;
        if ((uint)bx > ushort.MaxValue || (uint)by > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(x), "Fixture coordinates do not fit world coordinates");
        return new DeviceFixturePair(bx, by, name == "behind" ? (short)-1 : name == "ahead" ? (short)1 : (short)0);
    }
}

/// <summary>Owned local objects only. A diagnostic fixture never sends a spawn or delete packet.</summary>
internal static partial class DeviceFixture
{
    internal static readonly bool Enabled = Environment.GetEnvironmentVariable("CUO_DEVICE_FIXTURES") == "1";
    internal static readonly bool RoutingEnabled = Environment.GetEnvironmentVariable("CUO_DEVICE_ROUTING") == "1";
    private static readonly List<GameObject> Bodies = new(), Effects = new();
    private static World _world;
    private static GpuWorldRenderer _gpuOwner;
    private static string _name;
    private static bool _routing;
    private static long _expires;
    private static (bool Shadows, bool StaticShadows, bool Cot, int CotRadius, int CotType)? _profile;
    private static float? _forcedDepth;
    private static bool _transparentEffect;
    internal static IReadOnlyList<GameObject> BodyObjects => Bodies;
    internal static string Case => _name;
    internal static bool Owns(GameObject obj) => Active && !_routing && Bodies.Contains(obj);
    internal static void UseGpuOwner(GpuWorldRenderer owner) => _gpuOwner = owner;
    internal static bool ForcedFade(GameObject obj) => Active && _name == "faded" && Bodies.Count > 1 && ReferenceEquals(Bodies[1], obj);
    internal static float Depth(GameObject obj, float value) => _forcedDepth.HasValue && Owns(obj) ? _forcedDepth.Value : value;
    internal static bool RoutingActive => Enabled && RoutingEnabled && _routing;
    internal static bool Active => Enabled && _world != null;
    internal static DeviceRoutingCounts Counts;
    internal static bool Counting;
    internal static bool LatePass;
    private static long _start, _allocated, _sample;

    internal static void Install(World world, string[] args)
    {
        if (!Enabled) throw new InvalidOperationException("CUO_DEVICE_FIXTURES=1 is required");
        if (args.Length == 1 && args[0] == "clear") { Clear(); return; }
        if (args.Length == 1 && args[0] == "inspect") { Inspect(); return; }
        if (args.Length == 1 && args[0] == "baked33")
        {
            Clear();
            _world = world;
            _name = "baked33";
            _expires = Environment.TickCount64 + 180000;
            (Client.Game.GetGpuWorld() ?? throw new InvalidOperationException("baked33 requires an active GPU world"))
                .InstallBakedPageFixture(world.Player);
            return;
        }
        bool routing = args.Length == 3 && args[0] == "routing";
        bool parity = args.Length is 4 or 5 && args[0] == "parity";
        if (!routing && !parity)
            throw new ArgumentException("devicefixture routing <art hex> <effect hex> | parity <case> <art hex> <effect hex> | inspect | clear");
        if (routing && !RoutingEnabled) throw new InvalidOperationException("CUO_DEVICE_ROUTING=1 is required for routing");
        ushort graphic = Convert.ToUInt16(args[routing ? 1 : 2], 16);
        ushort effectGraphic = Convert.ToUInt16(args[routing ? 2 : 3], 16);
        string name = routing ? "routing" : args[1];
        var player = world.Player ?? throw new InvalidOperationException("Device fixture requires an in-game player");
        int x = player.X, y = player.Y;
        if (name == "x-wrap")
        {
            // Packed X order wraps every sixteen tiles. Pick the nearest visible boundary.
            x = (x & ~15) + 15;
            if (x - player.X > 8) x -= 16;
            y += player.X - x;
        }
        DeviceFixturePair pair = routing ? default : DeviceFixtureLayout.Pair(name, x, y);
        ValidateArt(graphic);
        ValidateArt(effectGraphic);
        if (!routing) ValidateParityArt(name, graphic);
        Clear();
        _world = world;
        _name = name;
        _routing = routing;
        _transparentEffect = parity && (args.Length == 5 ? args[4] == "transparent" : name == "transparent-effect");
        if (!routing)
        {
            var profile = ProfileManager.CurrentProfile;
            _profile = (profile.ShadowsEnabled, profile.ShadowsStatics, profile.UseCircleOfTransparency,
                profile.CircleOfTransparencyRadius, profile.CircleOfTransparencyType);
            profile.ShadowsEnabled = profile.ShadowsStatics = true;
            profile.UseCircleOfTransparency = name.StartsWith("cot-", StringComparison.Ordinal);
            profile.CircleOfTransparencyType = 0;
            profile.CircleOfTransparencyRadius = name == "cot-opaque" ? 8 : name == "cot-hole" ? 400 : 80;
            if (name.StartsWith("shadow-clamp-", StringComparison.Ordinal))
                _forcedDepth = player.X + player.Y + (name.EndsWith("low", StringComparison.Ordinal) ? -1000f : 1000f);
        }
        // Independently of the adapter/driver timeout, local fixture ownership expires.
        _expires = Environment.TickCount64 + 180000;
        Bodies.EnsureCapacity(routing ? 10000 : 8);
        Effects.EnsureCapacity(routing ? 1000 : 1);
        try
        {
            if (routing)
            {
                for (int i = 0; i < 10000; i++)
                {
                    // Distinct objects in a compact grid; each contributes an actual draw.
                    var body = AddStatic(graphic, (ushort)(i % 2 + 1), x + i % 9 - 4, y + i / 9 % 9 - 4, player.Z, false);
                    body.AlphaHue = (i & 1) == 0 ? (byte)255 : (byte)178;
                    body.PriorityZ = player.Z;
                }
                for (int i = 0; i < 1000; i++)
                    AddEffect(effectGraphic, x + i % 9 - 4, y + i / 9 % 9 - 4, player.Z, false, false);
            }
            else
            {
                // Real map placement deliberately goes through the normal mesh/bake and view paths.
                var opaque = AddStatic(graphic, 2, x, y, player.Z, true);
                ushort hue = name is "faded" or "cot" or "meshed" or "strict-meshed" or "baked-alpha" or "cot-opaque" or "cot-hole" or "cot-faded-ring" ? (ushort)3 : (ushort)0x4001;
                var late = AddStatic(graphic, hue, pair.BodyX, pair.BodyY, player.Z, true);
                // SetInWorldTile computed each priority from the supplied pack tiledata. Vary Z by one
                // to get exactly one primary quantum without changing a tile's stored sort key.
                if (pair.BodyPriority != 0)
                    late.SetInWorldTile((ushort)pair.BodyX, (ushort)pair.BodyY, checked((sbyte)(player.Z + pair.BodyPriority)));
                if (name is "faded" or "baked-alpha") late.AlphaHue = 178;
                if (name == "ranks")
                    for (int i = 0; i < 5; i++) AddStatic(graphic, (ushort)(i + 4), x, y, player.Z, true);
                if (name != "effects-off")
                {
                    // A point effect gets priority Z+2. Align its drawn depth with the opaque sprite.
                    int ez = opaque.PriorityZ - 2;
                    bool transparent = args.Length == 5 ? args[4] == "transparent" : name == "transparent-effect";
                    if (args.Length == 5 && args[4] is not ("opaque" or "transparent")) throw new ArgumentException("Unknown effect list");
                    AddEffect(effectGraphic, x, y, checked((sbyte)ez), transparent, true);
                }
                Client.Game.GetGpuWorld()?.InstallParityMapFixture(Bodies);
            }
            Inspect();
            ClassicUO.Loop.VisualDue.Now(ClassicUO.Loop.VisualSource.Driver);
        }
        catch { Clear(); throw; }
    }

    private static void ValidateArt(ushort graphic)
    {
        var sprites = Client.Game.UO.FileManager.Arts.PackSpriteEntries;
        int id = graphic + 0x4000;
        if (sprites == null || id >= sprites.Length || sprites[id].OrigW == 0 || sprites[id].OrigH == 0)
            throw new InvalidOperationException("Device fixture graphic is absent from CURRENT pack");
    }

    private static void ValidateParityArt(string name, ushort graphic)
    {
        ref var td = ref Client.Game.UO.FileManager.TileData.StaticData[graphic];
        if (name == "baked-alpha" && !td.IsTranslucent)
            throw new InvalidOperationException("Baked-alpha fixture requires CURRENT tiledata Translucent art");
        if (name == "faded" && td.IsTranslucent)
            throw new InvalidOperationException("Forced-fade fixture needs opaque CURRENT art for its opaque control");
        if (name is "strict-meshed" or "baked-alpha" && (td.IsInternal || td.IsAnimated || td.IsFoliage ||
            StaticFilters.IsTree(graphic, out _) || StaticFilters.IsRock(graphic)))
            throw new InvalidOperationException("Strict mesh/baked-alpha controls require CURRENT mesh-eligible art");
        if (name.StartsWith("cot-", StringComparison.Ordinal) && (td.IsFoliage || StaticFilters.IsTree(graphic, out _) || td.Height <= 5))
            throw new InvalidOperationException("CoT fixture requires non-foliage, non-tree CURRENT art with height >5");
        if (name.StartsWith("shadow-clamp-", StringComparison.Ordinal) && !(td.IsFoliage || StaticFilters.IsTree(graphic, out _) || StaticFilters.IsRock(graphic)))
            throw new InvalidOperationException("Shadow clamp fixture requires CURRENT tree, foliage or rock art");
    }

    private static Static AddStatic(ushort graphic, ushort hue, int x, int y, sbyte z, bool placed)
    {
        var st = Static.Create(_world, graphic, hue, Bodies.Count);
        Bodies.Add(st);
        st.SetInWorldTile(checked((ushort)x), checked((ushort)y), z);
        if (!placed) st.RemoveFromTile();
        st.AlphaHue = 255;
        return st;
    }

    private static void AddEffect(ushort graphic, int x, int y, sbyte z, bool transparent, bool placed)
    {
        var effect = new FixedEffect(_world, _world.Effects, checked((ushort)x), checked((ushort)y), z, graphic, 0, 0, 10)
        { Blend = GraphicEffectBlendMode.ScreenMore, AlphaHue = transparent ? (byte)178 : (byte)255 };
        Effects.Add(effect);
        _world.Effects.Add(effect);
        if (!placed) effect.RemoveFromTile();
    }

    internal static void Inspect()
    {
        if (_world == null) throw new InvalidOperationException("No device fixture installed");
        Log.Info($"[device-fixture] case={_name} bodies={Bodies.Count} effects={Effects.Count} routing={_routing} qpc={Stopwatch.GetTimestamp()}");
        if (_routing) return;
        for (int i = 0; i < Bodies.Count; i++)
        {
            var st = Bodies[i];
            Log.Info(FormattableString.Invariant($"[device-fixture-body] case={_name} index={i} x={st.X} y={st.Y} z={st.Z} priority={st.PriorityZ} depth={st.CalculateDepthZ():R} hue={st.Hue} alpha={st.AlphaHue} mesh={st.InChunkMesh} drawn_frame={st.DrawnFrame}"));
        }
        for (int i = 0; i < Effects.Count; i++)
        {
            var fx = Effects[i];
            Log.Info(FormattableString.Invariant($"[device-fixture-effect] case={_name} index={i} x={fx.X} y={fx.Y} z={fx.Z} priority={fx.PriorityZ} depth={fx.CalculateDepthZ():R} alpha={fx.AlphaHue} destroyed={fx.IsDestroyed} drawn_frame={fx.DrawnFrame}"));
        }
    }

    internal static void Clear()
    {
        ClassicUO.DevTools.DeviceAnimationFixture.Restore(false);
        ClassicUO.DevTools.DeviceEquipmentFixture.Restore(false);
        bool owned = Active || _gpuOwner != null;
        var gpuOwner = _gpuOwner;
        _gpuOwner?.ClearBakedPageFixture();
        _gpuOwner?.ClearParityMapFixture();
        _gpuOwner = null;
        if (_profile is { } old && ProfileManager.CurrentProfile is { } profile)
        {
            profile.ShadowsEnabled = old.Shadows;
            profile.ShadowsStatics = old.StaticShadows;
            profile.UseCircleOfTransparency = old.Cot;
            profile.CircleOfTransparencyRadius = old.CotRadius;
            profile.CircleOfTransparencyType = old.CotType;
        }
        _profile = null;
        _forcedDepth = null;
        CloseTraceFrame();
        Counting = false;
        LatePass = false;
        foreach (var body in Bodies) body.Destroy();
        foreach (var effect in Effects) effect.Destroy();
        Bodies.Clear();
        Effects.Clear();
        _world = null;
        _routing = false;
        _name = null;
        if (Enabled && owned)
            Log.Info($"[device-fixture-cleared] bodies={Bodies.Count} effects={Effects.Count} baked_chunks={gpuOwner?.DeviceOwnedChunkCount ?? 0} qpc={Stopwatch.GetTimestamp()}");
    }

    internal static void CheckLifetime(World world)
    {
        if (!Active) return;
        if (!ReferenceEquals(world, _world) || !_world.InGame) { Clear(); return; }
        if (Environment.TickCount64 < _expires) return;
        Clear();
        throw new TimeoutException("Device fixture exceeded its 180 second lifetime");
    }

    internal static void BeginLegacy()
    {
        Counting = RoutingActive;
        if (!Counting) return;
        if (Environment.TickCount64 >= _expires || !_world.InGame)
        {
            Clear();
            throw new TimeoutException("Device routing fixture expired or disconnected");
        }
        Counts.Begin(Bodies.Count, Effects.Count);
        LatePass = false;
        _start = Stopwatch.GetTimestamp();
        _allocated = GC.GetAllocatedBytesForCurrentThread();
    }

    internal static void ApplyRouting(ref List<GameObject> effects, ref List<GameObject> late)
    {
        if (!Counting) return;
        var player = _world.Player;
        if (player == null) throw new InvalidOperationException("Device routing player is absent");
        int offX = (player.X - player.Y) * 22 - player.RealScreenPosition.X - 22;
        int offY = (player.X + player.Y) * 22 - (player.Z << 2) - player.RealScreenPosition.Y - 22;
        foreach (var body in Bodies) body.UpdateRealScreenPositionOnly(offX, offY);
        foreach (var effect in Effects) effect.UpdateRealScreenPositionOnly(offX, offY);
        effects = Effects;
        late = Bodies;
        LatePass = true;
    }

    internal static long RouteStart() => Counting ? Stopwatch.GetTimestamp() : 0;
    internal static void RouteEnd(long start)
    {
        if (Counting) Counts.RouteTicks += Stopwatch.GetTimestamp() - start;
    }

    internal static void EndLegacy()
    {
        if (!Counting) return;
        Counting = false;
        long elapsed = Stopwatch.GetTimestamp() - _start;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - _allocated;
        Log.Info($"[routing-device] renderer=legacy boundary=static-capture-through-late sample={++_sample} late={Counts.Late} effects={Counts.Effects} scan_visits={Counts.ScanVisits} body_visits={Counts.BodyVisits} effect_visits={Counts.EffectVisits} static_visits={Counts.StaticVisits} visits={Counts.Visits} bound={Counts.Bound} route_ticks={Counts.RouteTicks} elapsed_ticks={elapsed} alloc_bytes={allocated} qpc_frequency={Stopwatch.Frequency} qpc={Stopwatch.GetTimestamp()}");
    }
}
#endif
