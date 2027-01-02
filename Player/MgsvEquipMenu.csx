using Sandbox.Rendering;
using Sandbox.UI;

//
// The Phantom Pain's weapon and item select menu while you wear an MGSV body, on the game's PC keys (Sandbox's own
// Slot1-4 actions, so a rebind follows): 1 the primary weapons, 2 the secondary, 3 the support weapons, 4 the items.
//
// As in the game (its tips): a tap quick-changes. Tapping an arm that isn't in hand equips its current entry; tapping
// the arm in hand changes to its next entry (the other primary or secondary, the next support weapon); the items
// toggle, a tap putting the current item away again (the NVG and the full stealth camo go on and come off beside the
// weapon in hand; the rest are taken in hand: MgsvItems.csx uses them). Held, the cross comes in (one box an arm, the held one lit),
// then the held arm opens into its wheel (two boxes for the primary and secondary, the ring of eight for the support
// weapons and the items, empty places as the game's empty boxes): move the mouse towards an entry (the view stays
// still meanwhile), or roll the wheel, and let go of the key to equip it. The game keeps running throughout.
//
// What each arm carries is the game's rule: the secondary takes handguns and submachine guns; the primary one at the
// hip (assault rifles, shotguns, grenade launchers) and one on the back (sniper rifles, machine guns, missiles,
// shields); the support weapons the thrown and placed ones; Sandbox's own tools mix in by kind (the crowbar and fists
// with the support weapons, the physgun, toolgun and camera with the items). The game's limits hold: 1 hip, 1 back,
// 2 secondary, 8 support weapons, 8 items; picking up one more for a full place drops the one it replaces there.
//
// Everything drawn is the game's, through the Fox Engine mount: the layout's pictures (hud_lmenu/UI_hud_eqp_layout,
// the description panel and the pointers) and the weapon box (UI_hud_eqp_body), placed where the game's menu places
// them (decoded from equip_cross.uilb and its animations) and as large (its camera: 15.75 px a unit at 1080 lines).
// The words (the arms' names, NONE, the weapons' names, damage tags and descriptions) are the game's own, from the
// mount (MgsvGameText, MgsvWeaponFacts);
// a mount without them leaves them out. Sandbox's own weapon bar is off while the body is on (its number keys and wheel with
// it), and on again when it comes off. Local: one hidden object per machine, never networked, and on the local
// player's object a small component that is never sent or saved (MgsvEquipKeys, which takes the keys before his weapon).
//

/// <summary>On the local machine: MGSV's weapon and item select menu while the local player wears an MGSV body.</summary>
public sealed class MgsvEquipMenu : Component, Global.ISaveEvents, Global.IPlayerEvents
{
	public static void Ensure( Scene scene )
	{
		foreach ( var existing in scene.GetAllComponents<MgsvEquipMenu>() )
			if ( existing.IsValid() ) return;
		var go = scene.CreateObject( true );
		go.Name = "MGSV equip menu";
		go.Flags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden;
		go.NetworkMode = NetworkMode.Never;
		go.AddComponent<MgsvEquipMenu>();
	}

	// ---- The arms ----

	// The game's PC keys, as Sandbox's actions: 1 primary, 2 secondary, 3 support, 4 item
	static readonly string[] ArmKeys = { "Slot1", "Slot2", "Slot3", "Slot4" };
	const int Primary = 0, Secondary = 1, Support = 2, Item = 3, Arms = 4;
	// What a weapon is, by the game's rule (the primary's two kinds have a place each)
	const int KindHip = 0, KindBack = 1, KindSecondary = 2, KindSupport = 3, KindItem = 4;
	// How many places each arm has (The Phantom Pain's limits; the primary's are the hip's and the back's)
	static readonly int[] ArmPlaces = { 2, 2, 8, 8 };

	// Held this long (s), a key opens its arm's wheel; let go of sooner, it was a tap (the game gives no time)
	const float HoldTime = 0.25f;
	// The pointer, in the mouse's look degrees, as Sandbox's own radial menu: how far it goes, and how far it must go
	// from the middle before it picks
	const float Reach = 12f, DeadZone = 4f;

	// Swaps. Sandbox's drop puts its best item in hand: the weapon meant to be in hand is asked for again, every
	// HandAskEvery s for HandWait s, until it is (on a client: the host's drop puts its best item in hand a moment
	// later). A drop not done after DropWait s was refused (by another addon): that weapon is carried again. A weapon
	// dropped by someone wearing an MGSV body lands at his feet, where Sandbox's touch pickup would take it back within
	// 2 s and swap again: the host doesn't let him pick it up again until he has gone LeaveRadius away from it (and
	// NoRepick s have passed)
	const float HandWait = 1.5f, HandAskEvery = 0.2f, DropWait = 2f, NoRepick = 3f, LeaveRadius = 150f;
	// The keys component acts only while this menu is updating (not if it stopped: then the keys are left alone)
	const float KeysStale = 0.25f;
	// A loadout given back (a respawn's, a loaded save's: Sandbox takes every weapon away, then gives the list back a
	// frame later) isn't picked up one by one: weapons that come within RestoreTime s of a new or emptied inventory, or
	// RestoreCount or more in one frame, are carried as they come, and then the limits are kept (the ones without a
	// place dropped)
	const float RestoreTime = 1f;
	const int RestoreCount = 3;
	// Marks the controller whose view a wheel holds still, so it is given back even if this script's fields are lost
	// (a script reload with the wheel open)
	const string LookTag = "mgsv_equip_look";

	// ---- Where things are: the game's layout units (x right, y up, from the middle of the screen) ----

	// The game's menu camera: 15.75 px a unit at 1080 lines on the plane of the menu (its camera 150 units away; a
	// thing brought forward by z is larger by 150 / (150 - z)); the mount's pictures are 15 px a unit, centred on their
	// layout's middle
	const float UnitsAt1080 = 15.75f, ReferenceHeight = 1080f, PicturePixelsPerUnit = 15f, CameraDepth = 150f;

	// The cross, by arm: each arm's box, its name above it, the arrow's turn at the middle (anticlockwise degrees, the
	// arrow pointing up at 0), and where the arm slides in from along x as the cross comes in
	static readonly Vector2[] CrossAt = { new Vector2( 0f, 10f ), new Vector2( 0f, -10f ), new Vector2( 20f, 0f ), new Vector2( -20f, 0f ) };
	static readonly Vector2[] LabelAt = { new Vector2( 0f, 14.5f ), new Vector2( 0f, -5.5f ), new Vector2( 20f, 4.5f ), new Vector2( -20f, 4.5f ) };
	static readonly float[] ArrowTurn = { 0f, 180f, -90f, 90f };
	static readonly float[] SlideFrom = { 30f, 30f, 30f, -30f };
	// Gone after a tap, the chosen arm slides this way (towards the middle)
	static readonly Vector2[] LeaveBy = { new Vector2( 0f, -5f ), new Vector2( 0f, 5f ), new Vector2( -7f, 0f ), new Vector2( 7f, 0f ) };

	// The wheels, by arm: the middle, its name (2 above), and the description panel's place (its background's corner
	// at the panel's place + (-1.25, -0.35), 43.5 by 20.6)
	static readonly Vector2[] WheelAt = { new Vector2( 0f, 10f ), new Vector2( 0f, -10f ), new Vector2( 20f, 0f ), new Vector2( -20f, 0f ) };
	static readonly Vector2[] TitleAt = { new Vector2( 0f, 11.9f ), new Vector2( 0f, -7.9f ), new Vector2( 20f, 2f ), new Vector2( -20f, 2f ) };
	static readonly Vector2[] PanelAt = { new Vector2( -20f, 0f ), new Vector2( -20f, 20f ), new Vector2( -52f, 2.8f ), new Vector2( 11f, 2.8f ) };
	// The places: the primary's hip (left) and back (right), the secondary's two, and the rings' eight from the place
	// facing the middle of the screen round over the top (the game's ring: 0, 35, 90, 145 and 180 degrees each way)
	static readonly Vector2[] PrimaryPlaces = { new Vector2( -20f, 10f ), new Vector2( 20f, 10f ) };
	static readonly Vector2[] SecondaryPlaces = { new Vector2( -20f, -10f ), new Vector2( 20f, -10f ) };
	static readonly Vector2[] SupportPlaces =
	{
		new Vector2( 0f, 0f ), new Vector2( 3.6f, 11.5f ), new Vector2( 20f, 20f ), new Vector2( 36.4f, 11.5f ),
		new Vector2( 40f, 0f ), new Vector2( 36.4f, -11.5f ), new Vector2( 20f, -20f ), new Vector2( 3.6f, -11.5f ),
	};
	static readonly Vector2[] ItemPlaces =
	{
		new Vector2( 0f, 0f ), new Vector2( -3.6f, 11.5f ), new Vector2( -20f, 20f ), new Vector2( -36.4f, 11.5f ),
		new Vector2( -40f, 0f ), new Vector2( -36.4f, -11.5f ), new Vector2( -20f, -20f ), new Vector2( -3.6f, -11.5f ),
	};

	// The game's animations (30 frames a second): the cross coming in, the wheel opening, the others leaving
	const float Frame = 1f / 30f;
	const float InTime = 9f * Frame, OpenTime = 9f * Frame, OffTime = 6f * Frame, CloseTime = 7f * Frame;
	// After a tap the chosen arm blinks (off, on, off, on at frames 0, 5, 10, 15), stays to 29, and slides off by 39
	const float StayTime = 29f * Frame, GoneTime = 39f * Frame;
	// A box lit (the highlighted entry: brought 5 forward, its contents brighter) and not
	const float LitForward = 5f, LitAlpha = 0.944f, UnlitAlpha = 0.625f;

	// ---- The game's pictures ----

	const string Lmenu = "mount://mgsvtpp/ui/hud_lmenu/";
	const string Layout = Lmenu + "UI_hud_eqp_layout.vtex/";
	const string Body = Lmenu + "UI_hud_eqp_body.vtex/";
	// The description panel (its pictures show it at its place at rest, (-20, 0)): background and title bar
	const string PanelBack = Layout + "3cea7392.vtex", PanelBar = Layout + "7e68f42c.vtex";
	static readonly Vector2 PanelRest = new Vector2( -20f, 0f );
	// The arrow at the cross's middle (at rest under its turn 0 and poked back 2: shown poked out, at (0, 1.26))
	const string CrossArrow = Layout + "23cb4bef.vtex";
	const float CrossArrowPoke = 2f;
	// The wheel's pointer (at rest the wheel's middle is (0, 10) and the pointer turned 135 degrees: 4 units out at
	// 180 + the turn, pointing out; the game's circle_on pokes it 2 further out, to 6)
	const string WheelArrow = Layout + "0c7045a6.vtex";
	static readonly Vector2 WheelRest = new Vector2( 0f, 10f );
	const float WheelRestTurn = 135f, WheelArrowPoke = 2f;
	// The box (the HUD's weapon box, flat here): glow, panel, the side brackets (drawn at half size: they hang under
	// groups of size 0.5), the lit box's lighter frame, and the unlimited sign
	const string BoxGlow = Body + "a0ac3d47.vtex", BoxPanel = Body + "717536a6.vtex";
	const string BoxLeftBracket = Body + "970462e9.vtex", BoxRightBracket = Body + "ee3b32c1.vtex";
	const string BoxLitFrame = Body + "3cea7392.vtex", BoxUnlimited = Body + "46479cb6.vtex";
	const float BracketScale = 0.5f;
	const string BoxTag = Body + "e1d2a307.vtex";
	// The pictures every use needs, loaded (one a frame) as soon as the body is on, before any glyph
	static readonly string[] Fixed = { BoxGlow, BoxPanel, BoxLeftBracket, BoxRightBracket, BoxLitFrame, CrossArrow, WheelArrow, PanelBack, PanelBar, BoxUnlimited, BoxTag };
	// The description panel comes forward from 10 in front as its wheel opens, and goes back as it closes
	const float PanelFrom = 10f;
	// In the box (units from its middle): the icon's place, the name's, the count's (as the HUD's box)
	const float IconX = 0.9f, IconY = 0.2f, IconHalfWidth = 5.35f, IconHalfHeight = 2.675f;
	const float NameLeft = -7.2f, NameTop = 3.2f, NameBottom = 1.8f, NameEnd = 6.9f;
	const float CountRight = 6.923f, CountTop = -1.53f, CountBottom = -3.13f;
	const float TextAlpha = 0.9f;
	// The arms' names (the cross's labels over each box, and the open wheel's title at its middle) and an empty place's
	// name: the game's words by their lang ids (MgsvGameText), in the box's name font, centred on their node's x, its
	// y the line's top. The labels are 18 px of the layout high, white at 0.7, the lit arm's brought forward 5; the
	// title 24 px, pale cyan at 0.7
	static readonly string[] ArmText = { "eqp_cross_primary_H", "eqp_cross_secondary", "eqp_cross_support", "eqp_cross_item" };
	const string BackPrimaryText = "eqp_cross_primary_B", NoneText = "lmenu_None";
	const float LabelHigh = 1.2f, TitleLineHigh = 1.6f, LabelAlpha = 0.7f;
	const float TitleRed = 0.9f, TitleGreen = 1f, TitleBlue = 1f;
	const float SpentRed = 1f, SpentGreen = 0.421f, SpentBlue = 0.369f;
	// The fonts (as the HUD's): the name's and the count's, their sizes, the step fix, and their pixels a unit
	const string NameFont = "cmn-hud-art-S", CountFont = "cmn-hud-art-M";
	const float NameFontSize = 15f, CountFontSize = 18f, FontSpacing = -3f, FontTableSize = 34f, FontPixelsPerUnit = 10f;
	const int MostShown = 999, Bottomless = 2147483647;

	// The description's text (an s&box font: the game's is a system font the mount doesn't serve): the title on the
	// bar, the body under it, from the panel's place, in units; the title dark on the light bar
	const float TextX = 1.2f, TitleTop = 0.5f, TitleHigh = 3.2f, BodyTop = -3.3f, TextWide = 38.5f;
	const float TitleSize = 1.7f, BodySize = 1.35f;

	// ---- State ----

	// The weapons in the order they came (the oldest first), and each arm's places, kept across frames: a weapon keeps
	// its place, one that goes leaves its place empty (NONE), a newcomer takes the first empty place of its arm (the
	// primary's by kind, hip or back), and one picked up into a full arm takes the place of the one it replaces
	readonly List<BaseCombatWeapon> order = new List<BaseCombatWeapon>();
	readonly List<BaseCombatWeapon> arrived = new List<BaseCombatWeapon>();
	// What the inventory has, and of that what the menu counts (not what is being dropped)
	readonly HashSet<BaseCombatWeapon> carried = new HashSet<BaseCombatWeapon>();
	readonly HashSet<BaseCombatWeapon> present = new HashSet<BaseCombatWeapon>();
	readonly BaseCombatWeapon[] places = new BaseCombatWeapon[20];
	static readonly int[] PlaceStart = { 0, 2, 4, 12 };
	// Each weapon's kind, worked out once
	readonly Dictionary<BaseCombatWeapon, int> kinds = new Dictionary<BaseCombatWeapon, int>();
	// Drops asked for (when), drops done or asked for (when: not to be picked up again while he is near), drops
	// refused (carried for good), and a list to go through them with
	readonly Dictionary<BaseCombatWeapon, float> dropping = new Dictionary<BaseCombatWeapon, float>();
	readonly Dictionary<BaseCombatWeapon, float> droppedAt = new Dictionary<BaseCombatWeapon, float>();
	// On the host: weapons dropped by players wearing an MGSV body, not to be picked up again by them while near
	readonly Dictionary<BaseCombatWeapon, MgsvEquipDrop> hostDrops = new Dictionary<BaseCombatWeapon, MgsvEquipDrop>();
	readonly List<BaseCombatWeapon> hostGone = new List<BaseCombatWeapon>();
	// When OnUpdate last ran to its end (the keys component checks it)
	float updatedAt = -100f;
	readonly HashSet<BaseCombatWeapon> kept = new HashSet<BaseCombatWeapon>();
	readonly List<BaseCombatWeapon> scratch = new List<BaseCombatWeapon>();
	// Each arm's current entry (the one a tap equips), the last weapon in hand that wasn't an item (an item put away
	// goes back to it), the support weapon equipped last (a full support arm gives that one up)
	readonly BaseCombatWeapon[] chosen = new BaseCombatWeapon[Arms];
	BaseCombatWeapon lastWeapon, lastSupport, lastActive;
	// What was in hand before one of the game's items was taken (null: nothing), which comes back after it
	BaseCombatWeapon beforeItem;
	// What uses the items on the local player (MgsvItems), found every frame
	MgsvItems items;
	PlayerInventory tracked;
	RealTimeSince sinceRestore;
	// The weapon to be in hand after a swap, until when, and when it was last asked for
	BaseCombatWeapon wantInHand;
	float wantInHandUntil, wantInHandAsked;

	// The keys: the arm held (-1 none), since when, its wheel open (since when), the pointer and the lit place
	int held = -1;
	RealTimeSince sinceHeld;
	bool wheel;
	RealTimeSince sinceWheel;
	Vector2 pointer;
	int lit;
	// The mouse wheel's turn not yet stepped (a fine-stepping wheel gives fractions)
	float rolled;
	// The cross: shown (since when), the arm lit, the arm chosen by a tap (-1 none; blinking off since), and an arm's
	// wheel closing after a pick (since when)
	bool shown;
	RealTimeSince sinceShown;
	int crossLit = -1;
	int tapped = -1;
	RealTimeSince sinceTapped;
	int closed = -1;
	RealTimeSince sinceClosed;
	// The view held still while a wheel takes the mouse (the controller it was taken from)
	PlayerController lookTakenFrom;

	// Sandbox's own weapon bar (it lives in the system scene's HUD; a new scene brings a new one)
	Inventory sandboxBar;
	Scene barScene;
	RealTimeSince sinceBarSought = 100f;
	// The bar was switched off here (only that is switched on again), or has just been found (one switched off by a
	// copy of this script before a reload, or reached from the host as it was there, is switched on once)
	bool barOffByUs, barNew;

	// Drawing: this frame's pictures, the pictures and fonts, the measures
	readonly List<MgsvPlayerHudSprite> sprites = new List<MgsvPlayerHudSprite>();
	int spriteCount;
	readonly Dictionary<string, Texture> pictures = new Dictionary<string, Texture>();
	readonly HashSet<string> asked = new HashSet<string>();
	// Frames counted, and the one a picture was last loaded in (one a frame: Time.Now stands still at time scale 0)
	int frame, loadedFrame = -1;
	readonly MgsvPlayerHudFont nameFont = new MgsvPlayerHudFont( NameFont, FontSpacing * ( 1f - NameFontSize / FontTableSize ) );
	readonly MgsvPlayerHudFont countFont = new MgsvPlayerHudFont( CountFont, FontSpacing * ( 1f - CountFontSize / FontTableSize ) );
	readonly MgsvPlayerHudFont tagFont = new MgsvPlayerHudFont( MgsvWeaponFacts.TagFont, FontSpacing * ( 1f - CountFontSize / FontTableSize ) );
	float unit;
	Vector2 middle;

	// The description's text (a UI panel: titles and wrapped lines), and the label that looks Sandbox's phrases up
	Panel words;
	Label wordsTitle, wordsBody;
	string wordsStyle, wordsTitleStyle, wordsBodyStyle;
	bool wordsShown;
	Label phrases;
	readonly Dictionary<string, string> shownNames = new Dictionary<string, string>();
	RealTimeSince sinceNamesKept;

	// ---- Every frame ----

	protected override void OnUpdate()
	{
		frame++;
		ForgetHostDrops();
		var player = Player.FindLocalPlayer();
		var character = MgsvCharacter.Local();
		bool on = player.IsValid() && character.IsValid() && character.Enabled && character.Worn;
		KeepSandboxBar( on );
		if ( !wheel ) GiveLookBackLost( player );
		var inventory = on ? player.GetComponent<PlayerInventory>() : null;
		items = on ? player.GetComponent<MgsvItems>() : null;
		if ( !on || !inventory.IsValid() )
		{
			Cancel();
			shown = false;
			tapped = -1;
			closed = -1;
			tracked = null;
			droppedAt.Clear();
			return;
		}
		Preload();
		KeepKeysFirst( player );
		Track( player, inventory );
		// Not while the spawn menu is open, in a seat (the weapon is put away there), driving a prop, or dead
		bool blocked = SpawnMenuHost.IsOpen || player.IsDriving || player.IsDriveHolding || player.Health <= 0f;
		bool seated = inventory.IsSeatHolstered || player.IsSeated;
		if ( blocked || seated )
		{
			Cancel();
			// What he wears beside a weapon stays on in a seat, and its key still works
			if ( !blocked && Input.Pressed( ArmKeys[Item] ) ) ToggleWorn();
			return;
		}
		Controls( player, inventory );
		// A click with one of the game's items in hand uses it (not while an arm is held: the mouse is the wheel's)
		if ( held < 0 && items.IsValid() ) items.Control();
		updatedAt = RealTime.Now;
	}

	// ---- What the items ask of the menu (MgsvItems, on this machine) ----

	/// <summary>A wheel is open, and the mouse is its.</summary>
	public bool Choosing => wheel;

	/// <summary>The item in hand put away: what was in hand before it comes back.</summary>
	public void ItemAway()
	{
		if ( tracked.IsValid() ) PutItemAway( tracked );
	}

	/// <summary>This item becomes the one a tap on 4 uses (it was given, but isn't one for the hand).</summary>
	public void Choose( BaseCombatWeapon weapon )
	{
		if ( weapon != null && weapon.IsValid() ) chosen[Item] = weapon;
	}

	/// <summary>
	/// A box he dived out of (left standing), or a broken one, goes from the inventory as any swap does: no longer
	/// counted, not picked straight up again, and what was in hand before it back in hand.
	/// </summary>
	public void GiveUp( BaseCombatWeapon weapon, bool broken )
	{
		if ( !tracked.IsValid() || !items.IsValid() || !weapon.IsValid() ) return;
		LetGo( tracked, weapon, null, RealTime.Now, broken ? Broken : Left );
	}

	/// <summary>
	/// At the start of the local player's controls, before his weapon reads its keys (from MgsvEquipKeys, first on his
	/// object): while an arm is held its weapon doesn't reload or drop, and while its wheel is open the mouse's buttons
	/// are the menu's too. Taken every frame, so a button held as the wheel opened doesn't count as let go.
	/// </summary>
	public void BeforeControls()
	{
		if ( held < 0 || !Active || RealTime.Now - updatedAt > KeysStale ) return;
		Input.ReleaseAction( "reload" );
		Input.ReleaseAction( "drop" );
		if ( !wheel ) return;
		Input.ReleaseAction( "attack1" );
		Input.ReleaseAction( "attack2" );
		// The mouse wheel too, before a tool in hand takes it
		float roll = Input.MouseWheel.y;
		if ( roll != 0f )
		{
			rolled += roll;
			Input.MouseWheel = Vector2.Zero;
		}
	}

	/// <summary>
	/// The local player's object carries MgsvEquipKeys first among its components, so it hears of his controls before
	/// his Player does (which reads the weapon's keys as it hears of them). Local only, never sent or saved.
	/// </summary>
	void KeepKeysFirst( Player player )
	{
		var go = player.GameObject;
		var keys = go.GetComponent<MgsvEquipKeys>( true );
		if ( !keys.IsValid() )
		{
			keys = go.AddComponent<MgsvEquipKeys>();
			keys.Flags = keys.Flags | ComponentFlags.NotNetworked | ComponentFlags.NotSaved | ComponentFlags.Hidden;
		}
		if ( keys.Menu != this ) keys.Menu = this;
		int at = 0;
		foreach ( var component in go.Components.GetAll() )
		{
			if ( component == keys ) break;
			at++;
		}
		// (counted among those listed; the move goes by the whole list, disabled ones too, and stops at its start)
		if ( at > 0 ) go.Components.Move( keys, -100000 );
	}

	/// <summary>
	/// On the host (and so in single player), for every player wearing an MGSV body: a weapon he dropped isn't picked up
	/// again by him while he is still near it (Sandbox's touch pickup would take it back from his feet, and a swap would
	/// start over). Another player may take it.
	/// </summary>
	void Global.IPlayerEvents.OnPlayerPickup( PlayerPickupEvent e )
	{
		if ( e == null || e.Weapon == null || !e.Weapon.IsValid() || e.Player == null ) return;
		MgsvEquipDrop drop;
		if ( hostDrops.TryGetValue( e.Weapon, out drop ) && drop.Dropper == e.Player ) e.Cancelled = true;
	}

	void Global.IPlayerEvents.OnPlayerDrop( PlayerDropEvent e )
	{
		if ( e == null || e.Cancelled || e.Weapon == null || !e.Weapon.IsValid() || e.Player == null || !e.Player.IsValid() ) return;
		if ( Networking.IsActive && !Networking.IsHost ) return;
		var character = e.Player.GetComponent<MgsvCharacter>();
		if ( !character.IsValid() || !character.Enabled || !character.Worn ) return;
		var drop = new MgsvEquipDrop();
		drop.Dropper = e.Player;
		drop.At = RealTime.Now;
		hostDrops[e.Weapon] = drop;
	}

	/// <summary>
	/// The host's dropped weapons its players may pick up again: gone, back with him (the drop was refused), or once he
	/// is LeaveRadius away from it and NoRepick s have passed (never by time alone: standing over it he would take it).
	/// </summary>
	void ForgetHostDrops()
	{
		if ( hostDrops.Count == 0 ) return;
		float now = RealTime.Now;
		hostGone.Clear();
		foreach ( var entry in hostDrops )
		{
			var weapon = entry.Key;
			var drop = entry.Value;
			bool forget = !weapon.IsValid() || drop.Dropper == null || !drop.Dropper.IsValid();
			if ( !forget && weapon.GameObject.IsDescendant( drop.Dropper.GameObject ) ) forget = true;
			if ( !forget && now - drop.At > NoRepick )
				forget = weapon.WorldPosition.Distance( drop.Dropper.WorldPosition ) > LeaveRadius;
			if ( forget ) hostGone.Add( weapon );
		}
		for ( int i = 0; i < hostGone.Count; i++ ) hostDrops.Remove( hostGone[i] );
	}

	// ---- What he carries ----

	/// <summary>
	/// Follows the inventory: the weapons in the order they came, those new since the last frame given a place (one
	/// picked up into a full arm swapped for the one it replaces), a loadout given back held to the limits, drops
	/// followed up, the weapon meant to be in hand after a swap asked for, and what was last in hand.
	/// </summary>
	void Track( Player player, PlayerInventory inventory )
	{
		float now = RealTime.Now;
		if ( inventory != tracked )
		{
			// A new life (or a new player) brings a new inventory: what it has, or is given back, isn't "picked up"
			tracked = inventory;
			order.Clear();
			kinds.Clear();
			for ( int i = 0; i < places.Length; i++ ) places[i] = null;
			for ( int a = 0; a < Arms; a++ ) chosen[a] = null;
			lastWeapon = null;
			lastSupport = null;
			lastActive = null;
			beforeItem = null;
			wantInHand = null;
			dropping.Clear();
			kept.Clear();
			sinceRestore = 0;
		}
		carried.Clear();
		foreach ( var weapon in inventory.Weapons )
			if ( weapon.IsValid() ) carried.Add( weapon );
		if ( carried.Count == 0 ) sinceRestore = 0;

		// Drops asked for: done (gone from the inventory), refused (still there after DropWait: carried again, for
		// good), or still going (not counted meanwhile)
		present.Clear();
		foreach ( var weapon in carried ) present.Add( weapon );
		scratch.Clear();
		foreach ( var entry in dropping ) scratch.Add( entry.Key );
		for ( int i = 0; i < scratch.Count; i++ )
		{
			var weapon = scratch[i];
			if ( !weapon.IsValid() || !carried.Contains( weapon ) ) dropping.Remove( weapon );
			else if ( now - dropping[weapon] > DropWait )
			{
				dropping.Remove( weapon );
				droppedAt.Remove( weapon );
				kept.Add( weapon );
			}
			else present.Remove( weapon );
		}
		ForgetDrops( player, now );

		for ( int i = order.Count - 1; i >= 0; i-- )
			if ( !order[i].IsValid() || !carried.Contains( order[i] ) )
			{
				kinds.Remove( order[i] );
				order.RemoveAt( i );
			}
		arrived.Clear();
		foreach ( var weapon in carried )
		{
			if ( order.Contains( weapon ) ) continue;
			order.Add( weapon );
			arrived.Add( weapon );
		}
		bool restoring = sinceRestore < RestoreTime || arrived.Count >= RestoreCount;
		ClearPlaces();
		if ( !restoring )
			for ( int i = 0; i < arrived.Count; i++ ) MakeRoom( inventory, arrived[i], now );
		FillPlaces();
		if ( restoring && arrived.Count > 0 ) KeepLimits( inventory, now );

		// After a swap: what is meant to be in hand, asked for again until it is (Sandbox's drop, here or on the host,
		// switches to its best item)
		if ( wantInHand != null )
		{
			var inHand = inventory.ActiveWeapon;
			if ( now > wantInHandUntil || !wantInHand.IsValid() || !present.Contains( wantInHand ) ) wantInHand = null;
			else if ( inHand == wantInHand ) { }
			// Only undoing the host's drop (nothing in hand, or its best item): any other switch is the player's own
			else if ( inHand.IsValid() && inHand != inventory.GetBestWeapon() ) wantInHand = null;
			else if ( now - wantInHandAsked > HandAskEvery )
			{
				wantInHandAsked = now;
				inventory.SwitchWeapon( wantInHand );
			}
		}

		var active = inventory.ActiveWeapon;
		if ( active != lastActive )
		{
			// (an item put away for a while, in a seat or carrying something, comes back: what was before it still is)
			if ( !IsGameItem( active ) && ( active.IsValid() || !IsGameItem( lastActive ) ) ) beforeItem = active;
			lastActive = active;
			if ( active.IsValid() && present.Contains( active ) )
			{
				int arm = ArmOf( active );
				chosen[arm] = active;
				if ( arm != Item ) lastWeapon = active;
				if ( arm == Support ) lastSupport = active;
			}
		}
	}

	/// <summary>
	/// Dropped weapons he may pick up again (here: one coming back sooner goes again): gone, or once he is LeaveRadius
	/// away from it (and NoRepick s have passed).
	/// </summary>
	void ForgetDrops( Player player, float now )
	{
		if ( droppedAt.Count == 0 ) return;
		scratch.Clear();
		foreach ( var entry in droppedAt )
		{
			var weapon = entry.Key;
			float since = now - entry.Value;
			bool forget = !weapon.IsValid();
			if ( !forget && since > NoRepick && !carried.Contains( weapon ) )
				forget = weapon.WorldPosition.Distance( player.WorldPosition ) > LeaveRadius;
			if ( forget ) scratch.Add( weapon );
		}
		for ( int i = 0; i < scratch.Count; i++ ) droppedAt.Remove( scratch[i] );
	}

	/// <summary>
	/// A weapon just picked up, into a full place: the one it replaces is dropped and it takes that one's place (the
	/// primary's hip or back the other of its kind; the secondary or items the current one; the support weapons the
	/// one equipped last, as the game's supply drops do). Only one that can be dropped is replaced, and Sandbox's
	/// physgun and toolgun only when nothing else can be (Sandbox gives the toolgun straight back). One just dropped
	/// here coming back (picked up from his feet where the host doesn't refuse it) goes again.
	/// </summary>
	void MakeRoom( PlayerInventory inventory, BaseCombatWeapon weapon, float now )
	{
		if ( !present.Contains( weapon ) ) return;
		if ( droppedAt.ContainsKey( weapon ) && weapon.CanBeDropped )
		{
			DropWeapon( inventory, weapon, null, now );
			return;
		}
		int kind = KindOf( weapon );
		int arm = ArmOfKind( kind );
		int free = FreePlace( arm, kind );
		if ( free >= 0 )
		{
			places[free] = weapon;
			return;
		}
		var preferred = arm == Support ? lastSupport : arm == Primary ? null : chosen[arm];
		int replace = -1;
		if ( preferred != null && preferred.IsValid() && preferred != weapon )
		{
			int at = PlaceIndexOf( preferred );
			if ( at >= 0 && Replaceable( preferred, arm, kind, false ) ) replace = at;
		}
		for ( int pass = 0; pass < 2 && replace < 0; pass++ )
			for ( int i = 0; i < order.Count && replace < 0; i++ )
			{
				var other = order[i];
				if ( other == weapon || !Replaceable( other, arm, kind, pass == 1 ) ) continue;
				replace = PlaceIndexOf( other );
			}
		if ( replace < 0 )
		{
			// Nothing in the arm can be dropped: the newcomer still gets a place (the arm's last, or its kind's), and the
			// one there is carried without one
			replace = arm == Primary ? ( kind == KindHip ? 0 : 1 ) : PlaceStart[arm] + ArmPlaces[arm] - 1;
			places[replace] = weapon;
			return;
		}
		var replaced = places[replace];
		places[replace] = weapon;
		DropWeapon( inventory, replaced, weapon, now );
	}

	/// <summary>Whether a placed weapon of this arm (the primary's of this kind) may be swapped out: droppable, and a tool only on the second try.</summary>
	bool Replaceable( BaseCombatWeapon weapon, int arm, int kind, bool tools )
	{
		if ( !weapon.IsValid() || !present.Contains( weapon ) || !weapon.CanBeDropped || kept.Contains( weapon ) ) return false;
		int itsKind = KindOf( weapon );
		if ( arm == Primary ? itsKind != kind : ArmOfKind( itsKind ) != arm ) return false;
		if ( PlaceIndexOf( weapon ) < 0 ) return false;
		return tools || !IsTool( weapon );
	}

	/// <summary>Sandbox's physgun and toolgun (dropping the toolgun, Sandbox gives it straight back).</summary>
	static bool IsTool( BaseCombatWeapon weapon )
	{
		var go = weapon.GameObject;
		return go.GetComponent<Physgun>().IsValid() || go.GetComponent<Toolgun>().IsValid();
	}

	/// <summary>
	/// A loadout given back: whatever has no place (over the game's limits) is dropped, if it can be; one that can't is
	/// carried without a place.
	/// </summary>
	void KeepLimits( PlayerInventory inventory, float now )
	{
		scratch.Clear();
		for ( int i = 0; i < order.Count; i++ )
		{
			var weapon = order[i];
			if ( !present.Contains( weapon ) || PlaceIndexOf( weapon ) >= 0 ) continue;
			if ( !weapon.CanBeDropped || kept.Contains( weapon ) ) continue;
			scratch.Add( weapon );
		}
		for ( int i = 0; i < scratch.Count; i++ ) DropWeapon( inventory, scratch[i], null, now );
	}

	/// <summary>
	/// A weapon dropped to keep the limits (<paramref name="instead"/> takes its place, if any): asked of the inventory,
	/// followed up, and the hand kept on what should be in it (the newcomer if either was in hand, else what was).
	/// </summary>
	void DropWeapon( PlayerInventory inventory, BaseCombatWeapon weapon, BaseCombatWeapon instead, float now )
	{
		LetGo( inventory, weapon, instead, now, Dropped );
	}

	// How a weapon goes: Sandbox's drop, or a cardboard box left standing or broken (asked of MgsvItems)
	const int Dropped = 0, Left = 1, Broken = 2;

	void LetGo( PlayerInventory inventory, BaseCombatWeapon weapon, BaseCombatWeapon instead, float now, int how )
	{
		var active = inventory.ActiveWeapon;
		var hand = active;
		if ( instead != null && ( active == weapon || active == instead ) ) hand = instead;
		bool item = hand == weapon && IsGameItem( weapon );
		if ( item ) hand = BeforeItem();
		else if ( hand == weapon ) hand = lastWeapon != null && lastWeapon.IsValid() && lastWeapon != weapon && present.Contains( lastWeapon ) ? lastWeapon : null;
		for ( int a = 0; a < Arms; a++ )
			if ( chosen[a] == weapon ) chosen[a] = instead;
		if ( lastSupport == weapon ) lastSupport = instead;
		if ( lastWeapon == weapon ) lastWeapon = instead;
		int at = PlaceIndexOf( weapon );
		if ( at >= 0 ) places[at] = null;
		present.Remove( weapon );
		dropping[weapon] = now;
		if ( !droppedAt.ContainsKey( weapon ) ) droppedAt[weapon] = now;
		if ( how == Dropped ) inventory.Drop( weapon );
		else items.GiveUp( weapon, how == Broken );
		// Sandbox's drop ends by putting its best item in hand: back to what should be. On the host that is done here
		// and now; a client's drop happens on the host a moment later, so it is asked again until it holds
		bool here = !Networking.IsActive || Networking.IsHost;
		if ( hand != null && hand.IsValid() )
		{
			if ( inventory.ActiveWeapon != hand ) inventory.SwitchWeapon( hand );
			if ( !here )
			{
				wantInHand = hand;
				wantInHandUntil = now + HandWait;
				wantInHandAsked = now;
			}
		}
		// Nothing was in hand: nothing is again. (A client's asking comes to the host after the drop's)
		else if ( active == null || item ) inventory.SwitchWeapon( null, true );
	}

	/// <summary>Places whose weapon has gone (or is being dropped) left empty.</summary>
	void ClearPlaces()
	{
		for ( int i = 0; i < places.Length; i++ )
		{
			var weapon = places[i];
			if ( weapon != null && ( !weapon.IsValid() || !present.Contains( weapon ) ) ) places[i] = null;
		}
	}

	/// <summary>Weapons without a place given the first empty place of their arm (the primary's by kind), in the order they came.</summary>
	void FillPlaces()
	{
		for ( int i = 0; i < order.Count; i++ )
		{
			var weapon = order[i];
			if ( !present.Contains( weapon ) || PlaceIndexOf( weapon ) >= 0 ) continue;
			int kind = KindOf( weapon );
			int free = FreePlace( ArmOfKind( kind ), kind );
			if ( free >= 0 ) places[free] = weapon;
		}
	}

	/// <summary>An arm's first empty place (the primary's: its kind's), as an index into places; -1 when full.</summary>
	int FreePlace( int arm, int kind )
	{
		if ( arm == Primary )
		{
			int place = kind == KindHip ? 0 : 1;
			return places[place] == null ? place : -1;
		}
		for ( int p = 0; p < ArmPlaces[arm]; p++ )
			if ( places[PlaceStart[arm] + p] == null ) return PlaceStart[arm] + p;
		return -1;
	}

	int PlaceIndexOf( BaseCombatWeapon weapon )
	{
		for ( int i = 0; i < places.Length; i++ )
			if ( places[i] == weapon ) return i;
		return -1;
	}

	BaseCombatWeapon At( int arm, int place )
	{
		if ( place < 0 || place >= ArmPlaces[arm] ) return null;
		var weapon = places[PlaceStart[arm] + place];
		return weapon.IsValid() ? weapon : null;
	}

	int PlaceOf( int arm, BaseCombatWeapon weapon )
	{
		if ( !weapon.IsValid() ) return -1;
		for ( int p = 0; p < ArmPlaces[arm]; p++ )
			if ( places[PlaceStart[arm] + p] == weapon ) return p;
		return -1;
	}

	/// <summary>An arm's current entry: the one last chosen while it's still there, else its first; null when it has none.</summary>
	BaseCombatWeapon Current( int arm )
	{
		if ( PlaceOf( arm, chosen[arm] ) >= 0 ) return chosen[arm];
		for ( int p = 0; p < ArmPlaces[arm]; p++ )
		{
			var weapon = At( arm, p );
			if ( weapon != null ) return weapon;
		}
		return null;
	}

	/// <summary>
	/// What a weapon is by the game's rule. The mount's weapons by their group (its prefabs are
	/// .../entities/weapons/&lt;group&gt;/&lt;name&gt;.prefab); Sandbox's own by name (the crowbar and fists with the support
	/// weapons, the physgun, toolgun and camera with the items); anything else by how it is held, then by its slot.
	/// </summary>
	int KindOf( BaseCombatWeapon weapon )
	{
		int kind;
		if ( kinds.TryGetValue( weapon, out kind ) ) return kind;
		kind = KindOfNew( weapon );
		kinds[weapon] = kind;
		return kind;
	}

	static int KindOfNew( BaseCombatWeapon weapon )
	{
		// The game's own category, where the mount gives it
		var facts = MgsvWeaponFacts.Of( weapon.GameObject );
		if ( facts.Category == MgsvWeaponFacts.PrimaryHip ) return KindHip;
		if ( facts.Category == MgsvWeaponFacts.PrimaryBack ) return KindBack;
		if ( facts.Category == MgsvWeaponFacts.Secondary ) return KindSecondary;
		if ( facts.Category == MgsvWeaponFacts.Support ) return KindSupport;
		if ( facts.Category == MgsvWeaponFacts.Item ) return KindItem;
		string path = MgsvWeaponFacts.PathOf( weapon.GameObject );
		if ( path != null )
		{
			string group = MgsvWeaponFacts.GroupOf( path );
			if ( group != null )
			{
				if ( group == "handguns" || group == "submachine_guns" ) return KindSecondary;
				if ( group == "assault_rifles" || group == "shotguns" || group == "grenade_launchers" ) return KindHip;
				if ( group == "sniper_rifles" || group == "machine_guns" || group == "missiles" || group == "shields" || group == "bows" ) return KindBack;
				if ( group == "throwing" || group == "placed" ) return KindSupport;
				if ( group == "items" ) return KindItem;
			}
			int name = path.LastIndexOf( '/' );
			string stem = name >= 0 ? path.Substring( name + 1 ) : path;
			if ( stem.EndsWith( ".prefab", StringComparison.Ordinal ) ) stem = stem.Substring( 0, stem.Length - 7 );
			if ( stem == "crowbar" || stem == "fists" || stem == "grenade" ) return KindSupport;
			if ( stem == "physgun" || stem == "toolgun" || stem == "camera" ) return KindItem;
			if ( stem == "colt1911" || stem == "usp" || stem == "revolver" || stem == "mp5" ) return KindSecondary;
			if ( stem == "m4a1" || stem == "shotgun" ) return KindHip;
			if ( stem == "sniper" || stem == "rpg" ) return KindBack;
		}
		var go = weapon.GameObject;
		if ( go.GetComponent<Physgun>().IsValid() || go.GetComponent<Toolgun>().IsValid() ) return KindItem;
		string hold = weapon.HoldType;
		if ( !string.IsNullOrEmpty( hold ) )
		{
			hold = hold.ToLowerInvariant();
			if ( hold.StartsWith( "pistol", StringComparison.Ordinal ) || hold == "smg" ) return KindSecondary;
			if ( hold == "rifle" || hold == "shotgun" ) return KindHip;
			if ( hold == "shoulder" || hold == "rpg" ) return KindBack;
			if ( hold == "melee" || hold == "fists" || hold == "swing" || hold == "spear" || hold == "holditem" ) return KindSupport;
		}
		int slot = weapon.Slot;
		if ( slot == 1 ) return KindSecondary;
		if ( slot == 2 ) return KindHip;
		if ( slot == 3 || slot == 4 ) return KindBack;
		if ( slot == 5 ) return KindItem;
		return KindSupport;
	}

	static int ArmOfKind( int kind )
	{
		if ( kind == KindHip || kind == KindBack ) return Primary;
		if ( kind == KindSecondary ) return Secondary;
		if ( kind == KindSupport ) return Support;
		return Item;
	}

	int ArmOf( BaseCombatWeapon weapon )
	{
		return ArmOfKind( KindOf( weapon ) );
	}

	// ---- The keys ----

	void Controls( Player player, PlayerInventory inventory )
	{
		if ( held < 0 )
		{
			for ( int a = 0; a < Arms; a++ )
			{
				if ( !Input.Pressed( ArmKeys[a] ) ) continue;
				Hold( a );
				break;
			}
			return;
		}
		bool down = Input.Down( ArmKeys[held] );
		// The wheel opens only where Sandbox would show its weapon bar (not with the HUD or hotbar off, or in photo
		// mode): there a hold is a tap
		if ( !wheel && down && sinceHeld >= HoldTime && Hud.IsVisible( HudElement.Inventory ) ) Open( player, inventory );
		// An open wheel the HUD has since hidden closes without picking
		if ( wheel && !Hud.IsVisible( HudElement.Inventory ) )
		{
			Cancel();
			return;
		}
		// (the mouse's buttons and the weapon's keys are the menu's meanwhile: BeforeControls)
		if ( wheel ) Steer();
		if ( down ) return;
		int arm = held;
		wantInHand = null;
		if ( wheel ) Pick( inventory, arm );
		else QuickChange( inventory, arm );
		held = -1;
		wheel = false;
		GiveLookBack();
	}

	void Hold( int arm )
	{
		held = arm;
		sinceHeld = 0;
		wheel = false;
		if ( !shown || tapped >= 0 || closed >= 0 )
		{
			shown = true;
			sinceShown = 0;
		}
		tapped = -1;
		closed = -1;
		crossLit = arm;
	}

	/// <summary>Held long enough: the arm's wheel opens, lit on what is in hand (else the arm's current entry), the view held still.</summary>
	void Open( Player player, PlayerInventory inventory )
	{
		wheel = true;
		sinceWheel = 0;
		pointer = Vector2.Zero;
		rolled = 0f;
		lit = PlaceOf( held, inventory.ActiveWeapon );
		if ( lit < 0 && held == Item && items.IsValid() ) lit = PlaceOf( Item, items.WornItem );
		if ( lit < 0 ) lit = PlaceOf( held, Current( held ) );
		if ( lit < 0 ) lit = 0;
		var controller = player.Controller;
		if ( controller.IsValid() && controller.UseLookControls )
		{
			controller.UseLookControls = false;
			controller.GameObject.Tags.Add( LookTag );
			lookTakenFrom = controller;
		}
	}

	/// <summary>The pointer follows the mouse (the view held still), and lights the place nearest its way; the wheel steps it.</summary>
	void Steer()
	{
		var look = Input.AnalogLook;
		pointer = pointer + new Vector2( 0f - look.yaw, 0f - look.pitch );
		if ( pointer.Length > Reach ) pointer = pointer.Normal * Reach;
		var placesOf = PlacesOf( held );
		if ( pointer.Length > DeadZone )
		{
			float way = MathF.Atan2( pointer.y, pointer.x ).RadianToDegree();
			float best = 1000f;
			for ( int p = 0; p < placesOf.Length; p++ )
			{
				var to = placesOf[p] - WheelAt[held];
				float off = MathF.Abs( Angles.NormalizeAngle( MathF.Atan2( to.y, to.x ).RadianToDegree() - way ) );
				if ( off >= best ) continue;
				best = off;
				lit = p;
			}
		}
		// The wheel steps a place a notch (a wheel that turns in fractions adds up to whole notches; taken in
		// BeforeControls, or here)
		float roll = Input.MouseWheel.y;
		if ( roll != 0f )
		{
			rolled += roll;
			Input.MouseWheel = Vector2.Zero;
		}
		int steps = (int)rolled;
		rolled -= steps;
		if ( steps != 0 )
		{
			int n = placesOf.Length;
			lit = ( ( lit - steps ) % n + n ) % n;
			var to = placesOf[lit] - WheelAt[held];
			pointer = to.Normal * Reach;
		}
	}

	static Vector2[] PlacesOf( int arm )
	{
		if ( arm == Primary ) return PrimaryPlaces;
		if ( arm == Secondary ) return SecondaryPlaces;
		if ( arm == Support ) return SupportPlaces;
		return ItemPlaces;
	}

	/// <summary>Let go with the wheel open: the lit entry is equipped (an empty item place puts the item in hand away).</summary>
	void Pick( PlayerInventory inventory, int arm )
	{
		var weapon = At( arm, lit );
		if ( weapon != null ) Equip( inventory, weapon );
		else if ( arm == Item )
		{
			PutItemAway( inventory );
			if ( items.IsValid() ) items.TakeOffWorn();
		}
		closed = arm;
		sinceClosed = 0;
	}

	/// <summary>
	/// A tap, the game's quick change: the arm in hand changes to its next entry (the primary's other, the secondary's
	/// other, the next support weapon); another arm's current entry is equipped; the items toggle.
	/// </summary>
	void QuickChange( PlayerInventory inventory, int arm )
	{
		tapped = arm;
		sinceTapped = 0;
		var active = inventory.ActiveWeapon;
		int inHand = active.IsValid() ? ArmOf( active ) : -1;
		if ( arm == Item )
		{
			// One of the game's in hand is put away; worn beside the weapon (the NVG, the full stealth camo) one goes on or comes
			// off, whatever is in hand; then a tool of Sandbox's in hand is put away
			if ( IsGameItem( active ) ) PutItemAway( inventory );
			else if ( ToggleWorn() ) return;
			else if ( inHand == Item ) PutItemAway( inventory );
			else Equip( inventory, Current( Item ) );
			return;
		}
		if ( inHand == arm )
		{
			int from = PlaceOf( arm, active );
			int n = ArmPlaces[arm];
			for ( int step = 1; step < n; step++ )
			{
				var next = At( arm, ( from + step ) % n );
				if ( next == null || next == active ) continue;
				Equip( inventory, next );
				return;
			}
			return;
		}
		Equip( inventory, Current( arm ) );
	}

	/// <summary>
	/// What is worn beside the weapon comes off (and stays the one a tap puts on, whatever item he had out since), or the
	/// current item goes on, if it is one to wear so. False when it is neither.
	/// </summary>
	bool ToggleWorn()
	{
		if ( !items.IsValid() ) return false;
		if ( items.WornItem != null )
		{
			chosen[Item] = items.WornItem;
			items.TakeOffWorn();
			return true;
		}
		var current = Current( Item );
		if ( !items.WearsApart( current ) ) return false;
		items.PutOn( current );
		return true;
	}

	/// <summary>
	/// A weapon taken in hand. The NVG and the full stealth camo go on instead: the gun in his hand stays, and another
	/// of the game's items there is put away (the game has one item at a time).
	/// </summary>
	void Equip( PlayerInventory inventory, BaseCombatWeapon weapon )
	{
		if ( weapon == null || !weapon.IsValid() || inventory.ActiveWeapon == weapon ) return;
		if ( items.IsValid() && items.WearsApart( weapon ) )
		{
			chosen[Item] = weapon;
			// (with its battery empty, what he has out stays)
			if ( !items.CanPutOn( weapon ) ) return;
			if ( IsGameItem( inventory.ActiveWeapon ) ) PutItemAway( inventory );
			items.PutOn( weapon );
			return;
		}
		inventory.SwitchWeapon( weapon );
	}

	/// <summary>One of the game's items (the mount's), rather than a tool of Sandbox's or a weapon.</summary>
	static bool IsGameItem( BaseCombatWeapon weapon )
	{
		return MgsvItemFacts.Of( weapon ).What != MgsvItemFacts.NoItem;
	}

	/// <summary>What was in hand before the item there, or the last weapon where that has gone; null for nothing.</summary>
	BaseCombatWeapon BeforeItem()
	{
		if ( beforeItem == null ) return null;
		if ( beforeItem.IsValid() && present.Contains( beforeItem ) ) return beforeItem;
		return lastWeapon != null && lastWeapon.IsValid() && present.Contains( lastWeapon ) ? lastWeapon : null;
	}

	/// <summary>The item in hand put away: back to the last weapon (after one of the game's items, to what was in hand before it), or nothing in hand.</summary>
	void PutItemAway( PlayerInventory inventory )
	{
		var active = inventory.ActiveWeapon;
		if ( !active.IsValid() || ArmOf( active ) != Item ) return;
		var back = lastWeapon != null && lastWeapon.IsValid() && present.Contains( lastWeapon ) ? lastWeapon : null;
		if ( IsGameItem( active ) ) back = BeforeItem();
		if ( back != null ) inventory.SwitchWeapon( back );
		else inventory.SwitchWeapon( null, true );
	}

	/// <summary>Whatever was held is let go without equipping anything, and the view given back.</summary>
	void Cancel()
	{
		if ( held >= 0 || wheel )
		{
			held = -1;
			wheel = false;
			shown = false;
		}
		GiveLookBack();
	}

	void GiveLookBack()
	{
		if ( lookTakenFrom.IsValid() )
		{
			if ( !lookTakenFrom.UseLookControls ) lookTakenFrom.UseLookControls = true;
			lookTakenFrom.GameObject.Tags.Remove( LookTag );
		}
		lookTakenFrom = null;
	}

	/// <summary>The view given back where a wheel took it and this script lost track of it (its fields new after a reload).</summary>
	void GiveLookBackLost( Player player )
	{
		if ( lookTakenFrom != null || !player.IsValid() ) return;
		var controller = player.Controller;
		if ( !controller.IsValid() || !controller.GameObject.Tags.Has( LookTag ) ) return;
		if ( !controller.UseLookControls ) controller.UseLookControls = true;
		controller.GameObject.Tags.Remove( LookTag );
	}

	// ---- Sandbox's own weapon bar ----

	/// <summary>
	/// Sandbox's weapon bar (its number keys, wheel and list) off while the body is on, and on again once it comes off
	/// (only if it was switched off here, or once when it is first found: a copy before a script reload may have left it
	/// off, or a joining machine received it off from the host). Found again when the scene changes; once off the
	/// scene no longer lists it, so the one switched off is kept.
	/// </summary>
	void KeepSandboxBar( bool on )
	{
		if ( barScene != Scene || ( !sandboxBar.IsValid() && sinceBarSought > 5f ) ) FindSandboxBar();
		if ( !sandboxBar.IsValid() ) return;
		if ( on )
		{
			if ( sandboxBar.Enabled )
			{
				sandboxBar.Enabled = false;
				barOffByUs = true;
			}
		}
		else if ( barOffByUs || barNew )
		{
			if ( !sandboxBar.Enabled ) sandboxBar.Enabled = true;
			barOffByUs = false;
		}
		barNew = false;
	}

	void FindSandboxBar()
	{
		barScene = Scene;
		sinceBarSought = 0;
		barOffByUs = false;
		sandboxBar = Scene.Get<Inventory>();
		if ( !sandboxBar.IsValid() )
		{
			foreach ( var go in Scene.GetAllObjects( false ) )
			{
				var bar = go.GetComponent<Inventory>( true );
				if ( !bar.IsValid() ) continue;
				sandboxBar = bar;
				break;
			}
		}
		barNew = sandboxBar.IsValid();
	}

	// The bar is saved with the scene: on while a save is taken (saving is done at once: the next frame switches it
	// off again, whether or not the save went through)
	void Global.ISaveEvents.BeforeSave( string filename )
	{
		if ( barOffByUs && sandboxBar.IsValid() && !sandboxBar.Enabled ) sandboxBar.Enabled = true;
	}

	protected override void OnDisabled()
	{
		Cancel();
		ShowWords( false );
		if ( barOffByUs && sandboxBar.IsValid() && !sandboxBar.Enabled ) sandboxBar.Enabled = true;
		barOffByUs = false;
	}

	protected override void OnDestroy()
	{
		GiveLookBack();
		if ( barOffByUs && sandboxBar.IsValid() && !sandboxBar.Enabled ) sandboxBar.Enabled = true;
		barOffByUs = false;
		if ( words != null ) words.Delete( true );
		words = null;
		if ( phrases != null ) phrases.Delete( true );
		phrases = null;
	}

	// ---- Drawing ----

	protected override void OnPreRender()
	{
		var camera = Scene.Camera;
		bool any = shown || tapped >= 0 || closed >= 0;
		// Shown where Sandbox would show its weapon bar (not with the HUD or hotbar off, or in photo mode)
		if ( camera == null || !any || tracked == null || !Hud.IsVisible( HudElement.Inventory ) )
		{
			ShowWords( false );
			return;
		}
		var size = camera.ScreenRect.Size;
		if ( size.y < 1f )
		{
			ShowWords( false );
			return;
		}
		unit = size.y / ReferenceHeight * UnitsAt1080;
		middle = size * 0.5f;
		spriteCount = 0;

		float cross = Ease( sinceShown / InTime );
		AddCross( cross );
		bool panel = false;
		if ( held >= 0 && wheel ) panel = AddWheel( held, Ease( sinceWheel / OpenTime ) );
		else if ( closed >= 0 )
		{
			float left = 1f - sinceClosed / CloseTime;
			if ( left > 0f ) panel = AddWheel( closed, Ease( left ) );
			else
			{
				closed = -1;
				shown = false;
			}
		}
		if ( tapped >= 0 && sinceTapped > GoneTime )
		{
			tapped = -1;
			if ( held < 0 ) shown = false;
		}
		if ( !panel ) ShowWords( false );

		using var painter = camera.BeginHud();
		painter.Stroke = Stroke.None;
		for ( int i = 0; i < spriteCount; i++ )
		{
			var s = sprites[i];
			if ( s.Turned )
			{
				painter.Translate( s.Pivot );
				painter.Rotate( s.Turn );
			}
			painter.Texture( s.Texture, s.Rect, s.Tint, FilterMode.Bilinear );
			if ( s.Turned )
			{
				float turnBack = 0f - s.Turn;
				Vector2 away = s.Pivot * -1f;
				painter.Rotate( turnBack );
				painter.Translate( away );
			}
		}
	}

	/// <summary>
	/// The cross: an arm's box an arm (the arm's current entry, or the empty box) with its name above, the held arm lit
	/// and the arrow at the middle pointing at it. It comes in sliding along x; an open wheel takes its arm's place and
	/// the others go; after a tap the chosen arm blinks, stays, and slides off towards the middle as the others go.
	/// </summary>
	void AddCross( float coming )
	{
		for ( int a = 0; a < Arms; a++ )
		{
			float alpha = coming;
			var at = CrossAt[a] + new Vector2( SlideFrom[a] * ( 1f - coming ), 0f );
			if ( held >= 0 && wheel ) alpha *= 1f - MathF.Min( 1f, sinceWheel / OffTime );
			else if ( closed >= 0 ) alpha = 0f;
			else if ( tapped >= 0 )
			{
				if ( a != tapped ) alpha *= 1f - MathF.Min( 1f, sinceTapped / OffTime );
				else
				{
					alpha *= Blink( sinceTapped );
					if ( sinceTapped > StayTime )
					{
						float going = MathF.Min( 1f, ( sinceTapped - StayTime ) / ( GoneTime - StayTime ) );
						at = at + LeaveBy[a] * going;
						alpha *= 1f - going;
					}
				}
			}
			if ( alpha <= 0.01f ) continue;
			bool on = a == crossLit;
			var current = OnCross( a );
			AddBox( at, current, on, alpha );
			var label = LabelAt[a] + ( at - CrossAt[a] );
			AddLine( MgsvGameText.Upper( ArmTextOf( a, current, -1 ) ), label, on ? LitForward : 0f, LabelHigh, Color.White.WithAlpha( LabelAlpha * alpha ) );
		}
		// The arrow at the middle, at the lit arm (not once a wheel is open; after a tap going with the other arms)
		float arrowAlpha = coming;
		if ( tapped >= 0 ) arrowAlpha *= 1f - MathF.Min( 1f, sinceTapped / OffTime );
		else if ( held < 0 || wheel ) arrowAlpha = 0f;
		if ( crossLit >= 0 && arrowAlpha > 0.01f )
		{
			var arrow = Picture( CrossArrow );
			if ( arrow != null )
			{
				var picture = arrow.Size * ( unit / PicturePixelsPerUnit );
				var rect = new Rect( new Vector2( 0f, 0f - CrossArrowPoke * unit ) - picture * 0.5f, picture );
				AddTurned( arrow, rect, Screen( Vector2.Zero ), 0f - ArrowTurn[crossLit], Color.White.WithAlpha( arrowAlpha ) );
			}
		}
	}

	/// <summary>An arm's entry on the cross: its current one; of the items the one worn, unless one of the game's is in hand.</summary>
	BaseCombatWeapon OnCross( int arm )
	{
		if ( arm != Item || !items.IsValid() || items.WornItem == null ) return Current( arm );
		return tracked.IsValid() && IsGameItem( tracked.ActiveWeapon ) ? Current( arm ) : items.WornItem;
	}

	/// <summary>The chosen arm's blink after a tap: off at 0, on at 5 frames, off at 10, on from 15.</summary>
	static float Blink( float time )
	{
		float f = time / Frame;
		if ( f >= 15f ) return 1f;
		float within = ( f % 10f ) / 5f;
		return within <= 1f ? within : 2f - within;
	}

	/// <summary>
	/// An arm's wheel, open by <paramref name="open"/> (0 shut, 1 open; opening, or closing after a pick): its places sliding out from its middle, the lit one brought forward, the pointer at the middle turned to
	/// it, its name, and the description panel with the lit entry's name. True when the panel's words are to show.
	/// </summary>
	bool AddWheel( int arm, float open )
	{
		var placesOf = PlacesOf( arm );
		var centre = WheelAt[arm];
		for ( int p = 0; p < placesOf.Length; p++ )
		{
			var at = centre + ( placesOf[p] - centre ) * open;
			AddBox( at, At( arm, p ), p == lit, open );
		}
		// The pointer: from the middle out towards the lit place, in the game's eight steps of 45 degrees
		var pointerPicture = Picture( WheelArrow );
		if ( pointerPicture != null && lit >= 0 && lit < placesOf.Length )
		{
			var way = placesOf[lit] - centre;
			float angle = MathF.Atan2( way.y, way.x ).RadianToDegree();
			float turn = MathF.Round( Angles.NormalizeAngle( angle - 180f ) / 45f ) * 45f;
			var picture = pointerPicture.Size * ( unit / PicturePixelsPerUnit );
			// The picture's middle is the layout's, 10 below the wheel's middle at rest; poked out along its way at rest
			float restWay = ( 180f + WheelRestTurn ).DegreeToRadian();
			var poke = new Vector2( MathF.Cos( restWay ), 0f - MathF.Sin( restWay ) ) * ( WheelArrowPoke * unit );
			var fromPivot = new Vector2( 0f - WheelRest.x * unit, WheelRest.y * unit ) + poke;
			var rect = new Rect( fromPivot - picture * 0.5f, picture );
			AddTurned( pointerPicture, rect, Screen( centre ), 0f - ( turn - WheelRestTurn ), Color.White.WithAlpha( open ) );
		}
		// The arm's name at its middle (the primary's, hip or back, by the lit place)
		AddLine( MgsvGameText.Upper( ArmTextOf( arm, null, lit ) ), TitleAt[arm], 0f, TitleLineHigh,
			new Color( TitleRed, TitleGreen, TitleBlue, LabelAlpha * open ) );
		// The description panel, coming forward as the wheel opens (from 10 in front) and going back as it closes; its
		// words only once its pictures are there
		var back = Picture( PanelBack );
		var bar = Picture( PanelBar );
		if ( back == null || bar == null ) return false;
		float near = CameraDepth / ( CameraDepth - PanelFrom * ( 1f - open ) );
		float panelUnit = unit * near;
		var shift = PanelAt[arm] - PanelRest;
		var tint = Color.White.WithAlpha( open );
		AddLayout( back, shift, panelUnit, tint );
		AddLayout( bar, shift, panelUnit, tint );
		ShowPanelWords( arm, At( arm, lit ), open, panelUnit );
		return true;
	}

	/// <summary>
	/// One box as the game's menu shows it, flat, centred on a layout point: lit (brought forward, its contents
	/// brighter, its lighter frame), or not. An empty place is the dark box and its brackets alone, as the game's
	/// captures show them (with the name NONE, the game's word, when the mount gives it).
	/// </summary>
	void AddBox( Vector2 at, BaseCombatWeapon weapon, bool on, float alpha )
	{
		bool empty = weapon == null || !weapon.IsValid();
		float z = on ? LitForward : 0f;
		float near = CameraDepth / ( CameraDepth - z );
		float boxUnit = unit * near;
		// Perspective: a point brought forward moves out from the middle of the screen as it grows
		var centre = middle + new Vector2( at.x, 0f - at.y ) * boxUnit;
		float contents = ( on ? LitAlpha : UnlitAlpha ) * alpha;
		var white = Color.White.WithAlpha( alpha );
		if ( !empty ) AddAt( BoxGlow, centre, boxUnit, 1f, Color.White.WithAlpha( contents ) );
		AddAt( BoxPanel, centre, boxUnit, 1f, white );
		AddAt( BoxLeftBracket, centre, boxUnit, BracketScale, white );
		AddAt( BoxRightBracket, centre, boxUnit, BracketScale, white );
		if ( on ) AddAt( BoxLitFrame, centre, boxUnit, 1f, white );
		if ( empty )
		{
			string none = MgsvGameText.Upper( NoneText );
			if ( !string.IsNullOrEmpty( none ) )
				AddText( none, nameFont, centre, boxUnit, NameLeft, true, NameTop, NameBottom, NameEnd, Color.White.WithAlpha( TextAlpha * contents ) );
			return;
		}

		var icon = weapon.DisplayIcon;
		if ( Usable( icon ) )
		{
			float fit = MathF.Min( IconHalfWidth * 2f * boxUnit / icon.Width, IconHalfHeight * 2f * boxUnit / icon.Height );
			var size = new Vector2( icon.Width * fit, icon.Height * fit );
			Add( icon, new Rect( centre + new Vector2( IconX, 0f - IconY ) * boxUnit - size * 0.5f, size ), Color.White.WithAlpha( contents ) );
		}
		var text = Color.White.WithAlpha( TextAlpha * contents );
		string name = NameOf( weapon );
		if ( !string.IsNullOrEmpty( name ) ) AddText( name, nameFont, centre, boxUnit, NameLeft, true, NameTop, NameBottom, NameEnd, text );
		// The damage tag under the name (DMG, STN, ZZZ: the game's word), where the mount gives the weapon's facts
		var facts = MgsvWeaponFacts.Of( weapon.GameObject );
		string tag = facts.DamageLabel();
		if ( !string.IsNullOrEmpty( tag ) )
		{
			AddAt( BoxTag, centre, boxUnit, MgsvWeaponFacts.TagScale, MgsvWeaponFacts.TagTint( facts.Damage ).WithAlpha( MgsvWeaponFacts.TagAlpha * contents ) );
			var tagAt = centre + new Vector2( MgsvWeaponFacts.TagX, 0f - MgsvWeaponFacts.TagY ) * boxUnit;
			float grey = MgsvWeaponFacts.TagTextGrey;
			AddCentred( tag.ToUpperInvariant(), tagFont, tagAt, MgsvWeaponFacts.TagTextHigh * boxUnit, new Color( grey, grey, grey, MgsvWeaponFacts.TagTextAlpha * contents ) );
		}
		var item = MgsvItemFacts.Of( weapon );
		if ( item.What != MgsvItemFacts.NoItem )
		{
			// The game's items: how many are left, red at none, or the unlimited sign for one never used up
			int count = MgsvItemFacts.CountOf( weapon );
			var tone = count == 0 ? new Color( SpentRed, SpentGreen, SpentBlue, TextAlpha * contents ) : text;
			if ( count < 0 ) AddAt( BoxUnlimited, centre, boxUnit, 1f, Color.White.WithAlpha( contents ) );
			else AddText( Shown( count ), countFont, centre, boxUnit, CountRight, false, CountTop, CountBottom, 0f, tone );
			return;
		}
		if ( !weapon.UsesAmmo ) return;
		if ( weapon.UsesClips )
		{
			int reserve = weapon.Ammo1;
			var tone = text;
			if ( reserve != Bottomless && reserve <= 0 ) tone = new Color( SpentRed, SpentGreen, SpentBlue, TextAlpha * contents );
			string count = reserve != Bottomless ? Shown( weapon.Clip1 ) + "/" + Shown( reserve ) : Shown( weapon.Clip1 );
			AddText( count, countFont, centre, boxUnit, CountRight, false, CountTop, CountBottom, 0f, tone );
		}
		else
		{
			int left = weapon.Ammo1;
			if ( left == Bottomless ) AddAt( BoxUnlimited, centre, boxUnit, 1f, Color.White.WithAlpha( contents ) );
			else AddText( Shown( left ), countFont, centre, boxUnit, CountRight, false, CountTop, CountBottom, 0f, text );
		}
	}

	/// <summary>A weapon's name as the box shows it: Sandbox's phrases looked up, upper case (kept a while: looked up again every few seconds, should the language change).</summary>
	string NameOf( BaseCombatWeapon weapon )
	{
		// The game's own name in the player's language where the mount gives the weapon's facts, else Sandbox's
		string game = MgsvWeaponFacts.Of( weapon.GameObject ).Name();
		string name = game ?? weapon.DisplayName;
		if ( string.IsNullOrEmpty( name ) ) return null;
		if ( sinceNamesKept > 5f )
		{
			sinceNamesKept = 0;
			shownNames.Clear();
		}
		string shown;
		if ( shownNames.TryGetValue( name, out shown ) ) return shown;
		shown = ( game != null ? game : Phrase( name ) ).ToUpperInvariant();
		shownNames[name] = shown;
		return shown;
	}

	/// <summary>
	/// An arm's name's lang id: the primary's is the hip's or the back's, by its place (or, -1, by where its weapon is).
	/// </summary>
	string ArmTextOf( int arm, BaseCombatWeapon weapon, int place )
	{
		if ( arm != Primary ) return ArmText[arm];
		if ( place < 0 && weapon != null && weapon.IsValid() ) place = PlaceOf( Primary, weapon );
		return place == 1 ? BackPrimaryText : ArmText[Primary];
	}

	/// <summary>
	/// One line of text in the box's name font, centred on a layout point's x, its top at the point's y, a line
	/// <paramref name="high"/> units high; brought forward by <paramref name="z"/> as a box is.
	/// </summary>
	void AddLine( string text, Vector2 at, float z, float high, Color tint )
	{
		if ( string.IsNullOrEmpty( text ) || !nameFont.Ready() ) return;
		float lineUnit = unit * ( CameraDepth / ( CameraDepth - z ) );
		var top = middle + new Vector2( at.x, 0f - at.y ) * lineUnit;
		float px = lineUnit / FontPixelsPerUnit;
		float across = 0f;
		for ( int i = 0; i < text.Length; i++ ) across += Step( nameFont, text[i] );
		float pen = top.x - across * px * 0.5f;
		float lineTop = top.y + ( high * lineUnit - nameFont.LineHeight * px ) * 0.5f;
		for ( int i = 0; i < text.Length; i++ )
		{
			int code = text[i];
			var glyph = nameFont.Glyph( code );
			if ( glyph != null )
			{
				var picture = Picture( glyph.Path );
				if ( picture != null )
				{
					var box = glyph.Box;
					Add( picture, new Rect( pen + box.x * px, lineTop + box.y * px, box.z * px, box.w * px ), tint );
				}
			}
			pen += Step( nameFont, code ) * px;
		}
	}

	/// <summary>One line of text centred on a screen point, <paramref name="high"/> pixels high (the font's line).</summary>
	void AddCentred( string text, MgsvPlayerHudFont font, Vector2 at, float high, Color tint )
	{
		if ( string.IsNullOrEmpty( text ) || !font.Ready() || font.LineHeight <= 0f ) return;
		float px = high / font.LineHeight;
		float across = 0f;
		for ( int i = 0; i < text.Length; i++ ) across += Step( font, text[i] );
		float pen = at.x - across * px * 0.5f;
		float top = at.y - high * 0.5f;
		for ( int i = 0; i < text.Length; i++ )
		{
			int code = text[i];
			var glyph = font.Glyph( code );
			if ( glyph != null )
			{
				var picture = Picture( glyph.Path );
				if ( picture != null )
				{
					var box = glyph.Box;
					Add( picture, new Rect( pen + box.x * px, top + box.y * px, box.z * px, box.w * px ), tint );
				}
			}
			pen += Step( font, code ) * px;
		}
	}

	static string Shown( int value )
	{
		if ( value < 0 ) value = 0;
		if ( value > MostShown ) return MostShown.ToString() + "+";
		return value.ToString();
	}

	/// <summary>
	/// Text in one of the game's fonts in a box (as the HUD's box lays it): from <paramref name="anchor"/> (units from
	/// the box's middle) to the right, or ending there; its line centred between top and bottom; past
	/// <paramref name="end"/> left out.
	/// </summary>
	void AddText( string text, MgsvPlayerHudFont font, Vector2 centre, float boxUnit, float anchor, bool fromLeft, float top, float bottom, float end, Color tint )
	{
		if ( !font.Ready() ) return;
		float px = boxUnit / FontPixelsPerUnit;
		float lineMiddle = centre.y - ( top + bottom ) * 0.5f * boxUnit;
		float lineTop = lineMiddle - font.LineHeight * px * 0.5f;
		float pen = centre.x + anchor * boxUnit;
		if ( !fromLeft )
		{
			float across = 0f;
			for ( int i = 0; i < text.Length; i++ ) across += Step( font, text[i] );
			pen -= across * px;
		}
		float limit = centre.x + end * boxUnit;
		for ( int i = 0; i < text.Length; i++ )
		{
			int code = text[i];
			var glyph = font.Glyph( code );
			float step = Step( font, code ) * px;
			if ( fromLeft && end != 0f && pen + step > limit ) break;
			if ( glyph != null )
			{
				var picture = Picture( glyph.Path );
				if ( picture != null )
				{
					var box = glyph.Box;
					Add( picture, new Rect( pen + box.x * px, lineTop + box.y * px, box.z * px, box.w * px ), tint );
				}
			}
			pen += step;
		}
	}

	static float Step( MgsvPlayerHudFont font, int code )
	{
		var glyph = font.Glyph( code );
		if ( glyph != null ) return glyph.Advance;
		if ( code != ' ' ) return 0f;
		var zero = font.Glyph( '0' );
		return zero != null ? zero.Advance : 0f;
	}

	// ---- The description's words ----

	/// <summary>
	/// The panel's words over its pictures: the lit entry's name on the title bar (dark on the light bar), and under
	/// it its description (the game's text, from the mount when it gives it). Nothing for an empty place.
	/// </summary>
	void ShowPanelWords( int arm, BaseCombatWeapon weapon, float open, float panelUnit )
	{
		if ( weapon == null )
		{
			ShowWords( false );
			return;
		}
		if ( words == null )
		{
			var screen = GameObject.GetOrAddComponent<ScreenPanel>();
			screen.AutoScreenScale = false;
			screen.Scale = 1f;
			// Under Sandbox's own HUD panel (100), as the HUD's box
			screen.ZIndex = 99;
			words = new Panel();
			words.Parent = screen.GetPanel();
			wordsTitle = new Label();
			wordsTitle.Parent = words;
			wordsBody = new Label();
			wordsBody.Parent = words;
			wordsShown = true;
		}
		var c = System.Globalization.CultureInfo.InvariantCulture;
		var from = PanelAt[arm] + new Vector2( TextX, TitleTop );
		var corner = middle + new Vector2( from.x, 0f - from.y ) * panelUnit;
		string style = "position:absolute;pointer-events:none;flex-direction:column;left:" + corner.x.ToString( "0.#", c )
			+ "px;top:" + corner.y.ToString( "0.#", c ) + "px;width:" + ( TextWide * panelUnit ).ToString( "0.#", c ) + "px;opacity:"
			+ open.ToString( "0.##", c ) + ";";
		if ( style != wordsStyle )
		{
			wordsStyle = style;
			words.Style.Set( style );
		}
		string titleStyle = "height:" + ( TitleHigh * panelUnit ).ToString( "0.#", c ) + "px;align-items:center;font-size:"
			+ ( TitleSize * panelUnit ).ToString( "0.#", c ) + "px;font-weight:700;color:rgba(0,0,0,0.9);";
		if ( titleStyle != wordsTitleStyle )
		{
			wordsTitleStyle = titleStyle;
			wordsTitle.Style.Set( titleStyle );
		}
		string bodyStyle = "margin-top:" + ( ( TitleTop - BodyTop - TitleHigh ) * panelUnit ).ToString( "0.#", c ) + "px;font-size:"
			+ ( BodySize * panelUnit ).ToString( "0.#", c ) + "px;color:rgba(230,255,255,0.9);white-space:normal;";
		if ( bodyStyle != wordsBodyStyle )
		{
			wordsBodyStyle = bodyStyle;
			wordsBody.Style.Set( bodyStyle );
		}
		string title = NameOf( weapon );
		if ( title == null ) title = "";
		// Set as plain text: a name is never a "#token" again (that was looked up already)
		if ( wordsTitle.Text != title ) wordsTitle.Text = title.StartsWith( "#" ) ? "#" + title : title;
		string body = DescriptionOf( weapon );
		if ( body == null ) body = "";
		if ( wordsBody.Text != body ) wordsBody.Text = body.StartsWith( "#" ) ? "#" + body : body;
		ShowWords( true );
	}

	/// <summary>The game's description of a weapon or item, in the player's language, where the mount gives its facts.</summary>
	static string DescriptionOf( BaseCombatWeapon weapon )
	{
		return MgsvWeaponFacts.Of( weapon.GameObject ).Description();
	}

	void ShowWords( bool show )
	{
		if ( words == null || wordsShown == show ) return;
		wordsShown = show;
		words.Style.Set( "display", show ? "flex" : "none" );
	}

	/// <summary>
	/// A name as Sandbox shows it: "#token" is a phrase in the player's language (looked up by an unshown label, as the
	/// HUD does), "##text" is "#text", anything else as it is; a phrase not found shows its token's last part.
	/// </summary>
	string Phrase( string text )
	{
		if ( text.Length < 2 || text[0] != '#' ) return text;
		if ( text[1] == '#' ) return text.Substring( 1 );
		string token = text.Substring( 1 );
		string phrase = null;
		try
		{
			if ( phrases == null ) phrases = new Label();
			phrases.Text = text;
			phrase = phrases.Text;
		}
		catch ( Exception e )
		{
			Log.Warning( "MGSV Player: couldn't look up the phrase " + token + ": " + e.Message );
		}
		if ( !string.IsNullOrEmpty( phrase ) && phrase != token && phrase != text ) return phrase;
		var parts = token.Split( '.' );
		for ( int i = parts.Length - 1; i >= 0; i-- )
			if ( parts[i].Length > 0 && parts[i] != "title" && parts[i] != "name" ) return parts[i];
		return token;
	}

	// ---- Laying pictures out ----

	/// <summary>A layout point (x right, y up, from the middle of the screen) on the screen, in pixels.</summary>
	Vector2 Screen( Vector2 at )
	{
		return middle + new Vector2( at.x, 0f - at.y ) * unit;
	}

	/// <summary>
	/// One of the layout's pictures (centred on the layout's middle), moved by <paramref name="shift"/> units, at
	/// <paramref name="layoutUnit"/> pixels a unit (larger brought forward, about the middle of the screen).
	/// </summary>
	void AddLayout( Texture picture, Vector2 shift, float layoutUnit, Color tint )
	{
		var size = picture.Size * ( layoutUnit / PicturePixelsPerUnit );
		var at = middle + new Vector2( shift.x, 0f - shift.y ) * layoutUnit;
		Add( picture, new Rect( at - size * 0.5f, size ), tint );
	}

	/// <summary>The pictures every use needs, from the moment the body is on (one a frame, as any picture).</summary>
	void Preload()
	{
		for ( int i = 0; i < Fixed.Length; i++ )
			if ( Picture( Fixed[i] ) == null && !asked.Contains( Fixed[i] ) ) return;
	}

	/// <summary>One of the box's pictures (centred on the box's middle) at a box's middle on the screen, at its size times <paramref name="times"/>.</summary>
	void AddAt( string path, Vector2 centre, float boxUnit, float times, Color tint )
	{
		var picture = Picture( path );
		if ( picture == null ) return;
		var size = picture.Size * ( boxUnit / PicturePixelsPerUnit * times );
		Add( picture, new Rect( centre - size * 0.5f, size ), tint );
	}

	void Add( Texture texture, Rect rect, Color tint )
	{
		var s = Next();
		s.Texture = texture;
		s.Rect = rect;
		s.Tint = tint;
	}

	/// <summary>A picture turned clockwise on the screen by <paramref name="turn"/> degrees about <paramref name="pivot"/> (its rect from the pivot).</summary>
	void AddTurned( Texture texture, Rect fromPivot, Vector2 pivot, float turn, Color tint )
	{
		var s = Next();
		s.Texture = texture;
		s.Rect = fromPivot;
		s.Tint = tint;
		s.Turned = true;
		s.Turn = turn;
		s.Pivot = pivot;
	}

	MgsvPlayerHudSprite Next()
	{
		if ( spriteCount == sprites.Count ) sprites.Add( new MgsvPlayerHudSprite() );
		var s = sprites[spriteCount];
		spriteCount++;
		s.Cut = false;
		s.Turned = false;
		s.Turn = 0f;
		return s;
	}

	/// <summary>Slow at both ends, 0 to 1.</summary>
	static float Ease( float t )
	{
		if ( t <= 0f ) return 0f;
		if ( t >= 1f ) return 1f;
		return t * t * ( 3f - 2f * t );
	}

	// ---- Loading ----

	/// <summary>A picture of the game's once it has loaded (asked for the first time it's wanted, one a frame), else null.</summary>
	Texture Picture( string path )
	{
		Texture picture;
		if ( pictures.TryGetValue( path, out picture ) ) return Usable( picture ) ? picture : null;
		if ( loadedFrame == frame || !asked.Add( path ) ) return null;
		loadedFrame = frame;
		picture = Texture.Load( path, false );
		pictures[path] = picture;
		if ( !Usable( picture ) ) Log.Warning( "MGSV Player: the menu picture " + path + " didn't load (is The Phantom Pain mounted?)" );
		return Usable( picture ) ? picture : null;
	}

	static bool Usable( Texture picture )
	{
		return picture != null && picture.IsValid() && !picture.IsError && picture.Width > 1;
	}
}

/// <summary>
/// On the local player's object, first among its components (MgsvEquipMenu keeps it there): hears of his controls
/// before anything else on him (Sandbox's Player reads his weapon's keys then), and lets the menu take the keys it
/// needs first.
/// </summary>
public sealed class MgsvEquipKeys : Component, PlayerController.IEvents
{
	[Property] public MgsvEquipMenu Menu { get; set; }

	void PlayerController.IEvents.PreInput()
	{
		if ( Menu.IsValid() ) Menu.BeforeControls();
		var items = GetComponent<MgsvItems>();
		if ( items.IsValid() ) items.BeforeControls();
	}
}

/// <summary>On the host: who dropped a weapon, and when (see MgsvEquipMenu's pickup refusal).</summary>
public sealed class MgsvEquipDrop
{
	public Player Dropper;
	public float At;
}
