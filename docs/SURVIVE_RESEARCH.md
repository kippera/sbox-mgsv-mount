# Metal Gear Survive in the s&box FoxEngine mount: research report (2026-12-19)

Research done on 2026-12-19 before stage S0, against the installed game, read-only. Research scripts and raw probe
output stayed outside the project (session scratchpad). S0 has since fixed the QAR version 2 size order, the pftxs
block and the non-finite vertices described below; `QARXML=<FoxQarXml>/ssd/release GAME=survive tools/verify.sh`
compares every archive with GzsTool's own view of it.

## Verdict
Feasible and cheap at the format level. Survive is an unmodded Steam install (app 543900, build 23540020,
`ssd_master_day3000_2026_0603_0904`, 22.9 GB). Its archive layout is TPP's with 2 chunks instead of 5. Every reader in
Code/Formats works on Survive after **one 2-line fix in Qar.cs**. The work that is left is the content layer:
catalogues, motion sets and the face/body tables. In the current code those are hard-wired to /Assets/tpp.

## Key facts
- Archives: master/0/{00,01}.dat, data1, chunk0 ("afgh"), chunk1 ("mafr"), texture0..1. That is 86,671 entries and
  84,241 unique hashes. There is no master/1 DLC and there are no mods. foxfs.dat is in chunk0 and foxpatch.dat (version 120, no dlc) is in 0/00.dat.
- All archives are **SQAR version 2** (TPP is v1); flags 0x10xxe0. The XOR masks, the v2 table chain, the layer-1 v2 seed and layer 2 are
  already ported and work. **Bug:** Qar.ParseEntry swaps size1/size2 for v2 (the code calls this "untested"). Survive stores the packed size first, as v1 does.
  Fixed in a copy: 84,241 of 84,241 files read and every Adler-32 check passes. Also, in v2 the stored MD5 is the hash of the stored bytes, and the
  40-bit table/hash check is v1-only.
- Hashing is unchanged. The dictionary the mount already ships names **72.4%** of the hashes (it holds 10,325 /Assets/ssd lines). The gap is
  mostly textures (ftex 64%). Models reference textures by hash, so 99% of fmdl texture references resolve anyway. Packages store plain names (100%).
- The probes found 0 failures in: fpk/fpkd 15,292; ftex 17,420; fmdl 4,896 (v2.04, plus one v2.03); fv2 989; fox2/parts 27,980; mtar 239 /
  8,889 clips; frig 17 (11 new ssd rigs). Index build 1.1 s warm, cache reload 0.2 s.
- Two small data quirks: one pftxs block whose hash has the wrong extension id (mafr_factory.pftxs; the fix is to match on the 51-bit path),
  and two plant models with non-finite vertices (guard or skip them).
- Overlap with TPP: about 30k of 84k hashes are byte-identical. By bytes, 79% of Survive is new. 2,350 of 4,896 models are identical to TPP models.
- New content: avatar parts (498 ssd/chara models, male and female), NPCs and base staff, bosses; creatures: Wanderer (zmb) variants
  including Bomber, dash, shell, armour, gunner and XOF; kaiju (Lord of Dust); insects; mimic, spider, gluttony, aerial, gecko, siren camera; the Metal Gear REX,
  RAY and Shagohod Destroyers; Dite (reworked afgh) and the Africa areas (mafr, spfc, ssav); the base camp (ombs) and ssd_base building
  parts; melee weapons, bows and spears; walker gear and the auto turret.
- Community: GzsTool (MIT) v0.6 added Survive QAR v2, and the mount already ports it. kapuragu/FoxQarXml (MIT) has GzsTool
  XML for Survive release that matches this install exactly, which makes it a good test oracle. mgsv-lookup-strings (no licence) is already shipped.
  There is no Survive-specific format documentation, Noesis plugin or viewer, and Facepunch/sbox-mounts has no Fox Engine content.

## Fit with the project
Add a third BaseGameMount, `Code/Mounts/Survive/SurviveMount.cs` (AppId 543900, its own ident, so it gets its own index cache), plus
`GameLayout.SurviveArchives`, the Qar.cs fix, SURVIVE_DIR/GAME=survive in the tools, and the ident in the .sbproj.
The index, dictionaries, props, textures, shader, character builder and animation decoder are reused unchanged.
Needs parameters: the `GroundZeroes` bool becomes a game enum plus asset roots (/Assets/tpp + /Assets/ssd); CharacterCatalog,
MotionCatalog, SoldierTables* and TableDressing need their paths and prefixes parameterised.
Survive-only: SsdNpcFaceAndBodyData.lua, the creature and avatar catalogue, the Survive motion sets.
Risk: those shared files are the ones the other session edits. Do the additive files first and the shared-file changes after hand-off.
Survive also contains TPP leftovers, such as /Assets/tpp props and Snake/Kaz; either filter them or accept the duplicates.

## Proposed staged plan (each stage stops for the user's s&box test and approval)
- **S0 Readers + verify:** Qar.cs v2 fix (its own commit), GameLayout.SurviveArchives, SurviveMount skeleton,
  SURVIVE_DIR/GAME=survive in verify, a FoxQarXml-based archive check, the pftxs and finite-vertex guards. Done = s&box lists and indexes Survive.
- **S1 Props:** all 4,896 models as props, with textures, form variations and collision. Decide what happens to the shared /Assets/tpp props
  (hide them in the Survive tree, or keep them).
- **S2 Characters:** asset roots parameterised; NPC/zmb/boss/kaiju/insect .parts catalogue; SsdNpcFaceAndBodyData tables;
  the avatar built from parts (the base bodies have 0 vertices); ragdolls.
  Built 2026-12-19 (offline): `FoxContent` (game + asset roots: Survive looks in /Assets/ssd/ then /Assets/tpp/; TPP and
  GZ character lists unchanged, byte for byte); .parts under /Assets/ssd/parts/chara/ plus the four whole machines under
  /Assets/ssd/parts/mecha/; rig-less props and the bare base bodies (bsm0/bsf0) and emote mannequins left out;
  SsdNpcFaceAndBodyData.lua read as the face table (435 faces; it lists no body variations, so it only dresses headless
  bodies); women by their NpcWomanTargetDefense.tgt; the player from plparts_base_* + /Assets/ssd/pack/player/fova/
  slot items (bd/lg/ar/hd) + the avatar list's first face and hair (TppDefine.lua AVATAR_ASSET_LIST / _FEMALE, hair
  coloured by its .fv2); Wanderer outfits zmb4_main0_def_v01..v37 as recipes. 145 characters, all build. Ragdolls:
  Survive's own creature rigs go by shape, mass above 2 t allowed up to 50 t, a person judged upright by the head bone
  when something rises above it. Open: the Wanderers' black low-poly shell (group 4c6dba69992f, MatParamIndex 136),
  the female avatar face's colour, the Gecko's weapons at their CNPs, the game's own .gskl/.ph physics.
- **S3 Animation (built 2026-12-19, offline):** a Survive MotionCatalog (SsdPlayer, zombie variants, kaiju, the creature rigs); idle on spawn, ragdoll on damage.
  `MotionSet.Game` (FoxGame) replaces the GZ flag for set choice; "ssd_" sets are looked up first by model code
  (`SurviveByModel`: zmb, zmb1/mbs2/mbs3 Shell, zmb5 Dasher, npc and story codes crew, svs/dds rifle) and creature rig
  (`SurviveByRig`); people otherwise get ssd_unarmed; The Phantom Pain's dog/bear/goat/zebra/rat/raven/eagle/stork
  sets are shared (Survive ships them at the same paths). Archives: SsdPlayer_layers, Crew_layers (SsdCrewParameter),
  Zombie_layers / ZombieShell_layers (NpcHumanCommon.fpk; the track pools pick by type), Survive's copy of TPP's
  soldier2/Soldier_layers (c20005), Kaiju_layers + Kaiju_10035 (SsdKaijuParameter), Spider / SirenCamera
  (SsdNpcParameter), and each npc_parts_*_normal.fpk's own *_layers. Dictionary coverage: 62.9% of the 5,318 clips in
  /Assets/ssd/motion/mtar, but 8 of 586 creature, machine and crew clips, so those are referenced by stored hash
  ("0x" + 16 hex digits, matched on the name bits) and picked by loop flag, root travel and bone activity, then posed.
  Gani roots differ per clip (snapnon/kij0eve under /Assets/ssd/, enetzmb/enetasr/snaprdy/vol0non/wmu0 under
  /Assets/tpp/). Every Survive rig maps onto its skeleton with no missing bones and no unsupported unit type. Fixed on
  the way: avatar faces' second weight set (all games) and `CharacterPose.LiftAboveFloor` for hovering and hanging
  creatures. 144 of 145 characters have a set, 134 animate (the 10 rats and birds stay unanimated as in TPP); RAY has
  no looping clip (S3c gives it a set: its arrival's last frame held as idle, so 145 and 135). Open: the Bomber / Shell extension archives (no .frig), clip roles of unnamed clips, s&box check.
- **S3b Wanderer behaviour (built 2026-12-19, offline):** see "Wanderer behaviour" below.
- **S3c Attacks (built 2026-12-20, offline):** every wanderer kind, the Spider, Mimic and Gecko attack with the game's
  own attack clips, the Siren camera raises the alarm, Aerial and REX attack from where they stand (Aerial flying),
  Gluttony and the Lord of Dust walk over open ground (the Lord of Dust's segments following its head's trail, joint
  on joint) and stand to attack, and Shagohod drives over open ground and attacks on the move; see "Attacks" below.
- **S4 Maps:** Dite/afgh, Africa (mafr/spfc/ssav) and the base camp, using the TPP map stage's approach when it exists.
- **S5 Weapons / S6 Vehicles+mecha:** melee/bow/spear, walker gear, turrets, Destroyers. These follow TPP stages 5 and 6.
- Optional: a Survive name supplement for the ~23k unnamed hashes (mostly textures). It is cosmetic.

## Wanderer behaviour (S3b, 2026-12-19)
What the game data says (read offline from the installed game; the raw dumps stay out of the project):
- **Sight.** Survive ships its own `/Assets/ssd/level_asset/chara/enemy/Soldier2ParameterTables.lua`
  (`TppSoldier2.ReloadSoldier2ParameterTables`). Its `zombieSight` set: discovery 7 m 48x36 deg, indistinct 14 m
  80x60, dim 31.5 m 80x60, far 0 m (none). Against The Phantom Pain's copy, Survive changed the night set (discovery
  7 m, dim 40 m; TPP 10 and 35) and fog (`foggySight` x0.8 distance; TPP x0.5); hearing is unchanged.
- **Bosses and creatures.** `/Assets/ssd/level_asset/chara/boss/BossParameterTables.lua`
  (`SsdBoss.ReloadBossParameterTables`, the same layout, no hearing): base 7 / 14 / 30 m with no far cone, fog x0.5,
  lower camouflage thresholds. Its night set is TPP's soldier night set (10 / 15 / 35 m), longer than its own day set.
- **No behaviour in data.** `npc_gameobject_zombie*.fox2` (SsdZombie, totalCount 612, realizedCount 48) carries an
  `SsdZombieParameter` with only empty file slots; there is no locator or sense parameter. The Lua shows routes
  (`SetSneakRoute`), defence waves (`SetWaveAttacker`, `SetDefenseAi`), `SetRestrictNotice` and `SetBreakBody`; the
  wanderer track pools hold only travel, turn and damage pieces: no notice or roar clip. Community guides (no numbers)
  agree that dust and darkness cut their sight, that crouching quietly gets you close, and that noise draws them.
- **Types.** Wanderers: SsdZombie, -Bom, -Dash, -Shell, -Armor, -Pack, -Event. Creatures: SsdInsect1 (siren camera),
  SsdInsect2 (spider), SsdInsect3 (mimic), SsdSPEnemy (Gecko). Bosses: SsdBoss1 (Aerial), SsdBoss3 (Gluttony), SsdKaiju.

What the mount does with it (`Code/Formats/WandererProfiles.cs`, `Code/Npc/SurviveWanderer*.cs`,
`WandererSchedules.cs`, `WandererSettings.cs`, `FoxPerception.cs`):
- Profiles by motion set: ssd_wanderer (walk 0.53 m/s, run 2.51), ssd_dasher (0.53, sprint 8.47), ssd_shell (0.97,
  2.51, turns at 90 deg/s), ssd_spider (3 / 3), ssd_mimic (0.75, an ambusher that doesn't wander), ssd_gekkou (1.91 /
  4.32, the boss table's base sight). Speeds are the clips' root travel; the rest is our tuning.
- The soldier's cone test, visibility, footstep classes and navigation-mesh start moved into `FoxPerception`
  unchanged; the soldier calls it, so his behaviour is the same.
- Night: every profile's set scaled band by band by Survive's soldier-table night/base ratios (zombie: 4.9 / 10.5 /
  28 m). Weather: the profile's table's rates (sandstorm x0.6 / x0.8; fog x0.8 / x0.6, boss table x0.5 / x0.6).
- `ssd_wanderer` gains a `check` clip, `enetzmb_s_idl_non_b` (Zombie_layers #496, a 600-frame sway), for standing
  where it came to look; the Dasher inherits it; the Shell's archive doesn't have it.
- `SENSES=1 GAME=survive` reports the boss table, each profile's sight day and night, and checks each profile's set,
  sight set and clips. Survive's night and fog differences from The Phantom Pain's defaults are listed as notes.

Open for the owner: Dust as x0.5 (boss fog) rather than the table's sandstorm x0.6; lying wanderers that rise
(`enetzmb_d_idl_b`, `enetzmb_d_idl_b2s_idl`, would need a one-shot "rise" role); the Siren camera as a sentinel that
alerts others, Gluttony and Aerial turning in place; whether wanderers should alert each other; the unnamed
Zombie_layers #299 (0.71 m/s) as a faster shamble.

## Attacks (S3c, 2026-12-20)
What the game data says (read offline; raw dumps stay out of the project):
- **No attack choice or numbers in data.** The `SsdZombie*AnimationTrackPool.lua` files list walk, run, dash, turn and
  damage pieces only; `BossParameterTables.lua` has sight and life values (`maxLife` 2600, `maxLimbLife` 300,
  `maxLifeForBoss1` 45000) but no damage; the `npc_gameobject_*.fox2` files carry no attack parameters. Attacks are
  picked in C++, so damage, ranges and cooldowns are ours.
- **Hit windows are in the clips.** `MtarEntry.EventsOffset` points at a motion-event block (magic 0x0BFE2CF6, tracks
  of StrCode32-named events with frame intervals, then params). On the "Normal" track three unnamed events mark every
  attack clip: `68fa755c` the active window, `425b406c` the windup (turning to the target), `da9a996f` the recovery.
  Track names cracked: "Normal", "cc", "fx", "sd" (sounds; a "hit" sound sits on the grab's contact frame). The mount
  doesn't read the block yet: the hit frames are written into the profiles from it and from posed renders.
- **Clips used.** Zombie_layers: #462 (0xfc53bd834f02782e, the quick swipe), `enetzmb_s_atk_blw_b` and `_blw_a` (the
  charging blows, 2.6 m and 5.1 m of root travel, a forward lunge with the arm coming down at f50-51), `enetzmb_s_atk_st_f`
  (grab lunge, "hit" at f55) then `enetzmb_s_atk_lp` (the hold loop), #341 (Bomber's head-and-sac slam, f152-173).
  ZombieShell_layers: #444 (the same swipe), #356 (crystal sweep, f135-150), #440 (jump and crystal slam, lands about
  f130). Spider_layers #39 (leg slam), #41 (pounce); Mimic_layers #16 (ground grab: from the buried lure pose a tendril shoots
  along the floor from the hole, 0.9 m at f20, 1.9 m at f22, 2.2 m at f24; lifted onto the floor it stands the body
  upright on its tail, so it is played only buried, baked unlifted), #8 (tail stab: rears, whips the tail over its back
  at f22-24 and stabs it into the floor 0.5-1.2 m in front at f26-30, out again by f60), #2 (6 m leap); Gecko_layers #0
  and #68 (kicks), #79 (7.3 m charge); SirenCamera_layers #0 (unfold), #12 (hover loop); Gluttony_layers #37 (lunging
  bite), #6 (tail sweep); Aerial_layers #30 (tentacle pierce). Lord of Dust's clips (#5, #12 body swings, #8 head
  dive) would pull its chain apart, so it attacks without one.
- **Effects in the .parts** confirm the kinds: the Gecko's gatling (`rgun0` MuzzleFlash), missile pod (`ltwo0`),
  kicks and poison gas; the Siren camera's red ViewLine and neck MuzzleFlash; Gluttony's BiteAttack and AttackTail;
  Aerial's Pierce, Icicle and Breath; Lord of Dust's Breath and FootStamp.
- **Public guides** (no numbers): Bombers go off when shot or killed (not when stabbed from behind); the Siren camera
  ("Watcher") alerts nearby enemies; the Mimic ("Grabber") lashes out and holds you; REX and Shagohod are co-op
  support summons on the player's side.

- **Weapon muzzles.** The Gecko's weapons are parts of their own, hung at the body's arm points (`gec0_main0_def.fcnp`:
  `CNP_WP_L` on `SKL_010_ARML`, `CNP_WP_R` on `SKL_020_ARMR`, both with no offset). `gec0_rgun0_def.fcnp` puts the
  gatling's `CNP_MUZZLE_FLASH` 1.071 m along its gun bone (whose bind place is (-0.239, 0.400, -0.120) m from the part's
  root), `gec0_ltwo0_def.fcnp` the pod's `CNP_MUZZLE_FLASH_A`-`D` (and `CNP_MISSILE_*`, `CNP_BACK_BLAST_*`) on its root,
  the four tubes 0.17 m by 0.16 m apart, 0.51-0.68 m to the left of the arm bone and 0.375 m forward, unturned. Neither
  arm bone turns in the idle, walk or run (posed offline): the guns are fixed mounts.
- **REX** (Rex_layers, 6 unnamed clips: arrival #0, departure #2, idle loop #5 and three that start and end on the
  idle pose). Posed offline: #1 (240 f) lowers and swings the head 17 degrees right by f80, back through the middle at
  f120, 12 degrees left at f150 and home by f200; #3 (240 f) rears up 3 m (highest f100-140) and #4 (250 f) higher
  still with the back tilted (highest f110-150). `rex0_main0_def.fcnp` has no weapon parts to chain: `CNP_LAS` on
  `SKL_081_MACHIINEGUN` (under the cockpit, unturned), `CNP_bal_def_a`/`b` on `SKL_005_HEAD` (2.36 m either side,
  tilted 9-10 degrees down), `CNP_mis_def_a`-`f` on `SKL_041_RLEG` and `g`-`o` on `SKL_031_LLEG` (pitched about 40
  degrees up), and `p`-`w` on `SKL_010_NUCLEARUNIT` (straight up). REX is on the player's side in Survive, so which
  clip fires what is ours.
- **RAY** (Ray_layers, 18 unnamed clips: arrival, roar and departure, six copies of each; none loops). Arrival #0 (230
  f) drops in and ends crouched and settled; departure #4 (185 f) jumps 55 m up. The roar #2 (1060 f) starts close to
  the arrival's end pose and, posed offline (neck to head), rears up roaring (head 7 m up at f100-150), then turns the
  head about 10 degrees left at f180, 49 by f240, holds to f480, comes back to 5 degrees by f555, and turns 40 degrees
  right at f780-825, holding to the end, where the arms are folded (it ends 4 m of bone travel from where it started).
  Bone names recovered by hashing guesses (`SKL_000_ROOT`, `SKL_020_head`, `SKL_019_neck`, `SKL_004_l_thigh1`,
  `SKL_052_l_thigh2`, `SKL_053_l_knee`, `SKL_060_l_heel`, `SKL_064_l_ankle1`, `SKL_065_l_ankle2`, the right leg's
  `SKL_005`, `070`, `074`, `080`, `084`, `085`). `ray0_main0_def.fcnp` has 10 points: toe and heel points on the ankles,
  `CNP_CUT` (on the head, 2.41 m forward and 0.16 m up, unturned: the WaterJet effect's point) and `CNP_EYELAMP`; its
  .parts adds WaterJet, WaterJetHit, LandingSmoke, LandingShockWave, EyeLamp and WormholeSub effects. No launcher
  points. RAY was tried as an enemy (water cutter, leg missiles of ours) and dropped: three moves are too little. RAY bows its head
  so far in the roar that `CNP_CUT`'s way points 60-90 degrees down; the head bone's side axis stays within about 20
  degrees of level and its heading within about 15 degrees of the neck-to-head line.
- **Shagohod** (Shagohod_layers, 6 unnamed clips under `/Assets/ssd/motion/mtar/destroyer/`, type SsdDestroyer; no
  walk cycle or turn clip). Posed offline: #3 (219 f) is the only loop, standing with the launcher raised; #0 (239 f)
  raises the launcher from down to that pose (up by about f150); #2 (839 f) and #5 (819 f) are rampage runs over 157 m
  and 139 m of root travel, turning as they go; #1 and #4 are the summon's arrival and departure (44 m of root travel). In #5 the run
  slows from 63 m/s to 25 between frames 609 and 705, the root weaving between 122 and 133 degrees right, and the two
  frames' poses are 6 cm apart: a drive loop. Every clip turns its root to the right of the model's front (65 degrees in
  #0, #3 and the start of #5, 112-124 in #1, #2 and #4): the root's heading is the clip's own world, not the model's.
  `shh0_main0_def.fcnp` (15 points): `CNP_MZF_L`/`R` 2.04 m along `SKL_101_GUN_L`/`SKL_111_GUN_R` (the front guns,
  unturned, pointing ahead in the idle and the drive), `CNP_JET_L`/`R` 2.69 m behind `SKL_070_ENG_L`/`SKL_080_ENG_R`
  (turned to point back: the Jet effects), `CNP_HOVER_A`/`B`, the drill points `CNP_DRILL_*` and `CNP_LT` on the turret.
  It is 22 m long, 8 m wide and 6.7 m tall: far too big for a navigation mesh baked for a 1 m agent.

What the mount does with it (`Code/Formats/SurviveAttacks.cs`, `WandererProfiles.cs`, `Code/Npc/SurviveWanderer.Combat.cs`,
`SurviveBoss.cs`, `SurviveDamage.cs`, `SurviveGuns.cs`, `SurviveMissile.cs`, `WandererSchedules.cs`): see the README's "Attacks" table. New clip roles
(`attack`, `attack2`, `attack3`, `lunge`, `slam`, `grab`, `alarm`, `grab_hold`) exist only in Survive's sets; a new `ssd_ray` set holds
RAY's arrival end as idle (`MotionClipRef.HeldFrame`); Shagohod's set adds a drive loop cut from its run
(`MotionClipRef.RangeStart`/`RangeEnd`) and the launcher raise, every clip turned to face the front
(`MotionClipRef.FaceForward`), and it drives (`MachineProfiles`, `SurviveMover`); a new `ssd_bomber`
set (zmb2) adds the Bomber's slam over the wanderer set; the Siren camera gets a sentinel profile. `SENSES=1` lists
every attack and checks its roles and frames; `MOTIONCAT=1` checks each attack clip's length against its archive. A grab that
lands pins whoever it caught (`SurviveWanderer.Hold`, after the way the sandbox's barnacles hold prey): the host syncs
who is held and where, and the held player's own machine stops their movement and pulls them to the grab point in
front of the grabber, leaving their look and weapon free; pressing Jump, Use or Attack 6 times (`mgsv_ai_grab_escape`)
breaks free and staggers the grabber, any hurt makes it let go, and every end of a hold goes through one release.

Open for the owner: reading the motion events at load time instead of the written-in hit frames; the game's struggle
prompt and the held player's camera turned to the grabber (the pin leaves both alone); Gecko gas, Aerial
icicles, Lord of Dust summoning wanderers; fence and barricade pounding (Zombie_layers #54, #210 and other in-place
strikes); the Dasher's leap (#45 into #145) and dive tackles as more Dasher patterns; crawler attacks once lying
wanderers exist (3d).

## Health and weak points (2026-12-21)
Where the numbers come from (read offline; raw dumps and the decoder stay out of the project):
- **`SsdNpcLevelParameters.param`** holds every enemy's life, defence and level rates. It is encrypted: Blowfish in ECB
  mode with a 16-byte key found in `mgv.exe`, then zlib, then JSON. The key and the decoder are not in this repository;
  the values below are written into `Code/Formats/SurviveVitals.cs` by hand, naming the file as their source.
- **Life at level 1** (`baseParam`): wanderer (zmb4) 240, Shell (zmb1) 960, infected Seth (mbs2/mbs3) 6000, Dasher
  (zmb5) 480, Bomber (zmb2) 720, armoured (`baseParam_armor`) 600, the Pack, WCS and XOF wanderers (zmb10-12) 240,
  Spider (isc2) 100, Mimic (isc0) 160, Siren camera (isc3) 160, Gluttony (bss0) 20000, Aerial (bss1) 20000.
- **Level scaling** (levels 1 to 99): life × (100 + rate × (level − 1)) / 100, rate 3 for the zombie types and 5 for
  the rest (checked against every row: a level 99 wanderer has 946, Gluttony 118000).
- **Defence**: damage × 1000 / defence. Shell: right arm 10000, legs 2000; Seth: right arm 50000, legs 3000; armoured
  5000 everywhere; Gluttony and Aerial 3000. The insects have 0, read as 1000 (no change). The Siren camera's defence
  rate grows with level from a base of 0, so it stays at 1000 here.
- **Weak points**: the game's buffs are "weak" (+50%) and "very weak" (+100%). The `.tgt` target files place them:
  Gluttony `Head` on `SKL_201_NECK` (a 0.75 m sphere, weak), Aerial `WeakPointLF/RF/LB/RB` on `SKL_013_HEAD` (boxes
  1.3 × 2.3 × 1.3 m at ±0.503, 0.76, ±0.482, very weak), the Gecko `Weak_Head` on `SKL_007_HEAD`. A wanderer's `.tgt`
  `Head` sphere (0, 0.63, 0.03) is the whole head, not the crystal.

What the mount infers:
- **Crystals and sacs come from the meshes.** The glowing (emissive) batches of each wanderer model are its crystals
  and sacs: each becomes a box over the vertices its triangles use (under 4 cm skipped), on the bone that carries most
  of their weight, named "head" or "back" by whether it sits above `SKL_003_NECK` (`SurviveWeakPoints.FromMesh`). So
  each wanderer type's crystals sit where its model has them (a plain wanderer: a head crystal on `SKL_004_HEAD` and
  a back crystal on `SKL_002_CHEST`; the Pack's big head crystal is weighted to the chest, so its box follows the chest).
  The written table is used only where a model has no glowing mesh.
- **zmb7 is the armoured wanderer** (catalogued as "Armored wanderer" and "Armored gunner"), so it gets the armoured
  row (600, defence 5000), not the plain 240.
- **The Gecko has no row**: 4000 is a guess (with the 5% rate); marked `Guess` in the code and in `VITALS=1`.
- **The Lord of Dust (kij0), REX, RAY and the Shagohod have no life**: they can't be hurt.
- **Sandbox damage to the game's**: × `survive_damage_taken` (6). A sandbox rifle round (16) lands as 96: a level 1
  wanderer takes 3 body hits or 2 on a crystal or the head, the Shell 10 (5 on a crystal), the armoured wanderer about
  32 on its plates. The bosses would be long fights at that alone (Gluttony about 625 rifle rounds on the body, 417 on
  the head; Aerial about 312 on its weak points), so their hits are also × `survive_boss_damage` (4): Gluttony about
  156 rounds on the body (104 on the head), Aerial about 78 on its weak points.
- **Hit areas**: wanderers and the Gecko get model hitboxes from their ragdoll bodies (`SurviveHitboxes`),
  tagged `ssd_head`, `ssd_body`, `ssd_arm_l`, `ssd_arm_r`, `ssd_leg` (not the sandbox's `head` tag, which doubles NPC
  damage) plus `weak` on the head, and a box per crystal or sac tagged `veryweak`; their box moves to a child tagged
  `playercontroller`, which the sandbox's guns pass. The Spider, the Mimic and the Siren camera have no weak point and
  get no hitboxes: they are shot on their box, the buried Mimic on its box shrunk to the lure. The bosses are shot on their bone
  boxes; their weak points are found by putting the hit position in the bone's space as it stands (8 in of slack).
- **The Bomber's head sac** is the triangles mostly weighted to `SKL_050_NECK`, `SKL_051_NECK` and their children
  (`SurviveSac`): split into a "head sac" body group (intact, burst) in both the standing and the ragdoll model. The
  game plays its `EXP_Head` effect on `SKL_050_NECK`; the blast and its damage centre there, and the group switches to
  burst on every machine (synced) before the ragdoll copies it. Offline: 4380 triangles from three meshes, 0.48-1.31 m
  above the waist, 1.22 m wide.

`VITALS=1 GAME=survive` lists each character's life at levels 1 and 99, defence, hit areas and every weak point
(bone found, offset, size, mesh vertices inside) and fails on a weak point off its bone or out of the mesh: 59
characters of 19 kinds, 110 weak points, 0 failures.

Unknowns and left out: part and limb life (the game's `maxLimbLife`, breaking the Shell's and Seth's crystal arms);
Aerial's films that close over its weak points; the Gecko's life and the defence of its armour; hit reactions (the
Survive sets have no flinch clips); the death effects of the bosses (they use the wanderers' dissolve).

## S5 Weapons (2026-12-21)
Where the numbers come from (read offline; the decoded tables, the key and the generator stay outside the project):
- **`SsdEquipParameters_opt.param`** (128 rows: id, type, related id, block, parts, package, form variation) lists the
  player's equipment; **`SsdWeaponParameters_opt.param`** has the rows it points at: `weapon` (melee and bows),
  `gunBasic` with its `receiver`, `magazine` and `barrel`, `supportWeapon`, `bullet`, `shell`, `blast` and
  `meleeAttack` (4 move sets × 21 moves); **`SsdDamageParameter_opt.param`** has each attack's damage by kind (slash,
  strike, thrust, bullet, flame, ice, shock, blast), impact and stop. All three are Blowfish ECB + zlib + JSON as
  `SsdNpcLevelParameters`. The values the mount needs are written into `Code/Formats/SurviveWeaponTable.cs` (94
  weapons, 16 ammunition categories, the move sets, durability and level-difference rates); the clip timing into
  `SurviveWeaponClips.cs` from the player archive's motion events.
- **Names**: `ssd_production_weapon.eng.lng2` and `ssd_production_gadget.eng.lng2`, key `name_PRD_<equip id>`, read
  at mount time (no game text is in the repository).
- **Clips**: `SsdPlayer_layers.mtar` (3220 clips). Each melee class's clips (draw, idle, charge, the combo chains, the
  specials) are found by hash; their "Normal" motion-event track gives the hit window (frames at 60 fps).
- **Sounds**: Survive's creature banks hold the player weapon events: `sfx_p_arm_swing_m/_l`, `sfx_p_dmg_hit_<Axe|bat|
  bar|rod|bow|blade|PIPE>[_A_m|_A_l]`, `sfx_p_Charge_Attack[_heavy|_spear]`, `sfx_p_bow_DRAW[_max]`,
  `sfx_w_arrow_fire`, `sfx_miss_hit_bow`, `sfx_w_p_<code>[_m]_active` and `_RELOAD`. The melee rows' own hold, put-away,
  recoil and scrape events are ids in the weapon table, all in the banks.

What the mount infers or chooses (flagged):
- **Rows the equip table leaves out** (inferred): the downloadable weapons have weapon rows but no equip row. They
  are built by the convention of the rest: `EQP_WP_<name>`, parts `/Assets/ssd/parts/weapon/<folder>/<code>_main0_def_v0N.parts`,
  package `/Assets/ssd/pack/equip_dlc/weapon/<code>_main0_def_v0N.fpk`, variation `..._c0N.fv2`; every file was found.
  The weapon rows name the element of each version (Flame, Stun/Shock, Frost Blade; Glaive; Jet Hammer); which
  variant file is which is inferred for the blade bl24 (v00 fire, v01 stun, v02 ice) and the Jet Hammer bl25 (v01
  stun, v02 ice), and guessed for the glaive sp04 (the blade's order). The Jet Axe (bl18) and Crossline Bow (bw04)
  have one file each. Two equip rows have no lang key of their own; their names
  were matched by lang hash: bl28 "Combat Axe", tr13 "Kuban Crystal" (inferred).
- **Melee move set** by the row's `melee_atk`: 1593773919 one-handed, 1801414807 two-handed, 3839001504 spear,
  12192703 hammer. Damage = attack total × (1 + move `damageRate`), the second attack row for moves marked
  `secondAttack`. Reach = 0.55 m of arm (guessed) + the weapon from grip to `dmgp_a` + the move's `length`; a
  missed line trace is retried with 0.6 × the move's `radius` (our choice).
- **Melee timing**: playback rate 1 + the move's `baseSpeed` (the backswing, swing, rigor and afterswing offsets are not
  applied: how they split a clip isn't known); the blow lands mid hit window; 0.3 s to recover after the window
  and 0.8 s to continue the combo (our choice); the combo is chain A of action 9 (step 1, step 3+, step 2 read as
  blows 1, 2, 3), the charged strike its fifth special (the clip posting `Charge_Attack`).
- **Gun numbers**: rate and effective range include the barrel's multipliers (hg06's 225 rpm = 180 × 1.25; inferred
  from the rows' fields). Damage = the bullet row's damage, which is per mille of the gun's attack (`is_percentage_with_main`),
  falling off linearly from `fallOffStart` to `fallOffEnd` to `fallOffRate`. Wobble min/max become the spread at rest
  and its most, each shot growing it by `wobbleGrow` and recovering at `wobbleRecover` a second (inferred). Shotguns
  fire 8 pellets that share the round's damage (a shotgun's damage is close to a rifle round's, so it reads as per shot; inferred), in a cone of 2 × `spread` degrees (guessed).
  Reload times by class are the MGSV ones (the clips aren't played) over the gun's reload rate. A sniper rifle zooms
  4x (guessed). Only each gun's first round kind is used.
- **Arrows**: the bullet row's speed is 20, but its shell row flies at 90 m/s with gravity 9.8; the shell's is used
  (inferred). A bow's damage is its attack × the arrow's per mille (normal 1000, iron 2000). Released before full
  draw: 35-100% of speed and damage by draw (our choice). Spare arrows 40, spare magazines 5, shells 6 (our choice).
- **Throwables**: the grenade's fuse is its first value (3 s), its blast radius the larger of its two (5 m), damage
  2600. The Molotov's hit deals only impact; its buff starts burning (bad condition `slipDamageRate` 8 every 0.5 s for
  10 s), dealt as one 160 burst over its first value as radius (1.8 m) (inferred). C-4 3000 over 5 m, the D-mine 2800
  over 2.5 m, the net mine its shock 100 as damage (guessed), decoys last their first value (capped at 120 s).
- **Sounds** (our choice where the tables only name Wwise switches): the swing by class (`_l` for two-handed and
  hammers), the hit by damage kind and material (slash: blade one-handed, Axe otherwise; thrust: rod for spears, PIPE
  otherwise; strike: bat for wood, bar for metal).
- **Damage to the sandbox**: the game's number over `survive_damage_taken` at each blow, so Survive's creatures lose
  the game's life (× weak point, × 1000 / defence).

`SURVIVE_WEAPONS=1 GAME=survive` lists every weapon with its name, model (triangles, bounds, points, effects), numbers,
sounds and clips, and fails on a missing file, an empty model, no damage or ammunition, a clip missing or of another
length, or a weapon none of whose swing or fire events is in the banks: 94 weapons built, 86 named by the game, 76
clips checked, 0 failures.

Not used yet: durability (the table's rates are there), weapon level and level-difference rates, special arrows and
ammunition, the step, dash, roll and falling attacks, the element swing switch, the hammer's and Jet Axe's back-blast
effects, (first-person arms: see below).

### First-person arms (S5, 2026-12-21)

Survive has no first-person clips: its player is a third-person avatar. The mount builds first-person arms from it:
- **Body**: the base skeleton (`bsm0_main0_def.fmdl` / `bsf0`), the bare arm (`arm90` / `arf90`) and the first outfit's
  arm piece (`arm0` / `arf0`), cut down to the arms with Snake's rule (`PlayerArms.KeepArms`; the rigs share bone
  names); clips decoded with `/Assets/ssd/rig/frig/human_finger.frig`. 6960 of 7446 triangles kept (male), 127 bones.
- **Hand points**: the male base's `bsm0_main0_def.fcnp` has `CNP_RIGHT_HAND` on `SKL_023_RHAND` and `CNP_LEFT_HAND` on
  `SKL_013_LHAND`, 8 cm along the hand, unturned (the female base has no `.fcnp`; the male one is used for both,
  inferred). A melee weapon goes on the right hand at that point less its own `right_hand` point: a two-handed
  weapon's `left_hand` point is then 2.2 in (bats, axes), 5.9-6.5 in (hammers) and 6.0 in (spears) from the left hand
  through the idle, which supports the rule; the Jet Axe (bl18) is the exception at 19.7 in, one-handed blades
  ignore their `left_hand` point.
- **Melee and bow (procedural, rebuilt 2026-12-21)**: the first build played the class's `SsdPlayer_layers.mtar`
  clips (`SurviveWeaponClips`) on the whole avatar and pulled the arms into view (resting places, a second anchor
  for the stance the draw ends in, per-clip framings turning the camera about the eyes, draws cut short). It never
  looked right: the clips are made for a camera behind the body, so the weapon spends most of each blow behind the
  eyes or at the hip, and every fix moved the arms off their own motion. The melee and bow arms are now animated in
  code (`SurviveFirstPerson`), our choice; the guns keep the game's clips.
  - *Keys*: each clip is keyframes of the weapon's grip in view space (+X forward, +Z up, +Y left, inches): where it
    is, the line along the blade, haft or arrow, the side its edge or face looks to, the body's turn about the
    upright and lean forward, and (hammers) how far the left hand has slid up the handle. Between keys a cubic
    (Hermite) with eased ends and smooth tangents through the strike, directions blended as vectors. The idle
    breathes (a slow lift), the held charge and full draw tremble. Each clip keeps the game's name and length (the
    draws as the weapons play them: one-handed 14 frames, two-handed 16, hammer 24, spear 35, the bow's 18), so
    `SurviveMelee` and `SurviveBow` play them unchanged. A blow: wound up from the ready pose, cocked 3 frames before
    the hit window, crossing the middle of the view at the window's start plus 3 frames (or its middle, if sooner),
    through by the window's end plus 2 (the hammer 5 frames after crossing, settled 7 after that), settled and back
    to ready by the end plus 20 frames at the latest (the weapon goes back to its idle at the end plus 0.3 s,
    blended). Without poses keyed for the way back it passes halfway between the settled and ready poses, dropped 2.5
    in (one-handed) or 4 in (two-handed) and tipped forward with it, so a blade or bat brought back from the left
    passes under the crosshair, not across it. A draw or holster passes through a lift pose with the hands already
    in view (one-handed, two-handed, hammer, spear and bow) so the weapon never shows without them. A spear thrust (`Lunge`) is
    drawn back over the frames before it (the anticipation: from 28, 14, 48 and 24 frames into combo1-3 and the
    charged strike), cocked 3 frames, driven out over 4 frames centred on the window's start, held
    at full reach for 5 frames, eased back over 12 to a settled pose and back to ready; the point moves 16-30 in at
    up to 3.6-5 in a frame (its fastest 8.4-16 m/s) and stays out 10-12 frames. The spear's charge is wound up and let
    down by way of a pose out at the right (`Lowered`), as is an overhand blow's wind-up, so the butt (10 in behind
    the rear hand) passes clear of the face.
  - *The spear's blows* (reposed 2026-12-22): a guard with the rear hand low at the right at (15, -5.6, -6.4),
    aiming at (66, -2, -16); combo1 a low jab from the hip straight at the crosshair; combo2 an overhand stab, wound
    up by way of the right (so the butt passes clear of the face) to the rear hand raised by the ear (palm about
    (10.8, -7, 1.7), above the eyes' height) and the point angled down, then driven forward and down with the rear
    palm kept near the eye line (3° below it at the hit's end, the probe allows 5°), the point from (64.5, 0.5, -9.4)
    to (74.8, 0.2, -22.3), angled 8° further down; combo3 a rising thrust from low at the hip, the longest (28-30 in);
    the held charge raised overhand with both hands in view and the charged strike a bigger overhand lunge: the body
    leaning in 12 in, the point driven further (to (74.7, 1.2, -25.7), 9° down) and faster (9.5 against 8.4 m/s),
    the rear palm 4° below the eye line at the end. An overhand blow lands 12-14° below the middle of the view (a
    stab down at the chest from above; intended, within the probe's 20°), the thrusts 1-3°. Its point is driven down
    to the left of the fists (5° left of the middle, the fists 7° right of it), so the head shows beside the right
    forearm, not behind it.
  - *Hands apart*: a left hand sliding along a handle stops 4 in short of the right (`HandsApart`, eased into the stop
    over about an inch), so the two fists never pass into each other on the hammer's hits or the spear's overhand blows
    (they came to 2.4-2.9 in apart, less than a fist's width).
  - *Grip*: the game's swings lead with the weapon's -Y in every hit window (measured on the classes' clips), while
    the edge of every blade and the face of every hammer is its -Z, so held by the points unturned every blow would
    land with the flat. The grip turns the weapon 90° about its line in the hand (`SurviveFirstPerson.RightGrip`: the
    right_hand point then -90° about +X; the left hand +90°), the edge leading as the knuckles do. The spear's rear
    hand is turned -45° instead (`SpearRoll`, an eighth of a turn round from the front hand; searched offline: at the
    front hand's turn or square to it one wrist or the other bent 60-90° across the guard, thrusts and overhand blows).
    The handle goes through the closed fist (`SurviveGrip`, rebuilt 2026-12-22): the game's hand points lay a handle on
    the knuckle joints, inside the fingers' roots, so each melee hand point (and the bow's riser hand) is moved into
    the channel the closed fingers make (`SurviveGrip.Channel`: the palm's surface found from the hand's own vertices,
    the handle's line set a radius and 0.1 in off it, from the index finger's root to the heel of the hand: turned 24°
    from square across the hand, about 17° across the knuckles' line, as a fist closes on a handle);
    the fingers are then curled about lines parallel to the handle until the middle of each bone lies on its surface
    (`SurviveGrip.Wrap`, the thumb closed over them), so they wrap the handle without passing through it. A handle
    never slants across the palm to spare a wrist (the first build slanted them 20-110°, which left the handle out
    of the fist): wrists are eased by the roll about the handle, where the hand holds along it, the shoulders and
    elbows. One handle radius per class (the arms are one model per class): one-handed 0.7 in, two-handed 0.85,
    spear 0.62, hammer 0.85, bow riser 0.9 (the bow's riser lies 0.5 in behind its `left_hand` point, measured from
    the meshes, so the bow is set that much forward of the fist).
    The hammer's right hand holds 25 in down from its `right_hand` point, by the butt
    (`SurviveFirstPerson.HandDown`), so the left can slide from near the head down to it through a blow; at rest the
    left is 5 in up the handle. `SurviveArmsLoader.Info.RightPoint` and `LeftPoint` are these for melee and the bow
    (the guns keep the game's points).
  - *Arms*: two-bone IK on the body's own bone lengths (upper arm 11.2 in, forearm 10.0, the same for the man and the
    woman). The shoulders sit 7 in below the eyes, 3 in behind and 7.4 to each side (the man's bind, moved up and
    forward 2 and 1.5 in, our choice), turned and leaned by the pose; the woman's sit there too (hers are 1.6 in
    narrower and 0.8 in higher, and at her own the poses bent her wrist past 85° through two fast blows as the elbow
    went round the other way; only the arms are drawn, so the move doesn't show); a hand out of reach draws its
    shoulder up to 5 in toward it. The elbow is swung about the shoulder-wrist line to where the wrist bends and twists least, near out-and-down and near the
    last frame's, and away from the eyes (no bone line within 8 in). The swing's cost weighs the wrist's bend 8 times
    its other terms; the forearm's twist (supination from the bind's palm down) costs nothing from -60° to 140° and
    half as much as a bend beyond, and steeply past -85° or 165° (what a forearm turns at all); an elbow in the view
    costs smoothly from 3° outside its edges in (a step cost let the elbow jump between two swings from one frame to
    the next), as does one above its wrist: the bare forearm ends at the elbow, and that cut end showed as a lump in
    front of the eyes. Before the solve each pose's edge is rolled about the weapon's line (`Relieve`, rebuilt
    2026-12-22): each frame's rolls (every 5° round) are costed by how far they turn the edge from the way it should
    face (out of the hit window the authored edge, 90° of roll costing as a 60° bend; in the window, eased in and out
    over 6 frames, free within 60° of the way the weapon moves and soft beyond, 40° more costing as a 60° bend, so the
    edge or face leads at the hit) and by the arms' own solve of the rolled hands (bend, twist, elbow), never rolled
    past 110° but for the spear; then the rolls through the whole clip are chosen together (the least cost with each
    20° turn between frames costing half a 60° bend), from the roll the clip before leaves and to the one the next
    starts with. Chosen frame by frame, two rolls costing about the same swapped between frames and turned the hands
    over. The elbows' swings are chosen the same way (`Path`): each frame's 72 swings costed by the solve, the clip's
    path the least cost with each 25° turn between frames costing half a 60° bend, from the elbows the clip before
    leaves to those the next one starts with (held from where the hands come to rest); a greedy frame-by-frame solve
    followed whichever way the elbow went first and could carry it round the wrong side through a fast blow,
    corkscrewing the forearm. The swings are then eased frame to frame (the search is 5° apart, an inch of jerk at
    the elbow), but no frame is eased onto a swing costing much more than its own: an arm reaching straight out turns
    its forearm fast as the swing goes round (the elbow hardly moving), and easing there left a frame turned palm out
    past what a forearm turns. The forearm's two twist bones take a share of the hand's twist and the elbow helper half the bend (all are heavily skinned); a hand on a handle
    has its fingers curled round it (`SurviveGrip.Wrap`), the others the game's grip from the class's idle (the
    bow's string hand its hold). The right hand holds the grip; the left a two-handed
    weapon's own `left_hand` point (two-handed 5.5 in down the handle, hammer 23.6 less its slide, spear 19.7
    ahead), or rests low at the left for one-handed; the bow's grip is in the left hand and the right is on the
    string.
  - *Values* (inches, view space, chosen by eye from offline renders, the one-handed, two-handed and hammer keys then
    refined by an offline search against the probe's checks, inferred): one-handed ready (15, -8, -6.3), the
    blade up and forward, combo3 a chop from above at the right down across to the left, combo1 brought back with
    the blade turned down ahead, under the crosshair, and up at the right; two-handed (19, -6.5,
    -1.5), the bat or axe upright at the right with both hands in view (its head above the view at rest); hammer's
    right hand (18, -1, -8) by the butt, the left 5 in up the handle, the head in view at the upper right at rest
    (about 28° right, 25° up, 60 in out), on every wind-up and through the held charge, combo1 cocked high at the
    right and brought down through the middle, combo2 a flat sweep across the middle, combo3 the other diagonal
    (right-high to lower-left) and lifted back up it, slower (swung back along the bottom, the hands dropped out of
    the view); spear's rear hand (15, -5.6, -6.4) aiming at (66, -2, -16), the front 8 in up the haft, both in view.
    The bow at rest (16, 9, -9) upright at the left; at full draw the nock under the chin at (5.5, -0.5, -5) with
    the string hand on it, the bow's middle at the arrow's height 25 in out at (25, 2.4, -3.7), canted 25° (its top
    leaning left), the arrow from the nock past the riser's right side (2.4 in off the bow's middle) with its head
    1.4° from the crosshair. On the release the string hand springs open out through the lower right of the view
    and drops, the bow kicks and settles below the crosshair, the string straight again.
- **Tuning pass for guns (2026-12-21, all values tuned by eye from offline renders, inferred)**:
  - *Guns*: each reload moved back toward where the gun rests by 85% of the gun's travel from it (keep 0.15; the
    revolver hg06 as it is: held up, its left arm crossed the eyes); a handgun's shot held back past 2 in by 70% (hg02's
    kick threw the hands through the eyes); a cocking gun's shot and empty reload keep the gun in the left hand while
    the right works the action (`PlayerArms.GunShift`, as Snake's first-person gun; before, the rifle flew off with the
    right hand); launchers rest at (8, -9, -11) (ms00, ms02) and (8, -12, -13) (the box launchers ms01, ms03) instead of
    the long-gun place, where the tube or box filled the middle of the view. Launcher and revolver reloads still swing
    the gun out of view for part of the reload (reported by the probe, not failed).
- **Bow**: its model stands upright with the arrow along +X (`ammo` -8.8 in behind the grip, `muzzle` ahead), so the
  game's hand rule with the point's stored turn would lay it on its side: the bow is turned to the arrow's line
  instead (inferred). Its string's nock is the bone `SKL_002_STRING_B` (at `ammo`); the nock and the arrow follow the
  right hand's point back along the arrow (up to 26 in, while the hand is within 6 in of the line; our choice), and
  the arrow shows only while that hand is on the string (`SurviveArms.OnString`), so it no longer appears beside
  the bow before the hand reaches it. With arms the arrow is turned on the nock to pass the riser's right side,
  2.4 in off the bow's middle at the grip (`SurviveArms.ArrowYaw`; the risers reach 1.4-2.5 in to that side by the
  rest, so through the middle the arrow's head was hidden behind the riser). At full draw the nock is 11 in back;
  on the release the hand leaves the line, so the string snaps back.
- **Guns**: Survive ships The Phantom Pain's player gun archives at the same paths (`pl_rcvr_<family>.mtar`) and the
  slingshot's own (`/Assets/ssd/motion/mtar/player/equip/receiver/pl_rcvr_hg20.mtar`, whose clips carry hg01's names);
  they go through `PlayerArms` unchanged with the survivor's body. A gun's family is its sound code (the receiver's
  model code). Every family the guns use has its clips (ar00, ar01, gl00, hg00, hg02, hg06, hg08, hg10, hg20, ms00-03,
  sg01-03, sm00, sm01, sr00, sr01, sr03, sr04).

`SURVIVE_ARMS=1 GAME=survive` builds both bodies' arms for every melee class, the bow and every gun family offline.
Melee and bow: every clip the weapons play is there with the game's name and length; each hand reaches its target
(within 1 in); the clips meet where one hands over to the next (the hands within 0.75 in, the elbows within 1.25);
no arm or weapon vertex comes within 4 in of the eyes; the left hand stays on a two-handed weapon's handle; each
weapon is in view on every idle frame and not over the crosshair; each blow is fastest inside its hit window (and
no faster on the way back), comes within 20° of the middle of the view there (25° for one- and two-handed swings,
whose wrists bent past 70° to point the head straight ahead), and shows the weapon or its hand at the hit; the held
charge and full draw show it on every frame; the arrow points ahead with its head near the crosshair and the nock
is drawn at full draw only. Since the second tuning pass (2026-12-21) also: no wrist in view (its palm 3° inside
the edges) bends more than 70° from its forearm on any frame; a two-handed weapon (bat, axe, hammer, spear) shows
both palms on every idle frame and on some frame of each blow's hit window; and, from the bow's own model at full
draw (its string vertices moved with the nock bone as `SurviveBow` moves it, the nocked arrow from the ammo's shell
parts), the string drawn at least 6 in, the nock under the cheek within 3 in of the string hand, the arrow's head
within 6° of the crosshair and the arrow within 10° of the line of sight. Since the third pass (2026-12-22): no
forearm in view twisted outside -90° to 170° (palm out to palm up); no elbow 3° inside the view's edges (in view
just inside the edge is reported), and no elbow moving 2 in more than its hand in a frame while that hand is in view
outside the strike (from 3 frames before the hit window to its end the elbow leads the whip); the hammer's and
spear's head (not only a fist) in view at rest and through the held charge, and the hammer's on every wind-up
(the spear's reported); the head (not the handle) crossing within 20° of the middle at the hit; at the hit the
edge or face within 80° of the way the weapon moves; nothing floating: the weapon never in view with neither palm
in view or within 5° of an edge; a hammer's or spear's way back at most half as fast as the blow; a spear thrust's
point reaching at least 7 m/s and 16 in in its window, never more than half of it in one frame, and held out at
full reach at least 3 frames; the spear's combo2 and charged strike overhand (the rear palm above the
eyes' height at the right, the haft pointing down, the point driven forward and down) and the charge held raised;
the bow's riser 24-28 in out at full draw, canted 15-25°, crossing the crosshair's height at least 5° left of it,
the arrow's head not hidden behind the bow and the arrow shown over at least 8°, the arrow on the string only from
the draw's 10th frame (when the hand gets there) and on every frame of the hold, and on the release the string hand
seen in frames 1-10 and the bow off the crosshair from frame 8. Since the fourth pass (2026-12-22) also: every hand
on a handle closed on it on every frame of every clip, for every weapon of the class (the right hand of every melee
class, the left on a two-handed weapon, the bow's riser hand): the handle's line through the fist, the palm's skin
within 0.6 in of the handle's surface, the middles of the index, middle and ring fingers' middle bones within 0.6 in
of it and none inside it, the thumb on the other side of the handle from the palm, the handle at most 20° off the
knuckles' line and the fingers wrapping at least 100° round it from the palm (the handle's line, centre and radius
measured from each weapon's own mesh about where the hand holds it); and an overhand spear blow's rear palm at most
5° below the eye line at the hit's end (it drives the point down from above rather than ending as an underarm
thrust), its point angled at least 6° further down through the blow and its head at least 6° left of both fists
through the hit window (seen beside the right forearm); and two hands on one handle at least 3.8 in apart, palm to
palm, on every frame either is near the view. Measured (man / woman, the same now the woman's shoulders sit at the man's): wrists in view at most 60° (one-handed),
62° (two-handed), 64° (hammer), 32° (spear), 68° (bow); forearms in view twisted -83° to 168°; no hammer or spear elbow 3° inside the
view (one-handed 3 frames of combo3, reported); the most an elbow moves beyond its hand 1.7 in; the arms at nearest 4.9/5.0 in from the eyes
(the bow's string hand under the chin; melee 5.5/5.9 in, the spear's charged lunge); heads at the hit 2-20° from the
middle (one-handed), 4-20° (two-handed), 4-9° (hammer), 1-14° (spear); edges at the hit 14-72°, 13-55° and 5-62° off
the way the weapon moves; every blow at least 1.1 times faster than its way back (hammers 2.1, spears 3.3); spear
thrusts 16-30 in, fastest 8.4-16 m/s, held out 10-12 frames; the spear's weapon at nearest 8.2 in from the eyes
(combo3); the bow's riser 27 in out, canted 24°, its axis 9.4° left of the crosshair at the crosshair's height,
the arrow's head 1.4° from the crosshair (2.4° for the cross-line bow), 7.0° off the line of sight, the arrow nocked
from frame 12-13 of the draw. Grips, over every frame of every clip and every weapon of the class (the right hand,
then the left): the palm's skin off the handle's surface at median/worst 0.07/0.29 in (one-handed), 0.20/0.34 and
0.19/0.31 (two-handed), 0.19/0.34 and 0.22/0.36 (hammer), 0.20/0.32 and 0.17/0.29 (spear), 0.04/0.18 (the bow's
riser hand); the finger middles at worst 0.52-0.59 in off it, none inside it; the handle at most 15-17° off the
knuckles' line; the fingers wrapping at least 110-150° round it; out of the fist on no frame. The one-handed and two-handed weapons' heads at rest are reported, not failed (a bat
or axe rests upright at the right, its head above the view; tilted in, it stood across the crosshair), and so are
the clips' joins as chained in play (combo into combo; the weapon's own blend covers them).
Guns: every gun clip keeps the barrel along the view and every reload keeps some of the gun in view (launchers and
the revolver reported) (0 failures). `SURVIVE_ARMS_OUT` writes frames as OBJs for checking by eye (the bow with its
string drawn and the arrow nocked; each file's first line notes the frame's wrist bends; melee and bow:
the idle, each blow's hit and the holds, or `SURVIVE_ARMS_FRAMES` as `clip:frame` or `clip:first-last/step`; gun
families: the aim, a shot frame and the middle of the reload); `SURVIVE_ARMS_TRACK=clip/step,...` prints the weapon's
and hands' paths, `SURVIVE_ARMS_LAUNCHER` and `SURVIVE_ARMS_RELOAD_KEEP` try other gun values.
