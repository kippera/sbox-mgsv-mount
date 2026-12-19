# Run-time animation graphs: research (2026-12-19)

Read only, nothing built. Why: soldiers in stage 3c need to aim the upper body while walking, look at targets and
blend one-shot clips, which baked sequences played by name (`UseAnimGraph = false`, today's approach) can't do.
Facepunch's official mounts (Facepunch/sbox-mounts at 58c0896) all build an animation graph at run time instead;
they were read to learn the approach, not to copy code.

## The engine API (`Sandbox.Animation`)

- Build a graph with `GraphBuilder` (`.WithSkeleton( skeleton )`, then `Create( root, path )`). Nodes: `Clip` (with
  `ClipSettings` Looping, SampleRootMotion, ResetTime), `TimeControlledClip` (0-1 time set from code), `Pose` (one
  frame), `Blend`, `BlendSpace` (1D), `BlendSpace2D`, `VelocityBlend` (needs root motion), `Spring`, `SpeedScale`,
  `Selector`, `StateMachine` (states, transitions on conditions like `Completed( state )`), `Layers` with per-layer
  blend mode (Overlay, Additive, ModelSpace...), weight and bone mask. Parameters: float, bool (also as a trigger), id,
  vector. IK nodes exist; there is no look-at or aim-matrix node.
- Drive it: `renderer.Animation.Graph = graph; renderer.UseAnimGraph = true;` then
  `renderer.Animation.Parameters.Set( name, value )` and `.Trigger( name )` each frame on every client.
- Skeletons and clips are built with `SkeletonBuilder` (parent-relative bones, bone masks added here) and
  `ClipBuilder` (frames of parent-local transforms in skeleton order, `IsAdditive` for additive clips).
- Mount code can use it: seven official mounts do.

## What it means for this mount

- Animations added with `ModelBuilder.AddAnimation` can't be fed to a graph. Mounts that build models with
  ModelBuilder build a parallel skeleton and clips with SkeletonBuilder/ClipBuilder from the same frames, served as
  child resources (`.skel`, `.anim`, `.ag`) so clients find the same graph by path. `CharacterLoader` already serves
  `ragdoll.vmdl` as a child, and `AnimationBaker` already makes the parent-local frames ClipBuilder wants.
- Looping is per graph node, not per clip; in-place clips with speeds we measure (CharacterPose knows each clip's
  travel) suit blend spaces.

## Proposed graph for soldiers (stage 3c)

1. Locomotion: a 2D blend space on body-local move x/y: centre the ready idle (`enetasr_s_rdy_idl`), a ring of the
   eight ready-walk directions (`enetasr_s_rdywlk_f000`, `r045`, `r090_f`, `r135_f`, `b180`, `l135`, `l090_b`,
   `l045`), an outer ring of the fast ready walks; running forward only (`run_f_a`, dash) in its own state; a patrol
   variant (`pat_idl`, `patwlk_*`) picked by a stance id.
2. Upper-body aim: a layer masked from the first spine bone, driven by aim yaw/pitch, from what looks like an aim pose
   sheet (`enetasr_s_rdy_idl_w_aim_all`). Its frame layout and whether it is absolute or additive are unknown until
   one clip is decoded: the main risk.
3. Head look: small made-up additive clips turning the neck and head, played at a time set from the look target.
4. One-shots (notice, discover, hit reactions, turns): an off-state machine, each clip a state entered on a trigger
   and left when it completes, blending 0.2 s. The host calls `AnimationLayer.Trigger( "notice" )`; each client's
   animator turns that into the graph trigger.

Estimated 3-5 days; a first spike (locomotion plus one triggered one-shot) about a day. Stage 3b keeps baked
sequences, which cover its standing, walking and one-shot needs.
