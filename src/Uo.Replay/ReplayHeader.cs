using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;
using System.Text.Json.Serialization.Metadata;

namespace Uo.Replay;

public sealed record ReplayHeader
{
    public static string ComputePacketTableSha256(ReplayPacketDefinition[] table) => ReplayCanonicalJson.Hash(table);
    public ushort ContainerMajor { get; init; } = ReplayFormat.Major;
    public ushort ContainerMinor { get; init; } = ReplayFormat.Minor;
    public ushort EventSchema { get; init; } = ReplayFormat.EventSchema;
    public ushort SnapshotSchema { get; init; } = ReplayFormat.SnapshotSchema;
    public ushort FixtureSchema { get; init; } = ReplayFormat.FixtureSchema;
    public ulong RequiredFeatures { get; init; }
    public ulong OptionalFeatures { get; init; }
    public required string ProducerBuild { get; init; }
    public required ReplayProvenance Provenance { get; init; }
    public required ReplayCaptureMode CaptureMode { get; init; }
    public required string ClientCommit { get; init; }
    public required string ClientBuild { get; init; }
    public required WireVersion WireVersion { get; init; }
    public required string ProtocolDialect { get; init; }
    /// <summary>The character list flags (packet 0xA9) of the recorded session: that packet itself is never recorded.</summary>
    public ulong ServerFeatures { get; init; }
    public required string PacketTableSha256 { get; init; }
    public required ReplayPacketDefinition[] PacketTable { get; init; }
    public required string DecodingPolicy { get; init; }
    public required string PackManifestSha256 { get; init; }
    public required ReplayContentHash[] PackFiles { get; init; }
    public required ReplayFacet[] Facets { get; init; }
    public required string MapPolicySha256 { get; init; }
    public required string LayerRulesVersion { get; init; }
    public required string ArtPolicySha256 { get; init; }
    public required string ShaderPolicySha256 { get; init; }
    public required ReplaySetting[] Settings { get; init; }
    public required ReplaySetting[] Profile { get; init; }
    public required string Language { get; init; }
    public required string FontPolicySha256 { get; init; }
    public required ReplayContentHash[] LooseContent { get; init; }
    public ulong InitialTimeUs { get; init; }
    public required string InputPolicy { get; init; }
    public required string UpdatePolicy { get; init; }
    public required string DrawPolicy { get; init; }
    public required ReplayClockDomain[] Clocks { get; init; }
    public required ReplayRngStream[] RngStreams { get; init; }
    public required ReplayBootstrap Bootstrap { get; init; }
    public required ReplayGeometry Geometry { get; init; }

    internal void Validate()
    {
        ReplayFormat.Require(ContainerMajor == 1 && ContainerMinor == 0 && EventSchema == 1 &&
            SnapshotSchema == 1 && FixtureSchema == 1 && RequiredFeatures == 0, "unsupported required schema/features");
        ReplayFormat.Require(Enum.IsDefined(Provenance), "provenance");
        ReplayFormat.Require(Enum.IsDefined(CaptureMode) && (Provenance switch
        {
            ReplayProvenance.Exact => CaptureMode == ReplayCaptureMode.FullClient,
            ReplayProvenance.Normalized => CaptureMode is ReplayCaptureMode.FullClient or ReplayCaptureMode.Headless or ReplayCaptureMode.Imported,
            ReplayProvenance.Synthetic => CaptureMode == ReplayCaptureMode.Synthetic,
            ReplayProvenance.Hybrid => CaptureMode == ReplayCaptureMode.Hybrid,
            _ => false
        }), "capture mode/provenance");
        foreach (string s in new[] { ProducerBuild, ClientBuild, ProtocolDialect, DecodingPolicy, LayerRulesVersion,
                     Language, InputPolicy, UpdatePolicy, DrawPolicy }) Text(s);
        ReplayFormat.Require(ClientCommit != null && ClientCommit.Length == 40 && ClientCommit.All(Uri.IsHexDigit), "client commit");
        foreach (string s in new[] { PacketTableSha256, PackManifestSha256, MapPolicySha256, ArtPolicySha256,
                     ShaderPolicySha256, FontPolicySha256 }) Hash(s);
        ReplayFormat.Require(WireVersion != null && Bootstrap != null && Geometry != null, "missing bootstrap/version/geometry");
        ReplayFormat.Require(PacketTable != null && PacketTable.Length is > 0 and <= 512 &&
            PackFiles != null && PackFiles.Length is > 0 and <= 4096 && Facets != null && Facets.Length is > 0 and <= 256 &&
            Settings != null && Profile != null && LooseContent != null && LooseContent.Length == 0 &&
            Clocks != null && Clocks.Length is > 0 and <= 256 && RngStreams != null && RngStreams.Length is > 0 and <= 256,
            "missing inventory or forbidden loose content");
        Unique(PacketTable!, p => ((int)p.Direction * 256 + p.Id).ToString());
        foreach (var p in PacketTable!)
            ReplayFormat.Require(Enum.IsDefined(p.Direction) && p.Length is >= -1 and <= 1048536 && p.Length != 0 &&
                (p.Length != -1 || p.VariableLengthOffset == 1) && (p.Length == -1 || p.VariableLengthOffset == 0) && !SecretPacket(p.Id), "packet table");
        ReplayFormat.Require(ReplayCanonicalJson.Hash(PacketTable!) == PacketTableSha256, "packet table fingerprint");
        Unique(PackFiles!, p => p.Name);
        foreach (var p in PackFiles!) { Text(p.Name); Hash(p.Sha256); ReplayFormat.Require(!p.Name.Contains(':') && !p.Name.Contains('\\') && !p.Name.StartsWith('/') &&
            p.Name.Split('/').All(part => part.Length > 0 && part != ".." && part != "." && !part.Equals("CURRENT", StringComparison.OrdinalIgnoreCase)), "pack path"); }
        Unique(Facets!, p => p.Id.ToString());
        foreach (var f in Facets!) ReplayFormat.Require(f.Width > 0 && f.Height > 0 && f.Width <= 65536 && f.Height <= 65536 && f.Width % 8 == 0 && f.Height % 8 == 0, "facet dimensions");
        ValidateSettings(Settings!); ValidateSettings(Profile!);
        Unique(Clocks!, c => c.Id.ToString());
        foreach (var c in Clocks!) { Text(c.Name); ReplayFormat.Require(c.Schema == 1 && c.UnitsPerSecond > 0, "clock schema/units"); }
        Unique(RngStreams!, r => r.Id.ToString());
        foreach (var r in RngStreams!) { Text(r.Name); ReplayFormat.Require(r.Algorithm == "xoshiro256ss" && r.Version == 1 && (r.S0 | r.S1 | r.S2 | r.S3) != 0, "RNG algorithm/state"); }
        ReplayFormat.Require(Bootstrap!.CleanGameEntry && Bootstrap.PlayerSerial != 0 && Facets!.Any(f => f.Id == Bootstrap.Facet) && Bootstrap.Season <= 5, "clean bootstrap");
        ReplayFormat.Require(Geometry!.Width > 0 && Geometry.Height > 0 && Geometry.DpiBits != 0 && Geometry.ZoomBits != 0 &&
            float.IsFinite(BitConverter.UInt32BitsToSingle(Geometry.DpiBits)) && BitConverter.UInt32BitsToSingle(Geometry.DpiBits) > 0 &&
            float.IsFinite(BitConverter.UInt32BitsToSingle(Geometry.ZoomBits)) && BitConverter.UInt32BitsToSingle(Geometry.ZoomBits) > 0,
            "geometry");
    }

    internal static bool SecretPacket(byte id) => id is 0x00 or 0x5D or 0x80 or 0x83 or 0x86 or 0x8C or 0x91 or 0xA0 or 0xA4 or 0xA8 or 0xA9 or 0xB3 or 0xEF or 0xF8;
    internal ReplayHeader CopyPinned() => this with
    {
        PacketTable = (ReplayPacketDefinition[])PacketTable.Clone(), PackFiles = (ReplayContentHash[])PackFiles.Clone(),
        Facets = (ReplayFacet[])Facets.Clone(), Settings = (ReplaySetting[])Settings.Clone(), Profile = (ReplaySetting[])Profile.Clone(),
        LooseContent = (ReplayContentHash[])LooseContent.Clone(), Clocks = (ReplayClockDomain[])Clocks.Clone(), RngStreams = (ReplayRngStream[])RngStreams.Clone()
    };
    internal static void Text(string? value) => ReplayFormat.Require(!string.IsNullOrWhiteSpace(value) && value.Length <= 1024 && !value.Any(char.IsControl), "text");
    internal static void Hash(string? value) => ReplayFormat.Require(value != null && value.Length == 64 && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'), "SHA-256");
    private static void Unique<T>(T[] values, Func<T, string> key) => ReplayFormat.Require(values.All(v => v != null) && values.Select(key).Distinct(StringComparer.Ordinal).Count() == values.Length, "duplicate/null inventory entry");
    private static void ValidateSettings(ReplaySetting[] values)
    {
        ReplayFormat.Require(values.Length is > 0 and <= 4096, "settings inventory");
        Unique(values, s => s.Key);
        foreach (var s in values)
        {
            Text(s.Key); Text(s.Value); ReplayFormat.Require(s.Schema == 1 && Enum.IsDefined(s.Type), "setting schema/type");
            bool valid = s.Type switch
            {
                ReplayValueType.Boolean => s.Value is "true" or "false",
                ReplayValueType.Int64 => long.TryParse(s.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long i) && i.ToString(CultureInfo.InvariantCulture) == s.Value,
                ReplayValueType.UInt64 => ulong.TryParse(s.Value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong u) && u.ToString(CultureInfo.InvariantCulture) == s.Value,
                ReplayValueType.FloatBits => s.Value.Length == 8 && s.Value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'),
                ReplayValueType.Sha256 => s.Value.Length == 64 && s.Value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'),
                ReplayValueType.Text => true,
                _ => false
            };
            ReplayFormat.Require(valid, "noncanonical setting value");
        }
    }
}

public sealed record WireVersion(ushort Major, ushort Minor, ushort Build, ushort Revision);
public enum ReplayPacketDirection : byte { Server, Client }
// Length=-1 uses the UO big-endian u16 length at byte 1. Fixed lengths include the id.
public sealed record ReplayPacketDefinition(ReplayPacketDirection Direction, byte Id, int Length, byte VariableLengthOffset = 0);
public sealed record ReplayContentHash(string Name, string Sha256);
public sealed record ReplayFacet(byte Id, uint Width, uint Height);
public enum ReplayValueType : byte { Boolean, Int64, UInt64, FloatBits, Text, Sha256 }
public sealed record ReplaySetting(string Key, ReplayValueType Type, string Value, ushort Schema = 1);
public sealed record ReplayClockDomain(ushort Id, string Name, ushort Schema, ulong UnitsPerSecond, long Offset);
public sealed record ReplayRngStream(ushort Id, string Name, string Algorithm, ushort Version, ulong Seed, ulong S0, ulong S1, ulong S2, ulong S3);
public sealed record ReplayBootstrap(uint PlayerSerial, byte Facet, ulong Features, byte Season, byte Light, bool CleanGameEntry);
public sealed record ReplayGeometry(int CameraX, int CameraY, int CameraZ, uint Width, uint Height, uint ZoomBits, uint DpiBits);

internal static class ReplayCanonicalJson
{
    internal static byte[] Encode(ReplayHeader value) => Encode(value, ReplayJsonContext.Default.ReplayHeader);
    internal static byte[] Encode(ReplayPacketDefinition[] value) => Encode(value, ReplayJsonContext.Default.ReplayPacketDefinitionArray);
    private static byte[] Encode<T>(T value, JsonTypeInfo<T> typeInfo)
    {
        using var document = JsonDocument.Parse(JsonSerializer.SerializeToUtf8Bytes(value, typeInfo));
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) Write(writer, document.RootElement);
        return stream.ToArray();
    }
    internal static string Hash(ReplayPacketDefinition[] value) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encode(value)));
    private static void Write(Utf8JsonWriter writer, JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            writer.WriteStartObject();
            foreach (var p in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal)) { writer.WritePropertyName(p.Name); Write(writer, p.Value); }
            writer.WriteEndObject();
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            writer.WriteStartArray();
            foreach (var item in element.EnumerateArray()) Write(writer, item);
            writer.WriteEndArray();
        }
        else element.WriteTo(writer);
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true, MaxDepth = 32)]
[JsonSerializable(typeof(ReplayHeader))]
[JsonSerializable(typeof(ReplayPacketDefinition[]))]
internal partial class ReplayJsonContext : JsonSerializerContext;
