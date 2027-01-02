#if MUOC_DEVTOOLS
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MUOC.Configuration;
using Microsoft.Xna.Framework;
using Uo.Replay;

namespace MUOC.Replay;

public readonly record struct ReplayTimelineEntry(ulong Sequence, ReplayEventKind Kind, string PayloadSha256,
    ulong TimeUs = 0, ulong FrameId = 0, ReplayPhase Phase = ReplayPhase.BeforeUpdate, ushort Schema = 1, bool Optional = false)
{
    public static ReplayTimelineEntry Observe(in ReplayEvent e) => new(e.Sequence,e.Kind,
        Convert.ToHexStringLower(SHA256.HashData(e.Payload)),e.TimeUs,e.FrameId,e.Phase,e.Schema,e.Optional);
}

public sealed class ReplayArmSettings
{
    private readonly ReplaySetting[] _expected, _observed, _profile;
    private readonly ReplaySetting[] _baseline;
    private static readonly byte[] EmptyInventory = new byte[4];
    internal ReplayHash SharedInputHash { get; }
    public ReplayVariantPolicy Policy { get; }
    public string FeatureArm { get; }
    public string ReferenceKey { get; }
    public IReadOnlyList<ReplaySetting> Settings => Array.AsReadOnly(_observed);
    public IReadOnlyList<ReplaySetting> Profile => Array.AsReadOnly(_profile);
    internal ReplayArmSettings(ReplayVariantPolicy policy, ReplaySetting[] expected, ReplaySetting[] observed, ReplaySetting[] profile, ReplaySetting[] baseline, ReplayHash sharedInputHash, string featureArm)
    {
        SharedInputHash = sharedInputHash;
        FeatureArm = featureArm;
        ReferenceKey = ReplayIdentityEnvelope.ReferenceKey(sharedInputHash, featureArm, policy,
            Encode(baseline), Encode(expected), Encode(observed), Encode(profile));
        Policy = policy with { CommonFeatures = Array.AsReadOnly(policy.CommonFeatures.ToArray()), FeatureEvents = Array.AsReadOnly(policy.FeatureEvents.ToArray()) };
        _expected = (ReplaySetting[])expected.Clone(); _observed = (ReplaySetting[])observed.Clone(); _profile = (ReplaySetting[])profile.Clone();
        _baseline = (ReplaySetting[])baseline.Clone();
    }
    private static byte[] Encode(IEnumerable<ReplaySetting> settings)
    {
        using var stream = new MemoryStream();
        Span<byte> n = stackalloc byte[4];
        // Length-prefix every field; an empty overlay still has its explicit zero count.
        var values = settings.OrderBy(s => s.Key, StringComparer.Ordinal).ToArray();
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(n, values.Length); stream.Write(n);
        foreach (var s in values)
        {
            foreach (string field in new[] { s.Key, ((byte)s.Type).ToString(CultureInfo.InvariantCulture), s.Schema.ToString(CultureInfo.InvariantCulture), s.Value })
            {
                byte[] utf8 = ReplayAdmission.StrictUtf8.GetBytes(field);
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(n, utf8.Length); stream.Write(n); stream.Write(utf8);
            }
        }
        return stream.ToArray();
    }
    public void WriteDigests(ReplayInputDigestWriter writer)
    {
        RequireWriterIdentity(writer);
        // Frozen T1 slots 6-9 retain explicit empty inventories in CUORID4.
        // Settings/profile/renderer values live only in CUOARM and the arm records.
        for (int i = 6; i < 10; i++) writer.State((ReplayDigestKind)i, 1, EmptyInventory);
    }
    private void RequireWriterIdentity(ReplayInputDigestWriter writer) => ReplayAdmission.Require(writer.SharedInputHash == SharedInputHash && writer.ArmReferenceKey == ReferenceKey, "digest arm identity mismatch");
    public string Get(string key) => _observed.Single(s=>s.Key==key).Value;
    // Observations come from the actual active client after applying the policy, not the expected values.
    public ReplayArmSettings WithObserved(string key, string value)
    {
        var observed = (ReplaySetting[])_observed.Clone();
        int i = Array.FindIndex(observed,s=>s.Key==key);
        ReplayAdmission.Require(i >= 0,"unknown observed setting");
        observed[i] = observed[i] with { Value = value };
        return new(Policy,_expected,observed,_profile,_baseline,SharedInputHash,FeatureArm);
    }
    public void ValidateObserved(IReadOnlyList<ReplaySetting> actualSettings, IReadOnlyList<ReplaySetting> actualProfile)
    {
        ReplayAdmission.Require(_expected.SequenceEqual(actualSettings) && _profile.SequenceEqual(actualProfile),"actual arm settings/profile differ from declared policy");
        if (Policy.Mode == ReplayPlaybackMode.Parity)
        {
            string renderer = Policy.Renderer == ReplayRenderer.Gpu ? "gpu" : "legacy";
            ReplayAdmission.Require(actualSettings.Single(s=>s.Key=="world_renderer_resolved").Value == renderer,"actual renderer selection");
        }
    }
    internal void ValidateObserved() => ValidateObserved(_observed,_profile);
    internal bool SameBase(ReplayArmSettings other) => _baseline.OrderBy(s => s.Key, StringComparer.Ordinal).SequenceEqual(other._baseline.OrderBy(s => s.Key, StringComparer.Ordinal));
}

internal static class ReplayAdmission
{
    internal static readonly UTF8Encoding StrictUtf8 = new(false, true);
    internal static void RequireUnicode(string value)
    {
        Require(value != null, "missing text");
        try { _ = StrictUtf8.GetByteCount(value); }
        catch (EncoderFallbackException) { throw new InvalidDataException("INVALID_INPUT: malformed Unicode"); }
    }
    public static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidDataException("INVALID_INPUT: " + reason);
    }
    internal static void RequireHash(string hash) => Require(hash != null && hash.Length == 64 && hash.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f'),"SHA-256");
    public static void ValidateSelector(SnapshotSelector s)
    {
        Require(s != null,"missing selector"); RequireHash(s.RecordingSha256);
        RequireUnicode(s.CameraVariant); RequireUnicode(s.FeatureArm);
        Require(s.Epoch > 0 && s.LastSequence > 0 && Enum.IsDefined(s.Tier) && (s.FreezePolicy & ~ReplayFreezePolicy.All) == 0 &&
            !string.IsNullOrWhiteSpace(s.CameraVariant) && !string.IsNullOrWhiteSpace(s.FeatureArm),"selector fields");
    }
    public static void ValidateTimeline(IReadOnlyList<ReplayTimelineEntry> required, IReadOnlyList<ReplayTimelineEntry> actual)
    {
        Require(required != null && required.Count > 0 && actual != null && required.Count == actual.Count,"missing timeline events");
        ulong previous = 0;
        for (int i=0;i<required.Count;i++)
        {
            RequireHash(required[i].PayloadSha256);
            Require(required[i].Sequence > previous && required[i] == actual[i],"timeline event/payload/order differs");
            previous = required[i].Sequence;
        }
    }
    /// <summary>Stream must be immutable and exclusively owned, positioned at zero. Physical file hash is distinct from T1's aggregate hash.
    /// Required entries are the independently reviewed/captured full input transcript, including local predictive
    /// moves, publications, RNG and frame markers; a container alone cannot prove an omitted real-world action.</summary>
    public static ReplayFrameToken ValidateSource(Stream source, SnapshotSelector selector,
        ReplayHeader runtimeIdentity, IReadOnlyList<ReplayTimelineEntry> required, ulong sessionGeneration, ulong cameraGeneration, ReplaySceneManifest manifest, ReplayLimits limits = null)
    {
        ValidateSelector(selector);
        Require(manifest != null && manifest.RecordingSha256 == selector.RecordingSha256, "manifest recording identity");
        Require(source != null && source.CanRead && source.CanSeek && source.Position == 0, "immutable seekable source at zero required");
        string physicalFileSha256 = Convert.ToHexStringLower(SHA256.HashData(source));
        source.Position = 0;
        Require(physicalFileSha256 == selector.RecordingSha256,"wrong recording file");
        using var reader = ReplayReader.Open(source, limits ?? new ReplayLimits());
        ReplayHeader recorded=CopyHeader(reader.Header);
        ValidateIdentity(recorded,manifest.Header);
        ValidateIdentity(recorded,CopyHeader(runtimeIdentity));
        Require(required != null && required.Count > 0,"missing source timeline declaration");
        int cursor=0; ulong epoch=0, time=0; bool found=false, draw=false;
        while(reader.ReadNext(out var e))
        {
            Require(cursor < required.Count && required[cursor++] == ReplayTimelineEntry.Observe(e),"missing/changed source timeline event");
            if(e.Kind == ReplayEventKind.BeginWorld) epoch=e.World.Epoch;
            if(epoch == selector.Epoch && e.FrameId == selector.FrameId)
            {
                if(e.Kind == ReplayEventKind.DrawBoundary) draw=true;
                if(e.Kind == ReplayEventKind.FrameEnd)
                {
                    Require(e.Sequence == selector.LastSequence && draw,"selector is not a completed drawn frame");
                    time=e.TimeUs; found=true;
                }
            }
        }
        reader.ValidateComplete();
        Require(cursor == required.Count && found,"missing selector/frame marker/timeline tail");
        return ReplayFrameToken.From(selector,time,sessionGeneration,cameraGeneration);
    }
    // A recording from before graphics_backend was made on FNA, one from before device_recreate made no new device. Everything that
    // is compared or resolved is such a copy; the slots of the recorded setting actions are those of the header without it.
    private static ReplaySetting[] WithLaterSettings(ReplaySetting[] settings) =>
        With(With(With(With(With(With((ReplaySetting[])settings.Clone(), "own_window", S("graphics_backend", "fna")), "graphics_backend", S("device_recreate", false)),
            "gpu_art_starvation", S("gpu_page_steps", false)), "pick_drawn_order", S("stable_tie_order", false)),
            "stable_tie_order", S("seasonal_graphics", false)),
            "seasonal_graphics", S("classicuo_winter", true));
    private static ReplaySetting[] With(ReplaySetting[] settings, string previous, ReplaySetting later)
    {
        int after = Array.FindIndex(settings, s => s?.Key == previous);
        return after < 0 || HasSetting(settings, later.Key) ? settings : [.. settings[..(after + 1)], later, .. settings[(after + 1)..]];
    }
    internal static bool HasSetting(ReplaySetting[] settings, string key) => settings.Any(s => s?.Key == key);
    // "compatibility" is the name in Options; recordings and arms say "legacy"
    private static string WorldName(string renderer) => string.Equals(renderer?.Trim(), "compatibility", StringComparison.OrdinalIgnoreCase) ? "legacy" : renderer;
    public static ReplayHeader CopyHeader(ReplayHeader h) => h with
    {
        PacketTable=(ReplayPacketDefinition[])h.PacketTable.Clone(),PackFiles=(ReplayContentHash[])h.PackFiles.Clone(),
        Facets=(ReplayFacet[])h.Facets.Clone(),Settings=WithLaterSettings(h.Settings),Profile=(ReplaySetting[])h.Profile.Clone(),
        LooseContent=(ReplayContentHash[])h.LooseContent.Clone(),Clocks=(ReplayClockDomain[])h.Clocks.Clone(),RngStreams=(ReplayRngStream[])h.RngStreams.Clone()
    };
    public static void ValidateIdentity(ReplayHeader recorded, ReplayHeader runtime)
    {
        ValidateInventories(recorded); ValidateInventories(runtime);
        // Record equality handles scalar/immutable records; array identity is replaced only after comparing contents.
        Require(recorded.PacketTable.SequenceEqual(runtime.PacketTable) && recorded.PackFiles.SequenceEqual(runtime.PackFiles) &&
            recorded.Facets.SequenceEqual(runtime.Facets) && recorded.Settings.SequenceEqual(runtime.Settings) &&
            recorded.Profile.SequenceEqual(runtime.Profile) && recorded.Clocks.SequenceEqual(runtime.Clocks) &&
            recorded.RngStreams.SequenceEqual(runtime.RngStreams) && recorded.LooseContent.SequenceEqual(runtime.LooseContent),"pack/protocol/settings/profile/clock/RNG inventory mismatch");
        Require(recorded == runtime with { PacketTable=recorded.PacketTable,PackFiles=recorded.PackFiles,Facets=recorded.Facets,
            Settings=recorded.Settings,Profile=recorded.Profile,Clocks=recorded.Clocks,RngStreams=recorded.RngStreams,LooseContent=recorded.LooseContent },"pinned source identity mismatch");
    }
    public static void ValidateInventories(ReplayHeader h)
    {
        Require(h != null,"missing header");
        ValidateInventory(h.Settings,CaptureSettings(new Settings()));
        ValidateInventory(h.Profile,CaptureProfile(new Profile()));
        Require(h.LooseContent != null && h.LooseContent.Length == 0,"loose content forbidden");
    }
    private static void ValidateInventory(ReplaySetting[] values, ReplaySetting[] schema)
    {
        Require(values != null && values.Length == schema.Length,"missing/unknown required setting/profile field");
        var expected=schema.ToDictionary(s=>s.Key,StringComparer.Ordinal);
        foreach(var v in values)
        {
            Require(v != null && expected.Remove(v.Key,out var shape) && shape.Type == v.Type && v.Schema == 1,"duplicate/unknown required setting/schema/type");
            RequireUnicode(v.Value);
            Require(Canonical(v),"noncanonical setting value");
            if (v.Type == ReplayValueType.Text) ValidateTextSnapshot(v);
        }
    }
    private static bool Canonical(ReplaySetting s) => s.Type switch
    {
        ReplayValueType.Boolean => s.Value is "true" or "false",
        ReplayValueType.Int64 => long.TryParse(s.Value,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out long i) && i.ToString(CultureInfo.InvariantCulture)==s.Value,
        ReplayValueType.UInt64 => ulong.TryParse(s.Value,NumberStyles.None,CultureInfo.InvariantCulture,out ulong u) && u.ToString(CultureInfo.InvariantCulture)==s.Value,
        ReplayValueType.FloatBits => s.Value != null && s.Value.Length==8 && s.Value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f'),
        ReplayValueType.Text => !string.IsNullOrWhiteSpace(s.Value) && s.Value.Length<=1024 && !s.Value.Any(char.IsControl),
        ReplayValueType.Sha256 => s.Value != null && s.Value.Length==64 && s.Value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f'),
        _ => false
    };
    private static void ValidateTextSnapshot(ReplaySetting setting)
    {
        if (setting.Key is "world_renderer" or "world_renderer_resolved")
        {
            Require(setting.Value is "auto" or "legacy" or "gpu", "renderer snapshot");
            return;
        }
        try
        {
            using var document = JsonDocument.Parse(setting.Value);
            var root = document.RootElement;
            bool point = setting.Key is "window_position" or "window_size" or "WindowClientBounds" or
                "ContainerDefaultPosition" or "GameWindowPosition" or "GameWindowSize" or
                "GameWindowWindowedPosition" or "GameWindowWindowedSize" or "TopbarGumpPosition" or
                "OverrideContainerLocationPosition";
            if (point)
            {
                bool nullable = setting.Key is "window_position" or "window_size";
                if (nullable && root.ValueKind == JsonValueKind.Null) return;
                Require(root.ValueKind == JsonValueKind.Array && root.GetArrayLength() == 2, "point snapshot shape");
                Require(root[0].TryGetInt32(out _) && root[1].TryGetInt32(out _), "point snapshot coordinates");
                Require(setting.Value == FormattableString.Invariant($"[{root[0].GetInt32()},{root[1].GetInt32()}]"), "noncanonical point snapshot");
            }
            else if (setting.Key == "JournalTabs")
            {
                Require(root.ValueKind == JsonValueKind.Array, "journal snapshot shape");
                var encoded = new List<string>();
                string previous = null;
                foreach (var tab in root.EnumerateArray())
                {
                    Require(tab.ValueKind == JsonValueKind.Array && tab.GetArrayLength() == 2 &&
                        tab[0].ValueKind == JsonValueKind.String && tab[1].ValueKind == JsonValueKind.Array, "journal tab shape");
                    string name = tab[0].GetString();
                    RequireUnicode(name);
                    Require(previous == null || StringComparer.Ordinal.Compare(previous, name) < 0, "journal tab order/duplicate");
                    previous = name;
                    var types = new List<string>();
                    foreach (var type in tab[1].EnumerateArray())
                    {
                        Require(type.ValueKind == JsonValueKind.Number && type.TryGetByte(out byte value) &&
                            Enum.IsDefined((MUOC.Game.Data.MessageType)value), "journal message type");
                        types.Add(type.GetByte().ToString(CultureInfo.InvariantCulture));
                    }
                    encoded.Add("[" + Quote(name) + ",[" + string.Join(",", types) + "]]");
                }
                Require(setting.Value == "[" + string.Join(",", encoded) + "]", "noncanonical journal snapshot");
            }
            else
            {
                Require(root.ValueKind is JsonValueKind.String or JsonValueKind.Null, "string snapshot shape");
                string value = root.GetString();
                if (value != null) RequireUnicode(value);
                Require(setting.Value == Quote(value), "noncanonical string snapshot");
            }
        }
        catch (JsonException) { throw new InvalidDataException("INVALID_INPUT: malformed snapshot JSON"); }
        catch (InvalidOperationException) { throw new InvalidDataException("INVALID_INPUT: malformed snapshot value"); }
    }
    public static ReplayArmSettings Resolve(ReplayHeader header, ReplayVariantPolicy policy, SnapshotSelector selector, bool shadowParityAvailable=true,
        IReadOnlyList<ReplaySetting> inheritedOverrides=null)
    {
        ValidateInventories(header);
        ValidateSelector(selector);
        Require(policy != null, "missing variant policy");
        RequireUnicode(policy.Name); RequireUnicode(policy.CameraVariant);
        Require(policy != null && !string.IsNullOrWhiteSpace(policy.Name) && !policy.Name.Any(char.IsControl) &&
            !string.IsNullOrWhiteSpace(policy.CameraVariant) && Enum.IsDefined(policy.Mode) && Enum.IsDefined(policy.Tier) &&
            Enum.IsDefined(policy.Renderer) && (policy.FreezePolicy & ~ReplayFreezePolicy.All)==0,"variant policy");
        Require(policy.CommonFeatures != null && policy.FeatureEvents != null &&
            policy.FeatureEvents.Select(f => f.Sequence).Distinct().Count() == policy.FeatureEvents.Count &&
            policy.FeatureEvents.All(f => f.Sequence > 0 && f.Mask != 0), "feature rewrite declarations");
        if (policy.Geometry is { } g)
        {
            float zoom = BitConverter.UInt32BitsToSingle(g.ZoomBits), dpi = BitConverter.UInt32BitsToSingle(g.DpiBits);
            Require(g.Width is > 0 and <= 65536 && g.Height is > 0 and <= 65536 && float.IsFinite(zoom) && zoom > 0 &&
                float.IsFinite(dpi) && dpi > 0, "variant geometry");
        }
        inheritedOverrides ??= CaptureEnvironmentOverrides();
        Require(inheritedOverrides.Count==0 && string.IsNullOrEmpty(Settings.WorldRendererOverride),"inherited environment/renderer override conflict");
        var settings=(ReplaySetting[])header.Settings.Clone();
        if(policy.Mode == ReplayPlaybackMode.Exact)
        {
            Require(policy.CommonFeatures.Count==0 && policy.FeatureEvents.Count==0 && policy.Geometry==null && policy.PhaseB==null && policy.CameraVariant=="source","exact playback cannot apply variant overlays");
            return new(policy,settings,settings,header.Profile,settings,ReplayIdentityEnvelope.Hash(header,selector,policy),selector.FeatureArm);
        }
        Require(policy.Renderer != ReplayRenderer.Gpu || shadowParityAvailable,"GPU shadow-source parity feature unavailable");
        var touched=new HashSet<string>(StringComparer.Ordinal);
        foreach(var row in GraphicsTiers.Rows) Set(settings,row.Key,row.ValueAt((QualityTier)policy.Tier)?"true":"false");
        var baseline = (ReplaySetting[])header.Settings.Clone();
        foreach(var f in policy.CommonFeatures)
        {
            Require(f != null && touched.Add(f.Key) && f.Type==ReplayValueType.Boolean && f.Schema==1 && Canonical(f) &&
                f.Key != "gpu_shadow_source_parity" && f.Key != "legacy_chunk_items" && !GraphicsTiers.Rows.Any(r=>r.Key==f.Key),"undeclared/conflicting common feature");
            int index=Array.FindIndex(settings,s=>s.Key==f.Key);
            Require(index>=0 && settings[index].Type==f.Type,"unknown common feature");
            settings[index]=f;
        }
        string renderer=policy.Renderer == ReplayRenderer.Gpu ? "gpu":"legacy";
        Set(settings,"world_renderer",renderer); Set(settings,"world_renderer_resolved",renderer);
        Set(settings,"gpu_shadow_source_parity",policy.Renderer == ReplayRenderer.Gpu?"true":"false");
        if(policy.PhaseB.HasValue)
        {
            Require(settings.Single(s=>s.Key=="legacy_instanced_sprites").Value=="true","G2 requires Phase A enabled");
            Set(settings,"legacy_chunk_items",policy.PhaseB.Value?"true":"false");
        }
        return new(policy,settings,settings,header.Profile,baseline,ReplayIdentityEnvelope.Hash(header,selector,policy),selector.FeatureArm);
    }
    private static void Set(ReplaySetting[] values,string key,string value)
    {
        int i=Array.FindIndex(values,s=>s.Key==key); Require(i>=0,"missing controlled setting"); values[i]=values[i] with { Value=value };
    }
    public static void ValidatePair(ReplayArmSettings left,ReplayArmSettings right,bool phaseBBracket=false)
    {
        left.ValidateObserved(); right.ValidateObserved();
        Require(left.SameBase(right), "different pinned base settings");
        Require(phaseBBracket
            ? left.Policy.Renderer == right.Policy.Renderer && left.Policy.PhaseB.HasValue && right.Policy.PhaseB.HasValue
            : left.Policy.Renderer != right.Policy.Renderer, "comparison renderer roles/undeclared Phase B bracket");
        var lp=left.Policy with { Renderer=ReplayRenderer.Legacy,PhaseB=phaseBBracket?null:left.Policy.PhaseB };
        var rp=right.Policy with { Renderer=ReplayRenderer.Legacy,PhaseB=phaseBBracket?null:right.Policy.PhaseB };
        Require(lp.Mode==ReplayPlaybackMode.Parity && rp.Mode==ReplayPlaybackMode.Parity && lp.PairPolicyKey==rp.PairPolicyKey,"different parity policies");
        Require(left.Profile.SequenceEqual(right.Profile),"profile arm difference");
        for(int i=0;i<left.Settings.Count;i++)
        {
            var a=left.Settings[i]; var b=right.Settings[i];
            Require(a.Key==b.Key && a.Type==b.Type && a.Schema==b.Schema,"arm inventory difference");
            bool allowed=a.Key is "world_renderer" or "world_renderer_resolved" or "gpu_shadow_source_parity" || (phaseBBracket && a.Key=="legacy_chunk_items");
            Require(allowed || a.Value==b.Value,"unknown arm setting difference: "+a.Key);
        }
    }
    public static ReplaySetting[] CaptureEnvironmentOverrides()
    {
        var result=new List<ReplaySetting>();
        foreach(System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables())
        {
            string key=(string)e.Key;
            if(key.StartsWith("MUOC_",StringComparison.OrdinalIgnoreCase) || key.StartsWith("FNA3D_",StringComparison.OrdinalIgnoreCase) || key.StartsWith("SDL_",StringComparison.OrdinalIgnoreCase))
                result.Add(new(key,ReplayValueType.Text,(string)e.Value));
        }
        return result.OrderBy(s=>s.Key,StringComparer.Ordinal).ToArray();
    }
    private static ReplaySetting S(string key,bool value) => new(key,ReplayValueType.Boolean,value?"true":"false");
    private static ReplaySetting S(string key,int value) => new(key,ReplayValueType.Int64,value.ToString(CultureInfo.InvariantCulture));
    private static ReplaySetting S(string key,byte value) => new(key,ReplayValueType.UInt64,value.ToString(CultureInfo.InvariantCulture));
    private static ReplaySetting S(string key,ushort value) => new(key,ReplayValueType.UInt64,value.ToString(CultureInfo.InvariantCulture));
    private static ReplaySetting S(string key,uint value) => new(key,ReplayValueType.UInt64,value.ToString(CultureInfo.InvariantCulture));
    private static ReplaySetting S(string key,float value) => new(key,ReplayValueType.FloatBits,BitConverter.SingleToUInt32Bits(value).ToString("x8",CultureInfo.InvariantCulture));
    private static string Quote(string value) => value==null?"null":"\""+JsonEncodedText.Encode(value).ToString()+"\"";
    private static ReplaySetting S(string key,string value) => new(key,ReplayValueType.Text,Quote(value));
    private static ReplaySetting S(string key,Point? value) => new(key,ReplayValueType.Text,value.HasValue?FormattableString.Invariant($"[{value.Value.X},{value.Value.Y}]"):"null");
    public static readonly IReadOnlyList<string> ExcludedSettings = Array.AsReadOnly(new[] { "username","password","ip","port","ignore_relay_ip","ultimaonlinedirectory","profilespath","clientversion","lang","lastservernum","last_server_name","saveaccount","autologin","reconnect","reconnect_time","pack","encryption","files_override","replay_schedule","pack_signature","pack_keys","pack_report","loose_files","performance_log","seasonal_walking" });
    // Explicit v1 inventory: adding a client field requires a schema review, never a silently inherited default.
    public static ReplaySetting[] CaptureSettings(Settings s)
    {
        Require(string.IsNullOrEmpty(s.OverrideFile),"loose files_override forbidden");
        return new ReplaySetting[]
        {
            S("cot_gradient_shader",s.CotGradientShader),
            S("settings_version",s.SettingsVersion),
            S("fps",s.FPS),
            S("vsync",s.VSync),
            S("screen_scale",s.ScreenScale),
            S("window_position",s.WindowPosition),
            S("window_size",s.WindowSize),
            S("window_display",s.WindowDisplay),
            S("is_win_maximized",s.IsWindowMaximized),
            S("login_music",s.LoginMusic),
            S("login_music_volume",s.LoginMusicVolume),
            S("run_mouse_in_separate_thread",s.RunMouseInASeparateThread),
            S("force_driver",s.ForceDriver),
            new("world_renderer",ReplayValueType.Text,WorldName(s.WorldRendererSetting)),
            S("gpu_art_starvation",s.GpuArtStarvation),
            S("gpu_page_steps",s.GpuPageSteps),
            S("gpu_force_point",s.GpuForcePoint),
            S("gpu_shadow_source_parity",s.GpuShadowSourceParity),
            S("gpu_tie_order_explicit",s.GpuTieOrderExplicit),
            S("ui_gump_dirty",s.UiGumpDirty),
            S("text_quad_cache",s.TextQuadCache),
            S("skip_draw_when_minimized",s.SkipDrawWhenMinimized),
            S("throttle_update_when_inactive",s.ThrottleUpdateWhenInactive),
            S("present_at_display_rate",s.PresentAtDisplayRate),
            S("vsync_present_on_change",s.VsyncPresentOnChange),
            S("present_rate_multiple",s.PresentRateMultiple),
            S("vsync_mailbox",s.VsyncMailbox),
            S("event_loop_max_wait_ms",s.EventLoopMaxWaitMs),
            S("event_loop_idle_wait",s.EventLoopIdleWait),
            S("event_loop_idle_max_wait_ms",s.EventLoopIdleMaxWaitMs),
            S("asset_ready_wake",s.AssetReadyWake),
            S("chunk_ring_prefetch",s.ChunkRingPrefetch),
            S("land_ready",s.LandReady),
            S("asset_prefetch_on_packet",s.AssetPrefetchOnPacket),
            S("mobile_fade_in",s.MobileFadeIn),
            S("item_fade_in",s.ItemFadeIn),
            S("fade_time_based",s.FadeTimeBased),
            S("idle_on_spawn",s.IdleOnSpawn),
            S("view_margin",s.ViewMargin),
            S("chunk_light_cache",s.ChunkLightCache),
            S("view_margin_cull",s.ViewMarginCull),
            S("view_margin_walk",s.ViewMarginWalk),
            S("view_margin_body",s.ViewMarginBody),
            S("light_occlusion",s.LightOcclusion),
            S("light_occlusion_cache",s.LightOcclusionCache),
            S("light_occlusion_bake",s.LightOcclusionBake),
            S("light_occlusion_bake_world_phase",s.LightOcclusionBakeWorldPhase),
            S("light_alpha_fade",s.LightAlphaFade),
            S("light_range",s.LightRange),
            S("light_range_tiles",s.LightRangeTiles),
            S("light_budget",s.LightBudget),
            S("light_batch",s.LightBatch),
            S("legacy_instanced_sprites",s.LegacyInstancedSprites),
            S("legacy_chunk_items",s.LegacyChunkItems),
            S("legacy_flush_lazy",s.LegacyFlushLazy),
            S("legacy_small_flush",s.LegacySmallFlush),
            S("render_metadata",s.RenderMetadata),
            S("render_animation_phase",s.RenderAnimationPhase),
            S("render_group_metadata",s.RenderGroupMetadata),
            S("worldmap_idle_loop",s.WorldMapIdleLoop),
            S("world_map_tiles",s.WorldMapTiles),
            S("world_map_ground_textures",s.WorldMapGroundTextures),
            S("event_loop_linux",s.EventLoopLinux),
            S("event_loop_macos",s.EventLoopMacOS),
            S("own_window",s.OwnWindow),
            S("graphics_backend",RendererSelection.BackendName(RendererSelection.ParseBackend(s.GraphicsBackend,null,out _))),
            S("device_recreate",s.DeviceRecreate),
            S("sdl_audio",s.SdlAudio),
            S("art_container_prefetch",s.ArtContainerPrefetch),
            S("gump_decode_budget",s.GumpDecodeBudget),
            S("gump_layout_v2",s.GumpLayoutV2),
            S("gump_layout_cache",s.GumpLayoutCache),
            S("gump_resend_patch",s.GumpResendPatch),
            S("item_prep_rows",s.ItemPrepRows),
            S("item_pick_early_reject",s.ItemPickEarlyReject),
            S("anim_frame_count_tables",s.AnimFrameCountTables),
            S("anim_atlas_lru",s.AnimAtlasLru),
            S("atlas_lru",s.AtlasLru),
            S("shared_cliloc",s.SharedCliloc),
            S("art_layout_cache",s.ArtLayoutCache),
            S("opl_request_budget",s.OplRequestBudget),
            S("walk_maxz_continue",s.WalkMaxZContinue),
            S("depth_model",s.DepthModel),
            S("land_surface_clip",s.LandSurfaceClip),
            S("wet_surface_depth",s.WetSurfaceDepth),
            S("mobile_wall_order",s.MobileWallOrder),
            S("mobile_strip_order",s.MobileStripOrder),
            S("effect_mobile_order",s.EffectMobileOrder),
            S("pick_drawn_order",s.PickDrawnOrder),
            S("stable_tie_order",s.StableTieOrder),
            S("seasonal_graphics",s.SeasonalGraphics),
            S("classicuo_winter",s.ClassicUOWinter),
            S("step_drain",s.StepDrain),
            S("step_pace_slow",s.StepPaceSlow),
            S("effect_pool",s.EffectPool),
            S("cot_gradient_mesh_outside",s.CotGradientMeshOutside),
            S("mobile_reentry_step",s.MobileReentryStep),
            S("span_reader",s.SpanReader),
            S("net_ring",s.NetRing),
            S("text_string_cache",s.TextStringCache),
            new("world_renderer_resolved",ReplayValueType.Text,WorldName(s.WorldRenderer)),
            S("world_renderer_override",WorldName(Settings.WorldRendererOverride))
        };
    }
    public static ReplaySetting[] CaptureProfile(Profile p) => new ReplaySetting[]
    {
        S("EnableSound",p.EnableSound),
        S("SoundVolume",p.SoundVolume),
        S("EnableMusic",p.EnableMusic),
        S("MusicVolume",p.MusicVolume),
        S("EnableFootstepsSound",p.EnableFootstepsSound),
        S("EnableCombatMusic",p.EnableCombatMusic),
        S("ReproduceSoundsInBackground",p.ReproduceSoundsInBackground),
        S("ChatFont",p.ChatFont),
        S("SpeechDelay",p.SpeechDelay),
        S("ScaleSpeechDelay",p.ScaleSpeechDelay),
        S("SaveJournalToFile",p.SaveJournalToFile),
        S("ForceUnicodeJournal",p.ForceUnicodeJournal),
        S("IgnoreAllianceMessages",p.IgnoreAllianceMessages),
        S("IgnoreGuildMessages",p.IgnoreGuildMessages),
        S("SpeechHue",p.SpeechHue),
        S("WhisperHue",p.WhisperHue),
        S("EmoteHue",p.EmoteHue),
        S("YellHue",p.YellHue),
        S("PartyMessageHue",p.PartyMessageHue),
        S("GuildMessageHue",p.GuildMessageHue),
        S("AllyMessageHue",p.AllyMessageHue),
        S("ChatMessageHue",p.ChatMessageHue),
        S("InnocentHue",p.InnocentHue),
        S("PartyAuraHue",p.PartyAuraHue),
        S("FriendHue",p.FriendHue),
        S("CriminalHue",p.CriminalHue),
        S("CanAttackHue",p.CanAttackHue),
        S("EnemyHue",p.EnemyHue),
        S("MurdererHue",p.MurdererHue),
        S("BeneficHue",p.BeneficHue),
        S("HarmfulHue",p.HarmfulHue),
        S("NeutralHue",p.NeutralHue),
        S("EnabledSpellHue",p.EnabledSpellHue),
        S("EnabledSpellFormat",p.EnabledSpellFormat),
        S("SpellDisplayFormat",p.SpellDisplayFormat),
        S("PoisonHue",p.PoisonHue),
        S("ParalyzedHue",p.ParalyzedHue),
        S("InvulnerableHue",p.InvulnerableHue),
        S("EnabledCriminalActionQuery",p.EnabledCriminalActionQuery),
        S("EnabledBeneficialCriminalActionQuery",p.EnabledBeneficialCriminalActionQuery),
        S("EnableStatReport",p.EnableStatReport),
        S("EnableSkillReport",p.EnableSkillReport),
        S("UseOldStatusGump",p.UseOldStatusGump),
        S("StatusGumpBarMutuallyExclusive",p.StatusGumpBarMutuallyExclusive),
        S("BackpackStyle",p.BackpackStyle),
        S("HighlightGameObjects",p.HighlightGameObjects),
        S("HighlightMobilesByParalize",p.HighlightMobilesByParalize),
        S("HighlightMobilesByPoisoned",p.HighlightMobilesByPoisoned),
        S("HighlightMobilesByInvul",p.HighlightMobilesByInvul),
        S("ShowMobilesHP",p.ShowMobilesHP),
        S("MobileHPType",p.MobileHPType),
        S("MobileHPShowWhen",p.MobileHPShowWhen),
        S("DrawRoofs",p.DrawRoofs),
        S("TreeToStumps",MUOC.Game.ShardRules.StumpsTrees(p)),
        S("EnableCaveBorder",p.EnableCaveBorder),
        S("HideVegetation",MUOC.Game.ShardRules.HidesVegetation(p)),
        S("FieldsType",p.FieldsType),
        S("NoColorObjectsOutOfRange",p.NoColorObjectsOutOfRange),
        S("UseCircleOfTransparency",p.UseCircleOfTransparency),
        S("CircleOfTransparencyRadius",p.CircleOfTransparencyRadius),
        S("CircleOfTransparencyType",p.CircleOfTransparencyType),
        S("CircleOfTransparencyFloor",p.CircleOfTransparencyFloor),
        S("VendorGumpHeight",p.VendorGumpHeight),
        S("DefaultScale",p.DefaultScale),
        S("EnableMousewheelScaleZoom",p.EnableMousewheelScaleZoom),
        S("SaveScaleAfterClose",p.SaveScaleAfterClose),
        S("RestoreScaleAfterUnpressCtrl",p.RestoreScaleAfterUnpressCtrl),
        S("BandageSelfOld",p.BandageSelfOld),
        S("EnableDeathScreen",p.EnableDeathScreen),
        S("EnableBlackWhiteEffect",p.EnableBlackWhiteEffect),
        S("UseTooltip",p.UseTooltip),
        S("TooltipTextHue",p.TooltipTextHue),
        S("TooltipDelayBeforeDisplay",p.TooltipDelayBeforeDisplay),
        S("TooltipDisplayZoom",p.TooltipDisplayZoom),
        S("TooltipBackgroundOpacity",p.TooltipBackgroundOpacity),
        S("TooltipFont",p.TooltipFont),
        S("EnablePathfind",p.EnablePathfind),
        S("UseShiftToPathfind",p.UseShiftToPathfind),
        S("AlwaysRun",p.AlwaysRun),
        S("AlwaysRunUnlessHidden",p.AlwaysRunUnlessHidden),
        S("FastRotation",p.FastRotation),
        S("SmoothMovements",p.SmoothMovements),
        S("HoldDownKeyTab",p.HoldDownKeyTab),
        S("HoldShiftForContext",p.HoldShiftForContext),
        S("HoldShiftToSplitStack",p.HoldShiftToSplitStack),
        S("WindowClientBounds",p.WindowClientBounds),
        S("ContainerDefaultPosition",p.ContainerDefaultPosition),
        S("GameWindowPosition",p.GameWindowPosition),
        S("GameWindowLock",p.GameWindowLock),
        S("GameWindowFullSize",p.GameWindowFullSize),
        S("WindowBorderless",p.WindowBorderless),
        S("GameWindowSize",p.GameWindowSize),
        S("GameWindowWindowedPosition",p.GameWindowWindowedPosition),
        S("GameWindowWindowedSize",p.GameWindowWindowedSize),
        S("TopbarGumpPosition",p.TopbarGumpPosition),
        S("TopbarGumpIsMinimized",p.TopbarGumpIsMinimized),
        S("TopbarGumpIsDisabled",p.TopbarGumpIsDisabled),
        S("UseAlternativeLights",p.UseAlternativeLights),
        S("UseCustomLightLevel",p.UseCustomLightLevel),
        S("LightLevel",p.LightLevel),
        S("LightLevelType",p.LightLevelType),
        S("UseColoredLights",p.UseColoredLights),
        S("UseDarkNights",p.UseDarkNights),
        S("CloseHealthBarType",p.CloseHealthBarType),
        S("ActivateChatAfterEnter",p.ActivateChatAfterEnter),
        S("ActivateChatAdditionalButtons",p.ActivateChatAdditionalButtons),
        S("ActivateChatShiftEnterSupport",p.ActivateChatShiftEnterSupport),
        S("UseObjectsFading",p.UseObjectsFading),
        S("HoldDownKeyAltToCloseAnchored",p.HoldDownKeyAltToCloseAnchored),
        S("CloseAllAnchoredGumpsInGroupWithRightClick",p.CloseAllAnchoredGumpsInGroupWithRightClick),
        S("HoldAltToMoveGumps",p.HoldAltToMoveGumps),
        S("HideScreenshotStoredInMessage",p.HideScreenshotStoredInMessage),
        S("CastSpellsByOneClick",p.CastSpellsByOneClick),
        S("BuffBarTime",p.BuffBarTime),
        S("FastSpellsAssign",p.FastSpellsAssign),
        S("AutoOpenDoors",p.AutoOpenDoors),
        S("SmoothDoors",p.SmoothDoors),
        S("AutoOpenCorpses",p.AutoOpenCorpses),
        S("AutoOpenCorpseRange",p.AutoOpenCorpseRange),
        S("CorpseOpenOptions",p.CorpseOpenOptions),
        S("SkipEmptyCorpse",p.SkipEmptyCorpse),
        S("DisableDefaultHotkeys",p.DisableDefaultHotkeys),
        S("DisableArrowBtn",p.DisableArrowBtn),
        S("DisableTabBtn",p.DisableTabBtn),
        S("DisableCtrlQWBtn",p.DisableCtrlQWBtn),
        S("DisableAutoMove",p.DisableAutoMove),
        S("EnableDragSelect",p.EnableDragSelect),
        S("DragSelectModifierKey",p.DragSelectModifierKey),
        S("OverrideContainerLocation",p.OverrideContainerLocation),
        S("OverrideContainerLocationSetting",p.OverrideContainerLocationSetting),
        S("OverrideContainerLocationPosition",p.OverrideContainerLocationPosition),
        S("HueContainerGumps",p.HueContainerGumps),
        S("DragSelectHumanoidsOnly",p.DragSelectHumanoidsOnly),
        S("DragSelectHostileOnly",p.DragSelectHostileOnly),
        S("DragSelectStartX",p.DragSelectStartX),
        S("DragSelectStartY",p.DragSelectStartY),
        S("DragSelectAsAnchor",p.DragSelectAsAnchor),
        S("NameOverheadTypeAllowed",(int)p.NameOverheadTypeAllowed),
        S("NameOverheadToggled",p.NameOverheadToggled),
        S("NameOverheadShowGump",p.NameOverheadShowGump),
        S("NameOverheadShowHpBar",p.NameOverheadShowHpBar),
        S("ShowTargetRangeIndicator",p.ShowTargetRangeIndicator),
        S("PartyInviteGump",p.PartyInviteGump),
        S("CustomBarsToggled",p.CustomBarsToggled),
        S("CBBlackBGToggled",p.CBBlackBGToggled),
        S("ShowInfoBar",p.ShowInfoBar),
        S("InfoBarHighlightType",p.InfoBarHighlightType),
        S("CounterBarEnabled",p.CounterBarEnabled),
        S("CounterBarHighlightOnChange",p.CounterBarHighlightOnChange),
        S("CounterBarHighlightOnAmount",p.CounterBarHighlightOnAmount),
        S("CounterBarDisplayAbbreviatedAmount",p.CounterBarDisplayAbbreviatedAmount),
        S("CounterBarAbbreviatedAmount",p.CounterBarAbbreviatedAmount),
        S("CounterBarHighlightAmount",p.CounterBarHighlightAmount),
        S("CounterBarCellSize",p.CounterBarCellSize),
        S("ShowSkillsChangedMessage",p.ShowSkillsChangedMessage),
        S("ShowSkillsChangedDeltaValue",p.ShowSkillsChangedDeltaValue),
        S("ShowStatsChangedMessage",p.ShowStatsChangedMessage),
        S("ShadowsEnabled",p.ShadowsEnabled),
        S("ShadowsStatics",p.ShadowsStatics),
        S("TerrainShadowsLevel",p.TerrainShadowsLevel),
        S("AuraUnderFeetType",p.AuraUnderFeetType),
        S("AuraOnMouse",p.AuraOnMouse),
        S("AnimatedWaterEffect",p.AnimatedWaterEffect),
        S("PartyAura",p.PartyAura),
        S("UseXBR",p.UseXBR),
        S("HideChatGradient",p.HideChatGradient),
        S("StandardSkillsGump",p.StandardSkillsGump),
        S("ShowNewMobileNameIncoming",p.ShowNewMobileNameIncoming),
        S("ShowNewCorpseNameIncoming",p.ShowNewCorpseNameIncoming),
        S("GrabBagSerial",p.GrabBagSerial),
        S("GridLootType",p.GridLootType),
        S("ReduceFPSWhenInactive",p.ReduceFPSWhenInactive),
        S("OverrideAllFonts",p.OverrideAllFonts),
        S("OverrideAllFontsIsUnicode",p.OverrideAllFontsIsUnicode),
        S("SallosEasyGrab",p.SallosEasyGrab),
        S("JournalDarkMode",p.JournalDarkMode),
        S("ContainersScale",p.ContainersScale),
        S("ScaleItemsInsideContainers",p.ScaleItemsInsideContainers),
        S("DoubleClickToLootInsideContainers",p.DoubleClickToLootInsideContainers),
        S("UseLargeContainerGumps",p.UseLargeContainerGumps),
        S("RelativeDragAndDropItems",p.RelativeDragAndDropItems),
        S("HighlightContainerWhenSelected",p.HighlightContainerWhenSelected),
        S("UseNewTargetSystem",p.UseNewTargetSystem),
        S("UseKrEquipUnequipPacket",p.UseKrEquipUnequipPacket),
        S("ShowHouseContent",p.ShowHouseContent),
        S("SaveHealthbars",p.SaveHealthbars),
        S("TextFading",p.TextFading),
        S("UseSmoothBoatMovement",p.UseSmoothBoatMovement),
        S("IgnoreStaminaCheck",p.IgnoreStaminaCheck),
        S("ShowJournalClient",p.ShowJournalClient),
        S("ShowJournalObjects",p.ShowJournalObjects),
        S("ShowJournalSystem",p.ShowJournalSystem),
        S("ShowJournalGuildAlly",p.ShowJournalGuildAlly),
        S("WorldMapWidth",p.WorldMapWidth),
        S("WorldMapHeight",p.WorldMapHeight),
        S("WorldMapFont",p.WorldMapFont),
        S("WorldMapFlipMap",p.WorldMapFlipMap),
        S("WorldMapTopMost",p.WorldMapTopMost),
        S("WorldMapFreeView",p.WorldMapFreeView),
        S("WorldMapShowParty",p.WorldMapShowParty),
        S("WorldMapZoomIndex",p.WorldMapZoomIndex),
        S("WorldMapShowCoordinates",p.WorldMapShowCoordinates),
        S("WorldMapShowMouseCoordinates",p.WorldMapShowMouseCoordinates),
        S("WorldMapShowSextantCoordinates",p.WorldMapShowSextantCoordinates),
        S("WorldMapShowMobiles",p.WorldMapShowMobiles),
        S("WorldMapShowPlayerName",p.WorldMapShowPlayerName),
        S("WorldMapShowPlayerBar",p.WorldMapShowPlayerBar),
        S("WorldMapShowGroupName",p.WorldMapShowGroupName),
        S("WorldMapShowGroupBar",p.WorldMapShowGroupBar),
        S("WorldMapNameStyle",p.WorldMapNameStyle),
        S("WorldMapShowMarkers",p.WorldMapShowMarkers),
        S("WorldMapShowMarkersNames",p.WorldMapShowMarkersNames),
        S("WorldMapShowMarkerIcons",p.WorldMapShowMarkerIcons),
        S("WorldMapShowMultis",p.WorldMapShowMultis),
        S("WorldMapHiddenMarkerFiles",p.WorldMapHiddenMarkerFiles),
        S("WorldMapHiddenZoneFiles",p.WorldMapHiddenZoneFiles),
        S("WorldMapShowGridIfZoomed",p.WorldMapShowGridIfZoomed),
        S("WorldMapAllowPositionalTarget",p.WorldMapAllowPositionalTarget),
        S("ShowDPSWithDamageNumbers",p.ShowDPSWithDamageNumbers),
        S("UseAlternateJournal",p.UseAlternateJournal),
        S("OverheadPartyMessages",p.OverheadPartyMessages),
        new("JournalTabs",ReplayValueType.Text,"["+string.Join(",",p.JournalTabs.OrderBy(x=>x.Key,StringComparer.Ordinal)
            .Select(x=>"["+Quote(x.Key)+",["+string.Join(",",x.Value.Select(v=>((int)v).ToString(CultureInfo.InvariantCulture)))+"]]") )+"]")
    };
}
#endif
