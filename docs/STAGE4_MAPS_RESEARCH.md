# Stage 4, maps: research (2026-12-22)

How Ground Zeroes stores Camp Omega and how an s&box mount can show it. Six research passes (placements, terrain,
collision, lighting, fixtures and people, the s&box side), each then checked by a second pass that wrote its own readers
and tried to prove the first one wrong. Nothing in here has been seen in s&box unless it says so.

Marks: **[C]** confirmed by the second pass, **[L]** likely, **[?]** open. Metal Gear Survive's levels: `SURVIVE_MAPS_RESEARCH.md`.

## Scope (the user's answers, 2026-12-22)

- **Order:** all of Ground Zeroes first: Camp Omega, its day and night versions, the other location (`ombs`, the short
  Mother Base scene). Only then The Phantom Pain.
- **Contents**, after ground and standing things: doors, lamps and other fixtures; soldiers; vehicles and gun
  emplacements; ambient sound and effects.
- **Soldiers can be switched off** with a console command that decides whether they spawn on the map.
- Soldiers walk the game's own routes, with this mount's behaviour once alerted.
- Camp Omega loads whole. Loading by blocks waits for the open world.

## Where a level is

Location `gntn`: `/Assets/tpp/pack/location/gntn/gntn.fpkd` and `pack_common/gntn_common.fpk(d)`. The `.fpkd` holds the
DataSets (`.fox2`) that place things, the `.fpk` the models, collision, terrain and lights. Missions add their own
packages (`/Assets/tpp/pack/mission/extra/e20010` to `e20070`, `pack_mission/base`). `ombs` is
`/Assets/tpp/pack/location/ombs/`.

Axes: Fox is right-handed, metres, Y up, +X east, -Z north. s&box (x, y, z) = Fox (z, x, y) × 39.3701; a quaternion
turns the same way, (z, x, y, w), and so does a scale. That is a rotation, so nothing is mirrored and no triangle flips. **[C]**

## Placed models **[C]**

- `StaticModel`: `modelFile`, `geomFile`, a `TransformEntity` (scale, then rotation, then translation), and sometimes a
  `parent` whose transform goes on top (7 in Camp Omega).
- `StaticModelArray`: one model, many 4×4 matrices, already in world space, in the memory order of
  `System.Numerics.Matrix4x4`. With a `parentLocator` (9 arrays, only in `ombs`) that locator's transform goes on top.
- `TppBreakableStreetLampModel` and `TppSkeletalModel` (tents, tarps): a `.parts` file whose `ModelDescription` names the model.
- `flags` bit 0 clear: hidden until a script shows it (one vent cover here, 737 in `ombs`). The game's own Lua confirms it.
- Camp Omega: 7,595 things of 341 models, 1.66 million triangles at full detail. Scale is often uneven; none is mirrored.
- Lamps keep "on", "off" and "break" meshes, all marked visible. The loader has to choose. The second pass found this.
- 735 decals (184 `DecalArray`) (`MapDecals`): a box from 0 to scale.y along +Y, projected along -Y, on listed targets only.

Checked by fence ends meeting (median 2 to 3 cm; metres if the matrix is read the other way) and by 94% of loose props
standing within 15 cm of what is under them.

## Ground **[C]**

- 25 tiles of 128 m (`.htre`, FoxData version 3): 64 × 64 heights as floats in metres, 2 m apart, four weights a sample, and
  four material ids per 32 × 32 cluster. Everything is stored in 32 × 32 blocks. `TerrainBlock.pos` is a tile's centre.
- A tile has no last row or column: it is the neighbour's first. Outside the tiles only the coarse map has it, up to
  11.7 m off, so the rim needs a skirt.
- The coarse map (`.tre2`) covers 2 × 1 km at 32 m a sample; its samples equal the tiles'.
- `TerrainRender` lists 16 materials (9 used) and says a texture repeats every 4 m. The textures are
  `cm_gntn_tr_<name>_{bsm,nrm,srm}.ftex`, complete at 1024 px; the packed atlas lacks its largest level.
- The same reader takes The Phantom Pain's 8,305 tiles (versions 3 and 4).

**[?]** Texture direction and the repeat's origin can't be told from files alone.

## Collision **[C]**

- Every model has a `.geom` in its own space. Shapes carry tags: a light mesh stops people (bit 2, 256,000 triangles over the
  level) and an exact one, borrowing the `.fmdl`'s vertices, stops bullets (bit 6, 1.26 million). No model shape has both.
- Triangles repeat their first corner in place of a fourth; counter-clockwise from outside.
- Shapes name a surface by a hash of "MTR_IRON_A" and the like; all 34 names were found.
- 1,152 further files hold the level's invisible walls, in world space.
- **Refuted:** that a trace mesh (`AddTraceMesh`) would stop bullets. Outside the editor the engine's traces only hit physics
  shapes. So shots hit the light mesh here, and the exact one only on things with no other (signs, lamps).

## Light, sky, sea

- `gntn_common_light.fox2.steam.grxla`: 62 point and 291 spot lights **[C]**. Two more are entities of their own; the first
  pass called them cutscene lights and was wrong. Six in the file are switched off (flag bit 0).
- 149 of 154 lamps burn only at night.
- The sun's place comes from latitude, date and hour and matches the game's own sunrise to under a degree **[C]**.
- Sky pictures: `/Assets/tpp/effect/gr_pic/gr_gntn_cb_cldgnt{01,02,11,21}_cbm.ftex`. The cubes the settings name
  (`cm_gntn_cb_*`) are pictures taken inside the camp, for reflections. Cube 21 (18:00) has a wrong -X face as shipped.
- Lights at night: full angles in the file, half angles in s&box; direction is the rotation's -Y. A light list sits at the
  DataSet's path under `/tpp/release/` with `.steam.grxla` added. 346 are used: not the six switched off, two for a cutscene, one tiny.
- **[?]** Absolute brightness; for lamps, whether a lumen spreads over the whole sphere or the cone (up to 4 times). The game adapts its exposure and has further sky scales whose working isn't known, so ambient
  and sky may be off by several times. The mount uses an exposure picked by hand for each hour.
- The missions' hours: e20010 midnight in rain, e20020 14:00, e20030 18:00, e20040 05:31, e20050 07:10, e20060 and e20070 midnight
  under cloud. Sun and sky come from each one's light tables; at 05:31 the sun gives nothing.
- A mission can put a searchlight exactly where the camp has one, to shine differently (e20060, twice): the mission's stays.
- `ombs` (mission e20015) is 1,657 visible things on hexagonal platforms, the sea at -24 m, no ground, no sun or sky light. 737
  things and some effects are hidden: later states of the main platform that the cutscene swaps in. Its lamps are about 8 times
  as strong as Camp Omega's and its exposure 8 times as low (2^-5). 78 of its 123 `.geom` files are empty; five of those are of
  an older version (0x0BF9AC94), which has never been seen holding anything.
- Lists of routes: of those a mission has, the one that puts most soldiers within 15 m of a route is taken to be the first.
  In e20050 no single list does (its first has 5 routes for 38 soldiers), so two are used together, and 6 only stand.
- Sea: `TppOcean` at 1.5 m.

## What can be broken (2026-12-22)

Everything breakable is a fixture of its own in `gntn_common_gimmick.fox2` and `gntn_common_gimmick_ld.fox2` most with a `life` and a
damage set, all with a `.parts` file naming its broken look and effect. The towers, guns and boxes are not among the static
models; the map places them as fixtures (built 2026-12-22, except those listed as not placed below). Marked [L]: what a damage set lets through is read from its name,
as its rules are in the game's code. Nothing else in the level has a life or a broken look tied to it: walls, tents and fences don't break.

| Thing | On the map | Life | Breaks from | Breaks into |
| --- | --- | --- | --- | --- |
| Wooden guard tower (`gntn_wtct001`) | 5 | 3000 | explosions only [L] | 41 loose pieces (`.fdes`/`.des`: density, friction, bounce), a stump and debris model, an effect; the fall itself does blast damage (`ATK_GuardTower`) |
| Lamps | 134 of 154 | none given | any hit [L] | "MESH_break" and a spark effect; its lights go out (`relatedLights`). The tall floodlights (`gntn_lght002*`, 13), `gntn_lght007*` (5) and two more have no broken look |
| Alarm lamps | 3 | none given | any hit [L] | effect |
| Searchlight (`gntn_srlg001`) | 12: 5 on the wooden towers, 7 on iron ones | 300 | any hit [L] | "MESH_break", the lamps' effect |
| Hydrant tank (`gntn_hydr001`) | 6 | 15000 | any hit [L] | explosion (`WP_HydrantTank`), a broken mesh and collision |
| Forklift | 3 | 200 | any hit [L] | explosion, smoke, a broken mesh |
| Wooden boxes, two sizes | 66 | 200 | explosions and vehicles [L] | rubble model and an effect |
| Anti-aircraft gun | 4 | 2400 | any hit [L] | explosion, smoke, broken collision |
| Barricades, agaves | 97, 177 | none given | barricades explosions and vehicles, agaves any hit (their first flag, a guess) | an effect; agaves a broken model |
| Oil drums | 38, from the missions' packages | 200 | not vehicles [L] | explosion (`WP_Drum`) |

What the build found (each checked by the probe, `MAP=1 GAME=gz`):

- A damage set decides over the type's name: the towers' lets only explosions through. The boxes have no set, only the name.
- `.fdes`: each piece names a mesh group of the whole model and its place; the stump stays and isn't among them. The file is
  found by the model's path, or by that path's MD5 in hex.
- Each wooden tower carries exactly one searchlight, 237 in up, and nothing else.
- The searchlights start switched off (`isSwichOnStart` false): the soldiers run them.
- A lamp owns up to 5 of the level's lights; 21 lights are shared by several lamps. The switch's 28 lamps have 39 lights.
- Oil drums differ by mission: the day map takes `e20020`'s, the night map `e20010`'s.
- Blasts are only names (`ATK_GuardTower`, `WP_HydrantTank`, `WP_Drum`): their strength is taken as a grenade's, their
  reach (6, 9, 5 m) is a guess.
- Ground Zeroes' own `.vfx` have another layout (0 of 447 read); The Phantom Pain has every effect these name.
- Not placed yet: the six cable boxes.

Doors and soldiers (`MAP=1 GAME=gz`):

- 40 doors on both maps: 39 swing, one (the big gate) slides by its own length towards -Y. 23 are locked. All have room to
  open; the check notes the cage doors that have it on one side only. The mount swings a door away from whoever opens it, or the other way if that side is blocked.
- The gate's switch is tied to it by name only: the door's id with "Switch" after it.
- A mission's soldiers are in `<mission>_area01_enemy.fox2`, but its route sets are in another file of the same package.
- Soldiers get the nearest pairs of place and route first. That puts all 40 on a route on both maps. Routes that lead off
  to somewhere else (`Leaves` in `MapRouting`) count as further away, as the scripts keep those for later.
- A route that goes there and back lists the way back itself, so it is walked round and round from last to first.
- Sounds: Ground Zeroes' banks read as they are with the mount's reader (version 88; 37 packages, 2,809 events; those
  decoded so far are PCM or ADPCM). A door's `soundType` picks its events: `sfx_m_{wood,met,jail,fence}_door_{open,close}_{start,end}`, each also
  with `_weak` after open or close (unused here: probably for opening it gently). The Phantom Pain has them too, without `_weak`.
  The big gate has `sfx_m_gntn_gate_{start,end}`, and `gate_up_` and `gate_down_` versions of those. Neither the program nor
  the data spell these names out. They were found by undoing the event ids' hash from both ends of likely pairs.
- The gate: `start` plays a clunk, a motor that loops (0.15 s in, fading in over 1 s) and a bell of 2.1 s again and again
  (0.3 s in); `end` a clunk, the motor fading out over 0.4 s, and the bell left to finish the ring it is in. It takes 5 s.
- s&box muffles a sound by the solids between it and the listener, up to three, then to nothing. The open gate's middle has
  at least that many on the road's side, so sounds of doors come from the doorway.
- s&box indexes a mount when something of it is first asked for (the spawn menu's games page asks for all), not at start.
  A mount that needs another's files has to ask for it: `Directory.Get( ident ).PrepareAsync()`, done at once inside `Mount`.
- Clips post sounds too, in Ground Zeroes within the clip itself: the player's lock picking posts `sfx_m_key_picking` and
  `sfx_m_key_unlock`, pushing a switch `sfx_m_light_switch`.
- For ambient sound later, in `env_gntn_common`: `sfx_m_gntn_` light, boiler, tent, flag, drain, water_tank, tree, windsock,
  power_box, calm_sea, alert_siren and more, most of them loops. Probe `MAP_EVENTS=file` tells which names in a list exist.

Cones (69), signs (22) and cable boxes (6) have a life but no broken look: they are knocked about as loose objects.

**The generator doesn't break.** It is a machine with a switch (`gntn_mchn001_swtc001`, `gntn_center_SwitchLight`) that
turns 28 lamps off and on. The iron towers (`gntn_wtct003`) are plain scenery. Ground Zeroes does carry scripts for a
breakable generator, but nothing in this level uses them; generators that break belong to The Phantom Pain's outposts [L].

## Fixtures, people, plants (for the next rounds) **[C]** unless marked

- `.lba`: lists of positions (97 barricades, 177 agaves). Read by the count in the header: the tail is left from older saves.
  Header: u32 count, u32 flags (1 a scale each, 2 a name each), 8 bytes; a place: 3 floats and 4 bytes, quaternion, with flag 1 scale (16 bytes), one after the other.
- `.obr`: 16,755 grass tufts, bushes and stones. Their size formula is **[L]**.
- `.frt`: soldiers' routes, 14,226 nodes and 20,132 events in 8 files. **Corrected:** event times are ticks of 59.94 a
  second, rounded down. Which soldier takes which route is in the missions' Lua for three missions; elsewhere match by a
  node close to where he stands.
- Mission packages repeat a few fixtures of the common map in the same place (searchlights): draw one of them.

Vehicles, guns and searchlights (each checked by the probe):

- The vehicles are in the mission's `*_vehicle_locator_gntn.fox2` (`TppVehicleLocatorParameter`), many of them switched off: 6 are on
  by day, 4 by night. `vehicleType` 2 is the jeep, 3 the truck, 5 the STOUT with a machine gun (**[L]**, by the model named beside it).
- A searchlight turns on two bones: its fork (yaw, up to 60 degrees either way) and its head (pitch, up to 45). Its
  parameters give how far and wide the beam gives someone away, measured from some metres behind the lamp. The beam you
  see is a plane 80 by 20 m running forward from the lamp, turned about its length to face the camera.
- A soldier works one by an event on his route (hash `0x6e1ad487`). What he shines it on is another route, whose points he
  sweeps, each with its time. One names a route that isn't in the file. Five soldiers do so at midnight, none by day.
- Seated at the anti-aircraft gun: the clip `*nad_s_sit_idl` in both games. For a searchlight no clip was found.

## Background sound **[C]** unless marked

- **Where:** `gntn_common_sound_se.fox2` in the common package and `{mission}_sound_se.fox2` in the mission's area package.
  `TppSoundWorld`: `situationEvent` always plays (the whole level's wind and rain); `ambientParameter` lists up to 8 kinds of
  ground, each an event and a value. `SoundAreaGroup`: a priority, an event, two values, and members with box shapes (full
  sizes in the scale). `SoundSource`: an event, shapes (points or boxes), `playRange`. Empty events are played by the game's code (sirens).
- **`.adm`**: "ADML", s16 cell (8 m), s16 across, down (129), s16 x, z of the first (-512), s16 0, then a u16 a cell, rows along x:
  bits 0-2 a kind, 3-5 another, 6-9 how much of the other of 15 (**[I]**: the blend is smoother over the map that way round).
- **What drives it:** the game parameter `in_out`, 0 deep inside to 25 outdoors. The ground's sounds always play and are muffled by the
  area's value (`objectRtpcValue`); the area's own event gets `ambientRtpcValue`. Others: `rain_volume` 0-100, `wind_volume`,
  `height` (the player's, metres), `wind_direction`, `ambient_volume` (1). Five are known by hash only (`AmbientValues`).
- **Wwise bank version 88**, all little-endian. A sound: u32 plugin, u32 stream type, u32 wem, 12 bytes (4 when the stream type is 1), u8; plugins ending in 2 make the
  sound themselves (0x650002 a pause, 0x770002 wind), their settings being object type 19 with the wem's number. Then the common part:
  u8, u8 effects (then u8 + 7 each), u32 bus, u32 parent, 2 bytes; a list of properties (u8 count, ids, 32-bit values: 0 dB, 2 cents,
  3 low-pass, 7 loops with 0 for ever); a list of ranges (ids, then pairs); u8 positioned: u8, u8 3D, else u8; 3D: u32 kind, u32 attenuation,
  u8, then kind 0: 10 bytes, u32 n x 16, u32 n x 16, other kinds u8; 3 bytes, u8 (then 16); 13 bytes; u32 state groups (u32, u8, u16 n x 8);
  u16 curves (u32 parameter, u32 what it sets, u32 id, u8 scaling, u16 n x (f32, f32, u32 shape)); u32. Scaling 2 means gain = 1 + value.
  A random or sequence container goes on: u16 rounds, 4 bytes, f32 ms between and its range, u16, u8 how (3 after the end, 5 from the start),
  u8, u8 sequence, 3 bytes, u8 continuous, u8, children. Attenuation (type 14): u8 cone (then 20 bytes), 5 x s8 which curve (first: volume),
  u8 curves (u8 scaling, u16 n, points). `WwiseNodes` reads all this.

## Effects and rain **[C]** unless marked

- `FxLocatorData` in `gntn_common_effect.fox2` (103) and `{mission}_effect.fox2` (232 by night) place looping effects. Those in
  `/rain/` belong to the rain, those in `/flare/` to the lamps **[I]**.
- `TppWeatherRainData` names the falling rain and the spray, `TppFloorRainSplashData` the splash. The rain effect has six layers of
  100 streaks: `FxCameraFollowVectorNode` gives the box's place before the camera, `Unnamed_6120291d1c21` half its size (each streak comes
  back at the other side), then speed (40-50 m/s down) and size. Its texture is a map of slopes, not a picture: the game bends the
  background by it; here the slope is how clear the streak is. `WindParameter` has the wind (8.2, 0, 5.7 m/s).
- `TppRainFilter` wets the finished picture: roughness times 0.48 where above 0.2, floors by a picture of splashes repeating every
  1.5 m, walls at a quarter, gone between 140 and 170 m. `TppRainFilterInterrupt` keeps it off 62 flat places under roofs (a
  matrix and a mask each). Here the surface shader does it, and the level's collision seen from above says what is dry.
- `TppWeatherThunder` is with the night's sky (`gntn_nightRain_sky.fox2`, in the mission's package): probability 0.5, a light of
  300,000 lumens for 0.3 to 0.6 s, and three effects by strength (from 1, 0.5 and 0.3), which hold nothing but a sound each. The
  strongest one's event has no actions, so it is silent; the other goes on for ever, one recording at random pitches. How often
  the probability is rolled isn't known. Four traps have `ThunderLightning` with a power of 5, not used.
- `TppWaterDropsOnCameraLens` is not used. Traps switch the rain filter under tarps; here a look upwards does.

## The Phantom Pain's levels **[C]** unless marked

Worked out on the Cyprus hospital (`/Assets/tpp/level/location/cypr`, packages in `/Assets/tpp/pack/location/cypr`).

- **`.geom`** version 0x0C013644: Ground Zeroes' layout and tags. Big models put their blocks inside a grid node (name hash
  0x10AF9A0C, flags 0): its data starts with the grid's header, whose u32 at +0x1C leads to the ordinary list of 32-byte blocks.
- **Ground materials:** `TerrainRender` names one sheet each for colour, normal and SRM, 4096 across, 4 x 4 squares; a square's number is the
  material's. The materials are in another file and are linked by name (`file|name`).
- **Links** may read `DATA_IDENTIFIER|id|name`: `DataIdentifier` with that id has the real ones in `links`.
- **Files beside a DataSet**: roads `<set>_fox2_win.ftdp`; lamps `<set>_fox2_grxla_win.grxla`, entries PL03 and SL03 (laid out as PL02 and SL02,
  bit 0 of the flags: on). The DataSet's own `SpotLight`s are the same lamps again.
- **Gimmicks:** `TppSharedGimmickData` and `TppPermanentGimmickData`: a `.parts`, an `.lba` of places and at times a model. Those ending
  in `_rbbl` and `_tnnl` or with `_de` are the attack's wreckage.
- **`.vfxlb`**: "VFXLB", 1; u16 records, u16 groups; u32 offsets of both from byte 10. A record: u64 effect path, u32 flags (0x100 no scale,
  0x200 no turn, 0x10 and 0x20 4 more bytes each), u32 0, scale, quaternion, place. A group: 28 bytes, u32 name, u16 count, u16 record numbers.
- **Walls:** `GeoxGeomSetLoader.geomSetFile`.
- **Sky:** no cube maps; the game works it out. Pictures it uses: a cloud map, a moon, and strips of far mountains for Afghanistan and Africa.
- **Sounds:** rooms and corridors are four-channel Vorbis read from their own files.
- **Mother Base** (`mtbs`) is put together from pieces, each a level of its own around zero:
  - `block_layout/mtbs_layout<NNNNN>.fox2` lists them (`MotherBaseConstructData`): type (0 the middle platform, 1 a group's special platform, 2 a common one,
    3 pylon, 4 bridge, 5 long bridge), group (0 Command, 1 Combat, 2 R&D, 3 Support, 4 Medical, 5 Intel, 6 Base Development, 7 quarantine),
    platform 0 to 3, four departments with their turns (255 none), transform. `constructConnectionList`: u64 = piece, side, piece, side, 16 bits each.
    The last digit of the number is the arrangement of the long bridges. 00500 is the Animal Conservation Platform (free mission 30150, whose package has the signs and animals);
    its middle is `mtbs_unique_0080`, its others `mtbs_uq08_plnt<1-3>`. The Quarantine Platform is group 7 of the ordinary layouts, alone, its piece numbered 255.
  - Packages: `pack_unique/mtbs_unique_00<group>0`, `mtbs_uq_plnt<1-3>`, `mtbs_uq_plnt_brdg`; `pack_cp/mtbs_plnt<p>_cp0<0-7>_<on|off>`, a
    platform's eight sides, on where a bridge joins; `pack_division/mtbs_division_<type x 10>`, a department's quarter.
  - The quarters' middles in a platform's x and z: (12.5, 12.5), (12.5, -12.5), (-12.5, -12.5), (-12.5, 12.5); own turn first, then the platform's. Checked
    against the lamps, which `pack_area/mtbs_area_ly003_cl0<group>` gives in world places with the guns and other gimmicks.
  - Far models: `environ/superlow/mtbs`, named by `mtbs_common.fox2` and `mtbs_common_clbrdg.fox2` by type, and by the layout for the departments.
  - The sea is `TppOcean.baseHeight`, -23 m.
- **Quarantine Facility:** a location of its own (`mbqf`, 50), all of it in `mbqf_common` around zero.
- **Permanent gimmicks** say what they are in `flags1`: 0 searchlight, 1 container, 3 breakable, 4 anti-aircraft gun, 5 mortar, 6 machine gun, 7 door, 8 watchtower,
  9 toilet, 13 moved by a clip, 14 bridge, 15 water tower, 16 radio. A door's `attribute`: guessed 0x40 locked, low four bits its sound (0 fence, 3 wood).
- **`FxLocatorGroup`** with a `groupInstanceName` waits for a script.
- **Links by handle:** a decal's material and targets may name an asset file; the link's handle leads to the copy in the same DataSet.
- **`.lba`** flags: 1 a scale after each place's quaternion, 2 names.

### The open worlds (`OpenWorld`) **[C]** unless marked

`afgh` and `mafr`: 64 x 64 squares of 128 m, numbered 101 to 164 along x and z; square i begins at (i - 101) x 128 - 4096 m. The game keeps 5 x 5 round the player.

- **What is in a square:** `pack_common/<loc>_common.fpkd` has `<loc>_common_packages.fstb`: at 24 two tables (bases, quarters); an entry's squares are at +24, their
  count at +28, its package's name at +40. A square's own package is `pack_small/<x>/<loc>_<x>_<z>.fpkd`.
- **Fine ground:** `/Assets/tpp/pack/environ/stagelow/<loc>/small_lod0/<n>/<loc>_slod0_<n>_<m>.fpk(d)`, n and m even, holds squares n+1, n+2 by m+1, m+2: the
  `.htre` tiles (64 x 64 samples, 2 m), the roads, and for some a model for afar. `small_lod1` has 4 x 4 squares, `large_lod1/<base>` a base from afar.
- **Coarse ground** (`.tre2`): 256 x 256 samples every 32 m, the same heights as every 16th fine one.
- **Pictures from above:** `worldTextureTilePathes`, 8 x 8 of 1024 m, 2048 across, row by row. Colours match the ground materials', so the near ground fades into them;
  the game does between 230 and 256 m (`materialLodNearOffset`, `FarOffset`).
- **Plants:** `ObjectBrushBlock` names an `.obrb`, laid out as an `.obr`, with the block's number (row x 64 + column) in each item; the kinds are the common
  package's `ObjectBrush0000`. 2.0 million of grass and bushes in Afghanistan, 2.1 in Africa, at most 6,400 on a square; trees and rocks beside them, some on cliffs.
- **Numbers:** Afghanistan 1,024 pairs of squares, 15 bases, 4 quarters with nothing to see; 75,000 things, 5,300 fixtures, 151 doors, 2,000 decals, 1,460 roads.
  Africa 10 bases, 5 quarters; 59,800 things, 4,200 fixtures. All lists of all blocks read in 2 s on eight threads.
- **Soldiers:** the free missions `f30010` (Afghanistan) and `f30020` (Africa). `<mission>_enemy.lua` has `soldierDefine` (place to names); `<loc>_routeSets.lua` in
  `<loc>_script.fpkd` the routes by place (`priority`, `sneak_day` groups). Scripts in these packages are stored obfuscated (`FpkFile.ReadScript`). `.frt` version 3
  has no origin: all after the counts sits 24 bytes earlier, points are three floats. `quest_cp` and the crews of patrols (`_lrrp`) are left out.
- **Which soldiers:** `subTypeOfCpTable` in the loose `/Assets/tpp/script/lib/TppEnemy.lua`: SOVIET_A, SOVIET_B, PF_A, PF_B, PF_C to places. **[?]** That the letter is
  the one ending the models' names.
- **Vehicles:** `veh_lv_*` and `veh_trc_*` locators in `<mission>_item.fox2`.
- **Animals:** `<loc>_animal.lua` lists a package for each area under `/Assets/tpp/pack/mission2/animal/`; the one ending "_00" is the ordinary one, the others belong to
  a story. In its `.fox2` a GameObject has a kind's `partsFile`, GameObjectLocators with the same `typeName` and `groupId` where some live, with `count` and `radius` (birds
  also `height`, `perchPoints`, `grounds`, all in world space). Its `.frt` has day and night routes (`rt_anml_goat_00`, `_n00`; unused here). `f30010_animal.fox2` has five
  pairs of ravens 40 to 139 m up; Africa's are at zero, for a script to move by a table not found. The Conservation Platform's are in `f30150_animal.fox2`.
- **Sound:** every square has an `.adm` of its own (17 x 17, 8 m) in `/Assets/tpp/sound/ambient/<loc>/`; sources and areas are in the blocks' `*_sound_se.fox2`.
  Wwise parameters: 0x8cf37f5c ambient_volume, 0x3379a74d wind_direction, 0xb4be8609 a clock without a known name (birds at 1, insects from 2.5, crickets at 0 and 4).
  Afghanistan's wind is silent below a strength of about 20.
- **Effect lists** (`.vfxlb`): group flag 0x10 is a named group (hash, then members at +32), which scripts switch; others have members at +28 and those play. Entry
  flag 0x20 adds 4 bytes, 0x40 28 bytes after the position (unread).
- **Water:** `TppPrimRiverModel` links StaticModels (`staticModels`) that are hidden (`flags` 4) because it draws them itself, fading them in over `depthBlendLength`
  metres (0.08 to 0.8). Most have ordinary opaque materials, some `tpp_3dfw_PrimRiverModel` with an alpha. Other puddle models are placed as ordinary things.
  **[?]** Flow and ripples: not found.

## The s&box side

- `context.Add( ResourceType.Scene, "maps/<id>", loader )` with a `SceneLoader<T>` puts a map on the menu's list by its `Title`.
  The engine runs `BuildScene` once, writes the scene down and loads that. Models and collision made in code come back by
  name while the loader holds them; materials and textures don't, so a component makes the sky when the scene starts.
- Opaque things: one `AggregateRenderer` per material, up to 512 copies each, one draw call a copy inside one indirect
  draw. See-through things: an object each.
- The engine's own terrain blends two materials a sample and takes no textures from a mount: the ground is ordinary meshes
  with a shader of its own.
- Every player builds the level from their own game, so nothing in it is networked. A client's shot names what it hit by
  object id, which the engine draws at random; fixtures get theirs from the map and their place in the list, by reading
  the new object back from its saved form with `__guid` set (the only public way).
- Collision tags (Sandbox): "playerclip" stops people and props, and shots leave it out; "noclip" the reverse; "nonav" keeps
  navigation off.
- `NetworkMode.Never`: each player builds the level from their own game.
- `GameObject.Clone( path )` only finds a prefab that is loaded already and gives null, without a word, for one that isn't;
  `PrefabFile.Load( path )` builds a mounted one. No soldier came out until one had been spawned from the menu.
- s&box's own `Vector3` has no namespace, so it wins over a `using System.Numerics;` at the top of a file. `FoxDataSet` had
  it there: in the mount every vector in a DataSet was stored as s&box's type, and readers asking for the other got their
  fallback (zero) without an error. The offline check has no s&box types and never saw it. `tools/verify.sh` now refuses such
  a file. The same fix gives vehicles their real centre of mass and body boxes (`VehicleCatalog`).
- **[?]** Load time, frame rate and how long the navigation mesh takes: not measured.

## Sources

Layouts: kapuragu/FoxEngineTemplates (MIT) for `.geom` and `.grxla`; the terrain layout was worked out from the files. Flag names:
FoxKit (MIT). s&box behaviour: the public engine source (MIT). Facepunch's sbox-mounts has no licence at its root: read, not copied.
