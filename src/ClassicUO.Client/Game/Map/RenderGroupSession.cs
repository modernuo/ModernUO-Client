using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Uo.Pack;

namespace ClassicUO.Game.Map;

internal sealed class RenderGroupBlockRevocation
{
    internal bool Revoked;
    internal uint Revision;

    internal void Revoke()
    {
        Revoked = true;
        Revision++;
    }
}

internal sealed class RenderGroupFacetFacts
{
    internal readonly RenderGroupCatalog Groups;
    internal readonly RenderPlacementSet Placements;
    internal string Reason;
    internal Dictionary<(RenderMapBlockKey Block, int Ordinal), PlacementKey> SourceKeys;

    internal RenderGroupFacetFacts(RenderGroupCatalog groups, RenderPlacementSet placements, string reason)
    { Groups = groups; Placements = placements; Reason = reason; }
}

/// <summary>Immutable facts and revocation follow the world/pack session; residency and source objects remain map-local.</summary>
internal sealed class RenderGroupSession
{
#if CUO_DEVTOOLS
    // Replay installs a private registry so its world keys never enter the previous live registry.
    private static ConditionalWeakTable<object, RenderGroupSession> Worlds = new();
#else
    private static readonly ConditionalWeakTable<object, RenderGroupSession> Worlds = new();
#endif
    private object _pack;
    private Dictionary<RenderMapBlockKey, RenderGroupBlockRevocation> _blocks = new();
    private Dictionary<ushort, RenderGroupFacetFacts> _facets = new();
    private RenderGroupCatalog _catalog;
    private string _catalogError;
    private readonly HashSet<ushort> _reported = new(64);
    private readonly Dictionary<ushort, (RenderPlacementPatchSet Set, string Reason)> _patches = new();
    private readonly HashSet<ushort> _patchReported = new(64);
    private readonly Dictionary<ushort, string> _patchFailures = new();

    internal static RenderGroupSession For(object world, object pack)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(pack);
        var store = Worlds.GetValue(world, static _ => new());
        if (!ReferenceEquals(store._pack, pack))
        {
            store._pack = pack;
            store._blocks = new();
            store._facets = new();
            store._catalog = null;
            store._catalogError = null;
            store._reported.Clear();
            store._patches.Clear();
            store._patchReported.Clear();
            store._patchFailures.Clear();
        }
        return store;
    }

    internal RenderGroupBlockRevocation Block(RenderMapBlockKey key)
    {
        if (!_blocks.TryGetValue(key, out var state)) _blocks.Add(key, state = new());
        return state;
    }

    internal bool ReportOnce(ushort facet) => _reported.Add(facet);
    internal bool ReportPatchesOnce(ushort facet) => _patchReported.Add(facet);
    internal string PatchFailure(ushort facet) => _patchFailures.TryGetValue(facet, out var reason) ? reason : null;
    internal void FailPatches(ushort facet, string reason) => _patchFailures.TryAdd(facet, reason);

    internal RenderPlacementPatchSet Patches(ClassicUO.Assets.PackAssets pack, ushort facet, out string reason)
    {
        if (!_patches.TryGetValue(facet, out var cached))
        {
            try { cached = (RenderPlacementPatchIndex.Read(pack.Root, pack.Manifest, facet), null); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            { cached = (new(facet, []), e.Message); }
            _patches.Add(facet, cached);
        }
        reason = cached.Reason;
        reason ??= PatchFailure(facet);
        return cached.Set;
    }

    internal RenderGroupFacetFacts Facts(string root, ushort facet)
    {
        if (_facets.TryGetValue(facet, out var cached)) return cached;
        try
        {
            if (_pack is ClassicUO.Assets.PackAssets pack && !pack.Manifest.Facets.Any(f => f.Index == facet))
                throw new InvalidDataException("render placements: undeclared facet (display aliases do not bind)");
            if (_catalogError != null) throw new InvalidDataException(_catalogError);
            if (_catalog == null)
            {
                try
                {
                    string path = Path.Combine(root, RenderGroupFile.FileName);
                    _catalog = File.Exists(path) ? RenderGroupFile.Read(RenderGroupIndex.Read(path, RenderMetadataFamily.Groups, 12)) : RenderGroupCatalog.Empty;
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
                { _catalogError = e.Message; throw; }
            }
            string placements = Path.Combine(root, RenderPlacementFile.FileName(facet));
            var set = File.Exists(placements) ? RenderPlacementFile.Read(RenderGroupIndex.Read(placements, RenderMetadataFamily.Placements, 32), _catalog)
                : new RenderPlacementSet(facet, _catalog, []);
            if (set.Facet != facet) throw new InvalidDataException("render placements: facet mismatch");
            cached = new(_catalog, set, null);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            cached = new(RenderGroupCatalog.Empty, new RenderPlacementSet(facet, RenderGroupCatalog.Empty, []), e.Message);
        }
        _facets.Add(facet, cached);
        return cached;
    }

    internal void Fail(ushort facet, string reason)
    {
        if (_facets.TryGetValue(facet, out var facts)) facts.Reason = reason;
    }
}
