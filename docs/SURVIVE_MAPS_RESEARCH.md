# Metal Gear Survive's maps: research (2026-12-23)

What Survive's levels are, against The Phantom Pain's (docs/STAGE4_MAPS_RESEARCH.md has the formats themselves). Read offline
with this mount's own readers; nothing here has been seen in s&box unless it says so.

Marks: **[C]** confirmed in the files, **[L]** likely, **[?]** open.

## In short

- Survive's land **is** The Phantom Pain's land: the same 64 x 64 squares of 128 m with the same numbers (the first is 101, the
  edge is at -4096 m), the same package layout and the same file formats. The open-world readers needed no change but the
  folders. **[C]**
- It has only the squares one plays on in detail. All the rest of the 8 km is there as the coarse ground, the pictures from
  above and the models for afar. **[C]**
- `ssav` and `spfc` are not lands of their own: they are two cut-outs of Africa, 9 x 9 squares each, for co-op. **[C]**

## The locations

| Location | Entry | Squares with fine ground | Bases | Used by (`/Assets/ssd/script/list/SsdMissionList.lua`) |
|---|---|---|---|---|
| `afgh` | Dite (Afghanistan) | 1368, x 117-154, z 129-164 | field, village, base, dungeon2; quarters south, east | story s10020-s10060, free f30010 and f31010, flags k400xx-k402xx, co-op c2001x and c2010x-c2013x, staging c21005 and c21010 |
| `mafr` | Dite (Africa) | 884, x 123-158, z 111-154 | diamond, lab, factory; quarters north, northEast, west | story s10040, free f30020 and f31020, flags k401xx-k403xx, co-op c20210-c20230, staging c21020 |
| `ssav` | Dite (Savannah) | 81, x 136-144, z 127-135 | savannah; quarter north | co-op c20710, c20720, c20725, c20730, staging c21025 |
| `spfc` | Dite (Airport) | 81, x 135-143, z 138-146 | pfCamp; quarter south | co-op c20610, c20620, c20630, staging c21019 |
| `ombs` | `ombs` (built) | | | the prologue s10010's cutscenes: the Mother Base of Ground Zeroes' end; all in one common package, 66 of its 152 models without collision; `warp_mb` (0.9, -49.5, -4.2) is only where the player waits, under the sea |

All **[C]**. `sbri` and `afgh2` are named in scripts but aren't in the archives. `aftr` (`afgh/aftr.fpk`) is another list of
blocks for Afghanistan that holds only `afgh_base2`. The savannah's village is the abandoned one of The Phantom Pain's Africa and
the airport the one the PF holds there: **[L]**, by their place and looks. The titles are this mount's.

## Where the files are **[C]**

- Packages: `/Assets/ssd/pack/location/<loc>/` and `/Assets/ssd/pack/environ/stagelow/<loc>/` (`/Assets/tpp/...` in TPP).
- Inside them the files are named `/Assets/ssd/level/location/<loc>/...`, **but Africa's (`mafr`) kept `/Assets/tpp/level/...`**,
  and its grids of ground sounds `/Assets/tpp/sound/ambient/mafr/`. The two cut-outs have no such grid.
- Fine ground (`.htre`): in `small_lod0` for `afgh` and `mafr`, in `pack_small` for the cut-outs.
- The list of blocks (`.fstb`), coarse ground (`.tre2`, 256 x 256 at 32 m for the full 8 km), things (`.fox2`), roads, collision
  (`.geoms`), grass (`.lba`), effects (`.vfxlb`) and lights read as they are.

### The package kinds that looked new

The Phantom Pain has all of them too; the code already coped.

| Folder | What it holds |
|---|---|
| `extraSmall` | one square's walls and paths for the game's people (`<loc>_path_<x>_<z>`): nothing to see **[C]** |
| `luxury` | more things for single squares near bases; `afgh_luxury_block_list.lua` ties them to a `large` or `extraLarge` block **[C]** |
| `extraLarge` | the quarters: things of a whole side of the map (north, west...) **[C]** |
| `small_lod1`, `large_lod1` | 4 x 4 squares, or a base, as one model for afar **[C]** |

`afgh_ruins`, `afgh_remnants`, `afgh_dungeon1` and `mafr_banana` have packages but aren't in the lists of blocks; not shown. The
models for afar of `afgh_ruins` and of the airport as seen from the savannah name textures that aren't in the archives: left out.

## What differs in how it is shown

- **Beyond the fine squares** the game never lets one go (its Dust kills). Here one can fly there, so a tile is made for each
  such square from the coarse ground and bent over 16 samples to meet the fine one beside it (`SurviveMaps.TileFrom`; the probe
  finds no step anywhere along the edges: 0 of 756 places at the airport, 0 of 3,192 in Africa). It looks as the picture from above.
  Swamps there would lie on the coarse ground as whole sheets and are left out.
- **The common package places things**, which The Phantom Pain's maps in this mount don't build either (there: 37 cliffs and
  mountains in Afghanistan, 19 trees and mountains in Africa): the base camp's machines (AI, pump, workbenches; Afghanistan about -450, 2240,
  Africa 2870, -906) and the mountains round the land. Built for Survive: mountains always, the rest with its square.
  `aip1_main0_def` stands on the same spot as `aip0` and is its later state: left out **[L]**.
- **Blue crystals** (`ssda_crys002_*`) on walls, rocks and the ground are real, not a fault: there are several hundred by the village of the savannah.
- `gim_null_treasure`, `gim_null_wormhole` name no model: places for the scripts' chests and wormholes.
- Six kinds of model in Afghanistan and four in Africa are named by levels but aren't in the archives.

## Light and dust

- The sun, sky and haze are picked by hand (`SurviveMaps.Land`): a dusty day. The game's own are in its `.atsh` and weather
  tables, not read for the open worlds of either game. **[?]**
- **The Dust** is described by where it is *not*. `<loc>_common_effect.fox2` holds `FogWallControllerData` (6 in Afghanistan, 4
  elsewhere), each with a `fogWallPath`, a line of nodes that closes on itself, and `fogFadeStartDistance` (20 to 30 m): inside
  the line is clear, the rest of the land lies in the Dust, which thins out over those metres inwards. One goes round the base
  camp (`..._MB`), the others are pockets named "kirinashi" (Japanese for no fog) and `NoFogArea`. **[C]** by the lines, names and sheets.
- `SsdPutMistWallData` (15, 14, 10, 10): sheets of one model (`ssda_fogs007`, not marked visible) with the settings of a renderer of
  their own. 95 in Afghanistan, three in four within 8 m of a line. Picture `fx_fogwall_1k_rgb01`: three clouds, a colour each.
  `textureParam*` read as drift and repeats, `edgeFadeRate` as from/to across and down, `camFadeParam` x and y as metres of fading in before the
  camera, `generalParam` x and y as metres of going far off, `depthBlend` as metres before what is behind **[L]**; `lightParam`,
  `generalParam2` and `fogWallEntryEffect*` aren't used **[?]**.
- `ssav` and `spfc` carry Africa's lines, none of which are on their own land: co-op is played in the Dust, or its script clears it **[?]**.
- Also placed effects: `fx_ssd_smkwalfar04_m9` (walls of mist far off: 52, 35, 20) and `fx_ssd_smkfotgnd*` (fog on the ground), played as any.
- How thick the Dust is, its colour and how much of the sun is left are picked by hand. **[?]**

## People and creatures

- No soldiers, vehicles or animals of The Phantom Pain's free missions: Survive's are in its own missions.
- **Who is about** is in the package of the mission of being free (`f30010` Afghanistan, `f30020` Africa): `block_mission/spot/...`,
  `large/...` and `dungeon/..._enemy.fox2`, a `GameObjectLocator` each with place, facing and `typeName`: SsdZombie, -Bom, -Dash, -Shell,
  -Armor, -Event, SsdInsect1 (Siren camera), 2 (spider), 3 (Mimic). 355 and 252, all where there is fine ground. **[C]**
- Bosses and the "event" wanderers of the dungeons are packages of their own that `SsdCreatureList.lua` loads by how far the story is:
  SsdBoss3 (Gluttony) in the field and at the diamond mine, SsdBoss1 (Aerial) in the village and at the mine. **[C]** They are all taken at once.
- The Lord of Dust (SsdKaiju, four locators at 0,0,0) is set on a rail of `afgh_common_kaiju.frl` (below) by `kaijuRailList` of
  `f30010_enemy.lua`: 9 places to set out from, one drawn by chance when the story hasn't chosen. **[C]** Africa has none.
- Which of the common wanderer's outfits one wears isn't said; the mount picks by name, always the same. The levels (`IsMissionLevel`) aren't used.
- Co-op lands: 16 wanderers each from `c20710` and `c20610`; their waves come from `SpawnPoint_*` (`TppCombatLocatorData`), not used.
- Also not used: quests (about 500 more locators, by quest), the base's waves and routes (`rt_zmb_...`).

### Animals

- `<loc>_animal.lua` (in `<loc>_script.fpkd`): `animalAreaSetting` lists areas (afgh 01, 04, 05, 06; mafr 01 to 04), each with its kinds and the
  packages of its places (`anml_<loc>_NN_00.fpkd`); `animalInstancePackList` a package for each kind (`npc_gameobject_*.fpkd`). **[C]**
- The places are `GameObjectLocator`s as in The Phantom Pain, but their sets have no `GameObject`: the model is in the kind's package
  (`partsFile`; a "TppRat" is a rat, a rabbit or one of two hedgehogs, by area). The herds' packages name none, so those go by typeName. **[C]**
- Afghanistan's first area has a second list for early in the story (one herd of three sheep more, and puddles): not used. Storks have three
  plumages (`stk0_c00` to `c02`), of which only the default is worn. Co-op lands have no animals.

### Wormholes

- `<loc>_wormhole.lua`: `wormholePointTable`, 99 and 59 places, each with `radius` 45 (three 25), `probability` 0.8, `randomCount` 3, `randomOffset` 5 and
  the scrap to draw from, a list for each of four areas. Co-op's are in `ssav_savannah_script_c01.lua` and `spfc_pfCamp_script_c01.lua`
  (`wormholePointResourceTableList`): 15 each, `probability` 1, `randomCount` 5. **[C]**
- A place is the n-th of the list (`.lba`) that the named data set gives for `gim_null_wormhole.parts`; 6 to 23 m over the ground. **[C]**
- Read as: opens by that chance as one comes within the radius, drops so many pieces within so many metres **[L]**. `reset`, `halfSize` (always
  false, 0) aren't used. When one opens again isn't said **[?]**.
- `<loc>_wormholeQuest.lua`: 19 and 11 places 8 to 10 m up with kinds and counts of wanderers, by how far the story is (1 to 10 at once; the mount draws
  one of those lists), used by quests only under `crewCarry`: while one carries a rescued crew member. **[C]**
- No file that can be read says which model a `COL_*` name is (`.param` files are encrypted): `MapWormholes.Models` is picked by hand. **[?]**
- The hole's effect is `fx_ssd_itmwrm11_m1`: the only wormhole that the lands' common effect lists (`<loc>_common_effect.fox2`) name **[C]**; that it is the one
  for these places is read from that and from its looks (red, flat, 20 m wide, streaks under it) **[L]**. 120 frames, of which 40 to 80 repeat (header properties 7, 8; 9 = 2).
- Wanderers' fall: `0xfc507ec1409a2bb2` and `0xfc538ad6a1beb2f7` (30 frames, looping), landing `0xfc5082a8bb9c8090` and `0xfc537543219230c6` (109 frames, each from
  its loop's first pose), found by posing them **[L]**.

## Sound

- The banks are version 118. `WwiseNodes` reads them since 2026-12-23: 33,956 of 33,998 nodes end exactly where their children or
  the object do, all 193 fadings are sensible. The layout is in docs/SURVIVE_AUDIO.md. **[C]**
- The level's own sounds are read as The Phantom Pain's: the situation's wind, areas, sources (metal groaning in the wreckage, `sfx_m_ssd_met_big`).
- **What differs:** the eight kinds of ground of the grids name no sounds. `TppAmbientSoundSource`s without a place in
  `<loc>_common_sound_se.fox2` do, by `ambientIndex`: valley, desert, desert_high, fog, fog_vile, forest... **[C]** Their mixer is
  silent at `ambient_volume` 1 and loud at 0, the other way round from the rest: taken as how far one has left them. **[L]**
- The two cut-outs have no grid: they sound as kind 0 (`env_mafr_ssd_fog_lab`) everywhere. **[?]**
- `env_mafr_pfca_ct` and `env_mafr_pfca_wh` (the airport's rooms) are named but aren't in any bank.

## Checking

`GAME=survive MAP=<id> tools/verify.sh` with `dite_afghanistan`, `dite_africa`, `dite_savannah`, `dite_airport`;
`FMDL_OUT=<dir> MAP_VIEW="x,z,metres a pixel[,tilt[,turn]];..."` also draws the land with its textures (`tools/verify/OpenWorldView.cs`).

## Rails (.frl, .frld)

The Lord of Dust's ways (`afgh_common_kaiju`, five of them, `RailFile`). "RAIL", u16 version (2), u16 count, 8 bytes; then 48 bytes a rail: least and
greatest corner (4 floats each), offsets of the points and of two tables, u16 points, u16 entries of the tables. A point is 32 bytes: x, y, z, metres along,
then its tangent and that one's length: a Hermite curve. The tables look like footfalls (about four every 9 m) and aren't read. The `.frld` has a StrCode32 of
each name ("rail_kaiju_area01_0000") after 8 bytes.

- They are 1749 to 2018 m long, lie 0.2-0.3 m above the ground over half of the way (at most 7.6 m, over dips), and each begins where another ends.
- The last point of two of them is wrong in the file: a tangent of 446 m and a distance far over the 30 m to it. Read straight on instead.
- `kaijuRailList` gives nine places, by how far the story is, on four of the rails.
