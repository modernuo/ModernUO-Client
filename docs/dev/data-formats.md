# Data formats and the import pipeline

This document describes how the client's data gets from a Ultima Online install to a pack, and what the converter (`tools/Uo.Converter`) reads, writes and checks today. It covers UOP and pre-UOP (MUL) installs, the content types and how each is converted, ids and validation, and the converter's command line. The binary layout of the pack is in [pack-format.md](pack-format.md). Creature body choices are in [bodies.md](bodies.md). The equipment layering rules are in [layer-rules.md](layer-rules.md).

## 1. Pipeline

```
UO install (UOP or MUL, plus .def / .txt files)
        |  Uo.Converter  (read, convert, verify)
        v
pack folder  (manifest.json + binary files)
        |
        v
client  (opens the pack read-only)
```

- One program, `tools/Uo.Converter`, reads the install, writes the pack and then verifies it by reading the pack back and comparing it with the install. There is no separate source tree and no separate build step.
- The pack layout and the readers and writers live in `src/Uo.Pack`. The converter decodes the install through the frozen ClassicUO loaders in `tools/MUOC.Assets.Mul`, so the pack holds what the client would have resolved.
- The converter never writes to the install. The client does not read the pack's source install at run time for the sections the pack covers (see pack-format.md for what is still read from the install).
- Hard-coded per-tile draw rules (the `NoDraw` family) are applied once during conversion and stored as flags in `tiledata.bin` (`tools/Uo.Converter/TileRules.cs`). The equipment layering rules are written to `layerrules.bin` (layer-rules.md).
- The pack holds no data that can be derived from another pack file. For example the hue lookup table is built by the client from `hues_raw.bin`. The lower mip levels of art and texmap pages are stored although derived, because rebuilding them at load is expensive.

## 2. Supported installs

### 2.1 UOP and MUL

`IsUOPInstallation` is true when the client version is 7.0.0 or later and `MainMisc.uop` exists (`tools/MUOC.Assets.Mul/UOFileManager.cs`). On a UOP install the converter prefers the `*LegacyMUL.uop` archives (art, gumps, maps, sounds) and `MultiCollection.uop`, and reads `AnimationFrame*.uop` and `AnimationSequence.uop` for UOP animation bodies. Otherwise it reads the `.mul` and `.idx` pairs.

### 2.2 Client version

The oldest supported client is 4.0.11c. Older versions are refused. The version selects record layouts, so it must be right. The converter resolves it in this order (`tools/Uo.Converter/LegacyClientVersion.cs`):

1. `--client-version <x.y.z.w>` (or `x.y.za`, for example `4.0.11c`).
2. `--cuo-settings <settings.json>`: the `clientversion` string of a ClassicUO settings file.
3. `client.exe` in the install folder: the `VS_VERSION_INFO` resource, else the `sprintf("%d.%d.%d%s")` call that pre-resource clients use to build their version string.

If none gives a version, the converter stops and names both options. Letters count from `a` = 1 and are read only for versions before 5.0.7, so `4.0.11c` is 4.0.11.3.

Tile data has two record layouts: below 7.0.9.0, 32-bit flags with 26-byte land and 37-byte static records; from 7.0.9.0, 64-bit flags with 30-byte and 41-byte records. The converter checks that the size of `tiledata.mul` fits the layout the version selects (`ClientLoad.CheckTileDataLayout`). A size that fits both layouts is refused unless the version is given with `--client-version`; then the converter warns that the layout is unconfirmed.

### 2.3 Legacy (pre-UOP) layouts

| Content | Files read | Notes |
|---|---|---|
| Art, texmaps | `art.mul`/`artidx.mul`, `texmaps.mul`/`texidx.mul` | Same layout as UOP-era MUL. |
| Animations | `anim.idx/mul`, `anim2` to `anim5` (up to `anim10` for extras), `Bodyconv.def`, `Body.def`, `Corpse.def`, `mobtypes.txt` | No UOP animation files. |
| Gumps | `gumpart.mul`/`gumpidx.mul`, `gump.def` | |
| Hues, radar colours, lights | `hues.mul`, `radarcol.mul`, `light.mul`/`lightidx.mul` | |
| Tile data | `tiledata.mul`, pre-7.0.9 records | 0x4000 statics; padded to 0x10000 in the pack. |
| Multis | `multi.idx`/`multi.mul` | 12-byte components below 7.0.9, 16-byte from 7.0.9. |
| Maps | `map<N>.mul`, `staidx<N>.mul`, `statics<N>.mul`, map patch files | See 3.9. |
| Cliloc, speech, fonts | `Cliloc.*`, `speech.mul`, `fonts.mul`, `unifont*.mul` | |
| Sounds, music | `sound.mul`/`soundidx.mul`, `Sound.def`, `Music/Config.txt` before 4.0.11c | See 3.11. |
| Tile art appearances | none | `tileart.bin` is written empty. |
| Equipment conversions | `Equipconv.def` | |

`verdata.mul` is not applied. ClassicUO does not apply it either. If the file is present and larger than 4 bytes, the converter prints a warning. Merge it into the base files before converting.

## 3. Content types

The table lists what each stage reads and the pack file it writes. Layouts of the pack files are in pack-format.md. Every section is verified after conversion by reading the pack back and comparing it with the client loaders (see 6).

| Stage (`--only` name) | Reads | Writes |
|---|---|---|
| `art` | art archive, `art.def`, tile data (for table size) | `art/page_NNNN.bin`, `art/sprites.bin` |
| `tex` | `texmaps.mul`/`texidx.mul`, `TexTerr.def` | `tex/page_NNNN.bin`, `tex/texmaps.bin` |
| `anims` | animation files, def files, `mobtypes.txt`, `animdata.mul`, `bodies.json` | `anim/` (pages, `anim.bin`, `palettes.bin`, `animdata.bin`) |
| `tiledata` | `tiledata.mul` | `tiledata.bin` |
| `hues` | `hues.mul`, `radarcol.mul` | `hues_raw.bin`, `radarcol.bin` |
| `data` | multis, `light.mul`, `tileart.uop`, `Equipconv.def` | `multis.bin`, `lights.bin`, `tileart.bin`, `equipconv.bin` |
| `layers` | nothing from the install | `layerrules.bin` |
| `lightclass` | nothing from the install (`--light-classes <file.json>` if given) | `lightclass.bin` |
| `gumps` | gump archive, `gump.def`, loose `Gumps/*.gump` | `gumps/gumps.bin` |
| `fonts` | `fonts.mul`, `unifont*.mul` | `text/fonts.bin`, `text/unifont.bin` |
| `cliloc` | `Cliloc.*`, `Clilocs.txt` | `text/cliloc.bin` |
| `speech` | `speech.mul` | `text/speech.bin` |
| `sounds` | sound archive, `Sound.def`, loose `Sounds/<id>.wav` | `audio/sounds.bin` |
| `music` | `Music/Digital/Config.txt` and the MP3 files | `audio/music.bin` |
| `maps` | map, statics and patch files | `map/<facet>/facet.json`, `map/<facet>/r_<rx>_<ry>.bin` |

A full run also writes `manifest.json` (see 5).

### 3.1 Pixel conventions

Art, texmaps and gump pages are stored as `B5G5R5A1` by default (`--format`). Transparency is explicit in the pack: the alpha bit decides whether a texel is visible, and the converter reproduces ClassicUO's decode bit for bit. The stored value 0 is transparent in static art, gumps and UOP animations. In land art it is visible black inside the diamond. In texmaps it is visible black, because texmaps have no transparency. In MUL animations a written pixel whose palette colour is 0 is visible black. Animation pages are Indexed8 by default: index 0 is the only transparent entry, and every other palette entry has the alpha bit set (`--anim-format`). The exact rules are in pack-format.md, "Pixel formats".

### 3.2 Art (land and static)

- Reads `artLegacyMUL.uop` or `art.mul`/`artidx.mul`, with `art.def` fallbacks applied as ClassicUO applies them (`ClientLoad.ApplyArtDef`), and loose `Art/Statics/<id>.art` and `Art/Land/<id>.land` overrides.
- The sprite table is indexed by id: land ids 0 to 0x3FFF, then static ids at 0x4000 + id.
- Sprites are trimmed and packed into pages (2048 by 2048 by default, `--page-size`) with a full mip chain. Ids that share an index entry, and ids with identical pixels, trim and size, become aliases of the first id.
- An entry that exists but is fully transparent is stored as absent with its original size.

### 3.3 Texmaps

- Reads `texmaps.mul`/`texidx.mul` and applies `TexTerr.def`. Textures are 64 by 64 or 128 by 128, without transparency.
- Packed like art into `tex/` pages with `tex/texmaps.bin`.

### 3.4 Animations

- Reads MUL animation files (`anim.mul` and `anim2` to `anim5`, with `Bodyconv.def` columns up to `anim10`), UOP animation frames, `Body.def`, `Corpse.def`, `mobtypes.txt`, `Anim1.def`/`Anim2.def`, `AnimationSequence.uop` and `Equipconv.def`.
- The pack stores the result as the client sees it: one body table indexed by the client-visible body id, with the conversion choices already applied. The shard admin picks the body set once, at conversion, with `--body-choices` (bodies.md).
- `Body.def` and `Corpse.def` are stored as alias fields on the body entry (the stand-in body and hue, and the corpse target), not as copies of frames.
- Identical frames are shared. Palettes are deduplicated into `anim/palettes.bin`. `animdata.mul` (animated statics) is written to `anim/animdata.bin`.
- Pages are 1024 by 1024 Indexed8 by default (`--anim-page-size`, `--anim-format`). With Indexed8, mips 1 and up are written to a `B5G5R5A1` sidecar (`mips_NNNN.bin`) only when `--indexed-mips b16` is given. By default no mips are written for animation pages.
- An Indexed8 frame holds 255 colours beside transparency; a MUL frame may use 256. The two closest colours of such a frame become one (the rarer is drawn as the other), and the run lists the bodies.
- `--bodies <ids>` limits frame conversion to the listed bodies (decimal or `0x` hex, comma separated). Body table entries are still written for all bodies. This is a debugging aid.

### 3.5 Gumps

- Reads `gumpartLegacyMUL.uop` or `gumpart.mul`/`gumpidx.mul`, `gump.def` fallbacks and loose `Gumps/*.gump` files. `--gump-def <file>` reads the `gump.def` fallbacks from another file.
- Writes one record per distinct image to `gumps/gumps.bin`. Ids map to records, and a `gump.def` hue rides on the id's slot.
- Records are zstd-compressed (level 19) raw texels by default. An image whose run-length payload is at most 65,536 bytes is stored run-length, also zstd-compressed (`--gump-small <n>`, 0 turns this off). A record that zstd does not shrink is stored raw. `--raw-gumps` stores every record run-length and uncompressed.

### 3.6 Hues and radar colours

- `hues.mul` is written whole to `hues_raw.bin`: groups of 8 entries, each with 32 colours, a start, an end and a 20-byte name. Hue 0 means no hue.
- `radarcol.mul` is written to `radarcol.bin`.
- A stale `hues.bin` in the output folder is deleted.

### 3.7 Tile data

- `tiledata.bin` always holds 0x4000 land and 0x10000 static entries (`PackConst.LandTileCount`, `StaticTileCount`). A shorter source (a pre-7.0.9 install has 0x4000 statics) is padded with empty entries. A longer source is refused.
- Each record keeps flags (64-bit), texture id (land), weight, layer, count, animation id, hue, light index, height and name.
- The converter adds the pack flags `NoDraw`, `NoDrawUnlessGargoyle`, `NoDrawAsMulti` and `NameNoDraw` (`TileRules.cs`). They encode: land 0 to 2 never drawn; the static ids 0x0001, 0x21BC, 0xA1FE to 0xA201, 0x63D3 and 0x2198 to 0x21A4 never drawn; 0x9E4C, 0x9E64, 0x9E65 and 0x9E7D not drawn when they have the Background or Surface flag; names that start with `nodraw`; the `NoDiagonal` flag (not drawn, or not drawn unless the player is a gargoyle when the tile is animated); and the easel 0x0F65, which is drawn only for client versions before 6.0.14.4. The version in this rule is the version the converter resolved, not the client's run-time setting. The flags are plain data in the pack, so a shard can change them there.
- A stale `tiledata_ext.bin` in the output folder is deleted.

### 3.8 Multis

- Reads `MultiCollection.uop` on UOP installs, else `multi.idx`/`multi.mul`. Visibility comes from the MUL flags (visible when the flags are not 0) or from the UOP flags (visible when the flags are 0 or 0x100).
- Writes `multis.bin`: one entry per id and the components (graphic, x, y, z, visible flag) in stored order.

### 3.9 Maps and statics

- Reads `map<N>LegacyMUL.uop` (UOP install) or `map<N>.mul`, plus `staidx<N>.mul` and `statics<N>.mul`. The x files (`map<N>x`, `staidx<N>x`, `statics<N>x`) are never read. A shard that wants them renames them to the regular names before conversion.
- A facet is converted when its map file exists. `--facets 0,1` limits the facets and `--no-maps` skips maps.
- Below client 6.0.0.0, Trammel (facet 1) is read from `map0`, `staidx0` and `statics0`, even when `map1` exists, as ModernUO does. Its patch files are still `mapdif1`/`stadif1`. From 6.0.0.0 Trammel needs its own `map1`.
- Felucca and Trammel are 7168 or 6144 tiles wide, chosen from the size of the `map0.mul` file for MUL maps (`ClientLoad.ApplyLegacyMapRules`), not from the client version.
- Static index entries are read signed. An entry with a negative offset or a length of 0 or less is an empty block. An entry whose range lies outside the statics file is also read as empty. Offset 0 is valid. At most 1,024 statics are read per block. Statics with graphic 0 or 0xFFFF, or x or y above 7, are dropped.
- Map patches are merged into the maps during conversion, as ModernUO's `TileMatrixPatch` serves them. The land family (`mapdifl<N>.mul` and `mapdif<N>.mul`) is applied below 6.0.0.0. The statics family (`stadifl<N>.mul`, `stadifi<N>.mul` and `stadif<N>.mul`) is applied below 7.0.9.0. Each family is applied when all of its own files exist, independently of the other. Entries are applied in order, so later entries win. `--no-map-diffs` skips both families. The pack never holds a patch and the client never applies one.
- Output: per facet, `map/<facet>/facet.json` (index, width, height, block counts, region size) and region files `r_<rx>_<ry>.bin`. A region is 64 by 64 blocks (`PackConst.RegionBlocks`). Each block holds 64 land cells (tile id, z) and its statics list (graphic, x, y, z, hue). Regions are zstd-compressed (level 19, one chunk per region) by default (`--raw-regions` turns that off). Trammel (facet 1) is written as an overlay on Felucca (facet 0) when both convert with the same size: only the blocks that differ from Felucca's are stored, and regions with none get no file (pack-format.md, "Facet overlays"). `--facet-base 1=0[,a=b]` chooses other pairs and `--facet-base none` writes every facet self-contained. A maps run removes the facet's old region files first, so an `--only maps` run over a hard-linked older pack leaves no stale region behind.
- `--regions <n>` converts only the first `n` regions of each facet. It is a debugging aid.

### 3.10 Lights

- Reads `light.mul` and `lightidx.mul`. The texels are written as read to `lights.bin`, with each light's width and height from the index.
- `lightclass.bin`: which light shapes are surface glows (a lit window's beam) and which are radial (lamps, torches), written by the `lightclass` stage from the standard shapes' seed or the shard's `--light-classes` JSON. It reads nothing from the install. A shard whose `light.mul` has other shapes at the standard ids, or new shapes, lists them in the JSON. Ids, classes and the JSON form: pack-format.md, "lightclass.bin".

### 3.11 Sounds and music

- Sounds: `soundLegacyMUL.uop` on a UOP install, else `sound.mul` and `soundidx.mul`. `Sound.def` aliases are applied. Loose `Sounds/<id>.wav` files replace archive sounds. A loose file the client would refuse is skipped with a warning and the archive sound is used. Each distinct sound is one record in `audio/sounds.bin`: raw 22,050 Hz mono 16-bit PCM followed by the name. Aliases share a record.
- Music: `Music/Digital/Config.txt` (`Music/Config.txt` for clients before 4.0.11c) gives id, file name and loop flag. Without a config file the client's built-in table (ids 0 to 66) is used. Each distinct MP3 is one record in `audio/music.bin`: the original bytes followed by the file name. The loop flag is stored on the id's slot. An MP3 that fails validation is left out.
- `--no-sounds` and `--no-music` skip these stages.
- `--audio-report <pack>` loads the install and prints an audio report. It writes nothing and does not clear `--out`.

### 3.12 Text

- Fonts: `fonts.mul` (ASCII fonts, 224 glyphs each) to `text/fonts.bin`; `unifont*.mul` (1-bit glyphs) to `text/unifont.bin`, stored as 256-character pages that identical fonts share. A glyph whose data runs past the end of its file is stored as no glyph.
- Cliloc: every `Cliloc.<lang>` file in the install folder whose name has a 1 to 4 letter or digit extension and whose content is a cliloc table (BWT-compressed, or a raw table that adds up to the file size). `Cliloc.enu` is required. Two files for one language are an error. The shard's `Clilocs.txt`, if present in the install folder, is stored as an extra record in `text/cliloc.bin`; `--cliloc-overrides <file>` folds that file instead (it wins over the folder's, and must exist) for a shard that keeps it outside the install. `--no-cliloc-overrides` leaves both out, `--cliloc-skip ext,ext` skips extensions that are not languages, and `--cliloc-compress` compresses the language records with zstd (they are stored raw by default).
- Speech: `speech.mul` to `text/speech.bin`.
- `--raw-text` stores every text record uncompressed. `--text-small <n>` sets the size below which a record is stored uncompressed (default 16,384 bytes).
- `--no-fonts`, `--no-cliloc` and `--no-speech` skip these stages.

### 3.13 Tile art, equipment conversions and layering rules

- `tileart.bin`: from `tileart.uop`, the subtype-0 appearance map of every item that has more than one appearance subtype. Written empty when the file is absent.
- `equipconv.bin`: from `Equipconv.def`. Later rows replace earlier rows for the same body and graphic.
- `layerrules.bin`: the client's built-in layering rules, written by the `layers` stage. It reads nothing from the install. See layer-rules.md.

### 3.14 Skills, skill groups, world map images, string dictionary, loose files

Stages `skills`, `multimap`, `stringdict` and `loose` (pack-format.md, "Skills, skill groups, multimap, string dictionary" and "Loose text files"). Apart from `skills`, each writes nothing, and removes a stale copy, when the install lacks the source; legacy (pre-UOP) installs have no `string_dictionary.uop` and usually no facet images.

- `skills.bin`: `skills.mul` + `Skills.idx` as the frozen `SkillsLoader` reads them (entries with a positive length, ASCII names with trailing NULs trimmed, the action flag). Required: the stage fails without them, and the client refuses a pack without `skills.bin`.
- `skillgrp.bin`: `skillgrp.mul`'s group names (ASCII, or UTF-16 after a −1 count marker) and its trailing i32 group numbers, read as the client read them (frozen `SkillGroupsMul`). A file the client could not read gets no table.
- `multimap.bin`: `Multimap.rle` and every `facet0*.mul`, byte for byte, in the client's order.
- `text/stringdict.bin`: `string_dictionary.uop`'s strings as the frozen `StringDictionaryLoader` decodes them.
- `loose/`: `Prof.txt`, `citytext.enu`, `stitchin.def`, `Anim1.def`, `Anim2.def` and the house customization tables (`walls`, `floors`, `doors`, `misc`, `stairs`, `teleprts`, `roof`, `suppinfo` `.txt`), copied verbatim under lower-case names.

### 3.15 Not converted

animinfo.mul and the client's built-in tables. A loose `Clilocs.txt` and loose `Sounds/<id>.wav` files in the loose-file folder are still read at load (see pack-format.md, "Not in the pack").

## 4. Ids, additions and validation

- Ids in the pack are the client-visible ids: land, static graphic, gump, texmap, hue, body (after `Bodyconv.def`), multi, sound, light and cliloc. A pack table's entry `i` is id `i`.
- Absent content is absent: an id with no art, gump or sound has no entry. There are no placeholders.
- Body ids can be added at conversion with `extras` in `bodies.json` (bodies.md). Other content is added by supplying the files in the install folder before converting; the converter has no other addition mechanism.
- Loose override files in the install folder win over the archives: `Art/Statics/<id>.art`, `Art/Land/<id>.land`, `Gumps/*.gump`, `Sounds/<id>.wav`, `Clilocs.txt`.
- Conversion checks, which stop the run with a message and exit code 1:
  - the output folder is a published pack folder (see 5);
  - the output folder is not empty and has no `manifest.json`, or one that is damaged or cut off;
  - the debug folder, or its `anim` folder for the animation previews, is the output folder or lies below it;
  - the client version cannot be determined, is invalid, or is below 4.0.11c;
  - the `tiledata.mul` size does not fit the layout of the client version, or the source has more entries than the pack holds;
  - `bodies.json` is invalid (bodies.md).
- Verification (section 6) runs after every conversion and returns exit code 2 if any check fails.

## 5. Output folder and manifest

- `--out <pack-out>` is required. There is no default.
- A full run (no `--only`) first removes the files the previous output's manifest lists, then writes the new pack. It refuses a non-empty folder that has no `manifest.json`, so it never deletes files it did not write. There are no recursive deletes.
- Files are written to a temporary name in the same folder and moved over the target, so a hard link in the output folder is replaced, not written through.
- Folders under a published packs root are immutable: the converter refuses to write to them (and to a folder that contains one). On Windows a developer-machine folder is built in as a default root (`PublishedPacks.DefaultRoot`). Add roots with `--packs-root <dir>` (repeatable) or the `UO_PACKS_ROOTS` environment variable (`;` separated). A folder whose parent holds a `CURRENT` file naming it is also protected. `--verify-only` only reads, so it may check a published pack.
- `manifest.json` lists every file with its size and SHA-256, plus the install path (`--uo`, made absolute), the client version text, the creation time, the facets, and the body choices record (`bodies`, see bodies.md).
- Debug PNGs of art, texmaps and animations are written to the folder given by `--debug`, by default `<temp>/uo-converter-debug/<out folder name>`. It must lie outside the pack.

## 6. Verification

After conversion, and alone with `--verify-only`, the converter reads the pack back with the `Uo.Pack` readers and checks it against itself and against the install through the client loaders (`tools/Uo.Converter/Verify.cs`). Checks include: art and texture pixels against the loaders; animation bodies, frames and aliases; every gump against `GumpsLoader`; every font glyph; every cliloc string in every language and the overrides record; speech entries; every sound and music id; tile data rules against an independent copy of the old client rules; `layerrules.bin` against the built-in rules; and each map facet. Map verification works out the expected facets and sizes from the source files, compares them with the manifest and each `facet.json`, and compares every block of a MUL facet with an independent read (`MulMapOracle.cs`). An overlay facet is checked composed (its inherited blocks read from the base), after the base rules; verify also checks that every region in `inheritedRegions` has no file and every other region has one. With `--only`, only the listed stages are verified. `--no-maps`, `--no-sounds` and `--no-music` remove those checks from a full run.

The exit code is 0 on success, 1 for a usage or input error, and 2 when verification fails.

## 7. Converter command line

```
Uo.Converter --uo <uo-install> --out <pack-out> [options]
```

`--uo` defaults to a folder that is hard-coded in `Program.cs`. Always pass it. `--out` is required.

### 7.1 Input and version

| Option | Meaning |
|---|---|
| `--uo <dir>` | The UO install folder. A relative path is made absolute first. |
| `--client-version <v>` | The client version, for example `7.0.103.0` or `4.0.11c`. Overrides detection. |
| `--cuo-settings <file>` | A ClassicUO `settings.json`; its `clientversion` is used. |
| `--no-map-diffs` | Do not merge `mapdif*`/`stadif*` patch files into the maps. |
| `--gump-def <file>` | Read `gump.def` fallbacks from this file. |

### 7.2 Choosing sections

| Option | Meaning |
|---|---|
| `--only a,b,c` | Convert only these stages into an existing pack and keep every other file. Names: `art`, `tex`, `hues`, `tiledata`, `data`, `layers`, `lightclass`, `gumps`, `fonts`, `cliloc`, `speech`, `sounds`, `music`, `skills`, `multimap`, `stringdict`, `loose`, `maps`, `anims`, `render-items`, `render-statics`, `render-seasons`, `render-poses`, `render-profiles`, `render-groups`, `render-placements`, `render-placement-patches`, `render-clips`. Metadata dependency sets have the dedicated-stage constraints in section 9. An unknown ordinary stage name is accepted and does nothing. |
| `--anims-only` | Same as `--only anims`. |
| `--no-maps`, `--no-anims`, `--no-gumps`, `--no-fonts`, `--no-cliloc`, `--no-speech`, `--no-sounds`, `--no-music` | Skip that stage in a full run. Ignored when `--only` is given. |
| `--verify-only` | Convert nothing; verify the pack in `--out`. |
| `--facets 0,1` | Convert only these facets. |
| `--body-choices <bodies.json>` | The shard's body choices (bodies.md). Used only when anims are converted; otherwise it is ignored with a warning. |
| `--bodies <ids>` | Limit animation frame conversion to these bodies (debugging). |
| `--light-classes <file.json>` | The shard's light shape classes (pack-format.md, "lightclass.bin"). Used only when `lightclass` is converted; otherwise it is ignored with a warning. `--export-light-classes <file.json>` writes the standard shapes' seed and exits. |

With `--only`, the converter does not clear the output folder. If `--format` is not given, it takes the page format and compression from the first existing art page, so the new sections match the pack being extended. A run that does not rebuild the anims keeps the previous manifest's `bodies` record. If maps are not part of an `--only` run, the previous manifest's facets are kept.

The `layers` stage is part of a full run but is not listed in the converter's built-in usage text.

### 7.3 Output and encoding

| Option | Default | Meaning |
|---|---|---|
| `--out <dir>` | (required) | Output folder. |
| `--packs-root <dir>` | | Add a protected published-packs root. Repeatable, may appear anywhere. |
| `--debug <dir>` | `<temp>/uo-converter-debug/<out name>` | Folder for debug PNGs. |
| `--format b5g5r5a1\|rgba8\|bc7` | `b5g5r5a1` | Art, texmap and gump page pixel format. |
| `--bc7-quality fast\|balanced\|bestquality` | `fast` | Encoder quality when the format is `bc7`. |
| `--bc7-refine-db <n>` | `28` | With `fast`, re-encode blocks below this PSNR at `balanced` (0 is off). |
| `--page-size <n>` | `2048` | Art and texmap page side. A power of two from 256 to 8192. |
| `--anim-page-size <n>` | `1024` | Animation page side. Same limits. |
| `--anim-format indexed8\|page` | `indexed8` | `page` uses `--format` for animations instead. |
| `--indexed-mips none\|b16` | `none` | With Indexed8, write a `B5G5R5A1` mip sidecar or none. |
| `--compress-pages` / `--raw-pages` | chunked | Chunked zstd pages, or raw pages. |
| `--zstd-level <n>` | 19 | zstd level for every compressed file and record (other levels are for size and time comparisons). |
| `--chunk-bytes <n>` | 1 MiB | Chunk size for chunked pages. |
| `--compress-regions` / `--raw-regions` | compressed | Map region compression. |
| `--raw-gumps`, `--gump-small <n>` | | Gump record encoding (3.5). |
| `--raw-text`, `--text-small <n>`, `--cliloc-compress`, `--cliloc-skip <exts>`, `--no-cliloc-overrides`, `--cliloc-overrides <file>` | | Text record encoding and cliloc discovery (3.12). |
| `--threads <n>` | half the logical cores | Worker thread cap. |
| `--pages a-b` | all | Encode, write and verify only atlas pages `a` to `b` (packing is still global). |
| `--regions <n>` | all | Convert only the first `n` map regions of each facet. |

### 7.4 Reports and experiments

`--gump-report` and `--audio-report <pack>` load the install, print a report and exit without creating, clearing or writing anything. The options `--anim-report`, `--compare-bodies`, `--compare-indexed`, `--filter-ref`, `--bench-chunked` and `--bench-bc7` are measurement tools for converter development and are not part of normal use.

### 7.5 Examples

Full conversion of a UOP install with the default body set:

```
Uo.Converter --uo <uo-install> --out <pack-out>
```

Legacy install where the version cannot be read from `client.exe`:

```
Uo.Converter --uo <uo-install> --out <pack-out> --client-version 4.0.11c
```

Rebuild only the animations with the shard's body choices:

```
Uo.Converter --uo <uo-install> --out <pack-out> --only anims --body-choices bodies.json
```

Rebuild only sounds and music into an existing pack:

```
Uo.Converter --uo <uo-install> --out <pack-out> --only sounds,music
```

Verify an existing pack without converting:

```
Uo.Converter --uo <uo-install> --out <pack-out> --verify-only
```

## 8. Tests

Tests are in `tests/Uo.Converter.Tests/`. `LegacyImportTests.cs` covers client version detection, both tile data layouts, 12- and 16-byte multi components, map patches for each family alone, signed static index entries, Trammel below 6.0, the x files being ignored, and map verification. `BodyChoicesTests.cs` covers `bodies.json` parsing, presets, remodels, extras, mount seats, corpse targets and manifest records. No Ultima Online data is committed; the tests use synthetic files, and tests that need real data read the install path from the `MUOC_CLASSIC_UO` or `MUOC_LEGACY_UO` environment variables.

## 9. Rendering metadata authoring

The binary family/schema inventory is in [pack-format.md](pack-format.md#optional-rendering-metadata-v1). JSON is build-time input; a session owns immutable admitted tables. Missing/refused families preserve canonical fallback independently, while missing shared profiles refuse their dependent poses/clips. Original/drawn static fields overlay field by field, followed by guarded placement patches; clear masks inherited intent and selects drawn canonical fallback. Membership always retains original source identity.

| Operation | Current CLI contract |
|---|---|
| Export compatibility sources/templates | `--export-render-metadata <dir>`; no install; items, statics, seasons, empty poses/profiles/clips/groups and placement input directories |
| Compile items/statics/seasons | `--out <pack> --only render-items,render-statics,render-seasons [--render-metadata <dir>]`; any subset; install-free; also emitted by full asset conversion |
| Compile poses/profiles | `--out <pack> --only render-poses,render-profiles [--render-metadata <dir>]`; either stage selects the pair; run after resolved animation conversion; no input produces empty tables |
| Compile groups/membership | `--out <pack> --only render-groups,render-placements --render-metadata <dir>`; either stage/subset; bindings require converted maps; groups-only validates preserved bindings; explicit input required |
| Compile placement exceptions | `--out <pack> --only render-placement-patches --render-metadata <dir>`; separate stage after map conversion; no seeded exceptions |
| Compile clips | `--out <pack> --only render-clips [--render-metadata <dir>]`; stage alone; referenced profiles must already be installed; no input produces an empty table |
| Verify | Add `--verify-only` to a matching stage invocation; without JSON validate actual binary bindings/inventory; with JSON also compare that input with the compiled output |
| Export bound visual defaults | `--export-render-visual-defaults <dir> --pack <pack> --bodies <finite IDs>`; selected known compatibility capabilities, including bound ghost targets |
| Produce draft anatomy suggestions | `--draft-render-metadata <new-dir> --bodies <finite IDs>` with `--pack <pack>` or `--uo <install>` plus version/body choices as needed; never a released pack |

Pose/profile, group/placement, patch and clip stages are dedicated dependency-set operations; they cannot be combined with unrelated asset stages. Full asset conversion emits the three compatibility families, not inferred anatomy, groups, placements, patches or clip corrections. Empty optional tables can be compiled explicitly. Groups use `groups.json`, memberships `placements/<facet>.json`, and exceptions `placement-patches/<facet>.json`. Custom metadata must be verified with its actual authoring inputs. All stage publication uses replacement files and updates the manifest after validation; an interrupted multi-file update must be reverified.

Placement-last resolution is available through a guarded map metadata view and its actual source key. The current live adapter using that view is `RenderRoofFacts` for roof/CoT. Generic `StaticRenderFacts.For` and individual static phase selection still pass a default placement key, and the static shadow traversal envelope scans graphic rows only. Other placement-level class/light/shadow/phase fields therefore need consumer integration; codec/resolver support alone does not establish their live effect. Default placement-patch output is empty.

`render_metadata`, `render_group_metadata`, `render_animation_phase` and `gpu_shadow_source_parity` all default false. Presets never enable them. Group rendering consumers require both master metadata and group admission; phase additionally requires the High policy with an explicit Custom opt-in. Source-sampling parity is an independent renderer migration, not authored shadow intent. Checker controls and limitations are in [diagnostics.md](diagnostics.md). No CPU test result promotes a switch or establishes device/timing acceptance.

Explicit group templates and sparse placement bindings are documented in [render-groups.md](render-groups.md), including JSON fields, source signatures, the metadata-only `render-groups`/`render-placements` stages and client switch/checker. Build those stages after map conversion as one validated dependency set; they do not infer adjacent membership or enable roof/enclosure rendering.

The converter accepts reviewed item facts as `<directory>/items.json`. No UO install is needed to export defaults or run the isolated metadata stage:

```
Uo.Converter --export-render-metadata <directory>
Uo.Converter --out <new-test-pack> --only render-items --render-metadata <directory>
Uo.Converter --out <new-test-pack> --only render-items --verify-only --render-metadata <directory>
```

Without `--render-metadata`, conversion uses the built-in mount and coin defaults. Verify-only without JSON checks the existing table and descriptor rather than comparing custom content with the seed. With JSON it compares the actual merged input with the binary. Full conversion also writes the item table; `--only` stages preserve unrelated files and metadata descriptors. An invalid input, malformed preserved descriptor, unsupported preserved body record or unresolved dependency fails before output writes. The isolated verify command checks ordinary manifest file hashes/sizes as well as the metadata capability. Published pack roots retain the existing write protection; never convert into a published pack.

```json
{
  "renderMetadata": 1,
  "kind": "items",
  "dependencies": [],
  "records": [
    { "graphic": "0x3EB4", "riderOffsetY": 0 },
    { "graphic": "0x1234", "mount": { "mode": "explicit", "body": "0x00C8" } },
    { "graphic": "0x1235", "mount": { "mode": "none" } },
    { "graphic": "0x3E9B", "clear": ["mount", "riderOffsetY"] }
  ]
}
```

IDs accept decimal numbers or `0x` strings. Comments and trailing commas are accepted. All objects reject unknown/duplicate keys; row graphics must be unique within the authoring layer. Body/graphic IDs are u16, rider offsets are i8. `explicit` and `tileAnimId` require a body; `none` forbids one. Missing fields preserve built-in values, present fields replace them, and `clear` removes a built-in override so canonical/legacy fallback is visible. A field cannot be both cleared and set. Null and boolean values cannot stand in for numbers. Empty/no-op merged rows are omitted. Only the merged authoritative rows are shipped.

Item authoring schema 2 adds `amountVariants`, `stackOffset`, `field` and `fieldReplacement`. Schema 1 retains its original keys and restrictions. Export uses the lowest schema needed. For example:

```json
{"renderMetadata":2,"kind":"items","records":[
  {"graphic":"0x1234","amountVariants":[{"minimum":2,"graphic":"0x4567"},{"minimum":6,"graphic":"0x2345"}]},
  {"graphic":"0x1235","stackOffset":{"x":17,"y":-12}}
]}
```

Amount lower bounds are u16 and strictly increasing; graphics are independent u16 IDs. The list replaces atomically. Empty lists explicitly retain original art and suppress the generic copy. A missing/cleared list retains canonical coin/generic behavior. `stackOffset` is a signed i16 pixel translation of the generic second sprite, with independent explicit zero; missing/clear uses (-5,-5). It never changes canonical stackability or amount. All four new names support `clear` in schema 2. Item `field` accepts none/fire/paralyze/energy/poison/stone; `fieldReplacement` takes u16 graphic/hue, including explicit zero. Item fields select from the original item identity and override the corresponding World-class/replacement fallback for item appearance only; World and Effect records remain independent. No duplicate stock field rows are seeded because the client's class facts supply fallback. Built-in defaults add only the three stock coin lists, without dense stackability/offset rows.

World item draw and picking use original identity for amount selection, then original/drawn static field precedence, then the selected art's animation offset. Field classes retain stock replacement art/colors; authored static `fieldReplacement` can explicitly replace graphic and hue, including zero. User field policy, selection/highlight priority and canonical tile flags still apply. Corpse/multi/protocol meaning never comes from visual rows. The default-off `render_metadata` switch covers both renderer records and picking. Authored stack offsets use exact pick bounds and bypass the two coarse legacy pick margins. Authored amount/stack/field appearances also bypass persistent item caches and reached-object margin rejection until those caches can represent their complete geometry and option/animation keys. Both cache generations and signatures include the switch state. Selected animation contributes to visual redraw deadlines. Existing world tile reach limits remain unchanged.

`Item.DisplayedGraphic` retains legacy selection because inventory clamping and outgoing drops use it. Only world rendering/residency/light/pick consumers use the explicit `WorldDisplayedGraphic` accessor. Neither inventory coordinates nor drop matching may consume the authored image choice.

Dependencies have the shape `{ "kind": "bodyContent", "id": 200, "sha256": "<64 hex digits>" }`; other reserved kinds are `artContent`, `profiles`, `mapRegion`. The reusable converter API accepts canonical digest providers; item/static/season CLI stages refuse unresolved declarations. Pose/profile and map placement stages have their own decoded-body and canonical-block binders. The default item mappings need none. A malformed digest, unknown kind, duplicate key or unresolved dependency fails preflight. Canonical merged JSON determines the source-set hash: UTF-8, two-space indentation, LF newlines and a final LF, with normalized hashes and sorted rows/dependencies. Authoring order, formatting, host line endings and local paths do not change binary identity.

The client migration switch is `settings.json`'s `render_metadata` (default false, independent of graphics tiers). With it enabled, `RenderFactResolver` supplies the item mount-body selection to shared mobile selection and the real item lookup used by picking. A present item offset replaces the legacy per-item offset; the selected body's canonical `MountSeat` is then applied once: relative seats add their value, absolute seats use their value alone, including absolute zero. Seats are read before following a body alias. Missing fields keep legacy fallback independently; `none` suppresses the visual mount only. Gameplay mounted predicates and step pacing always use the canonical pre-metadata mount body. The boat/tiller `0x3E96` no-mount-draw guard remains independent of authored mappings. Picking retains the legacy tiller path unless enabled, admitted item facts exist for that graphic; absent or rejected tables cannot change pick eligibility.

The visual item lookup reads canonical tiledata AnimID only when the selected mode uses it. Explicit/none rows need no such read, and the fixed legacy ethereal mappings preserve their early return even before an asset loader exists.

Developer builds provide `MUOC_RENDER_METADATA_CHECK=1`: keyed body/seat comparisons against legacy behavior, including the selected mount and actual rider Y application in fresh shared emission, canonical equipment/state mounted flags, and admission-aware mount pick eligibility, bounded mismatch logging and a periodic summary with switch state. This emission seeds both renderer recordings; existing `MUOC_MOBILE_CACHE_CHECK` validates their replay geometry. Custom reviewed rows can intentionally differ from the compatibility reference. The checker and its environment reads are absent with `MuocDevTools=false`.

Tests: `RenderItemJsonTests`, `RenderMetadataBuildTests`, and client-side `RenderMetadataFileTests` use synthetic inputs, an independent frozen legacy mount fixture, corrupt binaries and partial pack snapshots. `RenderMountMetadataTests`, `RenderMetadataFallbackTests`, `RenderMetadataSessionContractTests` and developer-only `RenderMetadataCheckTests` cover session admission, both switch states, custom selection and shared renderer/pick inputs, cache identity, mutation detection, and zero warm lookup/extract allocation. See [pack-format.md](pack-format.md#optional-rendering-metadata-v1) for binary layout and admission rules.

## 10. Planned, not implemented

- A source tree (images and tables as editable files) and a separate import step that writes it.
- An incremental build that turns a source tree into a pack and keeps packing stable between builds.
- Layered source trees (a base layer plus shard overrides).
- A shared source-tree reader library for the server and for editing tools.
- Pack sections for skills, professions, world map images and the `Data/Client/*.txt` tables.
- Moving more hard-coded client rules (mounts, chairs, equipment rules, field and foliage lists) into pack data.
## Static and season render authoring

`--export-render-metadata <directory>` exports `items.json`, `statics.json` and `seasons.json` without an install. `--render-metadata <directory>` supplies reviewed family inputs. `--only render-statics`, `--only render-seasons`, or a comma-separated selection of render-items/render-statics/render-seasons builds and verifies only those families without loading an install. All selected inputs/dependencies and the preserved manifest are validated before replacement. Other files and metadata descriptors are preserved. `--verify-only` checks inventory, schema, descriptors, dependencies, and supplied merged JSON against actual output. A custom input directory must contain each selected family's JSON. Full conversion writes both new families; verification admits their actual binary contents when no custom input is supplied.

Static binary schema 2 adds eight optional `statics.json` fields. The JSON envelope remains `renderMetadata: 1`; JSON and binary versions are independent. Existing names and values retain their meanings. No defaults are seeded for these new facts:

| JSON field | Value and meaning | Consumer |
| --- | --- | --- |
| `effectOrigin` | `[x,y]`: independent sprite origin in untrimmed pixel-center coordinates | Effects |
| `effectPivot` | `[x,y]`: independent rotation pivot in untrimmed pixel-center coordinates | Effects |
| `contactAlignment` | `[x,y]`: point on the effect aligned to resolved target contact, in untrimmed pixel-center coordinates | Effects |
| `cotExtent` | `[minZ,maxZ]`: relative visual UO-Z interval for CoT; min <= max | Circle of transparency, roofs |
| `roofRole` | `none`, `roofComponent`, `cutoffCover` | Circle of transparency, roofs |
| `shadowCaster` | `default`, `never`, `classicSilhouette` | Shadows |
| `shadowOrigin` | `[x,y]`: independent classic caster origin in untrimmed pixel-center coordinates | Shadows |
| `phaseEligible` | boolean opt-in eligibility; no animation speed, phase or clock value | Animation phase |

All point and interval components are signed i16. Points use top-left origin, +X right/+Y down. The effect origin, rotation pivot and contact alignment are independent facts; absence of one never selects another. World/effect contexts never inherit from each other. `shadowOrigin` is independent of the physical clip origin, image center and light anchor. `cotExtent` is independent of `lightExtent` and Clips cover. These fields express authored visual intent only; consumers must preserve mounted state, step pacing, targeting and outgoing packets.

Each name can appear in `clear` to remove an inherited override and select canonical drawn-art fallback. Explicit `[0,0]`, `false`, `none` and `default` remain present values. Unknown/duplicate keys, nulls, overlapping clear/value names and malformed/range-invalid values are refused. Example effect row: `{"graphic":"0x1234","context":"effect","effectOrigin":[12,9],"effectPivot":[7,4],"contactAlignment":[0,0],"clear":["shadowOrigin"]}`. Original-authored fields overlay first, drawn-authored fields second; equal identities overlay once. Schema-1 files and old-only JSON continue to compile/load unchanged. New fields/clear bits select static binary schema 2; see pack-format.md for the additive layout. Shared static/season/light, effect/chair, roof/CoT, phase and caster consumers use these fields behind default-off `render_metadata` and their contained diagnostics. Clip geometry/profiles and placement patches remain their separate families.

Both new files use `{ "renderMetadata": 1, "kind": "statics" | "seasons", "records": [...] }` with optional `dependencies` in the existing metadata dependency format. Comments, trailing commas, decimal integers and `0x` IDs are supported. Unknown/duplicate properties and keys, nulls, invalid enums, oversized files/arrays, invalid ranges and conflicting clear/explicit values fail. Record order does not affect output. Shard input overrides only present fields over converter compatibility seeds. No JSON is shipped in the binary pack or read by drawing code.

Static records have `graphic`, optional `context` (`world` by default, or independent `effect`), and sparse fields:

| Field | JSON value / meaning |
|---|---|
| classification | `none`, `cave`, `vegetation`, `rock`, `passableVegetation`, or comma-separated flags |
| tree | `none`, `hatched`, `plain`, `impassableHatched`, `impassablePlain` |
| field | `none`, `fire`, `paralyze`, `energy`, `poison`, `stone` (visual class only) |
| fieldReplacement | `{ "graphic": 0, "hue": 0 }`; optional user visual replacement |
| chair | `[direction1, direction2, direction3, direction4, y, mirrorY, drawBack]`; directions -1..7, offsets i8 |
| lightEnabled | boolean, including explicit disable |
| lightShape | 0..255; uses existing canonical light shapes |
| lightColor | `{ "value": 0, "isHue": false }`; hue index or existing shader-color ID |
| lightClass | `unlisted`, `radial`, `surface`; per-emitter exception, with shape classes still in lightclass.bin |
| lightPoint | `[x,y]`, signed i16 pixels in untrimmed art, top-left origin, +X right/+Y down |
| lightExtent | `[minZ,maxZ]`, signed i16 relative UO Z units, inclusive extent, min <= max |
| facing | `none`, `x`, `y`, `both`; visual facing only |
| cot | `default`, `eligible`, `exempt`; explicit authored override only |
| clear | array of field names; reset to canonical drawn-art fallback |

Compatibility class/tree membership lives in the drawn canonical runtime fallback, not in the static seed. Authored `passableVegetation` (classification bit 8) contributes vegetation only when canonical drawn IsImpassable is false. Explicit `vegetation` (bit 2) remains unconditional, including for impassable shard art; it must not be globally filtered by IsImpassable. If both bits are present, unconditional vegetation wins.

The canonical tree fallback preserves the legacy Impassable test: impassable entries select their hatched/plain stump; passable entries add vegetation. Shards can author the same condition with `impassableHatched`/`impassablePlain`. Explicit hatched/plain policies classify trees regardless of that flag. Vegetation from classification and tree policies combines by union. For overlapping canonical candidate 0x12B6, passable art is vegetation and impassable art selects the plain tree stump without vegetation. Candidate 0x0C83 contributes vegetation only when passable, with no tree policy. CoT eligibility remains derived unless explicitly authored. Classifications and trees describe presentation, with no gameplay/collision changes.

`StaticVisualFacts.Overlay` applies fields and clears atomically per field. `ResolveStatic` overlays original facts then drawn facts, skipping the second overlay for equal IDs. An admitted placement patch overlays last using the map's guarded metadata view and real source key; a default key selects none. The client combines these authored facts with canonical drawn-art fallback and player options once for both renderers. Season replacement precedes player stump/field replacement; classification uses the final drawn identity with the documented overlay precedence.

Season records have `kind` (`land`/`static`), `graphic` (original identity), `season` (spring=0/summer=1/fall=2/winter=3/desolation=4), optional `replacement`, optional `visible`, optional `alternateReplacement` and `alternateVisible`, and optional `clear` containing the names of any of these four. Zero is a valid explicit replacement; false is valid explicit visibility. Clear removes that field from the merged season row. Lookup never chains replacements. Legacy foliage hiding still depends on canonical foliage/movability and is not duplicated into a dense visibility seed. Seasonal multipart membership retains explicit templates and original source bindings rather than adjacency; the compatibility seed emits no guessed groups.

With client `render_metadata` enabled, an explicit seasonal visibility field overrides the foliage-season default, while canonical no-draw flags and player presentation options still apply. A visible winter evergreen therefore needs `visible: true`; a replacement of `0` selects graphic zero rather than absence. The runtime combines passable vegetation and conditional tree policies with canonical **drawn** `IsImpassable`. Original authored static fields inherit through replacement unless a drawn field overrides or clears them. Effect rows remain independent of world rows. Static/season inputs are admitted once; loose customization is used only for an absent or rejected family. No authoring JSON, remap arrays or derived availability tables are read from or added to a shipping pack.

The alternate fields are what the client draws when the server sets character list flag 0x10000 and `seasonal_graphics` is on. The stock rows are made from `SeasonSwaps` (`Uo.Pack`), the one copy of the EA client's lists, which also decides what blocks: the trees and plants of the "New Legacy" client for spring, fall and winter, and the evergreens that keep their foliage in winter. The evergreens come from ClassicUO bfd69d853 and 80dcbe1f1, by tr1age (converter `RenderSeasonAlternates`). A graphic without alternate fields looks as it does without the flag. Only map statics change: houses, custom houses and boats keep their graphics. What depends on the place is code, not data: the snow on the land (`SeasonalLand`) and the eight areas that keep the map's graphics (`SeasonSwaps.UnchangedAreas`).

The converter checks the alternate fields against the pack's own `art/sprites.bin` and `data/tiledata.bin`, and logs the counts. It leaves out a replacement that has no art in this install; an older install gets fewer rows. It keeps one that blocks where the map's graphic does not, or the reverse: what blocks is the client's `season_blocking`, whatever is drawn. If the art is missing and the stock replacement would change blocking, the alternate is the map's graphic itself. A pack without art and tile data gets no alternate fields. Run `--only render-seasons` again after changing either.

A row that the player changed in `Data/Client/seasons.txt` wins over the alternate fields.

Season 5 (burnt, client 7.0.114 and newer) is not in the table: it is desolation with the trees and, with the flag, the land of `SeasonSwaps.BurntTrees` and `SeasonDefaults.BurntLand`. Stock rows that were corrected since a pack or `seasons.txt` was made (`SeasonDefaults.Replaced`, `ReplacedWinterLand`) count as the corrected ones.

Compatibility field/chair/light defaults live in converter `RenderStaticSeed`, and the stock seasonal replacements in `SeasonDefaults` (`Uo.Pack`), which the client also writes `seasons.txt` from; independent pre-migration fixtures test all IDs in both namespaces through five seasons, chair rows and emitter mappings. No art-dependent point, extent, facing, CoT or light-class correction is seeded. Shader-color curve definitions and canonical shape classes retain their existing owners. Authored dependency declarations require canonical providers; the CLI currently refuses unresolved declarations rather than guessing signatures.

The static compatibility seed emits no class/tree membership or negative-membership closure for seasonal replacement targets. Drawn canonical fallback preserves replacement-only compatibility behavior; only explicitly authored original/drawn class/tree overrides occupy the authored layer. Original conditional policies still inherit when a replacement has no overriding or clearing field. Clears select drawn canonical fallback; explicit `none` remains an authored value. Regenerate default static tables to remove the old compatibility fields; old published packs remain immutable authored inputs, and runtime resolution never infers seed provenance from field values. Actual user class/tree fields and other seed fields are retained.

### Pose/profile authoring and drafts

`--export-render-metadata <directory>` also writes empty `poses.json` and `profiles.json` templates. No stock anatomy, canonical frame-center formula, image occupancy or generic strip formula is exported as authoritative content.

Both roots use `renderMetadata: 1`; `kind` is `poses` with `records`, or `profiles` with `profiles`. Comments, trailing commas and `0x` IDs are accepted. Unknown or duplicate keys, null values, unresolved names, out-of-range integers, unreviewed records and stale source signatures are errors. Every pose/profile row requires `status: "reviewed"`. Each pose row requires its resolved body's `sourceSha256`. Names are stable ASCII IDs; profile names assign deterministic binary IDs by ordinal sorting.

Pose selectors: `body`, `pose` (`live`, `corpse`, `seated`), optional `action`, `direction`, and `frames: [first, exclusiveEnd]`. Omit increasingly specific selectors for body/action/direction defaults. `mirrorDirection` explicitly declares reuse for one other world direction. Explicit target-direction patches override reuse. `anchors` accepts `ground`, `riderSeat`, `launchMain`, `launchOff`, `contact`, `light`, `shadowOrigin`, each as `[x,y]` in signed untrimmed pixel-center coordinates. X reflection is `origW - 1 - x`; half-open slice edges reflect as `[origW-right, origW-left)`. Trim is never added to an authored anchor. Map footprints reflect by swapping map X/Y, not by negating screen X. Shared RenderProfileGeometry supplies draw/pick/deformation composition.

Pose `sliceProfile`, `footprintProfile`, `landmarkProfile` reference stable profile names. `invisible` is an explicit boolean. `clear` is an array of field names (including individual anchor names), selecting canonical fallback rather than inherited intent. Zero anchors and false are present values. Profile rows use `name`, `status`, optional `slices`, `footprint`, `landmarks`. Slices are `[left,top,right,bottom,depthOffset100,heightZ]`; pixel regions use half-open edges, depth offsets use signed hundredths of a tile-sum depth unit, height uses UO Z units (4 screen pixels/Z). Footprints use signed 1/256 map-tile X/Y relative to the physical ground anchor, solely for visual occlusion. Landmark points use the untrimmed frame and ascending Y for seated deformation. Profiles are interned once and independently referenced.

Build the dependency set into a new/test pack that already has the corresponding resolved animations:

```text
Uo.Converter --out <pack> --only render-poses,render-profiles --render-metadata <reviewed-directory>
Uo.Converter --out <pack> --only render-poses --verify-only [--render-metadata <reviewed-directory>]
```

Selecting either family builds/validates both; combining those partial stages with unrelated conversion stages is refused. Without reviewed input they build empty semantic tables, preserving fallback. The full asset converter remains the producer of resolved animations; pose/profile authoring is a separate partial stage. JSON never enters pack output.

Generate a read-only draft from a converted pack, or directly from an install through the existing body resolver:

```text
Uo.Converter --pack <pack> --bodies 200,400 --draft-render-metadata <new-report-directory>
Uo.Converter --uo <install> --client-version <version> --body-choices <bodies.json> --bodies <resolved-drawn-ids> --draft-render-metadata <new-report-directory>
```

An explicit finite body set is required. Optional `--render-metadata <directory>` validates reviewed source against that set without modifying it. The destination must not exist and cannot be under a published pack root. The tool writes only `poses.draft.json`, deterministic before/after PNG contact sheets and `index.html`. Each candidate has `draft` status, confidence, source-content hash and algorithm identity/hash; confidence does not confer correctness. The v2 draft locates bottom opaque support as a low-confidence contact candidate. No pack, manifest, reviewed JSON, baseline formula rows or semantic profile is generated. Review independent intent, remove draft provenance fields, bind to final converted content and explicitly mark reviewed before compilation. Encoding that changes visible pixels (e.g. BC7) requires revalidation against the final pack.

The slice validator deliberately requires a full untrimmed rectangular partition, including transparent regions. It does not accept authored holes even when current alpha would make those holes invisible. Consumers must still derive actual visible bounds from canonical art. Pack-source collection preflights frame counts and untrimmed pixel totals before atlas allocation/decoding; general binding caps retained source pixels at 64 Mi (256 MiB RGBA), and drafts use 4,096 frames/32 Mi pixels. Install collection enforces the budget as raw directions are decoded, before retaining copied source frames. Very large bodies need future streaming tooling rather than silently truncated drafts.

Mirrored reuse is admitted only when the actual target direction is mirrored, the source direction is canonical, and their untrimmed pixels, dimensions and centers agree. It follows actual converted content rather than assuming fixed world-direction pairs. Explicit target-direction patches follow the entire reused hierarchy; omitted target fields can still inherit canonical reuse. Draft previews and candidate anchors both use the actual world-direction reflection.

Install draft entry points also activate a thread-scoped raw-decoder guard before body-plan probes: encoded/decompressed directions are capped at 64 MiB, frame/group counts are bounded, individual dimensions are capped at 4096, and cumulative direction pixels are checked before allocation. BWT frequency expansion is checked before its legacy output allocation. The scope is restored on exit; ordinary converter runs retain their existing decoder policy.

### Pose consumption

`render_metadata` remains the default-off migration switch for item and pose facts. Pose/profile files are admitted together at session startup against their manifest descriptors, complete profile dependency and decoded resolved body content (`PackRenderPoseSource`). Atlas/page/global-frame relocation is not semantic identity. Malformed, stale or unsupported pose data disables the complete pose family and logs one reason; admitted item facts survive independently. There is no runtime authoring JSON, reload or MUL/UOP fallback.

`MUOC.Renderer.RenderProfileGeometry` owns metadata point, rectangle, mirror and inverse-picking transforms. Named points reflect as `width - 1 - x`; half-open rectangles reflect as `[width - right, width - left)`. Only fields marked by `PoseVisualFacts.Mirrored` reuse canonical coordinates. Logical direction rectangles are converted back to canonical texel ranges for sampling. Footprints retain their signed 1/256-tile map coordinates and exchange map axes on reflection; physical clip scans retain the supported Clips-family engine policy. Slice depth is `base + 1 + (DepthOffset100 + HeightZ) / 100`, before existing wet/wall policy: HeightZ uses the existing priority-Z contribution of 0.01 depth per UO Z, not screen pixels.

A mount's actual selected action and independently clamped frame determine its seat. An authored seat replaces the rider origin, including equipment; the canonical relative/absolute mount offset is not added again. Ground overrides position the authored pixel center at the layer's physical origin. Source coverage, strip order preparation, both draw sinks and picking share those transforms. Neutral animation records can name a rectangular source range; zero source width retains full-width fallback strips. Legacy recordings retain the resolved crop position. Admitted pose sessions retain separate neutral GPU and Legacy pick recordings of the actually drawn look, including relevant OFF recordings, page holds and first-sight waits. Cache matching uses effective recorded geometry: authored owner/switch changes invalidate, while neutral OFF recordings and neutral owner replacements preserve compatibility holds. Delayed neutral-to-authored requests still consult the new owner. When neither drawn nor current look has authored geometry, picking uses the existing path. Culling uses the same canonical frame/direction and draw mirror policy as extraction.

The client consumes live slices/ground/seat/visibility and supports ground/visibility with the existing seated deformation. Authored seated slice profiles and physical corpse polygons refuse the whole pose family with an explicit reason. Supported three-point vertical seated landmarks, presented launch/contact/light anchors and rectangular corpse slices have shared draw/pick/preparation consumers; those supported capabilities do not remove the two refusals. No pose facts enter mounted gameplay state, animation pacing, target eligibility or packet construction.

`MUOC_RENDER_POSE_CHECK=1` (developer builds only) checks neutral records against separate reference arithmetic and frozen fallback strips. Without wall rules it checks the exact strip/band/depth recipe; with wall rules it checks coverage conservation while leaving depth caps to the existing wall oracle. Source sampling and own-caster/land receiver policy remain unchanged: shadows use whole-frame source geometry and `gpu_shadow_source_parity`; slices keep the composite physical land anchor. Device/image acceptance and default-on decisions remain separate gates.

## Static clip metadata authoring

`clips.json` is optional converter input, never runtime JSON. `--export-render-metadata <directory>` includes an empty template. Compile or verify an immutable new/test pack with the install-free stage:

```text
Uo.Converter --only render-clips --out <new-pack> --render-metadata <directory>
Uo.Converter --only render-clips --out <new-pack> --render-metadata <directory> --verify-only
```

Select this stage alone. It preserves other files and capabilities, checks preserved inventory before writes, and replaces clips and manifest through `ReplacingFile`. A referenced shared profile must already be installed by the pose/profile stage. This stage does not replace profiles or reinterpret static records. Full pack verification also checks clips. Omitting the authoring directory compiles an empty clip family; verify-only without the directory verifies the installed family.

```json
{
  "renderMetadata": 1,
  "kind": "clips",
  "records": [
    { "graphic": "0x0035", "context": "world",
      "faces": [[[256, 0], [256, 256]]], "cover": [0, 20] },
    { "graphic": "0x0B3E", "profile": "counter-footprint", "origin": [0, 0] },
    { "graphic": "0x0036", "clear": ["faces", "cover"] }
  ]
}
```

Profile names refer to reviewed shared profiles; numeric local profile IDs are also accepted. Canonical export uses names. Physical origin and face endpoints use signed 1/256-tile map axes; cover is a relative UO Z interval, not pixels. Missing fields retain original-authored intent before canonical fallback; explicit zero/empty and clear are distinct. Unknown properties, duplicate keys/properties, overlapping clear/present fields, missing profiles, invalid tuples and bounds refuse input. There are no placement, serial or atlas keys. Dependencies can be omitted for automatic binding or supplied as the exact current Profiles/0 dependency. The canonical digest includes the normalized dependency.

See the clip schema section in pack-format.md for the current engine's narrower supported geometry. Unsupported data refuses compilation/session admission rather than becoming an approximate shape. No default vanilla clip corrections are included. `render_metadata` remains default off, and the existing `mobile_wall_order` key-mode policy must be active for mobile caps. Both renderers consume the same resolved wall scan; no additional rendering pass or quality preset is enabled.

### Visual body capabilities and weapon action classes

Reviewed pose JSON additionally accepts `visualBodyKind` (`other`, `human`,
`gargoyle`), `ghostTarget` (resolved body ID, including explicit zero), and
`actionProfile` (stable profile name). Each has its own `clear` name. Profiles
accept `weaponClass`: `none`, `idleTwoHanded`, `walkTwoHanded` or `twoHanded`.
An action reference to a geometry-only profile is invalid. Unknown values,
unbound ghost targets, conflicting clears and unused payloads are rejected.
The JSON envelope remains `renderMetadata:1`; the compiler chooses binary schemas.

These are visual facts. `human` admits humanoid drawing/equipment; `gargoyle` also
uses the existing client-version gate for gargoyle drawing. Neither changes the
mobile's gameplay human/race/dead properties. A ghost target replaces only the
visual animation body. Weapon classes replace only the inherited AnimID class
selection inside existing implicit action rules. Explicit server actions, canonical
animation type/flags, group conversion, movement and animation timing retain their
existing rules. Canonical action selection remains the timer's entry point; drawing
and picking explicitly request visual selection.

Pre-action classification consumes **body-wide Live defaults**, through
`RenderPoses.ResolveBody`; it does not pretend that action/frame zero is a wildcard.
Use those selectors for body kind, ghost target and action-profile selection.
The ordinary `ResolvePose` hierarchy still overlays all typed fields by the existing
body/action/direction/frame and clear rules. Equipment direction order remains in
`layerrules.bin`; when direction-order interning saturates, effective body/ghost/worn-hand action facts retain
the full evaluator inputs and project its direction result onto drawn slots. Absent, cleared, unrelated and action-specific-only facts retain the legacy cloak fallback.

Empty pose/profile authoring templates remain available without an install. To
export the finite inherited visual lists bound to a selected converted body set:

```text
Uo.Converter --export-render-visual-defaults <directory> --pack <pack> --bodies 400,401,402,403
```

The export writes `poses.json` and `profiles.json`, with actual source signatures,
for known visual rows in the supplied finite set. Include remap targets in that set
to export the corresponding bound ghost mapping. Generic range fallbacks are not
expanded into a dense table. This exports compatibility facts, not inferred anatomy;
normal reviewed pose/profile compilation and verification still apply.

Visual remap callers also supply the original canonical body to action selection.
When it differs, selection advances the shared random stream exactly as the canonical
call would, computes the visual answer from the original state, then restores the
canonical post-call state. Both selections' roll counters inhibit cache reuse.
New mount/per-layer visual calls use an empty canonical baseline; a suppressed mount
retains its canonical call's random effect. This prevents authored body capabilities
from shifting later idle/timer randomness. No animation clock or timing rule is added.

Per-layer picker/readiness selection is activated by effective body/ghost or
hand action-profile facts. An inherited gargoyle with no such facts retains the
legacy parent-group fallback, including its existing limitations; the global switch
alone does not change old-pack fallback choices.

Sparse per-placement static/light facts use [placement fact patches](render-placement-patches.md). Their presence/clear fields reuse static schemas without changing membership placement records.

### Classic shadow caster facts

Reviewed pose rows accept `shadowCaster`: `default`, `never`, or `classicSilhouette`,
and `clear` accepts `shadowCaster`. The same policy already exists in static schema 2.
Default/absent/cleared policy retains canonical eligibility; never suppresses the silhouette;
classic silhouette opts an ordinary static into the existing caster path. Profile shadow
settings and the current mobile shadow-state eligibility still apply. No visual metadata
changes mounted state, movement timing, targeting or packets.

The default-off `render_metadata` switch controls these consumers in both renderers.
`shadowOrigin` positions the **unprojected** full silhouette independently of the visible
body's ground point and effect origins. Pose points align to the existing shadow-layer
anchor (including the existing mounted-rider shadow displacement). Static points align to
(tile screen X + 22, tile screen Y + 44). Mirrored pose reuse reflects pixel centers by
width - 1 - X. Missing origins retain the exact previous placement. Trim and indexed source
sampling remain source policy; no metadata offset corrects a sampling defect.

Classic shear, half-height projection, -10 translation, depth/order and physical land
anchor remain engine policy. Legacy static shadows retain their existing pass state;
GPU shadow passes retain their existing no-write policy. No receiver tags, silhouette
copies, alternate projection, tier policy, corrected stock rows or default enablement are added.
Mobile reach includes authored shadow placement under existing reach caps. New static casters and authored origins
use a cached conservative walk envelope and exact projected object bounds; extreme custom
pivots can greatly widen traversal. That cost is unmeasured and requires content-specific
acceptance before release. Replay-session integration and device/performance acceptance
remain separate work.

An authored caster already in a Legacy opaque mesh keeps its mesh visibility and
submission order. Its additional transparent-queue entry is explicitly marked
shadow-only and emits no second opaque quad, including when world effects split the
late pass. The transient mark clears each frame; it is not a caster/receiver tag.

Caster policy does not select the body's opaque/transparent queue. Existing canonical
whole-object routing stays unchanged, including for multis whose views do not cast
shadows. `never` removes shadow geometry while preserving the body's submission order.


### Authored enclosure regions

A reviewed profile can carry `enclosure` with required `template`,
`contentSocket`, `frontSocket`, `rearSocket`, `content`, `front`, and `rear`
properties. Region arrays contain exactly six integers. Unknown/duplicate
properties, missing fields, ambiguous socket pairs, mixed profile kinds and
invalid regions are refused. Compile/export uses the existing
`render-poses,render-profiles` stage and preserves unrelated metadata through
its existing dependency checks. No stock enclosure rows or inferred placement
membership are generated. See [render-enclosures.md](render-enclosures.md)
for the complete socket and local-coordinate contract. Pack build/verify requires
an admitted group catalog with the referenced front/rear sockets; install groups
first. Group edits preflight existing enclosure bindings before replacing files.
