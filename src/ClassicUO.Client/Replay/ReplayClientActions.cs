// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using Microsoft.Xna.Framework;
using Uo.Replay;

namespace ClassicUO.Replay;

internal readonly record struct ReplayCameraGeometry(int CameraX, int CameraY, int CameraZ, uint Width, uint Height, uint ZoomBits, uint DpiBits)
{
    internal ReplayCameraGeometry(ReplayGeometry source) : this(source.CameraX, source.CameraY, source.CameraZ,
        source.Width, source.Height, source.ZoomBits, source.DpiBits) { }
}

internal sealed class ReplayClientActions
{
    internal readonly record struct SpawnIdentity(uint Serial, uint Generation);
    private readonly ReplayOfflineHost _host;
    private readonly ReplayHeader _header;
    private readonly Dictionary<uint, Spawn> _spawns = new(65536);
    private readonly Dictionary<(Entity, uint), SpawnIdentity> _generations = new(65536);
    private readonly Dictionary<Friflo.Engine.ECS.Entity, SpawnIdentity> _records = new(65536);
    private readonly record struct Spawn(Entity Object, uint Incarnation, uint Generation);
    internal ReplayCameraGeometry Geometry { get; private set; }
    internal uint LogicalWidth { get; private set; }
    internal uint LogicalHeight { get; private set; }
    internal ulong CameraGeneration { get; private set; } = 1;
    internal uint CameraAnchor { get; private set; }
    internal uint CameraAnchorGeneration { get; private set; }
    internal ReplayRenderer Renderer { get; private set; }
    internal ReplayTier Tier { get; private set; }
    private Entity _hover;
    private uint _hoverIncarnation;
    internal Entity Hover => _hover != null && _hover.Incarnation == _hoverIncarnation && !_hover.IsDestroyed && World.Get(_hover.Serial) == _hover ? _hover : null;
    private World World => _host.World;

    internal ReplayClientActions(ReplayOfflineHost host, ReplayHeader header, ReplayGeometry geometry = null, ReplayTier tier = ReplayTier.Low)
    {
        _host = host; _header = header; Geometry = new(geometry ?? header.Geometry); Tier = tier;
        var scene = Client.Game.GetScene<GameScene>();
        scene.Camera.Bounds = new Rectangle(0, 0, checked((int)Geometry.Width), checked((int)Geometry.Height));
        scene.Camera.Zoom = BitConverter.UInt32BitsToSingle(Geometry.ZoomBits);
        LogicalWidth = checked((uint)ProfileManager.CurrentProfile.GameWindowSize.X);
        LogicalHeight = checked((uint)ProfileManager.CurrentProfile.GameWindowSize.Y);
        Renderer = Settings.GlobalSettings.UseGpuWorldRenderer ? ReplayRenderer.Gpu : ReplayRenderer.Legacy;
        ObserveWorld();
    }

    internal void ObserveWorld()
    {
        foreach (var mobile in World.Mobiles.Values) Register(mobile);
        foreach (var item in World.Items.Values) Register(item);
    }

    private void Register(Entity entity)
    {
        ReplayAdmission.Require(_spawns.ContainsKey(entity.Serial) || _spawns.Count < 65536, "spawn identity capacity");
        ref var previous = ref CollectionsMarshal.GetValueRefOrAddDefault(_spawns, entity.Serial, out bool exists);
        if (!exists) previous = new(entity, entity.Incarnation, 1);
        else if (previous.Object != entity || previous.Incarnation != entity.Incarnation)
            previous = new(entity, entity.Incarnation, checked(previous.Generation + 1));
        var identity = new SpawnIdentity(entity.Serial, previous.Generation);
        var key = (entity, entity.Incarnation);
        ReplayAdmission.Require(_generations.ContainsKey(key) || _generations.Count < 65536, "spawn history capacity");
        _generations.TryAdd(key, identity);
        if (entity.TryRecord(out var record))
        {
            ReplayAdmission.Require(_records.ContainsKey(record) || _records.Count < 65536, "record identity capacity");
            _records.TryAdd(record, identity);
        }
    }

    internal uint GenerationOf(Entity entity) => IdentityOf(entity, entity.Incarnation).Generation;
    internal uint GenerationOf(Entity entity, uint incarnation) => IdentityOf(entity, incarnation).Generation;
    internal SpawnIdentity IdentityOf(Entity entity, uint incarnation)
    {
        ReplayAdmission.Require(_generations.TryGetValue((entity, incarnation), out var identity), "unregistered spawn incarnation");
        return identity;
    }
    internal SpawnIdentity IdentityOf(Friflo.Engine.ECS.Entity entity)
    {
        ReplayAdmission.Require(_records.TryGetValue(entity, out var identity), "unregistered ECS reference identity");
        return identity;
    }

    internal void Apply(in ReplayEvent e)
    {
        if (ReplayCaptureScope.On) ReplayCaptureScope.LocalAction(e);
        _host.RequireActive();
        ReplayAdmission.Require(e.Kind == ReplayEventKind.ClientAction && e.Payload.Length >= 56, "typed client action required");
        var a = e.ClientAction;
        if (a.Kind == ReplayActionKind.AutomaticCallback) { _host.ApplyAutomatic(a, e.Sequence, e.ClientActionData); return; }
        _host.BeginClientAction(e.Sequence);
        var player = World.Player;
        var scene = Client.Game.GetScene<GameScene>();
        switch (a.Kind)
        {
            case ReplayActionKind.PredictMove:
            case ReplayActionKind.Turn:
                ReplayAdmission.Require(player != null && a.Subject == player.Serial && a.A is >= 0 and <= 7 && a.Flags <= 1,
                    "prediction player/direction");
                if (a.Kind == ReplayActionKind.PredictMove)
                    ReplayAdmission.Require(a.B == player.Walker.WalkSequence, "missing predictive movement sequence history");
                var originX = player.Steps.Count == 0 ? player.X : player.Steps.Back().X;
                var originY = player.Steps.Count == 0 ? player.Y : player.Steps.Back().Y;
                var originZ = player.Steps.Count == 0 ? player.Z : player.Steps.Back().Z;
                Direction previousDirection = player.Steps.Count != 0 ? (Direction)player.Steps.Back().Direction :
                    ServerDirectionInitialized(player) ? ServerDirection(player) : player.Direction;
                if (a.Kind == ReplayActionKind.Turn)
                    ReplayAdmission.Require(((byte)previousDirection & 7) != a.A, "turn would translate without a predictive-move action");
                int before = _host.Effects.OutgoingCount;
                ReplayAdmission.Require(player.Walk((Direction)a.A, a.Flags != 0), "recorded prediction was not accepted by client logic");
                if (a.Kind == ReplayActionKind.Turn)
                {
                    var predicted = player.Walker.StepInfos[player.Walker.StepsCount - 1];
                    ReplayAdmission.Require(predicted.X == originX && predicted.Y == originY && predicted.Z == originZ, "turn translated through collision fallback");
                }
                ReplayAdmission.Require(_host.Effects.OutgoingCount == before + 1, "prediction omitted or duplicated outgoing generation");
                var outgoing = _host.Effects.Outgoing(before);
                ReplayAdmission.Require(outgoing.Length == 7 && outgoing[0] == 0x02 &&
                    (a.Kind == ReplayActionKind.Turn || outgoing[2] == a.B && BinaryPrimitives.ReadUInt32BigEndian(outgoing[3..]) == a.C),
                    "prediction sequence/fast-walk key differs");
                break;
            case ReplayActionKind.ResetMoveSequence:
                ReplayAdmission.Require(player != null && a.Subject == player.Serial && a.A is >= 0 and <= 255, "prediction reset identity/sequence");
                World.Writer.StopMobile(player);
                player.Walker.Reset(); player.Walker.WalkSequence = (byte)a.A;
                break;
            case ReplayActionKind.Camera:
                ReplayAdmission.Require(a.D > (long)CameraGeneration && (a.Subject == 0 || World.Get(a.Subject) != null), "camera anchor/generation");
                CameraAnchor = a.Subject; CameraGeneration = (ulong)a.D;
                CameraAnchorGeneration = a.Subject == 0 ? 0 : GenerationOf(World.Get(a.Subject));
                if (a.Subject != 0)
                {
                    var anchor = World.Get(a.Subject);
                    ReplayAdmission.Require(anchor.X == a.A && anchor.Y == a.B && anchor.Z == a.C, "camera anchor coordinates differ from recorded centre");
                }
                Geometry = Geometry with { CameraX = checked((int)a.A), CameraY = checked((int)a.B), CameraZ = checked((int)a.C) };
                scene.UpdateDrawPosition = true;
                break;
            case ReplayActionKind.Zoom:
                ReplayAdmission.Require(a.B > (long)CameraGeneration, "camera zoom generation");
                float zoom = BitConverter.UInt32BitsToSingle(checked((uint)a.A));
                ReplayAdmission.Require(float.IsFinite(zoom) && zoom >= scene.Camera.ZoomMin && zoom <= scene.Camera.ZoomMax, "unsupported camera zoom");
                CameraGeneration = (ulong)a.B;
                Geometry = Geometry with { ZoomBits = (uint)a.A };
                scene.Camera.Zoom = zoom; scene.UpdateDrawPosition = true;
                break;
            case ReplayActionKind.Window:
                var data = e.ClientActionData;
                ReplayAdmission.Require(data.Length == 16 && a.A is > 0 and <= 65536 && a.B is > 0 and <= 65536 && a.C is > 0 and <= 65536 && a.D is > 0 and <= 65536,
                    "window geometry");
                Geometry = Geometry with { Width = (uint)a.C, Height = (uint)a.D, DpiBits = a.Subject };
                LogicalWidth = (uint)a.A; LogicalHeight = (uint)a.B;
                ProfileManager.CurrentProfile.GameWindowSize = new Point((int)a.A, (int)a.B);
                scene.Camera.Bounds = new Rectangle(checked((int)BinaryPrimitives.ReadUInt32LittleEndian(data)),
                    checked((int)BinaryPrimitives.ReadUInt32LittleEndian(data[4..])), checked((int)BinaryPrimitives.ReadUInt32LittleEndian(data[8..])),
                    checked((int)BinaryPrimitives.ReadUInt32LittleEndian(data[12..])));
                CameraGeneration = checked(CameraGeneration + 1); scene.UpdateDrawPosition = true;
                break;
            case ReplayActionKind.Renderer:
                ReplayAdmission.Require(a.A is 0 or 1, "renderer action");
                Renderer = (ReplayRenderer)a.A;
                Settings.GlobalSettings.WorldRendererSetting = Settings.GlobalSettings.WorldRenderer = Renderer == ReplayRenderer.Gpu ? "gpu" : "legacy";
                scene.UpdateDrawPosition = true;
                break;
            case ReplayActionKind.Tier:
                ReplayAdmission.Require(a.A is >= 0 and <= 2, "tier action"); Tier = (ReplayTier)a.A;
                GraphicsTiers.Apply(Settings.GlobalSettings, (QualityTier)Tier); scene.UpdateDrawPosition = true;
                break;
            case ReplayActionKind.Target:
                ReplayAdmission.Require(World.TargetManager.IsTargeting && CursorId(World.TargetManager) == a.A, "target cursor identity");
                if (a.Flags == 0) World.TargetManager.Target(a.Subject);
                else if (a.Flags == 1)
                    World.TargetManager.Target(checked((ushort)BinaryPrimitives.ReadUInt32LittleEndian(e.ClientActionData)),
                        checked((ushort)a.B), checked((ushort)a.C), checked((short)a.D));
                else if (a.Flags == 2) World.TargetManager.CancelTarget();
                else throw new InvalidDataException("INVALID_INPUT: target kind");
                break;
            case ReplayActionKind.Selection:
                Entity selected = a.Subject == 0 ? null : World.Get(a.Subject);
                ReplayAdmission.Require(a.Subject == 0 ? a.A == 0 : selected != null && GenerationOf(selected) == a.A, "selection spawn generation");
                if (a.B == 0) { SelectedObject.Object = _hover = selected; _hoverIncarnation = selected?.Incarnation ?? 0; }
                else if (a.B == 1) SelectedObject.LastLeftDownObject = selected;
                else if (a.B == 2) World.TargetManager.LastTargetInfo.SetEntity(a.Subject);
                else throw new InvalidDataException("INVALID_INPUT: selection kind");
                break;
            case ReplayActionKind.Setting:
            case ReplayActionKind.Profile:
                var inventory = a.Kind == ReplayActionKind.Setting ? _header.Settings : _header.Profile;
                ReplayAdmission.Require(a.Subject < inventory.Length, "setting/profile slot");
                var definition = inventory[a.Subject];
                string value = definition.Type switch
                {
                    ReplayValueType.Boolean => a.A == 0 ? "false" : "true",
                    ReplayValueType.FloatBits => checked((uint)a.A).ToString("x8", CultureInfo.InvariantCulture),
                    ReplayValueType.UInt64 => unchecked((ulong)a.A).ToString(CultureInfo.InvariantCulture),
                    ReplayValueType.Int64 => a.A.ToString(CultureInfo.InvariantCulture),
                    ReplayValueType.Text => ReplayRuntimeSettings.ActionText(definition, e.ClientActionData, a.Kind == ReplayActionKind.Setting),
                    ReplayValueType.Sha256 => Convert.ToHexStringLower(e.ClientActionData),
                    _ => throw new InvalidDataException("UNSUPPORTED_INPUT: setting/profile type")
                };
                if (a.Kind == ReplayActionKind.Setting) ReplayRuntimeSettings.Apply(Settings.GlobalSettings, definition with { Value = value });
                else
                {
                    var profile = ProfileManager.CurrentProfile;
                    ReplayRuntimeSettings.Apply(profile, definition with { Value = value });
                    // These effective statics are installed by GameScene.Load and changed by OptionsGump.
                    if (definition.Key == nameof(Profile.FastRotation)) MovementSpeed.FastRotation = profile.FastRotation;
                    else if (definition.Key == nameof(Profile.ContainersScale)) UIManager.ContainerScale = profile.ContainersScale / 100f;
                }
                scene.UpdateDrawPosition = true;
                break;
            case ReplayActionKind.Feature:
                ulong mask = unchecked((ulong)a.A);
                ReplayAdmission.Require(mask <= uint.MaxValue && a.B is 0 or 1, "feature action bits");
                uint flags = (uint)World.ClientLockedFeatures.Flags;
                World.ClientLockedFeatures.SetFlags((LockedFeatureFlags)(a.B == 0 ? flags & ~(uint)mask : flags | (uint)mask));
                break;
            case ReplayActionKind.LocalEffect:
                // The production packet helper takes duration in ITEM_EFFECT_ANIMATION_DELAY units.
                ReplayAdmission.Require(a.B >= 0 && a.B % (Constants.ITEM_EFFECT_ANIMATION_DELAY * 1000L) == 0 &&
                    a.B / 1000 <= int.MaxValue && e.ClientActionData.Length == 24, "local effect duration/coordinates");
                var p = e.ClientActionData;
                World.Effects.CreateEffect((GraphicEffectType)a.Flags, a.Subject, 0, checked((ushort)a.A), checked((ushort)a.D),
                    checked((ushort)BinaryPrimitives.ReadInt32LittleEndian(p)), checked((ushort)BinaryPrimitives.ReadInt32LittleEndian(p[4..])),
                    checked((sbyte)BinaryPrimitives.ReadInt32LittleEndian(p[8..])), checked((ushort)BinaryPrimitives.ReadInt32LittleEndian(p[12..])),
                    checked((ushort)BinaryPrimitives.ReadInt32LittleEndian(p[16..])), checked((sbyte)BinaryPrimitives.ReadInt32LittleEndian(p[20..])),
                    checked((byte)a.C), (int)(a.B / (Constants.ITEM_EFFECT_ANIMATION_DELAY * 1000L)), false, false, false, GraphicEffectBlendMode.Normal);
                break;
            default: throw new InvalidDataException("UNSUPPORTED_INPUT: client action " + a.Kind);
        }
        ObserveWorld();
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_targetCursorId")]
    private static extern ref uint CursorId(TargetManager target);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_serverDirectionInitialized")]
    private static extern ref bool ServerDirectionInitialized(PlayerMobile player);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_serverDirection")]
    private static extern ref Direction ServerDirection(PlayerMobile player);
}
#endif
