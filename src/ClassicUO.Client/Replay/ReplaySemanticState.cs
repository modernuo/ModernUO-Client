// SPDX-License-Identifier: BSD-2-Clause
#if CUO_DEVTOOLS
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ClassicUO.Ecs;
using ClassicUO.Configuration;
using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Map;
using ClassicUO.Network;
using ClassicUO.Utility;
using ClassicUO.Utility.Collections;
using Uo.Replay;

namespace ClassicUO.Replay;

// Reused on the mutation thread. Entity inventory and actual tile traversal have separate hashes.
internal sealed partial class ReplaySemanticState : IDisposable, IReplayIdentityResolver
{
    private const int Capacity = 65536;
    private readonly ReplaySession _session;
    private readonly ReplayInputDigestWriter _writer;
    private readonly ReplaySourceCheckpointWriter _sourceWriter;
    private ReplayInputDigest _sourceDigest;
    private readonly ReplayCanonicalBuffer _bytes = new();
    private readonly HashSet<GameObject> _seen = new(Capacity, ReferenceEqualityComparer.Instance);
    private readonly Dictionary<GameEffect, uint> _effectOrdinals = new(Capacity, ReferenceEqualityComparer.Instance);
    private readonly uint[] _keys = new uint[Capacity];
    private readonly IReadOnlyList<ReplayMapBlock> _footprint;
    private readonly string[] _journalKeys = new string[Capacity];
    private readonly Comparison<string> _compareJournalNames = StringComparer.Ordinal.Compare;
    private uint _nextEffect;
    private World World => _session.World;
    private ReplayMapSchedule Maps => _session.Maps;
    private ReplayClientActions Actions => _session.Actions;

    internal ReplaySemanticState(ReplaySession session, bool sourceCheckpoints = false)
    {
        _session = session;
        _bytes.Actions = session.Actions;
        _footprint = session.Manifest.PublicationFootprint(ReplayRenderer.Legacy);
        ReplayComponentCodec.ValidateCoverage();
        ReplayScalarCodec.ValidateCoverage();
        ValidateModelCoverage();
        _writer = new ReplayInputDigestWriter(Capacity, session.Arm);
        try { if (sourceCheckpoints) _sourceWriter = new ReplaySourceCheckpointWriter(Capacity); }
        catch { _writer.Dispose(); throw; }
    }

    internal ReplayInputDigest Capture()
    {
        ReplayAdmission.Require(World.Player != null, "semantic snapshot requires a live player world");
        _seen.Clear();
        _writer.Begin(TileOrder.NextSeq); _sourceWriter?.Begin(TileOrder.NextSeq);
        foreach (var mobile in World.Mobiles.Values) Object(mobile);
        foreach (var item in World.Items.Values) Object(item);
        int effects = 0;
        for (var effect = World.Effects.Items; effect != null; effect = effect.Next)
        {
            ReplayAdmission.Require(++effects <= Capacity, "effect list overflow/cycle");
            Object(effect);
        }
        foreach (var house in World.HouseManager.Houses)
            foreach (var multi in house.Components) if (!multi.IsDestroyed) Object(multi);
        bool tiles = false;
        // Coordinate records follow facet/Y/X regardless of publication order. Within each tile use TileWalk's actual order.
        var footprint = _footprint;
        for (int i = 0; i < footprint.Count; i++)
        {
            var block = footprint[i];
            if (block.Facet != Maps.Facet) continue;
            var chunk = World.Map.PeekChunkAt((int)block.X, (int)block.Y);
            if (chunk == null) continue;
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                {
                    int cell = x * 8 + y;
                    int count = 0;
                    for (GameObject obj = TileWalk.Begin(chunk, cell, out TileWalk walk); obj != null; obj = walk.Next())
                    {
                        ReplayAdmission.Require(++count <= Capacity, "tile list overflow/cycle");
                        if (!_seen.Contains(obj)) Object(obj);
                    }
                }
        }
        // Walk rows across block boundaries; block-major order would put X=block+1,Y=0 after Y=7.
        for (int i = 0; i < footprint.Count; i++)
        {
            var first = footprint[i];
            if (first.Facet != Maps.Facet || i > 0 && footprint[i - 1].Facet == first.Facet && footprint[i - 1].Y == first.Y) continue;
            for (int y = 0; y < 8; y++)
                for (int j = i; j < footprint.Count && footprint[j].Facet == first.Facet && footprint[j].Y == first.Y; j++)
                {
                    var block = footprint[j];
                    var chunk = World.Map.PeekChunkAt((int)block.X, (int)block.Y);
                    if (chunk == null) continue;
                    for (int x = 0; x < 8; x++)
                    {
                        _writer.WalkTile(chunk, x * 8 + y, block.Facet, block.X * 8 + (uint)x, block.Y * 8 + (uint)y, this);
                        _sourceWriter?.WalkTile(chunk, x * 8 + y, block.Facet, block.X * 8 + (uint)x, block.Y * 8 + (uint)y, this);
                        tiles = true;
                    }
                }
        }
        if (!tiles) { _writer.EmptyTiles(); _sourceWriter?.EmptyTiles(); }
        _bytes.Clear();
        WriteGeometry(); WriteSelection(Actions.Hover); WriteSelection(SelectedObject.Object); WriteSelection(SelectedObject.LastLeftDownObject);
        ReplayConfigurationCodec.WriteCommon(_bytes, Settings.GlobalSettings, ProfileManager.CurrentProfile);
        WriteJournalTabs(ProfileManager.CurrentProfile);
        _session.WriteVisualHistory(_bytes);
        State(ReplayDigestKind.DrawInput, 1, _bytes.Written);
        _bytes.Clear(); World.Weather.WriteReplayState(_bytes);
        Client.Game.GetScene<ClassicUO.Game.Scenes.GameScene>().WriteReplayVisualState(_bytes);
        var art = Client.Game.UO.FileManager.Arts.Entries;
        _bytes.Value(art.Length);
        for (int i = 0; i < art.Length; i++) { _bytes.Value(art[i].AnimOffset); _bytes.Value(art[i].AnimFramePlusOne); }
        State(ReplayDigestKind.PoseVisual, 1, _bytes.Written);
        Span<byte> rng = stackalloc byte[32]; RandomHelper.ExportState(rng);
        State(ReplayDigestKind.Rng, 1, rng);
        _bytes.Clear(); _session.Clock.WriteReplayState(_bytes);
        State(ReplayDigestKind.Clock, 1, _bytes.Written);
        _session.Arm.WriteDigests(_writer);
        if (_sourceWriter != null)
        {
            Span<byte> empty = stackalloc byte[4]; empty.Clear();
            for (int domain = 6; domain < 10; domain++) _sourceWriter.State((ReplayDigestKind)domain, 1, empty);
            _sourceDigest = _sourceWriter.End();
        }
        return _writer.End();
    }

    private void State(ReplayDigestKind domain, ushort schema, ReadOnlySpan<byte> bytes)
    {
        _writer.State(domain, schema, bytes); _sourceWriter?.State(domain, schema, bytes);
    }

    internal ReplayInputDigest CaptureSourceCheckpoint()
    {
        ReplayAdmission.Require(_sourceWriter != null, "source checkpoint hashing was not enabled at admission");
        Capture(); return _sourceDigest;
    }

    internal void ObserveEffects()
    {
        int count = 0;
        for (var effect = World.Effects.Items; effect != null; effect = effect.Next)
        {
            ReplayAdmission.Require(++count <= Capacity, "effect list overflow/cycle");
            if (_effectOrdinals.ContainsKey(effect)) continue;
            ReplayAdmission.Require(_effectOrdinals.Count < Capacity, "effect identity capacity");
            _effectOrdinals.Add(effect, checked(++_nextEffect));
        }
    }

    private void Object(GameObject obj)
    {
        ReplayAdmission.Require(_seen.Count < Capacity && _seen.Add(obj), "duplicate/overflow semantic object inventory");
        _bytes.Clear(); _bytes.Value((ushort)1);
        ReplayScalarCodec.Write(_bytes, obj);
        _bytes.Value(obj.Graphic); _bytes.Value(obj.Hue);
        _bytes.Value(obj.X); _bytes.Value(obj.Y); _bytes.Value(obj.Z);
        WriteText(obj.TextContainer);
        WriteAverage(DamageAverage(obj));
        if (obj is Entity entity)
        {
            ReplayAdmission.Require(entity.TryRecord(out var record), "entity without an authoritative record");
            ReplayComponentCodec.Write(_bytes, record);
            ReplayScalarCodec.Write(_bytes, entity);
            if (entity is Item item) ReplayScalarCodec.Write(_bytes, item);
            if (entity is Mobile mobile)
            {
                ReplayScalarCodec.Write(_bytes, mobile);
                ReplayMobileLook.Write(_bytes, mobile.FrameCache, _session.Arm.Policy.Mode == ReplayPlaybackMode.Parity);
            }
            if (entity is PlayerMobile player)
            {
                ReplayScalarCodec.Write(_bytes, player);
                WriteWalker(player.Walker);
                // World/session records are owned by the real player record, never by a fabricated entity.
                WriteWorld();
            }
        }
        else if (obj is GameEffect effect)
        {
            ReplayAdmission.Require(!effect.EcsEntity.IsNull, "effect without authoritative state");
            ReplayComponentCodec.Write(_bytes, effect.EcsEntity);
            ReplayScalarCodec.Write(_bytes, effect);
            if (effect is FixedEffect fixedEffect) ReplayScalarCodec.Write(_bytes, fixedEffect);
            else if (effect is MovingEffect moving) ReplayScalarCodec.Write(_bytes, moving);
            else if (effect is DragEffect drag) ReplayScalarCodec.Write(_bytes, drag);
            else if (effect is LightningEffect lightning) ReplayScalarCodec.Write(_bytes, lightning);
            else throw new System.IO.InvalidDataException("UNSUPPORTED_INPUT: unregistered effect state");
        }
        else if (obj is Land land)
        {
            ReplayScalarCodec.Write(_bytes, land);
            _bytes.Value(land.YOffsets.Top); _bytes.Value(land.YOffsets.Right); _bytes.Value(land.YOffsets.Left); _bytes.Value(land.YOffsets.Bottom);
        }
        else if (obj is Static scenery) ReplayScalarCodec.Write(_bytes, scenery);
        else if (obj is Multi multi) ReplayScalarCodec.Write(_bytes, multi);
        else throw new System.IO.InvalidDataException("UNSUPPORTED_INPUT: unregistered world object state");
        var identity = Resolve(obj);
        _writer.Entity(identity, _bytes.Written); _sourceWriter?.Entity(identity, _bytes.Written);
        // Pose includes actual mutable visual inputs; resource handles/cache membership never enter this domain.
        _bytes.Clear(); Span<byte> id = stackalloc byte[40]; identity.Encode(id); _bytes.Bytes(id);
        _bytes.Value(obj.Graphic); _bytes.Value(obj.Hue); _bytes.Value(obj.X); _bytes.Value(obj.Y); _bytes.Value(obj.Z);
        _bytes.Value(obj.PriorityZ); _bytes.Value(obj.AlphaHue); _bytes.Value(obj.AlphaSnap); _bytes.Value(obj.AllowedToDraw); _bytes.Value(obj.ViewFlipped);
        if (obj is Mobile pose)
        {
            _bytes.Value(pose.Offset); _bytes.Value(pose.AnimIndex); _bytes.Value((byte)pose.Direction);
            ReplayMobileLook.Write(_bytes, pose.FrameCache, _session.Arm.Policy.Mode == ReplayPlaybackMode.Parity);
        }
        State(ReplayDigestKind.PoseVisual, 1, _bytes.Written);
    }

    public ReplayObjectIdentity Resolve(GameObject obj)
    {
        uint facet = checked((uint)World.MapIndex);
        if (obj is Entity entity)
            return new(entity is Mobile ? ReplayObjectKind.Mobile : ReplayObjectKind.Item, entity.Serial, Actions.GenerationOf(entity), facet, 0, 0, 0, 0, 0);
        if (obj is GameEffect effect)
        {
            ReplayAdmission.Require(_effectOrdinals.TryGetValue(effect, out uint ordinal), "unregistered effect identity");
            return new(ReplayObjectKind.Effect, 0, 0, facet, 0, 0, 0, 0, ordinal);
        }
        uint bx = (uint)obj.X / 8, by = (uint)obj.Y / 8;
        if (obj is Multi multi)
        {
            foreach (var house in World.HouseManager.Houses)
                for (int i = 0; i < house.Components.Count; i++)
                    if (ReferenceEquals(house.Components[i], multi))
                        return new(ReplayObjectKind.Multi, house.Serial, 0, facet, Maps.ActivationSequence, Maps.ActivationOrdinal, bx, by, (uint)i);
            throw new System.IO.InvalidDataException("UNSUPPORTED_INPUT: multi without a declared house/fixture identity");
        }
        ReplayAdmission.Require(obj is Land or Static, "unknown placement identity");
        return new(obj is Land ? ReplayObjectKind.Land : ReplayObjectKind.Static, 0, 0, facet,
            Maps.ActivationSequence, Maps.ActivationOrdinal, bx, by,
            obj is Static scenery ? checked((uint)scenery.MapStaticOrdinal) : (uint)(obj.Y % 8 * 8 + obj.X % 8));
    }

    private void WriteWorld()
    {
        ReplayScalarCodec.Write(_bytes, World);
        _bytes.Value(ChildStamp(World.Ecs.Mirror));
        _bytes.Value((uint)World.ClientFeatures.Flags); _bytes.Value((uint)World.ClientLockedFeatures.Flags);
        ReplayScalarCodec.Write(_bytes, World.Light);
        ReplayScalarCodec.Write(_bytes, World.TargetManager); ReplayScalarCodec.Write(_bytes, World.TargetManager.LastTargetInfo);
        _bytes.Value(World.Mobiles.Count); foreach (var mobile in World.Mobiles.Values) _bytes.Value(mobile.Serial);
        _bytes.Value(World.Items.Count); foreach (var item in World.Items.Values) _bytes.Value(item.Serial);
        _bytes.Value(World.ActiveItemCount); for (int i = 0; i < World.ActiveItemCount; i++) _bytes.Value(World.ActiveItemAt(i).Serial);
        var removals = PendingRemovals(World); _bytes.Value(removals.Count); foreach (uint serial in removals) _bytes.Value(serial);
        var player = World.PlayerState; ReplayScalarCodec.Write(_bytes, player);
        _bytes.Value(player.Abilities.Length); foreach (var ability in player.Abilities) _bytes.Value((ushort)ability);
        _bytes.Value(player.Skills.Length);
        foreach (var skill in player.Skills)
        {
            _bytes.Value(skill.Name); _bytes.Value(skill.Index); _bytes.Value(skill.IsClickable); _bytes.Value((byte)skill.Lock);
            _bytes.Value(skill.ValueFixed); _bytes.Value(skill.BaseFixed); _bytes.Value(skill.CapFixed);
        }
        WriteSet(player.AutoOpenedCorpses); WriteSet(player.ManualOpenedCorpses);
        int n = 0; foreach (var pair in player.BuffIcons) { RequireKeySlot(n); _keys[n++] = (uint)pair.Key; }
        _keys.AsSpan(0, n).Sort(); _bytes.Value(n);
        for (int i = 0; i < n; i++)
        {
            var buff = player.BuffIcons[(BuffIconType)_keys[i]];
            _bytes.Value((uint)buff.Type); _bytes.Value(buff.Graphic); _bytes.Value(buff.Timer); _bytes.Value(buff.Text);
        }
        var party = World.Party;
        _bytes.Value(party.Leader); _bytes.Value(party.Inviter); _bytes.Value(party.CanLoot);
        _bytes.Value(party.PartyHealTimer); _bytes.Value(party.PartyHealTarget);
        _bytes.Value(party.Members.Length);
        foreach (var member in party.Members)
        {
            _bytes.Value(member != null);
            if (member != null) { _bytes.Value(member.Serial); _bytes.Value(member.Name); }
        }
        var properties = Properties(World.OPL); n = 0;
        foreach (uint serial in properties.Keys) { RequireKeySlot(n); _keys[n++] = serial; }
        _keys.AsSpan(0, n).Sort(); _bytes.Value(n);
        for (int i = 0; i < n; i++)
        {
            var property = properties[_keys[i]];
            _bytes.Value(property.Serial); _bytes.Value(property.Revision); _bytes.Value(property.Name); _bytes.Value(property.Data); _bytes.Value(property.NameCliloc);
            _bytes.Value(property.Clilocs?.Length ?? -1);
            if (property.Clilocs != null) foreach (int cliloc in property.Clilocs) _bytes.Value(cliloc);
        }
        var corpses = Corpses(World.CorpseManager); _bytes.Value(corpses.Count);
        for (int i = 0; i < corpses.Count; i++)
        {
            var corpse = corpses.GetAt(i); _bytes.Value(corpse.CorpseSerial); _bytes.Value(corpse.ObjectSerial);
            _bytes.Value((byte)corpse.Direction); _bytes.Value(corpse.IsRunning);
        }
        ReplayScalarCodec.Write(_bytes, World.BoatMovingManager);
        var houses = Houses(World.HouseManager); n = 0;
        foreach (uint serial in houses.Keys) { RequireKeySlot(n); _keys[n++] = serial; }
        _keys.AsSpan(0, n).Sort(); _bytes.Value(n);
        for (int i = 0; i < n; i++)
        {
            var house = houses[_keys[i]];
            _bytes.Value(house.Serial); _bytes.Value(house.Revision); _bytes.Value(house.IsCustom); _bytes.Value(house.Bounds);
            _bytes.Value(house.Components.Count);
            foreach (var multi in house.Components)
            {
                _bytes.Value(multi.Graphic); _bytes.Value(multi.Hue); _bytes.Value(multi.X); _bytes.Value(multi.Y); _bytes.Value(multi.Z);
                _bytes.Value((uint)multi.State); _bytes.Value(multi.IsDestroyed); _bytes.Value(multi.TileSeq);
            }
        }
        var journal = JournalManager.Entries; _bytes.Value(journal.Count);
        for (int i = 0; i < journal.Count; i++)
        {
            var entry = journal.GetAt(i);
            _bytes.Value(entry.Name); _bytes.Value(entry.Text); _bytes.Value(entry.Time.Ticks); _bytes.Value((byte)entry.Time.Kind);
            _bytes.Value(entry.Font); _bytes.Value(entry.Hue); _bytes.Value(entry.IsUnicode); _bytes.Value((byte)entry.TextType); _bytes.Value((byte)entry.MessageType);
        }
        PacketHandlers.Handler.WriteReplayState(_bytes, _keys);
        World.Map.WriteReplayState(_bytes, this, _keys);
        _bytes.Value(World.TextOwners.Count); foreach (var owner in World.TextOwners) { _bytes.Value(owner.Serial); _bytes.Value(Actions.GenerationOf(owner)); }
        _bytes.Value(_nextEffect);
        WriteExtendedModels();
        _session.WriteHostState(_bytes);
    }

    private void WriteWalker(WalkerManager walker)
    {
        ReplayScalarCodec.Write(_bytes, walker);
        ReplayAdmission.Require(walker.StepsCount >= 0 && walker.StepsCount <= walker.StepInfos.Length, "prediction step count");
        for (int i = 0; i < walker.StepsCount; i++) ReplayScalarCodec.Write(_bytes, walker.StepInfos[i]);
        foreach (uint key in FastWalkKeys(walker.FastWalkStack)) _bytes.Value(key);
    }
    private void WriteSet(HashSet<uint> set)
    {
        int n = 0; foreach (uint serial in set) { RequireKeySlot(n); _keys[n++] = serial; }
        _keys.AsSpan(0, n).Sort(); _bytes.Value(n); for (int i = 0; i < n; i++) _bytes.Value(_keys[i]);
    }
    private static void RequireKeySlot(int n) => ReplayAdmission.Require(n < Capacity, "semantic key inventory overflow");
    private void WriteGeometry()
    {
        var geometry = Actions.Geometry;
        _bytes.Value(geometry.CameraX); _bytes.Value(geometry.CameraY); _bytes.Value(geometry.CameraZ);
        _bytes.Value(geometry.Width); _bytes.Value(geometry.Height); _bytes.Value(geometry.ZoomBits); _bytes.Value(geometry.DpiBits);
        _bytes.Value(Actions.LogicalWidth); _bytes.Value(Actions.LogicalHeight);
        _bytes.Value(Actions.CameraAnchor); _bytes.Value(Actions.CameraAnchorGeneration); _bytes.Value(Actions.CameraGeneration);
    }
    private void WriteJournalTabs(Profile profile)
    {
        int n = 0; foreach (string key in profile.JournalTabs.Keys) { RequireKeySlot(n); _journalKeys[n++] = key; }
        _journalKeys.AsSpan(0, n).Sort(_compareJournalNames); _bytes.Value(n);
        for (int i = 0; i < n; i++)
        {
            string key = _journalKeys[i]; _bytes.Value(key);
            var types = profile.JournalTabs[key]; _bytes.Value(types.Length);
            foreach (var type in types) _bytes.Value((byte)type);
        }
        Array.Clear(_journalKeys, 0, n);
    }
    private void WriteSelection(BaseGameObject obj)
    {
        _bytes.Value(obj != null);
        if (obj is GameObject gameObject) { Span<byte> id = stackalloc byte[40]; Resolve(gameObject).Encode(id); _bytes.Bytes(id); }
        else ReplayAdmission.Require(obj == null, "unregistered selected object identity");
    }
    private void WriteText(TextContainer container)
    {
        _bytes.Value(container != null); if (container == null) return;
        _bytes.Value(container.Size); _bytes.Value(container.MaxSize);
        int count = 0;
        for (var text = container.Items; text != null; text = text.Next)
        {
            ReplayAdmission.Require(++count <= Capacity, "text list overflow/cycle");
            _bytes.Value(text.Alpha); _bytes.Value(text.Hue); _bytes.Value(text.IsDestroyed); _bytes.Value(text.IsTransparent);
            _bytes.Value(text.Time); _bytes.Value(text.SecondTime); _bytes.Value((byte)text.Type);
            _bytes.Value(text.X); _bytes.Value(text.Y); _bytes.Value(text.OffsetY);
            _bytes.Value(text.RenderedText != null);
            if (text.RenderedText is { } rendered)
            {
                _bytes.Value(rendered.Text); _bytes.Value(rendered.IsUnicode); _bytes.Value(rendered.Font); _bytes.Value(rendered.Hue);
                _bytes.Value((int)rendered.Align); _bytes.Value((ushort)rendered.FontStyle); _bytes.Value(rendered.MaxWidth); _bytes.Value(rendered.MaxHeight);
                _bytes.Value(rendered.IsHTML); _bytes.Value(rendered.HTMLColor); _bytes.Value(rendered.HasBackgroundColor);
            }
        }
        _bytes.Value(count);
    }
    private void WriteAverage(AverageOverTime average)
    {
        _bytes.Value(average != null); if (average == null) return;
        _bytes.Value(AverageWindow(average).Ticks); _bytes.Value(AverageSum(average));
        _bytes.Value(average.LastAverage); _bytes.Value(average.LastAveragePerSecond);
        var values = AverageValues(average); _bytes.Value(values.Count);
        foreach (var entry in values) { _bytes.Value(entry.Timestamp); _bytes.Value(entry.Value); }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_childStamp")] private static extern ref ulong ChildStamp(WorldMirror world);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_toRemove")] private static extern ref List<uint> PendingRemovals(World world);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_keys")] private static extern ref uint[] FastWalkKeys(FastWalkStack stack);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_itemsProperties")] private static extern ref Dictionary<uint, ItemProperty> Properties(ObjectPropertiesListManager manager);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_houses")] private static extern ref Dictionary<uint, House> Houses(HouseManager manager);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_corpses")] private static extern ref Deque<CorpseInfo> Corpses(CorpseManager manager);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_averageOverTime")] private static extern ref AverageOverTime DamageAverage(GameObject obj);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_timeWindow")] private static extern ref TimeSpan AverageWindow(AverageOverTime average);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_sum")] private static extern ref double AverageSum(AverageOverTime average);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_values")] private static extern ref Queue<(uint Timestamp, double Value)> AverageValues(AverageOverTime average);

    public void Dispose() { _writer.Dispose(); _sourceWriter?.Dispose(); _seen.Clear(); _effectOrdinals.Clear(); _bytes.Actions = null; }
}
#endif
