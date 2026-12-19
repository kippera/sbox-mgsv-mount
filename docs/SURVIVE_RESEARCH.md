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
- **S3 Animation:** a Survive MotionCatalog (SsdPlayer, zombie variants, kaiju, the creature rigs); idle on spawn, ragdoll on damage.
- **S4 Maps:** Dite/afgh, Africa (mafr/spfc/ssav) and the base camp, using the TPP map stage's approach when it exists.
- **S5 Weapons / S6 Vehicles+mecha:** melee/bow/spear, walker gear, turrets, Destroyers. These follow TPP stages 5 and 6.
- Optional: a Survive name supplement for the ~23k unnamed hashes (mostly textures). It is cosmetic.
