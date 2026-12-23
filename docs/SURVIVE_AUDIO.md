# Metal Gear Survive audio notes

Research notes for the creature sounds (step 1 of Survive audio). Everything here was read from the installed game's
own files with the offline probe (`SKIP_BUILD=1 GAME=survive SOUNDS=1 tools/verify.sh`); no audio leaves the game
folder.

## Packages

- Sound lives in `.sbp` packages (SBPL): a parts table (`bnk` Wwise bank, `sab`, `stp` streamed wems) at the start.
  227 packages in the archives; 147 are creature/effect banks under `/Assets/ssd/sound/asset/` (unnamed ones included).
  Voice (`vox_*`) and music (`ssd_bgm*`) packages are left out. Some packages are 16-byte stubs (a parts table with
  no parts): skipped.
- The mount reads a package a slice at a time (`IRangeArchive.ReadRange`): QAR layer 1 is an 88-byte periodic
  keystream, layer 2 a linear-congruential key (`k = step + 48828125 * k`) that is jumped ahead by composing the affine
  step by squaring (`QarCrypto.JumpLayer2Key`). The probe compares 48 slices against whole reads: 0 differ.
- Index (one pass over the 147 packages, ~40 ms): 42,109 hierarchy objects, 4,357 events, 8,262 wems; ~4.1 MB of
  hierarchies held, ~4.3 MB read in all.

## Wwise bank version 118 (Survive) against 88 (MGSV)

- Sound object: plugin id u32, then stream type **u8** (v88: u32), then the source (wem) id: the source id is at
  body + 5 instead of + 8. Plugins: 0x00010001 PCM, 0x00020001 IMA ADPCM, 0x00040001 Vorbis; others (0x00650002 ...)
  are synthesised sources with no media.
- DIDX entries are 12 bytes (id, offset, size); the `stp` part also lists streamed wems (preferred: its RIFF header is
  read at play time).
- **Containers are split across banks.** The same object id is defined in several banks; each definition lists only
  the children that bank holds, and a switch's cases may name nodes from other banks (switch 193971201 in
  `common_bank_01` lists one child but six cases). 10,011 ids are defined more than once. The player merges every
  definition's children, playlist and cases (`SoundLibrary.Definitions`).
- Child lists are found, not walked to (the parameters before them vary in length). v118: the first count whose ids
  are audio nodes (an actor-mixer id is the parent, never a child), and whose layout after it ends the object exactly:
  switch: u32 case count, (value, u32 n, n ids) each, then u32 count of 14-byte node parameters; random/sequence: u16
  playlist count, (id, s32 weight) each. Failing that, the same layout with ids of any kind (children in banks not
  indexed, or an empty list). Every switch (366), random/sequence (7,994) and layer (285) container is laid out.
  v88 keeps the mount's original rule (first 1-600 ids all known nodes), so the MGSV voice probe is unchanged.
- Random/sequence: mode byte two before the list (1 = sequence), flags byte one before (bit 3 = continuous: the
  whole playlist plays, e.g. a footstep's heel then toe).
- Switch: 10 bytes before the list: group type u8 (0 switch, 1 state), group id, default value, a validation byte.

- A node's settings (`WwiseNodes.ReadLater`, for the levels' background sound; checked by where 33,956 of 33,998 nodes end):
  override effects u8, effect count u8 (then bypass u8 and 7 bytes each), override attachments u8, bus u32, parent u32, flags
  u8; properties: count u8, ids, then 4 bytes each (0 volume, 2 pitch, 3 low pass, 0x3A loops as an integer, 0 for ever);
  ranges alike with a low and a high; positioning u8 (bits 0 and 3 both set: 3D flags u8 and attenuation u32 follow);
  sends u8 (bit 3: 16 bytes follow); 6 bytes of voice limits; state groups u32 (id, u8, u16 count of 8 bytes); curves u16:
  parameter u32, kind u8, how it adds u8, target **u8** (v88: u32), id u32, scaling u8, u16 count of 12-byte points; u32.
  An attenuation maps **seven** kinds to its curves (v88: five).

## Motion events

- Compact `.mtar` clip entries point at an EvpHeader (`kapuragu/FoxEngineTemplates` `anim_common.bt`). Sound units
  are named "sd" (StrCode32); "fx" (effects) and "vo" are skipped for now.
- A sound unit is one-shot at a frame. Ints `[2 or 6, wwiseEventId]` with a locator string: a Wwise event at that bone
  or locator. Or one int with `[locator, animEventName]`: a SoundDaemon anim event.
- Locator and bone hashes are both StrCode64, so a locator naming a bone matches it directly; `CNP_*` and the human
  foot locators are mapped to bones by name hints (`MotionEvents.BoneFor`). No match: the creature's root.
- Anim events: `/Assets/ssd/sound/scripts/motion/setup.lua` registers 11 (FOOT_GROUND_L to `Ref_P_Fs_Ground_L` ...).
  The soldiers' own (`/Assets/ssd/sound/scripts/chara/SoundTppSoldier.lua`): FOOT_GROUND_L/R and FOOT_LEAVE_L/R to
  `sfx_E_Fs_Grd_L/R`, `sfx_E_Fs_Lev_L/R`, RATTLE_SUIT to `sfx_E_Rtl_Suit`, CHEST_GROUND to `sfx_E_Chest_Grd`. Survive's
  wanderers are soldiers underneath, so theirs go that way, picked by `soldier_type_switch` (zom, zmb1, zmb2, zmb4,
  zmb5, zmb6, zmbseth, zmb10 ...), then `soldier_foot_switch` (surface and step: `SOILA_wk`, `SOILA_rn`, `SOILA_wkc`,
  `SOILA_dh`, `ROCKA_wk` ...; 150 values, default `SOILA_rn`).
- Offline totals: 89 creature clips, 74 with sound events; 1,196 postings (787 anim events); 9 past a cut clip's end
  dropped; 118 distinct events resolved; 492 sounds decoded (478 PCM mono, 10 Vorbis, 3 PCM stereo folded to mono,
  1 IMA ADPCM), 291 s of audio, 0 failures. Two events posted by the Shell's walk (2507562407, 156897818) are in no
  bank; three events play only synthesised sources.

## Playback in s&box

- `CreatureSoundLoader`: banks indexed on a worker the first time a creature is heard; wems decoded on up to two
  workers (a creature's whole repertoire queued when it is first heard); `SoundFile` made on the main thread, cached.
- `CreatureSounds` (on every Survive creature with an idle): watches each renderer's sequence name and time, fires the
  events passed since the last frame (loop wraps, restarts, rate all follow from the playhead), at the bone's offset
  from the creature's root as posted, then following the root (an s&box sound handle with a parent is placed at the
  parent's transform times its local transform every tick, so a world position alone is lost). Nothing is networked:
  each machine fires from its own renderers, which already play the same clips from the creature's synced state. A
  chain's segments (the Lord of Dust) share one model and clip, so only one of them posts. Variant picks are seeded
  deterministically (FNV-1a, not .NET's per-process string hashes) by creature, clip, frame and pass of the clip
  (counted on each wrap or restart), so machines that watched the same passes pick the same footstep or groan.
- Remounting: the indexed banks belong to the mounted archives; after a remount they and their decoded sounds are built
  again from the new ones.
- Limits: 24 creature sounds at once, 4 per creature; nothing beyond the size class's hearing distance; nothing on a
  dedicated server.

## Names

Event and switch names are FNV-1 (lower-case) hashes. Names for debug output come from the wwiser-utils list for
Metal Gear Survive (bnnm/wwiser-utils `wwnames/Metal Gear Survive (PC).txt`, 7,298 names), kept locally in
`Assets/dictionary/local/survive_wwnames.txt` (git-ignored) and embedded only when present at build time. Nothing
depends on it.

## Not done

Weapon, impact, explosion, ambience and music sounds; voice banks; particle effects ("fx" events); the ground's
surface for footsteps (always soil); continuous containers play their list together rather than in sequence.
