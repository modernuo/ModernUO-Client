# Explicit render groups and placement bindings

Group templates describe compatibility. A placement binding explicitly names a group instance and a member of its template. Adjacency, equal art, hue, season, loaded chunks, and GPU bake order never create membership. These tables supply infrastructure for later roof, foliage, continuity, enclosure and animation consumers; they do not activate those behaviors.

## Authoring and conversion

Export supplies an empty `groups.json` and `placements/` directory alongside the item defaults. Author groups using stable nonzero u32 IDs, and author sparse placements using original graphics. JSON is converter input only.

```json
{
  "renderMetadata": 1,
  "kind": "groups",
  "records": [{
    "id": 7,
    "members": [
      { "graphic": "0x0100", "x": 0, "y": 0, "z": 0, "role": "component", "socket": 0 },
      { "graphic": "0x0101", "x": 8, "y": 0, "z": 0, "role": "roof", "socket": 19 }
    ]
  }]
}
```

Member X/Y are signed tile offsets and Z is a signed UO-Z offset, all i16. Roles are `component`, `roof`, `foliage`, `continuity`, `enclosure`, `animationSync`; socket is an explicit u32 identifier (zero is valid). Members retain authoring order, which defines their zero-based member index. A template has 1–1,024 members. Template IDs are unique and sorted in output.

`placements/<facet>.json` has `renderMetadata: 1`, `kind: "placements"`, `facet` (0–63), and a `records` array. Each row requires `x`, `y`, `z`, `graphic`, `occurrence`, `blockSha256`, `group`, `template`, `member`. X/Y are u16 map tile coordinates, Z is i8, graphic is 1–65534, and occurrence is 0–65534. Group is a nonzero u32 instance ID scoped to that facet. Template/member references must exist and match the original graphic. All rows of an instance must imply the same template and origin after subtracting member offsets. Duplicate placement keys and duplicate instance/member pairs fail. A template may have unbound members; the directory contains only explicitly authored bindings, never inferred missing pieces.

Occurrence counts records with identical `(X,Y,Z,originalGraphic)` in canonical converted source order. Hue is excluded from the key and included in its source-block guard. Reordering truly identical records leaves the guard unchanged; changing hue, land, or source order otherwise requires rebinding. Dynamic item serials are forbidden authoring keys.

Build maps first, then build the group/placement dependency set against those converted map regions:

```text
Uo.Converter --out <test-pack> --only render-groups,render-placements --render-metadata <directory>
Uo.Converter --out <test-pack> --only render-groups,render-placements --verify-only --render-metadata <directory>
Uo.Converter --out <test-pack> --only render-placements --verify-only
```

These stages need no install and cannot be mixed with other stages. Full asset conversion does not implicitly compile these families. A placements-only build uses the pack's existing group catalog. A groups-only build validates every preserved placement facet against the new catalog; incompatible preserved facets require supplying their reviewed inputs in the joint build. The converter preflights every supplied and preserved facet before any output write. It preserves unrelated files/descriptors. Invalid JSON, missing targets, signature mismatch, inconsistent geometry, malformed framing or changed preserved dependencies fail. Verify-only compares supplied JSON to the actual binary, and verifies the manifest inventory/descriptors and source bindings even when JSON is omitted.

Publication replaces files and then the manifest through `ReplacingFile`. As with other pack stages, this is preflight atomicity, not a multi-file filesystem transaction; interruption requires verification before use. Only synthetic/test packs are appropriate during development.

## Binary schema 1

Both families use unchanged RMDT version-1 framing, caps, EOF/reserved validation and policy 1. Files are raw, optional, immutable. No map placements, multi component tables or atlas indices are copied densely.

`render/groups.bin`: family Groups (5), row stride 12. Row fields are u32 template ID, u32 byte offset into arrays, u16 member count, u16 zero. Arrays contain contiguous 16-byte members: u16 graphic; i16 X/Y/Z; u16 role (0–5 in the order listed above); u16 zero; u32 socket. Rows strictly ascend by ID; arrays have no holes or trailing bytes. No dependencies. Source-set hash is SHA-256 of each ordered template's LE u32 ID, u16 count and its canonical 16-byte member records, concatenated.

`render/placements_<facet>.bin`: family Placements (7), stride 32:

| Offset | Fields |
|---|---|
| 0 | u16 key schema=1, u16 facet, u16 X, u16 Y |
| 8 | u16 original graphic, i8 Z, u8 zero, u32 occurrence |
| 16 | u32 group instance, u32 template ID, u16 member, u16 zero |
| 28 | u32 zero |

Arrays are exactly 36 bytes: u16 facet, u16 key schema=1, 32-byte group catalog hash. Every row uses that facet. Rows sort by block dependency ID, X, Y, signed Z, original graphic, occurrence. One MapRegion dependency per distinct referenced block stores its guard once; rows locate that guard using their block coordinates. Its u32 ID packs `facet << 26 | blockX << 13 | blockY` (6/13/13 bits). This family defines the MapRegion dependency unit as an 8×8 canonical block, allowing runtime invalidation at block granularity. Missing/changing any referenced block refuses the initial facet patch set as a whole. Source-set hash is SHA-256 of the 36 array bytes, ordered row bytes, then each ordered dependency's LE u32 ID and 32 digest bytes.

Canonical block hashing uses explicit little-endian fields, excluding struct padding and file compression: u32 recipe version=1; 64 land cells in existing row-major order (`u16 TileId, i8 Z`); u32 static count; statics in imported order (`u16 Graphic, u8 X, u8 Y, i8 Z, u16 Hue`). No atlas, source path, serial, object address or draw order participates. The source guard is the only map content stored in the metadata beyond edited placement keys.

## Client API and lifetime

`PlacementKey(facet, x, y, z, originalGraphic, occurrence)` has schema 1. `default(PlacementKey)` has schema zero and never binds. `RenderMapBlockKey` identifies its source block. `RenderGroupCatalog`, `RenderGroupTemplate`, `RenderPlacementSet` and their exposed spans are immutable. `RenderGroupFile` and `RenderPlacementFile` encode/decode these families using the frozen framing API.

Each map owns a `RenderGroupIndex` on the map thread. `RenderGroupSession` caches immutable catalog/facet facts and admitted source-ordinal bindings per world and immutable pack instance. Initial admission validates both referenced block guards and target existence before exposing the complete facet set. Recreating a map reuses those facts; it creates its own residency/object bindings. Missing tables produce no binding; corrupt or mismatched data is cached as a fallback and logged once per affected facet/session. Changing the world or pack instance starts a new session. The normal switch-off path performs no metadata/source loading; an explicitly enabled dev checker may request shadow loading. No loose JSON, MUL/UOP, polling, or reload route is added.

`render_group_metadata` is a settings.json switch, default false. `TryResolve(PlacementKey, out RenderGroupBinding)` returns membership only for an admitted, loaded, valid block with the switch enabled. `Members(group)` returns the admitted authored directory even when neighboring chunks are unloaded; disabled or rejected sets expose no members. During `Chunk.Load`, `BindSourceObject` associates only authored source ordinals with their materialized static references. `TryResolveObject` keeps occurrence identity across graphic/season replacement without adding world-object fields. Loading validates the reached block; unloading removes object bindings and clears residency without deleting the directory. `ReplaceBlock` revokes only that block for the world/pack session, even across map recreation and matching-byte reloads. Revocation is shared between that session's map views; loaded objects and residency remain local, so retiring an old view cannot unload a new one. `BlockVersion` lets later consumers invalidate their affected summaries. The map exposes `InvalidateRenderGroupBlock` for future in-memory replacement routes; the existing protocol patch-count handling remains unchanged.

Directory consumers must check `IsBlockValid(member.Key.Block)` before using a member in a summary. This predicate is independent of residency: a valid unloaded neighbor remains eligible, while an edited block is revoked. `IsBlockActive` additionally requires residency. `Members` retains the immutable authored directory, including revoked entries, so summary rebuilds can keep stable membership and select eligible entries without allocating a filtered array.

Real-pack admission requires the facet to appear in the immutable pack manifest before reading any map source. The map loader's display alias from missing facet 1 to facet 0 cannot authorize placement identity. The converter also validates declared facets for empty placement inputs and preserved empty tables.

`TryResolveMulti(serial, template, component, in MultiComponent, out binding)` requires an explicitly selected template and matching canonical existing component graphic/offsets, then returns authored role/socket facts. A geometry-compatible member overload is also available. Its runtime identity distinguishes multi instances from facet placement groups; no multi serial is shipped. Later consumers own template selection and geometry policy.

Unchecked lookup is dictionary-based. Resident arrays/dictionaries are sized at admission. `RenderPlacementSource.WriteHash` writes the canonical digest into a caller span using thread-owned SHA state; ordinary chunk validation creates no digest strings. Warm hash, source binding, lookup and reached-block lifecycle allocation assertions cover these paths. `MUOC_RENDER_GROUP_CHECK=1` enables a contained MUOC_DEVTOOLS-only linear reference-directory comparison, bounded mismatch logging and periodic summaries. Its candidate and reference run independently of the public switch result; with the switch off, public lookups still return no binding. The checker retires with the switch after its proving period.
