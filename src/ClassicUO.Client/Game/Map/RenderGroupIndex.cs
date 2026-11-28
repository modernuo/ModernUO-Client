using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClassicUO.Utility.Logging;
using Uo.Pack;
#if CUO_DEVTOOLS
using ClassicUO.RenderDiagnostics;
#endif

namespace ClassicUO.Game.Map;

public readonly record struct RenderGroupIdentity(bool IsMulti, ushort Facet, uint Id);
public readonly record struct RenderGroupBinding(RenderGroupIdentity Group, uint Template, ushort Member, RenderGroupMember Facts);
internal delegate bool RenderGroupSourceValidator(RenderGroupIndex index, RenderMapBlockKey block);

/// <summary>Session directory of explicit bindings. No spatial inference, renderer state, or dynamic serials in the pack.</summary>
internal sealed partial class RenderGroupIndex
{
    private sealed class BlockState
    {
        public string Hash;
        public byte[] HashBytes;
        public bool Loaded;
        public RenderGroupBlockRevocation Revocation;
        public bool Invalid
        {
            get => Revocation.Revoked;
            set { if (value) Revocation.Revoke(); }
        }
        public uint Version;
        public int Count, BoundCount;
        public object[] Objects;
    }

    private readonly RenderGroupCatalog _groups;
    private readonly RenderPlacementSet _set;
    private readonly Dictionary<PlacementKey, RenderPlacementRecord> _records = new();
    private readonly Dictionary<RenderMapBlockKey, BlockState> _blocks = new();
    private readonly Dictionary<uint, RenderPlacementRecord[]> _members;
    private readonly Dictionary<(RenderMapBlockKey Block, int Ordinal), PlacementKey> _sourceKeys;
    private readonly Dictionary<object, PlacementKey> _objects;
    private readonly Dictionary<PlacementKey, object> _instances;
    internal RenderProfiles EnclosureProfiles { get; private set; } = RenderProfiles.Empty;

    internal string AdmitEnclosures(RenderProfiles profiles)
    {
        try
        {
            RenderEnclosureBindings.Validate(profiles,_groups);
            if(profiles.HasEnclosures) BuildEnclosureVolumes(profiles);
            else _enclosureChunks.Clear();
            EnclosureProfiles = profiles;
            return null;
        }
        catch (InvalidDataException e) { EnclosureProfiles = RenderProfiles.Empty; _enclosureChunks.Clear(); return e.Message; }
    }

    public bool Enabled { get; }
    public bool Admitted { get; private set; }
    public ushort Facet => _set.Facet;
#if CUO_DEVTOOLS
    internal RenderPlacementSet CheckPlacements => _set;
    internal RenderGroupCatalog CheckCatalog => _groups;
#endif

    public RenderGroupIndex(RenderGroupCatalog groups, RenderPlacementSet set, bool enabled, Func<RenderMapBlockKey, string> source,
        RenderGroupSession session = null, Dictionary<(RenderMapBlockKey Block, int Ordinal), PlacementKey> sourceKeys = null)
    {
        _groups = groups; _set = set; Enabled = enabled;
        _sourceKeys = sourceKeys ?? new(set.Records.Length);
        _objects = new(set.Records.Length, ReferenceEqualityComparer.Instance);
        _instances = new(set.Records.Length);
        Admitted = groups.Sha256 == set.GroupsSha256 && set.ValidateSource(source);
        foreach (var row in set.Records)
        {
            _records.Add(row.Key, row);
            if (!_blocks.TryGetValue(row.Key.Block, out var state))
            {
                state = new BlockState
                {
                    Hash = row.BlockSha256, HashBytes = Convert.FromHexString(row.BlockSha256),
                    Revocation = session?.Block(row.Key.Block) ?? new()
                };
                _blocks.Add(row.Key.Block, state);
            }
            state.Count++;
        }
        foreach (var state in _blocks.Values) state.Objects = new object[state.Count];
        _members = set.Records.ToArray().GroupBy(r => r.Group).ToDictionary(g => g.Key, g => g.OrderBy(r => r.Member).ToArray());
    }

    public bool ReferencesBlock(RenderMapBlockKey block) => _blocks.ContainsKey(block);
    public bool IsBlockValid(RenderMapBlockKey block) => Enabled && IsBlockUsable(block);
    private bool IsBlockUsable(RenderMapBlockKey block) => Admitted && _blocks.TryGetValue(block, out var state) && !state.Invalid;
    internal bool IsBlockResident(RenderMapBlockKey block) => IsBlockUsable(block) && _blocks[block].Loaded;
    public bool IsBlockActive(RenderMapBlockKey block) => Enabled && IsBlockResident(block);
    public ReadOnlySpan<RenderPlacementRecord> Members(uint group) => Enabled && Admitted && _members.TryGetValue(group, out var rows) ? rows : ReadOnlySpan<RenderPlacementRecord>.Empty;
    public uint BlockVersion(RenderMapBlockKey block) => _blocks.TryGetValue(block, out var s) ? unchecked(s.Version + s.Revocation.Revision) : 0;

    public void LoadBlock(RenderMapBlockKey block, string hash)
    {
        if (!_blocks.TryGetValue(block, out var s)) return;
        EnclosureVersion++;
        s.Loaded = true;
        if (!string.Equals(s.Hash, hash, StringComparison.OrdinalIgnoreCase)) { s.Invalid = true; Unbind(s); }
        s.Version++;
    }

    public void LoadBlock(RenderMapBlockKey block, ReadOnlySpan<byte> hash)
    {
        if (!_blocks.TryGetValue(block, out var s)) return;
        EnclosureVersion++;
        s.Loaded = true;
        if (!hash.SequenceEqual(s.HashBytes)) { s.Invalid = true; Unbind(s); }
        s.Version++;
    }

    public void UnloadBlock(RenderMapBlockKey block)
    {
        if (!_blocks.TryGetValue(block, out var s)) return;
        EnclosureVersion++;
        Unbind(s);
        s.Loaded = false; s.Version++;
    }

    /// <summary>A protocol/in-memory edit revokes only this block's bindings until a new metadata session.</summary>
    public void ReplaceBlock(RenderMapBlockKey block)
    {
        if (!_blocks.TryGetValue(block, out var s)) return;
        EnclosureVersion++;
        Unbind(s);
        s.Invalid = true; s.Version++;
    }

    private void Unbind(BlockState state)
    {
        for (int i = 0; i < state.BoundCount; i++)
        {
            object instance = state.Objects[i];
            if (_objects.Remove(instance, out var key)) _instances.Remove(key);
            state.Objects[i] = null;
        }
        state.BoundCount = 0;
    }

    /// <summary>Called at initial admission with canonical spans; stores only authored source ordinals.</summary>
    internal bool ValidateBlock(RenderMapBlockKey block, ReadOnlySpan<LandCell> land, ReadOnlySpan<StaticCell> statics)
    {
        if (Admitted) throw new InvalidOperationException("render groups: source bindings are immutable after admission");
        if (!_blocks.TryGetValue(block, out var state)) return false;
        Span<byte> hash = stackalloc byte[32];
        RenderPlacementSource.WriteHash(land, statics, hash);
        if (!hash.SequenceEqual(state.HashBytes)) return false;
        var occurrences = new Dictionary<(byte X, byte Y, sbyte Z, ushort Graphic), uint>();
        int matched = 0;
        for (int ordinal = 0; ordinal < statics.Length; ordinal++)
        {
            var cell = statics[ordinal];
            if (cell.Graphic is 0 or 65535 || cell.X > 7 || cell.Y > 7) return false;
            var identity = (cell.X, cell.Y, cell.Z, cell.Graphic);
            occurrences.TryGetValue(identity, out uint occurrence);
            occurrences[identity] = occurrence + 1;
            var key = new PlacementKey(block.Facet, (ushort)(block.X * 8 + cell.X), (ushort)(block.Y * 8 + cell.Y), cell.Z, cell.Graphic, occurrence);
            if (_records.ContainsKey(key)) { _sourceKeys.Add((block, ordinal), key); matched++; }
        }
        return matched == state.Count;
    }

    public void BindSourceObject(object instance, RenderMapBlockKey block, int sourceOrdinal)
    {
        if (instance == null || (!Enabled && !ShadowRequested) || !IsBlockResident(block) || !_sourceKeys.TryGetValue((block, sourceOrdinal), out var key) || !_instances.TryAdd(key, instance)) return;
        if (!_objects.TryAdd(instance, key)) { _instances.Remove(key); return; }
        var state = _blocks[block];
        state.Objects[state.BoundCount++] = instance;
        EnclosureVersion++;
    }

    public bool TryGetObject(in PlacementKey key, out object instance)
    {
        instance = null;
        return IsBlockActive(key.Block) && _instances.TryGetValue(key, out instance);
    }

    public bool TryResolveObject(object instance, out RenderGroupBinding binding)
    {
        binding = default;
        return instance != null && _objects.TryGetValue(instance, out var key) && TryResolve(key, out binding);
    }

    public bool TryResolve(in PlacementKey key, out RenderGroupBinding binding)
    {
        binding = default;
        bool found = (Enabled || ShadowRequested) && TryResolveCandidate(key, out binding);
#if CUO_DEVTOOLS
        RenderGroupIndexCheck.Observe(this, key, found, binding);
#endif
        if (!Enabled) binding = default;
        return Enabled && found;
    }

    internal bool TryResolveCandidate(in PlacementKey key, out RenderGroupBinding binding)
    {
        binding = default;
        if (key.Schema != 1 || !IsBlockResident(key.Block) || !_records.TryGetValue(key, out var row)) return false;
        binding = new(new(false, Facet, row.Group), row.Template, row.Member, _groups.Find(row.Template).Members[row.Member]);
        return true;
    }

    /// <summary>Caller supplies an explicit template and the canonical existing multi component, never an adjacent placement.</summary>
    public bool TryResolveMulti(uint serial, uint template, ushort component, in RenderGroupMember canonical, out RenderGroupBinding binding)
    {
        binding = default;
        if (!Enabled || serial == 0) return false;
        var t = _groups.Find(template);
        if (t == null || component >= t.Members.Length) return false;
        var member = t.Members[component];
        if (member.Graphic != canonical.Graphic || member.X != canonical.X || member.Y != canonical.Y || member.Z != canonical.Z) return false;
        binding = new(new(true, Facet, serial), template, component, member);
        return true;
    }

    public bool TryResolveMulti(uint serial, uint template, ushort component, in MultiComponent canonical, out RenderGroupBinding binding)
        => TryResolveMulti(serial, template, component, new RenderGroupMember(canonical.Graphic, canonical.X, canonical.Y, canonical.Z, 0, 0), out binding);

    public static RenderGroupIndex Load(string root, ushort facet, bool enabled, Func<RenderMapBlockKey, BlockData> source, out string reason)
        => LoadValidated(root, facet, enabled, (index, key) =>
        {
            var block = source(key);
            return index.ValidateBlock(key, block.Land, block.Statics);
        }, out reason);

    internal static RenderGroupIndex LoadValidated(string root, ushort facet, bool enabled, RenderGroupSourceValidator source, out string reason,
        RenderGroupSession session = null)
    {
        reason = null;
        if (!enabled && !ShadowRequested) return Empty(facet);
        if (facet > 63) { reason = "render placements: unsupported facet"; return Empty(0); }
        session ??= new();
        try
        {
            var facts = session.Facts(root, facet);
            if (facts.Reason != null) { reason = facts.Reason; return Empty(facet); }
            var index = new RenderGroupIndex(facts.Groups, facts.Placements, enabled, _ => null, session, facts.SourceKeys);
            if (facts.SourceKeys != null) { index.Admitted = true; return index; }
            bool admitted = true;
            foreach (var block in index._blocks)
                if (!block.Value.Invalid && !source(index, block.Key)) { admitted = false; break; }
            index.Admitted = admitted;
            if (!admitted)
            {
                reason = "render placements: facet source signature/target mismatch";
                session.Fail(facet, reason);
                return Empty(facet);
            }
            facts.SourceKeys = index._sourceKeys;
            return index;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            reason = e.Message;
            session.Fail(facet, reason);
            return Empty(facet);
        }
    }

    private static RenderGroupIndex Empty(ushort facet) => new(RenderGroupCatalog.Empty,
        new RenderPlacementSet(facet <= 63 ? facet : (ushort)0, RenderGroupCatalog.Empty, []), false, _ => null) { Admitted = false };

    internal static bool ShadowRequested
    {
        get
        {
#if CUO_DEVTOOLS
            return RenderGroupIndexCheck.Enabled;
#else
            return false;
#endif
        }
    }

    internal static RenderMetadataTable Read(string path, RenderMetadataFamily family, uint stride)
    {
        using var f = File.OpenRead(path);
        if (f.Length > RenderMetadataFile.MaxBytes) throw new InvalidDataException("render groups/placements: file cap");
        var bytes = new byte[(int)f.Length]; f.ReadExactly(bytes);
        return RenderMetadataFile.Decode(bytes, family, 1, stride);
    }
}
