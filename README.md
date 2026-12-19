# Fox Engine mount for s&box

Mounts Metal Gear Solid V and Metal Gear Survive from the installed Steam games, reading their own archives. Private project: the game data
stays in the game folders; nothing extracted from it is committed or published.

## Status

✅ supported · ⚠️ partial · ❌ not supported · ➖ not applicable · ❔ unverified

Only what has been checked in s&box counts as supported; offline checks alone are noted as ❔.

| Game | Ident | Maps | NPCs | Weapons | Vehicles | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Metal Gear Solid V: The Phantom Pain](https://store.steampowered.com/app/287700) | `mgsvtpp` | ❌ | ⚠️ | ❌ | ❌ | ✅ | ✅ | ❌ | ⚠️ |
| [Metal Gear Solid V: Ground Zeroes](https://store.steampowered.com/app/311340) | `mgsvgz` | ❌ | ⚠️ | ❌ | ❌ | ✅ | ✅ | ❌ | ⚠️ |
| [Metal Gear Survive](https://store.steampowered.com/app/543900) | `mgsurvive` | ❌ | ❌ | ❌ | ❌ | ❔ | ❌ | ❌ | ❔ |

Metal Gear Survive (stage S0, 2026-12-19, not yet seen in s&box; see "Survive S0: how to test" and
`docs/SURVIVE_RESEARCH.md`): the third mount reads Survive's own archives (SQAR version 2), names 72.4% of its files with
the existing dictionaries (the rest are mostly textures, which models find by hash anyway) and registers its models
and textures the way the other two do, so its props should already appear. Its own people, creatures and animation
sets (stages S2, S3) aren't catalogued yet; the few Phantom Pain characters that ship in Survive are.

Models and Materials are static props (stage 1), checked in s&box on 2026-12-17 for both games. Materials are partial:
"layer" materials on the second UV set (579 TPP and 107 GZ surfaces: rocks, cliffs, buildings, D-Dog's coat) are drawn
since 2026-12-17 but not yet seen in s&box. Of the 21 TPP models whose colour stayed the white placeholder after their
default variation, the avatar, its hair, the chopper's photo wall and the prologue photo (a stand-in: the game renders
that one at run time) are now dressed from the game's own data (`TableDressing`, since 2026-12-17, not yet seen in
s&box); Mother Base light panels, mirror cracks and a glass board are white by design; five never draw their white
slots; Volgin's fire pillar effect stays white (its look comes from an effect file the mount doesn't read). Layered
materials on the first UV set and default form variations (animal coats, weapon paint, horse gear) were checked in
s&box on 2026-12-17.
On the Props page, people still also appear as the separate pieces the game stores (a body without its head, hair or
chosen outfit parts).

Assembled people and animals (stage 2): 396 TPP and 21 GZ characters, each one model on one merged skeleton with a
ragdoll, standing on their origin (feet at Z = 0) so player-model swaps fit. Checked in s&box on 2026-12-17: spawned
from the NPCs page as ragdolls and used as swapped player models.

Animation (stage 3a, checked in s&box on 2026-12-19 for both games: characters stand playing their idle and turn into
ragdolls on damage, so Anims is ✅; NPCs is ⚠️ because there is no behaviour yet): each character's model carries a few of the
game's own looping clips, decoded from its motion archives and baked in: "idle", "walk", "run", "crouch_idle",
"aim_idle" (soldiers), "fly" (none baked yet). 382 of 396 TPP and 19 of 21 GZ characters get them; rats, birds and the
whale don't (their archives aren't mapped to bones yet). NPC entries now spawn the character standing and playing its
idle; the first hit turns it into its ragdoll. There is no behaviour yet: it doesn't walk, turn or react.

Outfit body groups and material groups (offline only so far, see "Body groups: how to test"): a character's outfit
choices are switchable in s&box. Body groups (66 TPP characters): soldier equipment (headgear: cap or helmet,
night-vision goggles, gas mask, throat cover, chest rig, armour) and the clothes looks that swap meshes ("look 1",
"look 2", ...), each with choice 0 the plain outfit the character is built in. Material groups: the hands'
skin tone on 149 soldiers and staff ("skin 0" lightest to "skin 4" darkest, "skin 5" a greyish tone, z00), built to
match the face (light faces skin 1, East Asian skin 2, dark skin 4; before, every face got the lightest hands); and
for animals and others dressed by their own variation (22 TPP characters), the variation's texture-only siblings ("coat
ber0_c00" / "coat ber0_c01" for the bear, Snake's and Quiet's alternative finishes). The default outfit is unchanged: every
character's skeleton, drawn triangles, ground offset, collision and ragdoll match the previous build exactly.

What the features above are built on:

| Format | What it is | TPP | GZ | Notes |
| --- | --- | --- | --- | --- |
| `.dat` (SQAR) | Archive | ✅ | ➖ | 15 archives, 129,672 files, all named. SnakeBite installs read the vanilla backups. Survive: 7 version 2 archives, 84,241 files, 72.4% named; every entry matches GzsTool's own listing (`QARXML`). |
| `.g0s` | Archive | ➖ | ✅ | 2 archives, 16,222 files, 99.7% named. `data_00.g0s` is a video. |
| `.fpk` / `.fpkd` | Package | ❔ | ❔ | Every package in both games parses offline (33,620 packages, 210,256 files inside). |
| Path dictionaries | File names | ✅ | ✅ | `Assets/dictionary`, compiled into the mount at build time (`tools/embed/dictionaries.py`). |
| `.fmdl` | Model | ✅ | ✅ | Static props from the meshes the game draws by default (LOD0). All 6,886 TPP and 754 GZ models convert offline with no errors; not yet seen in s&box. |
| `.ftex` / `.ftexs` | Texture | ✅ | ✅ | Every texture converts offline (TPP 26,414 including 4,152 found only in `.pftxs`; GZ 4,047); every texture a prop uses is found. Not yet loaded in s&box. |
| `.pftxs` | Texture bundle | ❔ | ❔ | Read for the TPP textures the archives lack (the bundle next to the model's package). GZ's hold nothing new. |
| `.parts`, `.fox2` (DataSet) | Character parts, map data | ❔ | ❔ | Every copy parses offline (TPP 3,892 `.parts` and 75,967 `.fox2`, GZ 337 and 516), with no layout mismatches. The character list reads the `.parts` under `/chara/`: main model, cover models (a prisoner's head), rig. GZ scrambles its strings; the index's paths name all but 75. |
| `.fv2` | Form variation (outfit) | ❔ | ➖ | On assembled people: mesh groups shown and hidden, textures swapped, and models attached (heads, hair, armour on bones; glasses and berets at connection points). Looks (clothes, skin, eyes) take their first option; soldier equipment (cap, helmet, night-vision goggles, gas mask, armour, throat cover) is off unless the recipe asks, the chest rig on, so each soldier wears one outfit. GZ needs none for its people. |
| Soldier tables (`.lua`) | Faces and outfits for generic people | ❔ | ➖ | `Soldier2FaceAndBodyData.lua` and the id tables, run by a small sandboxed Lua reader (data only): 300 outfits and 510 faces give 277 dressed people, faces spread across them from each kind's own pool (region, sex; unique faces never reused). GZ has no tables. |
| `.frig` | Animation rig | ❔ | ❔ | All 9 TPP rigs and GZ's one parse offline. Its units (orientation, local orientation, transform, two-bone and arm IK, animal legs) turn a clip's curves into bone rotations and positions for each character's own skeleton. Sahelanthropus-only unit types are not supported. |
| `.frdv` | Helper bones (twist, cloth) | ❌ | ❌ | Not read: helper bones keep their rest relative to their parent while animating. |
| `.fcnp` | Connection points | ❔ | ❔ | Every file parses offline (TPP 820, GZ 75). Models a .parts or variation hangs at a point (Miller's sunglasses, a beret, D-Dog's knife) are placed rigidly on the point's bone: 8 TPP and 2 GZ characters. |
| `.ph` | Game ragdoll physics | ❌ | ❌ | Not read: ragdolls are fitted to the skin instead. |
| `.mtar` | Motion archive | ❔ | ❔ | Every archive parses offline (TPP 390, GZ 13), both layouts: compact (TPP people and four-legged animals) and one FoxData clip each (GZ, TPP birds and faces). Clips are found by the hashed path of their `.gani`. |
| `.gani` | Animation clip | ❔ | ❔ | Every clip's curves decode offline (TPP 8,074, GZ 3,904): 12-, 13- and 15-bit quaternions, 16- and 32-bit vectors, and their delta forms. Played at 60 fps (the files don't store a rate; walk and run pace fit 60). Root travel is removed so loops play in place. Motion points, events and face shader tracks are skipped. |
| `.fox2`, `.lba`, `.htre`, `.tre2` | Map data | ❌ | ❌ | Stage 4 |
| `.veh` / `.vdp` | Vehicle setup | ❌ | ❌ | Stage 6 |
| `.sbp` / `.wem` / `.bnk` | Sound | ❌ | ❌ | Not planned yet |

In s&box a mount is indexed the first time something uses it: expand the game under **Games** on the spawn menu's
Props page, or pick it on the menu's maps page. The log (`logs/sbox.log`) then shows `MGSV TPP mount: …` /
`MGSV GZ mount: …` / `MG Survive mount: …` with file counts and timing.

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
`Assets/tpp/chara` (the separate character pieces, as static meshes in their bind pose; the assembled people are under
`characters/`, see stage 2).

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
    Layers and masks on the second UV set ("_NrmUV_", "_NrmLyMskUV_", "_MaskUV_" techniques) read it through
    `F_SECONDARY_UV`; the mesh streams it only for those surfaces.
  - **Form variations:** the game dresses many models at runtime (animal coats, weapon paint, horse gear). The TPP mount
    reads every `.fv2` and applies each model's default variation (its `default/` file, else the closest name in the
    mirrored `fova` folder; 438 models). GZ needs none.
  - **Eyes** (`fox_3ddf_eye`, since 2026-12-19, not yet seen in s&box): the iris ("Base_Tex2_SRGB", including the
    face's eye-colour choice) is drawn over the eyeball's dark placeholder disc at 1.7× (pupils lined up), masked by
    the cornea's height map ("LensHeight_Tex_LIN"); eyes are never metal (their specular map's blue channel, about
    0.87 everywhere, made them draw near black before). The sclera keeps its stored colour (a light beige); the
    eye's reflection map, lens parallax and material parameters are not used.
  - Not used yet: detail normals, dirt and blood, and the game's material-parameter tables. Missing textures fall back
    to white / flat / mid-rough. Textures are loaded at most 2048 px across.
- **Collision and weight:** one convex hull of the solid surface for props up to 100 in long; bigger ones get surface
  slabs (as in the Fallout 3 mount) so doorways and truck beds stay open. Bullets hit the exact surface. Weight is the
  hull's volume times a density guessed from the name (hollow props 150 kg/m³, wood 250, metal containers and drums
  300, stone and sandbags 2200), between 0.5 and 2000 kg.
- **Hidden from the spawn menu:** shadow casters and collision helpers (`/shadow/`, `/collision/`, `_shdw`, `_coll`:
  10 in TPP, 1 in GZ) and GZ's one model whose path is unknown. They are still loadable by path. 7 TPP and 5 GZ listed
  models have nothing drawn by default (e.g. debris pieces only shown when something breaks) and load empty.

## Stage 2: how to test

Install with `tools/install.sh`, restart s&box and start a Sandbox game. Each person or animal is in the spawn menu twice:

- **NPCs page**, under **Games**, the game's name: one entry per character, by title. It spawns the character standing
  in its bind pose (arms out), and it falls as a ragdoll. This is the main thing to test.
- **Props page**, under the game, folder `characters/<group>` (`soldiers`, `prisoners`, `mother_base_staff`,
  `civilians`, `main_characters`, `player_outfits`, `animals`, `other_people`): the same character, by its id, as one
  rigid prop in its bind pose (a single hull, so it stands, tips over or slides as a whole).

The NPCs page lists 396 TPP and 21 GZ entries. Titles name the folder code's character, and a `?` marks a name that is
a guess. Entries from `.parts` files end with the file's name, e.g. "Quiet (qui0_main0_def_v00)".

| # | Game | NPCs page title | Props page path (under the game) | What it is |
| --- | --- | --- | --- | --- |
| 1 | The Phantom Pain | Snake (the player) (sna0_main0_def) | `characters/player_outfits/sna0_main0_def` | Body plus Snake's face (with eye patch and hair) and bionic arm, joined from three models |
| 2 | The Phantom Pain | Kazuhira Miller (kaz0_main0_def_v00) | `characters/main_characters/kaz0_main0_def_v00` | One model with its own head; beret, long coat |
| 3 | The Phantom Pain | Quiet (qui0_main0_def_v00) | `characters/main_characters/qui0_main0_def_v00` | Body plus an empty harness cover model; hair on a ponytail |
| 4 | The Phantom Pain | Soviet soldier (A), rifleman 00, male | `characters/soldiers/svs0_rfl_v00_a` | Body dressed by its outfit variation (helmet, gas mask, webbing) plus a table face (head `cm_m0_head0_v017`) |
| 5 | The Phantom Pain | Mother Base staff (Diamond Dogs, combat) 00, male | `characters/mother_base_staff/dds5_main0_v00` | Body plus a table face; tiger-stripe fatigues |
| 6 | The Phantom Pain | Prisoner (Afghanistan) 00, male | `characters/prisoners/prs2_main0_v00` | Barefoot prisoner plus a table face |
| 7 | Ground Zeroes | US soldier (Ground Zeroes)? (uss0_main0_def_v00) | `characters/soldiers/uss0_main0_def_v00` | One model: poncho, cap, own head |

What to look at:

- **Head:** attached at the neck, the right size, facing forward, no gap or floating face. For 1, 4, 5 and 6 the head
  is a separate model joined by bone names.
- **Hair and headgear:** hair present (Snake, Quiet, Miller), the soldier's helmet and gas mask sit on the head.
- **Outfit pieces:** nothing doubled (two sets of webbing, a cap inside a helmet), nothing missing (Snake's left
  forearm is the red bionic arm).
- **Textures:** skin, faces and clothes textured, not white or checkerboard. Snake's eye patch and the soldier's
  gas mask lenses are drawn.
- **Ragdoll (NPCs page):** falls naturally, no explosion or jitter; arms, legs and head stay attached, bend at the joints
  without folding through the body. Push it with the physics gun.
- **Prop (Props page):** stands upright on its feet, about 72 in tall.
- **Animals:** try a bear, horse or dog under `characters/animals`: whole coat, ragdoll legs.

## Polish: how to test

Fixes since stage 2 was confirmed; checked in s&box on 2026-12-18 (one outfit per soldier, child heads, face variety,
glasses, the avatar). Install, restart s&box, and spawn these from the
NPCs page:

| # | Game | NPCs page title | What to look for |
| --- | --- | --- | --- |
| 1 | The Phantom Pain | Soviet soldier (B), machine gunner 00, male | One outfit: bare head, no cap inside a helmet, no goggles, gas mask or armour vest stacked on; ammo belts across the chest. The same goes for any Soviet or PF soldier. |
| 2 | The Phantom Pain | Child soldier 00, male | A child's own head under the cap, in proportion to the body (about 1.44 m tall), with no adult face or beard poking through. |
| 3 | The Phantom Pain | Soviet soldier (A), rifleman 00, male, then rifleman 01 | Two different faces (before, every soldier of a kind shared one), each sitting on the neck at the right size. |
| 4 | The Phantom Pain | Kazuhira Miller (kaz2_main0_def_v00) | Aviator sunglasses on the nose and eyes, not floating or sunk into the face. |
| 5 | Ground Zeroes | Diamond Dogs soldier / Mother Base staff (dds2_main0_def_v00) | Glasses on the face. |
| 6 | The Phantom Pain | Player avatar (custom face) (avm0_main0_def_v00) | A face (it had Snake's) with dark hair, not white. The avatar's body model is a bare upper body (about 0.65 m), as the game stores it. |

Also worth a glance: "D-Dog (ddg0_main1_def_v00)" has a knife on the right of its harness; "Soviet soldier, unique outfit
072, male" wears sunglasses. On the Props page, `Assets/tpp/mecha/uth/Scenes/uth0_pho00_def` (the chopper's photo
wall) shows photos instead of grey cards.

What to report: the title of anything wrong, with what you saw (missing or misplaced head, hair or gear; white
surfaces; limbs that stretch, detach or twist; ragdolls that shake or fly off). `logs/sbox.log` lines starting
`MGSV TPP mount:` / `MGSV GZ mount:` give the character count and how long the list took (built once, then reopened
with the saved index), and name any character that failed to build, has problems, or took over half a second.

How people are built:

- **The list** (`CharacterCatalog`): the soldier tables' outfits, each with a face and hair for its region and sex,
  then every character `.parts` file whose body the tables don't already dress. Faces are spread across recipes by a
  stable hash of the recipe's name, from the pool the game uses for that kind of person. Bodies that carry their own
  head keep it and get no table face: child soldiers, infected prisoners, XOF (wss0) and dds0_main1. A `.parts` body
  with no head of its own gets one: the avatar the avatar editor's first skin, face and hair, the other player bodies
  Snake's face and arm (women: a female table face), anyone else a table face of their sex. It is built when the index
  is (about 2 s for TPP) and kept with it in s&box's cache.
- **One model per character** (`CharacterBuilder`): the body's skeleton plus any bones the other pieces add, matched by
  their hashed names; each piece's vertices moved onto the body's bones as the game binds them; meshes the game draws by
  default after the variations, at the highest detail. Then the colours the game fills in from outside a model
  (`TableDressing`) and the models hung at connection points (`CharacterAttachments`: rigid, 100% on their point's
  bone). Skeletons are kept to 256 bones (bones that move nothing are dropped first).
- **Ragdoll** (`CharacterRagdoll`): capsules fitted to the skin around pelvis, spine, chest, head, arms and legs (up to
  16), ball joints with limits guessed per joint, weight from height (75 kg at 1.75 m). Animals get bodies by shape and
  weight from their volume.
- **Outfit choices** (`CharacterBuilder`): every choice kind of a recipe variation whose options switch mesh groups
  becomes a body group (cap and helmet share "headgear"); each mesh that some choices draw and others don't goes into
  the first group that changes it, once per choice that draws it. Choice 0 is the recipe's outfit, then each other
  option, then "no ..." for equipment worn by default. A group's other kinds keep their built option, and options'
  texture swaps and attached models are only used for the built outfit. Groups past s&box's 64 choices in all are left
  out (none is today). Material groups: one kind per model (s&box picks one at a time): skin tone (choice kind 100)
  where a recipe variation offers it, else the body's own variation's texture-only siblings (up to 16). The model's
  "default" material group is the look as built; the matching named group is the same textures.
- **Not yet:** behaviour beyond stage 3b (combat and squads 3c, reactions 3d, UAVs 3e); texture-only looks other than skin (camouflage layers, eyes) stay at their first
  option; material parameters from variations; GZ variations.

## Stage 3b: how to test

Soldiers now behave like MGSV guards (built 2026-12-19, not yet seen in s&box). Every armed soldier (213 TPP and 6 GZ
characters, the ones with the rifle idle) spawns from the NPCs page as an MGSV soldier: he sees by the game's own
four sight cones (read from TPP's `Soldier2ParameterTables.lua`), fills a notice meter, hears footsteps, gunshots and
things landing by the game's hearing ranges, and checks out what he noticed. He doesn't shoot or raise an alarm yet
(3c), and the first hit still drops him as a ragdoll (3d). Plan and sources: `docs/STAGE3B_RESEARCH.md`.

Install (`tools/install.sh`), restart s&box, open a flat map (flatgrass works), and in the console:
`mgsv_ai_debug 1` shows each soldier's state, notice meter and the sight cone you are in. Spawn "Soviet soldier (A),
rifleman 00, male" (TPP) and "US soldier (Ground Zeroes)" (GZ). The navigation mesh is built the first time a soldier
spawns, so give it a second before testing walking.

| # | Try | What should happen |
| --- | --- | --- |
| 1 | Walk into view in front of him, 10 m or closer | Spotted almost at once: he turns to you with his rifle raised (aim idle) and follows you with it |
| 2 | Stand about 30 m in front of him | The meter fills slowly; at 0.3 he starts ("notice" clip), then walks over with his rifle up, looks around for 5-7 s, walks back to his post and turns the way he was facing |
| 3 | Stand 50-70 m away, straight in front | Only the narrow far cone reaches: he gets suspicious and comes to check, but never "spots" you from there |
| 4 | Crouch and stay still at 15-20 m | Much slower than standing; walking crouched behind him at 5 m isn't heard, walking upright is (5.5 m), running is heard at 9 m |
| 5 | Fire a gun near him (out of his sight) | He runs to where the shot was and looks around |
| 6 | Throw a prop (physics gun) so it lands within 9 m of him | He checks where it landed |
| 7 | Once spotted, break line of sight (behind a wall) | After 2.5 s he runs to where he last saw you and searches, then goes back |
| 8 | `mgsv_ai_night 1`, then `mgsv_ai_weather fog` | Night: shorter sight (35 m dim cone, no far cone). Fog halves sight distances. `mgsv_ai_weather rain` mutes crouch-walking and walking; back with `mgsv_ai_night 0`, `mgsv_ai_weather clear` |
| 9 | Shoot him | Ragdoll, as before |

Animation graph spike (built 2026-12-19, not yet seen in s&box): soldiers now animate through a graph built at run
time (`soldier.ag` below the model, `Code/Resource/SoldierGraphLoader.cs`) instead of playing clips by name: standing,
walking and running blend by speed, the relaxed, alert and checking stances cross-fade (0.3 s), and the notice start
blends in and out over whatever he is doing. `mgsv_ai_animgraph 0` switches back to clips by name to compare. Look
for: no pops when he starts or stops walking or changes stance; the notice start blending in; the same poses as with
`mgsv_ai_animgraph 0` (if a soldier is twisted, stretched or in a T-pose only with the graph on, the skeleton the graph
was built on doesn't match the model: say which). A console warning "no animation graph; playing clips by name" means
the graph didn't load.

What to report: a number from the table and what happened instead (never notices, notices through walls, doesn't
walk, slides or floats, wrong clip, stuck turning). With `mgsv_ai_debug 1` on, the text above his head says what he
thinks. Known: the rates at which each cone fills the meter, and which movement makes which noise, are our tuning
(the game keeps them in C++); upper-body aiming while walking needs an animation graph (3c, `docs/ANIMGRAPH_RESEARCH.md`).

## Stage 3a: how to test

Confirmed in s&box on 2026-12-19 (idle playing, ragdoll on damage). Install (`tools/install.sh`), restart s&box, and spawn these from the NPCs
page:

| # | Game | NPCs page title | What it should play |
| --- | --- | --- | --- |
| 1 | The Phantom Pain | Soviet soldier (A), rifleman 00, male | A soldier's patrol idle (649 frames, about 11 s): standing, hands held as if on a rifle (there is no rifle), shifting his weight. |
| 2 | The Phantom Pain | Mother Base staff (Diamond Dogs) 00, male | The same rifle idle: Mother Base staff use the soldier set. |
| 3 | The Phantom Pain | Snake (the player) (sna0_main0_def) | The player's unarmed idle (150 frames, 2.5 s): relaxed standing, arms down. |
| 4 | The Phantom Pain | D-Dog (ddg0_main0_def_v00) | A dog's idle (about 8 s): standing on four legs, breathing; the face, eyes and muzzle stay in place. |
| 5 | The Phantom Pain | D-Horse / horse (hrs0_main0_def_v00) | A horse's idle (4 s): standing, hooves on the floor. |
| 6 | Ground Zeroes | US soldier (Ground Zeroes)? (uss0_main0_def_alen0) | The GZ soldier's rifle idle (the same motion as #1, from GZ's own archive). |

What to look for:

- **The idle loops smoothly**: no pop or jump when it wraps around, no frozen frames, a natural speed (not slow motion
  or double speed).
- **Feet on the floor**: soles on the ground, not sunk in or hovering; the character doesn't slide away from where it
  was spawned.
- **No twisting**: elbows, knees and wrists bend the right way; no limb turned inside out, no stretched or exploded
  mesh. Some pinching at shoulders and elbows is expected (the game's twist bones are not driven).
- **It still turns into a ragdoll**: shoot or hit it; it should fall from the pose it was in, as the old ragdoll entries
  did. Push it with the physics gun before that: it slides but stays upright.
- **Characters without animations** (a rat, a raven, the whale) still spawn as ragdolls that fall.
- **Props page and player models**: the models under `characters/...` still spawn standing as one rigid prop, and a
  character used as a swapped player model still stands on the floor (it shows its bind pose there, as before).
- Optional: on the Props page, a character model's sequences can be tried from the model viewer: "walk" and "run" should
  step on the spot with alternating legs.

What to report: the title of anything wrong and what you saw (a limb twisted or inside out, feet in the floor or in the
air, a pop at the loop, the wrong speed, no ragdoll when hit). `logs/sbox.log` has one line per character as it loads,
`MGSV TPP mount: character <id>: 5 animations in N ms (idle = <archive>#<game clip name>, ...)`, which names the game's
clip behind each animation and how long decoding and baking took; please include N for a soldier and for Snake.

How animation is done:

- **Which clips** (`MotionCatalog`): a small table of the game's own looping clips per kind of character. Soldiers and
  Mother Base staff get the TPP soldier's assault-rifle set (`Soldier_common.mtar`: patrol idle, patrol walk, run,
  crouched ready idle, standing ready idle), other people the player's unarmed set (`player2_resident.mtar`), a few
  named people their own idle and walk (Ocelot, Quiet, Skull Face, Volgin, Eli, Mantis, the Skulls), animals their own
  archive's idle, walk and run (dogs, D-Dog and the puppy, horses, bear, goats, zebras). GZ uses its own soldier and
  player archives.
- **Decoding** (`Mtar`, `Gani`, `GaniCurves`, `FoxRig`, `MotionDecoder`): each clip's curves are evaluated through the
  rig's units for the character's own skeleton (IK needs its bone lengths), giving parent-relative rotations and
  positions in the game's space. Archives and clip curves are read once per mount and shared by every character on the
  rig (`MotionLibrary`); offline that is about 0.2 s once, then 2 to 20 ms a character.
- **Baking** (`AnimationBaker`, `CharacterPose`, `AnimationSpace`): the same axis change as the meshes, the root raised
  by the character's ground offset, and every bone a clip doesn't move kept at its rest. Loops are played in place.
  Draw bounds grow to cover every frame.
- **Spawning** (`CharacterPrefab`, `CharacterRagdollSwitch`): the standing model with its idle looping (no animation
  graph), a box collider on an upright rigid body, and on the first hit a ragdoll object that takes the renderer's pose.

Known limits: turning clips have a bad first frame (none is baked); helper bones (`.frdv`) aren't driven, so shoulders
and elbows pinch a little; soldiers' hands grip a rifle that isn't there; prisoners and hostages get the standing
unarmed set, not the game's restrained poses; the horse walk and the player's walk and run may be half cycles (watch for
a pop at the loop).

## Body groups: how to test

Nothing here has been seen in s&box yet. Install (`tools/install.sh`), restart s&box, start a Sandbox game, spawn from
the NPCs page, then select the spawned character and change its renderer's **Body Groups** and **Material Group** in the
inspector (or put the model from the Props page, `characters/...`, in a scene and use its Model Renderer):

| # | Game | NPCs page title | What to try |
| --- | --- | --- | --- |
| 1 | The Phantom Pain | Soviet soldier (A), rifleman 00, male | Spawns as before: bare head, chest rig, no gas mask or armour. Body groups: headgear 1 (cap) and 2 (helmet), goggles 1, gas mask 1, chest rig 1 to 3 (the game's other rigs) and 4 (none), armour 1, look 1 to look 3. Each item should sit on the body, one at a time. |
| 2 | The Phantom Pain | PF soldier (ZRS), rifleman 01, male | A dark-skinned face with dark hands (material group default = "skin 4"); try "skin 0" for the old, lightest hands. |
| 3 | The Phantom Pain | Soviet soldier (B), machine gunner 00, male | Headgear, goggles, gas mask and armour as #1; its chest rig has one option, so chest rig 1 takes it off. |
| 4 | The Phantom Pain | Bear? (ber0_main0_def_v00) | Material groups "coat ber0_c00" (as built) and "coat ber0_c01". |
| 5 | The Phantom Pain | Snake (the player) (sna0_main0_def) | Material groups: the body's other finishes ("coat sna0_main1_c01" and on; "coat sna0_main1_c00" is as built). |

What to look for:

- **Default unchanged**: every character spawns in the same outfit as before.
- **Each choice**: the item appears or disappears on its own, in place on the head or body, nothing doubled or floating.
  "look" groups switch clothing pieces (sleeves, trousers, pouches); some options may look alike.
- **Animation and ragdoll**: the gear moves with the idle; when hit, the ragdoll keeps the chosen body groups and
  material group. (A spawned NPC is a prefab: change the groups on the spawned object, not the spawn-menu entry.)

What to report: the title, the group and choice, and what you saw (gear floating, missing, doubled, white or wrong
textures, a ragdoll that drops the gear).

## Survive S1: how to test

Props (built 2026-12-19, offline only). On top of S0:
- When The Phantom Pain is installed, the 2,185 models Survive ships byte-identical to it stay off Survive's Props
  page (they are still loadable by path; `PropCatalog.IsSharedWithTpp`, a generated hash list). Survive then lists
  about 2,690 models, mostly `Assets/ssd/…` plus the Phantom Pain models it changed or added (mafr, gntn, ombs …).
- Models with nothing to draw, Survive's two fog walls and the distant-terrain tiles whose textures Survive doesn't
  ship are hidden.
- Glows (all games): the "constant" techniques now draw unlit as emission in the material's own colour: the Lord of
  Dust's blue, Wanderer crystals, boss and avatar glows, Phantom Pain lamps. The intensity (1-4) is a first guess.
- Textures in the bundles next to unnamed packages are found (npc18, walker-gear backpack); Survive's female hair
  borrows The Phantom Pain's colour maps as the game does; avatar face decals that only carry normals no longer draw
  as a white film.
- Collision weight: more words map to concrete, metal, wood, and Survive's crystals to glass (all games; 1,190 TPP
  models moved off the 150 kg/m³ default).

1. Expand **Metal Gear Survive** on the Props page: the log line `registered … models (… listed by another game's
   mount)` should say 2179 with The Phantom Pain installed.
2. Spawn `ssd/chara/kaiju/…/kij0_main0_def` (the Lord of Dust): its veins should glow blue. Spawn a Wanderer piece
   (`ssd/chara/zmb/…`) and a crystal (`ssd/environ/object/ssd_afgh/crystal/…`).
3. In The Phantom Pain, check a few lamps still look right with the glow change.

What to report: glows too bright or too dim (give a model), white or missing textures, props that weigh wrong.

## Survive S0: how to test

Install with `tools/install.sh` and restart s&box. Metal Gear Survive (app 543900) must be installed.

1. Open the spawn menu's **Props** page and expand **Metal Gear Survive** under **Games**. Indexing the first time
   takes a few seconds (offline: 0.6 s warm, 22 GB of archives); `logs/sbox.log` should show `MG Survive mount:
   indexed in … ms: 7/7 archives, 84241 files, 60963 named …` and, from the second time on, `reopened from the saved
   index`.
2. Expected folders: `Assets/ssd/…` (Survive's own: `chara`, `environ/object/ssd_afgh`, `ssd_base`, `ssd_mtbs`,
   `weapon`, `mecha` …) and `Assets/tpp/…` (Phantom Pain assets Survive ships again).
3. Spawn a few Survive models and check they have textures and collision, for example
   `ssd/environ/object/ssd_base/…` (base camp props), `ssd/chara/zmb/…` (Wanderer pieces, no animation yet),
   `ssd/weapon/bld/…` (melee weapons).
4. The two existing mounts should behave exactly as before.

What to report: whether Survive shows up and indexes, the log lines above, and any white, missing or broken props.

## Scripts

- `tools/build.sh` compiles the mount with s&box's own compiler (same API whitelist as the game) and its shader with
  s&box's shader compiler into `build/`.
- `tools/install.sh` builds and copies it to `<s&box>/mounts/FoxEngine`. Restart s&box to pick it up.
- `tools/verify.sh` checks the game files offline, without starting s&box. It compiles `Code/Formats/*.cs` together
  with `tools/verify/*.cs` into a console tool. `SKIP_BUILD=1` skips the s&box build first. Probes are switched on
  with environment variables (listed in `tools/verify/Program.cs`): `INDEX=1`, `FTEX=1`, `FMDL=1` and `PROPS=1`
  (`PROPS_TEX=1` also converts every texture the props use); for characters `FOXDATA=1` (.parts/.fox2), `TABLES=1`
  (soldier tables), `CHARACTERS=1` (test recipes) and `CATALOG=1` (the mount's character list; `CATALOG_BUILD=1000`
  builds every character, `CATALOG_BUILD=all` all of them, `CATALOG_RENDER=a,b CATALOG_OUT=dir` exports renders, with
  `RENDER_CHOICES="headgear=2;gas mask=1"` and `RENDER_MATERIAL="skin 4"` picking body and material groups;
  `CATALOG_TSV=path` writes one line per built character for diffing two builds' default outfits),
  `ATTACH=1` (connection points and the models hung at them) and `DRESS=1` (white-placeholder models and their dressing);
  for animation `MOTION=1` (every `.frig`, `.mtar` and clip decoded and checked), `MOTIONCAT=1` (the core clip sets and
  which set each character gets) and `POSE=1` (animation space checks; `POSE_CLIP=core#idle POSE_FRAMES=quarters
  POSE_OUT=dir` exports posed frames for rendering, `POSE_BAKE=all` decodes every character's clips as the mount does).

`GAME=survive` limits a run to Metal Gear Survive (it runs every probe The Phantom Pain does);
`QARXML=<folder>` compares each QAR archive with GzsTool's XML listing of it (kapuragu/FoxQarXml, MIT, e.g. its
`ssd/release` folder; kept outside the project).

Game folders default to the 2 TB Steam library; override with `TPP_DIR`, `GZ_DIR`, `SURVIVE_DIR` and `SBOX_DIR`.

There is no .NET SDK on this machine: the scripts borrow the system `dotnet` launcher and point it at s&box's bundled
runtime, and the verify tool is compiled with Mono's `csc` (Roslyn 3.9). That is why `Code/Formats` is written in
C# 9 with no s&box types: the same files compile in both places.

## Layout

- `Code/Formats/` holds the file format readers and the engine-neutral prop conversion, with no s&box dependencies.
- `Code/Resource/` holds the s&box loaders: models (`PropLoader`), people (`CharacterLoader`, `CharacterPrefab`,
  `CharacterRagdollSwitch`), animation baking (`AnimationBaker`), textures (`FtexLoader`) and materials.
- `Assets/shaders/fox.shader` is the prop shader.
- `Code/Mounts/Tpp`, `Code/Mounts/Gz`, `Code/Mounts/Survive` hold one `BaseGameMount` per game, as in Facepunch's SourceEngine mount project.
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

Metal Gear Survive follows the same stages (see `docs/SURVIVE_RESEARCH.md`): S0 readers and the mount, S1 props (both
built, awaiting s&box test), S2 characters (avatar parts, NPCs, Wanderers and other creatures; asset roots
`/Assets/tpp` + `/Assets/ssd`), S3 animation (Survive's own motion sets), S4 maps (Dite, Africa, base camp),
S5 weapons, S6 vehicles and mecha.

## References

Ported code keeps a header naming its source. MIT: Atvaark/GzsTool, Atvaark/FtexTool, Atvaark/FoxTool,
BobDoleOwndU/FMDL-Studio-v2, youarebritish/FoxLib, kapuragu/FoxEngineTemplates (the `.mtar`, `.gani` and `.frig`
layouts), jhnzbdev/pes-gani (axis-angle quaternion unpacking). Clip names chosen for `MotionCatalog` come from
TinManTex/mgsv-lookup-strings. GPL code (the mtar Blender tools) and the unlicensed MtarTool are read for understanding
only.
