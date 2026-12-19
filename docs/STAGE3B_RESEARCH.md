# Stage 3b research: MGSV enemy AI

Research done 2026-12-19, read only: nothing in the mount was changed. The goal set by the owner is that NPC behaviour
should closely match MGSV's own enemy soldier AI, not generic wandering. This document lists what the game exposes,
what has to be approximated, and a staged plan (3b onwards) for approval. Nothing here is built yet.

## The basic problem

The soldier AI (perception, notice meter, phase escalation, search, cover, squad tactics, CQC and hold-up reactions)
is C++ in the game executable. There is no decompile and none is used. What the game *does* expose is a lot of data:

- **Parameter tables** with the real sight cones, hearing ranges, weather multipliers and life/recovery timers.
- **The Lua layer**, which configures the C++ AI and reacts to its messages: phases, command posts (CPs), route sets,
  shift changes, the "revenge" (enemy preparedness) system, reinforcements, interrogation.
- **Placement data**: patrol routes with per-node events, combat locators, guard targets, cover points, nav meshes.
- **The animation set** the AI drives (1,345 soldier clips in TPP).

So the plan is a clean-room rebuild: our own C# brain, fed by the game's own numbers and placement, driving the game's
own clips, and checked against how the game actually plays.

Sources: the game's own archives read through the mount (fine: the owner's copy, read at run time); TinManTex
mgsv-deminified-lua (no licence: read, cited and paraphrased only, no code copied); community guides (low confidence,
qualitative only); s&box API docs.

## 1. Perception (real numbers, from `Soldier2ParameterTables.lua`)

TPP ships its perception tuning as a plain Lua table (`TppSoldier2.ReloadSoldier2ParameterTables{...}`), which the
mount's Lua runner can read at run time. Each sight set is four nested cones; a target inside a cone gets that
band's notice rate.

| Sight set | discovery | indis(tinct) | dim | far | extra |
| --- | --- | --- | --- | --- | --- |
| base (day) | 10 m, 48°h × 36°v | 20 m, 80°×60° | 45 m, 80°×60° | 70 m, 8°×12° | |
| night | 10 m, 40°×30° | 15 m, 60°×60° | 35 m, 60°×60° | none | |
| combat | 10 m, 60°×36° | 25 m, 100°×60° | 50 m, 100°×60° | 70 m, 30°×30° | |
| observe / sniping | 10 m | 70 m, 8°×12° | 45 m, 5°×5° | 70 m, 5°×5° | observe 200 m, 5°×5° |
| searchlight | 30 m, 8°×8° | none | 50 m, 12°×12° | none | |
| walker gear / vehicle / armoured | slightly longer bands (15–20 m discovery, up to 85 m far, armoured observe 120 m) | | | | |
| zombie (Skulls-infected) | 7 m | 14 m | 31.5 m | none | |

- Separate "sight forms": contact 2 m (130°×160°), normal 60 m (100°×60°), far 90 m (30°×30°).
- Weather: sandstorm ×0.6 distance / ×0.8 angle; fog ×0.5 / ×0.6; rain and cloud ×1.
- Camouflage thresholds per band (discovery 530; indis enemy 80 / character 210 / object 270; dim −50 / 30 / 130;
  far −310 / 0 / 70) and a bush density threshold of 100. Read: the camo index plus stance and lighting has to beat
  the band's threshold for the soldier to notice. The exact formula for the camo index is C++ (approximated).
- Hearing ranges (metres) by noise class: ss 4.5, hs 5.5, s 9, m 15, l 30, hll 60, ll 160, alert 160, special 500.
  Sandstorm mutes ss/hs/s; rain mutes ss/hs. Which action makes which class of noise (walk, run, suppressed shot,
  knock, magazine thrown) is C++ (approximated, see the gaps).
- Life: maxLife 2600, stamina 3000, limb 1500, armour 7500, helmet 500; sleep recovers after 300 s, faint after
  50 s, dying lasts 60 s.
- GZ has the same kind of data in fox2 (`TppEnemyDefaultParameter.fox2`): threat level per phase, eye and ear
  ranges, and also combat tuning (aim accuracy, cover peeking, flanking, grenade timing), which TPP does not expose.
  Its combat numbers are the best available stand-in for TPP's.

Per-soldier abilities (`SetPersonalAbility`): notice, cure, reflex, shot, grenade, reload, hp, speed, fulton, holdup,
each low / high / sp. Lua derives them from the revenge levels (§4); the numbers behind each level are C++.

## 2. Phases and command posts (from the Lua)

- Phases per CP: SNEAK 0, CAUTION 1, EVASION 2, ALERT 3. Lua only reads the phase and hears `ChangePhase`; the
  escalation rules and timers are C++. Music parameters also name a "notice" step between sneak and caution (the
  white "?" indicator: one soldier suspicious, CP still in sneak).
- **CP kinds** by name: `*_cp` base, `*_ob` outpost, `*_lrrp` travelling patrol. Each CP has a faction/language,
  a siren, child CPs, and radio gear and antennas linked to it (destroying them cuts the radio).
- **Soldiers** belong to one CP; each has a sneak route, a caution route, optionally an alert route, a voice type
  (ene_a–d), equipment ("power settings") and a high-rank flag.
- **Route sets** per CP: sneak_day, sneak_night, sneak_midnight, caution, hold, travel, sleep, plus out-of-rain
  routes. Routes come in groups with a priority list. The C++ asks a Lua callback which routes to use: in sneak it
  picks the time-of-day set, in every other phase the caution set.
- **Shift changes** at day→night, night→day and night→midnight: each group moves to its new routes, sometimes via a
  hold leg (defaults: hold 60 s, travel hold 15 s, sleep 300 s).
- **Combat areas**: each CP registers combat locator sets and guard targets; these are where soldiers go and what
  they cover in alert.

## 3. Placement data in the archives

| Data | Where | Count | Readable today? |
| --- | --- | --- | --- |
| Routes `.frt` ("ROUT" v3) | `pack/mission2/free/f30010/f30010.frt` (afgh, 2,317 routes, 19,180 nodes, 23,759 events), `f30020` (mafr), Mother Base, every mission | TPP 476, GZ 8 | TPP v3: yes, a ~60-line reader (layout worked out in this research). GZ v2: no |
| Route node events | inside `.frt`, 48 bytes each, type by StrCode32 | 40 types in f30010 | 20 names resolved (80% of events): RelaxedWalk, RelaxedIdleAct, CautionWalkSearch, CautionWalk, Move, Wait, CautionStandIdleSearch, SwitchRoute, CautionStandIdleAim, CautionSquatIdle, VehicleIdle, SendMessage... GZ's plain `AiRtEvSoldier.lua` lists 26 more by name (StandUseFlashlight, Conversation, AttackBurstFire...) |
| CP route sets | `script/location/afgh/afgh_routeSets.lua`, `mafr_routeSets.lua` | 2 | The copy read through the index is compiled Lua (0x1B), possibly the SnakeBite/Infinite Heaven copy. Check `.original` first |
| CP/soldier binding | mission Lua (`f30010_enemy.lua`, `afgh_cpGroups.lua`, `afgh_travelPlans.lua`, `afgh_combat.lua`) | | yes (plain Lua) |
| Combat locators | `TppCombatLocatorData` in `<base>/combat/*_combat_f01.fox2` (radius, lostSearchRadius, memberCount, isReinforcePoint) | 11,865 in 858 sets | yes (fox2) |
| Guard targets | `TppGuardTargetData` (aim points, member count, radius) | 1,115 | yes |
| Cover points | `TppCoverPointFileTransform` → cover point file; GZ `TppCoverPoint` (left/right/up open, standable) | GZ 306 | GZ yes; TPP's file: no |
| Soldier locators | `TppSoldier2LocatorParameter`; GZ `TppHumanEnemyLocatorParameter` (route ids, eye ranges, life, squad, guard point) | 9,991 / 663 | yes |
| Cameras, UAVs, searchlights, noise areas | `TppSecurityCamera2LocatorParameter`, `TppUavLocatorParameter`, searchlight parameters, `TppNoiseArea2` | | yes |
| Nav mesh | `.nav2` per block, `.nta` per base | TPP 1,628 / 163 | no |
| Rails `.frl` | `<base>/route/*_route_f01.frl` | 184 | no (not patrol routes) |
| Radio and speech | `.spch` (CpRadioSeqCommon, conversations), voices in `.sbp`/`.wem`, subtitles `.subp` | | no |

Route node coordinates are world space, so real patrols only make sense on the real terrain (Stage 4). Until then
they can be drawn and walked on a flat test area as a debug view.

## 4. Revenge (enemy preparedness)

This is fully visible in Lua and maps straight onto the body groups built on 2026-12-19:

- Points per event: headshot knock-out 5 HEAD_SHOT; kill or knock-out 5 stealth or combat (by player phase), +10
  NIGHT_C at night; fulton seen 15 FULTON; smoke 15 SMOKE; vehicle kill 10 VEHICLE; spotted at night 15 NIGHT_S;
  sniper noticed 30 LONG_RANGE; comrade woken from tranq 5 TRANQ. 100 points per level.
- After a mission, the winning tendency (stealth or combat) gains 25–50 and the other decays; everything else
  decays 10, then 50, per mission.
- What each level fields: helmets 10%→100% (HEAD_SHOT 1–10 steps); NVG 25/50/75% at night; gas masks 25/50/75%;
  soft armour, shotguns or MGs, shields, heavy armour, reinforcement calls (COMBAT 1–5); cameras, decoys, mines
  (STEALTH); gun lights (NIGHT_C); snipers and missile soldiers. NVG, gas mask and helmet are mutually exclusive.

## 5. Reinforcements, radio, life states

- Reinforcements: the engine asks, Lua streams a block in and nominates a vehicle plus up to four soldiers, then
  the engine brings them in. Types: none, east/west APC, APC with rocket/cannon, east/west tank, helicopter.
- The engine reports what happened and Lua reacts: Dead, Unconscious, Dying, HeadShot, ComradeFultonDiscovered,
  SleepingComradeRecovered, SmokeDiscovered, AntiSniperNoticed, CommandPostAnnihilated, burglar alarm, Holdup,
  Interrogate, Fulton.
- Interrogation: the engine asks, Lua picks the line (intel, revenge facts), the engine plays it.
- Life states: normal, sleep, faint, dying, dead.

## 6. Animation

- TPP `Soldier_common.mtar`: 1,345 clips (167 loop), plus `npc_human_common` 210 and `Soldier_10240` 79; GZ
  `SoldierGz_layers.mtar`: 1,160. All are in `Soldier2Common.fpk`.
- **Clip names are hashed.** Grouping them into behaviours (patrol, suspicious look, search, aim, fire, reload,
  cover, being held up, CQC, sleep, wake, radio, carry, hit reactions) needs a name dictionary. The community
  MtarTool dictionary (mgsv-lookup-strings, no licence, data only) is the obvious one, and the mount's
  `MOTIONCAT_DICT` already accepts it. **Downloading it needs the owner's approval.**
- The motion graph (`Soldier2_layers.mog`) has no strings and no reader; we don't need it, because s&box plays
  baked clips by name.
- GZ's action script names (`ActionTppSoldier{Basic,Attack,Damage,Down,Grenade,Holdup,Knife,Ladder,NewCqc,Push,
  Radio,SearchLight,Turret}`) give the C++ behaviour modules, which is a useful checklist.

## 7. The s&box side

- **Movement:** `Scene.NavMesh` builds at run time (`Generate`, agent height, radius, step, slope) and
  `NavMeshAgent` does `MoveTo`, `Stop`, `MaxSpeed`, `Acceleration`, `Separation` and link traversal. We generate it
  from the loaded geometry; the game's `.nav2` isn't needed.
- **Animation:** `SkinnedModelRenderer` with `UseAnimGraph = false` plays a baked sequence by name (`Sequence.Name`,
  `Looping`, `PlaybackRate`, `Blending` for a cross-fade). One clip at a time, so no layered blend tree: upper-body
  aim over walking has to be a single combined clip, or bone overrides (`SetBoneTransform`) for head and aim.
- **Sight:** cone and band checks in code plus `Scene.Trace.Ray` for occlusion.
- **Hearing:** s&box has no AI hearing, so the mount adds a noise bus: an event with a position and a noise class,
  checked against §1's ranges by weather.
- Sandbox limits already known (no `Parallel` or `Task.WhenAll`): the brain ticks on the main thread, cheaply.

## 8. Gaps (what has to be approximated)

| Unknown (C++ only) | Plan |
| --- | --- |
| How fast the notice meter fills per band, and how stance, movement, light and camo combine | Rates per band, tuned against the real game; camo thresholds from §1 |
| Phase timers (alert → evasion → caution → sneak) | Measure in the game (a stopwatch run by the owner, or Infinite Heaven's debug display) and record them |
| Which actions make which noise class | Table from community knowledge, then checked in the game |
| Search patterns, cover choice, flanking, grenades | Built on combat locators and guard targets (real data), GZ combat parameters as the starting tuning |
| Hold-up resistance and bluffing, CQC reactions, waking comrades | Behaviour copied from observation; ability levels as multipliers |
| Radio and speech | No `.spch` reader: text cues or the subtitle lines at first, voices later |
| Ability levels (low/high/sp) to numbers | Simple multipliers |

None of this blocks the plan; each item is a tuning number to match against the real game, not a missing system.

## 9. Scope: NPCs, not the game

This is a mount, so the aim is MGSV soldiers you spawn in s&box that **behave like MGSV soldiers**: they see and hear
you by the game's own rules, get suspicious, check it out, raise the alarm with the soldiers around them, fight,
search, give up, and react to hold-ups, CQC, tranquillisers and bodies. It is not a rebuild of MGSV's mission
systems.

**In scope** (all on spawned NPCs, any map):

- Perception from the real tables in §1: the four sight bands, day/night/weather, camouflage, hearing by noise class.
- The notice step ("?"), turning to look, walking over to check, going back to where they were.
- Alert states (sneak, caution, evasion, alert) held by the NPC itself. Soldiers near each other share them: an
  automatic local group (nearby spawned soldiers of the same faction), with no command-post object to set up.
- Combat and search: cover found on the fly, placeholder firing until Stage 5 weapons, search at the last known
  position, then standing down on the phase timers (§11).
- Reactions: hold-up, CQC (grab, throw, choke), sleep / faint / dying with the real recovery times, waking a
  sleeping comrade, finding a body and raising caution.
- Idle behaviour: standing in place, or wandering near the spawn point using the relaxed clips.
- Equipment stays as it is now: the body groups chosen in the spawn menu.
- **UAVs** (owner decision 2026-12-19: some carry guns). A spawnable enemy UAV that hovers over a fixed area, watches
  with its own sight cone, raises the alarm for nearby soldiers when it sees the player, and fires its machine gun if
  it is an armed model. Placement data exists (`TppUavLocatorParameter`, 1,960); its sight numbers are C++ and get
  approximated from the observe/searchlight sets in §1. Its model comes from the props or vehicle data (check which
  in 3e).

**Out of scope** (the game's mission layer; §2–§5 stay as reference only):

- Command posts, route sets, shift changes, reinforcements, radio networks, interrogation intel, security cameras,
  phase music.
- The revenge system (it works across missions; equipment is already a body-group choice).
- Real patrol routes (`.frt`). If wanted, NPCs placed on Stage 4 maps could walk their real routes later, as an
  optional part of Stage 4. Not part of Stage 3.

## 10. Proposed sub-stages

Each one stops for the owner's s&box test and approval.

| Stage | What | Test in s&box |
| --- | --- | --- |
| **3b** See, hear, check it out | Sight bands, weather, camouflage, hearing (a noise bus with the real ranges), the "?" step, turning and walking over to look, returning. Idle or wander. A flat test map with cover boxes and day/night/fog toggles | Walk around a spawned soldier: he notices at the right distances (shorter at night, in fog, crouched), investigates a thrown noise, goes back |
| **3c** Alert, fight, search, squads | The four alert states (MGSV phases and timers), shared with nearby soldiers; combat sight; the engine's engage/search/return loop underneath; squad tactics: a leader, cover finding, suppressing fire, flanking, fire discipline (no more than two firing at once, never through a friend), grenades if the clips allow; placeholder firing until Stage 5 | Get spotted by one of four soldiers: all react, the squad takes cover, suppresses and flanks, loses you, searches, then relaxes |
| **3d** Reactions | Hold-up (hands up, lie down), CQC reactions, sleep / faint / dying on the real timers, waking comrades, finding bodies | Hold one up; choke one out; a comrade finds or wakes him and goes into caution |
| **3e** UAVs | A spawnable UAV: hover and patrol a fixed area, sight cone, alarm to nearby soldiers, machine gun on armed models (placeholder hitscan until Stage 5), shootable | Spawn one near soldiers: it spots you, they go to alert; an armed one opens fire |

## 12. How the official mounts compare (2026-12-19)

A read of Facepunch/sbox-mounts (58c0896), for scope only; no code is taken from it. The engine's combat NPC
(`BaseCombatNpc`) gives a Titanfall-2-grunt loop almost for free: react, engage, search the last known position,
return to post, call out to allies. Stealth depth (graded notice, sight bands, noise classes, investigation, body
discovery, search sweep) is custom in every mount that has it: Overgrowth's guard spends about 800 lines on it,
which is the size of 3b. Squad tactics at Half-Life-grunt depth (leader, cover, suppression, signals, fire
discipline, grenades) are another 600-1,000 custom lines, and the owner wants them in 3c. No official NPC plays
baked clips without an animation graph: they build a small graph at run time, which is how they aim and look.
3b works with baked clips; the run-time graph is being researched before 3c needs aiming.

## 11. Animation names and phase timers (settled 2026-12-19)

- **Clip names:** the owner approved the community MtarTool dictionary. It is in `Assets/dictionary/mtar_dictionary.txt`
  (same pinned commit as the other dictionaries, recorded in `Assets/dictionary/SOURCES.md`). Measured with
  `MOTIONCAT=1 MOTIONCAT_CLIPS=Soldier MOTIONCAT_DICT=...`: it names 1,637 of 1,638 TPP soldier clips and all 1,160 GZ
  soldier clips. Names follow `<body>_<stance>_<action>_...` (stance `s` stand, `q` crouch), and the action parts map
  onto behaviours: `pat`/`patwlk` patrol, `ntc` notice, `chk` check, `dscvr` discover, `rdy`/`rdywlk` aim, `cov`
  cover, `atk` attack, `hdu` hold-up, `trq` tranquillised, `slt` sleep, `ckn`/`cke` choke, `blow` knocked down,
  `dm`/`sdm` damage, `die`/`dy` dying, `thw` throw, `run`/`dsh` run and dash.
- **Phase timers:** the owner chose community estimates over measuring. No source gives exact figures; players put
  alert at about 1.5–2 minutes after contact is lost, then an evasion search of the last known position, then caution
  before sneak. Defaults: alert holds 90 s after losing the player; evasion searches for 60 s; caution lasts 120 s
  before sneak. All are tunable. Before 3c, read GZ's `TppEnemyDefaultParameter.fox2` (threat levels per phase):
  any real value there replaces these estimates. Sources: GameFAQs threads on alert duration
  (https://gamefaqs.gamespot.com/boards/718564-metal-gear-solid-v-the-phantom-pain/77297549), a gameplay critique
  (https://rexzakel.wordpress.com/2024/09/28/metal-gear-solid-v-gameplay-critique-the-impact-of-slow-guard-a-i/).

## Decisions for the owner

All settled on 2026-12-19: the dictionary download (approved, done), phase timers (community estimates, §11), and
UAVs (in scope, 3e). Still open: **Survive.** Its zombie AI is different. The recommendation is to keep 3b–3e
TPP/GZ only and do Survive separately.
