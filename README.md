# Fox Engine mount for s&box

Mounts Metal Gear Solid V from the installed Steam games, reading their own archives. Private project: the game data
stays in the game folders; nothing extracted from it is committed or published.

## Status

✅ supported · ⚠️ partial · ❌ not supported · ➖ not applicable · ❔ unverified

Only what has been checked in s&box counts as supported; offline checks alone are noted as ❔.

| Game | Ident | Maps | NPCs | Weapons | Vehicles | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Metal Gear Solid V: The Phantom Pain](https://store.steampowered.com/app/287700) | `mgsvtpp` | ❌ | ❌ | ❌ | ❌ | ✅ | ❌ | ❌ | ⚠️ |
| [Metal Gear Solid V: Ground Zeroes](https://store.steampowered.com/app/311340) | `mgsvgz` | ❌ | ❌ | ❌ | ❌ | ✅ | ❌ | ❌ | ⚠️ |

Models and Materials are static props (stage 1), checked in s&box on 2026-12-17 for both games. Materials are partial:
"layer" materials whose layer sits on the second UV set (579 TPP and 107 GZ surfaces, mostly rocks, cliffs and
buildings, plus D-Dog's coat) still draw only their base colour, and 21 TPP models stay white because the game dresses
them from tables the mount doesn't read yet (avatar, some bosses, Mother Base glass). Layered materials on the first
UV set and default form variations (animal coats, weapon paint, horse gear) were checked in s&box on 2026-12-17.
People appear as separate pieces (a body without its head, hair or chosen outfit parts): the game assembles them from
several models and tables, which is stage 2.

What the features above are built on:

| Format | What it is | TPP | GZ | Notes |
| --- | --- | --- | --- | --- |
| `.dat` (SQAR) | Archive | ✅ | ➖ | 15 archives, 129,672 files, all named. SnakeBite installs read the vanilla backups. |
| `.g0s` | Archive | ➖ | ✅ | 2 archives, 16,222 files, 99.7% named. `data_00.g0s` is a video. |
| `.fpk` / `.fpkd` | Package | ❔ | ❔ | Every package in both games parses offline (33,620 packages, 210,256 files inside). |
| Path dictionaries | File names | ✅ | ✅ | `Assets/dictionary`, compiled into the mount at build time (`tools/embed/dictionaries.py`). |
| `.fmdl` | Model | ✅ | ✅ | Static props from the meshes the game draws by default (LOD0). All 6,886 TPP and 754 GZ models convert offline with no errors; not yet seen in s&box. |
| `.ftex` / `.ftexs` | Texture | ✅ | ✅ | Every texture converts offline (TPP 26,414 including 4,152 found only in `.pftxs`; GZ 4,047); every texture a prop uses is found. Not yet loaded in s&box. |
| `.pftxs` | Texture bundle | ❔ | ❔ | Read for the TPP textures the archives lack (the bundle next to the model's package). GZ's hold nothing new. |
| `.fv2`, `.parts`, `.frig` | Character assembly, skeleton | ❌ | ❌ | Stage 2 |
| `.mtar` / `.gani` | Animation | ❌ | ❌ | Stage 3 |
| `.fox2`, `.lba`, `.htre`, `.tre2` | Map data | ❌ | ❌ | Stage 4 |
| `.veh` / `.vdp` | Vehicle setup | ❌ | ❌ | Stage 6 |
| `.sbp` / `.wem` / `.bnk` | Sound | ❌ | ❌ | Not planned yet |

In s&box a mount is indexed the first time something uses it: expand the game under **Games** on the spawn menu's
Props page, or pick it on the menu's maps page. The log (`logs/sbox.log`) then shows `MGSV TPP mount: …` /
`MGSV GZ mount: …` with file counts and timing.

## Stage 1: how to test

Install with `tools/install.sh`, restart s&box, start a Sandbox game and open the spawn menu's **Props** page. Under
**Games**, expand a game; its models are listed by their game folders (the game's own paths, starting at `Assets`).
Expanding a game the first time indexes it (TPP takes a few seconds on the first run, then about a second).

| # | Game | Spawn-menu path (under the game) | What to look at |
| --- | --- | --- | --- |
| 1 | The Phantom Pain | `Assets/tpp/common_source/environ/mother_base/cm_mtbs_stpl001/scenes/cm_mtbs_stpl001_sign003` | "SAFETY FIRST" poster: text reads left to right, not mirrored or upside down; 37 x 49 in. |
| 2 | The Phantom Pain | `Assets/tpp/environ/object/afghanistan/wood_box/afgh_wdbx001/scenes/afgh_wdbx001_wdbx001` | Stack of wooden crates: wood grain, plank edges and nails lit sensibly (normal map), stands on the floor, can be pushed (about 300 kg). |
| 3 | The Phantom Pain | `Assets/tpp/environ/object/afghanistan/toilet/afgh_tlet001/scenes/afgh_tlet001` | Outhouse with a water drum on the roof (about 3.5 m tall): three materials; collision is surface slabs, so the inside isn't filled in. |
| 4 | Ground Zeroes | `Assets/tpp/environ/object/guantanamo/container/gntn_cntn001/scenes/gntn_cntn001` | 20 ft shipping container (243 in long, doors on +X, rust along the bottom): metal shine from the specular map. |
| 5 | Ground Zeroes | `Assets/tpp/environ/object/guantanamo/fence/gntn_fenc001/scenes/gntn_fenc001_brbw001` | Chain-link fence with barbed wire: the mesh and wire are cut out (see-through between the wires) and visible from both sides. |

Also worth a glance: a drum (`.../guantanamo/drum/gntn_drum002/scenes/gntn_drum002`, rolls), and anything under
`Assets/tpp/chara` (characters load as static meshes in their bind pose until stage 2).

What to report: anything mirrored, inside out (see-through from outside) or the wrong way up; surfaces that look
embossed the wrong way (bolts sunk in instead of raised: the normal map's green channel); white, black or
checkerboard surfaces; props that fall through the floor or explode. `logs/sbox.log` lines starting `MGSV TPP mount:` /
`MGSV GZ mount:` say how many models and textures were registered, and name any model or texture that failed or
took over half a second.

How props are built:

- **Meshes:** every mesh the game draws by default at its highest detail. Shadow casters and meshes in hidden groups
  (broken pieces, glows, alternative parts) are left out. Converted from Fox Engine (Y up, metres, clockwise) to s&box
  (Z up, inches, counter-clockwise); front views of the poster, crates, drums, container and outhouse were checked in
  offline renders.
- **Materials:** the mount's own shader (`Assets/shaders/fox.shader`) reads the game's colour (`_bsm`), normal
  (`_nrm`, x in alpha, y in green) and specular (`_srm`: red specular, green roughness, blue metalness) textures as
  stored. Cut-out, alpha-blended, additive, two-sided and unlit surfaces follow the mesh's render flags.
  - **Paint layers:** `Layer_Tex_SRGB` through `LayerMask_Tex_LIN` (mask in red), at the layer's own UV repeat and shift:
    `LayerMul` techniques multiply (`base × lerp( 1, layer, mask )`), `LayerBl` ones blend (`lerp( base, layer, mask )`).
    Layers on the second UV set aren't drawn yet.
  - **Form variations:** the game dresses many models at runtime (animal coats, weapon paint, horse gear). The TPP mount
    reads every `.fv2` and applies each model's default variation (its `default/` file, else the closest name in the
    mirrored `fova` folder; 438 models). GZ needs none.
  - Not used yet: detail normals, dirt and blood, and the game's material-parameter tables. Missing textures fall back
    to white / flat / mid-rough. Textures are loaded at most 2048 px across.
- **Collision and weight:** one convex hull of the solid surface for props up to 100 in long; bigger ones get surface
  slabs (as in the Fallout 3 mount) so doorways and truck beds stay open. Bullets hit the exact surface. Weight is the
  hull's volume times a density guessed from the name (hollow props 150 kg/m³, wood 250, metal containers and drums
  300, stone and sandbags 2200), between 0.5 and 2000 kg.
- **Hidden from the spawn menu:** shadow casters and collision helpers (`/shadow/`, `/collision/`, `_shdw`, `_coll`:
  10 in TPP, 1 in GZ) and GZ's one model whose path is unknown. They are still loadable by path. 7 TPP and 5 GZ listed
  models have nothing drawn by default (e.g. debris pieces only shown when something breaks) and load empty.

## Scripts

- `tools/build.sh` compiles the mount with s&box's own compiler (same API whitelist as the game) and its shader with
  s&box's shader compiler into `build/`.
- `tools/install.sh` builds and copies it to `<s&box>/mounts/FoxEngine`. Restart s&box to pick it up.
- `tools/verify.sh` checks the game files offline, without starting s&box. It compiles `Code/Formats/*.cs` together
  with `tools/verify/*.cs` into a console tool. `SKIP_BUILD=1` skips the s&box build first. Probes are switched on
  with environment variables (listed in `tools/verify/Program.cs`): `INDEX=1`, `FTEX=1`, `FMDL=1` and `PROPS=1`
  (`PROPS_TEX=1` also converts every texture the props use).

Game folders default to the 2 TB Steam library; override with `TPP_DIR`, `GZ_DIR` and `SBOX_DIR`.

There is no .NET SDK on this machine: the scripts borrow the system `dotnet` launcher and point it at s&box's bundled
runtime, and the verify tool is compiled with Mono's `csc` (Roslyn 3.9). That is why `Code/Formats` is written in
C# 9 with no s&box types: the same files compile in both places.

## Layout

- `Code/Formats/` holds the file format readers and the engine-neutral prop conversion, with no s&box dependencies.
- `Code/Resource/` holds the s&box loaders: models (`PropLoader`), textures (`FtexLoader`) and materials.
- `Assets/shaders/fox.shader` is the prop shader.
- `Code/Mounts/Tpp`, `Code/Mounts/Gz` hold one `BaseGameMount` per game, as in Facepunch's SourceEngine mount project.
- `Assets/dictionary/` holds community path dictionaries. The archives name files by hash only; see
  `Assets/dictionary/SOURCES.md` for where each came from and its licence status.
- `docs/` holds research notes and the staged plan.

## Modded installs

SnakeBite replaces some archives and keeps the vanilla ones as `*.original`. The mount reads the vanilla data where a
backup exists, so mods don't leak into the mount. See `docs/STAGE0_RESEARCH.md`.

## Plan

0. Archive, package and dictionary readers plus the offline verify tool. The mounts index the archives and log what
   they found.
1. Props: `.fmdl` models and `.ftex`/`.ftexs` textures as spawnable models.
2. Characters in their bind pose: skeletons, parts and form variations, bone-merged; ragdolls.
3. Animation (`.mtar`/`.gani`), then NPCs.
4. Maps: Ground Zeroes' Camp Omega first, then Mother Base, then the open world with block streaming.
5. Weapons: models, ammo GameResources, stats from the game's Lua tables.
6. Vehicles: drivable jeeps, trucks and APCs from their vehicle setup files.

## References

Ported code keeps a header naming its source. MIT: Atvaark/GzsTool, Atvaark/FtexTool, Atvaark/FoxTool,
BobDoleOwndU/FMDL-Studio-v2, youarebritish/FoxLib. GPL code (the mtar Blender tools) is read for understanding only.
