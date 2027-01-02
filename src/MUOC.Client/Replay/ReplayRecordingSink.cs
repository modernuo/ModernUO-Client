#if MUOC_DEVTOOLS
#nullable disable
using System;
using System.Buffers.Binary;
using System.IO;
using System.Globalization;
using Uo.Buffers;
using Uo.Replay;

namespace MUOC.Replay;

internal sealed class ReplayRecordingSink : IDisposable
{
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly ReplayWriter _writer;
    private readonly ReplayHeader _header;
    private readonly int[] _server = new int[256], _client = new int[256];
    private readonly EventSlot[] _events;
    private byte[] _storage, _scratch;
    private int _count, _bytes, _drained;
    private ulong _sequence, _incoming, _outgoing, _cause, _frame = 1, _time;
    private ReplayPhase _phase;
    private bool _failed, _complete, _entered, _closed;

    private struct EventSlot
    {
        internal ReplayEventKind Kind;
        internal ulong Sequence, Time, Frame;
        internal ReplayPhase Phase;
        internal int Offset, Length;
    }

    internal ReplayRecordingSink(Stream output, ReplayHeader header, Func<byte, int> lengths,
        int maxEvents = 4096, int maxBytes = 4194304)
    {
        // No exact-source label until an independent live-world CUOCHK1 observer is coordinated with T4.
        if (header == null || header.Provenance != ReplayProvenance.Normalized ||
            header.CaptureMode is not (ReplayCaptureMode.FullClient or ReplayCaptureMode.Headless or ReplayCaptureMode.Imported))
            throw new InvalidDataException("UNSUPPORTED_INPUT: exact capture requires independent source-world observations");
        if (maxEvents is < 2 or > 1048576 || maxBytes is < 128 or > 268435456 || lengths == null)
            throw new ArgumentOutOfRangeException(nameof(maxEvents));
        ValidateMetadata(header.Settings, profile: false); ValidateMetadata(header.Profile, profile: true);
        Array.Fill(_server, int.MinValue); Array.Fill(_client, int.MinValue);
        foreach (var row in header.PacketTable)
        {
            if (Secret(row.Id) || row.Length != lengths(row.Id) ||
                row.VariableLengthOffset != (row.Length == -1 ? 1 : 0))
                throw new InvalidDataException("UNSUPPORTED_INPUT: recording packet table");
            (row.Direction == ReplayPacketDirection.Server ? _server : _client)[row.Id] = row.Length;
        }
        _writer = new ReplayWriter(output, header, new());
        _header = header with { PacketTable = (ReplayPacketDefinition[])header.PacketTable.Clone() };
        _events = new EventSlot[maxEvents]; _time = header.InitialTimeUs;
        try
        {
            _storage = BufferPool.Rent<byte>(maxBytes);
            _scratch = BufferPool.Rent<byte>(1048576);
            // The requested bound, rather than a pool bucket's larger length, governs capacity.
            _capacity = maxBytes;
            int n = ReplayPayloads.World(_scratch, 1, header.Bootstrap.Features, header.Bootstrap.Facet);
            Add(ReplayEventKind.BeginWorld, _time, 1, ReplayPhase.BeforeUpdate, _scratch.AsSpan(0, n));
        }
        catch { Dispose(); throw; }
    }

    private readonly int _capacity;
    internal ReplayHeader Header => _header;
    internal ulong LastSequence => _sequence;

    private static bool Secret(byte id) => id is 0x00 or 0x5D or 0x80 or 0x83 or 0x86 or 0x8C or 0x91 or
        0xA0 or 0xA4 or 0xA8 or 0xA9 or 0xB3 or 0xCF or 0xEF or 0xF8;

    private enum MetadataShape
    {
        Unsupported, Boolean, Integer, NonnegativeInteger, Byte, UInt16, UInt32, Scale,
        Point, Size, Renderer, ResolvedRenderer, RendererOverride, LegacyRenderer, GraphicsBackend
    }

    private static void ValidateMetadata(ReplaySetting[] values, bool profile)
    {
        if (values == null) throw new InvalidDataException("INVALID_INPUT: missing recording inventory");
        foreach (var entry in values)
        {
            if (entry?.Key == null || entry.Value == null || entry.Schema != 1 ||
                !ValidMetadataValue(entry, profile ? ProfileShape(entry.Key) : SettingsShape(entry.Key)))
                throw new InvalidDataException("UNSUPPORTED_INPUT: recording inventory name, type or value shape");
        }
    }

    private static bool ValidMetadataValue(ReplaySetting entry, MetadataShape shape)
    {
        string value = entry.Value;
        switch (shape)
        {
            case MetadataShape.Boolean:
                return entry.Type == ReplayValueType.Boolean && value is "true" or "false";
            case MetadataShape.Integer:
            case MetadataShape.NonnegativeInteger:
                return entry.Type == ReplayValueType.Int64 && CanonicalInt(value, out int number) &&
                    (shape != MetadataShape.NonnegativeInteger || number >= 0);
            case MetadataShape.Byte:
            case MetadataShape.UInt16:
            case MetadataShape.UInt32:
                return entry.Type == ReplayValueType.UInt64 &&
                    uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out uint unsigned) &&
                    unsigned.ToString(CultureInfo.InvariantCulture) == value &&
                    unsigned <= (shape == MetadataShape.Byte ? byte.MaxValue : shape == MetadataShape.UInt16 ? ushort.MaxValue : uint.MaxValue);
            case MetadataShape.Scale:
                return entry.Type == ReplayValueType.FloatBits && value.Length == 8 &&
                    uint.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint bits) &&
                    bits.ToString("x8", CultureInfo.InvariantCulture) == value &&
                    float.IsFinite(BitConverter.UInt32BitsToSingle(bits)) && BitConverter.UInt32BitsToSingle(bits) > 0;
            case MetadataShape.Point:
            case MetadataShape.Size:
                if (entry.Type != ReplayValueType.Text) return false;
                if (value == "null") return true;
                if (value.Length < 5 || value[0] != '[' || value[^1] != ']') return false;
                string[] coordinates = value[1..^1].Split(',');
                return coordinates.Length == 2 && CanonicalInt(coordinates[0], out int x) &&
                    CanonicalInt(coordinates[1], out int y) && (shape != MetadataShape.Size || x > 0 && y > 0);
            case MetadataShape.Renderer:
                return entry.Type == ReplayValueType.Text && value is "auto" or "gpu" or "legacy";
            case MetadataShape.ResolvedRenderer:
                return entry.Type == ReplayValueType.Text && value is "gpu" or "legacy";
            case MetadataShape.RendererOverride:
                return entry.Type == ReplayValueType.Text && value is "null" or "\"auto\"" or "\"gpu\"" or "\"legacy\"";
            case MetadataShape.GraphicsBackend:
                return entry.Type == ReplayValueType.Text && value is "null" or "\"fna\"" or "\"gles\"" or "\"sdlgpu\"" or "\"auto\"";
            case MetadataShape.LegacyRenderer:
                return entry.Type == ReplayValueType.Text && value is "Legacy" or "Gpu";
            default:
                return false;
        }
    }

    private static bool CanonicalInt(string value, out int number) =>
        int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number) &&
        number.ToString(CultureInfo.InvariantCulture) == value;

    // Closed recording inventory, independent of mutable client settings and the broader admission schema.
    // Free text (display names, spell formats, journal labels and file lists) is deliberately unsupported.
    private static MetadataShape SettingsShape(string key) => key switch
    {
        "cot_gradient_shader" or "vsync" or "is_win_maximized" or
        "login_music" or "run_mouse_in_separate_thread" or
        "gpu_art_starvation" or "gpu_page_steps" or "gpu_force_point" or "gpu_shadow_source_parity" or
        "gpu_tie_order_explicit" or "ui_gump_dirty" or "text_quad_cache" or
        "skip_draw_when_minimized" or "throttle_update_when_inactive" or "present_at_display_rate" or
        "vsync_present_on_change" or "vsync_mailbox" or
        "event_loop_idle_wait" or "asset_ready_wake" or "chunk_ring_prefetch" or "land_ready" or
        "asset_prefetch_on_packet" or "mobile_fade_in" or "item_fade_in" or
        "fade_time_based" or "idle_on_spawn" or "view_margin" or
        "chunk_light_cache" or "view_margin_cull" or "view_margin_walk" or
        "view_margin_body" or "light_occlusion" or "light_occlusion_cache" or
        "light_occlusion_bake" or "light_occlusion_bake_world_phase" or "light_alpha_fade" or
        "light_range" or "light_batch" or "legacy_instanced_sprites" or
        "legacy_chunk_items" or "legacy_flush_lazy" or "render_metadata" or "render_animation_phase" or
        "render_group_metadata" or "worldmap_idle_loop" or "world_map_tiles" or "world_map_ground_textures" or "event_loop_linux" or
        "event_loop_macos" or "own_window" or "device_recreate" or "sdl_audio" or "art_container_prefetch" or "gump_decode_budget" or
        "gump_layout_v2" or "gump_layout_cache" or "gump_resend_patch" or
        "item_prep_rows" or "item_pick_early_reject" or "anim_frame_count_tables" or
        "anim_atlas_lru" or "atlas_lru" or "shared_cliloc" or "art_layout_cache" or
        "walk_maxz_continue" or "depth_model" or "land_surface_clip" or
        "wet_surface_depth" or "mobile_wall_order" or "mobile_strip_order" or
        "effect_mobile_order" or "pick_drawn_order" or "stable_tie_order" or "seasonal_graphics" or "classicuo_winter" or "step_drain" or "step_pace_slow" or
        "cot_gradient_mesh_outside" or
        "mobile_reentry_step" or "span_reader" or
        "net_ring" or "text_string_cache" => MetadataShape.Boolean,
        "screen_scale" => MetadataShape.Scale,
        "window_position" => MetadataShape.Point,
        "force_driver" => MetadataShape.Byte,
        "world_renderer" => MetadataShape.Renderer,
        "graphics_backend" => MetadataShape.GraphicsBackend,
        "world_renderer_resolved" => MetadataShape.ResolvedRenderer,
        "world_renderer_override" => MetadataShape.RendererOverride,
        "renderer" => MetadataShape.LegacyRenderer,
        "fps" or "settings_version" or "login_music_volume" or
        "event_loop_max_wait_ms" or "event_loop_idle_max_wait_ms" or "light_range_tiles" or
        "light_budget" or "opl_request_budget" or "legacy_small_flush" or "present_rate_multiple" => MetadataShape.NonnegativeInteger,
        "window_size" => MetadataShape.Size,
        _ => MetadataShape.Unsupported
    };

    private static MetadataShape ProfileShape(string key) => key switch
    {
        "shadows" or "EnableSound" or "EnableMusic" or
        "EnableFootstepsSound" or "EnableCombatMusic" or "ReproduceSoundsInBackground" or
        "ScaleSpeechDelay" or "SaveJournalToFile" or "ForceUnicodeJournal" or
        "IgnoreAllianceMessages" or "IgnoreGuildMessages" or "EnabledSpellHue" or
        "EnabledSpellFormat" or "EnabledCriminalActionQuery" or "EnabledBeneficialCriminalActionQuery" or
        "EnableStatReport" or "EnableSkillReport" or "UseOldStatusGump" or
        "StatusGumpBarMutuallyExclusive" or "HighlightGameObjects" or "HighlightMobilesByParalize" or
        "HighlightMobilesByPoisoned" or "HighlightMobilesByInvul" or "ShowMobilesHP" or
        "DrawRoofs" or "TreeToStumps" or "EnableCaveBorder" or
        "HideVegetation" or "NoColorObjectsOutOfRange" or "UseCircleOfTransparency" or "CircleOfTransparencyFloor" or
        "EnableMousewheelScaleZoom" or "SaveScaleAfterClose" or "RestoreScaleAfterUnpressCtrl" or
        "BandageSelfOld" or "EnableDeathScreen" or "EnableBlackWhiteEffect" or
        "UseTooltip" or "EnablePathfind" or "UseShiftToPathfind" or
        "AlwaysRun" or "AlwaysRunUnlessHidden" or "FastRotation" or
        "SmoothMovements" or "HoldDownKeyTab" or "HoldShiftForContext" or
        "HoldShiftToSplitStack" or "GameWindowLock" or "GameWindowFullSize" or
        "WindowBorderless" or "TopbarGumpIsMinimized" or "TopbarGumpIsDisabled" or
        "UseAlternativeLights" or "UseCustomLightLevel" or "UseColoredLights" or
        "UseDarkNights" or "ActivateChatAfterEnter" or "ActivateChatAdditionalButtons" or
        "ActivateChatShiftEnterSupport" or "UseObjectsFading" or "HoldDownKeyAltToCloseAnchored" or
        "CloseAllAnchoredGumpsInGroupWithRightClick" or "HoldAltToMoveGumps" or "HideScreenshotStoredInMessage" or
        "CastSpellsByOneClick" or "BuffBarTime" or "FastSpellsAssign" or
        "AutoOpenDoors" or "SmoothDoors" or "AutoOpenCorpses" or
        "SkipEmptyCorpse" or "DisableDefaultHotkeys" or "DisableArrowBtn" or
        "DisableTabBtn" or "DisableCtrlQWBtn" or "DisableAutoMove" or
        "EnableDragSelect" or "OverrideContainerLocation" or "HueContainerGumps" or
        "DragSelectHumanoidsOnly" or "DragSelectHostileOnly" or "DragSelectAsAnchor" or
        "NameOverheadToggled" or "NameOverheadShowGump" or "NameOverheadShowHpBar" or
        "ShowTargetRangeIndicator" or "PartyInviteGump" or "CustomBarsToggled" or
        "CBBlackBGToggled" or "ShowInfoBar" or "CounterBarEnabled" or
        "CounterBarHighlightOnChange" or "CounterBarHighlightOnAmount" or "CounterBarDisplayAbbreviatedAmount" or
        "ShowSkillsChangedMessage" or "ShowStatsChangedMessage" or "ShadowsEnabled" or
        "ShadowsStatics" or "AuraOnMouse" or "AnimatedWaterEffect" or
        "PartyAura" or "UseXBR" or "HideChatGradient" or
        "StandardSkillsGump" or "ShowNewMobileNameIncoming" or "ShowNewCorpseNameIncoming" or
        "ReduceFPSWhenInactive" or "OverrideAllFonts" or "OverrideAllFontsIsUnicode" or
        "SallosEasyGrab" or "JournalDarkMode" or "ScaleItemsInsideContainers" or
        "DoubleClickToLootInsideContainers" or "UseLargeContainerGumps" or "RelativeDragAndDropItems" or
        "HighlightContainerWhenSelected" or "UseNewTargetSystem" or "UseKrEquipUnequipPacket" or
        "ShowHouseContent" or "SaveHealthbars" or "TextFading" or
        "UseSmoothBoatMovement" or "IgnoreStaminaCheck" or "ShowJournalClient" or
        "ShowJournalObjects" or "ShowJournalSystem" or "ShowJournalGuildAlly" or
        "WorldMapFlipMap" or "WorldMapTopMost" or "WorldMapFreeView" or
        "WorldMapShowParty" or "WorldMapShowCoordinates" or "WorldMapShowMouseCoordinates" or
        "WorldMapShowSextantCoordinates" or "WorldMapShowMobiles" or "WorldMapShowPlayerName" or
        "WorldMapShowPlayerBar" or "WorldMapShowGroupName" or "WorldMapShowGroupBar" or
        "WorldMapShowMarkers" or "WorldMapShowMarkersNames" or "WorldMapShowMarkerIcons" or
        "WorldMapShowMultis" or "WorldMapShowGridIfZoomed" or "WorldMapAllowPositionalTarget" or
        "ShowDPSWithDamageNumbers" or "UseAlternateJournal" or "OverheadPartyMessages" => MetadataShape.Boolean,
        "SoundVolume" or "MusicVolume" or "SpeechDelay" or
        "BackpackStyle" or "MobileHPType" or "MobileHPShowWhen" or
        "FieldsType" or "CircleOfTransparencyRadius" or "CircleOfTransparencyType" or
        "VendorGumpHeight" or "TooltipDelayBeforeDisplay" or "TooltipDisplayZoom" or
        "TooltipBackgroundOpacity" or "LightLevelType" or "CloseHealthBarType" or
        "AutoOpenCorpseRange" or "CorpseOpenOptions" or "DragSelectModifierKey" or
        "OverrideContainerLocationSetting" or "DragSelectStartX" or "DragSelectStartY" or
        "NameOverheadTypeAllowed" or "InfoBarHighlightType" or "CounterBarAbbreviatedAmount" or
        "CounterBarHighlightAmount" or "CounterBarCellSize" or "ShowSkillsChangedDeltaValue" or
        "TerrainShadowsLevel" or "AuraUnderFeetType" or "GridLootType" or
        "WorldMapWidth" or "WorldMapHeight" or "WorldMapFont" or
        "WorldMapZoomIndex" or "WorldMapNameStyle" => MetadataShape.Integer,
        "ChatFont" or "TooltipFont" or "LightLevel" or
        "ContainersScale" => MetadataShape.Byte,
        "SpeechHue" or "WhisperHue" or "EmoteHue" or
        "YellHue" or "PartyMessageHue" or "GuildMessageHue" or
        "AllyMessageHue" or "ChatMessageHue" or "InnocentHue" or
        "PartyAuraHue" or "FriendHue" or "CriminalHue" or
        "CanAttackHue" or "EnemyHue" or "MurdererHue" or
        "BeneficHue" or "HarmfulHue" or "NeutralHue" or
        "PoisonHue" or "ParalyzedHue" or "InvulnerableHue" or
        "TooltipTextHue" => MetadataShape.UInt16,
        "DefaultScale" => MetadataShape.Scale,
        "WindowClientBounds" or "ContainerDefaultPosition" or "GameWindowPosition" or
        "GameWindowSize" or "GameWindowWindowedPosition" or "GameWindowWindowedSize" or
        "TopbarGumpPosition" or "OverrideContainerLocationPosition" => MetadataShape.Point,
        "GrabBagSerial" => MetadataShape.UInt32,
        _ => MetadataShape.Unsupported
    };

    private void Require(bool condition, string message)
    {
        if (condition) return;
        _failed = true;
        throw new InvalidDataException("INCOMPLETE: " + message);
    }

    internal void Invalidate(string reason) { Require(false, reason); }
    internal void Abort() => _failed = true;

    private void Current()
    {
        if (_thread != Environment.CurrentManagedThreadId)
        {
            _failed = true;
            throw new InvalidOperationException("Recording requires the mutation thread");
        }
        Require(!_failed && !_complete && _storage != null, "recording is failed, finalized or disposed");
    }

    private void Packet(ReadOnlySpan<byte> packet, bool outgoing)
    {
        Current();
        Require(!packet.IsEmpty && packet.Length <= 1048500, "decoded packet size");
        byte id = packet[0];
        // Reject before any copy, including movement/extended fast-walk key material.
        Require(!Secret(id), "credential/account/relay packet refused");
        int length = (outgoing ? _client : _server)[id];
        Require(length != int.MinValue && (length == -1 ? packet.Length >= 3 &&
            BinaryPrimitives.ReadUInt16BigEndian(packet[1..]) == packet.Length : length == packet.Length),
            "unknown or malformed decoded packet");
        Require(id != 0xBF || packet.Length >= 5 && BinaryPrimitives.ReadUInt16BigEndian(packet[3..]) is not (1 or 2),
            "fast-walk keys refused");
        Require(!outgoing || id != 2 || packet.Length == 7 && BinaryPrimitives.ReadUInt32BigEndian(packet[3..]) == 0,
            "fast-walk key refused");
    }

    internal ulong Server(ReadOnlySpan<byte> packet, ulong receivedUs, ulong timeUs, ulong frame)
    {
        Packet(packet, false);
        Require(receivedUs <= timeUs, "receive timestamp follows dispatch");
        if (!_entered)
        {
            Require(packet[0] == 0x1B && packet.Length == 37 &&
                BinaryPrimitives.ReadUInt32BigEndian(packet[1..]) == _header.Bootstrap.PlayerSerial,
                "missing clean game-entry prefix");
            _entered = true;
        }
        int n = ReplayPayloads.ServerPacket(_scratch, ++_incoming, receivedUs, packet);
        return _cause = Add(ReplayEventKind.ServerPacket, timeUs, frame, ReplayPhase.Packet, _scratch.AsSpan(0, n));
    }

    internal ulong Action(in ReplayAction action, ulong timeUs, ulong frame, ReadOnlySpan<byte> data = default)
    {
        Current();
        Require(_entered && data.Length <= 1048472 && (action.Kind != ReplayActionKind.PredictMove || action.C == 0),
            "action before entry, oversize action or fast-walk key");
        int n = ReplayPayloads.ClientAction(_scratch, action, data);
        return _cause = Add(ReplayEventKind.ClientAction, timeUs, frame, ReplayPhase.LocalInput, _scratch.AsSpan(0, n));
    }

    internal void Outgoing(ReadOnlySpan<byte> packet, ulong timeUs, ulong frame, ReplayPhase phase,
        ReplayOutgoingDisposition disposition = ReplayOutgoingDisposition.Enqueued)
    {
        Packet(packet, true); Require(_entered && _cause != 0, "outgoing without causal input");
        int n = ReplayPayloads.OutgoingPacket(_scratch, ++_outgoing, timeUs, 0, _cause,
            disposition, packet);
        Add(ReplayEventKind.OutgoingPacket, timeUs, frame, phase, _scratch.AsSpan(0, n));
    }

    internal void Schedule(ReplayEventKind kind, in ReplaySchedule schedule, ulong frame)
    {
        Current(); Require(kind is ReplayEventKind.Update or ReplayEventKind.DrawBoundary, "schedule kind");
        int n = ReplayPayloads.Schedule(_scratch, schedule);
        Add(kind, schedule.TicksUs, frame, kind == ReplayEventKind.Update ? ReplayPhase.BeforeUpdate : ReplayPhase.Draw, _scratch.AsSpan(0, n));
    }

    // Only the closed T1 semantic vocabulary is accepted. No opaque diagnostics, raw scripts or state dumps.
    internal void Observation(ReplayEventKind kind, ulong timeUs, ulong frame, ReplayPhase phase, ReadOnlySpan<byte> payload)
    {
        Current(); Require(kind is ReplayEventKind.VisualControl or ReplayEventKind.SemanticPublication or
            ReplayEventKind.PresentationDecision or ReplayEventKind.StateCheckpointHash or ReplayEventKind.ClockBoundary or
            ReplayEventKind.RngReset or ReplayEventKind.SnapshotMarker, "unregistered observation kind");
        Add(kind, timeUs, frame, phase, payload);
    }

    internal void EndFrame(ulong timeUs, ulong frame)
    {
        Current(); Require(_entered && !_closed, "empty or duplicate completed frame");
        Add(ReplayEventKind.FrameEnd, timeUs, frame, ReplayPhase.FrameEnd, default); _closed = true;
    }

    private ulong Add(ReplayEventKind kind, ulong timeUs, ulong frame, ReplayPhase phase, ReadOnlySpan<byte> payload)
    {
        Current();
        Require(_count < _events.Length && payload.Length <= 1048536 && payload.Length <= _capacity - _bytes,
            "recording buffer overflow");
        Require(timeUs >= _time && frame >= _frame && frame > 0 && (frame == _frame ? phase >= _phase : _closed),
            "recording time/frame/phase regression");
        if (frame > _frame) _closed = false;
        var slot = new EventSlot { Kind = kind, Sequence = ++_sequence, Time = timeUs, Frame = frame, Phase = phase,
            Offset = _bytes, Length = payload.Length };
        payload.CopyTo(_storage.AsSpan(_bytes)); _bytes += payload.Length; _events[_count++] = slot;
        _frame = frame; _time = timeUs; _phase = phase;
        return slot.Sequence;
    }

    // Explicit cold boundary: file writes, encoding and Deflate never run from a dispatch/update/draw hook.
    internal void Drain()
    {
        Current();
        try
        {
            for (; _drained < _count; _drained++)
            {
                ref var s = ref _events[_drained];
                _writer.Append(new(s.Kind, s.Sequence, s.Time, s.Frame, s.Phase, _storage.AsSpan(s.Offset, s.Length)));
            }
            _count = _drained = _bytes = 0;
        }
        catch { _failed = true; throw; }
    }

    internal void Complete(ulong timeUs)
    {
        Current(); Require(_entered && _closed, "completion requires a clean prefix and completed frame");
        int n = ReplayPayloads.World(_scratch, 1, 0, 0);
        Add(ReplayEventKind.EndWorld, timeUs, _frame, ReplayPhase.FrameEnd, _scratch.AsSpan(0, n));
        Drain();
        try { _writer.Complete(); _complete = true; }
        catch { _failed = true; throw; }
    }

    public void Dispose()
    {
        if (_thread != Environment.CurrentManagedThreadId) throw new InvalidOperationException("Recording dispose thread");
        _writer?.Dispose();
        if (_storage != null) { _storage.AsSpan().Clear(); BufferPool.Return(_storage); _storage = null; }
        if (_scratch != null) { _scratch.AsSpan().Clear(); BufferPool.Return(_scratch); _scratch = null; }
    }
}
#endif
