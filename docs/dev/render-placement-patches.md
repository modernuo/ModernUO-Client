# Placement fact patches

`render/placement_patches_<facet>.bin` is optional family 9 (PlacementPatches). It carries sparse
`StaticVisualFacts` exceptions independently of `groups.bin` and membership placements. No group is
inferred or required. Existing static, season, placement and common RMDT schemas are unchanged.

Compile after map conversion with `--only render-placement-patches --render-metadata <directory>`.
Inputs are `placement-patches/<facet>.json`; export creates that empty directory. Verify the stage
with `--verify-only`, optionally supplying the actual authoring directory. All supplied and preserved
patch facets, source guards, targets, inventory and descriptors are checked before any replacement.
Other files and descriptors are preserved. Mixed stages are refused. There are no seeded corrections.
Supplied facets can rebind to changed source; retained facets must still match their original guards.

```json
{
  "renderMetadata": 1,
  "kind": "placementPatches",
  "facet": 0,
  "records": [
    {
      "x": 1, "y": 2, "z": 0, "graphic": 42, "occurrence": 1,
      "blockSha256": "0000000000000000000000000000000000000000000000000000000000000000",
      "facts": { "graphic": 42, "context": "world", "lightEnabled": false, "clear": ["lightShape"] }
    }
  ]
}
```

The example digest is a placeholder; compilation requires the actual T09 canonical block SHA-256.
The nested record uses the exact static field grammar, including presence, clear, strict keys,
zero/false/none, and independent World/Effect contexts. Its graphic must agree with the original
placement graphic. Empty patches, duplicate placement/context rows and inconsistent guards fail. The compiler
does not merge two records for the same key. Omitted fields inherit; clear selects drawn canonical
fallback. Patches overlay original authored facts, then drawn authored facts, last. A default key,
wrong original graphic, unknown placement or other context selects no patch.

## Binary layout

T01 RMDT framing and ceilings apply: at most 64 MiB decoded and 1,048,576 rows per file. Writer chooses
schema 1 / stride 68 for original static fields; any schema-2 static field or clear selects schema 2 /
stride 96. Old family schemas remain unchanged. The first 16 bytes of each row are the T09 placement
key prefix: u16 key schema (=1), facet, X, Y, original graphic; i8 Z; u8 reserved (=0); u32 occurrence.
The remaining 52/80 bytes are an unchanged static schema-1/2 record, including matching graphic,
context and strict reserved/unused payload rules. All integers are little-endian.

Arrays are exactly four bytes: facet u8, zero u8, key schema u8 (=1), zero u8. MapRegion dependencies
contain one T09 block guard per referenced block, sorted by dependency ID. No unused dependency is
allowed. Source-set SHA-256 hashes arrays, ordered row bytes, then each dependency's LE u32 ID and
32 digest bytes. Canonical row ordering is block dependency ID, X, Y, Z, original graphic, occurrence,
context. Noncanonical ordering, layouts, dependencies, source hashes and EOF are rejected atomically.

## Client and consumer boundary

`render_metadata` defaults off and controls patch loading. A map owns `RenderPlacementPatchIndex`;
the world/immutable-pack session caches the immutable family and shares T09 block revocations.
The index validates all unrevoked referenced blocks and occurrence targets before admission.
A mismatch refuses that facet's entire patch family with a once-per-session diagnostic. Membership
admission is independent. Runtime source edits revoke only affected blocks until a new world/pack
session; unloading removes source-object bindings but does not revoke authored facts. Revocation
also reaches existing metadata views and other map views through the shared validity provider.

`RenderMetadata(source, IRenderPlacementPatchSource)` preserves existing families. `ResolveStatic`
keeps its frozen signature and applies the provider last. Immutable `RenderPlacementPatchSet` is the
converter/test provider; the map index adds runtime validity without mutating the asset facts.
Use `map.RenderPlacementPatches.TryGetKey(sourceObject, out key)` and its `Metadata` view for guarded
resolution. Dynamic items/multis must not synthesize placement keys. Do not retain a raw set as a
runtime validity provider; that bypasses revocation.

This task supplies facts, admission and lifecycle infrastructure. T10/T12 own later placement
exception consumers and their shared renderer/bake/picking integration. It enables no placement
rendering policy or preset by itself. Replay/device visual evidence awaits the replay capture tasks;
synthetic precedence and allocation tests do not claim device parity. Visual metadata never changes
mounted state, step pacing, collision, targeting or packets.

Resident resolution, binding and lifecycle methods allocate no arrays per call. Startup currently
copies static codec/JSON payloads per row and copies referenced source blocks for admission. These
are load-time costs; optimize only with retained/peak memory measurements and unchanged admission.
