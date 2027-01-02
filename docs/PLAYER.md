# Playing as an MGSV character

Spawn **MGSV Character** (spawn menu > Entities > The Phantom Pain) to become Snake or anyone else from the games, with
his moves, stances, HUD, weapon select and items, all read at run time from your own copies.

This is `Player/*.csx`: scripts, not part of the mount's assembly, because they use Sandbox's own player, inventory and HUD,
which a mount can't. The build packs them into the mount, and `Code/Player/PlayerScripts.cs` hands them to s&box as one file
when a Sandbox game starts. The host loads them and s&box sends them to whoever joins; everyone still needs the games and the
mount to see them. They were a separate addon until 2027-01-02: if you have that one (MGSV Player), remove it, as only one of the
two can be loaded. Where a section says nothing was seen in s&box yet, that was so when it was written.

## The body

- **MGSV Character** on Sandbox's spawn menu opens a chooser. It lists the player outfits,
  main characters and Mother Base staff the mount serves, from both games, with a search box.
- Picking one swaps your Citizen for that body:
  - It is animated by the mount's run-time graph (`soldier.ag`: idle, walk, run, crouch idle, head look), or by
    its baked clips if the graph won't load.
  - It turns the way it moves, as in the game. In first person it faces where you look.
  - The camera sits over the right shoulder in third person. Sandbox's view key still switches to first person,
    where mount guns show Snake's arms.
  - The pace is MGSV's: a run by default, a dash on Run (shift), slow crouched movement on Duck (ctrl).
  - What you hold sits in the body's hands (`SKL_023_RHAND`, with the grip the mount's soldiers use; left-hand
    items on `SKL_013_LHAND`). Firing turns him and the gun to your aim for a moment (not what is swung: melee,
    fists). Take a mount gun from the spawn menu (the mount's weapons) to hold one.
  - Mother Base's staff, whose bodies have the soldiers' ready stance and aim sheet, hold a gun up in the ready
    stance and aim it where you look, as the mount's soldiers do.
  - The body carries the game's hit areas, so Sandbox's guns and melee still hit him. Footsteps play from his stride.
- **Back to normal** on the chooser puts the Citizen, camera and speeds back.
- Close the chooser (or Escape) to remove the spawned entry; it goes on its own after 10 minutes.
- Dying keeps your choice: you respawn as the same character. While dead the camera circles your corpse (Sandbox's
  own death camera looks for a `pelvis` bone, which the Fox skeleton doesn't have).
- Network-safe: you ask the host through the entry you spawned, and the host puts the character on your player and
  remembers your choice for your next life (by Steam account, so across a reconnect, and passed on to the next host
  when the host leaves). Every machine builds the body itself (every player needs the games and the mount); a machine
  where it won't load shows that player as the Citizen. Tested mainly solo: two players not yet seen.

## Controls as an MGSV character

With a body the mount serves Snake's moveset for (`player.ag`: Snake's outfits, the main cast and the staff in The
Phantom Pain and Ground Zeroes):

| Key | What it does |
|---|---|
| Move (WASD, left stick) | Run, at Snake's pace. A light stick tilt walks. Facing where you look (first person, or using a gun) a held gun moves at the ready paces each way. |
| Run (shift) | Dash. From a crouch it stands him up into a run. In first person he dashes only pushed straight ahead, and not while using a gun. |
| Walk (alt) | Slow walk, standing or crouched. Not while the physgun or toolgun is out: they use Alt themselves. |
| Duck (ctrl), tap | Crouch, or stand from a crouch. From prone, up to a crouch. |
| Duck, hold (0.3 s) | Lie down. From prone, stand up. |
| Duck while dashing | Dive: he throws himself along his run and ends up lying down. |
| Jump (space) | No jump: MGSV has none. Prone, Jump held with a push to his left or right rolls him over that way. |
| View key | First or third person, as in Sandbox. |
| Use (E), by an enemy soldier | Close combat: grabs him from behind, throws him from anywhere else. |

Holding a soldier, the keys are on screen: Use held chokes him out, Use pressed puts the knife to his throat, Attack throws
him down (or kills him, with the knife out), Jump lets go. He walks backwards, turning his back to where you push. What he
carries is put away meanwhile, and first person goes to third till it is over. The mount does all of it
(`MgsvSoldier.Cqc.cs` there); here `CloseCombat()` plays Snake's half.

Prone, he turns on the spot to where you push and crawls once he faces that way, as the game's crawl only goes
forward. In first person or while using a gun he faces where you look; there a gun crawls any way, and without a gun he
only crawls forward.

In a cardboard box (Snake's of The Phantom Pain) it is the same but for the dash, the roll and aiming, which there are none
of, and the dive: Duck with Run held. See *Items*.

Sandbox's own crouch-on-hold and jump come back with **Back to normal**, or on a body that has no `player.ag`, which
keeps Sandbox's controls.

## Stage 2: prone, crawl, dash, dive

- Snake's moveset from the mount's player graph (`player.ag`). If it won't load, the soldiers' `soldier.ag` is used, then the
  baked clips, as before.
  - Stand, crouch and prone, each still or moving, unarmed or with a gun ready.
  - The game's own move between stances when standing still.
  - Each gait at the pace its clip's feet keep: run 190, dash 343, walk 49, crouched 129 and 29, crawl 55 in/s. Ready
    with a gun: 172 ahead to 129 back standing, 143 to 89 crouched, 48 to 34 prone.
- Stances on Duck (above). His height follows the stance: 72 in standing, 36 crouched, 20 prone, eased so the eye and
  camera don't snap. He only gets up where there is room: crawl out from under a table first. The shoulder camera rises
  as he gets low.
- The dive from a dash (ending prone; in The Phantom Pain, a fall clip if it carries him off an edge), the prone roll,
  the dash's skid to a stop when you let go of the stick after a real dash (from where you let go), and fall and land when he walks off a ledge. The dive,
  the skid and the roll carry him as far and as fast as their clips' feet do, from the mount's measurements of each
  (The Phantom Pain's dive: 211 in over 1.8 s; Ground Zeroes': 200 in over 1 s).
- Using a gun (firing, or holding right mouse) aims it where you look with the game's aim sheet for that kind of
  weapon (*How each weapon is held*, below).
  Standing or crouched, from the spine up (yaw ±90, pitch ±75). Lying still, the prone sheet: he doesn't turn but
  rolls onto his side or back to point it all the way round (pitch 75 up to 30 down); crawling, the gun turns to your
  aim in his hands. Needs mount 6802ef8 or later; an older mount aims everything with the rifle, and nothing prone.
- The mount's NPCs see and hear his stance: the host puts the mount's `MgsvStealthProfile` on him, and his stance is
  synced from his machine (prone is seen at 0.3, and crawling is as quiet as crouch-walking). Without it (no mount,
  or one whose types scripts can't reach) he plays the same and the NPCs see him by the controller's duck; the
  console warns once.
- Seats, noclip, swimming and ladders take over as in Sandbox: he stands up when one starts (in a seat or noclip at
  once, otherwise if there is room). Leaving one where he doesn't fit standing, he crouches or lies down, whichever
  fits. The NPCs see him standing while he is seated.
- In water he swims at the depth he would standing (over about 50 in), so he can lie or crouch in a shallow stream. He
  won't lie down or crouch where the water would cover him (about 19 in deep prone, 35 in crouched). Covered all over,
  he swims and stands up.
- Network-safe, as the body is. The owner decides the stance, the facing and the moves. Every machine sizes his hull and
  lays the body the same way, so a lying player's hit areas match everywhere. Tested mainly solo: two players not yet
  seen.

### Sitting

- **In the game's vehicles** he sits as the mount says for each seat (`MgsvVehicle.PlayerSeat`): the graph's `seat`, his
  origin on the chair.
- **In any other chair** (Sandbox's, one built onto a contraption, another addon's `BaseChair`) he takes one of the same
  loops, moved so that his hips are on the seat (`SitInChair` in `MgsvCharacter.csx`):

| Chair | How he sits |
|---|---|
| Any with a chair pose | `sit_ride`: upright, hands in his lap, legs out ahead of the seat |
| The driver's seat of a Sandbox vehicle (the buggy) | `sit_truck`: hands at the wheel, feet by the pedals |
| With a floor pose (the shopping trolley) | `sit_rear_l`, low: a squat, as the game has nobody sitting on a floor |
| With the standing pose | Standing, as before |

- The height comes from the chair's `SitHeight` and the length of his legs, so tall bodies and children sit right too. A
  resized chair resizes him with it, as it does the Citizen. Every machine works it out for itself: nothing new is synced.
- Ground Zeroes' graph has only the mounted gun's seat (`sit_gun`), so those bodies sit with their hands held out before them
  in all of these, the buggy's wheel too. Bodies with no `seat` in their graph (Survive's, an older mount's) stand in a chair as before.
- Where the chair lets weapons stay out (Sandbox's do, unless they are linked to something they drive), the gun rests in his
  lap and he aims it from the waist up, as on his feet: 90 degrees each side, beyond that it turns in his hand.
- Sandbox's vehicles lean their driver's body over the wheel just before the bones are animated, about a bone ours hasn't.
  While he drives one, and the frame after, he is placed again right after that, by a hook of the scene's (`PlaceLate`).
- Your own look is seated by Sandbox, as the Citizen.

Known gaps in sitting:
- Nothing of it has been seen in s&box yet: the places were measured and drawn offline, on Sandbox's ten chairs.
- A Ground Zeroes body still stands in the game's vehicles, except at a mounted gun: its graph has no other seat.
- One seat height does for every chair, so he can be about 1 in into a hard one or 3 in above it, more on one not made to
  Sandbox's measure. His feet hang on most, as the Citizen's do.
- Backs differ: he is up to 2 in into the car seat's back, and the giant with the pack about 4 in. At the buggy's wheel the
  giant is about 5 in into the seat's back: further ahead his boots would go through the front.
- Sandbox's office chair has its seat about 12 in too low for its model as measured, so he may sink into it, as the Citizen would.
- At the buggy's wheel his hands are 3 to 5 in off the rim, and neither they nor his feet follow the wheel and pedals: the
  mount's graph has no such reach. In first person the view leans about 5 in further ahead than the Citizen's.
- On a floor pose on flat ground his boots go about 2 in into it.

### How each weapon is held

`Player/MgsvHolds.csx` says how each thing is held, as one of the player graph's `weapon` values, which pick its poses:

| Value | What | On a graph without it |
|---|---|---|
| `rifle` | Assault rifles, sniper rifles, grenade launchers, and anything unknown | |
| `handgun` | Handguns, Sandbox's pistols, toolgun, physgun and camera | (an older mount) as a rifle; the camera with his arms down |
| `smg`, `shotgun`, `machinegun`, `missile` | Submachine guns; shotguns; light machine guns; rocket and missile launchers | `rifle` |
| `throw` | Grenades, magazines, C-4, mines, decoys: all that is thrown or put down | `handgun`, not aimed |
| `shield` | Ballistic shields, on the left arm | `handgun`, on his feet with its aim sheet held straight ahead |

- **Today's mount has only `rifle` and `handgun`**, so long guns still look alike until its graph gets the others. The console
  lists what each body's graph has (`this body's moves: weapons ...`), and the scripts send a value once it is there.
- Which one a thing is: the mount's own word (`MgsvEquipInfo.Hold`, once it has it), else its category and prefab group,
  else its `HoldType` (Sandbox's weapons). Decided once per weapon and graph, on every machine alike.
- What isn't a gun never takes the rifle's ready stance. A grenade stays as gripped in his hand: he turns to where you look
  while the button is held (and 0.4 s after, also if a gun comes out in that time), without pointing it like a pistol. The camera, toolgun and physgun are pointed:
  they have a grip and no stock, so he has them low as a pistol and raises them in both hands.
- Each value also turns the thing in his right hand (`MgsvHold.Turn`), so that it lies level and straight ahead in the middle of its
  aim sheet. These are measured offline on Snake from the poses the mount has been asked for. For the long guns today's rifle
  sheet is up to 5 degrees off them. The soldiers' graph keeps the soldiers' grip.

Known gaps in how weapons are held:
- Nothing of it has been seen in s&box yet (checked offline only).
- The mount's aim layer may lose part of the sheet's turn at the waist: a pistol would point about 17 degrees right of the aim,
  and less far round than you look. That is the mount's to fix. Bullets go where you look all the same.
- No throwing motion until the graph has `throw`, whose `aim` draws his arm back.
- A shield with today's graph is held out in both hands and turns only with his body.

Known gaps in stage 2:
- Nothing of stage 2 has been seen in s&box yet: it was checked offline only (the Breen check and a C# compile).
- The prone height (20 in), the hold time for prone (0.3 s) and the crawl's turn rate are guesses, to tune in game.
- Prone, his hull is still an upright box as wide as standing (16 in), not a lying one: he fits where a 20 in box
  fits, and his head and feet can poke into walls.
- Walking off a ledge while prone plays no fall or land: those clips are standing ones.
- No jump at all, so no hop out of the water at its edge. Climbing and vaulting don't exist yet.
- No firing or reloading poses on the body (the first-person arms have them), and no cover or carrying.
- Bodies without `player.ag` (Survive's, non-humans) keep simpler moves: Sandbox's crouch and jump, no prone.
- Getting up while stuck under something low after **Back to normal** can leave the Citizen's crouched hull poking into it
  until he moves out.
- The corpse on death may not go limp. In a seat he starts from how he sat. The first pick of each body may hitch while the mount
  builds it and its graph.

## Choosing a character

Spawn **MGSV Character** from the spawn menu and a full-screen menu opens. It is built from the iDroid's own
pieces as the mount serves them: its blue backdrop, its tabs, its record tiles and tile cursor, its scroll bar and
its page arrows.

**Tabs.** Along the top are the kinds of character, named with the game's own words where the mount has them:

- **You**: your own look (only when a Snake body is mounted), *Your head on a uniform* (only when the mount has
  bodies without their heads, see below) and *Back to normal*.
- **Uniforms**: Snake's outfits, in the same order as the game's outfit list, under the game's own sub-headings
  (camo, sneaking suits, battle dress, special, naked).
- **Avatar**: the avatar body.
- **Diamond Dogs staff**: Mother Base staff, split into fatigues, combat gear, researchers, Snake's suits on staff,
  bonus suits and the rest.
- **Characters**: one heading per person (Ocelot, Miller, Quiet, Huey and so on).
- **Enemy forces**: the soldiers of each army, plus the Skulls.
- **Ground Zeroes**: the bodies from the Ground Zeroes mount, if you have it mounted.

Each tab shows how many characters it holds. Tabs with nothing in them are left out. The arrows at each end of the
strip step through the tabs (while searching, only through the tabs with matches). The menu opens on the tab of the character you are now (Uniforms if you are none).

**Tiles.** Each character is a big tile with a picture, its name and its file name. When a whole group's names start
the same way, the tile shows only the part that differs; the full name is on the preview and in the tooltip. The
character you are now has the iDroid's tag in its corner and a gold name. Click a tile to become that character.

**Pictures.** Where the game has a picture of the character, the tile shows it, as the mount finds it (mount 6568b77
and later): the R&D suit swatch for Snake's outfits and the staff wearing them, Quiet's suit swatches, the cast's
Mother Base photos, the staff photo of the face a body wears, a name plate, Chico's photo. Every other tile shows a
head-and-chest picture of the model, made in s&box when the tile scrolls into view.
Making a picture of a model that isn't loaded yet means loading it, which freezes the game for up to a second and keeps
the model in memory for the rest of the session. So the menu limits this: one picture at a time, the one under your
mouse first, never while the mouse is moving, with a pause twice as long as the last load before the next one, and at
most 30 new loads per session. Models that are already loaded (the one on the preview, the ones players are wearing)
only cost a quick render. A host with other players connected loads none on its own, because the freeze would hit
everyone; there, and once the 30 are used up, a tile without a picture says *Point here to see this one*, and resting
the mouse on it loads it into the preview and then makes its picture. Each picture is saved (as a PNG in the game's
data folder, `mgsv_chooser/shots1/`), so it is only made once on your machine and later sessions read it back without
loading the model. Your own look's picture is made fresh each time you open the menu.

**Preview.** On the right is a large live 3D view of the character under your mouse (or the one you are now). The
model stands idle and turns slowly. Below it are the name, the tab and group it belongs to, its file name, and which
game it comes from.

**Keep my own head.** A switch under the preview, *ON* or *OFF*. While it is on, picking a tile gives you that body with
your own head on it, and the preview shows it so (the tiles keep their own pictures). It is remembered while the game
runs, and starts on if you are wearing your own head already. A body the mount has no headless model of keeps its own
head: its tile is dimmed and the preview says so. So does every body if your avatar's model has no head or neck
bone. *Your head on a uniform* on the **You** tab turns the switch on and opens the Diamond Dogs staff
(with only Ground Zeroes mounted, the first tab with bodies). The switch and that tile are left out while the installed
mount has no headless models. The menu asks the mount's list for that each time it opens, which loads no body.

**Search.** Type in the box at the top to filter by name or file name. If the open tab has no matches when you type,
the menu moves to the first tab that does. You can still open a tab with no matches; it is empty and the status line
says so. Clicking tabs or arrows keeps the typing in the search box.

**Back to normal** is a button in the top bar, always there whatever the tab or search (it is also a tile on *You*).

**Close.** Press *Close* or Esc. In multiplayer the host makes the change, as before.

The menu draws at 1920 x 1080 and scales to fit any screen, with bars at the sides on screens wider than 16:9.

Known gaps in the chooser:

- Some bodies have no game picture (soldiers without a table face, a few of the cast); they use a render.
- **Nothing has been seen in s&box yet.** The layout was checked only against an offline mock made from the mount's
  decoded pieces, and the code was checked only by the compile and Breen checks. Not yet tested in s&box: picture
  framing and lighting, whether a new model's materials are ready in time for its first picture, and the preview's
  camera framing.
- The **Avatar** tab has one body.
- *Keep my own head* needs a mount with the headless models (8db1007 or later); with an older one neither the switch nor
  its tile shows.
- With *Keep my own head* on, pointing at a tile without a picture doesn't make its picture: the preview loads the
  headless model, not the body itself.

## Your own look

**Your own look, with Snake's moves** is the first row of the chooser. It appears when a Snake body is mounted. Your own
Sandbox Citizen stays, in the clothes the Dresser put on you, and moves with Snake's moveset. Snake's body is still
built and animated as for any MGSV character, but it is hidden. Every frame its pose is copied onto the Citizen's bones
(`Player/MgsvOwnLook.csx`, MgsvRetarget).

- Controls, stances, paces, the dive, the roll, the HUD and the NPCs' view of your stance are the same as Snake's (see
  the controls above). Your legs are shorter than his (about 0.79), so his graph plays faster while you move, to keep
  your feet with the ground.
- Each Citizen bone turns as Snake's matching bone does, after his T and your A rest are lined up once. Hands and
  fingers keep their roll by the palm. Lengths stay yours.
- The hips and ankles go where his do, scaled to your legs, and the legs bend to reach them, so the feet stay planted.
- Lying down, the hips rise wherever your hips, belly, chest, head, elbows or hands would go through the floor. The
  depth used is the Citizen's own on the side facing down: about 7 in at the chest face down, 6.5 on the back.
- The twist bones of the upper arm, forearm, thigh and calf take their share of the twist, as the Citizen's own
  constraints do. Eyes, knuckles and other helpers ride their parents.
- What you hold stays in the Citizen's hand. The hold bones turn as Snake's hands do, so a gun points where his would.
- Seated or noclipping, the Citizen plays Sandbox's own animations, and Snake's come back when you get up.
- Every machine builds the hidden body itself. A machine without the Snake you chose uses another one it has, and
  switches to yours once it loads (it retries every 5 s for a minute, then every 30 s). A machine with no Snake shows
  you as the normal Citizen.
- If the hidden body turns out not to animate while hidden, the Citizen moves by itself, the console warns once, and
  posing resumes as soon as the body animates again.

Test switches on the player's MgsvCharacter, in the inspector:
- `OwnLookHelpersByEngine`: leave the twist and helper bones to the Citizen's own constraints.
- `OwnLookSkipCarried`: don't pose the bones that only ride their parents.
- `OwnLookHideByTag`: hide the body from this machine's camera by a tag instead of not drawing it.
- `OwnLookTiming`: log the cost every 10 s (on by default).

Two seconds into posing, standing still, the console gives a first report, and again after each switch change. With a
switch on, the report says whether the helpers move under the pose and whether unposed bones follow.

Known gaps and open questions, all to check in game:
- Nothing of it has been seen in s&box yet. It was checked offline only (the Breen check and a C# compile).
- Is a body that isn't drawn still animated? If not, the warning appears; try `OwnLookHideByTag`. Other cameras, such as
  render targets, would still show the hidden body.
- Do the Citizen's own constraints run under the pose? See the report with `OwnLookHelpersByEngine` on.
- Do bones we don't pose follow their parents? See the report with `OwnLookSkipCarried` on.
- Does turning the Citizen's graph off and on reset it?
- Is the gun's roll in the Citizen's palm right? The grip is Snake's, turned for each kind of weapon.
- The head's depth for the floor check is a guess (the head is not in citizen.fbx). Bulky clothes can still clip lying
  down.
- The hull lying down is still the upright box. The Citizen's torso is longer than Snake's.
- A host without the mount keeps Sandbox-posed hitboxes, which stay standing when you crouch or lie down.
- Retrying a Snake that failed to load assumes the engine doesn't cache the failure.
- Is the Citizen object's rotation synced? If it is, the owner and the others both write it.
- The cost per player with several players in your own look.

### Your own head on a uniform

With *Keep my own head* on, you wear any of the mount's bodies as usual (its moves, hitboxes, held things and HUD), with
your own Sandbox head on its neck: head, hair, beard, hat, glasses and mask, of the Citizen or the human avatar
(`Player/MgsvOwnHead.csx`). The choice is stored as `head:` before the body's path, as your own look is `own:`.

- **It needs the mount's headless models** (mount 8db1007 or later). The body is built from the mount's model of it
  without head and headgear, a child of its path (`<body>.vmdl/headless.vmdl`; its graph is the body's own
  `player.ag`). With an older mount you get the plain body, never two heads. `MgsvHeadSwitch` is the one place that
  knows this form; it asks the mount's list (`BaseGameMount.GetByPath`), which builds nothing.
- Every machine copies the head from that player's own hidden Citizen: its materials, tints, skin and eyes, and only what
  it wears on the head. Sandbox tags hats, hair, glasses and the like; an untagged piece counts when all of it is above the
  neck. Necklaces and costumes are told by their height. (Which clothing a piece is can't be asked by a script.) When the
  clothes change, or finish loading, the copy is made again (looked at twice a second).
- An avatar that is a player model in one piece (the Skeleton, Alien and Zombie items: no head and chest of their own to
  show or hide) gives its head too, with its hat and glasses. Its copy is whole, and everything under the neck is shrunk
  to a speck inside the collar, by posing its root bones at a scale of 0.005. It isn't drawn before that has happened. If
  it hasn't after 5 seconds, the log says so and the uniform keeps its own head. What it wears is posed by itself, not
  merged onto that body, so hair with physics doesn't sway there.
- If the avatar changes, the body is built again within half a second.
- The head hangs from the body's head bone, so it follows the look, prone, seats and the camera's first-person hiding.
  Its neck bones turn with the body's neck, to run down into the collar (a frame behind the head).
- Size and place were measured offline on nine bodies. The Citizen's head is drawn at 0.7, because it is a cartoon's; the
  human avatar's at 1. Both are scaled by the body's size, so women, children and giants fit too.
- Your corpse gets your head too: a spare is kept ready on every machine, since the player is gone by the time the corpse
  appears.

On the player's MgsvCharacter, in the inspector: `OwnHeadScale` (times the measured size), `OwnHeadOffset` (inches: ahead,
left, up) and `OwnHeadNeckBends` (off holds the neck stiff under the head). They aren't synced, so a change shows on the
machine it is made on. A player who joins later gets the host's values, though, as with every property of a component.

Known gaps and open questions, all to check in game:
- Nothing of it has been seen in s&box. It was checked by the script checks and by pictures drawn offline from the real
  meshes.
- The engine honours the scale of a posed bone, going by its disassembled code; not yet seen in game. If it didn't, the
  Citizen's neck would hang outside open collars, and avatars in one piece would keep the uniform's own head.
- Round the Skeleton's bare neck bone the game's own neck skin shows as a jagged ring in the collar. The Alien's head is
  bigger than most hats and glasses, which disappear in it.
- Do the eyes and ears keep their rest place when the bones under the head are posed?
- The face doesn't move: no blinking or talking. The Citizen's eyes rest half shut.
- A closed stand-up collar cuts a little into the Citizen's chin. Looking up, a little of the neck's end can show.
- The mount leaves the game's own neck skin below the jaw. The Citizen's neck covers it. The human avatar's doesn't in an
  open collar: the game's skin shows there under a jagged edge, in its own tone, not yours. A wider neck for the avatar
  covers more of it, but comes through the shoulders of the women's uniforms.
- The corpse's head is matched to the dead player by owner, else by nearness and body, a player already gone first. Two
  players not yet tried.
- A necklace is left out. A whole costume with its own head is left out too, and your bare head shows (for the human
  avatar the first man's or woman's head, since the costume hides which one is yours).

## The HUD

While you wear an MGSV body, The Phantom Pain's own HUD pieces replace Sandbox's health and ammo boxes and its red
damage arcs (`Player/MgsvPlayerHud.csx`, one hidden local object per machine). Every picture is the game's,
loaded through the mount from `mount://mgsvtpp/ui/...` at the game's size (72 layout units to the screen's height):

- The weapon box (the game's UI_hud_eqp_body), low on the right and turned in perspective as the game shows it, its
  right-hand side nearer. Back to front: the soft glow, the dark panel, the two brackets on the panel's edges (drawn
  at half size, as their groups in the layout are), and the weapon's own icon (the mount's guns give the game's).
- The weapon's name, upper-cased, top left in the game's font cmn-hud-art-S, and the count as the game shows it,
  magazine/reserve on one line ("30/180") bottom right in cmn-hud-art-M, red when the reserve is spent. The text is
  one picture per glyph from `mount://mgsvtpp/ui/font/...`, laid out with the mount's MgsvHudFonts. A weapon without
  magazines shows what it has left; a bottomless reserve (a weapon with no ammo type) shows no reserve, or, without
  magazines, the box's own unlimited sign. Above 999 a number shows 999+.
- The rounds left in the magazine, as the game's row of rounds hanging under the box's right-hand corner (up to 51,
  three strips of 17), shortening from its far end as you fire.
- An empty hand shows the game's no-use pose: the box faint with its no-use mark. In a seat there is no box.
- The item box, the weapon box's mirror low on the left (as the game's own placement file has it), while one of the
  game's items is in hand, worn or working: its icon and name, how many are left (red at none) or the unlimited sign, and
  under it the game's gauge for its battery or the time left. The weapon box shows the no-use pose while an item is in
  hand.
- The red damage arcs around the middle of the screen, turned towards each hit, fading over 2.5 s. The game has no
  life gauge, so none is drawn.

Where the box sits and how it is turned was fitted to the game's own 1080p captures (the brackets' lines and all 51
rounds of a full row agree to about 1 px), and it agrees with the game's placement file for the box. Other screens
scale it with their height, keeping its distance from the right-hand edge. The box is painted flat into a picture of
its own each frame, then shown through a UI panel with a CSS `matrix3d` (Painter's own transform takes only flat
ones). Two switches on the MGSV HUD object, `BoxTilted` and `BoxPaintedFirst`, draw it flat instead, or without the
picture, if either path misbehaves.

Each of Sandbox's pieces is hidden only once ours has its pictures, so a machine without The Phantom Pain mounted
keeps Sandbox's. The pictures load one a frame the first time the body is on, and the text waits until the mount
answers for its font. Sandbox's hiding of the HUD (its settings, photo mode, the camera) applies to ours too, and its
menus, pickup feed and popups draw over the box.

With the mount's equip facts (mount b3d5743 and later), the mount's weapons show the game's own name in your language
and their damage tag under it: the game's tag picture, red for lethal and cyan for stun and sleep (the tints are ours,
matched by eye), with the game's word on it (DMG, STN, ZZZ). Sandbox's own weapons keep Sandbox's name and no tag.

Known gaps in the HUD:
- The grade tag and the action prompts come from cells of icon sheets, and the suppressor gauge isn't drawn yet. The
  game also dims the box while reloading; ours doesn't yet.
- The mount's glyph advance scales the font's letter spacing with the glyphs; the game doesn't (as the mount lays it, text
  is about 15 % longer than in the game's captures), so the HUD makes good each step from the font's own numbers. If the mount changes its advance,
  that correction goes.
- Without the mount's MgsvHudFonts (an older mount) there is no text; the console warns once.
- The hit arcs' place and timing are ours: the mount doesn't read the game's UI animations.
- Sandbox's pickup feed sits where the weapon box is and can't be moved.
- Nothing of the HUD has been seen in s&box yet: it was checked offline only.

## Weapon and item select

While you wear an MGSV body, the keys 1 to 4 work as The Phantom Pain's do on PC, and Sandbox's own weapon bar
(with its number keys and mouse-wheel switching) is off (`Player/MgsvEquipMenu.csx`, one hidden local object per
machine):

| Key | What it does |
|---|---|
| 1, 2, 3, 4, tap | Primary, secondary, support weapon, item. The arm you don't hold takes out the weapon last chosen there; tapping the arm in hand changes to its next one. An item tap takes it out (or puts it on), and puts it away (or takes it off) again. |
| 1 to 4, held (0.25 s) | Opens that arm's wheel: the view stays put, and the mouse (or the mouse wheel) picks a place. Letting go takes out what is there. Fire, aim, reload and drop wait until it closes. |

What you carry is kept in the game's places: one primary on the hip and one on the back, two secondaries, eight
support weapons and eight items. A weapon picked up into a full arm takes the place of the one you hold there (or the
last one you took out there), which is dropped. The mount's weapons go where the game files them; Sandbox's own go by
kind: its rifles, shotguns and the like are primaries, its pistols secondaries, the crowbar and fists support, and the
physgun, toolgun and camera items.

The pictures are the game's (UI_hud_eqp_layout and the boxes of UI_hud_eqp_body), placed as its layout places them:
the cross of the four arms around the middle of the screen, each arm's own wheel of boxes when held, its pointer, the
lit box brought forward, and the panel for the description. An offline mock of the support wheel at 1080p puts the
boxes, the pointer and the panel within a few pixels of the game's capture.

The words are the game's own, read through the mount in your language (`MgsvGameText`, `MgsvWeaponFacts`): the arms'
names on the cross and at the middle of an open wheel, NONE in an empty place, and, for the mount's weapons and items,
their names, damage tags and the description in the panel. The mount's items (the cardboard boxes, NVG, stealth camo,
the Phantom Cigar, the drugs: spawn them from the spawn menu) go with the items; their boxes show how many are left, or
the unlimited sign. What they do is under *Items* below.

A weapon you drop while wearing the body (or one dropped to make room) isn't picked up again by you until you have
walked away from it: Sandbox's touch pickup would take it straight back from your feet. Sandbox's drop puts its best
item in hand; after a swap the menu puts back the weapon you took.

Known gaps:
- The game's menu font has only Latin letters: in Japanese or Russian the labels on the cross and the boxes are blank
  (the description, in an s&box font, shows).
- The grade tags and the suppressor gauge aren't drawn in the boxes yet.
- Nothing of the menu has been seen in s&box yet: it was checked offline only.

## Items

While you wear an MGSV body, the mount's items work (`Player/MgsvItems.csx` and the three files beside it; without a
body they stay as the mount has them, only carried). Spawn them from the spawn menu. **Nothing of this has been seen in
s&box yet**: it was checked offline only (the Breen check, the audit and a C# compile).

| Key | What it does |
|---|---|
| 4, tap | Takes out the chosen item, or puts it on; again puts it away, or takes it off. The NVG and the full camo go on and off so whatever you hold, a tool of Sandbox's too, and in a seat. |
| 4, held | The wheel of your items. |
| Left click | With a drug, the cigar or the short camo in hand: uses one. While smoking: puts the cigar out. |
| Move, Walk (alt), Duck (ctrl) | In a box: as ever. He runs, walks, crouches, lies down and crawls in it, and Duck changes stance; it doesn't take the box off (4 does, or taking out a gun). |
| Run (shift) held, and Duck, moving | In a box, on his feet: he throws himself down and slides along in it, and gets up still in it. A slope down carries him further; Duck ends it. Crouched or lying: he dives out of it the way he is pushed, and the box stays standing there. (Run does nothing else in a box: there is no dash, and it doesn't stand him up.) |

There are three kinds. A box is in hand, and on you. The NVG and the full camo are worn beside whatever you hold. The rest
are used up one at a time, and what you held before comes back. The one you wear stays the one a tap on 4 toggles, whatever
you took out since. One item is on at a time, as in the game: putting on the NVG takes the box off, and so on. Everything
ends with a death, or when the body comes off.

| Item | What it does | How much |
|---|---|---|
| Cardboard boxes | You go down into a crouch and pull it over you (0.55 s); taking it off you throw it off over your head and are left crouched (0.67 s). In it you move as the game has it, standing, crouched and lying, with no dash, aim or roll. The mount's NPCs don't notice a still box from over 5 m; one that moves (sliding too) or is closer makes them look; within 2 m you are found. Taking out a gun takes it off. It breaks after enough hits; the smoke box leaves a cloud that the mount's NPCs can't see through. In first person it isn't drawn; the edges of the view are dark instead. | Breaks at 100 damage, and 40 more a grade, whatever your armour. Runs at 190 in/s, crouched 129, crawls 55; with Walk 49 and 29. Smoke 200 in wide for 20 s. |
| NVG | Opens the exposure far wider than the camera's and lays the game's own colour table over it, with a trace of light where there is none. People and animals you can see are outlined, but not players in a camo or a box; while Noctocyanin works, its outlines take their place. Only you see this; everyone sees the goggles on your head (you don't in first person). | Battery 120 s, full again in 60 s off. Outlines to 60 m. |
| Stealth camo | Everything on you is drawn as clear glass, your own arms and gun too, and the mount's NPCs don't see you beyond 2 m. Shooting (with either button), swinging (a charged blow of a Survive weapon as you let it go) or being hit shows you for a moment, then it hides you again; taking it off and on doesn't cut that short. | Battery 60 s, full again in 90 s off. Shown for 1.5 s. |
| Stealth camo PP | The same, once. | 15 s. One in a full supply. |
| Phantom Cigar | You stand (or crouch) and smoke (it says so if you lie down or haven't stopped) while time runs fast round you. Ends with its time, a click, a step, a hit, any other thing taken in hand, or when someone is on to you; it can't be lit then either. | Up to 30 s of real time, up to 6 times as fast (see below). Ten in a full supply. |
| Pentazemin | Your guns scatter less, and the mount's guns sway less in first person. | 60 s; 0.35 of the scatter, 0.15 of the sway. Three in a full supply. |
| Noctocyanin | The living near you show through walls: a line round them and a faint fill. It senses them, so neither a camo nor a box hides a player from it. | 40 s, within 50 m, the nearest 24. Three in a full supply. |
| Acceleramin | Time runs slowly, for you too, but you look round as fast as ever. | 10 s of real time at 0.35. Three in a full supply. |

**These numbers are ours**, by feel: the game keeps its own in its executable, where nobody has read them. They are all in
one table, `MgsvItemNumbers`, and are the same for every grade (but the box's). A battery needs 5 % to be put on. With none
left an item can't be used. Take another of the same from the spawn menu, or walk up to one lying about (not one wired into
a contraption), to fill the supply up. One spawned into the world fills it only when you walk up to it.

**The box on him.** Where the mount's player graph takes a box (`item` = `box`: every body of The Phantom Pain that moves as
Snake, your own look with it, and a mount of 81268d7 or later) he has the game's poses and gaits in it, and his body is drawn.
- The game's box clips carry the box along with him on a track of its own. `MgsvBoxPose` (in `MgsvItemLooks.csx`) has that
  track's numbers, so every machine puts the box where the clip has it: over his head and back standing, on the ground round
  him crouched or lying, upside down with him in it sliding. Walking and crawling it bobs in step with his feet as they are
  drawn. Against the clips it is within 1.5 in moving, 3 in during a move. Your own look uses the same places: drawn offline
  the Citizen fits, 3 in higher crouched, as it sits taller.
- The slide: the leap is moved by its clip's own travel (177 in in 0.67 s), getting up by its own (39 in in 1.08 s). The
  slide between them plays in place, so its speed is ours: from 140 in/s, losing 110 a second, over at 50 (about 0.8 s and
  80 in on the flat); from a slope of about 8 degrees he keeps going, up to 320 in/s and 8 s. His hull is the prone one
  meanwhile. Where there is no room to stand afterwards he stays crouched or lying.
- The dives out of it: 222 in from a crouch, 93 in lying down, by the clips' travel. The box stays where he had it round him; where
  it doesn't fit there (he is narrower than it, so by a wall it is partly in it) the host stands it the nearest it fits, back from
  there or to a side, and up on a slope.
- Taking something else out takes the box's model away on every machine at once, before the others hear that he is out of the box:
  until then, and while he throws it off, each draws a copy of it (not of a cloaked man's).
- Lying in it where the box itself wouldn't fit (under a car) takes it off, as swimming and ladders do. In a seat or noclip
  it waits, and goes back on after.
- On any other body (Ground Zeroes', whose graph refuses the box; Survive's; an older mount's) it is as before: crouched only,
  70 in/s or 29 with Walk, Duck takes it off, Run held with a push and Duck dives out by the ordinary dive, and the body isn't
  drawn inside it (your own look's Citizen is).

**Time.** The cigar and Acceleramin work only while you play alone, as each machine keeps its own time (so not on a
dedicated server either, even with nobody else on it). With others connected they say so and aren't used up, and one
already working ends as someone joins.
- How fast the cigar can go depends on your frame rate. Sandbox takes at most two physics steps a frame, and faster than
  that, who walks and what falls would lag behind the clock: about 2.3 times at 60 frames a second, 5.5 at 144, 6 at the
  most. Your own smoking stays at its ordinary pace, by slowing its clips as much.
- Batteries and the other drugs go by the game's time, so they run (and fill) faster while you smoke.
- Only `MgsvClock` changes the scene's time. It is asked again every frame and puts time back a quarter of a second after
  nobody asks, whatever happened to who did; also when it is switched off, before the world is saved, and, after a script
  reload, from what it noted on its own hidden object. If something else changes time meanwhile (photo mode), that stays,
  and ours is put right when it gives it back, also when you died, loaded a save or reloaded the scripts in between. No pace it
  sets is one that photo mode's slider has (slow time is really 0.3517), so the slider passing over one isn't taken for that.
- *On to you* means: one of the mount's soldiers within 150 m has spotted somebody or is on alert (scripts can't ask
  whom), its UAV tracks you, one of its animals hunts within 30 m, or one of Sandbox's armed NPCs sees you.

**Who decides what.** Your machine decides what is on and syncs it (`MgsvItems`' synced properties, and the mount's
stealth profile for the NPCs); the host drops, breaks and refills, and counts what a box has taken. A box you dived out
of lets players through until you are 60 in from it (or for 10 s, or until the scripts are loaded again or the host
changes). What a drug or the NVG shows, only its user's machine draws.

Known gaps:
- Nothing has been seen in s&box yet. First to check: that time is back to normal after each way out of the cigar, and
  how the glass, the NVG's brightness and the outlines look.
- The game turns day to night with the cigar. The mount's maps have one fixed hour each, so here only time runs fast: who
  walks, what falls, the soldiers' alert timers.
- The game's screen effect for the cigar is one the mount can't draw, so the haze round the view is ours, as is the grey of
  Acceleramin. The game's clock on the HUD isn't drawn.
- The cigar's own files name no smoke that shows: it has a cigarette's. In first person the cigar neither glows nor smokes
  in your hand; you only see your breath of it. The face doesn't move. Where the cigar sits was worked out from the game's
  clip for Snake's hand; on a Citizen's (your own look) it is a guess.
- The smoking clips need a mount whose player graph has the `item` parameter (81268d7 or later) and a body from The Phantom
  Pain. Others only stand there with it, and what they held comes back at once.
- The drugs make no sound: none was found in the game's banks. The NVG goes off without one too. Which of the lighter's
  sounds is which is a guess.
- Nothing shows that Pentazemin works but its time on the HUD and the mount's narrower crosshair. A gun's kick stays.
- The box was placed from the clips' numbers and checked against the real models drawn offline; how it follows him in motion,
  blends and slides in s&box is unseen. Its flaps don't move (the mount's box is one stiff piece; the game moves them), and
  one hangs behind him standing.
- Standing in a box his hull is still the standing one: the box, about a foot higher and wider, goes through low ceilings and
  door frames. A hat may come through the top of it, most of all your own look's, crouched.
- Falling off a ledge in a box plays no fall or land: those clips don't hold it. Popping his head out and smoking in it, which
  the graph has clips for, aren't used.
- A gun taken out is in his hand at once, while he still throws the box off.
- The NVG's goggles are fitted to the Citizen's and the human avatar's bare heads, so hair and hats come through; an avatar
  without a head bone goes without.
- The outlines are drawn before the exposure, so with the NVG on they are dimmed to 0.04 (`NightGlow`), for the dark. How they
  look there and by day is a guess.
- In first person a cloaked player may still see his own shadow (the controller draws a copy of the body for it).
- The NVG's colours take the game's table to hold gamma-encoded colours (`NightGamma`): nobody has read the game's shader.
- A script reload takes off what is worn, ends what works and fills the batteries.

## Layout

- `Code/Resource/PlayerPrefab.cs`: the spawn menu's entry. `Code/Player/`: joining the scripts and loading them.
- `Player/*.csx`: the logic:
  - `MgsvBodies`: lists bodies from the mounts.
  - `MgsvChooser`: the chooser window; `MgsvChooserGroups` its tabs and groups; `MgsvChooserShots` the tiles'
    pictures (the game's, or renders kept in the data folder) and the live preview.
  - `MgsvCharacter`: the body swap, animation, facing, hands and camera.
  - `MgsvHolds`: how each kind of weapon is held.
  - `MgsvOwnLook`: your own look, Snake's pose put on your Citizen.
  - `MgsvOwnHead`: your own head on a uniform, its copy of the Citizen's head, the mount's headless bodies, and
    the heads for the corpses (one hidden local object per machine).
  - `MgsvCharacterKeeper`: on the host, who chose which body, put back on every respawn (on a hidden object no client is
    sent, which a host handoff carries to the next host).
  - `MgsvDeathCamera`: the camera while you are dead as one.
  - `MgsvCharacterSpawn`: opens the chooser for whoever spawned the entry, and carries their choice to the host.
  - `MgsvPlayerHud`: the HUD (one hidden local object per machine).
  - `MgsvEquipMenu`: the weapon and item select menu (one hidden local object per machine), and `MgsvEquipKeys`, the
    small component it puts first on the local player's object to take its keys before his weapon does.
  - `MgsvItems`: using the game's items: the component on the player, the table of their numbers, and what each item is;
    `MgsvItemLooks`: where the box is on him and the box itself, and the items' sounds and effects. `MgsvItemSight`: the NVG's view and goggles,
    the outlines of the living near, and the stealth camo's glass. `MgsvItemPowers`: time running fast or slowly
    (`MgsvClock`), the cigar's smoke, who is on to him, the steady hand, and the sense of the living near.
  - `MgsvGameText`, `MgsvWeaponFacts`: the game's words and each weapon's facts, through the mount.
- `tools/breencheck`: the offline script check (below).

## Changing the scripts

Edit `Player/*.csx`, run `tools/breencheck/check.sh`, then install and restart s&box. An error names the script and line it
came from, though the game loads them joined (`Code/Player/PlayerScript.cs`). Errors met while playing are logged by
s&box itself with the line of the joined file, `mgsv_player.csx`.

## Writing scripts for Breen

The `.csx` scripts are run by Breen, s&box's C# interpreter, not compiled by the C# compiler, and it takes a subset of
the language. Found so far (each one failed in the editor or in Breen itself):

- No `record`s and no value tuples (`(a, b)`, tuple fields, deconstruction): use small classes.
- Static fields only `readonly` or `const`; no static properties at all (auto or computed): use static methods.
- `async` methods return `Task`, never `void`; no `await` inside `try`/`catch`/`finally`.
- No static method groups as delegates (`list.Sort( Compare )`): use a lambda.
- No `GameObjectSystem<T>` of a script type (a class can't be its own base's argument).
  To run something at a set point of the frame, `Scene.AddHook( GameObjectSystem.Stage.UpdateBones, order, action, name,
  description )` works from a component; dispose what it returns.
- A component type from another `.csx` file can't be passed as an argument to a method there: pass its `GameObject`
  and `GetComponent<T>()` it (fields, return values and generic arguments of it are fine). Nor can `this` be assigned to
  a field of its type on another file's component (`items.Menu = this`: `SCR_TYPE`): let that component find it.
- A method with `ref` or `out` parameters can't implement an engine interface (`IHudEvents.OnHudVisibility( ref
  HudElement )`): the engine calls the interface's own empty default instead. It compiles; the checker reports it.
- A `const` initializer can use only the constants of its own script: one naming another script's constant
  (`const string Tag = Box + MgsvWeaponFacts.TagNode;`) is refused (`SCR_CONST`). Using it in a method is fine.
- A negated field passed straight to a painter method (`painter.Translate( -s.Pivot )`) is refused
  (`SCR_SCOPED_ESCAPE`): negate it into a local first.
- `Texture.LoadAsync` is no background load for mount textures: the mount decodes inside the call, on the main thread.
- A name scripts can't have doesn't fail at load. In a local's declaration (`var s = FoxEngine.Npc.MgsvStance.Auto;`)
  it fails the whole method, on its first call and on every call after (`Type 'FoxEngine' is unavailable.`; in
  `OnUpdate`, "Exception when calling 'Update'" every frame). Elsewhere (a comparison, a ternary) it fails its line
  each time that runs (`Name 'FoxEngine' is unavailable in this script module.`). So name the mount's types only in
  small methods of their own, called in a `try`: `MgsvMountTypes` in `MgsvBodies.csx` turns that part off for the
  session when Breen refuses its names, and only warns about any other exception.
- Of the mount's types scripts get only the ones it marks (below). Its top-level enums are not among them (an enum
  nested in one of its components is): before mount e0fe2d4 the stance enum was the top-level `FoxEngine.Npc.MgsvStance`,
  refused however it was spelt; since then it is `FoxEngine.Npc.MgsvStealthProfile.Stances`, which scripts can name.
  The scripts write the stance as a number from the property's own value (`Stance - (int)Stance` is `Auto`; adding 1, 2
  or 3 gives Stand, Crouch, Prone), so it works with either mount.
- Only the members the engine exposes to scripts can be used, also checked when the line runs: for example
  `ModelParts.DefaultMask`, `Sandbox.Movement.ISitTarget` and `object.GetType()` are refused. A model's body groups are
  read through `Model.BodyParts` (`ModelParts.All`, `Get` and `Count` are refused too).
- A member the installed mount doesn't have yet can't be named (the audit refuses it): `TypeLibrary.GetPropertyValue(
  component, "Hold" )` asks for a component's property by name, and is null where there is none.
- A `const` can't be of an engine enum (`SCR_CONST`): use a `static readonly` field.

Three of the engine's own rules that cost a bug here (read from its code, not Breen's doing):

- `Animation.Parameters.Contains( name )` is whether a value has been *saved* for a parameter, not whether the graph has it:
  with values only set at run time it is always false. (The handgun's poses, the seats and the items' clips were never
  sent for it, until the user saw it.) What a graph takes is in `Animation.Graph.Parameters` (each one's `Name` and, for an
  id, its `Options`): `MgsvCharacter.GraphTakes( name, value )`. Don't rely on `TrySet` to refuse an id's unknown value.
- In an RPC's body `Rpc.Calling` is false, also when it was called from another machine: check `Rpc.Caller`.
- A tag added to an object at run time stays on that machine. The others get it only with a refresh of the whole object
  (`GameObject.Network.Refresh()`, the host), which replaces whatever tags they had put on it.

`tools/breencheck/check.sh` checks all of this offline with the installed s&box's own `Breen.dll` and script resolver (it
needs a .NET SDK, in `~/.dotnet` or `DOTNET`). Its passes are described at its top: the scripts apart and joined, with the
engine's names, without the mount, and every type and member they use looked up as the engine would. It doesn't catch
misspelt members on engine types (Breen binds those at run time) or behaviour.
