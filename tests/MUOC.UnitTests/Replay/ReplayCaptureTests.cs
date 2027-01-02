#if MUOC_DEVTOOLS
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using MUOC.Replay;
using MUOC.UnitTests.TestSupport;
using Uo.Replay;
using Xunit;

namespace MUOC.UnitTests.Replay;

public sealed class ReplayCaptureTests
{
    internal static ReplayHeader Header(ReplayCaptureMode mode = ReplayCaptureMode.FullClient)
    {
        var table = new[]
        {
            new ReplayPacketDefinition(ReplayPacketDirection.Server, 0x1B, 37),
            new ReplayPacketDefinition(ReplayPacketDirection.Server, 0x55, 1),
            new ReplayPacketDefinition(ReplayPacketDirection.Server, 0x73, 2),
            new ReplayPacketDefinition(ReplayPacketDirection.Server, 0xD8, -1, 1),
            new ReplayPacketDefinition(ReplayPacketDirection.Client, 0x02, 7),
            new ReplayPacketDefinition(ReplayPacketDirection.Client, 0x73, 2)
        };
        return ReplayFormatTests.Header() with
        {
            Provenance = ReplayProvenance.Normalized, CaptureMode = mode,
            WireVersion = new(7, 0, 103, 0), ProtocolDialect = "uo-classic",
            PacketTable = table, PacketTableSha256 = ReplayHeader.ComputePacketTableSha256(table)
        };
    }

    internal static byte[] Entry()
    {
        var p = new byte[37]; p[0] = 0x1B;
        BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(1), Header().Bootstrap.PlayerSerial);
        return p;
    }

    internal static int Length(byte id) => id switch { 0x1B => 37, 0x55 => 1, 0x73 => 2, 0xD8 => -1, 0x02 => 7, _ => -2 };

    // whatever settings.json holds, the recording names the backend that was chosen from it
    [Theory]
    [InlineData("gles", "\"gles\"")]
    [InlineData("GLES", "\"gles\"")]
    [InlineData(" Fna ", "\"fna\"")]
    [InlineData("", "\"fna\"")]
    [InlineData(null, "\"fna\"")]
    [InlineData("vulkan", "\"fna\"")]
    [InlineData("SDLGPU", "\"sdlgpu\"")]
    [InlineData("auto", "\"auto\"")]
    public void GraphicsBackend_IsRecordedAsParsed(string setting, string recorded)
    {
        ReplaySetting entry = ReplayAdmission.CaptureSettings(new MUOC.Configuration.Settings { GraphicsBackend = setting })
            .Single(s => s.Key == "graphics_backend");
        Assert.Equal(recorded, entry.Value);
        using var sink = new ReplayRecordingSink(new MemoryStream(), Header() with { Settings = new[] { entry } }, Length);

        // the fingerprint too
        Assert.Equal(Fingerprint(recorded.Trim('"')), Fingerprint(setting));

        static byte[] Fingerprint(string backend)
        {
            var bytes = new ReplayCanonicalBuffer();
            ReplayConfigurationCodec.WriteCommon(bytes, new MUOC.Configuration.Settings { GraphicsBackend = backend }, new MUOC.Configuration.Profile());

            return bytes.Written.ToArray();
        }
    }

    // from before the setting, from when it was recorded as written, and with the first two backends
    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("\"fna\"")]
    [InlineData("\"gles\"")]
    public void AnOldRecording_StillLoads(string recorded)
    {
        ReplaySetting[] settings = ReplayAdmission.CaptureSettings(new MUOC.Configuration.Settings { ForceDriver = 1 })
            .Where(s => s.Key is "force_driver" or "own_window").ToArray();

        if (recorded != null)
        {
            settings = settings.Append(new ReplaySetting("graphics_backend", ReplayValueType.Text, recorded)).ToArray();
        }

        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header() with { Settings = settings }, Length);
        sink.Server(Entry(), 0, 0, 1);
        sink.EndFrame(0, 1);
        sink.Complete(0);
        output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        Assert.True(reader.ReadNext(out var begin));
        Assert.Equal(ReplayEventKind.BeginWorld, begin.Kind);
    }

    [Fact]
    public void Compatibility_IsRecordedAsLegacy()
    {
        ReplaySetting[] settings = ReplayAdmission.CaptureSettings(new MUOC.Configuration.Settings { WorldRendererSetting = "compatibility", WorldRenderer = "legacy", GraphicsBackend = "sdlgpu" });
        Assert.Equal("legacy", settings.Single(s => s.Key == "world_renderer").Value);
        ReplayAdmission.ValidateInventories(Header() with { Settings = settings, Profile = ReplayAdmission.CaptureProfile(new MUOC.Configuration.Profile()) });
    }

    [Fact]
    public void PageStepsAreCapturedAndHistoricalHeadersDefaultOff()
    {
        var settings = new MUOC.Configuration.Settings { GpuPageSteps = true };
        Assert.Equal("true", ReplayAdmission.CaptureSettings(settings).Single(s => s.Key == "gpu_page_steps").Value);
        settings.GpuPageSteps = false;
        var now = Header() with { Settings = ReplayAdmission.CaptureSettings(settings) };
        var old = now with { Settings = now.Settings.Where(s => s.Key != "gpu_page_steps").ToArray() };
        Assert.Equal(now.Settings, ReplayAdmission.CopyHeader(old).Settings);
    }

    [Fact]
    public void AFullHeader_FromBeforeGraphicsBackend_IsThatOfFna()
    {
        ReplayHeader now = Header() with
        {
            Settings = ReplayAdmission.CaptureSettings(new MUOC.Configuration.Settings { GraphicsBackend = "fna" }),
            Profile = ReplayAdmission.CaptureProfile(new MUOC.Configuration.Profile())
        };
        ReplayHeader old = now with { Settings = now.Settings.Where(s => s.Key != "graphics_backend").ToArray() };
        Assert.Throws<InvalidDataException>(() => ReplayAdmission.ValidateIdentity(old, now));
        ReplayAdmission.ValidateIdentity(ReplayAdmission.CopyHeader(old), now);
        var manifest = new ReplaySceneManifest(old with { Facets = [new ReplayFacet(0, 64, 64)] }, new string('a', 64), [new ReplayMapBlock(0, 0, 0)]);
        Assert.Contains(manifest.Header.Settings, s => s.Key == "graphics_backend");
    }

    // The settings of a header as the client wrote them before it had device_recreate, with every default: what it was, so it is not
    // made from today's list. A new setting needs its value for such a recording in ReplayAdmission.WithLaterSettings.
    private const string BeforeDeviceRecreate = """
        cot_gradient_shader:Boolean=true settings_version:Int64=2 fps:Int64=0 vsync:Boolean=true screen_scale:FloatBits=3f800000
        window_position:Text=null window_size:Text=null window_display:Text=null is_win_maximized:Boolean=true login_music:Boolean=true
        login_music_volume:Int64=70 run_mouse_in_separate_thread:Boolean=true force_driver:UInt64=0 world_renderer:Text=auto
        gpu_art_starvation:Boolean=false gpu_force_point:Boolean=false gpu_shadow_source_parity:Boolean=false gpu_tie_order_explicit:Boolean=false
        ui_gump_dirty:Boolean=false text_quad_cache:Boolean=false skip_draw_when_minimized:Boolean=true throttle_update_when_inactive:Boolean=false
        present_at_display_rate:Boolean=true vsync_present_on_change:Boolean=true present_rate_multiple:Int64=1 vsync_mailbox:Boolean=false
        event_loop_max_wait_ms:Int64=16 event_loop_idle_wait:Boolean=true event_loop_idle_max_wait_ms:Int64=250 asset_ready_wake:Boolean=false
        chunk_ring_prefetch:Boolean=false land_ready:Boolean=false asset_prefetch_on_packet:Boolean=false mobile_fade_in:Boolean=false
        item_fade_in:Boolean=false fade_time_based:Boolean=true idle_on_spawn:Boolean=false view_margin:Boolean=false
        chunk_light_cache:Boolean=false view_margin_cull:Boolean=false view_margin_walk:Boolean=false view_margin_body:Boolean=false
        light_occlusion:Boolean=true light_occlusion_cache:Boolean=true light_occlusion_bake:Boolean=true
        light_occlusion_bake_world_phase:Boolean=true light_alpha_fade:Boolean=false light_range:Boolean=false light_range_tiles:Int64=0
        light_budget:Int64=256 light_batch:Boolean=true legacy_instanced_sprites:Boolean=true legacy_chunk_items:Boolean=false
        legacy_flush_lazy:Boolean=true legacy_small_flush:Int64=0 render_metadata:Boolean=false render_animation_phase:Boolean=false
        render_group_metadata:Boolean=false worldmap_idle_loop:Boolean=false world_map_tiles:Boolean=false world_map_ground_textures:Boolean=true
        event_loop_linux:Boolean=false event_loop_macos:Boolean=false own_window:Boolean=false graphics_backend:Text="fna" sdl_audio:Boolean=false
        art_container_prefetch:Boolean=false gump_decode_budget:Boolean=false gump_layout_v2:Boolean=false gump_layout_cache:Boolean=false
        gump_resend_patch:Boolean=false item_prep_rows:Boolean=false item_pick_early_reject:Boolean=false anim_frame_count_tables:Boolean=false
        anim_atlas_lru:Boolean=false atlas_lru:Boolean=true shared_cliloc:Boolean=false art_layout_cache:Boolean=false opl_request_budget:Int64=0
        walk_maxz_continue:Boolean=false depth_model:Boolean=false land_surface_clip:Boolean=false wet_surface_depth:Boolean=false
        mobile_wall_order:Boolean=false mobile_strip_order:Boolean=false effect_mobile_order:Boolean=false pick_drawn_order:Boolean=false
        step_drain:Boolean=false step_pace_slow:Boolean=false effect_pool:Boolean=true cot_gradient_mesh_outside:Boolean=true
        mobile_reentry_step:Boolean=false span_reader:Boolean=true net_ring:Boolean=false text_string_cache:Boolean=true
        world_renderer_resolved:Text=gpu world_renderer_override:Text=null
        """;

    internal static ReplaySetting[] SettingsBeforeDeviceRecreate() => BeforeDeviceRecreate.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
        .Select(s => s.Split(':', '=')).Select(s => new ReplaySetting(s[0], Enum.Parse<ReplayValueType>(s[1]), s[2])).ToArray();

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // and from before graphics_backend
    public void AFullHeader_FromBeforeDeviceRecreate_IsThatWithoutIt(bool older)
    {
        ReplaySetting[] settings = SettingsBeforeDeviceRecreate();
        Assert.Equal(97, settings.Length);
        ReplayHeader old = Header() with
        {
            Settings = settings.Where(s => !older || s.Key != "graphics_backend").ToArray(),
            Profile = ReplayAdmission.CaptureProfile(new MUOC.Configuration.Profile())
        };
        ReplayHeader now = ReplayAdmission.CopyHeader(old);
        ReplayAdmission.ValidateInventories(now);
        Assert.Equal("false", now.Settings.Single(s => s.Key == "device_recreate").Value);
        Assert.Equal(settings, now.Settings.Where(s => s.Key is not ("device_recreate" or "gpu_page_steps" or "stable_tie_order" or "seasonal_graphics" or "classicuo_winter")));
        // in the client's own order, which a session compares with
        Assert.Equal(ReplayAdmission.CaptureSettings(new MUOC.Configuration.Settings()).Select(s => s.Key), now.Settings.Select(s => s.Key));
        ReplayAdmission.ValidateIdentity(ReplayAdmission.CopyHeader(now), now);
        var manifest = new ReplaySceneManifest(old with { Facets = [new ReplayFacet(0, 64, 64)] }, new string('a', 64), [new ReplayMapBlock(0, 0, 0)]);
        Assert.Equal(now.Settings, manifest.Header.Settings);
    }

    [Theory]
    [InlineData("stable_tie_order")]
    [InlineData("seasonal_graphics")]
    public void ALaterSetting_IsInTheFingerprintOnlyWhenOn(string key)
    {
        bool season = key == "seasonal_graphics";
        byte[] off = Fingerprint(new() { SeasonalGraphics = false }), on = Fingerprint(new() { StableTieOrder = !season, SeasonalGraphics = season });
        var expected = new ReplayCanonicalBuffer();
        expected.Value(key);
        expected.Value(true);
        byte[] entry = expected.Written.ToArray();
        int at = on.AsSpan().IndexOf(entry);
        Assert.True(at > 0);
        Assert.Equal(off, on[..at].Concat(on[(at + entry.Length)..]));

        static byte[] Fingerprint(MUOC.Configuration.Settings settings)
        {
            var bytes = new ReplayCanonicalBuffer();
            ReplayConfigurationCodec.WriteCommon(bytes, settings, new MUOC.Configuration.Profile());
            return bytes.Written.ToArray();
        }
    }

    // a checkpoint of then has the settings that there were then
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheFingerprintOfAnOldRecording_HasNoLaterSetting(bool backend)
    {
        var settings = new MUOC.Configuration.Settings();
        byte[] now = Common(true, true), later = Entry("device_recreate", b => b.Value(false));

        if (!backend)
        {
            later = [.. Entry("graphics_backend", b => b.Value("fna")), .. later];
        }

        int at = now.AsSpan().IndexOf(later);
        Assert.True(at > 0);
        Assert.Equal(now[..at].Concat(now[(at + later.Length)..]), Common(backend, false));

        byte[] Common(bool withBackend, bool withRecreate)
        {
            var bytes = new ReplayCanonicalBuffer();
            ReplayConfigurationCodec.WriteCommon(bytes, settings, new MUOC.Configuration.Profile(), withBackend, withRecreate);

            return bytes.Written.ToArray();
        }

        static byte[] Entry(string key, Action<ReplayCanonicalBuffer> value)
        {
            var bytes = new ReplayCanonicalBuffer();
            bytes.Value(key);
            value(bytes);

            return bytes.Written.ToArray();
        }
    }

    [Fact]
    public void HeaderBeforeFirstWorldPacket()
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        Assert.Equal("CUORPLY1"u8.ToArray(), output.ToArray()[..8]);
        sink.Server(Entry(), 0, 0, 1);
        sink.EndFrame(0, 1); sink.Complete(0);
        output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        Assert.True(reader.ReadNext(out var begin));
        Assert.Equal(ReplayEventKind.BeginWorld, begin.Kind);
        Assert.True(reader.ReadNext(out var packet));
        Assert.Equal(0x1B, packet.ServerPacket.Bytes[0]);
    }

    [Fact]
    public void DecodedReceiveAndDispatchTimesPreserved()
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        sink.Server(Entry(), 120, 220, 1);
        sink.Server(new byte[] { 0x73, 19 }, 230, 500, 1);
        sink.EndFrame(500, 1); sink.Complete(500);
        output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        var seen = 0;
        while (reader.ReadNext(out var e))
        {
            if (e.Kind != ReplayEventKind.ServerPacket) continue;
            Assert.Equal(ReplayPhase.Packet, e.Phase);
            Assert.Equal(seen == 0 ? 120UL : 230UL, e.ServerPacket.ReceivedUs);
            Assert.Equal(seen++ == 0 ? 220UL : 500UL, e.TimeUs);
        }
        Assert.Equal(2, seen);
    }

    [Fact]
    public void SpanCopiedBeforeReuse()
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        var entry = Entry(); sink.Server(entry, 0, 0, 1); entry.AsSpan().Fill(0xCC);
        sink.EndFrame(0, 1); sink.Complete(0); output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        var packets = new System.Collections.Generic.List<byte[]>();
        while (reader.ReadNext(out var e))
            if (e.Kind == ReplayEventKind.ServerPacket) packets.Add(e.ServerPacket.Bytes.ToArray());
        Assert.Equal(Entry(), Assert.Single(packets));
    }

    [Theory]
    [InlineData(0x80)] [InlineData(0x91)] [InlineData(0x8C)] [InlineData(0xEF)]
    [InlineData(0xCF)] [InlineData(0xA9)] [InlineData(0xB3)] [InlineData(0x00)]
    public void OutboundSecretsNeverStored(int id)
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        sink.Server(Entry(), 0, 0, 1);
        var p = Enumerable.Repeat((byte)0xAB, 65).ToArray(); p[0] = (byte)id;
        Assert.Throws<InvalidDataException>(() => sink.Outgoing(p, 0, 1, ReplayPhase.Packet));
        Assert.Throws<InvalidDataException>(() => sink.Complete(0));
        Assert.DoesNotContain(Convert.ToHexString(p), Convert.ToHexString(output.ToArray()));
    }

    [Fact]
    public void AllInWorldOutgoingCapturedWithCause()
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        ulong packetCause = sink.Server(Entry(), 0, 0, 1);
        sink.Outgoing(new byte[] { 0x73, 9 }, 0, 1, ReplayPhase.Packet);
        ulong actionCause = sink.Action(new(ReplayActionKind.Turn, ReplayActionOrigin.User, 0, 0, 1, 0, 2, 0, 0, 0), 0, 1);
        sink.Outgoing(new byte[] { 2, 2, 3, 0, 0, 0, 0 }, 0, 1, ReplayPhase.LocalInput);
        sink.EndFrame(0, 1); sink.Complete(0); output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        int count = 0;
        while (reader.ReadNext(out var e))
            if (e.Kind == ReplayEventKind.OutgoingPacket)
            {
                Assert.Equal(count++ == 0 ? packetCause : actionCause, e.OutgoingPacket.CauseSequence);
                Assert.Equal(ReplayOutgoingDisposition.Enqueued, e.OutgoingPacket.Disposition);
            }
        Assert.Equal(2, count);
    }

    [Theory]
    [InlineData(ReplayActionKind.Renderer, 1)]
    [InlineData(ReplayActionKind.Tier, 2)]
    [InlineData(ReplayActionKind.Setting, 0)]
    [InlineData(ReplayActionKind.Profile, 0)]
    public void LocalRendererTierWindowSettingsRecorded(ReplayActionKind kind, long value)
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        sink.Server(Entry(), 0, 0, 1);
        var a = new ReplayAction(kind, ReplayActionOrigin.User, 0, 0, 0, 0, value, 0, 0, 0);
        sink.Action(a, 0, 1, kind == ReplayActionKind.Setting ? "Gpu"u8 : default);
        sink.EndFrame(0, 1); sink.Complete(0); output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        int count = 0;
        while (reader.ReadNext(out var e))
            if (e.Kind == ReplayEventKind.ClientAction) { Assert.Equal(a, e.ClientAction); count++; }
        Assert.Equal(1, count);
    }

    [Fact]
    public void OverflowOrKillLeavesUnfinalizedFile()
    {
        using var output = new MemoryStream();
        using (var sink = new ReplayRecordingSink(output, Header(), Length, maxEvents: 2))
        {
            sink.Server(Entry(), 0, 0, 1);
            Assert.Throws<InvalidDataException>(() => sink.Server(new byte[] { 0x55 }, 0, 0, 1));
            Assert.Throws<InvalidDataException>(() => sink.Complete(0));
        }
        output.Position = 0;
        Assert.Throws<InvalidDataException>(() => ReplayReader.Open(output, new()));
    }

    [Fact]
    public void MissingPrefixCannotPretendSnapshot()
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        Assert.Throws<InvalidDataException>(() => sink.Server(new byte[] { 0x55 }, 0, 0, 1));
        Assert.Throws<InvalidDataException>(() => sink.Complete(0));
    }

    [Fact]
    public void ExactLabelRefusedWithoutIndependentSourceObserver()
    {
        using var output = new MemoryStream();
        Assert.Throws<InvalidDataException>(() => new ReplayRecordingSink(output,
            Header() with { Provenance = ReplayProvenance.Exact }, Length));
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void WindowViewportBytesAreCopied()
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        sink.Server(Entry(), 0, 0, 1);
        byte[] viewport = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(viewport.AsSpan(8), 2048);
        BinaryPrimitives.WriteUInt32LittleEndian(viewport.AsSpan(12), 1536);
        sink.Action(new(ReplayActionKind.Window, ReplayActionOrigin.User, 0, 0, 0x3f800000, 0, 1024, 768, 2048, 1536), 0, 1, viewport);
        viewport.AsSpan().Fill(0xAA); sink.EndFrame(0, 1); sink.Complete(0); output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        int count = 0;
        while (reader.ReadNext(out var e))
            if (e.Kind == ReplayEventKind.ClientAction)
            { Assert.Equal(2048u, BinaryPrimitives.ReadUInt32LittleEndian(e.ClientActionData[8..])); count++; }
        Assert.Equal(1, count);
    }

    [Fact]
    public void SemanticPublicationAndFadeObservationCaptured()
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        ulong cause = sink.Server(Entry(), 0, 0, 1);
        byte[] payload = new byte[328];
        byte[] hash = Enumerable.Repeat((byte)0x19, 32).ToArray();
        int n = ReplayPayloads.Publication(payload, cause, 1, 0, 2, 3, 4, ReplayPublicationKind.PublishBlock, hash);
        sink.Observation(ReplayEventKind.SemanticPublication, 0, 1, ReplayPhase.Packet, payload.AsSpan(0, n));
        n = ReplayPayloads.Presentation(payload, ReplayPresentationKind.FadeStart, 0, cause, 6400);
        sink.Observation(ReplayEventKind.PresentationDecision, 0, 1, ReplayPhase.LocalInput, payload.AsSpan(0, n));
        sink.EndFrame(0, 1);
        n = ReplayPayloads.StateHash(payload, 1, new byte[320]);
        sink.Observation(ReplayEventKind.StateCheckpointHash, 0, 1, ReplayPhase.FrameEnd, payload.AsSpan(0, n));
        payload.AsSpan().Fill(0xCC); sink.Complete(0); output.Position = 0;
        using var reader = ReplayReader.Open(output, new());
        int count = 0;
        while (reader.ReadNext(out var e))
        {
            if (e.Kind == ReplayEventKind.SemanticPublication) { Assert.Equal(hash, e.Publication.ContentSha256.ToArray()); count++; }
            if (e.Kind == ReplayEventKind.PresentationDecision) { Assert.Equal(6400UL, e.Presentation.DurationUs); count++; }
            if (e.Kind == ReplayEventKind.StateCheckpointHash) { Assert.Equal(new byte[320], e.Payload[8..].ToArray()); count++; }
        }
        Assert.Equal(3, count);
    }

    [Fact]
    public void CaptureCopiesAllocateNothingAndPerformNoIo()
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length, maxEvents: 8192);
        sink.Server(Entry(), 0, 0, 1);
        byte[] ping = new byte[] { 0x73, 9 };
        long headerBytes = output.Length;
        AllocationAssert.Zero(() => sink.Server(ping, 0, 0, 1));
        Assert.Equal(headerBytes, output.Length);
    }

    [Fact]
    public void MovementKeyNeverEntersRecording()
    {
        using var output = new MemoryStream();
        using var sink = new ReplayRecordingSink(output, Header(), Length);
        sink.Server(Entry(), 0, 0, 1);
        Assert.Throws<InvalidDataException>(() => sink.Outgoing(new byte[] { 2, 0, 1, 0x12, 0x34, 0x56, 0x78 }, 0, 1, ReplayPhase.Packet));
        Assert.Throws<InvalidDataException>(() => sink.Complete(0));
    }

    [Theory]
    [InlineData("username", false)] [InlineData("password", false)]
    [InlineData("Username", true)] [InlineData("ServerName", true)]
    [InlineData("relay_key", false)] [InlineData("encryption", false)]
    public void CredentialAndConnectionMetadataRejectedBeforeHeader(string key, bool profile)
    {
        using var output = new MemoryStream();
        var entry = new ReplaySetting(key, ReplayValueType.Text, "t10_private_metadata_canary");
        var header = Header();
        header = profile ? header with { Profile = header.Profile.Append(entry).ToArray() }
            : header with { Settings = header.Settings.Append(entry).ToArray() };
        Assert.Throws<InvalidDataException>(() => { using var sink = new ReplayRecordingSink(output, header, Length); });
        Assert.Equal(0, output.Length);
    }
}
#endif
