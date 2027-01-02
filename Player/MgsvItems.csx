//
// Using the game's items (the mount's MgsvItem, which only carries and shows them) while an MGSV body is worn. Without
// one they stay as the mount has them. Three kinds, as in the game:
//
// - The cardboard boxes: the box in hand is the box on him. It is Sandbox's active weapon like any other, so taking a gun
//   out takes the box off, and every machine makes its model by itself (MgsvItemLooks stands it over him).
// - Worn items (the NVG, the full stealth camo): never the active weapon. Sandbox has one hand, and in the game these
//   stay on while he shoots, so "worn" is a state of this component; the weapon menu turns it on and off (a tap on 4) and
//   the gun in his hand is left alone. A switch to one (Sandbox takes out what it gives) is refused. They run on batteries
//   that fill again while off.
// - Used items (the Phantom Cigar, the drugs, the short stealth camo): taken in hand with 4, a left click uses one up and
//   what he held before comes back.
// The game has one item equipped at a time: putting one of the first two kinds on takes the other off.
//
// Networking: the player's owner decides everything here (what is on, the batteries and timers) and syncs what the others
// see and hear. The host owns the inventory: it drops the box he dives out of, removes a broken one, and tells
// everyone how many of an item are left (MgsvItem.Count isn't synced). A respawn brings a new player object, so nothing
// here outlives a life.
//

/// <summary>
/// Every number of the items, in one place. They are ours, by feel: the game keeps its own in its executable, where nobody
/// has read them. Times are seconds, distances inches unless said otherwise.
/// </summary>
public static class MgsvItemNumbers
{
	// Batteries: how long one lasts worn, how long an empty one takes to fill while off, and the least part of it that
	// is worth putting on
	public const float NightBattery = 120f, NightRecharge = 60f;
	public const float CamoBattery = 60f, CamoRecharge = 90f;
	public const float LeastCharge = 0.05f;
	// Shooting or being hit shows him this long, then the camo hides him again
	public const float CamoShown = 1.5f;

	// How long one use lasts. The time items run by the real clock (they change the game's)
	public const float CamoBurst = 15f;
	public const float Steady = 60f;
	public const float Sense = 40f, SenseMetres = 50f;
	public const float Reflex = 10f, ReflexTime = 0.35f;
	public const float Smoke = 30f;

	// The Phantom Cigar: time runs this many times as fast at the most, and never faster than the physics can follow: Sandbox
	// takes at most two steps of a 50th of a second a frame (its project settings, which a script can't read), so at 60 frames a
	// second it is 2.3 times, at 144 it is 5.5. It speeds up once he has lit it, over a moment, and slows down over the last
	public const float SmokeTime = 6f;
	public const float PhysicsSteps = 2f, PhysicsStep = 0.02f;
	public const float SmokeLight = 2.5f, SmokeRise = 1.5f, SmokeFall = 0.7f;
	// Put out standing still, he puts it away for this long before what he held comes back (the cigar is in his hand until
	// then in the game's clip, of 5 s)
	public const float SmokeAway = 3.7f;
	// Somebody on to him within this many metres puts it out
	public const float AlarmMetres = 150f;
	// Acceleramin: how long time takes to slow down, and to come back
	public const float ReflexEase = 0.4f;
	// Pentazemin: what is left of a gun's scatter and of its sway
	public const float SteadySpread = 0.35f, SteadySway = 0.15f;
	// Noctocyanin fades out over its last seconds
	public const float SenseFade = 3f;
	// How the world looks as time runs slowly, and fast: colour, contrast, brightness, dark edges, glow (1, 1, 1, 0, 0 is as it is),
	// and how long that takes to come and go
	public const float ReflexColour = 0.45f, ReflexContrast = 1.12f, ReflexBright = 1.03f, ReflexEdge = 0.9f, ReflexGlow = 0f;
	public const float SmokeColour = 0.75f, SmokeContrast = 0.96f, SmokeBright = 1.05f, SmokeEdge = 0.7f, SmokeGlow = 1.3f;
	public const float MoodFade = 0.5f;

	// How many of each a full supply is (the boxes, the NVG and the full camo aren't used up)
	public const int CamoBursts = 1, Cigars = 10, Drugs = 3;

	// The boxes: how much damage one takes before it breaks (by its grade); and on a body that hasn't the game's moves in one,
	// the pace in it (Walk held, the crouched slow walk's), how high he lifts it to walk and how far it rocks (degrees)
	public const float BoxPace = 70f;
	public const float BoxLife = 100f, BoxLifePerGrade = 40f;
	public const float BoxLift = 4f, BoxSway = 1.5f;
	// The smoke box, broken: how wide its smoke, and how long it hangs
	public const float BoxSmokeRadius = 200f, BoxSmokeTime = 20f;

	// Another one of an item he carries, lying within this of him, fills his supply up (as near as Sandbox picks things up)
	public const float RefillReach = 48f;
	// A box he dived out of is solid to players again once he is this far from it, or after this long
	public const float BoxClear = 60f, BoxClearTime = 10f;

	// The NVG's view: how much of the game's colours is laid over what he sees (0 to 1), and the gamma its table is read with
	// (1: as it is); how far the exposure may open (Sandbox's camera stops at 3) and the stops on top; how fast it settles;
	// the light it adds of its own (everywhere, and a lamp at his eyes with its reach); grain, bloom and dark edges; and how
	// long it takes to come up
	public const float NightStrength = 0.95f, NightGamma = 2.2f;
	public const float NightExposure = 32f, NightStops = 0.7f, NightRate = 3f;
	public const float NightAmbient = 0.012f, NightLamp = 0.05f, NightLampReach = 1500f;
	public const float NightGrain = 0.12f, NightBloom = 1.4f, NightEdge = 0.8f;
	public const float NightFade = 0.25f;
	// The living it picks out: within how many metres, how thick their line, and how many at once (the nearest)
	public const float NightHeatMetres = 60f;
	public const float HeatLine = 0.2f;
	public const int HeatMost = 24;
	// The outlines are drawn before the eye's exposure, which lifts them as it does the dark: with the NVG on their colours are
	// this much of themselves (the exposure's ceiling, stops and all, is about 50 times)
	public const float NightGlow = 0.04f;

	// The stealth camo's glass: how much it bends what is behind it (1 not at all, 1.1 the most the shader is made for), how
	// much light it lets through, how dull its sheen; and the shimmer as it comes on: how much more it bends, and for how long
	public const float CamoBend = 1.015f, CamoClear = 0.94f, CamoRough = 0.35f;
	public const float CamoRippleBend = 0.08f, CamoRipple = 0.5f;
}

/// <summary>What an item of the mount is to this addon, read once from its components; <see cref="NoItem"/> for any other weapon.</summary>
public sealed class MgsvItemFacts
{
	public const int NoItem = 0, Box = 1, Night = 2, Camo = 3, CamoShort = 4, Cigar = 5, SteadyDrug = 6, SenseDrug = 7, ReflexDrug = 8;

	/// <summary>Which item (one of the constants).</summary>
	public int What = NoItem;
	/// <summary>The game's equip id ("EQP_IT_Nvg").</summary>
	public string EquipId;
	/// <summary>The mount's short name of it ("cbox_smoke").</summary>
	public string Slug;
	public int Grade;

	/// <summary>Worn beside a weapon (never in hand): the NVG and the full stealth camo.</summary>
	public bool Apart => What == Night || What == Camo;
	/// <summary>Used up, one at a time.</summary>
	public bool Used => What >= CamoShort;
	/// <summary>Changes how fast time runs, so it is for playing alone.</summary>
	public bool OfTime => What == Cigar || What == ReflexDrug;

	/// <summary>How many a full supply is; -1 for one never used up.</summary>
	public int Full()
	{
		if ( What == CamoShort ) return MgsvItemNumbers.CamoBursts;
		if ( What == Cigar ) return MgsvItemNumbers.Cigars;
		return Used ? MgsvItemNumbers.Drugs : -1;
	}

	const string Part = "items";
	const int KeepMost = 256;
	static readonly MgsvItemFacts Nothing = new MgsvItemFacts();
	static readonly Dictionary<GameObject, MgsvItemFacts> known = new Dictionary<GameObject, MgsvItemFacts>();
	static readonly List<GameObject> gone = new List<GameObject>();

	/// <summary>What this weapon is as an item (never null).</summary>
	public static MgsvItemFacts Of( BaseCombatWeapon weapon )
	{
		return weapon == null || !weapon.IsValid() ? Nothing : On( weapon.GameObject );
	}

	/// <summary>What the weapon on this object (a prefab's too) is as an item (never null).</summary>
	public static MgsvItemFacts On( GameObject weapon )
	{
		if ( weapon == null || !weapon.IsValid() ) return Nothing;
		MgsvItemFacts facts;
		if ( known.TryGetValue( weapon, out facts ) ) return facts;
		if ( known.Count >= KeepMost ) Forget();
		facts = new MgsvItemFacts();
		if ( MgsvMountTypes.Reachable( Part ) )
		{
			try
			{
				facts.Read( weapon );
			}
			catch ( Exception e )
			{
				MgsvMountTypes.Failed( Part, e );
				facts = new MgsvItemFacts();
			}
		}
		known[weapon] = facts;
		return facts;
	}

	/// <summary>How many of this item are left, as this machine knows it; -1 for one never used up.</summary>
	public static int CountOf( BaseCombatWeapon weapon )
	{
		if ( weapon == null || !weapon.IsValid() || !Of( weapon ).Used || !MgsvMountTypes.Reachable( Part ) ) return -1;
		try
		{
			return ReadCount( weapon.GameObject );
		}
		catch ( Exception e )
		{
			MgsvMountTypes.Failed( Part, e );
			return -1;
		}
	}

	/// <summary>Sets how many are left, on this machine (kept on the mount's item, so a script reload keeps it).</summary>
	public static void SetCount( GameObject weapon, int count )
	{
		if ( weapon == null || !weapon.IsValid() || !MgsvMountTypes.Reachable( Part ) ) return;
		try
		{
			WriteCount( weapon, count );
		}
		catch ( Exception e )
		{
			MgsvMountTypes.Failed( Part, e );
		}
	}

	// The mount's names only in these three, so a mount without them turns only this part off
	void Read( GameObject weapon )
	{
		var item = weapon.GetComponent<FoxEngine.Npc.MgsvItem>( true );
		if ( item == null || !item.IsValid() ) return;
		var info = weapon.GetComponent<FoxEngine.Npc.MgsvEquipInfo>( true );
		if ( info != null && info.IsValid() )
		{
			EquipId = info.EquipId;
			Grade = info.Grade;
		}
		What = WhatOf( item.Kind.ToString(), EquipId );
		string path = item.ModelPath;
		if ( string.IsNullOrEmpty( path ) ) return;
		int slash = path.LastIndexOf( '/' );
		int dot = path.LastIndexOf( '.' );
		if ( slash >= 0 && dot > slash ) Slug = path.Substring( slash + 1, dot - slash - 1 );
	}

	static int ReadCount( GameObject weapon )
	{
		var item = weapon.GetComponent<FoxEngine.Npc.MgsvItem>( true );
		return item != null && item.IsValid() ? item.Count : -1;
	}

	static void WriteCount( GameObject weapon, int count )
	{
		var item = weapon.GetComponent<FoxEngine.Npc.MgsvItem>( true );
		if ( item != null && item.IsValid() && item.Count != count ) item.Count = count;
	}

	/// <summary>By the mount's kind, the two camos and the three drugs told apart by the game's equip ids.</summary>
	static int WhatOf( string kind, string equipId )
	{
		if ( kind == "Box" ) return Box;
		if ( kind == "NightVision" ) return Night;
		if ( kind == "Cigar" ) return Cigar;
		if ( equipId == "EQP_IT_Stealth" ) return Camo;
		if ( equipId == "EQP_IT_InstantStealth" ) return CamoShort;
		if ( equipId == "EQP_IT_Pentazemin" ) return SteadyDrug;
		if ( equipId == "EQP_IT_Clairvoyance" ) return SenseDrug;
		if ( equipId == "EQP_IT_ReflexMedicine" ) return ReflexDrug;
		return NoItem;
	}

	static void Forget()
	{
		gone.Clear();
		foreach ( var entry in known )
			if ( entry.Key == null || !entry.Key.IsValid() ) gone.Add( entry.Key );
		for ( int i = 0; i < gone.Count; i++ ) known.Remove( gone[i] );
		if ( known.Count >= KeepMost ) known.Clear();
	}
}

/// <summary>
/// On a player wearing an MGSV body (the host puts it on beside MgsvCharacter): which items are on, their batteries,
/// timers and supplies. The owner's machine decides; the synced properties are what the others need.
/// </summary>
public sealed class MgsvItems : Component, Global.IPlayerEvents, Global.ISpawnEvents, Global.ISaveEvents, Component.INetworkListener, Component.IDamageable.IEvents
{
	// ---- What every machine knows (the owner's, written every frame) ----

	/// <summary>He is in a cardboard box.</summary>
	[Sync] public bool Boxed { get; set; }

	/// <summary>Which box (the mount's short name, "cbox_desert"), empty for none.</summary>
	[Sync] public string Box { get; set; } = "";

	/// <summary>The NVG is on and has power.</summary>
	[Sync] public bool NightOn { get; set; }

	/// <summary>A stealth camo runs, the worn one or a short burst (it may be showing him for a moment: <see cref="Cloaked"/>).</summary>
	[Sync] public bool CamoOn { get; set; }

	/// <summary>The camo hides him now: on, and he hasn't just shot or been hit.</summary>
	[Sync] public bool Cloaked { get; set; }

	/// <summary>He is smoking the Phantom Cigar.</summary>
	[Sync] public bool Smoking { get; set; }

	// ---- What only the owner's machine knows ----

	/// <summary>Pentazemin works: his aim is steadier.</summary>
	public bool Steady => steadyLeft > 0f;

	/// <summary>Noctocyanin works: he is aware of who is near (within MgsvItemNumbers.SenseMetres).</summary>
	public bool Sensing => senseLeft > 0f;

	/// <summary>Acceleramin works: time runs at MgsvItemNumbers.ReflexTime. Only while playing alone.</summary>
	public bool Reflex => reflexLeft > 0f;

	/// <summary>The worn item (the NVG or the full camo), or null.</summary>
	public BaseCombatWeapon WornItem => worn != null && worn.IsValid() ? worn : null;

	// The weapon menu on this machine, which knows what goes back in hand
	MgsvEquipMenu menu;

	Player player;
	PlayerInventory inventory;
	MgsvCharacter character;

	BaseCombatWeapon worn;
	float nightCharge = MgsvItemNumbers.NightBattery;
	float camoCharge = MgsvItemNumbers.CamoBattery;
	float burstLeft, steadyLeft, senseLeft, reflexLeft, smokeLeft;
	// Putting the cigar away (seconds left), before what he held comes back
	float awayLeft;
	RealTimeSince sinceShown = 100f;
	// The gun in hand a frame ago, and the rounds it had (its own and its second barrel's)
	BaseCombatWeapon firedGun;
	int firedFirst, firedSecond;
	// One of the worn items got into the hand: when it was last asked out of it
	RealTimeSince sincePutAway = 100f;
	// The used item whose effect was started last (its box shows the time left), and the cigar being smoked
	BaseCombatWeapon lastUsed, cigar;
	// In a box, as decided here (Boxed is its synced copy); the box he asked to get out of, while it is still in hand
	bool inBox;
	BaseCombatWeapon boxOn;
	BaseCombatWeapon leaving;
	RealTimeSince sinceLeaving;
	// The host: what each box has taken
	readonly Dictionary<BaseCombatWeapon, float> boxDamage = new Dictionary<BaseCombatWeapon, float>();
	// Where he dived out of the box (his feet), and how far ahead of them it stood
	Vector3 leaveAt;
	float leaveYaw, leaveAhead;
	// The click that used an item: not passed on to the weapon that comes back until it is let go of
	bool holdFire;
	// Not to say the same thing again every click
	RealTimeSince sinceSaid = 100f;
	string said;

	// The box over him, on every machine
	readonly MgsvBoxStand stand = new MgsvBoxStand();

	// The goggles on his head and the camo's glass, on every machine; what he sees through the NVG, on his own
	// (MgsvItemSight.csx)
	readonly MgsvGoggles goggles = new MgsvGoggles();
	readonly MgsvCloakLook cloak = new MgsvCloakLook();
	readonly MgsvNightView night = new MgsvNightView();
	bool cleared;

	// The cigar in his fingers, on every machine; what the drugs and the cigar do, on his own (MgsvItemPowers.csx)
	readonly MgsvSmokeLook smoke = new MgsvSmokeLook();
	readonly MgsvSteadyHand hand = new MgsvSteadyHand();
	readonly MgsvSense sense = new MgsvSense();
	readonly MgsvMood slowed = new MgsvMood( SlowedName, MgsvItemNumbers.ReflexColour, MgsvItemNumbers.ReflexContrast, MgsvItemNumbers.ReflexBright, MgsvItemNumbers.ReflexEdge, MgsvItemNumbers.ReflexGlow );
	readonly MgsvMood hazed = new MgsvMood( HazedName, MgsvItemNumbers.SmokeColour, MgsvItemNumbers.SmokeContrast, MgsvItemNumbers.SmokeBright, MgsvItemNumbers.SmokeEdge, MgsvItemNumbers.SmokeGlow );
	const string SlowedName = "MGSV slow time", HazedName = "MGSV fast time";
	// Time's keeper, once an item has changed it
	MgsvClock clock;
	RealTimeSince sinceAlarm = 100f;

	// The last state heard, on every machine
	bool heardOnce, heardBox, heardNight, heardCamo;

	// (a part of its own: a mount from before it knew of boxes and camos still takes MgsvCharacter's stance)
	const string HidingPart = "hiding in a box or by camo";
	// On the item's own object: its supply was filled once (on every machine, as another may become the host); a box he
	// dived out of, which players pass through (Sandbox's own collision rules let them through this tag) so it doesn't shove
	// him as he goes, until he is clear of it
	const string CountedTag = "mgsv_counted";
	const string PassTag = "camera_entity";

	// ---- Every frame ----

	protected override void OnUpdate()
	{
		FindHim();
		Hear();
		if ( !Networking.IsHost ) hosting = false;
		else
		{
			if ( !hosting )
			{
				hosting = true;
				LetLostSolid();
			}
			FillAsked();
			KeepSupplies();
		}
		if ( IsProxy ) return;
		// (the character had it decided this frame, or, updating after us, the last; without a body nobody asks)
		if ( !decided ) DecideNow();
		decided = false;
		KeepTime();
		// (what he senses is drawn over the same bodies as what the NVG picks out, and one would wipe the other out)
		night.Show( Scene, GameObject, NightOn, senseLeft <= 0f );
		sense.Show( Scene, GameObject, senseLeft, NightOn );
		// (a gun, or something else that shoots: the items never do)
		var gun = inventory.IsValid() ? inventory.ActiveWeapon : null;
		hand.Show( Scene, MgsvItemFacts.Of( gun ).What == MgsvItemFacts.NoItem ? gun : null, steadyLeft > 0f );
		slowed.Show( Scene, reflexLeft > 0f );
		hazed.Show( Scene, smokeLeft > 0f && smokeLeft < MgsvItemNumbers.Smoke - MgsvItemNumbers.SmokeLight );
	}

	// Decided since our own last update; and this machine was the host at it
	bool decided, hosting;

	void FindHim()
	{
		if ( !player.IsValid() ) player = GetComponent<Player>();
		if ( !inventory.IsValid() ) inventory = GetComponent<PlayerInventory>();
		if ( !character.IsValid() ) character = GetComponent<MgsvCharacter>();
	}

	/// <summary>
	/// The owner, once a frame: what is on him, and that to the others. MgsvCharacter asks for it before it decides his stance
	/// and moves, whichever of the two the scene updates first: a box is then on (or off) in the same frame, and sent in the
	/// same go, as the move that puts it there.
	/// </summary>
	public void DecideNow()
	{
		if ( IsProxy ) return;
		FindHim();
		if ( !cleared )
		{
			// (before anything of this copy's is on)
			cleared = true;
			ClearOldLooks();
			ClearOldPowers();
		}
		if ( !menu.IsValid() ) menu = Scene.Get<MgsvEquipMenu>();
		if ( Usable() ) Decide();
		else Reset();
		Publish();
		decided = true;
	}

	/// <summary>How fast time runs, asked for every frame it is an item's business (MgsvClock puts it back once nobody asks).</summary>
	void KeepTime()
	{
		float times = TimeWanted();
		if ( times == 1f && !clock.IsValid() ) return;
		if ( !clock.IsValid() ) clock = MgsvClock.For( Scene );
		if ( times > 1f ) times = 1f + ( clock.Most() - 1f ) * ( times - 1f );
		clock.Ask( times );
	}

	/// <summary>
	/// 1 as it was, less under Acceleramin (eased in and out by the real clock), and 1 to 2 with the cigar: 2 is the most this
	/// machine's frame rate can take.
	/// </summary>
	float TimeWanted()
	{
		if ( !Alone() ) return 1f;
		if ( reflexLeft > 0f )
		{
			float slow = Math.Clamp( MathF.Min( MgsvItemNumbers.Reflex - reflexLeft, reflexLeft ) / MgsvItemNumbers.ReflexEase, 0f, 1f );
			return MathX.Lerp( 1f, MgsvItemNumbers.ReflexTime, slow );
		}
		if ( smokeLeft <= 0f ) return 1f;
		float lit = MgsvItemNumbers.Smoke - smokeLeft - MgsvItemNumbers.SmokeLight;
		return 1f + Math.Clamp( MathF.Min( lit / MgsvItemNumbers.SmokeRise, smokeLeft / MgsvItemNumbers.SmokeFall ), 0f, 1f );
	}

	/// <summary>
	/// Times his body's ordinary pace: smoking he plays his clips as slowly as ever, however fast time runs round him.
	/// </summary>
	public float OwnTime()
	{
		return Smoking && !IsProxy && Scene.TimeScale > 1f ? 1f / Scene.TimeScale : 1f;
	}

	/// <summary>The items work while an MGSV body is worn here and he lives.</summary>
	bool Usable()
	{
		return player.IsValid() && player.Health > 0f && inventory.IsValid() && character.IsValid() && character.Enabled && character.Worn;
	}

	/// <summary>The owner, every frame: what is on, the batteries and the timers.</summary>
	void Decide()
	{
		// Paused, nothing runs down (the real clock goes on)
		float delta = Time.Delta;
		float real = delta > 0f ? MathF.Min( RealTime.Delta, 0.1f ) : 0f;
		var active = inventory.ActiveWeapon;
		var held = MgsvItemFacts.Of( active );

		// The box: in hand is on, but not while he dives (it waits), nor once he has asked to get out of it (the hand
		// changes a moment later, on a client)
		if ( leaving != null && ( active != leaving || sinceLeaving > 1.5f ) )
		{
			// (still in hand: refused, so it is no box left behind either)
			if ( leaving.IsValid() && active == leaving ) leaving.GameObject.Tags.Remove( PassTag );
			leaving = null;
		}
		bool box = held.What == MgsvItemFacts.Box && active != leaving && !character.Diving && !character.StillCarried;
		if ( box && !inBox )
		{
			worn = null;
			character.BoxOn();
		}
		// Something else in hand, the box still his: he takes it off
		else if ( !box && inBox && boxOn != null && active != boxOn && boxOn.IsValid() && GameObject.IsDescendant( boxOn.GameObject ) ) character.BoxOff();
		inBox = box;
		if ( box ) boxOn = active;

		// The worn item: gone when it leaves the inventory. One that got into the hand all the same (Sandbox's best
		// weapon, when he has no other) is put away
		if ( worn != null && ( !worn.IsValid() || !GameObject.IsDescendant( worn.GameObject ) ) ) worn = null;
		// (a client's hand changes when the host answers: not asked again every frame meanwhile)
		if ( held.Apart && sincePutAway > 0.3f )
		{
			sincePutAway = 0;
			if ( menu.IsValid() ) menu.ItemAway();
			else inventory.SwitchWeapon( null, true );
		}

		int on = MgsvItemFacts.Of( worn ).What;
		nightCharge = Battery( nightCharge, on == MgsvItemFacts.Night, MgsvItemNumbers.NightBattery, MgsvItemNumbers.NightRecharge, delta );
		camoCharge = Battery( camoCharge, on == MgsvItemFacts.Camo, MgsvItemNumbers.CamoBattery, MgsvItemNumbers.CamoRecharge, delta );
		if ( ( on == MgsvItemFacts.Night && nightCharge <= 0f ) || ( on == MgsvItemFacts.Camo && camoCharge <= 0f ) )
		{
			Say( NameOf( worn ) + ": the battery is empty" );
			worn = null;
		}

		burstLeft = MathF.Max( 0f, burstLeft - delta );
		steadyLeft = MathF.Max( 0f, steadyLeft - delta );
		senseLeft = MathF.Max( 0f, senseLeft - delta );
		reflexLeft = MathF.Max( 0f, reflexLeft - real );
		if ( smokeLeft > 0f )
		{
			smokeLeft = MathF.Max( 0f, smokeLeft - real );
			if ( active != cigar || !character.CanSmoke( false ) ) StopSmoking( true );
			else if ( smokeLeft <= 0f ) StopSmoking( false );
			else if ( Alarmed() )
			{
				Say( "Someone is on to you" );
				StopSmoking( true );
			}
		}
		else if ( awayLeft > 0f )
		{
			// Moving off, or any other thing in hand, cuts it short
			awayLeft -= real;
			if ( awayLeft <= 0f || active != cigar || !character.CanSmoke( false ) || Input.Down( "attack2" ) ) CigarDone();
		}
		// Someone joined: the time items stop at once
		if ( ( reflexLeft > 0f || smokeLeft > 0f ) && !Alone() )
		{
			StopTimeItems();
			Say( "Time runs normally with other players in the game" );
		}

		if ( Attacks( active, held ) ) sinceShown = 0;
	}

	/// <summary>Whether somebody near is on to him (looked at four times a second).</summary>
	bool Alarmed()
	{
		if ( sinceAlarm < 0.25f ) return false;
		sinceAlarm = 0;
		return MgsvAlarm.Raised( Scene, GameObject );
	}

	/// <summary>The cigar out and Acceleramin worn off, and time as it was, at once.</summary>
	void StopTimeItems()
	{
		reflexLeft = 0f;
		if ( smokeLeft > 0f ) StopSmoking( true );
		if ( clock.IsValid() ) clock.PutBack();
	}

	static float Battery( float charge, bool on, float full, float recharge, float delta )
	{
		if ( on ) return MathF.Max( 0f, charge - delta );
		return MathF.Min( full, charge + full / recharge * delta );
	}

	/// <summary>
	/// Whether he shoots, swings or throws what he holds (not a tool of Sandbox's, nor an item), for the camo: a round gone
	/// (whichever button fired it, the last one too), or the button held with something to fire or swing.
	/// </summary>
	bool Attacks( BaseCombatWeapon active, MgsvItemFacts held )
	{
		if ( Fired( active ) ) return true;
		if ( !active.IsValid() || held.What != MgsvItemFacts.NoItem || holdFire ) return false;
		if ( menu.IsValid() && menu.Choosing ) return false;
		var go = active.GameObject;
		// (fists hit with either; the mount's Survive melee weapons wind up while the second is held and strike as it is let go
		// of; on other weapons the second button aims)
		if ( Input.Down( "attack2" ) && go.GetComponent<FistsWeapon>().IsValid() ) return true;
		if ( Input.Released( "attack2" ) && WindsUp( go ) ) return true;
		if ( !Input.Down( "attack1" ) || ( active.UsesClips && active.Clip1 <= 0 ) ) return false;
		return !go.GetComponent<Physgun>().IsValid() && !go.GetComponent<Toolgun>().IsValid();
	}

	/// <summary>Whether this is one of the mount's Survive melee weapons, whose strong blow is the second button's.</summary>
	static bool WindsUp( GameObject weapon )
	{
		if ( !MgsvMountTypes.Reachable( MeleePart ) ) return false;
		try
		{
			return IsSurviveMelee( weapon );
		}
		catch ( Exception e )
		{
			MgsvMountTypes.Failed( MeleePart, e );
			return false;
		}
	}

	const string MeleePart = "Survive melee weapons";

	static bool IsSurviveMelee( GameObject weapon )
	{
		return weapon.GetComponent<FoxEngine.Npc.SurviveMelee>().IsValid();
	}

	/// <summary>
	/// Every frame: whether the gun in hand has fewer rounds than a frame ago. What has a magazine goes by that alone, as a
	/// reload takes from the reserve.
	/// </summary>
	bool Fired( BaseCombatWeapon gun )
	{
		int first = 0, second = 0;
		bool loading = false;
		if ( gun.IsValid() && gun.UsesAmmo )
		{
			first = gun.UsesPrimaryClip ? gun.Clip1 : gun.Ammo1;
			second = gun.UsesSecondaryClip ? gun.Clip2 : gun.SecondaryAmmoType == gun.PrimaryAmmoType ? 0 : gun.Ammo2;
			loading = gun.IsReloading;
		}
		bool fired = gun.IsValid() && gun == firedGun && !loading && ( first < firedFirst || second < firedSecond );
		firedGun = gun;
		firedFirst = first;
		firedSecond = second;
		return fired;
	}

	/// <summary>Nothing on, nothing running (the body off, or dead); the batteries keep what they have.</summary>
	void Reset()
	{
		worn = null;
		lastUsed = null;
		cigar = null;
		leaving = null;
		inBox = false;
		holdFire = false;
		burstLeft = 0f;
		steadyLeft = 0f;
		senseLeft = 0f;
		reflexLeft = 0f;
		smokeLeft = 0f;
		awayLeft = 0f;
	}

	/// <summary>The owner's state to the others, and to the mount's NPCs. Every frame, so a refresh can't roll it back.</summary>
	void Publish()
	{
		int on = MgsvItemFacts.Of( worn ).What;
		Boxed = inBox;
		string slug = inBox ? MgsvItemFacts.Of( inventory.ActiveWeapon ).Slug : "";
		Box = slug == null ? "" : slug;
		NightOn = on == MgsvItemFacts.Night;
		CamoOn = on == MgsvItemFacts.Camo || burstLeft > 0f;
		Cloaked = CamoOn && sinceShown > MgsvItemNumbers.CamoShown;
		Smoking = smokeLeft > 0f;
		Hide( Boxed, Box, Cloaked );
	}

	void Hide( bool boxed, string box, bool cloaked )
	{
		if ( !MgsvMountTypes.Reachable( HidingPart ) ) return;
		try
		{
			WriteHiding( boxed, box, cloaked );
		}
		catch ( Exception e )
		{
			MgsvMountTypes.Failed( HidingPart, e );
		}
	}

	/// <summary>What hides him, on the mount's stealth profile (synced from us; every NPC's eyes go by it).</summary>
	void WriteHiding( bool boxed, string box, bool cloaked )
	{
		var profile = GetComponent<FoxEngine.Npc.MgsvStealthProfile>();
		if ( !profile.IsValid() ) return;
		if ( profile.Boxed != boxed ) profile.Boxed = boxed;
		if ( profile.Box != box ) profile.Box = box;
		if ( profile.Cloaked != cloaked ) profile.Cloaked = cloaked;
	}

	// The box last drawn on him, for as long as he is in it
	BaseCombatWeapon seenBox;
	RealTimeSince sinceBoxSeen = 100f;
	// The most a copy stands in for it, should his machine never say he is out of it
	const float LostMost = 1f;

	/// <summary>
	/// The box on him, on every machine and with every kind of body, after they have moved. In hand but not on (seated,
	/// diving, noclipping) it isn't shown.
	/// </summary>
	protected override void OnPreRender()
	{
		if ( !inventory.IsValid() || !character.IsValid() ) return;
		Look();
		bool inside = !IsProxy && character.FirstPerson;
		var active = inventory.ActiveWeapon;
		bool held = MgsvItemFacts.Of( active ).What == MgsvItemFacts.Box;
		bool here = held && active.WorldModel.IsValid();
		if ( !Boxed ) seenBox = null;
		else if ( here )
		{
			seenBox = active;
			sinceBoxSeen = 0;
		}
		// Something else is in his hand already, and the box's model gone with it, but his own machine hasn't told us yet that
		// he takes it off: a copy stands in for it (not for one broken or left behind, which isn't his any more)
		bool lost = Boxed && !here && seenBox != null && sinceBoxSeen < LostMost && seenBox.IsValid() && GameObject.IsDescendant( seenBox.GameObject );
		bool off = character.Worn && !Cloaked && ( lost || ( !Boxed && character.TakingBoxOff ) );
		var pose = ( Boxed || off ) && character.Worn ? character.BoxPlace() : null;
		stand.ComeOff( Scene, GameObject, off ? pose : null, inside, character.TurnedTo );
		if ( !Boxed && !character.Worn )
		{
			// No MGSV body here: the mount's own again
			if ( player.IsValid() ) stand.PutBack( GameObject, player.Body );
			return;
		}
		if ( !held ) return;
		stand.Stand( GameObject, active.WorldModel, Boxed, inside, character.TurnedTo, character.Pace, Boxed ? pose : null );
	}

	/// <summary>The goggles on his head, and the camo's glass on all he has, by the synced state (none on a body not built here).</summary>
	void Look()
	{
		if ( !cleared )
		{
			cleared = true;
			ClearOldLooks();
		}
		character.WearGoggles( goggles, NightOn );
		bool inside = !IsProxy && character.FirstPerson;
		var lit = MgsvItemFacts.Of( inventory.ActiveWeapon ).What == MgsvItemFacts.Cigar ? inventory.ActiveWeapon.WorldModel : null;
		character.HoldCigar( lit );
		// (his mouth is worked out only while something comes of it)
		var mouth = Smoking || lit != null ? character.Mouth() : new global::Transform( WorldPosition );
		smoke.Show( Scene, GameObject, Smoking && character.Worn, lit, mouth, inside );
		var active = inventory.ActiveWeapon;
		var box = Boxed && MgsvItemFacts.Of( active ).What == MgsvItemFacts.Box ? active.WorldModel : null;
		cloak.Show( GameObject, Cloaked && character.Worn, box );
	}

	/// <summary>The first time here: a script reload may have left the earlier copy's behind, with nothing that knows of them.</summary>
	void ClearOldLooks()
	{
		MgsvGoggles.ClearOld( GameObject );
		MgsvCloakLook.ClearOld( GameObject );
		MgsvBoxStand.ClearOld( Scene, GameObject );
		MgsvSmokeLook.ClearOld( Scene, GameObject );
		if ( !IsProxy ) MgsvNightView.ClearOld( Scene );
	}

	/// <summary>On his own machine: what an earlier copy of these scripts left of the drugs and the cigar. Time first.</summary>
	void ClearOldPowers()
	{
		MgsvClock.ClearOld( Scene );
		MgsvSteadyHand.ClearOld( Scene, GameObject );
		MgsvSense.ClearOld( Scene );
		MgsvLocalObject.Clear( Scene, SlowedName );
		MgsvLocalObject.Clear( Scene, HazedName );
	}

	/// <summary>
	/// The host, before the world is saved: Sandbox saves the scene's time with it, so an item's isn't running for that moment
	/// (the next frame asks for it again), the camera's own colours are on, and a box just left behind is solid.
	/// </summary>
	void Global.ISaveEvents.BeforeSave( string filename )
	{
		if ( Networking.IsHost ) LetSolid();
		if ( IsProxy ) return;
		if ( clock.IsValid() ) clock.PutBack();
		night.FreeLookups();
	}

	/// <summary>The host, as a world is loaded over this one.</summary>
	void Global.ISaveEvents.BeforeLoad( string filename )
	{
		if ( IsProxy ) return;
		StopTimeItems();
		night.Remove();
	}

	/// <summary>The host, as somebody starts to join, before he is sent the scene and its time.</summary>
	void Component.INetworkListener.OnConnected( Connection channel )
	{
		if ( !IsProxy ) StopTimeItems();
	}

	protected override void OnDisabled()
	{
		// Time before all else
		if ( !IsProxy && clock.IsValid() ) clock.PutBack();
		clock = null;
		if ( Networking.IsHost ) LetSolid();
		hand.Restore();
		smoke.Off();
		if ( Scene.IsValid() )
		{
			sense.Remove();
			slowed.Remove();
			hazed.Remove();
		}
		goggles.Off();
		cloak.Restore();
		if ( Scene.IsValid() ) night.Remove();
		stand.ComeOff( Scene, GameObject, null, false, 0f );
		// The box as the mount has it again, on the Citizen
		if ( player.IsValid() && !GameObject.IsDestroyed ) stand.PutBack( GameObject, player.Body );
		if ( IsProxy ) return;
		Reset();
		Hide( false, "", false );
	}

	/// <summary>
	/// Playing alone: no session, or his own with nobody else in it. (Alone on somebody's server isn't: a dedicated one isn't
	/// counted among the players, and it keeps the time.)
	/// </summary>
	public static bool Alone()
	{
		return !Networking.IsActive || ( Networking.IsHost && Connection.All.Count <= 1 );
	}

	// ---- Putting on and taking off (from the weapon menu, and a box from his moves) ----

	/// <summary>Whether this is an item worn beside the weapon, never held.</summary>
	public bool WearsApart( BaseCombatWeapon weapon )
	{
		return MgsvItemFacts.Of( weapon ).Apart;
	}

	/// <summary>Whether the NVG or the full camo can go on: its battery has something in it (he is told if not).</summary>
	public bool CanPutOn( BaseCombatWeapon weapon )
	{
		var facts = MgsvItemFacts.Of( weapon );
		if ( !facts.Apart || worn == weapon || !Usable() ) return false;
		float left = facts.What == MgsvItemFacts.Night ? nightCharge / MgsvItemNumbers.NightBattery : camoCharge / MgsvItemNumbers.CamoBattery;
		if ( left >= MgsvItemNumbers.LeastCharge ) return true;
		Say( NameOf( weapon ) + ": the battery is empty" );
		return false;
	}

	/// <summary>The NVG or the full camo put on, if it can be (the other one, if on, comes off).</summary>
	public void PutOn( BaseCombatWeapon weapon )
	{
		if ( CanPutOn( weapon ) ) worn = weapon;
	}

	/// <summary>The NVG or the full camo taken off.</summary>
	public void TakeOffWorn()
	{
		worn = null;
	}

	/// <summary>Whether this item is on him: worn, or the box he is in.</summary>
	public bool IsOn( BaseCombatWeapon weapon )
	{
		if ( weapon == null || !weapon.IsValid() ) return false;
		return weapon == worn || ( inBox && inventory.IsValid() && inventory.ActiveWeapon == weapon );
	}

	/// <summary>The owner gets out of the box: what he held before comes back in hand.</summary>
	public void GetOutOfBox()
	{
		if ( !inventory.IsValid() ) return;
		var active = inventory.ActiveWeapon;
		if ( MgsvItemFacts.Of( active ).What != MgsvItemFacts.Box ) return;
		leaving = active;
		sinceLeaving = 0;
		inBox = false;
		Boxed = false;
		if ( menu.IsValid() ) menu.ItemAway();
		else inventory.SwitchWeapon( null, true );
	}

	/// <summary>The owner dives out of the box, which stays standing where it was, this far ahead of his feet: the host drops it there.</summary>
	public void DiveOutOfBox( Vector3 feet, float yaw, float ahead )
	{
		if ( !inventory.IsValid() ) return;
		var active = inventory.ActiveWeapon;
		if ( MgsvItemFacts.Of( active ).What != MgsvItemFacts.Box ) return;
		leaving = active;
		sinceLeaving = 0;
		inBox = false;
		Boxed = false;
		leaveAt = feet;
		leaveYaw = yaw;
		leaveAhead = ahead;
		// Here at once (the host's comes a moment later, on a client), so he is let through it as it lands
		active.GameObject.Tags.Add( PassTag );
		if ( menu.IsValid() ) menu.GiveUp( active, false );
		else GiveUp( active, false );
	}

	/// <summary>The owner asks the host to leave a box standing where he dived out of it, or to take a broken one away (from the menu).</summary>
	public void GiveUp( BaseCombatWeapon weapon, bool broken )
	{
		if ( broken ) HostBreak( weapon.GameObject );
		else HostLeave( weapon.GameObject, leaveAt, leaveYaw, leaveAhead );
	}

	/// <summary>
	/// On his own machine: the NVG or the full camo is never taken in hand (Sandbox takes out what it gives): the hand
	/// keeps what it has, and the item becomes the one a tap on 4 puts on.
	/// </summary>
	void Global.IPlayerEvents.OnPlayerSwitchWeapon( PlayerSwitchWeaponEvent e )
	{
		if ( IsProxy || e == null || e.Player == null || !e.Player.IsValid() || e.Player.GameObject != GameObject ) return;
		if ( e.To == null || !MgsvItemFacts.Of( e.To ).Apart || !Usable() ) return;
		e.Cancelled = true;
		if ( menu.IsValid() ) menu.Choose( e.To );
	}

	// ---- Using one ----

	/// <summary>
	/// From the menu, every frame its keys are free (not in a seat, not with an arm held): a left click uses one of the
	/// used item in hand, or puts the cigar out.
	/// </summary>
	public void Control()
	{
		if ( !Usable() || !Input.Pressed( "attack1" ) ) return;
		var active = inventory.ActiveWeapon;
		var facts = MgsvItemFacts.Of( active );
		if ( !facts.Used ) return;
		TakeClick();
		if ( smokeLeft > 0f )
		{
			StopSmoking( false );
			return;
		}
		if ( awayLeft > 0f )
		{
			CigarDone();
			return;
		}
		int left = MgsvItemFacts.CountOf( active );
		if ( left <= 0 )
		{
			Say( NameOf( active ) + ": none left" );
			return;
		}
		if ( facts.OfTime && !Alone() )
		{
			Say( NameOf( active ) + " can't be used with other players in the game" );
			return;
		}
		if ( facts.What == MgsvItemFacts.Cigar )
		{
			if ( !character.CanSmoke( true ) )
			{
				Say( NameOf( active ) + ": stand or crouch still to smoke" );
				return;
			}
			if ( MgsvAlarm.Raised( Scene, GameObject ) )
			{
				Say( NameOf( active ) + " can't be used while someone is on to you" );
				return;
			}
		}
		CountIs( active.GameObject, left - 1, false );
		lastUsed = active;
		if ( facts.What == MgsvItemFacts.Cigar )
		{
			// It stays in his hand until he has smoked it
			cigar = active;
			smokeLeft = MgsvItemNumbers.Smoke;
			reflexLeft = 0f;
			return;
		}
		// (another of the same while it still works starts its time again)
		if ( facts.What == MgsvItemFacts.CamoShort ) burstLeft = MgsvItemNumbers.CamoBurst;
		else if ( facts.What == MgsvItemFacts.SteadyDrug ) steadyLeft = MgsvItemNumbers.Steady;
		else if ( facts.What == MgsvItemFacts.SenseDrug ) senseLeft = MgsvItemNumbers.Sense;
		else if ( facts.What == MgsvItemFacts.ReflexDrug ) reflexLeft = MgsvItemNumbers.Reflex;
		if ( menu.IsValid() ) menu.ItemAway();
		else inventory.SwitchWeapon( null, true );
	}

	/// <summary>
	/// The owner's cigar is out, and time as it was. He puts it away before what he held comes back, where his body has the
	/// clip for it (once it was lit) and he sees himself; or he has better to do (<paramref name="atOnce"/>).
	/// </summary>
	public void StopSmoking( bool atOnce )
	{
		bool lit = MgsvItemNumbers.Smoke - smokeLeft > MgsvItemNumbers.SmokeLight;
		smokeLeft = 0f;
		if ( !atOnce && lit && character.IsValid() && character.PlaysCigar && !character.FirstPerson ) awayLeft = MgsvItemNumbers.SmokeAway;
		else CigarDone();
	}

	/// <summary>What he held before the cigar comes back (if the cigar is still what he holds).</summary>
	void CigarDone()
	{
		awayLeft = 0f;
		var was = cigar;
		cigar = null;
		if ( !inventory.IsValid() || was == null || !was.IsValid() || inventory.ActiveWeapon != was ) return;
		if ( menu.IsValid() ) menu.ItemAway();
		else inventory.SwitchWeapon( null, true );
	}

	/// <summary>The click was the item's: the gun that comes back doesn't fire on it.</summary>
	void TakeClick()
	{
		holdFire = true;
		Input.ReleaseAction( "attack1" );
	}

	/// <summary>Before his weapon reads its keys (from MgsvEquipKeys): a click an item took, until it is let go of.</summary>
	public void BeforeControls()
	{
		if ( !holdFire ) return;
		if ( Input.Down( "attack1" ) ) Input.ReleaseAction( "attack1" );
		else holdFire = false;
	}

	// ---- What the HUD shows ----

	/// <summary>The item for the HUD's item box: the one in hand, else the worn one, else the used one still working; or null.</summary>
	public BaseCombatWeapon Shown()
	{
		if ( !inventory.IsValid() ) return null;
		var active = inventory.ActiveWeapon;
		var held = MgsvItemFacts.Of( active );
		if ( held.What != MgsvItemFacts.NoItem && !held.Apart && active != leaving ) return active;
		if ( WornItem != null ) return worn;
		return lastUsed != null && lastUsed.IsValid() && Left( lastUsed ) > 0f ? lastUsed : null;
	}

	/// <summary>What is left of an item's battery or time, 0 to 1; -1 when it has none (a box, a drug not taken).</summary>
	public float Left( BaseCombatWeapon weapon )
	{
		int what = MgsvItemFacts.Of( weapon ).What;
		if ( what == MgsvItemFacts.Night ) return nightCharge / MgsvItemNumbers.NightBattery;
		if ( what == MgsvItemFacts.Camo ) return camoCharge / MgsvItemNumbers.CamoBattery;
		float left = 0f;
		if ( what == MgsvItemFacts.CamoShort ) left = burstLeft / MgsvItemNumbers.CamoBurst;
		else if ( what == MgsvItemFacts.SteadyDrug ) left = steadyLeft / MgsvItemNumbers.Steady;
		else if ( what == MgsvItemFacts.SenseDrug ) left = senseLeft / MgsvItemNumbers.Sense;
		else if ( what == MgsvItemFacts.ReflexDrug ) left = reflexLeft / MgsvItemNumbers.Reflex;
		else if ( what == MgsvItemFacts.Cigar ) left = smokeLeft / MgsvItemNumbers.Smoke;
		return left > 0f ? left : -1f;
	}

	static string NameOf( BaseCombatWeapon weapon )
	{
		if ( weapon == null || !weapon.IsValid() ) return "";
		string game = MgsvWeaponFacts.Of( weapon.GameObject ).Name();
		return game != null ? game : weapon.DisplayName;
	}

	/// <summary>A word to the player, as Sandbox's own refusals are shown (the same one not twice within 2 s).</summary>
	void Say( string text )
	{
		if ( text == said && sinceSaid < 2f ) return;
		said = text;
		sinceSaid = 0;
		Sandbox.UI.Notices.AddNotice( "inventory_2", Color.White, text, 3f );
	}

	// ---- Hits ----

	/// <summary>
	/// Every machine hears of a hit on any player. On him: a hit on the box puffs on every machine; on his own, the camo
	/// shows him for a moment and the cigar goes out.
	/// </summary>
	void Global.IPlayerEvents.OnPlayerDamage( Player hurt, PlayerDamageParams args )
	{
		if ( hurt == null || !hurt.IsValid() || hurt.GameObject != GameObject ) return;
		if ( Boxed && args.Position != Vector3.Zero ) MgsvItemEffects.Play( Scene, MgsvItemEffects.BoxHit, args.Position );
		if ( IsProxy || !Usable() ) return;
		sinceShown = 0;
		if ( smokeLeft > 0f ) StopSmoking( true );
		else if ( awayLeft > 0f ) CigarDone();
	}

	/// <summary>
	/// The host, for any hit: what the box round him takes, before his armour has any of it (his own machine is only told
	/// what the armour let through). Worn through, his machine gives it up, as that knows what goes back in hand.
	/// </summary>
	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e )
	{
		if ( !Networking.IsHost || e == null || e.Victim != GameObject || !Boxed || !inventory.IsValid() ) return;
		var box = inventory.ActiveWeapon;
		var facts = MgsvItemFacts.Of( box );
		if ( facts.What != MgsvItemFacts.Box ) return;
		float taken = 0f;
		boxDamage.TryGetValue( box, out taken );
		taken += e.AcceptedDamage;
		boxDamage[box] = taken;
		if ( taken >= MgsvItemNumbers.BoxLife + MgsvItemNumbers.BoxLifePerGrade * facts.Grade ) WornThrough( box.GameObject );
	}

	/// <summary>On his own machine: the box he is in has taken too much.</summary>
	[Rpc.Owner( NetFlags.HostOnly | NetFlags.Reliable )]
	void WornThrough( GameObject item )
	{
		if ( !Usable() || !inBox ) return;
		var box = inventory.ActiveWeapon;
		if ( !box.IsValid() || box.GameObject != item ) return;
		leaving = box;
		sinceLeaving = 0;
		inBox = false;
		Boxed = false;
		if ( menu.IsValid() ) menu.GiveUp( box, true );
		else GiveUp( box, true );
	}

	// ---- The host's part ----

	RealTimeSince sinceSupplies = 100f;
	// What the spawn menu was last asked to give him, until it is known whether it did
	Global.ISpawnEvents.SpawnData spawnAsked;
	RealTimeSince sinceSpawnAsked;
	// The box he dived out of, while players pass through it
	GameObject leftBox;
	RealTimeSince sinceLeft;

	/// <summary>
	/// The host, four times a second, for each item he carries: a new one's supply filled (from our table, once: the tag
	/// stays on the item), one lying at his feet of a kind he has used some of taken for its supply (the engine leaves a
	/// second one of a kind lying where it is). And the box he left behind solid again, once he is clear of it.
	/// </summary>
	void KeepSupplies()
	{
		if ( sinceSupplies < 0.25f || !inventory.IsValid() ) return;
		sinceSupplies = 0;
		if ( leftBox != null && ( !leftBox.IsValid() || sinceLeft > MgsvItemNumbers.BoxClearTime || leftBox.WorldPosition.Distance( WorldPosition ) > MgsvItemNumbers.BoxClear ) ) LetSolid();
		bool working = character.IsValid() && character.Enabled && player.IsValid() && player.Health > 0f;
		foreach ( var weapon in inventory.Weapons )
		{
			if ( !weapon.IsValid() ) continue;
			var facts = MgsvItemFacts.Of( weapon );
			// (one left behind when the scripts were loaded again; its next drop sends its tags to everyone)
			if ( facts.What == MgsvItemFacts.Box && weapon.GameObject != leftBox && weapon != leaving && weapon.GameObject.Tags.Has( PassTag ) ) weapon.GameObject.Tags.Remove( PassTag );
			if ( !facts.Used ) continue;
			int full = facts.Full();
			if ( !weapon.GameObject.Tags.Has( CountedTag ) )
			{
				CountIs( weapon.GameObject, full, false );
				continue;
			}
			if ( !working || MgsvItemFacts.CountOf( weapon ) >= full ) continue;
			var other = Lying( facts.EquipId );
			if ( other == null ) continue;
			other.GameObject.Destroy();
			CountIs( weapon.GameObject, full, true );
		}
	}

	/// <summary>The host: the box he dived out of solid to players again, on every machine.</summary>
	void LetSolid()
	{
		var box = leftBox;
		leftBox = null;
		Solid( box );
	}

	/// <summary>Whether this is the box he dived out of, players still passing through it (the host's).</summary>
	public bool HasLeft( GameObject box )
	{
		return leftBox != null && leftBox == box;
	}

	/// <summary>
	/// A machine's first frame as the host with him (the scripts loaded again, another host gone, a respawn): boxes lying about
	/// that players still pass through though nobody here knows of having left them are solid again. (One in an inventory is
	/// KeepSupplies' business.)
	/// </summary>
	void LetLostSolid()
	{
		foreach ( var weapon in Scene.GetAllComponents<BaseCombatWeapon>() )
		{
			if ( !weapon.IsValid() || weapon.Inventory.IsValid() || !weapon.GameObject.Tags.Has( PassTag ) ) continue;
			if ( MgsvItemFacts.Of( weapon ).What != MgsvItemFacts.Box ) continue;
			bool known = false;
			foreach ( var other in Scene.GetAllComponents<MgsvItems>() )
				if ( other.IsValid() && other.HasLeft( weapon.GameObject ) ) known = true;
			if ( !known ) Solid( weapon.GameObject );
		}
	}

	static void Solid( GameObject box )
	{
		if ( box == null || !box.IsValid() || !box.Tags.Has( PassTag ) ) return;
		box.Tags.Remove( PassTag );
		// Tags go to the others only with the whole object. (Somebody's by now: his next drop of it sends them)
		var weapon = box.GetComponent<BaseCombatWeapon>( true );
		if ( !weapon.IsValid() || !weapon.Inventory.IsValid() ) box.Network.Refresh();
	}

	/// <summary>One of this item lying within reach of him with any left (and not built into something), or null.</summary>
	BaseCombatWeapon Lying( string equipId )
	{
		foreach ( var weapon in Scene.GetAllComponents<BaseCombatWeapon>() )
		{
			if ( !weapon.IsValid() || weapon.Inventory.IsValid() || weapon.GameObject.IsDestroyed ) continue;
			if ( weapon.WorldPosition.Distance( WorldPosition ) > MgsvItemNumbers.RefillReach ) continue;
			if ( MgsvItemFacts.Of( weapon ).EquipId != equipId || MgsvItemFacts.CountOf( weapon ) == 0 ) continue;
			var controls = weapon.GetComponent<WeaponControls>();
			if ( !controls.IsValid() || !controls.IsWired ) return weapon;
		}
		return null;
	}

	/// <summary>
	/// On the host, before the spawn menu gives him something: another of an item he carries will fill its supply (Sandbox
	/// makes it, finds he has one, and throws it away again). Not known yet: others may refuse it, or it is meant for the
	/// world, where it lies until he comes for it.
	/// </summary>
	void Global.ISpawnEvents.OnSpawn( Global.ISpawnEvents.SpawnData e )
	{
		if ( !Networking.IsHost || e == null || e.Cancelled || e.Spawner == null || !inventory.IsValid() ) return;
		// (both are nobody without a session)
		if ( e.Player != Network.Owner || !MgsvItemFacts.On( e.Spawner.Prefab ).Used ) return;
		spawnAsked = e;
		sinceSpawnAsked = 0;
	}

	/// <summary>On the host: what was asked for lies in the world (nobody hears so of what went into an inventory).</summary>
	void Global.ISpawnEvents.OnPostSpawn( Global.ISpawnEvents.PostSpawnData e )
	{
		if ( spawnAsked != null && e != null && e.Spawner == spawnAsked.Spawner ) spawnAsked = null;
	}

	/// <summary>On the host, a moment later: it was given to him, so his supply is full.</summary>
	void FillAsked()
	{
		if ( spawnAsked == null || sinceSpawnAsked < 0.1f ) return;
		var e = spawnAsked;
		spawnAsked = null;
		if ( e.Cancelled || !inventory.IsValid() || !character.IsValid() || !character.Enabled ) return;
		var asked = MgsvItemFacts.On( e.Spawner.Prefab );
		foreach ( var weapon in inventory.Weapons )
		{
			if ( !weapon.IsValid() || MgsvItemFacts.Of( weapon ).EquipId != asked.EquipId ) continue;
			if ( MgsvItemFacts.CountOf( weapon ) < asked.Full() ) CountIs( weapon.GameObject, asked.Full(), true );
			return;
		}
	}

	/// <summary>
	/// How many of an item are left, told to every machine by his owner (one used) or the host (filled up). Every machine
	/// marks it counted, as any of them may become the host.
	/// </summary>
	[Rpc.Broadcast]
	void CountIs( GameObject item, int count, bool filled )
	{
		// (Rpc.Calling is over by now, called from afar or not: the caller tells)
		Connection caller = Rpc.Caller;
		bool sure = caller == null || caller == Connection.Local || caller.IsHost;
		if ( !sure && caller != Network.Owner ) return;
		if ( item == null || !item.IsValid() || !MgsvItemFacts.On( item ).Used ) return;
		// (the host's may come before this machine hears the item is in his inventory)
		if ( !sure && !GameObject.IsDescendant( item ) ) return;
		item.Tags.Add( CountedTag );
		MgsvItemFacts.SetCount( item, count );
		if ( filled && !IsProxy ) Say( NameOf( item.GetComponent<BaseCombatWeapon>( true ) ) + ": " + count.ToString() );
	}

	/// <summary>Only the player himself asks for his inventory's changes.</summary>
	bool MayAsk()
	{
		if ( !Networking.IsHost ) return false;
		Connection caller = Rpc.Caller;
		Connection owner = Network.Owner;
		return caller == null || caller == owner || ( owner == null && caller == Connection.Local );
	}

	/// <summary>
	/// On the host: the box he dived out of dropped, standing where he left it as he wore it, not thrown as
	/// Sandbox's drop does. (The menu's record of drops keeps him from taking it straight back.)
	/// </summary>
	[Rpc.Host]
	void HostLeave( GameObject item, Vector3 feet, float yaw, float ahead )
	{
		if ( !MayAsk() || !inventory.IsValid() ) return;
		var weapon = OwnBox( item );
		if ( weapon == null ) return;
		if ( feet.Distance( WorldPosition ) > 400f ) feet = WorldPosition;
		// One left before this one is out of his way by now
		if ( leftBox != item ) LetSolid();
		// Before the drop, which sends it to everyone, its tags with it
		item.Tags.Add( PassTag );
		inventory.Drop( weapon );
		if ( !item.IsValid() ) return;
		// Refused (by another addon): it is still his
		if ( GameObject.IsDescendant( item ) )
		{
			item.Tags.Remove( PassTag );
			return;
		}
		leftBox = item;
		sinceLeft = 0;
		var turn = Rotation.FromYaw( yaw );
		var at = RoomToStand( item, feet, turn, Math.Clamp( ahead, 0f, 24f ) );
		item.WorldRotation = turn;
		item.WorldPosition = at + turn * MgsvBoxStand.OffsetOf( item ) + Vector3.Up;
		LeftBehind( at );
		var fall = item.GetComponent<Rigidbody>();
		if ( !fall.IsValid() ) return;
		fall.Velocity = Vector3.Zero;
		fall.AngularVelocity = Vector3.Zero;
	}

	/// <summary>
	/// On the host: where a box he dived out of stands (the middle of its underside). Where he wore it, if it fits there (up a
	/// slope, or on whatever low thing is in it, raised); else the nearest it fits, first back from there, then to a side: he
	/// is narrower than his box, so by a wall it was partly in it, and left so it could come out on the other side. It reaches
	/// over his feet from anywhere tried, so nothing solid is between. Where it fits nowhere, no further ahead than his body
	/// could go, and the physics makes the room.
	/// </summary>
	Vector3 RoomToStand( GameObject item, Vector3 feet, Rotation turn, float ahead )
	{
		var size = MgsvBoxStand.SizeOf( item );
		// (a little smaller: touching isn't being in the way)
		size = new Vector3( MathF.Max( 8f, size.x - 1f ), MathF.Max( 8f, size.y - 1f ), MathF.Max( 8f, size.z - 1f ) );
		float back = size.x * 0.5f - 2f;
		float aside = MathF.Min( size.y * 0.5f - 2f, 12f );
		for ( int s = 0; s < 3; s++ )
		{
			float left = s == 0 ? 0f : s == 1 ? aside : 0f - aside;
			for ( float x = ahead; x > 0f - back; x -= 4f )
				for ( float raised = 2f; raised < 20f; raised += 14f )
				{
					var from = feet + turn * new Vector3( x, left, raised + size.z * 0.5f );
					var down = Clear( item, size, turn, from, from + Vector3.Down * ( raised + 12f ) );
					if ( down.StartedSolid ) continue;
					// (no ground there, over a ledge: it falls from where he had it)
					float under = down.Hit ? down.EndPosition.z - size.z * 0.5f : feet.z;
					return new Vector3( from.x, from.y, under );
				}
		}
		const float side = 12f;
		var small = new Vector3( side, side, side );
		var middle = feet + Vector3.Up * 20f;
		var way = Clear( item, small, turn, middle, middle + turn.Forward * ahead );
		if ( way.StartedSolid ) return feet;
		var floor = Clear( item, small, turn, way.EndPosition, way.EndPosition + Vector3.Down * 32f );
		return way.EndPosition.WithZ( floor.Hit ? floor.EndPosition.z - side * 0.5f : feet.z );
	}

	/// <summary>A box of this size (about its middle) moved through the world, people and this item aside.</summary>
	SceneTraceResult Clear( GameObject item, Vector3 size, Rotation turn, Vector3 from, Vector3 to )
	{
		return Scene.Trace.Box( BBox.FromPositionAndSize( Vector3.Zero, size ), from, to ).Rotated( turn )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( item )
			.WithoutTags( "trigger", "player", "ragdoll" ).Run();
	}

	/// <summary>On the host: the box has taken too much. It is gone, with the game's crack; the smoke box leaves its smoke.</summary>
	[Rpc.Host]
	void HostBreak( GameObject item )
	{
		if ( !MayAsk() || !inventory.IsValid() ) return;
		var weapon = OwnBox( item );
		if ( weapon == null ) return;
		bool smoke = MgsvItemFacts.Of( weapon ).Slug == "cbox_smoke";
		var at = WorldPosition;
		inventory.Remove( weapon );
		// Refused (by another addon): it goes on
		if ( weapon.IsValid() && !weapon.GameObject.IsDestroyed ) return;
		boxDamage.Remove( weapon );
		if ( smoke ) MgsvItemEffects.LeaveSmoke( Scene, at + Vector3.Up * 20f, MgsvItemNumbers.BoxSmokeRadius, MgsvItemNumbers.BoxSmokeTime );
		Broken( at, smoke );
	}

	BaseCombatWeapon OwnBox( GameObject item )
	{
		if ( item == null || !item.IsValid() || !GameObject.IsDescendant( item ) ) return null;
		var weapon = item.GetComponent<BaseCombatWeapon>( true );
		return MgsvItemFacts.Of( weapon ).What == MgsvItemFacts.Box ? weapon : null;
	}

	/// <summary>Every machine: he dived out of his box here.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	void LeftBehind( Vector3 at )
	{
		MgsvItemSounds.Play( MgsvItemSounds.BoxDive, at + Vector3.Up * 20f );
		MgsvItemEffects.Play( Scene, MgsvItemEffects.BoxDive, at + Vector3.Up * 5f );
	}

	/// <summary>Every machine: a box broke here.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	void Broken( Vector3 at, bool smoke )
	{
		MgsvItemSounds.Play( MgsvItemSounds.BoxBreak, at + Vector3.Up * 20f );
		if ( smoke ) MgsvItemSounds.Play( MgsvItemSounds.SmokePop, at + Vector3.Up * 20f );
		MgsvItemEffects.Play( Scene, smoke ? MgsvItemEffects.SmokePop : MgsvItemEffects.BoxDive, at + Vector3.Up * 15f );
	}

	// ---- Sounds, on every machine from the synced state ----

	/// <summary>The game's sounds as something goes on or comes off (each machine hears the change itself).</summary>
	void Hear()
	{
		if ( heardOnce )
		{
			var at = WorldPosition + Vector3.Up * 30f;
			if ( Boxed != heardBox ) MgsvItemSounds.Play( Boxed ? MgsvItemSounds.BoxIn : MgsvItemSounds.BoxOut, at );
			if ( NightOn && !heardNight ) MgsvItemSounds.Play( MgsvItemSounds.NightOn, at );
			if ( CamoOn != heardCamo ) MgsvItemSounds.Play( CamoOn ? MgsvItemSounds.CamoOn : MgsvItemSounds.CamoOff, at );
		}
		// (nothing for what was already so when this machine first saw him)
		heardOnce = true;
		heardBox = Boxed;
		heardNight = NightOn;
		heardCamo = CamoOn;
		if ( inventory.IsValid() && sinceWarmed > 0.3f )
		{
			sinceWarmed = 0;
			bool carries = false;
			foreach ( var weapon in inventory.Weapons )
				if ( MgsvItemFacts.Of( weapon ).What != MgsvItemFacts.NoItem ) carries = true;
			if ( carries ) MgsvItemSounds.Warm( WorldPosition );
		}
	}

	RealTimeSince sinceWarmed = 100f;
}
