# Development

Building, checking the game files offline, the code layout and the staged plan. The features themselves are
described in `HOW_IT_WORKS.md`.

## Scripts

- `tools/build.sh` compiles the mount with s&box's own compiler (same API whitelist as the game) and its shader with
  s&box's shader compiler into `build/`.
- `install.sh` (Linux) and `install.ps1` / `install.bat` (Windows) build and copy it to `<s&box>/mounts/FoxEngine`;
  `--uninstall` / `-Uninstall` removes it. `tools/install.sh` runs `install.sh`. Restart s&box to pick it up.
- `tools/verify.sh` checks the game files offline, without starting s&box. It compiles `Code/Formats/*.cs` together
  with `tools/verify/*.cs` into a console tool. `SKIP_BUILD=1` skips the s&box build first. Probes are switched on
  with environment variables (listed in `tools/verify/Program.cs`): `INDEX=1`, `FTEX=1`, `FMDL=1` and `PROPS=1`
  (`PROPS_TEX=1` also converts every texture the props use); for characters `FOXDATA=1` (.parts/.fox2), `TABLES=1`
  (soldier tables), `CHARACTERS=1` (test recipes) and `CATALOG=1` (the mount's character list; `CATALOG_BUILD=1000`
  builds every character, `CATALOG_BUILD=all` all of them, `CATALOG_RENDER=a,b CATALOG_OUT=dir` exports renders, with
  `RENDER_CHOICES="headgear=2;gas mask=1"` and `RENDER_MATERIAL="skin 4"` picking body and material groups;
  `CATALOG_TSV=path` writes one line per built character for diffing two builds' default outfits),
  `ATTACH=1` (connection points and the models hung at them), `DRESS=1` (white-placeholder models and their dressing) and
  `VITALS=1` (Survive: each character's life at levels 1 and 99, defence, hit areas and weak points, the Bomber's sac);
  for animation `MOTION=1` (every `.frig`, `.mtar` and clip decoded and checked), `MOTIONCAT=1` (the core clip sets and
  which set each character gets) and `POSE=1` (animation space checks; `POSE_CLIP=core#idle POSE_FRAMES=quarters
  POSE_OUT=dir` exports posed frames for rendering, `POSE_BAKE=all` decodes every character's clips as the mount does,
  `POSE_PAIR=tpp_player#cqc_grab=tpp_soldier#cqc_grab` poses the two halves of a close combat move together, see `PairProbe.cs`);
  for sound `VOICE=1` (the MGSV soldiers' voice banks and their radio lines) and `SOUNDS=1` (Survive's creature banks: every bank indexed,
  every sound event in every creature clip resolved and every sound it can play decoded; `SOUNDS_OUT=dir` writes them
  as .wav/.ogg, `SOUNDS_TREE=event` prints an event's container tree, `SOUNDS_CLIPS=1` lists each clip's events);
  for effects `VFX=1` (every .vfx read and played headless, the node classes, textures, models and sound events found,
  and each effect the mount uses listed with its length, particle count, extent and what it leaves out;
  `VFX_SHAPES=1` adds each shape's emitter, life, cells and material, `VFX_SIM=dir` writes per-frame particle CSVs, `VFX_LOOP=seconds` keeps each going that long before it is stopped);
  for the Battle Gear's float `HOVER=1` (driven over made-up slopes, steps and gaps, no game files);
  for maps `MAP=1` (`GAME=gz`: every model, texture and collision found and read, the ground without cracks, the start on
  solid ground, the night's lights sound and at their lamps, everything breakable with its looks, collision, effect and pieces, the
  switch's lamps; with `FMDL_OUT=dir` the level drawn from above; `MAP_EXTRACT=package MAP_OUT=dir` unpacks a package; `MAP=afghanistan` or `africa` with `GAME=tpp` reads every block of an open world);
  for weapons `WEAPONS=1` (the tables read, the catalogue and every weapon assembled: problems, muzzles, effects;
  `WEAPONS_LIST=text`, `WEAPONS_SHOW=text` for one weapon's parts and points, `WEAPONS_RENDER=a,b WEAPONS_OUT=dir`
  exports renders with `WEAPONS_PAINT=n`, `WEAPONS_HIDDEN=1` lists the parts' hidden mesh groups, `WEAPONS_PHYSICS=1` each one's collision, `WEAPONS_STATS=<id>` a gun's stat rows, `WEAPONS_ARMS=<family>|1` the first-person arms: clips picked, where the gun rests, an OBJ from the eye with `WEAPONS_ARMS_OUT` (the gun posed by its own clip, `WEAPONS_ARMS_GUNSPACE=1` in the gun's space, `WEAPONS_ARMS_MAGAZINE=1` the magazine's path), `WEAPONS_ARMSEVENTS=<family>` the clips' motion events; `WEAPONS_GUNBONES=<family>` each part's bones and the gun clips' curves; `WEAPONS_GUNMOTION=<family>|1` the moving parts: rig, receiver moves, clips matched, OBJs posed at `WEAPONS_GUNMOTION_FRAMES` with `WEAPONS_GUNMOTION_OUT`).

- `tools/breencheck/check.sh` checks the player's scripts (`Player/*.csx`) against s&box's script interpreter; it is the one
  script that needs a .NET SDK.

`GAME=survive` limits a run to Metal Gear Survive (it runs every probe The Phantom Pain does);
`QARXML=<folder>` compares each QAR archive with GzsTool's XML listing of it (kapuragu/FoxQarXml, MIT, e.g. its
`ssd/release` folder; kept outside the project).

s&box and the game folders are found in the Steam libraries; override with `SBOX_DIR`, `TPP_DIR`, `GZ_DIR` and `SURVIVE_DIR`.

No .NET SDK is needed: the scripts run s&box's own `dotnet` launcher (older s&box builds without one borrow the system
launcher and point it at s&box's runtime), and the verify tool is compiled with Mono's `csc` (Roslyn 3.9). That is why `Code/Formats` is written in
C# 9 with no s&box types: the same files compile in both places.

## Layout

- `Code/Formats/` holds the file format readers and the engine-neutral prop conversion, with no s&box dependencies.
- `Code/Npc/` holds the NPCs: the MGSV soldier (`MgsvSoldier`), Survive's wanderers (`SurviveWanderer`), their
  schedules and the looking and listening they share (`FoxPerception`).
- `Code/Resource/` holds the s&box loaders: models (`PropLoader`), people (`CharacterLoader`, `CharacterPrefab`,
  `CharacterRagdollSwitch`), maps (`MapScene`, `MapWorld`), animation baking (`AnimationBaker`), textures (`FtexLoader`), materials, the soldiers'
  voices (`VoiceLoader`), Survive's creature sounds (`CreatureSoundLoader`) and the weapons (`WeaponModels`,
  `WeaponLoader`).
- `Player/*.csx` are the scripts for playing as a character, and `Code/Player/` hands them to s&box (see `PLAYER.md`).
- `Assets/shaders/fox.shader` is the prop shader, `fox_ground.shader` the maps' ground.
- `Code/Mounts/Tpp`, `Code/Mounts/Gz`, `Code/Mounts/Survive` hold one `BaseGameMount` per game, as in Facepunch's SourceEngine mount project.
- `Assets/dictionary/` holds community path dictionaries. The archives name files by hash only; see
  `Assets/dictionary/SOURCES.md` for where each came from and its licence status.
- `docs/` holds research notes and the staged plan.

## Plan

0. Archive, package and dictionary readers plus the offline verify tool. The mounts index the archives and log what
   they found.
1. Props: `.fmdl` models and `.ftex`/`.ftexs` textures as spawnable models.
2. Characters in their bind pose: skeletons, parts and form variations, bone-merged; ragdolls.
3. Animation (`.mtar`/`.gani`), then NPCs.
4. Maps (see `docs/STAGE4_MAPS_RESEARCH.md`): all of Ground Zeroes first, then The Phantom Pain with block streaming.
   - Camp Omega's ground and standing things (built), by day and at midnight (built);
   - what breaks, and the power switch (built);
   - its doors, and soldiers (with a console switch) on the game's routes (built);
   - its vehicles, anti-aircraft guns and searchlights (built);
   - its background sound, effects and rain (built);
   - its plants, decals, roads, loose things and invisible walls (built);
   - its other hours (built);
   - the Mother Base scene (`ombs`, built);
   - The Phantom Pain's Cyprus hospital (built) and Mother Base by groups of platforms (built, without staff);
   - its Quarantine Platform and Facility and the Animal Conservation Platform (built);
   - Afghanistan and Africa with streaming (built: land, things, plants, doors, breakables, soldiers, parked vehicles, sound, effects, water, animals; without driving patrols).
5. Weapons (see `docs/STAGE5_WEAPONS_RESEARCH.md`):
   - 5a: assembled weapon models with points and paints (built);
   - 5b: soldiers hold their real gun, with its muzzle flash and the game's gunshots (built);
   - 5c: player guns with the game's stats, ammo, sounds and effects (built).
6. Vehicles: drivable jeeps, trucks, APCs and tanks from their vehicle setup files, then the helicopters, the walkers,
   D-Horse and Battle Gear.

Order since 2026-12-21: 5 (weapons), then 6 (vehicles), then 4 (maps) last.

Metal Gear Survive follows the same stages (see `docs/SURVIVE_RESEARCH.md`): S0 readers and the mount, S1 props, S2
characters (avatar parts, NPCs, Wanderers and other creatures; asset roots `/Assets/tpp` + `/Assets/ssd`), S3 animation
(Survive's own motion sets), S3b wanderer behaviour, S3c attacks (all built, awaiting s&box test), S4 maps (Dite, Africa, base camp),
S5 weapons, S6 vehicles and mecha.
