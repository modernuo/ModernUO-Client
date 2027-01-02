# Pack format 1.x

This document specifies the asset pack that the ModernUO client loads instead of the UO client's MUL and UOP files. The converter (`tools/Uo.Converter`) writes packs, and `src/Uo.Pack` holds the structs, readers and writers that both sides share; the client's loaders are in `src/MUOC.Assets/`. Where this text and the code disagree, the code wins. Related pages: [data-formats.md](data-formats.md) (source formats), [bodies.md](bodies.md) (body import choices), [layer-rules.md](layer-rules.md) (`layerrules.bin`), [runbook.md](runbook.md) (converting and running).

For every content type described here, the client reads only the pack. MUL and UOP stay only for the content listed in "Not in the pack". The client never reads a patch format. `verdata.mul` is not imported: shard owners merge it into the base files before converting. The converter merges the legacy map patches (`mapdif*`, `mapdifl*`, `stadif*`, `stadifi*`, `stadifl*`) into the maps at import. The `map*x`, `statics*x` and `staidx*x` files are not read; a shard that wants them renames them to the regular names before converting.

The format version is 1. `FileHeader.version` and the manifest `version` are both 1. The tile data layout (magic `TILE`) was introduced in revision 1.1, `skills.bin` in revision 1.2, zstd in place of Brotli in revision 1.6, and facet overlays (a facet stored as the blocks that differ from a base facet, see "Facet overlays") in revision 1.7. Revisions are marked by features (required files, codecs, optional fields), not by the version number, which stays 1: a client accepts only packs that contain a `TILE` `tiledata.bin` and a `skills.bin`, refuses any Brotli file or record (see "Compression"), and reads a facet's `base` field when it is present. A client from before revision 1.7 does not understand overlay facets; no such client was released.

## Optional rendering metadata v1

`render/items.bin` is an optional raw binary extension. JSON is converter input only. The enclosing pack remains version 1; this extension requires **exactly** `FileHeader.version = 1` (no historical version-0 equivalence), magic `RMDT` (`0x54444D52`), kind 0 and reserved 0. Existing clients ignore this file; supported clients admit the complete optional family and use it only with `render_metadata` enabled.

The shared directory follows the 16-byte `FileHeader`. Offsets are absolute file byte offsets. All ranges must be contiguous in the order header, dependencies, rows, optional arrays, with exact EOF:

| Offset | Type | Meaning |
|---|---|---|
| 16 | u16, u16 | Family schema version, family ID |
| 20 | u32 | Record stride |
| 24 | u32, u32, u32 | Row count, row offset, row byte length |
| 36 | u32, u32, u32 | Dependency count, dependency offset (96), dependency stride (40) |
| 48 | u32, u32 | Optional array offset, byte length |
| 56 | u32, u32 | Builder policy (1), reserved (0) |
| 64 | 32 bytes | Source-set SHA-256 (canonical merged semantic input) |

The implemented families share this framing. Schema numbers are local to each family; writers select the lowest schema needed by the content.

| ID | File under `render/` | Supported binary schemas / row stride | Contents and binding |
|---|---|---|---|
| 1 | `items.bin` | 1 / 8; 2 / 28 | Mount mapping, amount variants, stack translation, item field appearance |
| 2 | `poses.bin` | 1 / 96; 2 / 104 | Named anchors, profiles, visibility, visual capabilities and classic caster policy; decoded body content and Profiles/0 |
| 3 | `statics.bin` | 1 / 52; 2 / 80 | World/Effect semantic fields; explicit dependencies require a canonical provider |
| 4 | `profiles.bin` | 1, 2, 3 / 16 | Shared geometry; schema 2 weapon classes; schema 3 enclosure regions and sockets |
| 5 | `groups.bin` | 1 / 12 | Explicit component templates, roles and sockets |
| 6 | `seasons.bin` | 1 or 2 / 12 | Original land/static identity plus season; replacement and visibility, and in schema 2 the alternate of both |
| 7 | `placements_<facet>.bin` | 1 / 32 | Sparse membership; complete group catalog and canonical map-block guards |
| 8 | `clips.bin` | 1 / 48 | Original/drawn physical clip facts; Profiles/0 when referenced |
| 9 | `placement_patches_<facet>.bin` | 1 / 68; 2 / 96 | Sparse placement-last static fields; canonical map-block guards |

Profiles/0 hashes the complete encoded profiles file. It is shared by poses and clips; schema 3 does not change their supported geometry. Groups/placements and placement patches have separate admission and lifecycle, described in [render-groups.md](render-groups.md) and [render-placement-patches.md](render-placement-patches.md). A missing dependency refuses its dependent family atomically. Unrelated admitted families remain available. The common codec does not infer unsupported family layouts.

Item schema 2 preserves the first eight bytes of the schema-1 row and uses stride 28. Presence adds AmountVariants=4, StackOffset=8, Field=16 and FieldReplacement=32; the old MountBody=1 and RiderOffsetY=2 bits retain their meaning. At row offsets 8/10 are signed i16 duplicate-stack X/Y translations in screen pixels. At 12/16 are u32 variant start (element ordinal) and count. At 20 is the u8 item field class (None/Fire/Paralyze/Energy/Poison/Stone = 0..5), at 21 a zero reserved byte, at 22/24 u16 replacement graphic/hue, and at 26 a zero reserved u16. Item-context class and replacement select from original identity independently of World/Effect rows. The optional array contains four-byte `(u16 minimumAmount, u16 graphic)` entries. Each row's range starts where the previous row ended, including absent/empty lists, and the ranges consume the exact array. Thresholds strictly increase; the last threshold at or below the canonical amount wins, otherwise original art wins. Lists have at most 65,536 entries; the file has at most 1,048,576 variant entries and retains the framing byte cap. Unused payload must be zero. An explicit empty list is present and suppresses both coin fallback and the generic stack copy. Stackability is still canonical tiledata, never duplicated in metadata.

`ItemsTable` chooses schema 1 when none of the four new fields is present; `DecodeItems` explicitly dispatches both layouts. Schema 1 still rejects new presence bits and arrays. The three compatibility coin rows select +1 at amount 2 and +2 at amount 6; custom rows may name noncontiguous art. All other original item meanings, including corpse/multi IDs and amounts, stay protocol state.

A dependency is `u16 kind, u16 reserved=0, u32 id, byte[32] sha256`, sorted uniquely by `(kind,id)`. Kinds reserve body content=1, art content=2, profiles=3, map region=4. IDs and canonical content-signature recipes belong to the corresponding family owner; they are not page indices or local file paths. `ValidateDependencies` requires a caller-supplied current canonical digest for every dependency. Unresolved and mismatched dependencies reject the whole table. The item ID mapping seed has no art-content dependency: it selects body IDs and holds no frame geometry. Pose/art/placement owners must bind content before introducing their typed records; hashing raw `anim.bin` or atlas pages is unsuitable because atlas-only repacking must retain semantic identity.

Limits are 64 MiB per decoded file, 1,048,576 rows and 1,048,576 dependencies, checked before count-based allocation. Items have at most 65,536 unique graphics. Readers check all lengths, multiplication/ranges, exact strides/EOF, enum/presence bits, zero reserved/unused payloads and dependencies. `LoadItems` returns `RenderMetadata.Empty` for an absent file, and Empty plus an admission reason for a malformed/unsupported/mismatched file. The session owner must log that reason once. No partial rows escape; required pack verification rejects invalid metadata. There is no runtime JSON, reload or MUL/UOP fallback.

Item schema 1 uses stride 8, ascending unique graphic keys and no optional arrays:

| Row offset | Type | Meaning |
|---|---|---|
| 0 | u16 | Original item graphic |
| 2 | u16 | Presence: mount selection bit 0, rider offset bit 1 |
| 4 | u8 | Mount mode: none=0, explicit=1, tileAnimId=2 |
| 5 | i8 | Legacy per-item rider Y offset |
| 6 | u16 | Explicit body, or fallback body when tile AnimID is zero |

Absent mount presence requires mode/body zero; `none` requires body zero; absent offset requires offset zero. Explicit body zero, offset zero and `none` remain present facts. `tileAnimId` selects nonzero canonical tiledata AnimID, otherwise the row's body. `explicit` ignores AnimID. Absence leaves existing legacy resolution intact; no tiledata AnimID, animation center, body seat or derived geometry is duplicated.

The manifest's optional `renderMetadata` list has one capability descriptor per table: `path`, `schema`, `policy`, `sourceSetSha256`, binary `sha256`, and `dependencies` (`kind`, `id`, `sha256`). The ordinary `files` list also hashes the binary. New descriptors contain no local authoring paths. JSON schema, family binary schema and builder policy are independent version fields even though each starts at 1. Metadata publication uses `ReplacingFile`, preserving immutable published packs/hard links. Dependency sets are preflighted before writes; as with other converter stages, table and manifest entries are replaced individually, so interrupted publication must be reverified before use.

The client admits the item family once when opening `PackAssets`, including when `render_metadata` is off. Admission requires a unique supported capability, a matching ordinary inventory entry, length and SHA-256, matching source-set identity and dependency descriptors, and a completely valid binary table. A rejected advertised table logs one reason for that session and exposes `RenderMetadata.Empty`. Missing capability means legacy fallback. Dependency-bearing item tables fail closed until the canonical content validator for their dependency kind is integrated; a manifest hash assertion alone cannot validate the current art.

`PackTables.RenderMetadata` passes the same immutable reference to the GPU `PackSet`; facet views retain it. A standalone `PackSet` without a host metadata reference exposes Empty. Neither renderer probes metadata during drawing. `SharedTableCache` already includes the full manifest in its pack key, including metadata descriptors; mobile selection keys additionally include pack-owner identity (including sessions using the shared Empty singleton) and the migration switch. Explicit in-memory resolvers use metadata reference identity. A new session or switch change rebuilds the affected equipment/selection before either renderer can replay it. Changing files beneath an open pack does not reload facts.

## Conventions

- All integers are little-endian. All structs are packed (no padding beyond the explicit `pad` fields) and blittable.
- "Colour" and "16-bit colour" mean UO's 1555 layout: bits 0-4 blue, 5-9 green, 10-14 red, bit 15 alpha (1 = visible) where stated, otherwise as stored by the client.
- Ids index tables directly: a table's entry `i` is id `i`.
- The canonical 5-to-8-bit expansion is bit replication, `e(c) = (c << 3) | (c >> 2)` for `c` in 0..31. It is what the GPU returns when it samples `B5G5R5A1_UNORM`. Every CPU expansion in the pack and the renderer uses it (`Uo.Pack.PackColor.Expand5`, `PackColor.ToRgb8`), so native 16-bit sampling, the RGBA8 fallback and Indexed8 rendering agree. `v >> 3` inverts it. ClassicUO's `HuesHelper` table (`floor(c*255/31)`) is a different expansion and is not used for pack data, except for gump drawing (see "Gumps").
- An RGBA8 value stored as a `u32` has red in the low byte: `r | g << 8 | b << 16 | a << 24`.

## Layout

```
<pack>/
  manifest.json            pack version, source client, facets, files[{path, size, sha256}], body choices
  manifest.sig             signatures over manifest.json; optional, see "Signature"
  tiledata.bin             tile data: every field, names and the draw flags (TILE); the only tile data file
  hues_raw.bin             hues.mul entries: 16-bit colours, TableStart/End, names (HERW); the RGBA8 hue LUT is built from it
  radarcol.bin             radar colours (RADC)
  multis.bin               multi component lists (MLTI)
  lights.bin               light textures (LGHT)
  tileart.bin              paperdoll appearances from tileart.uop (TART)
  equipconv.bin            Equipconv.def (EQCV)
  layerrules.bin           equipment layering rules (LAYR); optional, see layer-rules.md
  lightclass.bin           light shape classes: surface glow or radial (LCLS); optional
  skills.bin               skills.mul + Skills.idx: a string-list store (SKLS); required since revision 1.2
  skillgrp.bin             skillgrp.mul: group names and per-skill group numbers (SKGR); optional
  multimap.bin             Multimap.rle and facet0*.mul: a record store of their RLE streams (MMAP); optional
  art/
    sprites.bin            SpriteEntry[] (SPRS), index = land id 0..0x3FFF, or 0x4000 + static graphic
    page_NNNN.bin          atlas pages (PPAK)
  tex/
    texmaps.bin            SpriteEntry[] (SPRS), index = texmap id
    page_NNNN.bin          atlas pages (PPAK)
  anim/
    anim.bin               body, direction and frame tables (ANIM)
    palettes.bin           Indexed8 palettes and the palette id of every frame (APAL)
    animdata.bin           animated static art (ANDT)
    page_NNNN.bin          atlas pages (PPAK)
  map/<facet>/
    facet.json             facet size and region grid; for an overlay facet its base and wholly inherited regions
    r_<rx>_<ry>.bin        map region (UORG); an overlay facet has none for its inherited regions
  gumps/
    gumps.bin              gump images, sizes and gump.def aliases: a record store (GUMP)
  text/
    fonts.bin              ASCII fonts: a record store, a record per font (FNTA)
    unifont.bin            unicode fonts: a record store, a record per 256-character page (FNTU)
    cliloc.bin             cliloc, every language: a record store, a record per language (CLIL)
    speech.bin             speech.mul keywords (SPCH)
    stringdict.bin         string_dictionary.uop: a string-list store (STRD); optional
  loose/
    <name>                 hand-edited text and def files, verbatim, lower-case names; optional
  audio/
    sounds.bin             sound effects, raw 22,050 Hz mono 16-bit PCM: a record store (SNDS)
    music.bin              music, the original MP3 bytes and loop flags: a record store (MUSC)
```

`NNNN` is the zero-padded decimal page index (`page_0000.bin`). Page indices are contiguous from 0.

`PackAssets.Open` (`src/MUOC.Assets/PackAssets.cs`) requires `manifest.json` and these files: `tiledata.bin`, `hues_raw.bin`, `radarcol.bin`, `multis.bin`, `lights.bin`, `tileart.bin`, `equipconv.bin`, `art/sprites.bin`, `tex/texmaps.bin`, `anim/anim.bin`, `anim/palettes.bin`, `anim/animdata.bin` and (revision 1.2) `skills.bin`, each with an "incomplete asset pack ... convert the client again with Uo.Converter" error. It rejects a manifest whose `version` is above 1. The gumps, text, audio, skill group, multimap, string dictionary and loose files are optional at open time; see each section for what happens without them.

## FileHeader and versioning

Every binary file starts with a 16-byte `FileHeader`:

| Field | Type | Meaning |
|---|---|---|
| magic | u32 | file type (table below), the ASCII tag read as a little-endian u32 |
| version | u16 | 1 |
| kind | u16 | compression of the rest of the file (see "Compression") |
| reserved | u64 | 0 |

| Magic | File |
|---|---|
| `PPAK` 0x4B415050 | atlas page |
| `SPRS` 0x53525053 | sprite table |
| `UORG` 0x47524F55 | map region |
| `TILE` 0x454C4954 | tiledata.bin |
| `HERW` 0x57524548 | hues_raw.bin |
| `RADC` 0x43444152 | radarcol.bin |
| `MLTI` 0x49544C4D | multis.bin |
| `LGHT` 0x5448474C | lights.bin |
| `TART` 0x54524154 | tileart.bin |
| `EQCV` 0x56435145 | equipconv.bin |
| `LAYR` 0x5259414C | layerrules.bin (optional) |
| `LCLS` 0x534C434C | lightclass.bin (optional) |
| `ANIM` 0x4D494E41 | anim/anim.bin |
| `APAL` 0x4C415041 | anim/palettes.bin |
| `ANDT` 0x54444E41 | anim/animdata.bin |
| `GUMP` 0x504D5547 | gumps/gumps.bin (a record store) |
| `FNTA` 0x41544E46 | text/fonts.bin (a record store) |
| `FNTU` 0x55544E46 | text/unifont.bin (a record store) |
| `CLIL` 0x4C494C43 | text/cliloc.bin (a record store) |
| `SPCH` 0x48435053 | text/speech.bin |
| `SNDS` 0x53444E53 | audio/sounds.bin (a record store) |
| `MUSC` 0x4353554D | audio/music.bin (a record store) |

Retired magics:

- `HUES` 0x53455548 (`hues.bin`, see "Hues"). Readers ignore the file.
- `TLTD` 0x44544C54 (the compact `tiledata.bin` of older packs) and `TLDX` 0x58444C54 (`tiledata_ext.bin`). The tile data reader rejects both with a "convert again" message.

**Reader rule.** A reader accepts `version` 0 and 1 and rejects anything higher (`PackConst.VersionSupported`). Version 0 files come from pre-1.0 packs and have the same layout as their version-1 counterparts, so no reader branches on the version. Version-0 packs lack the game data tables and the single `tiledata.bin`, so they do not load.

`manifest.json`'s `version` is the pack's format version (1).

## Compression (`FileHeader.kind`)

Compression is chosen per file. Readers accept any mix of kinds in one pack, and raw is always valid for any file. A shard may ship a fully raw pack for binary delta patching, since the manifest's sha256 identifies changed files.

The codec is pack data: a file names it through its kind, a record store record through its `codec` field (see "Record stores"). Every reader decodes through one seam, `Uo.Pack.PackCodec` (`src/Uo.Pack/PackCodec.cs`): it maps a kind to a codec (`OfFileKind`), checks a codec (`Check`), bounds a stored size (`MaxStoredBytes`) and hands out an `IPackDecoder` per worker (`Create`) or per thread (`ForThread`). Loaders do not branch on codecs.

| Codec | Value | Meaning |
|---|---|---|
| raw | 0 | the bytes as is |
| Brotli | 1 | retired in revision 1.6; readers refuse it |
| zstd | 2 | one zstd frame (RFC 8878), level 19 in the ship profile, no dictionary, with the content size in the frame header; no content checksum in the ship profile (a frame may carry one, written by `--zstd-checksum`, and zstd then verifies it on decode) |

A zstd frame is decoded in one pass straight into a destination of exactly its decoded size, which the format always knows (the chunk length, or the record's `rawBytes`). Readers cap the frame window at 2^23 (`PackCodec.ZstdMaxWindowLog`); the converter writes windows of at most 2^22, which zstd shrinks to the unit's size. A decoder context is about 80 KiB of native memory and is reused, so a decode allocates nothing.

In every kind, the logical payload is the bytes a raw file has after its `FileHeader`.

- **Kind 0, raw.** The payload follows the header as is.
- **Kind 1, Brotli (retired in 1.6).** The payload was one Brotli stream. Readers refuse it with a "convert again" error.
- **Kind 2, chunked Brotli (retired in 1.6).** Kind 3's layout with Brotli chunks. Readers refuse it with a "convert again" error.
- **Kind 3, chunked zstd.** The payload is split into fixed-size chunks that compress independently, so several workers can decode one file and a reader can decode chunk 0 alone to get the leading headers:

  | Field | Type | Meaning |
  |---|---|---|
  | chunkBytes | u32 | uncompressed chunk size (1 MiB = 1,048,576 in the ship profile); the last chunk may be shorter |
  | logicalBytes | u64 | uncompressed payload size |
  | chunkCount | u32 | `ceil(logicalBytes / chunkBytes)` |
  | compressedSize | u32[chunkCount] | compressed size of each chunk; chunk offsets are prefix sums from the end of this table |
  | chunks | bytes | chunk `i` is an independent zstd frame that decodes to logical bytes `[i*chunkBytes, (i+1)*chunkBytes)` |

  A reader checks that `chunkBytes` is 1..2^30, `logicalBytes` below 2^31 and `chunkCount = ceil(logicalBytes / chunkBytes)` (`ChunkedFile.Check`), and that a chunk's stored size is within the codec's bound before reading it. Decode each chunk straight into the destination buffer at its logical offset. Chunk 0 always contains the `PageHeader` (and for regions the `RegionHeader` and offset table). `Uo.Pack` provides `ChunkedFile.Decode` (single thread, in memory), `ChunkedStream` (sequential) and `ChunkedDecoder` (persistent worker pool, a decoder per worker, used by `AtlasPage.Read(path, span, decoder)`).

Only pages and regions are compressed as whole files; all other files are Kind 0. Pages use 1 MiB chunks; a region is one chunk (`chunkBytes = logicalBytes`), since a region decodes on one worker anyway and one frame compresses better. Record stores (gumps, fonts, cliloc, sounds, music) are Kind 0 files whose records are compressed one by one (see "Record stores"). Which kind pages and regions use is a profile choice (see "Ship profile").

**Older packs.** A client refuses a pack with Brotli content: `PackAssets.Open` reads `art/page_0000.bin`'s kind at startup, and every reader (pages, regions, record stores) refuses kinds 1 and 2 and codec 1, each with the message "... comes from a pack revision older than 1.6, which this client no longer reads. Convert the client again with Uo.Converter." The converter refuses to extend (`--only`) a Brotli pack the same way.

## Atlas pages (`page_NNNN.bin`)

A page is the unit of GPU residency and streaming: the renderer maps logical pages onto layers of a fixed-capacity texture array and evicts least-recently-used pages.

`PageHeader` (16 bytes), the first bytes of the logical payload:

| Field | Type | Meaning |
|---|---|---|
| width, height | u16 | page side in texels (square; a power of two) |
| mipCount | u16 | levels stored, mip0 first |
| format | u16 | `PixelFormat` |
| dataBytes | u32 | size of the mip chain that follows (uncompressed) |
| reserved | u32 | 0 |

The mip chain follows: level 0 (side `s`), level 1 (`s/2`), and so on, back to back. A full chain ends at 64x64 (6 levels for 2048, 5 for 1024).

### Pixel formats

| Value | Name | Use | Texel |
|---|---|---|---|
| 2 | `B5G5R5A1` | art, texmaps | u16 colour; a level of side `s` is `2*s^2` bytes |
| 3 | `Indexed8` | animations | u8 palette index; a level of side `s` is `s^2` bytes |
| 0 | `Rgba8` | experimental, not shipped | 4 bytes per texel |
| 1 | `Bc7` | experimental, not shipped | 16 bytes per 4x4 block |

**B5G5R5A1.** Bits 0-4 B, 5-9 G, 10-14 R, 15 A. This matches `SDL_GPU_TEXTUREFORMAT_B5G5R5A1_UNORM` and the equivalent Vulkan, Metal and D3D12 formats. mip0 is bit-exact to the client data: each visible texel is the source colour with A = 1, and transparent texels are 0. Lower mips are an alpha-aware box filter of the expanded RGBA8 image, each channel rounded back to 5 bits with `(v*31 + 127) / 255`, and A = 1 when the filtered alpha is at least 128. A GPU that cannot sample 16-bit textures gets the page expanded to RGBA8 with the canonical expansion at upload time. This is a runtime fallback, not a pack format.

**Indexed8.** One byte per texel, an index into the palette of the frame that covers the texel (see "palettes.bin"). Index 0 is transparent. Pages are mip0 only (`mipCount` = 1); the shader filters by hand at mip0.

### Packing rules

- Every sprite has a 2-texel gutter on all sides, filled by extruding its edge texels (colours for B5G5R5A1, indices for Indexed8). A bilinear footprint at mip0 never leaves the sprite's cell, so for Indexed8 all four taps use the sprite's own palette.
- Texels outside every cell are 0, except where art was removed or replaced (next section).
- Sprites are trimmed to their visible bounding box; the sprite table records the trim.
- Identical sprites (same trimmed texels, trim and original size) share one rect.
- Cell alignment is 1 texel.

### Fixed places (`--previous`)

A pack made with `--previous <last published pack>` keeps the places of that pack, so that a patcher sees old art as unchanged. Readers need nothing special.

- A sprite or frame with the same content (texels, size, trim; for art also the original size) keeps its page and position, and a frame its palette number. The id does not matter.
- Everything else is new art, also an edited sprite of the same size. New art and texmaps go on the newest page, below its last used row, starting at a frame border (256 rows in the ship profile), then on new pages. New animation frames always start a new page.
- Older pages never change; their files are copied. On the newest page, zstd frames that decode to the same bytes are copied as stored.
- `anim.bin` and `palettes.bin` only grow at the end: the numbers of old frames, direction records and palettes stay.
- So a pack may hold things nothing uses: texels of removed or edited art, frames, direction records and palettes of removed bodies, and even whole pages at the end. Only a conversion without `--previous` packs everything anew.
- The new pack depends on the previous one. The same input and the same previous pack give the same bytes.

## Sprite tables (`art/sprites.bin`, `tex/texmaps.bin`)

`FileHeader`, `count i32`, then `SpriteEntry[count]`. Kind 0 (raw), or Kind 3 (chunked zstd over the count and the entries, any chunk size). The converter writes Kind 0: measured with ChunkFerry on 2026-12-24, updates and first installs download less with a raw table than with one in 4, 8 or 16 KiB chunks, and it loads faster. Readers since 2026-12-24 accept both, older ones misread Kind 3. Other kinds are refused.

`SpriteEntry` (20 bytes):

| Field | Type | Meaning |
|---|---|---|
| page | u16 | page index; 0xFFFF = absent |
| x, y | u16 | top-left of the trimmed sprite in the page (inside the gutter) |
| w, h | u16 | trimmed size |
| trimX, trimY | i16 | offset of the trimmed rect inside the original image |
| origW, origH | u16 | original image size, used for UO draw anchoring |
| flags | u16 | bit 0 land art, bit 1 texmap. Bit 2 is retired (it once copied the tile's `PartialHue` flag, which readers now take from `tiledata.bin`); old packs may set it and readers ignore it |

- The art table has `0x4000 + staticCount` entries: land ids first, then statics at `0x4000 + graphic`. `art.def` and `TexTerr.def` substitutions are already applied.
- An id that exists in the client but is fully transparent is absent and keeps `origW` and `origH`.
- Pixels are stored unhued. Hues are applied in the shader (see "Hues").

## Map

### `map/<facet>/facet.json`

`{ "index", "width", "height", "blocksX", "blocksY", "regionBlocks", "base", "inheritedRegions" }`: facet size in cells and in 8x8-cell blocks, and the region side in blocks (64). Only facets with a map file on disk are converted. The same records appear in the manifest's `facets` array (the client reads the manifest's; the GPU renderer and the converter read `facet.json`, and verify checks that both agree).

`base` and `inheritedRegions` (revision 1.7) are present only on an overlay facet and left out otherwise (`Uo.Pack.FacetInfo`):

- `base`: the index of the facet this one is stored as an overlay on. Absent: the facet is self-contained.
- `inheritedRegions`: `[[rx, ry], ...]`, sorted by rx, then ry, no repeats, each inside the facet's region grid: the regions whose every block is the base facet's. They have no region file.

### Facet overlays (revision 1.7)

Trammel (facet 1) is Felucca (facet 0) with some blocks changed: on a stock 7.0.x install 92.3% of its 8x8 blocks are identical and 14 of its 112 regions have no differing block. The converter stores such a facet as an overlay: a block is stored in the overlay only when it differs from the base facet's same block, and a region with no differing block has no file at all. `map/1` shrinks from about 20 MB to 2.6 MB.

Base rules (`Uo.Pack.FacetOverlay.Validate`): the base facet is in the pack, is not the overlay itself, has no `base` of its own (no chains), and has the same `width`, `height`, `blocksX`, `blocksY` and `regionBlocks`. `inheritedRegions` is sorted and in range, and only an overlay has one. The client (`MapLoader.Load`) and the GPU renderer (`PackSet`) refuse a pack that breaks a rule with a "convert the pack again" error when it opens; the GPU renderer also refuses an overlay facet with a region that has neither its own file nor an `inheritedRegions` entry.

Reading an overlay facet's region (rx, ry):

- Listed in `inheritedRegions`: the base facet's region (rx, ry), as it is. The client caches and prefetches it under the base facet's key, so a session that visits both facets holds it once.
- Not listed: the overlay's own `r_<rx>_<ry>.bin` must exist. A missing file is a corrupt pack (an error), never an empty region. Its block offsets are read as below and composed with the base's region (rx, ry).

Every reader composes the same way (`FacetOverlay.ComposeInto` on logical region bytes for the client's `MapLoader` and the GPU renderer's `Region`, `FacetRegions` for the converter and tests): the result is a self-contained logical region with the overlay's header, byte-identical to the region a self-contained conversion of the facet writes. Render placement guards hash the composed block, so they stay valid. Placements stay per facet.

The converter chooses each facet's base: `1=0` when facets 0 and 1 both convert and have the same size, else none; `--facet-base 1=0[,a=b]` sets the pairs and `--facet-base none` writes every facet self-contained. Base facets are written first. A block is inherited only when its land cells and statics are byte-identical to the base's block (both empty counts as identical). Whole blocks are the unit: a block that differs in land only still stores its statics.

### Regions (`r_<rx>_<ry>.bin`)

A region holds up to 64x64 blocks (512x512 cells). Edge regions are smaller.

Logical payload:

1. `RegionHeader` (12 bytes): facet, rx, ry, blocksW, blocksH, reserved (all u16).
2. `u32 blockOffset[blocksW*blocksH]`, row-major (`by*blocksW + bx`). Each is a byte offset from the start of the logical file, including the 16-byte FileHeader; 0 = empty block. In an overlay facet's region (revision 1.7) `0xFFFFFFFF` (`FacetOverlay.InheritOffset`) means "the base facet's same block"; 0 still means empty, so an overlay can blank a base block. A self-contained facet never holds `0xFFFFFFFF`.
3. Block records:
   - `LandCell[64]`, row-major `y*8 + x`: tileId u16 (`& 0x3FFF` applied), z i8, pad u8;
   - staticCount u16, pad u16;
   - `StaticCell[staticCount]`: graphic u16, x u8, y u8 (0..7), z i8, pad u8, hue u16.

An overlay region file has the same layout and header as any other; its header's `facet` is the overlay's index.

Statics with graphic 0 or 0xFFFF, or x or y above 7, are dropped (as ClassicUO's `Chunk.Load` does). For Kind 3, the simplest reader rebuilds the logical file (header plus decoded payload) and parses it as Kind 0 (`RegionFile.Parse`, `RegionFile.Decompress`).

The data is semantic: the renderer bakes per-chunk instance buffers on worker threads, and walkability and collision stay available for client-side prediction. An UltimaLive update replaces one block record in memory and re-bakes that chunk. A wholly inherited region of an overlay facet is the base facet's cache entry, shared by both facets, so a block replace for an overlay facet must copy the region first and key the copy under the overlay facet; writing into the shared entry would change the base facet too.

## Tile data

### `tiledata.bin`

The pack's only tile data file. `FileHeader` (magic `TILE`, Kind 0), `landCount i32`, `staticCount i32`, `nameBytes i32`, `LandTileInfo[landCount]`, `StaticTileInfo[staticCount]`, then `nameBytes` of UTF-8 name table (`TileDataFile`, `src/Uo.Pack/PackTables.cs`).

**Standardized counts.** Every pack has exactly `landCount` = 0x4000 and `staticCount` = 0x10000, whatever the source install (`PackConst.LandTileCount`, `PackConst.StaticTileCount`). A pre-7.0.9 install has only 0x4000 statics; the converter pads the rest with empty entries (no name, no flags, every field 0), and their `packFlags` come from the same rules as a modern install's empty entries. Any u16 graphic a server sends therefore indexes inside the table, and the client needs no bounds check per site. A source with more entries than the format holds is refused, not truncated. The writer and the reader both require the exact counts.

`LandTileInfo` (20 bytes): flags u64, nameOffset u32, nameLength u16, texId u16, packFlags u16, pad u16.

`StaticTileInfo` (32 bytes):

| Field | Type | Meaning |
|---|---|---|
| flags | u64 | `TileFlag` |
| count | i32 | quantity (ClassicUO `StaticTiles.Count`) |
| nameOffset, nameLength | u32, u16 | name in the name table |
| animId | u16 | animation body for wearables and animated items |
| hue | u16 | |
| lightIndex | u16 | light id for light sources (see `lights.bin`) |
| weight | u8 | |
| layer | u8 | equipment layer |
| height | u8 | |
| pad | u8 | |
| packFlags | u16 | draw flags (`TilePackFlags`, below) |
| pad2 | u16 | |

- Flags keep UO's `TileFlag` bit values (64-bit; the 32-bit flags of pre-7.0.9.0 clients are widened). Values are after `art.def` substitution.
- A name is the UTF-8 encoding of ClassicUO's string: the 20-byte field decoded as UTF-8 with leading and trailing NULs trimmed. Length 0 = empty name. Duplicate names share bytes in the table.
- **Untrusted input.** `TileDataFile.Read` checks the magic, the version and Kind 0; `landCount` = 0x4000 and `staticCount` = 0x10000 exactly; `nameBytes` in 0..5,242,880 (`MaxNameTableBytes`, every entry with a longest name); the file size equal to what the counts give (before allocating); and every name reference inside the table and at most 64 bytes long (`MaxNameBytes`). The references are checked before the name table is allocated. The converter refuses to write a longer name.
- **Names are decoded once per distinct (offset, length)** (`TileDataFile.DecodeNames`): entries that share a reference share the string. With the caps, decoded names stay small even for a hostile file.
- **The renderer's compact arrays** (`LandTileData`: flags u64, texId u16, packFlags u16; `StaticTileData`: flags u64, height u8, layer u8, packFlags u16; 12 bytes each) are built at load by `TileDataFile.Compact`. They are not stored.

### NoDraw flags (`TilePackFlags`, in `packFlags`)

ClassicUO used to hide some tiles in code rather than with tiledata flags. The converter (`tools/Uo.Converter/TileRules.cs`, the only code that knows these rules) evaluates that code once and stores the result. Clients and the renderer read only the flags (`Uo.Pack.TileDraw`), so a shard admin hides or shows a tile by editing its flag, with no code change.

| Bit | Name | Meaning |
|---|---|---|
| 0 | `NoDraw` | Never drawn: land, or a static, item, multi component or effect graphic. |
| 1 | `NoDrawUnlessGargoyle` | Static graphic hidden unless the player is a gargoyle. |
| 2 | `NameNoDraw` | Informational: the name starts with `nodraw` (case-insensitive). Nothing reads it; for statics the converter folds it into `NoDraw`. |
| 3 | `NoDrawAsMulti` | A multi item whose display graphic (the multi's first component) is this static is not drawn. |

What the converter writes (`TileRules.Land`, `TileRules.Static`):

- **Land:** `NoDraw` for ids 0, 1 and 2.
- **Statics**, in this order:
  1. 0x0001, 0x21BC, 0xA1FE..0xA201: `NoDraw`.
  2. 0x9E4C, 0x9E64, 0x9E65, 0x9E7D: `NoDraw` only with `Background` or `Surface`.
  3. 0x63D3 and 0x2198..0x21A4: `NoDraw`.
  4. 0x0F65 (easel) on a source client older than 6.0.14.4: no `NoDraw`, whatever its other flags.
  5. A name starting with `nodraw`: `NoDraw`.
  6. `NoDiagonal` (0x02000000): `NoDraw`, or `NoDrawUnlessGargoyle` when the tile also has `Animation`.
- **Multi items:** `NoDrawAsMulti` for statics 0, 1 and 2.

At runtime the season swap stays in code (the flag is read for the swapped graphic), and so does the gargoyle exception: `TileDraw.Static(flags, playerIsGargoyle)`. There is no fallback for packs without the flags: a pack without a `TILE` `tiledata.bin` is rejected.

The easel's visibility is whatever the pack says. The converter applies the 6.0.14.4 rule once, with the source client's version, and the client never consults its version setting for it. To change it, edit the `NoDraw` bit in `packFlags` of static 0x0F65 and rebuild or patch the pack.

## Hues

`hues_raw.bin` is the pack's only hue file. The renderer's RGBA8 LUT is built from it at load.

### `hues_raw.bin`

`FileHeader`, `count i32`, `HueEntry[count]`. `HueEntry` (88 bytes) is byte-identical to ClassicUO's `HuesBlock`: colours u16[32], tableStart u16, tableEnd u16, name u8[20] (raw bytes, NUL-padded). Entry `i` is hue `i + 1`. The file serves CPU font and gump hueing and is the source of the renderer's LUT. The 4-byte group headers of hues.mul are unused by ClassicUO and dropped. The converter writes `groups * 8` entries.

Readers treat the file as untrusted: `count` must be 0..65536 (`HueRawFile.MaxEntries`; hue ids are u16) and the entries must fit in the file.

### The RGBA8 LUT (built at load, not stored)

`count * 32` RGBA8 `u32`. Row `i` is hue `i + 1` (UO hue 0 = unhued), column `s` is shade 0..31. Texel `(i, s)` is the canonical expansion of entry `i`'s colour `s`: `e(r) | e(g) << 8 | e(b) << 16 | 0xFF << 24`, bit 15 ignored. `Uo.Pack.HueLut.Build` is the one implementation; the client (`HuesLoader`) and the poc renderer both call it.

Shader hueing follows ClassicUO: the shade index is the texel's 5-bit red channel. A partial-hue sprite hues only exactly gray texels (`r5 == g5 == b5`, compared as 5-bit integers, no tolerance).

**Retired: `hues.bin`** (magic `HUES`; `count i32`, then the LUT). Older packs stored the LUT as a file. Readers ignore it and the converter no longer writes it (a run of the `hues` stage deletes a stale copy from its output).

### `radarcol.bin`

`FileHeader`, `count i32`, `u16 colour[count]`: radarcol.mul as is. Index = land id (0..0x3FFF) or `0x4000 +` static graphic, as `HuesLoader` indexes it. Used by the minimap and world map.

## Animations (`anim/`)

Mobiles, equipment and corpses. Frames are resolved at conversion time exactly as ClassicUO draws them, so the client needs no anim .def parsing for frame lookup.

### `anim.bin`

`FileHeader`, `bodyCount i32`, `dirCount i32`, `frameCount i32`, then `AnimBodyEntry[bodyCount]` (index = body id), `AnimDirEntry[dirCount]`, `AnimFrameEntry[frameCount]`. Reader: `AnimTableFile.Read`; `AnimTableFile.Frames(..., body, action, dir)` looks up one direction.

`AnimBodyEntry` (24 bytes):

| Field | Type | Meaning |
|---|---|---|
| firstDir | u32 | record of (action 0, dir 0); record (a, d) is at `firstDir + a*8 + d` |
| actionCount | u16 | 0 = no frames of its own; actions at or above `actionCount` have none |
| type | u8 | ClassicUO `AnimationGroupsType`: 0 monster, 1 sea monster, 2 animal, 3 human, 4 equipment (5 is defined as unknown) |
| source | u8 | bit 7 = `AnimationFrame<n+1>.uop`, else `anim<n+1>.mul` (n = low 7 bits); 0xFF = none |
| flags | u32 | mobtypes.txt flags (ClassicUO `AnimationFlags`); bit 31 = listed in mobtypes; bit 30 (`MountAbsoluteFlag`, 0x40000000) is pack-only, see `mountShift` |
| sourceBody | u16 | body id inside the source file (the Bodyconv.def target), else the body |
| aliasBody, aliasHue | u16, u16 | Body.def replacement, already chained (0xFFFF = none): draw aliasBody's entry, type and flags with aliasHue |
| corpseBody, corpseHue | u16, u16 | Corpse.def replacement for corpses (0xFFFF = none) |
| mountHeight | i8 | Bodyconv.def mounted height offset of this entry's own conversion (informational) |
| mountShift | i8 | rider seat for this body as a mount. Without the absolute flag: a shift added to the client's per-item Mounts table offset (0 in a default pack). With bit 30 of `flags` set: the rider offset itself, for every item |

`AnimDirEntry` (8 bytes): firstFrame u32, frameCount u16 (empty frames included; 0 = no animation), storedDir u8, flags u8 (bit 0 = mirrored). There are 8 records per action, one per UO direction 0..7 (N, NE, E, SE, S, SW, W, NW). The client stores 5 directions: directions 3..7 are stored 0..4, and directions 2, 1, 0 reuse stored 1, 2, 3 mirrored (ClassicUO `GetAnimDirection`; `AnimConst.MapDirection`). Mirrored records point at the same frames.

`AnimFrameEntry` (24 bytes): a `SpriteEntry` (page, rect, trim; origW and origH = the frame's size; page 0xFFFF = empty frame), then centerX i16, centerY i16.

**Anchoring** (ClassicUO `MobileView`): from the mobile's tile screen position (x, y), with z applied as for statics, the anchor is `ax = x + 22`, `ay = y + 22 - 3`.

- Unmirrored: the frame's top-left is `(ax - centerX, ay - (origH + centerY))`; the trimmed rect is at `+ (trimX, trimY)`.
- Mirrored: the frame's left is `ax - (origW - centerX)`; draw the trimmed rect flipped horizontally at x offset `origW - trimX - w`, same y.

**Resolution done by the converter** (as ClassicUO's `AnimationsLoader.GetIndices` and `Animations.GetAnimationFrames`):

- Bodies are scanned up to the larger of the minimum body count and the highest id in mobtypes.txt and Bodyconv/Body/Corpse.def (`AnimConvert.BodyCount`).
- mobtypes.txt gives type and flags; flag 0x10000 means frames come from `AnimationFrame*.uop`.
- AnimationSequence.uop group replacement is applied: UOP action `a` holds what ClassicUO draws for `a`. The renderer must not remap UOP actions.
- **Bodyconv.def is applied per the import choices** (`bodies.json`, see [bodies.md](bodies.md)): the pack holds exactly one resolved body set, and the client does no body remapping at run time. The manifest's `bodies` record holds the choices (policy, preset, flags, remodels, extras, bodies.json SHA-256); `--verify-only` rebuilds the plan from it.
- A converted MUL body's actions can follow the converted target's AnimationSequence.uop entry (`bodies.json` `sequences: "target"`).
- **Extras** (`bodies.json` `extras`): a new, unused body id whose entry copies another variant's frames, with the type and mobtypes flags of the body that variant belongs to.
- Body.def and Corpse.def stay as aliases (single hop for the client: the converter stores the final target) and apply only to plain anim.mul bodies.
- Frame counts: MUL directions carry their own; for UOP, a group's frames split into `round(n / 5)` per direction (minimum 10 for equipment), with gaps filled by empty frames.
- Equipment uses the item's animId (tiledata) as the body. ClassicUO draws it only when that body's type is equipment or human, checked at runtime.

Frames are packed body, action, direction, frame, so one body's frames share few pages. A pack made with `--previous` can also hold frames and direction records that no body uses (see "Fixed places").

### `palettes.bin`

`FileHeader`, `paletteCount i32`, `frameCount i32`, `u32 framePalette[frameCount]` (palette id per `AnimFrameEntry`; `0xFFFFFFFF` = empty frame), then `u16 palettes[paletteCount * 256]` as B5G5R5A1.

- Entry 0 of every palette is 0 (transparent). The rest are the source palette's distinct visible colours that some frame drawn with it uses, in order of first appearance, with A = 1.
- Frames with identical texels share one rect and one palette. The table is small enough (about 18.5 MiB for a stock 7.0.x client) to keep resident as one storage buffer.
- **Untrusted input** (`AnimPaletteFile.ReadLayout`): `paletteCount` in 0..65,536 (`MaxPalettes`, 32 MiB of palette data), `frameCount` in 0..2^24 (`MaxFrames`), the frame table plus palette data inside the file, and every frame's palette id below `paletteCount` or `0xFFFFFFFF`. The client also refuses a `palettes.bin` whose frame count differs from `anim.bin`'s.

**Indexed8 rendering.**

- The CPU writes the frame's palette id into the instance when it fills the instance from the `AnimFrameEntry`.
- The shader computes `t = uv*S - 0.5`, `i = floor(t)`, `f = frac(t)`, does 4 index loads and 4 palette loads, and treats index 0 as transparent.
- Hue applies per tap, after the palette lookup and before blending: the partial-hue gray test is on the tap's 5-bit integers, and the shade index is `r5`.
- Then blend the visible taps (`rgb = sum(w_i * rgb_i) / sum(w_i)`, `a = sum(w_i)`), alpha-test at 0.5 and apply light.

### `animdata.bin`

`FileHeader`, `count i32`, `AnimDataEntry[count]` sorted by graphic. `AnimDataEntry` (70 bytes): graphic u16, frameCount u8, frameInterval u8, frameStart u8, unknown u8, frames i8[64] (graphic offsets: frame `k` draws `graphic + frames[k]`).

Only graphics whose animdata.mul record has `frameCount > 0` are listed. ClassicUO's `AnimatedStaticsManager` animates every static that has the `Animation` tile flag and a record: it cycles `frames[0..frameCount)` and advances one frame every `frameInterval * 2 * ITEM_EFFECT_ANIMATION_DELAY` ms (`2 * ITEM_EFFECT_ANIMATION_DELAY` when `frameInterval` is 0). `frameStart` and `unknown` are stored but unused.

## Game data tables

### `multis.bin`

`FileHeader`, `multiCount i32`, `componentCount i32`, `MultiEntry[multiCount]` (index = multi id), `MultiComponent[componentCount]`.

- `MultiEntry` (8 bytes): firstComponent u32, componentCount u32 (0 = no such multi).
- `MultiComponent` (10 bytes): graphic u16, x i16, y i16, z i16, flags u16 (bit 0 = visible).
- Source and semantics mirror `MultiLoader.GetMultis`. On UOP installations the source is `MultiCollection.uop`, and a component is visible when its flags are 0 or 0x100; otherwise multi.idx/mul, where any non-zero flags means visible. `multiCount` is the highest present id + 1.

### `lights.bin`

`FileHeader`, `count i32`, `dataBytes i32`, `LightEntry[count]` (index = light id, the tiledata `lightIndex`), then `dataBytes` of texels.

- `LightEntry` (8 bytes): offset u32 (into the texel block), width u16, height u16 (0x0 = no such light).
- Texels are light.mul bytes, one per texel, row-major. Values 0..31 are intensities; values above 31 are negative lights.
- ClassicUO folds them to `i = ~v & 31` and draws gray `i << 3` with alpha 0xFF, or transparent when `i = 0` (`LightFile.ToRgba8`).
- Lights are uploaded once as individual textures, not through the atlas.

### `tileart.bin`

`FileHeader`, `count i32`, `TileArtAppearance[count]` sorted by (graphic, body). `TileArtAppearance` (8 bytes): graphic u16 (item), body u16 (mobile body), appearance u32.

This is the only part of tileart.uop ClassicUO uses: `PaperDollInteractable` asks `TileArtInfo.TryGetAppearance(body)` and, if the gump `MALE_GUMP_OFFSET + appearance` exists, draws it as the paperdoll gump. Only items whose tileart record has more than one appearance subtype are listed, with subtype 0's map.

### `equipconv.bin`

`FileHeader`, `count i32`, `EquipConvEntry[count]` sorted by (body, graphic), unique. `EquipConvEntry` (10 bytes): body u16, graphic u16 (item animId), newGraphic u16, gump u16, color u16.

The rows are Equipconv.def as ClassicUO resolves it in `ProcessEquipConvDef` (clients 3.0.0 and later only):

- gump 0 means `graphic`, and gump 0xFFFF or -1 means `newGraphic`;
- rows with gump above 0xFFFF are dropped;
- later rows replace earlier ones.

At runtime, an equipped item on body `body` with animId `graphic` is drawn as `newGraphic`, and the paperdoll uses `gump`.

### `layerrules.bin` (optional)

ClassicUO's hard-coded equipment layering (the draw order, the cloak move by facing, the covering rules and the gargoyle remaps) as data: magic `LAYR`, a `LayerRulesHeader` of six i32 counts, then body groups, base draw-order tables, rules, conditions and ranges. The converter writes it from `Uo.Pack.LayerRulesDefault.Create()`, or from a JSON file given with `--layer-rules` (stage `layers`, no install data), and a client whose pack has no such file uses the same `Create()`. The client reads it while the `ecs_layer_rules` setting is on (the default). The full layout, the evaluation rules, the setting and the checker are in [layer-rules.md](layer-rules.md).

### `lightclass.bin` (optional)

`FileHeader` (magic `LCLS`, Kind 0), `count i32` (at most 256), then `u8 class[count]`, index = light id (the tiledata light id, the same index as `lights.bin`). Classes: 0 unlisted, 1 radial, 2 surface (`Uo.Pack.LightClass`, reader and writer `Uo.Pack.LightClassFile`, `src/Uo.Pack/LightClasses.cs`). The reader checks the magic, version, Kind 0, the count, the file length and every class value.

- A **surface** glow is light thrown onto a surface: a lit window's beam on the floor, a window pane's own glow. With the client switch `light_alpha_fade` on, it is drawn at its emitter's drawn alpha (circle of transparency, roof fade), so a hidden wall leaves no glow.
- A **radial** glow surrounds its source (lamps, torches, wall torches, sconces, candles, braziers, fireplaces, ovens, moongates). It keeps full light whatever happens to its emitter's sprite.
- An **unlisted** shape (not in the table, or a pack without the file) is decided by the emitter: a surface glow when its tiledata has the Wall or Window flag, else radial.

Stage `lightclass` of `tools/Uo.Converter` writes the file. It reads nothing from the install. By default it writes `LightClassFile.Seed()`, the classes of the standard `light.mul` shapes 0..55 (surface: 3, 4, 22..28, 37..42, 44..46; radial: every other standard shape, including 0, whose tiledata users are sconces, fire columns and runes; 43 and 56..255 unlisted). A shard with its own light shapes gives `--light-classes <file.json>`; `--export-light-classes <file.json>` writes the seed as a starting point. The JSON is `{ "lightClasses": 1, "surface": [ids], "radial": [ids] }`; unknown keys, ids outside 0..255 and an id in both lists are refused. The verify step compares the file with the run's JSON, or with the seed, and prints `EXACT` or fails with `MISMATCH`; a pack without the file passes (it is optional).

A client whose pack has no `lightclass.bin` loads it as before; every shape is then unlisted. There is no built-in table in the client: the seed lives only in the converter's output.

## Skills, skill groups, multimap, string dictionary

The last binary files the client read from the UO folder. `skills.bin` is required: every supported install, from 4.0.11c on, has skills.mul and Skills.idx, so the converter fails without them and the client refuses a pack without `skills.bin`. The others are optional: the converter writes one only when the install has the source file (a stale copy from an earlier run is removed), and a client whose pack lacks it behaves as it did without the file. Reader and writer: `src/Uo.Pack/MiscData.cs`.

A **string-list store** is a record store (below) with exactly one slot, whose record is: count u32, blobBytes u32, `StringListRecord[count]` (8 bytes: value u32, end u32), then the UTF-8 blob; entry `i`'s text is `blob[end[i-1] .. end[i])`. The reader caps it at 2^20 entries and 64 MiB of text and requires `8 + 8*count + blobBytes` to equal the record's raw size, with ends that never decrease or pass the blob.

| File | Magic | Content |
|---|---|---|
| `skills.bin` | `SKLS` | String-list store, record raw. One entry per skill in the client's order (Skills.idx entries with a positive length, in index order); value bit 0 = the skill has a use button. Required (revision 1.2). |
| `skillgrp.bin` | `SKGR` | Not a store: `FileHeader`, nameCount u32, assignmentCount u32, blobBytes u32, u32 nameEnd[nameCount], i32 assignment[assignmentCount], UTF-8 blob. The names are skillgrp.mul's groups 1..count−1 (ASCII or, after a −1 marker, UTF-16 in the file); the assignments are the file's trailing i32 group numbers, unchecked. The client builds the groups from them as it built them from the file: group 0 is its own "Miscellaneous", a number past the last group skips the entry, a negative one makes it use its built-in groups. A skillgrp.mul the client could not read (count 0 or negative, a name or number past the end of the file) gets no table, so the client uses the built-in groups as before. |
| `multimap.bin` | `MMAP` | Record store, 1..256 slots. Slot 0 is Multimap.rle; slot 1 + n is the n-th facet0*.mul file in ordinal path order (the order the client indexed them, so a missing facet02.mul shifts the later ones). Records are the files' bytes, raw up to 16 KiB, else zstd, at most 64 MiB decoded each (`MiscConst.MaxMultiMapRecordBytes`; the stock facet01.mul is 12 MB): the converter refuses a larger file, and the client refuses a record that declares more before allocating. The client decodes a record when the server asks for a map (packets 0x90/0xF5) and keeps nothing; a facet image needs slot 0, as before. |
| `text/stringdict.bin` | `STRD` | String-list store, record zstd. string_dictionary.uop's strings in index order, value 0. Absent for installs without the file (pre-UOP). |

## Loose text files (`loose/`)

Text and def files shards edit by hand are copied byte for byte into `loose/` under lower-case names: `prof.txt`, `citytext.enu`, `stitchin.def`, `anim1.def`, `anim2.def`, `walls.txt`, `floors.txt`, `doors.txt`, `misc.txt`, `stairs.txt`, `teleprts.txt`, `roof.txt`, `suppinfo.txt` (`MiscConst.LooseFiles`; the source is found case-insensitively, files_override applied, at most 16 MiB). A file the install lacks is not in the pack. The client finds them through one lookup, `UOFileManager.GetLooseFilePath`: a `files_override` entry wins; else, when the pack has a `loose/` folder, the pack's copy (absent means the file is absent); a pack without `loose/` (converted before it existed) reads the loose-file folder as before. The client parses them with the same code as before, so a shard can edit the pack copy directly; the manifest hash then no longer matches until the manifest is rewritten (and, for a signed pack, signed again). With the client setting `loose_files` off, `files_override` and the loose-file folder are not read, and only the pack's copy is used.

## Record stores

Content that the client reads one item at a time, and that the GPU does not sample from pack pages, goes into a record store: one Kind 0 file per content type, read by offset through one file handle kept open. Gumps, ASCII fonts, unicode fonts, cliloc, sound effects, music, the multimap and the string lists use it, each with its own magic, slot argument and record meta. Reader and writer: `Uo.Pack.RecordStore`, `RecordStoreWriter` (`src/Uo.Pack/RecordStore.cs`).

| Part | Layout |
|---|---|
| `FileHeader` | magic = the content type, version 1, kind 0 |
| `StoreHeader` (16 bytes) | slotCount u32, recordCount u32, flags u32 (type-specific), reserved u32 |
| `StoreSlot[slotCount]` (8 bytes each) | record u32 (record index + 1; 0 = no such id), arg u16 (type-specific), reserved u16 |
| `StoreRecord[recordCount]` (24 bytes each) | offset u64 (from the start of the file), storedBytes u32, rawBytes u32, codec u16, meta0, meta1, meta2 u16 (type-specific) |
| payloads | back to back, each decodable on its own |

- Slot `i` is id `i`. Several ids may share one record (aliases, identical content).
- Codec 0: the payload as is (`storedBytes = rawBytes`). Codec 2: one zstd frame that decodes to `rawBytes` bytes. Codec 1 (Brotli) is retired: a store with such a record is refused with the convert-again message. Readers reject other codecs. A writer keeps a record raw when zstd does not make it smaller (`RecordStoreWriter.EncodeOrRaw`).
- A reader reads the header, the slot table and the record table once. Because a shard ships the pack, the reader treats it as untrusted (`RecordStore.Open`):
  - before allocating the tables it checks that they fit in the file (`slotCount` at most 2^24, `recordCount` at most `slotCount`, the tables end at or before the file's end);
  - every slot points into the record table;
  - every payload lies in the payload area: `payloadStart <= offset <= fileLength` and `storedBytes <= fileLength - offset` (no wrap-around);
  - codec 0 has `storedBytes = rawBytes`; codecs other than 0 and 2 are rejected (codec 1 with the convert-again message).

  A failure rejects the whole file. A content type whose slot count is fixed passes its bounds to `Open`, which checks them before allocating the tables. The content type then checks its own meta. A record is one positional read plus its decode, from any thread, into the caller's buffer.
- There is no whole-file compression and there are no per-record files: a store is read by offset, and a record decodes alone.

## Gumps (`gumps/gumps.bin`)

A record store with magic `GUMP` holding every gump id the client's `GumpsLoader` resolves, with `gump.def` and loose `Gumps/*.gump` files already applied. The client reads gumps only from here (`GumpsLoader`); a pack without this file is refused (convert again). There is no MUL/UOP fallback.

- **`StoreHeader.flags`** bit 0: converted from `gumpartLegacyMUL.uop` (ClassicUO's `UseUOPGumps`; the status gump's layout depends on it).
- **Slots:** `slotCount` = highest present id + 1. `arg` = the gump.def alias hue (0 = none).
- **Records:** `meta0` = width, `meta1` = height, `meta2` = payload layout. The record table is the size table: the width and height of any gump are known without decoding it.
- **Payload layouts** (`Uo.Pack.GumpCodec`), both lossless 16-bit:
  - 0, texels: `width*height` B5G5R5A1 `u16`, row-major. Texel 0 = transparent, else bit 15 set and bits 0-14 the source colour. Used for large images.
  - 1, run-length rows: `u32 rowStart[height]` (in 4-byte units from the start of this table), then `(u16 texel, u16 run)` pairs. Row `y`'s runs end where row `y+1`'s start (the last row's at the end of the payload); texels no run reaches are transparent. This is the client's own entry layout, re-encoded canonically (a run per change of texel, no trailing transparent run). Used for small images.
  - Any (layout, codec) pair is valid for a reader. Ship profile: an image whose run-length payload is at most 64 KiB (`--gump-small n`, default 65,536) is stored as layout 1, every other image as layout 0, both with codec 2 (zstd 19), or codec 0 where zstd does not shrink the record. `--raw-gumps` stores every image as layout 1, codec 0.
- **Lossless:** the stored texel is the source value's colour bits plus bit 15 = visible. ClassicUO's decode ignores bit 15, so every image the client draws is reproduced exactly. Hueing needs the exact 5-bit gray texels, which a lossy format would not keep.
- **Drawing a gump** (ClassicUO `GumpsLoader.GetGump`): each visible texel `v` becomes RGBA8 with ClassicUO's 5-to-8-bit table (`HuesHelper.Color16To32`, not the canonical expansion: gumps go through the CPU and the batcher's RGBA8 atlas, and parity is with the MUL path) and alpha 255. With a slot hue `h`, `1 <= h < hue count`, first `v = hues[h - 1].colors[(v >> 10) & 31]`, and the texel stays visible only if that is not 0.
- **Converter resolution:** ids whose index entries are identical (gump.def copies the entry and sets a hue; UOP and MUL may alias too) share one record, and so do ids with identical decoded images. An id with a loose `Gumps/<id>.gump` file gets its own record from that file, with no hue; a broken file falls back to the archive entry with its hue. The client does not read loose gump files; re-run the converter (`--only gumps`) after changing them.

**Record checks at load** (`GumpsLoader.CheckRecord`): width and height 1..4096; layout 0 with `rawBytes = width*height*2` exactly; layout 1 with `rawBytes` a multiple of 4, at least the row table (`4*height`) and at most `4*height + 4*width*height`; any other layout is invalid; a compressed record no larger than its codec's bound for `rawBytes` (`PackCodec.MaxStoredBytes`). A record that fails, or whose payload later fails to decode, is invalid for the session: its ids are absent, the error is logged once per record, and nothing retries it.

**Client use** (`GumpsLoader`):

- Sizes and existence need no decode: `TryGetSize`, `Exists` and `PixelCount` read the record table.
- A first `GetGump` decodes one record into a pooled buffer and uploads it. Decodes are thread-safe, so windows built from many gumps decode them on workers in one batch (`Gump.Prefetch`).
- The picker mask is built from the decoded RGBA image at upload, so click-through on transparent texels is unchanged.

## Text: fonts, cliloc, speech (`text/`)

ASCII fonts (fonts.mul), unicode fonts (unifont*.mul), cliloc in every language the client folder has (Cliloc.*), and speech.mul's keyword table. The client reads each only from here (`FontsLoader`, `ClilocLoader`, `SpeechesLoader`); a pack without one of these files is refused (convert again). There is no MUL fallback.

The converter produces each file through a frozen copy of the client's loader, so the pack holds what the client resolved, quirks included: a unicode glyph whose width or height is not positive is no glyph, an ASCII glyph past the end of fonts.mul has no texel array, unifont1 is unifont when unifont1.mul is missing, a cliloc text stops at its first NUL. A unicode glyph whose data runs past the end of its file gets no glyph and is listed by the converter. The folder's `Clilocs.txt` becomes the overrides record.

### `text/fonts.bin`: ASCII fonts

A record store with magic `FNTA` (0x41544E46).

- **Slots:** one per font; `slotCount` is the client's font count (10 for a stock client), 1..256.
- **Records** (`Uo.Pack.AsciiFontCodec`): `meta0` = 224. Raw payload: `AsciiGlyphHeader[224]` (4 bytes: width u8, height u8, flags u8, pad u8; flag bit 0 = the glyph has a texel array), then for each glyph with bit 0, `width*height` u16 texels (fonts.mul's colours as stored), glyph after glyph. The header table is the size table. Glyph `i` is character `i + 32`; the client maps 0..31 to glyph 0.
- **Client:** a font's 224 glyphs are read and decoded on the font's first use (one positional read).

### `text/unifont.bin`: unicode fonts

A record store with magic `FNTU` (0x55544E46).

- **`StoreHeader.flags`:** bit `i` = unicode font `i` exists, after the client's own rule that font 1 is font 0 when unifont1.mul is missing.
- **Slots:** exactly `20 * 256`: slot `font*256 + page` holds characters `page*256 .. page*256 + 255` of the font. A page without glyphs has no record. Identical pages share one record.
- **Records** (`Uo.Pack.UnicodePageCodec`): `meta0` = font, `meta1` = page, `meta2` = glyphs in the page. Raw payload: `UnicodeGlyphHeader[256]` (8 bytes: offsetX, offsetY, width, height as i8, then dataOffset u32), then the glyphs' rows back to back. A glyph's rows are `height` rows of `(width - 1) / 8 + 1` bytes, 1 bit per pixel, most significant bit first: unifont's own layout. `dataOffset` is from the end of the header table; `0xFFFFFFFF` = no glyph, with every other field 0. A present glyph has width and height above 0.
- The header table is the first 2 KiB of the raw payload and gives every glyph's offsets and size.
- **Client:** glyphs are held per font and per page, and a page is read on first use of any of its characters.

### `text/cliloc.bin`: cliloc

A record store with magic `CLIL` (0x4C494C43): one record per language, and at most one record of the shard's own strings (overrides).

- **Record meta:** `meta2` low byte = the record's kind: 0 = a language, 1 = overrides. Other `meta2` bits are invalid; bit 8 was a retired block-compressed layout and a store with a record that sets it is rejected as unsupported. A language record holds its code in `meta0` and `meta1`: up to 4 lowercase ASCII letters or digits, one per byte, NUL-padded (`ClilocTable.PackLanguage`), from the file extension (`Cliloc.deu` gives `deu`). An overrides record has `meta0 = meta1 = 0`.
- **Slots:** one per record, in the order converted: the languages (enu first), then the overrides record when there is one.
- **Resolution** (`ClilocStore.Resolve`, shared by the client and the converter's verification): the slots are walked in order; a record no slot reaches is ignored. The store is unusable as a whole (the Cliloc.* files serve) when a record is reached by two slots, a `meta2` kind or bit is unknown, a language record has no valid code, a language code appears twice, an overrides record has a code, or there are two overrides records.
- **Records** (`Uo.Pack.ClilocTable`), one language file alone, with later duplicates resolved as the client resolves them (the last wins). Payload:

  | Part | Layout |
  |---|---|
  | header | count u32, blobBytes u32 |
  | ids | i32[count], strictly ascending (binary search) |
  | ends | u32[count]; string `i` is `blob[ends[i-1] .. ends[i])` (from 0 for `i` = 0) |
  | blob | UTF-8, the strings back to back in id order |

  A string is the UTF-8 encoding of the client's decoded text (cut at the first NUL, invalid bytes as U+FFFD). Ship profile: codec 0 (`--cliloc-compress` stores the whole record as one zstd frame).
- **Overrides record:** the converter folds the client folder's `Clilocs.txt`, or the file named by `--cliloc-overrides`, into a flat record of its own (`--no-cliloc-overrides` leaves it out), parsed by `ClilocOverrides.Parse`, the same rules the client uses for the loose file: one "number text" per line, a tab or the first run of spaces between them, blank lines and `#` lines skipped, a later line wins.
- **Lookups:** the client reads the language's record and, for any other language, enu's, plus the overrides record. A lookup tries, in order: a loose `Clilocs.txt` in the client folder, the pack's overrides record, the language, then enu.
- **Converter discovery** (`ClilocDiscovery.Find`): files whose name starts with `Cliloc.` in any case; the extension (1-4 ASCII letters or digits) is the language code. Exports and backups beside them are told apart by content, not by name: a cliloc file is BWT-compressed (byte 3 = 0x8E) or a raw table whose records add up exactly to the file's end. `--cliloc-skip a,b` drops more by extension. No language left, no enu, or two files for one code (names differing only in case) fail the conversion.

### `text/speech.bin`: speech keywords

Not a record store (the client uses the whole table): `FileHeader` with magic `SPCH` (0x48435053), count u32, blobBytes u32, `SpeechRecord[count]` (8 bytes: id u16, pad u16, end u32), then the UTF-8 blob; entry `i`'s text is `blob[end[i-1] .. end[i])`. The entries are speech.mul's with a non-empty text, in file order.

### Untrusted input (text)

- A store's extents and codecs are checked by `RecordStore.Open`. A font store that fails stops the load; a cliloc or speech file that fails is not used (logged as an error), and nothing replaces it.
- **Font store topology** (`TextConst.OpenAsciiStore`, `OpenUnicodeStore`): unifont.bin has exactly 5,120 slots; fonts.bin has 1..256. Anything else rejects the file as a whole.
- **Fonts:** an ASCII record must add up exactly (header table plus the texels it declares, flags only bit 0, pad 0) and a glyph without texels must be 0x0; its raw size is at most `224*4 + 224*255*255*2`. A unicode page payload is at most `2048 + 256*16*127` bytes, every glyph's rows must lie inside the payload, and absent glyphs are all zero. A record that fails, or whose read or decode fails, is absent for the session (logged once). Unicode glyph offsets may be anything an sbyte holds; the renderer clips every raster write.
- **Cliloc:** a record's raw size is at most 256 MiB and adds up exactly (`8 + 8*count + blobBytes`), with strictly ascending ids and string ends that never decrease or pass the blob. A language record that fails serves nothing (a reload keeps the strings it had); an overrides record that fails is ignored (logged) and the languages still serve.
- **Speech:** at most 2^20 entries and 64 MiB of text, and the sizes must add up to the file's exact length before anything is allocated; the ends must not decrease or pass the blob. Otherwise the file is not used and the keyword table is empty.

## Audio (`audio/`)

Sound effects and music. The client reads audio only from here: `sound.mul`, `soundidx.mul`, `soundLegacyMUL.uop`, `Sound.def`, `Music/Digital/Config.txt` (or `Music/Config.txt`) and the Music MP3 files are the converter's input, and the client does not open them. A pack without `audio/sounds.bin` plays only loose `Sounds/<id>.wav` files, and one without `audio/music.bin` plays no music.

Both stores put the audio first in the payload and the item's name after it (`meta2` bytes, UTF-8), so the audio starts at the payload's first byte. Slot counts are 1..0xFFFF (`AudioConst.MaxIds`), so ids are 0..0xFFFE. Payloads need no alignment.

### `audio/sounds.bin`: sound effects

A record store with magic `SNDS` (0x53444E53).

- **`StoreHeader.flags`** bit 0: converted from `soundLegacyMUL.uop` (else `sound.mul` + `soundidx.mul`). Informational.
- **Slots:** `slotCount` = highest present id + 1. `arg` = 0 and `reserved` = 0; readers leave out a slot with either set. Ids that share an archive entry (`Sound.def` aliases) share one record.
- **Records:** codec 0 only, so playing needs no decode. `meta0` = sample rate, must be 22,050; `meta1` = channels, must be 1; `meta2` = name length, 0..40. Payload: `rawBytes - meta2` bytes of 16-bit signed little-endian PCM, a non-zero even length (whole samples), then the name. The name is the archive entry's 40-byte name field up to its first NUL (for example `sword1.wav`), or a loose file's name without the extension.
- **Converter resolution** (`tools/Uo.Converter/AudioImport.cs`):
  - the archive the client picked: the UOP on UOP installations when it exists, else the MUL pair;
  - `Sound.def` applied as the client applied it: an id that already has data is skipped, each group entry with data replaces it (the last one wins), and `-1` clears it;
  - then the client folder's loose `Sounds/<id>.wav` files over it, through `AudioConst.ReadWaveFile`: at most `MaxWaveFileBytes` (64 MiB + 1 MiB) checked before the read, chunk sizes compared by subtraction, 22,050 Hz mono 16-bit, and a non-empty even data chunk. A loose file that fails any of these falls back to the archive entry and is listed as a warning;
  - an archive entry of 40 bytes or less has no PCM and is absent;
  - an entry whose PCM is not a whole number of 16-bit samples is absent and listed as a warning.
- **Client:** on the first play of an id, two positional reads: the PCM into an array of exactly its length, and the name. The name must not share the PCM's array, because the audio backend checks the whole array's length against the block alignment.
- **Loose `Sounds/<id>.wav` files still win at runtime** (unless the client setting `loose_files` is off), so a shard can try a sound without rebuilding the pack. The converter folds the same files into the pack, so a shipped pack needs none.

### `audio/music.bin`: music

A record store with magic `MUSC` (0x4353554D).

- **`StoreHeader.flags`** bit 0: the client folder had no `Config.txt`, so ClassicUO's built-in table was used. Informational.
- **Slots:** one per music id of the table (`slotCount` = highest id + 1). `arg` bit 0 = the id loops (`Config.txt`'s `loop`); other bits must be 0, and `reserved` must be 0 (readers leave out the slot otherwise). The loop flag belongs to the id, not the file: ids naming one file share its record.
- **Records:** codec 0 only. `meta0` = audio format, 1 = MP3 (the only one a 1.x reader accepts); `meta1` = 0; `meta2` = name length, 0..255. Payload: the MP3 file's bytes exactly, ID3, Xing/Info and LAME frames included, then the file name (for example `Britain1.mp3`). The decoder skips the encoder delay and trims the padding from those frames, so loops are gapless.
- **Converter resolution:**
  - the table the client read: `Music/Digital/Config.txt` for 4.0.11c and later, `Music/Config.txt` before, else the built-in table;
  - each line is `id name[,loop]`: space, comma or tab separated, 2 or 3 fields, and a later line for an id wins;
  - the name resolves to a file as `GetTrueFileName` did (the first `*.mp3` under `Music/` matching `^name.mp3`, ignoring case), played from `Music/Digital/` when that folder exists, else from `Music/`;
  - an id whose file is missing, or whose bytes `Mp3Validator` refuses, is absent (and listed as a warning).
- **Client:** the slot gives the loop flag and the record. On play, the music worker opens a positional stream over the record's MP3 bytes (`RecordStore.OpenRawStream`), and `Mp3Validator` checks them before the decoder opens them.

### Untrusted input (audio)

- `RecordStore.Open` checks the extents and codecs, and `AudioConst.OpenSoundStore` / `OpenMusicStore` limit the slot count to 1..0xFFFF before anything is allocated.
- **Overlap:** the client and the verify step reject a store whose payloads overlap (`AudioConst.CheckNoOverlap`). Ids share content through slots, never through records pointing into each other's bytes. The check sorts the records by offset and keeps the furthest end of all earlier non-empty payloads.
- A store that fails is not used. The failure is logged as an error, and there is no MUL fallback.
- **Records, checked at load** (`AudioConst.CheckSoundRecord`, `CheckMusicRecord`):
  - sounds: codec 0, 22,050 Hz, 1 channel, a name of at most 40 bytes, 2 bytes to 64 MiB of PCM in whole 16-bit samples;
  - music: codec 0, format 1, `meta1` 0, a name of at most 255 bytes, 1 byte to 32 MiB of MP3 (`Mp3Validator.MaxBytes`).
  A record or slot that fails is absent for the session (logged once), and the others still play.
- **Which fields readers check:**

  | field | sounds | music |
  |---|---|---|
  | `StoreHeader.slotCount` | rejected outside 1..0xFFFF (whole store) | same |
  | `StoreHeader.recordCount`, record extents, codec, `storedBytes = rawBytes` | rejected (whole store), as for every record store | same |
  | `StoreHeader.flags`, `StoreHeader.reserved` | ignored | ignored |
  | `StoreSlot.record` | must point into the record table (whole store) | same |
  | `StoreSlot.arg` | must be 0, else the slot is absent | only bit 0 (loop) may be set, else the slot is absent |
  | `StoreSlot.reserved` | must be 0, else the slot is absent | must be 0, else the slot is absent |
  | `StoreRecord.meta0/1/2` and sizes | rate 22,050, 1 channel, name at most 40, PCM 2 B..64 MiB and even, else the record is absent | format 1, `meta1` 0, name at most 255, MP3 1 B..32 MiB, else the record is absent |
  | payload overlap | rejected (whole store) | rejected (whole store) |

  The ignored header fields are left for informational flags a later converter may add. Anything that changes how a payload is read goes in a checked field (a new codec, `meta0` format or slot bit), which a current reader then refuses.
- **Loose WAVs** are untrusted too (`AudioConst.ReadWaveFile`, shared by the client and the converter): the file size is checked before the read, every chunk size is compared by subtraction, and a bad file is logged and skipped, never thrown.
- **MP3 bytes** are untrusted too. `Mp3Validator` (size, ID3v2 tag, a chain of valid Layer III frame headers) runs on every play before the decoder.

## Manifest (`manifest.json`)

camelCase JSON, read case-insensitively (`Uo.Pack.Manifest`):

```json
{
  "version": 1,
  "sourcePath": "",
  "sourceClientVersion": "7.0.103.0",
  "facets": [ { "index": 0, "width": 7168, "height": 4096, "blocksX": 896, "blocksY": 512, "regionBlocks": 64 },
              { "index": 1, "width": 7168, "height": 4096, "blocksX": 896, "blocksY": 512, "regionBlocks": 64,
                "base": 0, "inheritedRegions": [ [0, 5], [0, 6] ] } ],
  "files": [ { "path": "art/page_0000.bin", "size": 123, "sha256": "..." } ],
  "bodies": { "policy": 1, "preset": "aos", "forceOldAnimations": false, "additions": "standins", "sequences": "none", "remodels": [], "extras": [], "source": "default", "sha256": "" }
}
```

`files` lists every file except the root's manifest and signature, writers' temp files, `desktop.ini`, `Thumbs.db` and `.DS_Store` (see "Which files count"), with paths relative to the pack root using `/`, sorted ordinally. The sha256 is lowercase hex of the file as stored, so it changes when a file is re-encoded to another kind. A patcher compares hashes to fetch only changed files. `bodies` records the body import choices that `anim/` was built with (see [bodies.md](bodies.md)); it is `null` in packs from before them, and a run that does not rebuild `anim/` keeps the old record.

`created` (a UTC time) is written only when the converter gets `--created`; older packs always have it. Nothing reads it.

New asset conversions leave `sourcePath` empty. It is a legacy informational field, never a loading or content-binding input; local install/authoring paths must not be published. Older manifests can still be read. Metadata-only stages preserve unrelated manifest fields, so audit an older source manifest before publishing a derived pack.

New body-choice records use hash-only provenance: `bodies.source` is `"sha256"` for an explicit authoring file and `bodies.sha256` is its SHA-256; built-in choices use `"default"` and an empty hash. The choices themselves remain in the record for animation verification and content rebinding. Authoring paths and file names are not published. Reading older body records remains supported; recording them again replaces their old path provenance with the portable marker.

## Signature (`manifest.sig`, optional)

Signing is optional. A pack without `manifest.sig` is a normal pack. There is no central key. A shard that wants signed packs uses its own key. Making keys and signing are in [signed-packs.md](signed-packs.md), "Signed packs". The code is `Uo.Pack.PackSignature`.

`manifest.sig` lies in the pack's root, beside `manifest.json`. No manifest lists it. A patcher or download that builds the folder from the manifest's list must carry `manifest.sig` by itself.

It covers `manifest.json`, byte for byte. The manifest holds the size and SHA-256 of every listed file, so a signature and a file check together cover the pack.

**Signed message** (50 bytes):

| Offset | Bytes | Content |
|---|---|---|
| 0 | 18 | the ASCII text `UOPACK-MANIFEST-1` and one line feed (0x0A) |
| 18 | 32 | SHA-256 of the bytes of `manifest.json` |

The signature is ECDSA on the curve P-256 with SHA-256 over this message. It is 64 bytes: `r` and then `s`, 32 bytes each (IEEE P1363).

**Public key:** the 91-byte DER `SubjectPublicKeyInfo` of a P-256 key with an uncompressed point. It is 27 fixed bytes and then `X` and `Y`. Any other encoding is refused.

```
30 59 30 13 06 07 2A 86 48 CE 3D 02 01 06 08 2A 86 48 CE 3D 03 01 07 03 42 00 04   X[32] Y[32]
```

**Fingerprint:** `p256:` and the SHA-256 of those 91 bytes in lower-case hex (69 characters). Comparisons ignore case.

**The file** is JSON in UTF-8:

```json
{
  "version": 1,
  "signatures": [
    {
      "algorithm": "ecdsa-p256-sha256",
      "key": "<fingerprint>",
      "publicKey": "<base64 of the 91 bytes>",
      "signature": "<base64 of the 64 bytes>"
    }
  ]
}
```

The converter writes it indented, with the fields in this order and no byte order mark. The line ends are the converter's system's. A `+` in base64 is written as `\u002B`, which any JSON reader decodes. The converter writes one or two entries. ECDSA uses a random number, so two signatures of the same manifest differ. Signing again with the same keys keeps the old bytes when they still fit.

**Reading.** The file is at most 8,192 bytes with at most 4 entries. A larger file, another `version`, more entries, a property given twice or bad JSON makes it damaged. An entry of another `algorithm` is skipped. The public key in an entry counts only when its own fingerprint is one the reader trusts. The result does not depend on the order of the entries. It is the first that applies:

| Result | When |
|---|---|
| valid | at least one good signature by a trusted key |
| wrong | a trusted key is named or held by an entry that does not verify, or whose `key` and `publicKey` disagree |
| damaged | an entry names no algorithm, cannot be read, or has a `key` and `publicKey` that disagree with neither one trusted |
| unknown key | the signatures are by keys that are not trusted |
| unsigned | no entry of a known algorithm (the caller treats a missing file the same) |

### Which files count

The manifest writer and the file check (`PackFileCheck`) both skip these (`PackOutputFiles.IsNoPartOfAPack`):

- `manifest.json` and `manifest.sig` in the root. The same names in a subfolder count.
- A writer's temp files: a name that starts with `.` and ends with `.replacing.tmp`.
- `desktop.ini`, `Thumbs.db` and `.DS_Store`, anywhere.

Every other file in the folder counts, hidden files too. A file that is listed and missing, has another size or hash, or cannot be read is a problem. A file that is not listed is a problem too, because several pack files are optional and used as soon as they exist. Links are followed. A folder that cannot be listed, lies more than 16 levels deep or leads back into itself is a problem.

### When a conversion removes the signature

The converter deletes `manifest.sig` before it changes the first file of a pack, so a run that stops half way leaves no signature. This holds for a full conversion, an `--only` run and the render metadata stages, with or without `--sign-key`. A run that is refused before it changes anything keeps the signature. With `--sign-key` the pack is signed again at the end, if the run passed. A signing command also removes the signature when the folder holds a copy of one of its key or password files.

## Ship profile

`dotnet run -c Release --project tools/Uo.Converter -- --out <pack dir>` with no format flags writes exactly this (`--out` is required; there is no default output folder):

| Content | Pages | Compression |
|---|---|---|
| Art, texmaps | B5G5R5A1, 2048x2048, full mip chain (6 levels) | Kind 3 (chunked zstd 19), 1 MiB chunks |
| Animations | Indexed8, 1024x1024, mip0 only, plus `palettes.bin` | Kind 3 (chunked zstd 19), 1 MiB chunks |
| Map regions | n/a | Kind 3 (zstd 19), one chunk per region |
| Gumps | record store | Kind 0 file; every image zstd 19 (small ones as run-length rows, larger ones as texels), raw where zstd does not shrink it |
| Fonts | record stores | Kind 0 files; ASCII fonts and unicode pages up to 16 KiB raw uncompressed, larger ones zstd 19 |
| Cliloc | record store | Kind 0 file; language records uncompressed |
| Sounds, music | record stores | Kind 0 files; records uncompressed (raw PCM; the original MP3 bytes) |
| Multimap, string dictionary | record stores | Kind 0 files; records over 16 KiB zstd 19; skills raw |
| Loose files | n/a | verbatim copies |
| Everything else | n/a | Kind 0 |

- No install-time unpacking is required. A patcher may rewrite any file to Kind 0, since raw is always valid.
- Compression and page flags: `--raw-pages`, `--compress-pages` (the default, chunked), `--chunk-bytes n`, `--raw-regions`, `--page-size n`, `--anim-page-size n`, `--raw-gumps`, `--gump-small n`, `--raw-text`, `--text-small n`, `--cliloc-compress`, `--zstd-level n` (default 19; other levels are for size and time comparisons, any level is valid for a reader), `--zstd-checksum` (appends zstd's 4-byte content checksum to every frame; off in the ship profile; readers verify it when present). Experimental page formats (`--format rgba8|bc7`, `--anim-format page`) exist for measurement and are not part of the format.
- Stages: `--only art,tex,hues,tiledata,data,layers,lightclass,gumps,fonts,cliloc,speech,sounds,music,skills,multimap,stringdict,loose,maps,anims` (into an existing pack), `--no-maps`, `--no-anims`, `--no-gumps`, `--no-fonts`, `--no-cliloc`, `--no-speech`, `--no-sounds`, `--no-music`, `--verify-only`. `hues` writes `hues_raw.bin` and `radarcol.bin` (and deletes a stale `hues.bin`); `tiledata` writes `tiledata.bin` (and deletes a stale `tiledata_ext.bin`); `data` writes multis, lights, tileart and equipconv; `layers` writes `layerrules.bin`; `lightclass` writes `lightclass.bin`; `fonts` writes `text/fonts.bin` and `text/unifont.bin`; `sounds` and `music` write the audio stores; `skills` writes `skills.bin` and `skillgrp.bin`; `multimap`, `stringdict` and `loose` write the files of their names; `animdata.bin` belongs to `anims`.
- **Outputs are replaced, never written in place.** Every pack file the converter writes goes to a temp file in the same folder (`.<name>.<guid>.replacing.tmp`), which is then moved over the target (`Uo.Pack.ReplacingFile`). Replacing the directory entry breaks a hard link instead of writing through it, so a test pack built by hard-linking a published pack's files and then converting `--only <stages>` leaves the published files untouched. A failed write deletes its temp file and leaves the target as it was; the manifest skips leftover temp files.
- **Published packs are refused as output.** The converter and the pack tools refuse an output folder that is, lies under, or contains a published-packs root (`Uo.Pack.PublishedPacks`). Roots are a built-in default root, the `UO_PACKS_ROOTS` environment variable (`;`-separated), every `--packs-root <dir>` argument, and any ancestor folder holding a `CURRENT` file that names one of its subfolders. Paths are compared in canonical form (symlinks, junctions and drive aliases collapse to one path). When the relationship cannot be established, the write is refused. `--verify-only` only reads, so it may verify a published pack.
- **No recursive deletes.** A full conversion deletes only the files the previous output's `manifest.json` lists (plus crashed-writer temp files beside them and the manifest itself); a non-empty `--out` without a manifest is refused. `--only anims` deletes the `*.bin` files directly in `anim/`. Converting a facet deletes the `r_*.bin` files directly in its `map/<f>/` (so none survives as a region an overlay would inherit).
- **`--verify-only --only hues`** (and a full verify) fails a pack without `hues_raw.bin`. Likewise `--only sounds` and `--only music` (and a full verify, unless converted with `--no-sounds` or `--no-music`) fail a pack without the matching audio store: the client has no other source.

**Verification.** Every conversion ends with a verify step that reads the pack back with the `Uo.Pack` readers and compares against ClassicUO's own loaders:

- **Sampled:** sprites are bit-exact including gutters; Indexed8 frames are bit-exact after the palette lookup.
- **Every record and field, exact:** tiledata (all fields and names, and the draw flags against the converter's rules and a copy of the old client code), hues (raw entries, and the LUT built from them), radarcol, animdata, multis, lights, tileart, equipconv, and `layerrules.bin` against the built-in default.
- **Every gump slot**, exact: present or not, width and height, and the RGBA8 image with the alias hue.
- **Audio, exact:** every sound id and music id (present or not, the bytes, the name and the loop flag); payloads must not overlap.
- **Text, exact:** every ASCII glyph of every font, every unicode glyph of the 20 font slots, every (language, id) cliloc string, and every speech entry.
- **Skills, skill groups, multimap, string dictionary, loose files, exact:** every skill (name, action flag, order) against the frozen SkillsLoader; skillgrp.bin's names and numbers against a frozen copy of the client's skillgrp.mul reads; every multimap slot's bytes against the file the frozen MultiMapLoader opened; every string against the frozen StringDictionaryLoader; every loose file byte for byte. Each also checks that the pack lacks the file when the install does.

## Reference sizes (stock 7.0.x client, ship profile)

Approximate, from one stock install; they vary with the install.

| Content | On disk |
|---|---|
| Art (31 pages + sprites.bin) | about 62 MiB (331 MiB as raw pages) |
| Texmaps (4 pages) | about 15 MiB |
| Animations (about 2,630 pages + tables) | about 645 MiB (2.6 GiB as raw pages) |
| Maps (6 facets, 297 regions; 283 files with Trammel as an overlay, revision 1.7) | about 33 MiB (about 50 MiB before 1.7) |
| `tiledata.bin` | about 2.4 MiB |
| `hues_raw.bin`, `radarcol.bin` | about 0.3 MiB and 0.2 MiB |
| Gumps | about 37 MiB |
| Text | about 23 MiB (eight cliloc languages) |
| Audio | about 160 MiB sounds, about 104 MiB music |
| Multimap (rle + 6 facet images) | about 8.2 MiB (30 MiB as files) |
| Skills, skill groups, string dictionary, loose files | about 1 KiB, 0.3 KiB, 0.35 MiB, 0.35 MiB |

Decode cost per unit on one worker (desktop CPU, zstd 19, pinned, busy machine; the 2026-11-19 evaluation measured Brotli at 2.4 to 3.6 times these): a 1 MiB art chunk about 0.6 to 0.8 ms (a whole art page of 11 chunks about 4 ms on one thread, less with several workers), a 512 KB anim chunk about 0.3 ms, a region about 1 ms, a 274 KB gump record about 0.24 ms, a small (7 KB) gump record about 11 us.

## Optional group and placement metadata

`render/groups.bin` and `render/placements_<facet>.bin` use the frozen RMDT framing with family schemas 1, strides 12 and 32 respectively. They store explicit templates and sparse original-placement bindings with canonical block guards. See [render-groups.md](render-groups.md) for the full layouts, signature recipes, caps, dependency admission and runtime invalidation contract.

## Not in the pack (stay on MUL/UOP)

| Content | ClassicUO loader | Notes |
|---|---|---|
| animinfo.mul, sitting tables | `AnimationsLoader` and client tables | runtime fallbacks for mounts and missing groups |
| Loose `Sounds/<id>.wav`, `Clilocs.txt` | `SoundsLoader`, `ClilocLoader` | read from the loose-file folder at load when present (see below) |

`Clilocs.txt` (a shard's own cliloc strings) is folded into the pack's overrides record at conversion; a loose `Clilocs.txt` in the client folder is still read at load and wins over the packed record, so a shard can ship an edit without a new pack. With the client setting `loose_files` off, neither it nor loose `Sounds/<id>.wav` files are read.

Picking needs CPU-side alpha. The client decodes pack pages on the CPU (B5G5R5A1 bit 15; Indexed8 index other than 0), and gump records likewise (the picker mask is built from the decoded image at upload). Mask sidecars are not part of the format.

Experimental, not shipped: the `Rgba8` and `Bc7` page formats.
## Static and season render metadata

`render/statics.bin` (family 3) and `render/seasons.bin` (family 6) are optional raw RMDT tables using the existing schema-1 framing, policy 1, dependency descriptors and file caps. The enclosing pack and the item schema do not change. Unknown schemas, invalid dependencies or malformed rows refuse the complete family; absence selects existing runtime fallback.

The client admits these families independently once per `PackAssets` owner. Capability and inventory uniqueness, length, both binary hashes, source-set hash, descriptor dependencies and the complete family codec must agree. Rejection logs a family reason and exposes complete fallback without disabling a valid sibling family. An admitted empty family is present. With the default-off `render_metadata` setting enabled, present families suppress loose classification, season and emitter-color customizations; absent/rejected families retain compatibility fallback. File changes beneath an open owner are ignored.

`StaticRenderFacts` combines drawn canonical fallback, original authored fields, then drawn authored fields. A clear masks inherited authored intent and selects drawn canonical fallback. World/effect contexts are independent. Placement keys pass through unchanged; placement field patches are a family of their own ([render-placement-patches.md](render-placement-patches.md)), and replacements retain original placement/group identity. Runtime remap, visibility, CoT and emitter-availability inputs are derived by shared consumers and never written to the pack. `MUOC_STATIC_METADATA_CHECK=1` compares consumed facts and emitter application with compatibility answers in developer builds.

Fallback objects retain the legacy CoT capability computed at creation. An admitted seasonal replacement can query its current drawn tile capability without rewriting that cache. Compatibility classification/tree membership stays in the drawn canonical runtime fallback. Static seeds emit neither these fields nor negative-membership closure rows for seasonal replacement targets; they retain field/chair/light defaults and all actual user class/tree overrides. Original authored conditional fields inherit unless a drawn field overrides or clears them; a clear selects drawn canonical fallback. Regenerate default static tables to remove the old compatibility fields; existing immutable packs are not rewritten and runtime resolution does not infer seed provenance from field values. The wire schemas and strides are unchanged.

Static schema 1 has stride 52. Keys sort by `(graphic, context)`; context is world=0 or effect=1. All numbers are little endian. Row offsets:

| Offset | Payload |
|---|---|
| 0 | u16 graphic, u8 context, u8 reserved=0 |
| 4 | u32 presence, u32 clear mask |
| 12 | u8 classification, tree policy, field class, facing |
| 16 | u8 CoT override, bool light enabled, u8 light shape, u8 light class |
| 20 | u16 light color, bool isHue, u8 reserved=0 |
| 24 | i16 light point X/Y, i16 light extent min/max Z |
| 32 | i8 chair directions 1..4, i8 Y/mirror Y, bool drawBack, u8 reserved=0 |
| 40 | u16 field replacement graphic/hue |
| 44 | u64 reserved=0 |

Presence/clear bits: classification=1, tree=2, field=4, chair=8, lightEnabled=16, lightShape=32, lightColor=64, lightClass=128, lightPoint=256, lightExtent=512, facing=1024, cot=2048, fieldReplacement=4096. Masks must be disjoint; unknown bits fail. Absent and cleared payloads must be zero. Clear survives compilation to mask earlier original-art intent during original/drawn overlay. Explicit zero/false/none remains present. Contexts never inherit from each other. At most 131,072 unique keys exist.

Classification is a bitmask: cave=1, vegetation=2, rock=4, passableVegetation=8. `vegetation` is unconditional authored intent; `passableVegetation` contributes vegetation only when canonical drawn tiledata IsImpassable is false. Both may combine with other classification bits; unconditional vegetation still applies when both vegetation bits are present. No tiledata flag is copied into the table. Tree policy: none=0, hatched=1, plain=2, impassableHatched=3, impassablePlain=4. Field class: none=0, fire=1, paralyze=2, energy=3, poison=4, stone=5. Facing: none=0, X=1, Y=2, both=3. CoT override: default=0, eligible=1, exempt=2. Light class reuses Unlisted=0, Radial=1, Surface=2. Chair directions are -1..7. Light extent min must not exceed max. Unknown enum values fail. This schema-1 classification extension leaves row stride, field masks and existing values unchanged; readers that do not recognize bit 8 reject the complete family.

Static schema 2 is additive, with stride 80 and the same family 3, framing, policy, keys, dependencies, caps and presence/clear rules. The complete schema-1 prefix (offsets 0..51) retains its layout and meaning, including the eight reserved zero bytes at 44..51. Schema 1 admits only its original mask 8191. Schema 2 adds these independent presence/clear bits and payloads:

| Field / bit | Offset | Encoding |
| --- | ---: | --- |
| EffectOrigin / 8192 | 52 | i16 X, i16 Y |
| EffectPivot / 16384 | 56 | i16 X, i16 Y |
| ContactAlignment / 32768 | 60 | i16 X, i16 Y |
| CotExtent / 65536 | 64 | i16 minZ, i16 maxZ |
| RoofRole / 131072 | 68 | u8: none=0, roofComponent=1, cutoffCover=2 |
| ShadowCaster / 262144 | 69 | u8: default=0, never=1, classicSilhouette=2 |
| PhaseEligible / 1048576 | 70 | bool, exactly 0 or 1 |
| Reserved | 71 | u8 zero |
| ShadowOrigin / 524288 | 72 | i16 X, i16 Y |
| Reserved | 76 | u32 zero |

Schema-2 allowed mask is 2097151; unknown bits/enums, overlapping value/clear bits, nonzero unused payloads, reversed intervals, reserved data and any array section refuse the whole family. `RenderStaticFile.Stride` remains 52; `Schema2Stride` is 80. `Decode` dispatches only the exact (schema 1, stride 52) and (schema 2, stride 80) pairs before shared framing validation. `Read` and `Load` admit both. The writer emits schema 1 when every row uses only old fields/clear bits, preserving old-only files byte-for-byte; any new value or clear bit selects schema 2 for every row. Existing static/season resolver signatures and season schema are unchanged. Static schema 2 adds no Clips-family data or placement keys.

Season schema 2 has the same stride and differs only in the last four bytes: u16 alternate replacement, bool alternate visible, u8 reserved=0, with the presence bits alternate replacement=4 and alternate visible=8. The alternate fields are the art for a server that sets character list flag 0x10000 (the "New Legacy" season art). They do not depend on the client's `render_metadata` switch. The writer uses schema 2 only when a row has an alternate field, so a table without them is the same file as before. A client from before schema 2 refuses the family and uses its built-in season table.

Season schema 1 has stride 12: u16 original graphic, u8 kind (land=0/static=1), u8 season (0..4), u8 presence (replacement=1/visible=2), bool visible, u16 replacement, u32 reserved=0. Keys sort by `(kind, season, original graphic)`. Land keys and replacements are at most 0x3FFF; static IDs are u16. An explicitly present replacement of zero selects graphic zero. Absent payload is zero. Neither table has an array section. Booleans must be 0 or 1. Both readers validate sorted/unique keys, values, unused bytes and dependencies before admitting rows.

The converter writes only merged authoritative facts, with canonical semantic JSON source hashes (UTF-8, two-space indentation, LF plus final LF). Binary inventory and capability hashes use the existing manifest contracts. There are no new light shape class rows, tiledata copies, GPU remap/NoCot arrays or emitter-availability tables.

## Pose and shared profile metadata

`render/poses.bin` and `render/profiles.bin` use the common 96-byte RMDT header and the family-local schemas listed above. They are admitted together through `RenderPoseFile.Read`/`Load` and client `PackPoseMetadata`. `Load` returns the singleton `RenderPoses.Empty` and one reason on malformed, unsupported or stale data; an absent pose file is normal fallback. Shared live/corpse drawing, picking, preparation and visual action selection consume admitted facts behind default-off `render_metadata`.

Pose row stride is 96 bytes, little-endian. Offsets: 0 u16 resolved drawn body; 2 u16 converted action; 4 u8 world direction; 5 u8 pose (live=0, corpse=1, seated=2); 6 u8 selector presence (action=1, direction=2, frame interval=4, mirrored reuse=8); 7 u8 reuse target direction; 8 u16 first frame ordinal; 10 u16 reserved zero; 12 u32 exclusive end frame ordinal; 16 u32 value-presence mask; 20 u32 clear mask; 24 seven pairs of i32 anchor coordinates; 80 three u32 profile references; 92 u32 invisible (0/1). Absent selectors/payload and reserved bytes are zero. No pose array payload. Rows sort by body, pose, specificity, action, direction, first ordinal; overlapping equal-specificity selectors are refused. An action selector precedes direction; an interval requires direction. End may be 65536. Body 65535 is reserved.

Presence bits in anchor order: ground=1, riderSeat=2, launchMain=4, launchOff=8, contact=16, light=32, shadowOrigin=64, sliceProfile=128, footprintProfile=256, landmarkProfile=512, invisible=1024. Clear and value bits cannot overlap. Clear masks inherited metadata and selects canonical fallback. References replace complete lists; no slice concatenation. Resolved facts also carry per-field mirrored-reuse bits (runtime value only).

Profile row stride is 16 bytes: u32 stable local ID, u32 array-relative offset, u32 byte length, u32 reserved zero. IDs ascend, start above zero, and are unique. Payloads are contiguous and consume the exact array EOF: u32 slice count, u32 footprint vertex count, u32 landmark count, u32 name byte count, ASCII stable name (1..128 bytes), slices (six i32 each: left, top, right, bottom, depthOffset100, heightZ), footprint points (two i32 each), then landmark points (two i32 each). Names contain ASCII letters/digits or `-_.`, and are unique. Converter IDs follow ordinal name ordering starting at 1. Geometry is stored only here; pose rows contain references.

Limits: common 64 MiB/file and 1,048,576 rows; 512 slices, 32 footprint vertices, 32 seated landmarks/profile. Coordinates and depth/height values are bounded to +/-1,048,576. Footprints have zero or 3..32 strictly convex, non-collinear vertices; self-intersections are refused. Landmark Y strictly increases. A visible authored slice profile partitions the complete untrimmed rectangle exactly, with no gaps, overlap or out-of-frame coverage; empty slices require an explicitly invisible resolved pose. Dimensions are validated against the bound source, never stored as a duplicate in metadata.

Pose dependencies include exactly one BodyContent entry per referenced resolved body (ID=drawn body), plus Profiles ID=0 containing SHA-256 of the complete profiles RMDT file. Profile tables have no dependencies. The body-content recipe is `CUO-resolved-pose-content-v1`: a 7-bit-encoded UTF-8 byte length (28, one byte), the 28 ASCII domain bytes, u16 body, i32 logical-frame count; ordered action/direction/ordinal entries each contain u16 action, u8 world direction, u16 ordinal, u8 mirrored flag, i32 untrimmed width/height, i16 centerX/centerY, and row-major little-endian RGBA u32 pixels reconstructed into the untrimmed frame. Transparent RGB normalizes to zero. Pose kind is excluded because the same canonical art may serve live/corpse/seated facts. The recipe includes logical sequences and pixel content; it excludes page numbers, atlas rects, trim representation, packed frame indices and local paths. Lossy pixel changes require revalidation. Aliases/corpse selection must resolve before key construction.

Decode each logical frame with its global frame's `palettes.bin` palette, even when another frame shares the same atlas cell. Palette index 0 is transparent. B5G5R5A1 texels and palette colors use canonical bit replication (`c << 3 | c >> 2`), including the stored alpha bit. RGBA8 bytes and decoded BC7 pixels retain their actual channel values. `PackPixels` shares these decode rules with the CPU client sprite/palette path; page-preview reconstruction is not a binding source. Equivalent decoded pixels preserve a signature across encodings. Signatures previously produced with page-preview palettes or legacy floor expansion must be rebound to the corrected final pack pixels; the recipe and binary schema are unchanged.

Converter partial stages preflight and stage both tables before replacing either and replace the manifest last. Preserved tables bound to a different Profiles/0 digest cause refusal; they must be rebuilt in a compatible dependency set. An interrupted replacement pair is refused by its dependency hash and must be verified/rebuilt. Published packs remain immutable.

### Runtime admission of pose/profile v1

`PackRenderPoseSource.FromPack` implements the frozen `IRenderPoseSource` contract using native mip/palette decoding and the same canonical direction/frame/palette selection and mirror policy as the live mobile reader. A nonstandard logical directory that disagrees with what that reader draws refuses an offline-reviewed binding through the unchanged body digest. Client startup admits the complete pose/profile pair after descriptor/inventory hashes and content dependencies validate. The decoded signature source is temporary startup state, not a new pack section or persistent derived cache. Missing or refused pose data leaves canonical fallback intact in both backends; item-family admission remains independent. Current consumers explicitly refuse authored seated slices and physical corpse footprint polygons; supported seated landmarks and rectangular corpse slices have separate consumers. See [Pose consumption](data-formats.md#pose-consumption) for transforms, depth units, cache ownership and checks.

## Static clip facts (`render/clips.bin`, schema 1)

Clips is additive render family **8**; families 1–7 and the static/season schemas are unchanged. It uses the RMDT framing, policy 1, exact EOF, 64 MiB file cap and capability/inventory admission rules described above. Keys are `(u16 graphic, u8 RenderContext)` (World=0, Effect=1), strictly increasing; at most 131,072 rows. There are no placement keys. `ResolveClip(originalGraphic, drawnGraphic, context)` overlays original-authored facts with drawn-authored facts, independently per context, using the same presence/clear rule as statics. Clear selects current engine fallback rather than restoring original-authored data.

Each row is 48 bytes, little endian:

| Offset | Value |
|---|---|
| 0 | u16 graphic, u8 context, u8 reserved zero |
| 4 | u32 presence, u32 clear (disjoint) |
| 12 | u32 shared profile ID (zero unless present) |
| 16 | i32 physical origin X, i32 Y (signed 1/256 tile, map axes) |
| 24 | i32 cover minimum Z, i32 maximum Z (relative UO Z units) |
| 32 | u32 face byte offset, u32 face count |
| 40 | u64 reserved zero |

Presence/clear bits are Profile=1, Faces=2, Origin=4, Cover=8. Absent/cleared value payloads are zero. Face offsets always point to the current array cursor, including zero-count lists; those directory offsets carry no authored value. An explicitly present empty face list has count zero and remains distinguishable from absence. Face arrays are contiguous in row order and contain at most 32 segments per row; each segment is four i32 coordinates `(startX,startY,endX,endY)`, in signed 1/256-tile map coordinates relative to physical origin. Zero-length segments refuse. Coordinates and cover Z are bounded to ±1,048,576; cover minimum cannot exceed maximum. These are format ceilings, not supported scene budgets.

A referenced profile is stored once in the profiles family. A clip file referencing any profile requires exactly the Profiles/0 dependency, with the SHA-256 of the complete encoded `render/profiles.bin`, using `RenderPoseFile.ProfileHash`. No reference means no dependencies. Every ID must exist; extra/missing/stale dependencies refuse the complete family. The profiles capability, inventory, size, binary hash, source hash and dependency descriptor are independently checked before use. A clip family does not require pose rows or body-content signatures.

The current key-mode consumer accepts only tile-bounded south-edge map faces (`X=256` or `Y=256`, at most two segments), rectangular four-vertex footprints, and cover Z within ±1024. Static slice and landmark profiles, north/interior/diagonal faces and nonrectangular footprints refuse the whole clip family in both backends. Shifted origins require a footprint; all possible inherited origin/profile combinations must remain inside `[0,256]²`. Shifted origins cannot coexist with nonempty face lists in the same context; clearing a profile must also reset any inherited origin. These conservative admission restrictions preserve current bounded scan reach. They are engine limitations, not additional interpretations of static fields or light extent.

Absent, malformed, stale or unsupported clips use the existing cap heuristics. No partial row set escapes admission. The session composes admitted clips with its item/pose/static/season families without changing their APIs. Clips remain visual intent: canonical tiledata climbability, standing/step math, static draw keys, targeting and protocol state are unchanged.

### Pose/profile visual capability extension (schema 2)

`render/poses.bin` accepts schemas 1 (96-byte rows) and 2 (104-byte rows).
Schema 2 preserves the entire schema-1 prefix and appends `visualBodyKind:u8`,
`shadowCaster:u8` (formerly reserved zero; see the shadow caster policy below), `ghostTarget:u16`, and `actionProfile:u32`, in that order.
The visual-capability presence/clear bits are 2048, 4096 and 8192; the shadow caster policy adds
ShadowCaster=16384, making the valid schema-2 mask 32767. Body kind is Other=0, Human=1 or Gargoyle=2. Target body 65535 is invalid;
zero is a valid explicit target. Action references must identify a shared profile
with a present weapon class. Unused payloads remain zero. Ghost targets add their
canonical BodyContent dependency alongside the row bodies; aliases, atlas addresses
and manifest claims do not replace content validation.

`render/profiles.bin` accepts schemas 1, 2 and 3 with the same 16-byte directory stride.
In schema 2 each array entry adds one little-endian `u32` immediately after its ASCII
name, before slices/footprint/landmarks. Zero means absent weapon class; 0x100 means
present None; 0x101 IdleTwoHanded; 0x102 WalkTwoHanded; 0x103 TwoHanded. Other bits
are reserved and rejected. The four bytes count toward the entry's directory size.
Presence is independent of geometry lists. Profiles retain their shared ownership:
Clips validates the complete encoded profile hash, including schema-2 weapon facts.
Changing profiles requires rebuilding any dependent table whose hash would change.

Writers select schema 1 when only old fields are used, including old clear-only
rows and profiles without weapon classes. Existing schema-1 bytes, field masks,
content signatures and profile hashes retain their meaning. Unsupported or malformed
pairs fail admission together; no runtime JSON or reload path is introduced.

Optional placement fact exceptions use additive family 9, separate from membership placements. See [placement fact patches](render-placement-patches.md) for schemas 1/2 and source guards.

The guarded placement-last resolver supports all static fields, but current live patch consumption is roof/CoT through `RenderRoofFacts`. Generic static/light/shadow and individual phase adapters still use default placement keys; shadow traversal derives its envelope from graphic rows. Other placement-field consumers remain integration work. An admitted family is not proof that every representable field has a live consumer.

### Classic shadow caster policy in pose schema 2

Pose schema 2 retains its 104-byte stride and original 96-byte prefix. Presence/clear bit
`ShadowCaster=16384` adds an independent byte at offset 97 (previously reserved zero):
0 = default, 1 = never, 2 = classic silhouette. Offset 96 remains visual body kind,
98 ghost target, and 100 action profile. Unknown policies and nonzero unused policies
are rejected. An absent or cleared policy has payload zero. The allowed pose mask is
32767; schema 1 still admits only 2047. Writers retain schema 1 for old-only rows and
select schema 2 for any new value or clear bit. Existing schema-2 inputs without caster
policy retain their bytes. Pose/profile dependencies and content signatures are unchanged.
`ShadowOrigin` remains the existing independently mirrored point; the policy is never mirrored.


### Enclosure profiles (Profiles schema 3)

Schema 3 retains the 16-byte profile directory and schema-2 array prefix
(counts, name, optional weapon-class word). Following that prefix is a u32
presence word, exactly 0 or 1. A present enclosure adds four u32 values
(template, content socket, front socket, rear socket), followed by content,
front and rear regions, each six signed i32 values: left, top, right, bottom,
minZ, maxZ. Ordinary slice/footprint/landmark arrays follow as before. An
absent enclosure adds only the zero presence word. Exact row sizes, reserved
values, coordinate caps, profile-kind exclusivity and unique template/socket
bindings are validated. Enclosure payloads are 88 bytes, plus the four-byte
presence word shared by every schema-3 row. Profiles retain no dependencies.

The writer selects schema 1 for old geometry, schema 2 when a weapon class is
needed, and schema 3 only when an enclosure exists. Existing schema-1/2 bytes
and all existing public signatures remain unchanged. `RenderProfile.CreateEnclosure`
constructs the new kind without making the frozen constructor's `default` slice
argument ambiguous. Pose schemas stay 1/2;
their Profiles/0 dependency continues to hash the complete encoded profile
file. Clip admission also accepts schema-3 shared profiles without relaxing
its geometry restrictions. See [render-enclosures.md](render-enclosures.md)
for socket bindings, units, switches and acceptance limits.
