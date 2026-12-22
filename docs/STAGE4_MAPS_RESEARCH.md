# Stage 4, maps: research (2026-12-22)

How Ground Zeroes stores Camp Omega and how an s&box mount can show it. Six research passes (placements, terrain,
collision, lighting, fixtures and people, the s&box side), each then checked by a second pass that wrote its own readers
and tried to prove the first one wrong. Nothing in here has been seen in s&box unless it says so.

Marks: **[C]** confirmed by the second pass, **[L]** likely, **[?]** open.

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
- 735 decals (184 `DecalArray`) aren't drawn yet: a box from 0 to scale.y along +Y, projected along -Y, on listed targets only.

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
- **[?]** Absolute brightness. The game adapts its exposure and has further sky scales whose working isn't known, so ambient
  and sky may be off by several times. The mount uses one exposure picked by hand.
- Sea: `TppOcean` at 1.5 m.

## Fixtures, people, plants (for the next rounds) **[C]** unless marked

- `.lba`: lists of positions (97 barricades, 177 agaves). Read by the count in the header: the tail is left from older saves.
- `.obr`: 16,755 grass tufts, bushes and stones. Their size formula is **[L]**.
- `.frt`: soldiers' routes, 14,226 nodes and 20,132 events in 8 files. **Corrected:** event times are ticks of 59.94 a
  second, rounded down. Which soldier takes which route is in the missions' Lua for three missions; elsewhere match by a
  node close to where he stands.
- Mission packages repeat a few fixtures of the common map in the same place (searchlights): draw one of them.

## The s&box side

- `context.Add( ResourceType.Scene, "maps/<id>", loader )` with a `SceneLoader<T>` puts a map on the menu's list by its `Title`.
  The engine runs `BuildScene` once, writes the scene down and loads that. Models and collision made in code come back by
  name while the loader holds them; materials and textures don't, so a component makes the sky when the scene starts.
- Opaque things: one `AggregateRenderer` per material, up to 512 copies each, one draw call a copy inside one indirect
  draw. See-through things: an object each.
- The engine's own terrain blends two materials a sample and takes no textures from a mount: the ground is ordinary meshes
  with a shader of its own.
- Collision tags (Sandbox): "playerclip" stops people and props, and shots leave it out; "noclip" the reverse; "nonav" keeps
  navigation off.
- `NetworkMode.Never`: each player builds the level from their own game.
- **[?]** Load time, frame rate and how long the navigation mesh takes: not measured.

## Sources

Layouts: kapuragu/FoxEngineTemplates (MIT) for `.geom` and `.grxla`; the terrain layout was worked out from the files. Flag names:
FoxKit (MIT). s&box behaviour: the public engine source (MIT). Facepunch's sbox-mounts has no licence at its root: read, not copied.
