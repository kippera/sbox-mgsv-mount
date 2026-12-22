# Stage 5: weapons, research (2026-12-21)

Findings from the game files, TPP first, GZ where it is cheap. Scratch dumps (extracted Lua, offline renders) were kept
in the researching session's scratchpad and are not kept here. Everything needed is below. Paths are game paths.
"Verified" means checked offline with the verify tool (`WEAPONS=1`, `TPP_SOUNDS_EVENTS`, `MOTION_FILTER`, `ATTACH_FCNP`,
`UAV_FX`).

## Where weapons live

### Two kinds of weapon model

- **Ready-assembled guns** (`asw`, "assembled weapon"): one model per gun, for the soldiers, buddies, pickups and the
  GZ player. Each is a `.parts` under `/Assets/tpp/parts/weapon/assemble/<kind>/xxNN_mainN_awN_v00.parts` with one
  ModelDescription naming `/Assets/tpp/weapon/asw/Scenes/<name>.fmdl` and its `.fcnp`. Kinds: `asr` assault rifles,
  `hag` handguns, `smg`, `shg` shotguns, `snr` sniper rifles, `mag` machine guns, `mis` missiles. TPP has 73. GZ has 11
  (ar00 aw0, aw1, aw2, aw3, aw5; hg00; hg01; sg01; sm00; sr01 aw1), in `col_common.fpkd` and similar, under the same
  paths. GZ's `.parts` store their strings hashed: name them with `FoxDataNames.AddKnownPaths`.
- **Customised guns** (TPP's R&D weapons, "chimera"): built at runtime from part models. Each part has its own `.parts`
  (`/Assets/tpp/parts/weapon/<folder>/<id>_def_v00.parts`) naming `/Assets/tpp/weapon/<folder>/Scenes/<id>_def.fmdl` and
  `.fcnp`. Some magazines name the `.fmdl` directly and have no `.fcnp`. Folders: receivers by kind (`asr`, `hag`,
  `smg`, `shg`, `snr`, `mag`, `sas`, `grl`, `mis`), `bar` barrels, `amo` magazines, `stk` stocks, `mzl` muzzle devices,
  `sup` suppressors, `sit` sights, `grl` under-barrel launchers, `grp` grips, `flt` flashlights, `lsr` lasers.
- Throwables (`thr`), placed weapons (`put`), heavy weapons (`hew`), blades (`bld`) and shields (`sld`) also have
  `.parts` in the equip table.

### The tables (TPP Lua; all read by `WeaponTables`, data only, about 50 ms)

| Script | Engine call | What it gives |
| --- | --- | --- |
| `/Tpp/Scripts/Equip/EquipIdTable.lua` | `TppEquip.ReloadEquipIdTable` | Rows of {EQP id, EQP_TYPE, WP id, block, .parts (or .fmdl), .fpk}. 178 `EQP_WP_*` rows. |
| `/Assets/tpp/level_asset/weapon/ParameterTables/parts/EquipParameters.lua` | `TppEquip.ReloadEquipParameterTables2` | All the stats tables (below), with ids in every row. The older copy under `/Tpp/Scripts/Equip/` has no ids: use this one. |
| `/Tpp/Scripts/Equip/ChimeraPartsPackageTable.lua` | `TppEquip.ReloadChimeraPartsInfoTable` | Each part id's files: per-kind tables of {part id, 1-based index into `packageInfos`}. `packageInfos` rows are {.parts, .fpk, camo .fv2, camo .fpk, clean .fv2, clean .fpk, default .fv2, default .fpk}. Also `color`: the 120 paints (`/Assets/tpp/fova/weapon/all/wfv_camo_cNN.fv2` in `/Assets/tpp/pack/collectible/fova/color/wfv_camo_cNN.fpk`). |
| `/Assets/tpp/motherbase/script/EquipDevelopConstSetting.lua` | `TppMotherBaseManagement.RegCstDev` (one call per item) | The R&D menu: p01 equip id, p06 name lang id, p07 description lang id, p08 icon, p09 development group. 439 weapon rows. `EQP_WP_<n>` builds the gunBasic row `WP_<n>`. |
| `MotherBaseWeaponSpecSetting.lua` | `RegistWeaponSpecInfo` | The menu's spec bars (AccuracyOfFireSpec, EffectiveRange, FireCountPerSec, damage). |
| `DamageParameterTables.lua` | | ATK rows (below). |
| `EquipParameterTables.lua` | | BlastParameter (explosions), SupportWeaponParameter (throwables, placed). |
| `RecoilMaterialTable.lua` | | Bullet-hole and hit effects by surface material. |
| `EquipMotionData.lua`, `EquipMotionDataForChimera.lua` | | Each weapon's motion archive and the procedural moves on firing (below). |
| `WeaponPartsUiSetting.lua`, `WeaponPartsCombinationSettings.lua` | | The customisation menu: which parts fit which receiver. |

The resolution chain, all by name with nothing written down by hand:

- An equip id gives, through EquipIdTable, its WP id, its assembled `.parts` and its package.
- A WP id gives its gunBasic row: {WP, receiver RC, barrel BA, magazine AM, stock SK, muzzle MZ, muzzle option MO,
  sight ST, sight ST, under-barrel UD/UB, option LT/LS, option LT/LS, grade}. There are 499 rows. `*_None` means
  none.
- A part id gives, through ChimeraPartsPackageTable, its `.parts` and variations. Some part ids have no files. 246
  gunBasic rows hold one, mostly barrels built into the receiver (BA_10101, BA_40042).
- An R&D row gives its name: p06, a lang id, is looked up in `/Assets/tpp/lang/ui/tpp_weapon.eng.lng2` (in
  `/Assets/tpp/pack/ui/lang/lang_default_data_eng.fpk`; 678 entries; read by `LangFile`). Part names are in
  `tpp_parts.eng.lng2` (`lang_tpp_parts_eng.fpk`). Paint names were not found.

GZ has no equip or parameter tables. Its weapons are set up in C++; `GZWeapon.lua` only lists ids such as
`WP_ar00_v03`. GZ weapons would borrow the stats of TPP's receivers of the same family.

### Connection points (`.fcnp`)

The points sit on SKL_000_ROOT unless noted. Weapon bones carry positions only and are never turned at rest. The
weapon's origin is the grip, where the right hand holds it. The assembled rifle ar01_main1_aw0 (Fox space, metres):

| Point | Where | Note |
| --- | --- | --- |
| CNP_REAR_SIGHT | (0, 0.116, -0.053) | |
| CNP_EJECT | (0, 0.058, 0.104) | turned (180, -90, 180) |
| CNP_LEFT_HAND | (0, 0.019, 0.224) | |
| CNP_FRONT_SIGHT | (0, 0.116, 0.501) | |
| CNP_MUZZLE_FLASH | (0, 0.053, 0.566) | |
| CNP_GUN_STOCK | (0, 0.015, -0.368) | |
| CNP_AMMO | (0, -0.029, 0.097) | |
| CNP_FLASH_POINT, CNP_FLARE | (0.042, 0.05, 0.522) | |

Points on each kind of part:

- **Receivers:** CNP_AMMO, REAR_SIGHT, EJECT, BARREL, STOCK, RAIL, SIGHT_BARREL, SIGHT_RECEIVER, sometimes
  MUZZLE_FLASH (handguns), MUZZLE_OPTION, SYSTEM_*.
- **Barrels:** MUZZLE_OPTION, FRONT_SIGHT, LEFT_HAND, SYSTEM_LASER, SYSTEM_LIGHT, SYSTEM_GRIP, UNDER_BARREL.
- **Muzzle devices and suppressors:** MUZZLE_FLASH. **Stocks:** GUN_STOCK. **Sights:** FRONT_SIGHT and REAR_SIGHT.
  **Flashlights:** FLASH_POINT. **Lasers:** BEAM_POINT.
- **Under-barrel launchers:** `*_UB` points (MUZZLE_FLASH_UB, LEFT_HAND_UB). **Grips:** LEFT_HAND_UB.

Each part hangs by its own origin on a point of an earlier part, the newest that has one. These rules were checked in
offline renders: the customised SVG-76 matches its ready-assembled model, and AM MRS-4, MACHT 37L, G44K, ALM 48S,
S1000, UN-ARC-NL, M2000-D, UN-AAM, WU S333, the FB MR launcher and others look right.

| Part | Hangs on |
| --- | --- |
| barrel | BARREL |
| magazine | AMMO |
| stock | STOCK |
| muzzle device and suppressor | MUZZLE_OPTION (the barrel's, else the receiver's); the suppressor's MUZZLE_FLASH wins |
| first sight | SIGHT_RECEIVER, else RAIL |
| second sight | SIGHT_BARREL, else RAIL |
| under-barrel launcher | UNDER_BARREL |
| grip | SYSTEM_GRIP |
| flashlight | SYSTEM_LIGHT |
| laser | SYSTEM_LASER |

A part with nowhere to hang is left out. Examples: a revolver-shotgun's shells and a launcher's drum or rocket, which
the game keeps inside the receiver.

The characters' hands carry points for holding a gun: CNP_RIGHT_HAND on SKL_023_RHAND at (-0.08, 0, 0) and CNP_LEFT_HAND
on SKL_013_LHAND at (0.08, 0, 0) (some bodies 0.053 / -0.009). The gun's grip goes on the right one (stage 5b).

### Hidden mesh groups

Hidden mesh groups (`_IV`) are names found by hashing likely words against the stored hashes. The receivers hide the
rail pieces a mounted part needs:

| Group | Count | Where and when shown |
| --- | --- | --- |
| `MESH_RAIL_SHORT_IV` | 143 receivers | The top rail. Shown when a sight is mounted. |
| `MESH_RAIL_LONG_IV` | 125 | The rail's extension forward. Shown for a second sight. |
| `MESH_RAIL_IV` | 28 | A rail on some handguns and SMGs. Shown with a sight. |
| `MESH_RAIL_OPTION_IV` | 96 receivers, 15 barrels | The rail under the front. Shown for a light, laser or grip. |

The table's "when shown" rules are guesses, checked in renders. Without them sights float above the receiver.

Groups left hidden:

- `MESH_IRON_SIGHT_IV`
- `MESH_GRIP_IV` (machine-gun barrels)
- `MESH_AMMO_IV` (spare shotgun shells)
- `MESH_HANDGUARD_IV`
- `MESH_DOT_IV` (red-dot reticles, additive)
- `MESH_OPEN_IV` (a rocket's open state)
- `MESH_SHIELD_IV`
- `MESH_SELECTOR_IV`
- three unnamed groups (`94ae51dc38a5` on ar02, `dd2e6bbc7ad7` on sg01, `1c259306dbbe` on hg09)

The flags in `receiverParamSetsSystem` (12 columns, several 0/1) probably drive these groups. The columns are not
decoded yet.

### Paint and form variations

- **Assembled (asw) models** have no variations: their textures are final.
- **Customised parts** have three variations each:
  - default (`/Assets/tpp/fova/weapon/<folder>/default/<model>.fv2`, the factory finish; the props already applied
    it);
  - camo-ready (`_cam`): a base, plus a LayerMask where paint goes;
  - clean (`_clv`): purpose unconfirmed.
- **A paint** (`wfv_camo_cNN.fv2`) sets `Layer_Tex_SRGB` to `/Assets/tpp/common_source/layer/cm_camo4_cNN_lym.ftex`
  (from `wfv_color_all_in_one.pftxs`) on 11 standard weapon material hashes (4dcd07f6, e6711f7f, ...). Parts use
  `fox3DDF_Blin_LayerMul_*` techniques, so the layer multiplies in where the camo-ready mask says.
- Verified in renders: camo-ready + paint gives the expected desert, woodland and urban patterns on every part of the
  MRS-4.

## Stats (EquipParameters.lua, level_asset copy)

Tables keyed by id: gunBasic, receiver, barrel, magazine, stock, muzzleOption, sight, underBarrel, option, bullet. The
pool tables (`receiverParamSetsBase`, `...Wobbling`, `...System`, `...Sound`, `barrelParamSetsBase`,
`bulletParamSetsBase`) are indexed 0-based from the rows. Column meanings, from the mgsvmoddingwiki pages
"EquipParameters" and "Custom Weapons", match the data.

| Table | Columns |
| --- | --- |
| receiver | {RC, ATK id, base index, wobble index, system index, sound index} |
| receiverParamSetsBase | {fire rate (rounds per minute), aim-assist distance, gun aim adjust, effective range (m), effective range shown, ADS zoom, ADS field of view, reload speed} |
| receiverParamSetsWobbling | {spread per shot, ?, spread recovery, spread min, spread max, shot kick, shot kick 2} |
| receiverParamSetsSystem | {EQP_TYPE, reticle, trigger (SEMIAUTO, FULLAUTO, 3PBURST, COCKING), show magazine mesh, +1 in chamber, …} |
| receiverParamSetsSound | {fire sound root: "ar00", "hg00", …} |
| barrel | {BA, base index, BARREL_LENGTH_*, …} |
| magazine | {AM, EQP_AM, capacity, total carried, bullet id} |
| bullet / bulletParamSetsBase | speed, NPC speed, drop, falloff (tranquiliser, damage and impact near / far / residual), penetration level, trail effect (`bulletTrailEffectList`: `fx_tpp_wepbltlin01_s0LG` …) |
| stock | {SK, spread recovery multiplier, sway multiplier} |
| DamageParameterTables ATK row | {ATK, lethal, stamina, impact, …, injury type, source} |

Example: SVG-76 (WP_30001), AM MRS-4 (WP_30101). `WEAPONS_STATS=<weapon id>` prints a gun's raw rows and its
`GunStats`.

- RC_30101 → base [36] = {720 rpm, 46, 0.35, 46 m, 46, 0.2, 42, 1}.
- wobble [42] = {0.6, 0.58, 3.5, 0.33, 2.6, 0.17, 0.38}.
- system [21] = {Assault, RETICLE_UI_ASSAULT, FULLAUTO, 1, 1, …}.
- sound [13] = "ar00".
- AM_30102 = 30 rounds, 210 carried, `BL_Rf556x45mm`.
- ATK_30102 = {600 lethal, 500 stamina, 40 impact, …}.

`WeaponTables` keeps every keyed row (`PartRows`). Stage 5c must also keep the pool tables as index lists; today they
read as 0 keyed rows.

## Sounds

Fire sounds are Wwise events named `sfx_w_<e|p>_<root>[_m][_sup]_(active|nonact)`:

- `e` is an enemy (NPC) gun, `p` the player's;
- root comes from `receiverParamSetsSound` ("ar01", "hg00");
- `_m` is the rifle family's main shot;
- `_sup` is suppressed.

Verified in `/Assets/tpp/sound/asset/common_bank_01.sbp` (with `TPP_SOUNDS_EVENTS`):

- `sfx_w_e_ar01_m_active` and `sfx_w_p_ar01_m_active` resolve and decode;
- the suppressed form is `sfx_w_e_ar01_sup_active` (no `_m`);
- a gun is suppressed when the fourth column of its muzzle option's row is 1 (`WeaponTables.IsSuppressed`; 132 guns, built-in
  suppressors included; muzzle brakes have 0). Of their 16 roots, `sr06` has no suppressed shot (it plays the plain one) and
  `hg12` no shot at all;
- handguns have no `_m` (`sfx_w_e_hg00_active`);
- `_nonact` exists for some roots (ar00, sm01, hg00), probably the distant or off-screen version.

The local debug list `Assets/dictionary/local/tpp_wwnames.txt` only names miscellaneous `sfx_w_*` events (c4,
grenade, gun_drop_rifle, gun_drop_handgun, light switch). The fire names above are built from the pattern and found by
their hash (`WwiseBank.Fnv1Lower`) through `TppSoundLoader` / `MgsvEffects.PostSounds`. Reloads, bolt and slide sounds
are events in the weapon motion clips (`MotionEvents`). That is unchecked for weapons.

## Effects

Each `.parts` hangs EffectDescriptions on its connection points. Counted over the 326 weapons the mount builds:

| Effect | `.vfx` | Point | Weapons |
| --- | --- | --- | --- |
| MuzzleFlash | `fx_tpp_mzf00_s0` | muzzle_flash | 281 |
| EjectionSmoke | `fx_tpp_mzfejp01_s0FG` | eject | 172 |
| FlashLight | `fx_tpp_gunlgt02_s5MG` | flash_point | 85 |
| MuzzleFlash, suppressed | `fx_tpp_mzfasr00sup_s0FG` | muzzle_flash | 65 |
| MuzzleFlashUnderBarrel | `fx_tpp_mzf00_s0` | muzzle_flash_ub | 16 |
| BackFire, TailSmoke | `fx_tpp_mzfbkfmsl02_s0MG`, `fx_tpp_rpgsmklin01lop_s0FG` | back_blast | missiles |
| MuzzleFlashSup | `fx_tpp_mzfasr00sup_s0FG` | muzzle_flash_2nd | 12 |

The rest are single cases:

- handgun flashes `fx_tpp_mzfhag_s0FG`;
- water pistol `fx_tpp_mzfhagwtr01_s0`;
- sniper back-blasts `fx_tpp_mzfsnr02_s0` at bf_a..e;
- rocket `Active` explosions `fx_tpp_wepexprpg01_s2LG`;
- barrel heat.

`variation` names (e.g. "mzfasr02_M") pick an emitter set. `Code/Effects/MgsvEffects.cs` already plays
`fx_tpp_mzf00_s0` (RifleFlash) through the effect runtime. Stage 5b can play each weapon's own flash at its muzzle
point, from the list `WeaponGeometry.Effects` gives.

## Animations

- **Weapon clips:** 63 `.mtar` (146 clips) under `/Assets/tpp/motion/mtar/equip/chimera/{assemble,receiver}/`, all
  decoded offline (`MOTION_FILTER=equip/chimera`). They move the gun's own bones (slide, bolt, magazine, hammer) and
  have no `.frig`. `EquipMotionData.lua` and `EquipMotionDataForChimera.lua` map weapons to them. Their `motions`
  tables also hold procedural moves on firing, e.g. SKL_001_SLIDE Z −0.033 m and back over 0.1 s.
  - The units of a gun clip are its parts' bones by StrCode32 of their names (SKL_001_SLIDE), each a turn and an offset
    from rest in the part's space (bones carry positions only). The clip names are hashes no known path gives; a gun
    clip plays alongside Snake's clip of the same frame count (hg00 105, ar01 180, mg01 280, sr02's bolt-worked shot 82).
  - `EquipMotionDataForChimera.lua` (`ReloadEquipMotionData2`): lists `motions` ({bone, AXIS_<X|Y|Z>_<TRANS|ROT>,
    MOVE_ROUND|MOVE_ONEWAY, delay, seconds, amount}), `poses` ({bone, axis, amount}) and `mtars`, and `assignments` per
    receiver id: {receiver, shot ×2, last shot ×2, ready pose ×2, empty pose ×2, archive, two flags}, 1-based, 0 none.
    Read as: a shot runs each move from rest to the amount (and back for ROUND); the last shot's slide stays back (ONEWAY);
    hg00 holds its hammer cocked (−62°) when ready and its slide back (−0.033 m) when empty.
  - `EquipMotionData.lua` (`ReloadEquipMotionData`, `MotionDataTable`): the ready-assembled weapons' archives by equip id
    (the `assemble/<family>_asm.mtar`).
  - The gun clips don't move the magazine: Snake's left hand does. Snake's reload clips (`pl_rcvr_<family>.mtar`) carry
    motion event `ec0ddeb1` (category `c8f4fcb6`; no known string hashes to either) at two frames, sections not always in
    order: ar01 20 and 61 of 180, ar00 28/63, hg00 11/45, sm01 30/65, mg01 100/140, sr02 15/45, ms02 55/91 (a shotgun's
    shell pieces once each). The first is the hand closing on the magazine; the second is the hand at the pouch (the
    hand is ~20 in from the gun there), and the fresh magazine goes in ~25 frames later where the hand comes back to
    the gun (ar01 ~92). Others near them, unread: `d354cb09` between the two, `5f00e5d5` and `6a1c432c` with int
    parameters, `ffe0d53a` and `76f3ad2b` at the charging-handle pull.
  - A ready-assembled model draws its magazine in mesh group `…41b84e943dfc` (low 48 bits of the name's StrCode64; the
    name isn't known): ar01_main1_aw0, mg01_main0_aw1, sm01_main0_aw0, sr02_main2_aw0, hg08_main0_aw0. A customised gun's
    magazine is its own part (WeaponSlot.Magazine, on the receiver's `ammo` point).
- **Unnamed player clips:** `pl_rcvr_hg06.mtar` names only `snaphg06_s_fre`; its 8 other clips have the very hashes
  of 8 in `pl_rcvr_hg02.mtar`, so their names carry no family (no `snap<family>...` guess hashes to them). By their
  events and joins they are two reloads (start with event `107b3aaa` at frame 0, an 18-frame round with `76f3ad2b`,
  an end; hashes fc52593dc2b4789d, fc52d7357da28339, fc51a0b94a4774a5 and fc53bc8b215a51c9, fc52fd8e71c377d1,
  fc51c4db14b3bc1a) and two 40-frame holds, each set in a stance of its own, neither the aim's: the first holds the
  gun as the aim does (left hand within 3 in), with the body moved about 13 in.
- **Ammunition belts:** no machine gun's `.parts` names one. Every machine gun (27 weapons; nothing else) has
  CNP_BANDOLIER_AMMO on the box (its −Y up, its +X forward) and CNP_BANDOLIER_BODY at the feed tray (unturned: −Y
  across to the right). `/Assets/tpp/weapon/bul/Scenes/bu11_main0_def.fmdl` (col_common_tpp.fpk) is a 12-round belt on
  a chain of 12 bones 13.7 mm apart along −X (Fox), rounds along +Z: laid from one point to the other along their −Y it
  runs up out of the box and across the receiver. `bu11_bltl0_def.fmdl` is one link (the `CASING_BeltLink` a shot
  ejects); `bu11_main1_def` one round.
- **Characters:** firing, reloading and aiming poses are in the people's own motion archives (soldier `sne`/`snp`
  sets). The soldiers' aim poses are baked as `aim_idle` today.
- **No viewmodel animations:** TPP and GZ are third-person games and have no first-person arms or viewmodel clips. A
  first-person view in s&box must use the world model, or the sandbox's own viewmodel rig with the game's model in
  its hand.

## How s&box does weapons

- **`BaseCombatWeapon`** (: `BaseInventoryItem` : Component). Holds the ammo, clip and timing (`UsesAmmo`,
  `ClipMaxSize`, `PrimaryDelay`, `PrimaryAutomatic`, `ReloadTime`). Also:
  - `Ballistics` (`BallisticConfig`: damage, pellets, range, spread base, growth and recovery);
  - `HoldType` (WeaponHolds: pistol, smg, rifle, shotgun, shoulder, …) and `HoldBone`;
  - `ViewModelPrefab` and `WorldModelPrefab`;
  - `GetMuzzleTransform`, `OnShootEffects`, `ShootBullet(s)`;
  - `Npc` usage (ranges, bursts, spread scale), so NPCs can use it.
- **`BaseWeaponModel`.** Carries the `MuzzleGameObject` and `ShellEjectGameObject` (from model attachments),
  `MuzzleEffect`, `EjectBrass` and `TracerEffect`.
- **Holders.** `IHolder` = {GameObject, Renderer, `CalculateAimRay(weapon)`}. PlayerController and `BaseNpc` implement
  it (`BaseNpc.AimTarget`, `CalculateAimPoint`). `BaseCombatNpc.ArmWith(prefab)` arms an NPC.
- **Ammo.** `BaseAmmoResource` {Title, Icon, MaxReserve} as `ammo/<name>.ammo` GameResources.
- **Spawn menu.** It lists mounted prefabs tagged `weapon`, with Title and PreviewModel metadata.
- **Models.** `ModelBuilder.AddAttachment(name, position, rotation, parentBone)` adds a bone (it calls `AddBone`), even
  with a null parent. A prop model with any bone spawns as a ragdoll (`Prop` gives it a skinned renderer and
  `ModelPhysics`), and a collision hull on no bone is then lost: the 5a models had no collision until the attachments
  went. So weapon points stay out of the model (`WeaponLoader.InfoOf`); `ModelRenderer.GetAttachmentObject(name)` is
  not used.

How Facepunch's mounts expose weapons (approach only): a prefab loader per weapon, tagged `weapon`, with their own
`BaseCombatWeapon` subclass. They have separate view and world model prefabs, take the muzzle from a model attachment,
and take stats from the game's data or else constants. Overgrowth's weapons are plain physics props tagged `weapon`. The
user's Fallout 3 mount does the same: `FalloutGun : BaseCombatWeapon`, `WeaponPrefab` and `AmmoLoader`.

## Step plan

### 5a: weapon models

Built 2026-12-21, offline-checked.

- `WeaponTables`, `WeaponCatalog`, `WeaponAssembly`, `LangFile` and `WeaponLoader` / `WeaponModels` build every
  weapon as one static model, on the Props page under `weapons/<group>/<name>`:
  - TPP: 85 ready-assembled guns from the equip table, plus 241 R&D weapons from parts, one per distinct look, named
    as the game names them;
  - GZ: its 10 assembled guns, named by file.
- Each has:
  - the parts at their points, in their default finish;
  - rails shown for its sights and lights;
  - collision;
  - a point per connection point (`muzzle`, `muzzle_flash`, `eject`, `left_hand`, `flash_point`, `grip`, …), kept
    by the mount, not as model attachments (see "Models" above);
  - customised weapons only: 12 paint material groups spread over the 120 paints (`camo cNN` patterns,
    `scol cNN` solid colours).
- `WeaponLoader.InfoOf(model)` keeps each built weapon's points and effects for 5b and 5c.
- Probe: `WEAPONS=1` (`WEAPONS_LIST`, `WEAPONS_SHOW`, `WEAPONS_RENDER` + `WEAPONS_OUT`, `WEAPONS_PAINT`,
  `WEAPONS_HIDDEN`, `WEAPONS_PHYSICS`).

### 5b: soldiers hold their real gun (built 2026-12-21)

- Each soldier's weapon is picked from its equip id. Today the soldier table and kind set it; the generic soldiers'
  `EQP_WP_East_ar_010` and similar map to `weapons/assault_rifles/svg_76_ar01_main1_aw0`.
- The gun is drawn on SKL_023_RHAND at CNP_RIGHT_HAND, as a child ModelRenderer.
- `Muzzle()` in `MgsvSoldier.Combat.cs` reads the gun's `muzzle` point (`WeaponLoader.InfoOf`) through the gun's
  renderer transform.
- The weapon's own MuzzleFlash and EjectionSmoke effects are played by RPC.
- Fire sounds are `sfx_w_e_<root>[_m|_sup]_active`, with the root from the receiver's sound row.
- Keep the placeholder hitscan; damage from the ATK row comes later.
- As built: the kit per side and role is TppEnemy.lua's normal tier (East/West/Skull/DD, rifle, MG, sniper), in
  `SoldierArms`; shotgun, SMG and missile roles aren't picked, as the bodies don't name them. The gun is placed on the
  hand bone each frame (`OnPreRender`) rather than parented to a bone object. The flash and gunshot travel in one
  host RPC per round (`GunFired`). The gun drops as a loose prop when the soldier is destroyed with no health left.
- Files: the soldier files (tell the parent session). The Survive session's effect and Wwise code is only called, not
  changed.

### 5c: player weapons (built 2026-12-21)

As built: `GunStats` (Code/Formats) reads the numbers, `GunPrefab` registers a prefab per gun with stats (and an ammo
resource per bullet), `MgsvGun : BaseCombatWeapon` adds the model in hand and view, the flash and the player's fire
event to the engine's networked shots. Column findings beyond the table above:

- receiverParamSetsSystem column 2 is the trigger; 89 guns are TRIGGER_COCKING (bolt and pump), 5 burst.
- bullet column 9 is the round's kind: BULLET_TYPE_SPREAD (shotguns, 46 guns), BULLET_TYPE_SHELL (launchers, missiles).
- Grenade launchers have no magazine row; they get one round in the tube and eight carried.
- DamageParameterTables column 4 is a dart's sleep (750 on the tranquiliser pistol, whose life and stamina are 0);
  blasts have other values there. 123 guns take no life.
- The tables have no pellet count (8 used) and no reload length (a length per kind).
- Player fire events exist as `sfx_w_p_<root>_m_active` for rifles, MGs, SMGs, shotguns, snipers and launchers, and
  `sfx_w_p_<root>_active` for handguns and missiles.

First person (built 2026-12-21): the game has one first-person-only clip (`snapar00_0_s_gl00_0_rld_fps`); its first
person shows the player's full-body clips with the camera at the eyes. Findings:

- Per gun family an archive `/Assets/tpp/motion/mtar/player2/Receiver/pl_rcvr_<family>.mtar` (ar00-ar03, gl00/02/03/04,
  hg00-hg11, mg01-03, ms00-03, sg01-04, sm00-02, sr00-05, a few `_v0n` variants), all named by the mtar dictionary.
  The family is the receiver model's code (`hg00` of `hg00_main0_def`).
- `fre` is fire: `_s_fre` one shot (35 frames for rifles), `_s_fre1`/`_s_fre2` a shot and a shot that works the bolt
  or pump, `_s_fre_max` full auto, `_s_fre_rld` the reload (180 frames for rifles), `_s_fre_emp_rld` from empty,
  `_rld_st`/`_lp`/`_ed` or `_rld_1`..`_4` a reload a round at a time. `_c_` crouched, `_q_` and `_p_` other stances.
- Every shot and reload starts in the same aim pose. Some families borrow: ar03 and sr00 shoot with ar00's clip, sr03
  and sg04 with ar01's, hg10 with hg00's, ms01's archive holds ms04's clips.
- In that pose a rifle's grip is 2.5-5 in ahead of the eyes, 3 in right and 7.5 in below; a handgun's 16 in ahead.
- `player2_resident.mtar` (1285 clips) holds the stances, walks and aim sweeps (`snapasr_s_fre_pose_25`: 25 frames,
  pitch by yaw).
- Probes: `MOTION_LIST`, `MOTION_AIM`; `WEAPONS_ARMS=<family>|1` (with `WEAPONS_ARMS_OUT`, `WEAPONS_ARMS_FRAME`).

The plan as written:


- An `MgsvGun : BaseCombatWeapon` prefab per weapon, tagged `weapon`, with the world model from 5a and no viewmodel
  rig of its own: the sandbox's hands, or third person.
- Stats from EquipParameters:
  - rate from rpm;
  - clip and reserve from the magazine;
  - reload from the base row;
  - spread from wobbling;
  - range and falloff from the bullet;
  - damage from ATK.
- Ammo GameResources per bullet type.
- `sfx_w_p_*` sounds, muzzle and eject effects, tracers from the bullet trail list.
- GZ borrows TPP stats by receiver family.
- Needs `WeaponTables` to keep the pool tables as lists.

### Not covered

- Throwables, placed explosives, heavy weapons and shields beyond their models.
- The weapon motion clips (slide and bolt moves).
- Paint names.
- Survive's weapons, which come in stage S5.
