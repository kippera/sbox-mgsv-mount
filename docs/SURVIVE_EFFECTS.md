# Particle effects (.vfx)

Notes on Fox Engine's particle effect files as Metal Gear Survive and The Phantom Pain ship them, and on how the mount
plays them. Everything here was worked out from the files themselves (no game code, no other tool's tables). What a
value means is marked **inferred** where only the data's shape supports it.

Code: `Code/Formats/VfxNodeTypes.cs` (classes and layouts), `VfxFile.cs` (reader), `VfxEffect.cs` (shapes, emitters,
materials, value evaluator), `VfxPlayback.cs` (headless playback), `VfxCatalog.cs` (effects by name, models, textures,
.parts EffectDescriptions), `DdsCells.cs` (flipbook cutting); runtime in `Code/Effects/`; checks in
`tools/verify/VfxProbe.cs` (`VFX=1`).

## Where they are

Effects sit in the .fpk packages (`/Assets/ssd/effect/vfx_data/...`, `/Assets/tpp/effect/vfx_data/...`), named
`fx_<game>_<kind><subject><nn>_<size><n>` (`fx_ssd_expbomzom02_s5`: Survive, explosion, Bomber zombie). Survive has
1068 distinct paths, TPP 1218 (one of them a .fox2 named .vfx). Their textures are .ftex files under
`/Assets/*/effect/vfx_pic/` in the archives (Survive's hooked effects: all found; across every Survive effect 151 of
155). Their debris models are .fmdl files in the packages, named by hash (all 129 found).

A character's .parts names its effects in `EffectDescription` entities: `partName` ("Active", "TailSmoke", "Fire"),
`effectFileFromFilePtr` (the .vfx), `connectDestinationSkelNames` or `connectDestinationCnpNames` (the bone or
connection point), `offsetSkelPositions` / `offsetCnpPositions`, `effectVariationName`, `effectConnect`. 244 Survive
.parts files have some (weapons, items, shells; `VFX_PARTS=1` lists them). `PartsEffect.From` reads them.

## Layout

Little-endian.

| Offset | Size | |
| --- | --- | --- |
| 0 | 3 | "vfx" |
| 3 | u16 | version (2; Ground Zeroes 0) |
| 5 | u16 | node count |
| 7 | u16 | edge count |
| 9 | u16 | variation count |
| 11 | u32 | unknown |
| 15 | | nodes, then edges, then variations |

- **Node**: u64 class hash (the low 48 bits are the StrCode64 of the class name, e.g. `FxModuleGraph`), then each
  property in the class's fixed order: a u8 count and that many values. A value has a fixed size per class and
  property (1, 2, 4, 8, 12 or 16 bytes); a string is a u16 length, the bytes and a 0. Nothing in the file says the
  sizes: they were found by segmenting every file (the hashes mark where nodes start) and solving for the one size list
  per class that fits every instance, preferring counts of 1 (most properties hold one value). With the 95 layouts in
  `VfxNodeTypes.cs` every Survive and TPP effect reads to its last byte. 85 class names were found by hashing
  candidates; 10 are known by hash only (`Unnamed_<hash>`).
- **Edge**: from-node and to-node (a byte each, or u16 each when there are 255 nodes or more), then from-port type,
  from-port, to-port type, to-port (a byte each; the port types are always 2). An edge feeds the to-node's input
  `to-port`.
- **Variation**: u32 name hash, u32 pair count, pairs of u16 (not interpreted).

**Version 0** (Ground Zeroes) is the same but that 18 classes lack some properties or have them in another order
(`VfxNodeTypes.OlderTable`; the reader puts them where version 2 has them) and three classes are its own. 441 of its 447
effects read to the last byte; the other 6 (five bullet lines, one cigarette) don't yet, so `VFX=1 GAME=gz` fails on them. Its
texture paths are scrambled: `/as/<22 characters><filler>.ftex` is base64 (a vertical tab for A, a tab for K, `-` for 63, `_`
for 62) of the archive's 64-bit hash, then the older 48-bit hash of the whole path (`ScrambledPath`). Models are named by that older
hash too. All 140 named textures and 15 models are found that way. Form variations (.fv2) hold such paths as well.

Node 0 is normally the `FxModuleGraph`; its inputs are the effect's shapes and program effects.

## Classes the mount evaluates

Frames are taken as 60 per second (**inferred**: effect lengths and lives then match the creatures' clips).

| Class | Properties used | Meaning |
| --- | --- | --- |
| FxModuleGraph | 0 | effect length, frames (1 to 600 in the hooked effects) |
| FxSpriteRotShapeNode, FxPlaneRotShapeNode | inputs 0-7; plane 6, 7 | emitter, life, material, position, scale, rotation, UV, colour; a plane's pivot (U, V: 0.5, 0.5 its middle, 0.5, 1 one end, **inferred**) |
| FxSpriteShapeNode, FxPlaneShapeNode | inputs 0-6; plane 4, 5 | as above without rotation; a plane's pivot |
| FxPointLightShapeNode | inputs 0-5 | emitter, life, position, colour, intensity (its Z), range (its larger of X, Y) |
| FxModelShapeNode / FxCloneShapeNode | 8 / 7 | model PathCode64 (with the extension id on top); inputs emitter, life, position, scale, rotation, colour |
| FxIntervalProbabilityEmitNode | 0, 5, 6, 8, 9, 10 | delay, interval, length (frames), max and min count, chance (percent) |
| FxDelayNumEmitNode | 0, 2, 3 | delay, min and max count, once |
| FxNumLodEmitNode | input 0 | wraps the emitter on its input 0 (an interval or delay emitter in every use), scaling its counts by distance (properties 1-7, not used: played at the nearest level, 100 %) |
| FxFirstLoopOnlyEmitNode | input 0 | wraps the emitter on its input 0: it emits in the effect's first run only (a looping effect doesn't repeat it) |
| FxConstLifeNode, FxRandomLifeNode | 0, 1 | life in frames, plus or minus |
| FxInfinityLifeNode, FxReceiveLifeNode | | lives as long as the effect |
| FxConstVectorNode | 0, 2 | scale times vector |
| FxColorVectorNode | 0 | RGBA |
| FxRandomVectorNode | 0, 5, 6, 8 | scale times a value between min (6) and max (5), one random per component unless 8 |
| FxCompositionVectorNode | 0-4 | input 0 plus weight (0) times input 1; 1-4 keep W, X, Y, Z of input 0 (**inferred**) |
| FxMultiplyVectorNode | 1-4 | input 0 times input 1, same keep flags |
| FxTimeScaleVectorNode | 0-5 | input times a ramp from 5 (birth) to 0 (death); keep flags 1-4 |
| FxKeyframeVectorNode | 1-14 | key counts for W, X, Y, Z (1-4), then times and values per channel (7/8 W, 9/10 X, 11/12 Y, 13/14 Z); times up to 1 are a share of life, larger ones frames; linear; output times input 0 when there is one |
| FxDragTimeVectorNode | 0, 2 | a time that slows: (1 - e^(-k t)) / k (**inferred**) |
| FxUniformVelocityVectorNode | | input times age |
| FxUniformVelocityTimeVectorNode | | input 0 times input 1 (a drag time) |
| FxUniformAccelVectorNode | | input 0 (the starting velocity: a spread, an upward push) times age, plus half input 1 (the acceleration: downward in 962 of 1127 uses) times age squared |
| FxUniformAccelTimeVectorNode | | the same with input 2 (a drag time) as the time of input 0 |
| FxVelocityVerletVectorNode | | the other way round: half input 0 (downward in all 30 uses) times age squared, plus input 1 times age |
| FxSpreadVectorNode | 0-2, 9, 10 | a direction in a cone about +Y (0: full angle, degrees; 9: around, degrees) turned by quaternion 10, at a speed between 2 and 1, times input 0 (**inferred**) |
| FxInterpolateLineVectorNode | 0, 1 | a random point between two points |
| FxReceiveVectorNode | 1, 9 | a value the game passes by name (9: "Color", "ParticlesSize", "Velocity" ...); its default (1) |
| FxGameTimeVectorNode | | seconds since the effect started |
| Unnamed_a19c5ab35d73 | 3, 4 | a flicker between two values, 20 times a second (**inferred**) |
| Unnamed_c562fcbd414e | | input 0 times input 1 |
| FxUVMapVectorNode | 4 | one fixed cell: rect (u, v, width, height) |
| FxUVMapRandomVectorNode | 0, 1 | a random cell of rows x columns |
| FxUVAnimeIntervalVectorNode | 2, 3 | cells of rows x columns played over life |
| FxDynamicLuminanceMaterialNode | 0, 6, 12-14, last | blend (1 additive), luminance (brightness is its square root, **inferred**), flipbook rate (a float: 1 on every single-cell material, 0.06 to 8 on grids; unit unknown, so a positive rate on a grid plays the cells over the particle's life), grid rows and columns, texture |
| TppLiquidMaterial2Node | strings | texture: a tangent-space normal map (mean colour about 122, 113, 229); drawn white through its alpha, tinted by the particle's colour |
| FxLightInfluenceMaterialNode and others | last string | texture; drawn alpha-blended, lit |
| FxSoundCallProgramEffectNode | 11, 12 | Wwise event to post, and one to post when stopped |

Sizes are metres, the full width of the quad (s&box draws a particle sprite as wide as its size times its texture's width
over its height: the renderer halves it and the quad's corners sit at plus and minus that; the player divides that
aspect out again), rotations degrees, positions metres in effect space (Fox axes: Y
up, +Z forward; turned into s&box's Z up, +X forward as the models are). A sprite's width is its scale's X, its height
its Y, and its roll its rotation's X. A plane is a quad in its XY plane facing +Z: its scale's X across, its Y along
(a sight line is 0.01 by 20 by 1, its "Range" input setting the 20), placed by its pivot and turned by its rotation's
three angles, about X first, then Y, then Z (right-handed: +90 about X takes +Y to +Z, so the sight line, turned
90, 0, 0, runs forward to the flare its other shape puts at 0, 0, Range; the searchlights' beams, turned 0, 90, 90 with
their pivot at the end of X, run forward only in this order). All **inferred** from typical values (a
muzzle flash about 1 m, a Bomber's blast up to 6 m across, a hit splash within 1-3 m) and, for planes, from the sight
line's shapes agreeing.

FxLodVectorNode (five floats, no inputs, multiplied into sizes, speeds and colours of muzzle flashes, explosions, blood
and the like) is a scale by the camera's distance: property 1 at property 3's distance, property 0 at property 2's,
straight in between and held beyond (the gatling flash: x1 at 0 m, x2 at 100 m; TPP's rifle flashes x2.5 to x4).
Property 4 is left out; it reads as the value for another setting (TPP's far lamp flares pair 1 and 0 in properties 1
and 4 the other way round). **Inferred.** Passed through as zero it hid every shape it scales: the muzzle flashes'
smoke and fire showed nothing but their one-frame glow.

FxCameraAngleVectorNode is the angle, 0 to pi radians, between one of the effect's axes (property 0: 0 X, 1 Y, 2 Z,
the forward) and the way to the camera; property 1, a flag, is left out. It always feeds a keyframe node, which is then
read at that angle rather than over the particle's life (TPP's UAV flash: 0, 1, 0 at 0, 1.3 and 3.14, so its side
flame shows side on and fades seen down the barrel). **Inferred** from those curves. Headless (the probe) the camera
counts as side on.

An FxPlaneRotShapeNode with property 1 = 7 and property 2 "Direction" (the muzzle flashes' fire streak,
fx_mzffls02_iy: node 79 in fx_tpp_mzfgg01_s0FG and mzfM2, 189 in mzf00, 108 in mzfasr10m) is a streak along the way its
particle moves: its texture's top at the pivot, its length ahead, turned about its length to face the camera
(VfxShape.AlongMotion). Drawn as a plain plane it hung under every muzzle. **Inferred**; the other mode-7 planes
without "Direction" stay plain planes.

Property 1 = 2 or 3 turns the plane about the effect's Y or Z to face the camera (VfxShape.FacingAxis): in The Phantom
Pain's planes with a fixed rotation and a long side, that side lies along Y in all 22 with a 2 and along Z in all 37
with a 3 (muzzle flames and beams). 1 would be X; no plane has it. **Inferred.** 4 (64 planes, most with a named
direction input) isn't worked out and stays a plain plane.

## Left out

Passed through (their first input, or zero): FxCameraCorrectionVectorNode (it pulls toward the camera),
FxEffectTimeScaleVectorNode, FxOrientationVectorNode, FxOrientationAnimeVectorNode,
FxPoolVectorNode, WindFxVectorNode, FxOscillateVectorNode and the other unnamed vector classes. Not drawn: trails,
ribbons, decals, lens flares, spot lights, 2D sprites, primitive models, heat haze (FxDistortionMaterialNode), camera
shakes and the other program effects. Every one is reported with `survive_effects_debug 1` and by the probe.

## Playing

`VfxPlayback` runs an effect frame by frame: each shape's emitter fires on its frames within the effect's length (a
looping effect repeats them until stopped; a first-loop-only emitter fires once), each particle gets a life and a seed,
and its values are worked out every frame from its age and share of life (random nodes are fixed per particle by its
seed). Particles that live as long as the effect die with it (or when a looping one is stopped). The verify probe plays
every effect this way (Survive: median length 2.7 s, median 22 particles at once; 21 effects never end on their own).

An effect has a cap on particles alive at once (160 in the runtime). Each shape's peak is measured once in an uncapped
run (`VfxPlayback.MeasurePeaks`, on the loading worker); when the peaks together pass the cap, each shape gets a
max-min fair share (`FairShares`: the shapes needing fewer than an even share keep what they need plus a quarter, the
rest split what is left), so an explosion's flipbook isn't starved by sparks that come first in the graph.

`FoxEffect` draws what the playback holds with s&box particles. The `ParticleEffect`s are shared by every effect
playing (`FoxEffectRenderers`, made once per scene under one local object): one per texture cell and blend, each with
one sprite renderer (s&box can't choose a flipbook cell per particle, so a particle is moved to the next cell's
renderer when its cell changes); one light renderer for point lights; one model renderer per debris model. The engine's
own simulation stays idle (no velocity, lifetime far away, no shape, colour or rotation of its own). Particles farther
than 40 m from their effect aren't drawn (the laser's beam-end blur sits 500 m out). Flipbooks are cut into cells
straight from the DDS (BC blocks or pixels copied, mips kept while they split evenly); a liquid's normal map is
whitened in its blocks first (`DdsCells.WhiteWithAlpha`: white end points, alpha kept).

## Survive's mapping

`Code/Effects/SurviveEffects.cs`: which effect goes with which moment (see the README's "Particle effects"), the console
variables, and the broadcast (host only, unreliable, and only for its own effect names). The hooked effects use 49 node
classes; 38 are worked out, 11 passed through or left out (`VFX=1` lists them).
