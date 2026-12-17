# Fox Engine mount for s&box

Mounts Metal Gear Solid V from the installed Steam games, reading their own archives:

| Mount ident | Game | Steam app | Archives |
|---|---|---|---|
| `mgsvtpp` | The Phantom Pain | 287700 | `master/**/*.dat` (SQAR) |
| `mgsvgz` | Ground Zeroes | 311340 | `data_0*.g0s` |

Private project. The game data stays in the game folders; nothing extracted from it is committed or published.

## Scripts

- `tools/build.sh` compiles the mount with s&box's own compiler (same API whitelist as the game) into `build/`.
- `tools/install.sh` builds and copies it to `<s&box>/mounts/FoxEngine`. Restart s&box to pick it up.
- `tools/verify.sh` checks the game files offline, without starting s&box. It compiles `Code/Formats/*.cs` together
  with `tools/verify/*.cs` into a console tool. `SKIP_BUILD=1` skips the s&box build first.

Game folders default to the 2 TB Steam library; override with `TPP_DIR`, `GZ_DIR` and `SBOX_DIR`.

There is no .NET SDK on this machine: the scripts borrow the system `dotnet` launcher and point it at s&box's bundled
runtime, and the verify tool is compiled with Mono's `csc` (Roslyn 3.9). That is why `Code/Formats` is written in
C# 9 with no s&box types: the same files compile in both places.

## Layout

- `Code/Formats/` holds the file format readers, with no s&box dependencies.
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

## References

Ported code keeps a header naming its source. MIT: Atvaark/GzsTool, Atvaark/FtexTool, Atvaark/FoxTool,
BobDoleOwndU/FMDL-Studio-v2, youarebritish/FoxLib. GPL code (the mtar Blender tools) is read for understanding only.
