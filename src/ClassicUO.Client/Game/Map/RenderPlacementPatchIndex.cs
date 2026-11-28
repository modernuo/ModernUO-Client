using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Uo.Pack;

namespace ClassicUO.Game.Map;

/// <summary>Map-thread validity view over immutable authored patches. Shares T09's session block revocations.</summary>
internal sealed class RenderPlacementPatchIndex : IRenderPlacementPatchSource
{
    private sealed class BlockState
    {
        internal byte[] Hash;
        internal RenderGroupBlockRevocation Revocation;
        internal Dictionary<int, PlacementKey> Keys = new();
        internal HashSet<PlacementKey> Targets = new();
        internal object[] Objects;
        internal int Bound;
    }

    private readonly RenderPlacementPatchSet _set;
    private readonly Dictionary<RenderMapBlockKey, BlockState> _blocks = new();
    private readonly Dictionary<object, PlacementKey> _objects;
    private readonly HashSet<PlacementKey> _boundKeys;
    public bool Enabled { get; }
    public bool Admitted { get; private set; }
    public string Reason { get; private set; }
    public RenderMetadata Metadata { get; }

    public RenderPlacementPatchIndex(RenderMetadata source, RenderPlacementPatchSet set, bool enabled,
        Func<RenderMapBlockKey, BlockData> read, RenderGroupSession session)
    {
        _set = set; Enabled = enabled;
        _objects = new(enabled ? set.Rows.Length : 0, ReferenceEqualityComparer.Instance);
        _boundKeys = new(enabled ? set.Rows.Length : 0);
        Metadata = new(source, this);
        if (!enabled) return;
        Reason = session.PatchFailure(set.Facet);
        if (Reason != null) return;
        try
        {
            foreach (var row in set.Rows)
            {
                if (!_blocks.ContainsKey(row.Key.Block))
                    _blocks.Add(row.Key.Block, new() { Hash = Convert.FromHexString(row.BlockSha256), Revocation = session.Block(row.Key.Block) });
                _blocks[row.Key.Block].Targets.Add(row.Key);
            }
            Span<byte> hash = stackalloc byte[32];
            foreach (var entry in _blocks)
            {
                // A revoked block stays inactive; unchanged blocks still require complete initial admission.
                if (entry.Value.Revocation.Revoked) continue;
                var block = read(entry.Key);
                RenderPlacementSource.WriteHash(block.Land, block.Statics, hash);
                if (!hash.SequenceEqual(entry.Value.Hash)) throw new InvalidDataException("render placement patches: source mismatch");
                foreach (var key in entry.Value.Targets)
                    if (!RenderPlacementSource.Contains(block, key))
                        throw new InvalidDataException("render placement patches: missing target");
                var occurrences = new Dictionary<(byte, byte, sbyte, ushort), uint>();
                for (int ordinal = 0; ordinal < block.Statics.Length; ordinal++)
                {
                    var cell = block.Statics[ordinal];
                    if (cell.Graphic is 0 or 65535 || cell.X > 7 || cell.Y > 7) throw new InvalidDataException("render placement patches: source identity");
                    var identity = (cell.X, cell.Y, cell.Z, cell.Graphic);
                    occurrences.TryGetValue(identity, out uint occurrence); occurrences[identity] = occurrence + 1;
                    var key = new PlacementKey(set.Facet, (ushort)(entry.Key.X * 8 + cell.X), (ushort)(entry.Key.Y * 8 + cell.Y), cell.Z, cell.Graphic, occurrence);
                    if (entry.Value.Targets.Contains(key))
                        entry.Value.Keys.Add(ordinal, key);
                }
                entry.Value.Objects = new object[entry.Value.Keys.Count];
            }
            Admitted = true;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException)
        {
            Reason = e.Message; _blocks.Clear(); session.FailPatches(set.Facet, Reason);
        }
    }

    public StaticVisualFacts Find(in PlacementKey key, RenderContext context = RenderContext.World)
    {
        var result = Enabled && Admitted && _blocks.TryGetValue(key.Block, out var state) && !state.Revocation.Revoked ? _set.Find(key, context) : default;
#if CUO_DEVTOOLS
        ClassicUO.RenderDiagnostics.RenderPlacementPatchCheck.Observe(this, key, context, result);
#endif
        return result;
    }

    internal bool IsBlockValid(RenderMapBlockKey block) => Enabled && Admitted && _blocks.TryGetValue(block, out var s) && !s.Revocation.Revoked;
    internal ReadOnlySpan<RenderPlacementPatch> Rows => _set.Rows;

    public void BindSourceObject(object instance, RenderMapBlockKey block, int ordinal)
    {
        if (instance == null || !IsBlockValid(block)) return;
        var s = _blocks[block];
        if (!s.Keys.TryGetValue(ordinal, out var key) || _objects.ContainsKey(instance) || _boundKeys.Contains(key)) return;
        // Materialization calls this once per canonical ordinal; a recycled object is unbound on unload.
        if (s.Bound >= s.Objects.Length) return;
        _objects.Add(instance, key); _boundKeys.Add(key); s.Objects[s.Bound++] = instance;
    }

    public bool TryGetKey(object instance, out PlacementKey key)
    {
        key = default;
        return instance != null && _objects.TryGetValue(instance, out key) && IsBlockValid(key.Block);
    }

    public void LoadBlock(RenderMapBlockKey key, ReadOnlySpan<LandCell> land, ReadOnlySpan<StaticCell> statics)
    {
        if (!IsBlockValid(key)) return;
        Span<byte> hash = stackalloc byte[32]; RenderPlacementSource.WriteHash(land, statics, hash);
        if (!hash.SequenceEqual(_blocks[key].Hash)) ReplaceBlock(key);
    }

    public void UnloadBlock(RenderMapBlockKey key)
    {
        if (!_blocks.TryGetValue(key, out var state)) return;
        for (int i = 0; i < state.Bound; i++)
        {
            if (_objects.Remove(state.Objects[i], out var bound)) _boundKeys.Remove(bound);
            state.Objects[i] = null;
        }
        state.Bound = 0;
    }

    public void ReplaceBlock(RenderMapBlockKey key)
    {
        if (!_blocks.TryGetValue(key, out var state)) return;
        if (!state.Revocation.Revoked) state.Revocation.Revoke();
        UnloadBlock(key);
    }

    internal static RenderPlacementPatchSet Read(string root, Manifest manifest, ushort facet)
    {
        if (manifest.Facets == null || !manifest.Facets.Any(f => f != null && f.Index == facet)) throw new InvalidDataException("render placement patches: undeclared facet");
        string path = RenderPlacementPatchFile.FileName(facet);
        var descriptors = manifest.RenderMetadata?.Where(d => d != null && d.Path == path).ToArray() ?? [];
        if (descriptors.Length == 0) return new(facet, []);
        if (descriptors.Length != 1) throw new InvalidDataException("render placement patches: duplicate descriptor");
        var d = descriptors[0]; var files = manifest.Files?.Where(f => f != null && f.Path == path).ToArray() ?? [];
        if (files.Length != 1 || d.Policy != RenderMetadataFile.PolicyVersion) throw new InvalidDataException("render placement patches: inventory/policy");
        using var stream = File.OpenRead(Path.Combine(root, path));
        if (stream.Length > RenderMetadataFile.MaxBytes || stream.Length != files[0].Size) throw new InvalidDataException("render placement patches: file cap/length");
        byte[] bytes = new byte[(int)stream.Length]; stream.ReadExactly(bytes);
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var table = RenderPlacementPatchFile.Decode(bytes);
        if (hash != d.Sha256 || hash != files[0].Sha256 || table.Schema != d.Schema || table.SourceSetSha256 != d.SourceSetSha256 ||
            d.Dependencies == null || !d.Dependencies.SequenceEqual(table.Dependencies.ToArray()))
            throw new InvalidDataException("render placement patches: descriptor mismatch");
        var set = RenderPlacementPatchFile.Read(table);
        if (set.Facet != facet) throw new InvalidDataException("render placement patches: facet mismatch");
        return set;
    }
}
