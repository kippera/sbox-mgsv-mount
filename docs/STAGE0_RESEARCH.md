# Stage 0 research: archives, load order, dictionaries, s&box side

Written 2026-12-17. **Verified** means checked against the installed games or the s&box binaries on this machine.
**Inferred** means reasoned from community tools or docs and not proven on data. Research scripts (throwaway
Python, not part of the mount) and extracted system files live outside the project, in the session scratchpad under
`agents/research/`.

## Short answers

- **TPP, vanilla data from this SnakeBite install** (first archive that has a hash wins):
  1. `master/0/00.dat.original`, `master/0/01.dat.original` (the patch layer)
  2. `master/1/MGSVTUPDATEV0110/0/00.dat`, `.../0/01.dat` (the embedded DLC)
  3. `master/data1.dat`
  4. `master/chunk0.dat.original`, then `chunk1.dat` .. `chunk4.dat`
  5. `master/texture0.dat` .. `texture4.dat`

  Skip `a_chunk7.dat`, `a_texture7.dat` (SnakeBite-built copies), the modded `0/00.dat`, `0/01.dat` and `chunk0.dat`,
  `e2f*.dat` (WMV videos) and everything in `mgo/` (MGO3).
- **GZ:** `data_01.g0s` and `data_02.g0s`. They share no hashes, so order doesn't matter. `data_00.g0s` is a WMV video.
- **Dictionaries:** `kapuragu/mgsv-lookup-strings` names **100%** of TPP path hashes and 99.7% of GZ hashes. Its FPK
  dictionary resolves 95.7% of GZ's MD5-only fpk names. TPP fpks need no dictionary at all. There is no licence.
- **s&box data files:** `BaseGameMount.ProjectFileSystem` is internal, so mount code can't use it. Use
  `FileSystem.Mounted.ReadAllText( "dictionary/qar_dictionary.txt" )`. This compiles, but still needs a check in
  s&box. Fallback: embed the deflated text in code (237 KB).
- **Several mounts in one assembly:** every non-abstract `BaseGameMount` subclass is picked up. The `.sbproj`
  `"Mounts"` list is optional.
- **MD5:** `System.Security.Cryptography.MD5` is on the whitelist, and a test build with `MD5.HashData` passed.

## 1. TPP archive layout and load order

### What the game reads (verified)

The exe (`mgsvtpp.exe`) contains the strings `master`, `foxfs.dat`, `foxpatch.dat`, `00.dat`, `01.dat`,
`%s%s\chunk0.dat` and `%s%s\%llx.dat`. The game opens `master/chunk0.dat` first and reads **`foxfs.dat` from inside
it**. Note that this is chunk0, not `0/00.dat`. The entry hash is `0xac8445ada1c810e4`, which equals
`HashFileNameWithExtension("/foxfs.dat")`. Vanilla `foxfs.dat`, from `chunk0.dat.original`:

| Element | Content |
| --- | --- |
| `<safiles>` | 5 codes; in hex they are the `e2f…` file names (`%llx.dat`), which are ASF/WMV videos |
| `<layout dataroot="master" locater="1" sqar="1"/>` | archives live in `master/`, SQAR format |
| `<chunks>` | id 0 `cypr` chunk0/texture0, 1 `base` chunk1/texture1, 2 `afgh` chunk2/texture2, 3 `mtbs` chunk3/texture3, 4 `mafr` chunk4/texture4, 5 `mgo` (no files) |
| `<qars>` | 12 extension ids routed to `data1.dat`: 164 fmtt, 2056 sdf, 1740 ffnt, 2609 fox2, 7189 parts, 1591 fox, 3832 subp, 3609 json, 796 lua, 5533 xml, 1752 bnk, 1439 fsop |

The extension ids are mapped with GzsTool's extension list (no collisions). `data1.dat` really holds subp 489,
lua 120, ffnt 6, fsop 4, fmtt 2, json 1 and bnk 1. `fox2` and `parts` are listed but live inside fpks.

`foxpatch.dat` is inside `master/0/00.dat`, hash `0xac84c1d94d86e6f1`. It declares patch version 103 and
`<dlc content_id="MGSVTUPDATEV0110" embed="1"/>`, plus `<additionalimages><image name="mgo"/>`. The DLC folder
`master/1/MGSVTUPDATEV0110/0/00.dat` carries its own `foxdlc.dat` (`addon="1"`). So there are three layers:

- the patch, `master/0/{00,01}.dat`
- DLC, `master/1/<content_id>/0/{00,01}.dat`
- the base data, foxfs chunks plus data1

In each pair, `00` holds non-texture files and `01` holds textures (`ftex` and `N.ftexs`).

### Archive inventory (verified, read with a GzsTool-equivalent reader)

All archives are SQAR version 1. `chunk*`/`data1`/`a_chunk7`/update `00` have flags `0x3001e0`; `0/00.dat` has
`0x3011e0`; texture archives `0x3000e0`/`0x3010e0`. All use 1 KB block alignment (shift 10).

| Archive | Entries | Main contents | Not in earlier archives* |
| --- | ---: | --- | ---: |
| `0/00.dat.original` | 896 | fpk 336, fpkd 268, pftxs 229, lua 54, fsm 4, sbp 3, fsop 1, foxpatch.dat | 896 |
| `0/01.dat.original` | 1,102 | ftex/ftexs | 1,102 |
| `1/MGSVTUPDATEV0110/0/00.dat` | 712 | fpk/fpkd/pftxs 237 each, foxdlc.dat | 556 |
| `1/MGSVTUPDATEV0110/0/01.dat` | 5,585 | ftex/ftexs | 5,480 |
| `data1.dat` | 623 | subp, lua, ffnt, fsop, fmtt, json, bnk | 568 |
| `chunk0.dat.original` | 2,885 | fpk/fpkd 1,142 each, pftxs 503, fsm 65, sbp 32, foxfs.dat | 2,697 |
| `chunk1..4.dat` | 4,375 / 14,115 / 1,948 / 13,722 | fpk, fpkd, pftxs, sbp, fsm; chunk1 also 255 wem | 4,360 / 13,799 / 1,824 / 13,383 |
| `texture0..4.dat` | 33,359 / 8,804 / 21,059 / 14,796 / 16,557 | ftex + 1..5.ftexs | 33,131 / 8,804 / 20,926 / 11,576 / 10,570 |

\* counted in the order of this table. There are 129,672 distinct vanilla hashes in total.

### Priority (overlaps verified, which side wins inferred)

Comparing every pair of vanilla archives by hash and stored MD5 gives this:

- **Real conflicts exist only between the patch layer and the base data.**
  - `0/00.dat.original` shares 188 hashes with chunk0, 15/28/40/19 with chunk1–4 and 55 with data1. All but 3
    of those differ in content.
  - `0/01.dat.original` shares 66 hashes with texture0, and 59 differ.
- **Every other overlap is byte-identical**, so its order doesn't matter:
  - the DLC with the patch (156 + 105 hashes)
  - the DLC with texture0–4
  - chunk0 with chunk2/3/4
  - texture2/3/4 with each other
- The patch must win, which is inferred but strongly supported:
  - SnakeBite installs every mod into `0/00.dat` and `0/01.dat`, and those mods do override chunk files.
  - SnakeBite's `GzsLib.ReadBaseData` lists archives "in priority order" (`a_chunk7`, `data1`, `chunk0..`), and
    `a_chunk7` holds the old `00.dat` contents.
  - SnakeBite's rewritten `foxfs.dat` puts `a_chunk7` as chunk id 0, ahead of `chunk0`, which implies lower chunk
    ids win.
  - Sources: `TinManTex/SnakeBite@c277457`, `SnakeBite/Classes/GzsLib.cs` (ReadBaseData) and
    `SnakeBite/Classes/ModManager.cs` (AddChunks, MoveDatFilesClean).
- **`mgo/` must not be mixed in.** `mgo/chunk0.dat` and `mgo/texture0.dat` are MGO3's own data: 26 of 88 hashes
  shared with chunk0 differ, and 8 of 4,845 with texture0. A mount for MGO would be separate.

### This modded install (verified)

| File | Finding |
| --- | --- |
| `snakebite.xml` | SnakeBite 0.9.2.5, game 1.0.15.4, 3,822 recorded mod entries |
| `chunk0.dat` vs `.original` | Same 2,885 hashes and the same stored MD5 for all but one entry (`foxfs.dat`, with `a_chunk7` and the extra chunks added). Recompressed, so 1,483 stored sizes differ. Either works; prefer `.original`. |
| `a_texture7.dat` | Byte-identical to `0/01.dat.original` (`cmp`, sha256 `23c32461…`) |
| `a_chunk7.dat` | Built by SnakeBite: `00.dat.original` minus its 54 lua files and `foxpatch.dat`. All 841 hashes and MD5s match `00.dat.original`. |
| `0/00.dat`, `0/01.dat` | Modded: 1,485 + 1,516 entries, 1,828 hashes not in any vanilla archive. `01.dat` also holds the 54 vanilla lua. |

**Rule for the mount:**

- If `master/0/00.dat.original` exists, read `00.dat.original`, `01.dat.original` and `chunk0.dat.original`
  instead of the plain files.
- Else, if `master/a_chunk7.dat` exists (SnakeBite with no backups), read `a_chunk7.dat` and `a_texture7.dat` in
  their place and skip `0/00.dat` and `0/01.dat`. This loses only 54 vanilla lua scripts.
- Otherwise read `0/00.dat` and `0/01.dat`.
- Enumerate `master/1/*/0/{00,01}.dat` rather than hard-coding the DLC name.

### Format facts for the QAR reader (verified)

- **Size fields are swapped from GzsTool's names for version 1.**
  - The entry header word at +8 (xor `0x11C22050`) is the **stored** size; +12 (xor `0xD05608C3`) is the
    **unpacked** size.
  - Proof: SnakeBite's recompressed chunk0 changes the first field and keeps the second.
  - Decompressing an entry gives exactly the second field's length, and MD5 of the unpacked data equals the stored
    MD5.
  - GzsTool still works only because zlib stops at the end of its stream.
- The header's "unknown count" (xor `0xD05608C3`) is non-zero in `chunk4.dat` (4) and `mgo/texture0.dat` (6). There
  are 16 bytes per item after the section table; GzsTool skips them.
- GzsTool hashes with the NuGet package `CityHash.Net.Legacy` 0.1.1, which is **CityHash v1.0.x, not v1.1**. A port
  of v1.0.x plus GzsTool's `HashFileName` reproduced 3,822 of 3,822 path-and-hash pairs recorded in `snakebite.xml`.
- Key extension ids (`hash >> 51`): fpk 2629, fpkd 7594, pftxs 5727, ftex 685, 1–6.ftexs 5720/5806/2787/2038/4971/2084,
  lua 796, sbp 5980, fsm 3131, dat 5520, wem 422, fmdl 4244, fv2 3089, parts 7189, fox2 2609.
- MetaFlag entries (bit 50) are rare: 9 in `00.dat.original`, 29 in data1, 3 in chunk0.

## 2. Ground Zeroes (verified)

- `MgsGroundZeroes.exe` names `data_00.g0s`, `data_01.g0s` and `data_02.g0s`. There is no foxfs-style list.
- `data_00.g0s` starts with the ASF header GUID and has no g0s footer: it is a **WMV video**, not an archive.
- `data_01.g0s` has 15,329 entries (textures; 4,009 start with `FTEX`). `data_02.g0s` has 893 entries (fpk/fpkd,
  pftxs and the rest). They have **no hashes in common**, so their order doesn't matter.
- The footer is 20 bytes: count, `0x71610000`, entry-table offset in 16-byte units, 0, 20. The entry table is plain
  `u64 hash, u32 offset/16, u32 size`.
- Path hash: GzsTool's `HashFileNameLegacy(line) & 0xFFFFFFFFFFFF` matches 16,176 of 16,222 entries with
  `gzs_dictionary.txt`.
- The extension is **not** a name hash. `hash >> 52` is a small ordinal: 96 and 52 (4,009 each), then 97, 98, 99,
  36, 100, 5, 6, 86, 58, 101, 104, 2, 0, 103, 90, 32 and 35. It needs a fixed table (see the old GzsTool g0s code).
  The texture counts (4,009 / 3,341 / 2,361 / 1,345 / 259) suggest ftex and 1–5.ftexs sit at 52 and 96–100. This is
  inferred; the g0s reader owns it.

## 3. Name dictionaries

### QAR path names

Coverage is the share of distinct path hashes on this install that the dictionary names. It was computed by hashing
every line.

| Source | File | Lines / size | Last change | Licence | TPP (44,195) | TPP textures | MGO | GZ |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **kapuragu/mgsv-lookup-strings** (fork) `c26cd1b` | `GzsTool/qar_dictionary.txt` | 63,805 / 4.28 MB | 2026-12-16 | none | **100%** | **100%** | 99.9% | 99.7% |
| same | `GzsTool/gzs_dictionary.txt` | 4,703 / 338 KB | 2024-12-19 | none | – | – | – | **99.7%** |
| TinManTex/mgsv-lookup-strings `0d50b08` | `GzsTool/qar_dictionary.txt` | 51,969 / 3.40 MB | 2023-06-28 | none | 84.4% | 73.7% | 69.9% | – |
| Atvaark/GzsTool `384cb81` | `GzsTool/qar_dictionary.txt` | 50,817 / 3.35 MB | 2018-04-09 | MIT | 82.1% | 70.0% | 67.9% | – |
| emoose/MGSV-QAR-Dictionary-Project `1b2ee59` | `qar_dictionary.txt` | 50,819 / 3.35 MB | 2018-03-02 | none | 82.1% | 70.0% | 67.9% | – |
| TinManTex/SnakeBite `c277457` | `qar_dictionary.txt` | 39,047 / 2.58 MB | 2022 | zlib-style (non-commercial clause) | 76.5% | 60.5% | 61.0% | – |
| kapuragu/FoxQarXml (MIT, 2026-12-14) | GzsTool XML listings of archives | – | – | MIT | research aid, not a dictionary | | | |

In all of them the format is one path per line with no extension, e.g. `/Assets/tpp/chara/sna/Scenes/sna0_main0_def`.
21 lines carry an extension; hashing cuts at the first dot anyway.

**Chosen:** the kapuragu `qar_dictionary.txt` and `gzs_dictionary.txt`. `gzs_dictionary.txt` has 19 lines that are
not in `qar_dictionary.txt`, so both are kept as separate files. TPP uses `HashFileName`; GZ uses
`HashFileNameLegacy`.

### FPK entry names

FPK entries store a name plus the MD5 of the real name. When the two don't match, the real name is only known from a
dictionary of full paths matched by MD5.

- **TPP: no dictionary needed (verified).** All 34,352 fpk/fpkd in the patch, the DLC and chunk0–4 hold 208,437
  entries, and every stored name's MD5 matches.
- **GZ:** 296 fpk/fpkd hold 10,721 entries, and 2,702 of them are MD5-only names.

| Source | Lines / size | GZ names resolved | Licence |
| --- | --- | --- | --- |
| **kapuragu (= TinManTex upstream)** `fpk/fpk_dictionary.txt` | 1,659 / 132 KB | **2,586 / 2,702 (95.7%)** | none |
| Atvaark/GzsTool `fpk_dictionary.txt` (same as SnakeBite's) | 2,062 / 158 KB | 2,124 (78.6%), adds nothing beyond the above | MIT |

**Chosen:** kapuragu `fpk/fpk_dictionary.txt`. The files and their provenance are in `Assets/dictionary/SOURCES.md`.

## 4. s&box side

### a) Reading a data file shipped with the mount

- **`ProjectFileSystem` is not usable (verified).**
  - `Sandbox.Mounting.BaseGameMount.ProjectFileSystem` is documented as "the folder or project this mount was loaded
    from".
  - The IL shows it set in `Register()`, which `MountHost.Create` calls **before** `Initialize`, and rooted at
    `mounts/<Name>/` (Register creates `Mounts/<ident>/thumbs/` under it).
  - But the getter is `internal`: a test build in a subclass failed with "The name 'ProjectFileSystem' does not exist
    in the current context".
- **Recommended:** `Sandbox.FileSystem.Mounted.ReadAllText( "dictionary/qar_dictionary.txt" )`, or `OpenRead`.
  - It compiles under s&box's whitelist (verified by a test build).
  - The mount's `Assets/` folder is served without the `Assets/` prefix. The Fallout 3 mount loads
    `materials/fallout/*.vmat` and `shaders/fallout*.shader` from its own `Assets/` folder this way.
  - Reading a loose `.txt` through it at runtime is **not yet verified**. Log `FileSystem.Mounted.FileExists(...)`
    in `Mount()` on the first run.
  - Load it in `Mount()` (a worker thread), not `Initialize`.
- **Fallback:** generate a C# file holding the deflated dictionary as a base64 string, and unpack it with
  `DeflateStream`. qar_dictionary goes from 4.28 MB to 237 KB deflated (316 KB as base64); gzs goes to 25 KB and fpk
  to 10 KB.
- **Size:** no documented limit. The installed mounts ship 0.7–181 MB of `Assets/` (NaturalSelection2 181 MB,
  SourceEngine2 139 MB), so 4.75 MB of text is fine. Parsed, it is roughly 64k strings, about 10 MB of RAM.
- **Publishing later:** `.sbproj` `"Resources"` takes "paths and wildcard patterns for files to always publish …
  loose files are included unchanged". Add `dictionary/*.txt` there if the mount is ever published.
- **Game files:**
  - Facepunch's mounts use `context.GetFileSystem( AppId )` in `Initialize`. It returns a read-only filesystem rooted
    at the install ("the mount … never sees … a real disk path").
  - Archives then come from `fs.OpenRead( "master/chunk0.dat" )`, a Stream, which is what the readers take.
  - The skeleton only calls `IsAppInstalled` so far.

### b) Several mounts in one assembly (verified)

- `MountHost.GetMountTypes(assembly)` returns every type that is assignable to `BaseGameMount` and not abstract
  (IL of `Sandbox.Mounting.dll`).
- Facepunch's SourceEngine project hosts 23 mounts (css, hl2, tf2, r2, …) with `"Mounts": []`. GoldSrc, Unity,
  SourceEngine2, SeriousEngine3 and Overgrowth also use `[]`; Doom, IdTech3, Quake, NS2 and UnrealEngine2 list
  their idents.
- `ProjectConfig.Mounts` is documented as "a list of mounts that are required", for game projects and the editor's
  `InitMountsFromConfig`, not for registration.
- Our `["mgsvtpp","mgsvgz"]` is harmless and optional. Shared base classes must be `abstract`, as Facepunch's
  `ValveGameMount` is.

### c) MD5 (verified)

- `Sandbox.Compiling.dll` whitelists `System.Security.Cryptography.MD5*`, `HashAlgorithm*` and `SHA1/256/512*`.
- A test build with `MD5.HashData( bytes )` and `MD5.Create().ComputeHash( bytes )` passed.
- Facepunch's SourceEngine and Unity mounts use `SHA256.HashData`.
- The MGS1 mount's own `Md5.cs` was a choice, "so the mount doesn't depend on the cryptography namespace", not a
  whitelist block. Use `MD5.HashData`; keep a local MD5 only if a future whitelist drops it.
- Note: `Sandbox.Compiling.dll` changed on 2026-12-17 (s&box updated today). Per MOUNT_LEARNINGS, rebuild the
  installed mounts if any stop loading.

## 5. References for later stages

| Format | Reference | Licence |
| --- | --- | --- |
| Most formats (fmdl, ftex, fv2, mtar, gani, lba, htre, tre2, fox2, frt, nav2, …) | kapuragu/FoxEngineTemplates: 010 Editor templates, updated 2026-12-17 | MIT |
| fmdl | BobDoleOwndU/FMDL-Studio-v2: Unity C# importer/exporter, active 2026-12 | MIT |
| fmdl | BobDoleOwndU/FmdlTool (2017) | none: read only |
| ftex / ftexs | Atvaark/FtexTool: ftex+ftexs to DDS | MIT |
| fox2, parts, fsd and other DataSet XML | Atvaark/FoxTool | MIT |
| fv2, frig, fmtt, lba, fox2 (F#) | youarebritish/FoxLib (FormVariation, FoxRig, MaterialParamBinary, GimmickLocator, DataSetFile2) | MIT |
| fv2 | BobDoleOwndU/FvTwool (2024) | none: read only |
| mtar / gani | BobDoleOwndU/MtarTool (2025-12) | none: read only |
| mtar, parts builder | Joey35233/FoxKit-3 (Unity, 2026-11) | MIT |
| lba | youarebritish/LbaTool | MIT |
| htre (terrain) | youarebritish/HtreTool (2021) | none: read only |
| General editor | youarebritish/FoxKit (2024) | MIT |
| Archives (QAR, fpk, pftxs, sbp) | Atvaark/GzsTool `384cb81` | MIT |
| Load order and modded installs | TinManTex/SnakeBite `c277457` | zlib-style with a non-commercial clause: read, don't copy |
| Hash and string lists for later formats (mtar, fmdl strings, lba, fv2) | kapuragu/mgsv-lookup-strings | none |
