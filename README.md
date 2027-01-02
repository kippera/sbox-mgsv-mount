# Fox Engine mount for s&box

Plays Metal Gear Solid V: The Phantom Pain, Ground Zeroes and Metal Gear Survive content in s&box, read at run time
from your own installed Steam copies. No game files are included in this repository or produced by it: everything
stays in the game folders.

## What you get

- **Props**: every model in the games, with their textures and materials.
- **Characters**: soldiers, staff, story characters, animals and Survive's creatures, each with a ragdoll, its outfit
  options as body groups and its idle animation.
- **Play as Snake**, or anyone else from the games: spawn **MGSV Character** from The Phantom Pain's Entities page. Stances,
  crawling, dives, close combat, the game's HUD, weapon select and items ([controls](docs/PLAYER.md)).
- **NPCs**: MGSV soldiers who patrol, notice you, take cover, call out on the radio and fight with their real guns;
  animals that graze, flee, hunt or follow you; Survive's Wanderers and bosses with their own attacks.
- **Weapons**: the games' guns with their own stats, sounds and effects, held by Snake's arms in first person; grenades,
  launchers, decoys, mines, items and Survive's melee weapons and bows.
- **Vehicles**: drivable jeeps, trucks, APCs, tanks, helicopters, Walker Gear, D-Walker, D-Horse and Battle Gear.
- **Maps**: Ground Zeroes' Camp Omega, The Phantom Pain's Afghanistan, Africa, Mother Base and the Cyprus hospital.

They are on the spawn menu's Props, NPCs, Weapons and Vehicles pages under each game, and on the maps page.

## Status

✅ works in s&box · ⚠️ works in s&box, with gaps · ❔ built, not yet tried in s&box · ❌ not yet · ➖ not in that game

| Game | Maps | NPCs | Weapons | Vehicles | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [The Phantom Pain](https://store.steampowered.com/app/287700) | ⚠️ | ✅ | ✅ | ⚠️ | ✅ | ✅ | ✅ | ⚠️ |
| [Ground Zeroes](https://store.steampowered.com/app/311340) | ⚠️ | ✅ | ⚠️ | ➖ | ✅ | ✅ | ⚠️ | ⚠️ |
| [Metal Gear Survive](https://store.steampowered.com/app/543900) | ❔ | ✅ | ⚠️ | ❌ | ✅ | ✅ | ✅ | ⚠️ |

## Install

You need s&box and at least one of the games, all installed through Steam (they can be in different Steam libraries).
Modded installs are fine: where SnakeBite has replaced an archive, the mount reads the original it kept.

1. Download this repository: **Code → Download ZIP** on GitHub and unzip it, or
   `git clone https://github.com/kippera/sbox-mgsv-mount.git`.
2. Close s&box, then run the installer from the downloaded folder:
   - **Windows**: double-click `install.bat`.
   - **Linux**: run `./install.sh` (needs `python3`).
3. Start s&box.

The installer builds the mount with s&box's own compiler and copies it to `<s&box>/mounts/FoxEngine`. If it can't
find s&box, point it there: `install.bat -SboxDir "D:\SteamLibrary\steamapps\common\sbox"` on Windows,
`SBOX_DIR=/path/to/sbox ./install.sh` on Linux.

To **update**, download again (or `git pull`) and rerun the installer. To **uninstall**, run `install.bat -Uninstall`
or `./install.sh --uninstall`.

The first time you open a game on the spawn menu, the mount indexes it; that takes a few seconds. Settings are console
variables starting with `mgsv_` and `survive_` (soldier behaviour, map layers, volumes and so on).

## More

- [`docs/HOW_IT_WORKS.md`](docs/HOW_IT_WORKS.md): what each feature reads from the games, in detail, and what is left
  out.
- [`docs/DEVELOPMENT.md`](docs/DEVELOPMENT.md): build and offline-check scripts, the code layout and the plan.
- `docs/*_RESEARCH.md`: research notes behind each stage.

## Credits

Ported code keeps a header naming its source. MIT: Atvaark/GzsTool, Atvaark/FtexTool, Atvaark/FoxTool,
BobDoleOwndU/FMDL-Studio-v2, youarebritish/FoxLib, kapuragu/FoxEngineTemplates (the `.mtar`, `.gani` and `.frig`
layouts), jhnzbdev/pes-gani (axis-angle quaternion unpacking). Clip names chosen for `MotionCatalog` come from
TinManTex/mgsv-lookup-strings. GPL code (the mtar Blender tools) and the unlicensed MtarTool are read for understanding
only. The path dictionaries in `Assets/dictionary` are community lists; see `Assets/dictionary/SOURCES.md`.

Metal Gear Solid V and Metal Gear Survive are Konami's. This is an unofficial fan project and needs your own copies of
the games.
