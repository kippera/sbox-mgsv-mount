# Stage 3e: enemy UAV, research (2026-12-20)

Findings from the game files (TPP only; GZ and Survive have no UAV). Scratch dumps, extracted Lua and renders were in
the researching session's scratchpad and are not kept; everything needed is below.

## Files

All in `/Assets/tpp/pack/mission2/online/o50050/o50050_area.fpk` / `.fpkd` (FOB mission only):

- Model `/Assets/tpp/mecha/uav/Scenes/uav0_main0_def.fmdl` (15 bones, 9 meshes, 4 mesh groups, 4 LODs) + `.fcnp`.
  Loads today as a static prop on the Props page, showing every part at once.
- Parts `/Assets/tpp/parts/mecha/uav/uav0_main0_def_v00.parts` (fpkd): model, fcnp, mtar, Fova1-5, targets
  DefenseTarget / DefenseTargetLmg / DefenseTargetGl, effects MuzzleFlash (CNP_LMG_MUZZLE_FRASH),
  MuzzleFlashUnderBarrel (CNP_GRENADE_MUZZLE_FRASH), Lamp (CNP_EYE), Light (CNP_LIGHT, `fx_tpp_gunlgt02_s5MG`),
  BrokenSmoke, BreakExplosion (`fx_tpp_expgrnd01_s2LG`), BreakExplosionS (`fx_tpp_expuav01_s2.vfx`), DropWater, Ricochet.
- Colour variations `/Assets/tpp/fova/mecha/uav/uav0_v00.fv2`, `uav0_v01`, `uav1_v00`, `uav1_v01`, `uav1_v02`. They only
  swap Base_Tex (and sometimes Layer_Tex) on materials 0 and 2: no choices, no mesh-group toggles.
  uav0_v00 light body (c00, today's default); uav0_v01 light + yellow layer `cm_scol4_c17`; uav1_v00 dark (c01) +
  dark grey `c02`; uav1_v01 dark + yellow; uav1_v02 dark + blue `c19`. Which one the game uses is C++ (likely the
  Mother Base colour setting, unconfirmed).
- Motion `/Assets/tpp/motion/mtar/uav/Uav_layers.mtar`: one clip `uav0_s_idl`, 240 frames, looping, no .frig (units
  keyed by the low 32 bits of each bone's name hash). ROOT: small hover bob (rotation + translation). SKL_005_ROTER
  spins about the vertical at about 30° a frame. The leg ends wobble slightly. **No gun-aim animation**: aim in code
  on SKL_001_HEAD (yaw) and SKL_002_GUNBASE (pitch). Note: MotionProbe wrongly pairs this mtar with tpp_bear.frig.
- Hit volumes `/Assets/tpp/parts/mecha/uav/UavDefense.tgt`, `UavDefenseGl.tgt`, `UavDefenseLmg.tgt` (fox2
  GeoxTargetDesc, primType 4, category "POWER", throughValue 200):
  - UavDefense: Root0 on SKL_000_ROOT scale (1.27, 0.39, 1.21); Camera on SKL_004_CAMERA (0.22, 0.21, 0.22); Head on
    SKL_001_HEAD pos (-0.005, -0.08, -0.016) scale (0.24, 0.31, 0.27).
  - UavDefenseLmg: Gun_Rifle on GUNBASE_END pos (-0.057, 0.003, 0.19) scale (0.20, 0.10, 1.14).
  - UavDefenseGl: Gun_Launcher0 pos (-0.31, 0.06, 0.12) scale (0.46, 0.29, 0.61).
  - FOB text "Shot the weakpoint of a UAV": the camera/head is the weak point.
- Game object `/Assets/tpp/level/mission2/online/o50050/o50050_npc_uav.fox2` (TppUav, TppUavParameter has only
  partsFile). TppUavLocatorParameter has only `identifier`. Routes are named in the layout Lua (patrol `rt_ptl_*` /
  `rts_around_*`, combat `rt_cbt_*`); their heights are in .frt route files, which the mount can't read.
- No UAV-named sounds (.sbp/.wem); they're probably hashed events in common banks.
- Sounds, checked 2026-12-20: neither file names any. The .parts (20 entities: DataSet, ModelDescription, 3
  FoxTargetDescription, 9 EffectDescription, 6 FileResourceDescription) has no sound description, no .sbp/.bnk and no
  Wwise event. The clip `uav0_s_idl` has no motion events: its FoxData holds only the skeleton list and the UNIT
  tracks, and the "sd" category hash appears nowhere in the .mtar (`UAV=1 UAV_EVENTS=1`). The local TPP wwnames
  list has no UAV, drone or rotor names. So the rotor loop, gunfire and explosion sounds are posted from C++ (TppUav)
  by event ids we don't have names for.
- Effects in the .parts, full paths (each EffectDescription: attach point, offset, file):
  - MuzzleFlash: CNP_LMG_MUZZLE_FRASH, `/Assets/tpp/effect/vfx_data/muzzle/fx_tpp_mzfasr10m_s0FG.vfx`
  - MuzzleFlashUnderBarrel: CNP_GRENADE_MUZZLE_FRASH, `/Assets/tpp/effect/vfx_data/muzzle/fx_tpp_mzfgrl01_s0LG.vfx`
  - Lamp: CNP_EYE offset (-0.0485, 0.04, 0.085), `/Assets/tpp/effect/vfx_data/mecha/fx_tpp_mchctvflrchf01_s0.vfx`
  - BrokenSmoke: SKL_000_ROOT, `fx_tpp_smkmchbrk01_m1LG` (by name, through the vfx file loader, no path)
  - BreakExplosion: SKL_000_ROOT, variation "Mch", `/Assets/tpp/effect/vfx_data/explosion/fx_tpp_expgrnd01_s2LG.vfx`
  - Light: CNP_LIGHT, `/Assets/tpp/effect/vfx_data/flare/fx_tpp_gunlgt02_s5MG.vfx`
  - DropWater: SKL_000_ROOT, `/Assets/tpp/effect/vfx_data/splash/fx_tpp_splwtr09_s1.vfx`
  - BreakExplosionS: SKL_000_ROOT, `/Assets/tpp/effect/vfx_data/explosion/fx_tpp_expuav01_s2.vfx`
  - Ricochet: no attach point, `/Assets/tpp/effect/vfx_data/ricochet/fx_tpp_rctirn01L_s0LG.vfx`
  None starts by itself (createStartEffect false); C++ switches them on by part name.

## Mesh groups (none hidden by default)

| Group | Mesh | Material | Skinned to | What |
|---|---|---|---|---|
| MESH_ROOT | 0 | mat0 main0 | ROOT, HEAD, legs | duct ring, body, 3 legs |
| MESH_ROOT | 1 | mat0, two-sided | SKL_005_ROTER | rotor blade |
| MESH_ROOT | 2 | mat0 | ROOT, HEAD | inner body |
| MESH_ROOT | 3 | mat2 wepn0 | SKL_004_CAMERA | camera |
| MESH_ROOT | 4 | mat1 additive `cm_lemt0` | SKL_004_CAMERA | lamp glow quad |
| MESH_arm | 5, 6 | mat0 | GUNBASE, GUNBASE_END | weapon bracket |
| MESH_grenade | 7 | mat2 wepn0 | GUNBASE_END | drum grenade launcher |
| MESH_lmg | 8 | mat3 wepn1 | GUNBASE_END | light machine gun |

The origin is at the top, on the rotor plane; the body hangs about 0.9 m below it.

## Skeleton (Fox space, metres; model space positions)

| # | Bone | Parent | Position |
|---|---|---|---|
| 0 | SKL_000_ROOT | - | 0, 0, 0 |
| 1 | SKL_001_HEAD | ROOT | 0, -0.4, 0 |
| 2 | SKL_002_GUNBASE | HEAD | -0.1, -0.53, 0.05 |
| 3 | SKL_003_GUNBASE_END | GUNBASE | -0.1, -0.71, -0.1 |
| 4 | SKL_004_CAMERA | HEAD | 0, -0.53, 0.23 |
| 5 | SKL_005_ROTER | ROOT | 0, 0, 0 |
| 6-8 | SKL_010_ARM_M, SKL_011_ARM_M_END, foot (unnamed) | | legs ("ARM" = landing leg) |
| 9-11 | SKL_020_ARM_L, SKL_021_ARM_L_END, foot | | 0.589, 0.025, -0.34 |
| 12-14 | SKL_030_ARM_R, SKL_031_ARM_R_END, foot | | -0.589, 0.025, -0.34 |

fcnp (on SKL_003_GUNBASE_END): CNP_LMG_MUZZLE_FRASH (-0.066, 0.016, 0.83), CNP_GRENADE_MUZZLE_FRASH (-0.146, 0.098,
0.641), CNP_LMG_EJECT, CNP_GRENADE_EJECT. On SKL_004_CAMERA: CNP_EYE (0, 0, 0), CNP_LIGHT (0.133, -0.026, 0.121).

## Variants (how the game picks them)

C++ shows the weapon from `SetDevelopLevel{developLevel, empLevel}` sent by Lua: `TppEneFova.GetUavSetting()`
(TppEneFova.lua:800-895) via `mtbs_enemy.SetupUAV` (mtbs_enemy.lua:455-505; also SetPatrolRoute, SetCombatRoute,
SetCommandPost, SetCombatGrade).

- LMG_0/1/2 (lethal): machine gun (MESH_arm + MESH_lmg).
- SMOKE_0/1/2 (no-kill): grenade launcher (MESH_arm + MESH_grenade) firing smoke shells.
- SLEEP_0 (no-kill): grenade launcher firing sleeping-gas shells; soldiers get gas masks (useGasMask).
- empLevel 1-3 (equip grade 9/10/11; `{[9]={4,2},[10]={5,3},[11]={6,4}}`, empLevel = grade - 8): the battery-drain
  field (drains the player's NVG and prosthetic arm; per player reports 50/75/100 m). It adds no meshes.

The user's summary (2026-12-20): Standard lethal = 5.56 mm machine gun, patrols, sounds the alarm, fires bursts;
Smoke = deploys smoke; Sleep grenade = knocks out intruders; Battery-draining = passive proximity drain field.

## Numbers in data (column meanings undocumented, same layout as the soldier rows)

- DamageParameterTables.lua: `ATK_UavLmg,600,500,40,0,0,300,30,INJ_TYPE_BULLET,...`; `ATK_UavGrenade,16e3,3500,2e3,...`;
  `ATK_UavSleepGusGrenade,0,0,0,3e3,1e5,...` (stamina only); `ATK_UavExplosion,4500,3500,4e3,...` (its own blast).
- EquipParameters.lua bullets: `BL_UavLMG,450,450,15,...` (450 likely m/s); `BL_UavGrenade` / `BL_UavSmokeGrenade` /
  `BL_UavSleepGasGrenade` all `180,100,9.8,...` (shells, gravity 9.8). Shell model
  `/Assets/tpp/parts/weapon/bul/bu01_whed0_def.parts`.
- TppDefine.lua:31 MAX_UAV_COUNT 16.
- Not in data (C++): HP, sight cone and range, speed, patrol height, fire rate.

## Effect sounds (TPP)

`SKIP_BUILD=1 GAME=tpp TPP_SOUNDS=1 tools/verify.sh`: The Phantom Pain's effect banks are the .sbp packages directly in
`/Assets/tpp/sound/asset/` less the voice (`vox_*`) and music (`bgm*`) ones: 84 packages, all bank version 88, indexed
in about 55 ms (28,808 objects, 3,268 events, 2,892 wems, 4.4 MB of hierarchy). The shared `SoundLibrary` and
`WwiseEventPlayer` read them unchanged (v88 keeps the original child-list rule): switch containers 429/441 laid out,
random/sequence 9,847/9,856, layers 58/58. 254 TPP effects post 173 distinct events: 169 play sounds, 4 only source
plugins, none missing from the banks.

Of the effects the soldiers and the UAV play, four name sounds: the hand grenade blast and the ground explosion
(`Play_sfx_w_p_grenade_exp`, common_bank_01, a layer of 3 PCM sounds, 7.6 s), the smoke grenade
(`Play_sfx_m_smoke_candle_on`, common_bank_01, 2 sounds) and the UAV's broken smoke (`Play_sfx_c_damage_smoke`,
vehicle_000_resident, 1 sound). The muzzle flashes, the ricochet, the camera lamp and light and expuav01 name none:
gunshots live in the weapon banks (`w_ar00`, `w_gl00`, `w_hg00` ... `w_sr01`) and are posted by the game's code.

## Soldier animation sounds (TPP)

`SKIP_BUILD=1 GAME=tpp TPP_SOUNDS=1 TPP_SOUNDS_CLIPS=tpp_soldier tools/verify.sh` (TPP_SOUNDS_UNITS=1 lists every unit,
TPP_SOUNDS_LUA=1 prints the Lua). The tpp_soldier clips carry 360 sound units: 284 SoundDaemon anim events
(FOOT_GROUND_L/R, FOOT_LEAVE_L/R, RATTLE_SUIT, each with a locator) and 76 direct Wwise events (18 distinct, all in
common_bank_01, e.g. `Play_sfx_m_bodyfall_body` on the knockdowns). TPP's `/Assets/tpp/sound/scripts/motion/setup.lua`
registers the same 11 anim events as Survive's; `/Assets/tpp/sound/scripts/chara/SoundTppSoldier.lua` maps the
footsteps to `sfx_E_Fs_Grd_L` ... and the rattle to `sfx_E_Rtl_Suit`, through `soldier_type_switch` (nom for a plain
soldier; hvy, ish, wmu, qui, vol ... for the others), then `soldier_foot_switch` (the surface symbol and the step:
`SOILA_Wk`, `ROCKA_Rn`, `SOILAW_WkC` ..., 100 cases; steps Wk, WkC, Rn, RnC, Dh; a W after the symbol for wet ground)
or `soldier_suit_switch` (Wk, WkC, Rn, RnC, Dh, cr, cp).

The footstep switches hold a feedback node (HIRC type 17, the controller rumble) beside their sounds; the v88
child-list rule now counts it as a child (random/sequence containers all laid out, 9,856; switches 432 of 441).

s&box: `ClipBuilder.AddEvent` puts a game-defined `AnimationEvent` subclass into a runtime graph clip at a normalised
time; the renderer fires it to `Component.IAnimationEvent` handlers on its GameObject as the graph samples the clip.
The soldier graph's log line says how many sound events were baked, or why the engine refused them.
