//
// Being an MGSV character: this component goes on your Sandbox player and swaps the Citizen body for a body the
// Fox Engine mount builds from your own copy of the games, animates it with the mount's run-time graph (or its baked
// clips), turns it the way it moves, puts what you hold in its hands, and sets the camera over its shoulder.
// Taking it off puts everything back.
//
// "Your own look" (a BodyPath of OwnLookPrefix + a Snake body): the Citizen stays, in its own clothes, and Snake's body
// is built and animated as ever but hidden, its pose copied onto the Citizen's bones every frame (MgsvRetarget, in
// MgsvOwnLook.csx). The moves, the stances, the stealth profile and the HUD are Snake's (the body is worn, hidden);
// what he holds stays on the Citizen's hands, and his hitboxes, ragdoll and death camera are the Citizen's, Sandbox's.
// Seated or noclipping, or where the two skeletons can't be matched, the Citizen moves by itself.
//
// Your own head on a uniform (a BodyPath of HeadPrefix + a body): the body is worn as any other, with a copy of your
// Citizen's head on its neck instead of its own (MgsvOwnHead, in MgsvOwnHead.csx). Where the mount has no model of the
// body without its head, or the avatar's head can't be had alone, it is the plain body.
//
// Networking: Sandbox lets only the host refresh objects, so a player asks the host through the entity they spawned
// (MgsvCharacterSpawn); the host's MgsvCharacterKeeper adds or removes this component on their player and sets
// BodyPath. Every machine then builds the body for itself (it is never networked), so everyone sees the same
// character. Controller and camera settings are the owner's own.
//

/// <summary>Makes the player it is on look and move like an MGSV character. The host puts it on (<see cref="Put"/>).</summary>
public sealed class MgsvCharacter : Component
{
	/// <summary>
	/// The body: a mount model, mount://&lt;ident&gt;/characters/&lt;group&gt;/&lt;stem&gt;.vmdl, or your own look moving as one
	/// (<see cref="OwnLookPrefix"/> before it), or a body with your own head on it (<see cref="HeadPrefix"/> before it).
	/// Set by the host.
	/// </summary>
	[Property, Sync( SyncFlags.FromHost )] public string BodyPath { get; set; }

	/// <summary>The owner is looking through the character's eyes (so the body faces where they look).</summary>
	[Sync] public bool FirstPerson { get; set; }

	/// <summary>The owner is using what they hold (firing), so the body turns to where they aim.</summary>
	[Sync] public bool Aiming { get; set; }

	/// <summary>The owner is seated or noclipping (Sandbox knows a player is seated only on the owner's machine).</summary>
	[Sync] public bool Carrying { get; set; }

	/// <summary>
	/// The owner's MGSV stance: 0 stand, 1 crouch, 2 prone; -1 while the owner's body has no player graph (Sandbox's own
	/// duck is used then). Every machine sizes his hull from it (the controller syncs IsDucking, not DuckedHeight).
	/// </summary>
	[Sync] public int Posture { get; set; } = -1;

	/// <summary>The owner's facing (degrees): a lying body is long, so every machine must lay it the same way.</summary>
	[Sync] public float Facing { get; set; }

	/// <summary>The player graph's action ("none", a one-shot or a loop), and a count bumped for every one-shot.</summary>
	[Sync] public string Action { get; set; } = "none";
	[Sync] public int ActionSerial { get; set; }

	// The hands, and a held gun's grip on the right as the mount's soldiers hold theirs (measured in the game's
	// idle): the grip 8 cm along the hand, the barrel along the hand's -Y with its top along +X. The left is mirrored.
	public const string RightHand = "SKL_023_RHAND";
	public const string LeftHand = "SKL_013_LHAND";
	const string LeftFoot = "SKL_032_LFOOT", RightFoot = "SKL_042_RFOOT";
	static readonly global::Transform RightGrip = new global::Transform( new Vector3( 0f, -0.08f * 39.3701f, 0f ), Rotation.LookAt( new Vector3( 0f, -1f, 0f ), new Vector3( 1f, 0f, 0f ) ) );
	// The Phantom Cigar in the right hand: between the thumb and the first finger, its mouth end at the lips where the
	// game's smoking clip has the hand up (worked out from that clip: the lips stay within 3 mm of one place in the
	// hand all the while). The model lies along its +X, the lit end ahead
	static readonly global::Transform CigarGrip = new global::Transform( new Vector3( 0.88f, -4.79f, -2.04f ), Rotation.LookAt( new Vector3( -0.933f, -0.235f, -0.273f ), new Vector3( 0f, 0f, 1f ) ) );
	static readonly global::Transform LeftGrip = new global::Transform( new Vector3( 0f, 0.08f * 39.3701f, 0f ), Rotation.LookAt( new Vector3( 0f, 1f, 0f ), new Vector3( 1f, 0f, 0f ) ) );

	// Speeds the mount's graph places its clips at (inches a second): the walk, and the run, which also plays for the
	// dash until the mount bakes the dash
	const float GraphWalkSpeed = 55f;
	const float GraphRunSpeed = 180f;

	// MGSV's pace on foot (inches a second): the normal run, the dash (held Run), and moving crouched
	const float RunSpeed = 180f;
	const float DashSpeed = 255f;
	const float CrouchSpeed = 70f;

	// With the player graph, Snake's measured paces (inches a second): the run (default), the dash (held Run), the
	// crouched run, the crawl, and the slow walks (Walk held)
	const float PlayerRun = 190f;
	const float PlayerDash = 343f;
	const float PlayerCrouch = 129f;
	const float PlayerCrawl = 55f;
	const float PlayerWalk = 49f;
	const float PlayerCrouchWalk = 29f;
	// The ready (armed) paces: facing his aim they differ by direction (ahead, diagonal, sideways, back), as the
	// clips' feet keep them; the slow walk is the same every way
	const float ReadyRun = 172f;
	const float ReadyRunDiagonal = 162f;
	const float ReadyRunSide = 165f;
	const float ReadyRunBack = 129f;
	const float ReadyCrouch = 143f;
	const float ReadyCrouchBack = 89f;
	const float ReadyCrawl = 48f;
	const float ReadyCrawlBack = 34f;
	const float ReadyWalk = 48f;
	// Walk's friction never takes less than its stop speed (Sandbox's 100) times its friction (4 x 1.25) off each second,
	// and its acceleration gives back at most 10 x the pace: below about 50 in/s (the slow walk 49, the crouched walk
	// 29, the ready crawl 48 to 34, any pace on a light push of a stick) he would sink, step by step, towards a crawl as
	// his feet walk on. Moving, the stop speed is kept under twice his pace (walk then holds it exactly); standing
	// still, Sandbox's, so he stops as crisply as ever
	const float SandboxStopSpeed = 100f;
	const float LeastStopSpeed = 10f;
	// Moving faster than this, standing with Run held, is the dash
	const float DashingSpeed = ( PlayerRun + PlayerDash ) * 0.5f;
	// The hull: crouched as Sandbox's prefab, prone low; eased at this rate (in/s) so the eye and camera don't snap
	const float CrouchHeight = 36f;
	const float ProneHeight = 20f;
	const float HullRate = 70f;
	// Duck held this long lies him down (or, prone, stands him up); released sooner it toggles crouch
	const float HoldForProne = 0.3f;
	// The crawl: the prone set only crawls ahead, so he turns on the spot (degrees a second) and crawls on once he
	// faces within this many degrees of the push
	const float CrawlTurnRate = 120f;
	const float CrawlCone = 50f;
	// The skid to a stop needs a dash this long (s), let go of within this long of it ending
	const float DashForStop = 0.4f;
	const float StopAfterDash = 0.15f;
	// Let go of for less than this (s), the dash goes on: a key changed for another, a stick through its middle
	const float DashRelease = 0.06f;
	// How far the travelling clips carry him (inches from the start, at seconds), measured by the mount on Snake's
	// body (mount bb11133: the player graph's "root travel" log line). Every clip plays in place: the addon moves him
	// along these. The Phantom Pain's dive and Ground Zeroes' differ
	static readonly float[] TppDiveTimes = new float[] { 0f, 0.2f, 0.4f, 0.6f, 0.8f, 1f, 1.2f, 1.78f };
	static readonly float[] TppDiveTravel = new float[] { 0f, 64f, 113f, 155f, 183f, 200f, 210f, 211f };
	static readonly float[] GzDiveTimes = new float[] { 0f, 0.11f, 0.23f, 0.34f, 0.45f, 0.56f, 0.68f, 0.79f, 0.9f, 1.02f };
	static readonly float[] GzDiveTravel = new float[] { 0f, 35f, 72f, 100f, 125f, 150f, 169f, 183f, 193f, 200f };
	// The skid to a stop after a dash
	static readonly float[] SkidTimes = new float[] { 0f, 0.18f, 0.36f, 0.54f, 0.72f, 0.9f, 1.08f, 1.62f };
	static readonly float[] SkidTravel = new float[] { 0f, 37f, 64f, 80f, 88f, 96f, 99f, 101f };
	// In a cardboard box (from the mount's own reading of its clips' roots): the leap into the slide, getting up out of it, and
	// the dives out of the box from a crouch and lying down
	static readonly float[] BoxDiveTimes = new float[] { 0f, 0.05f, 0.083f, 0.267f, 0.467f, 0.583f, 0.667f };
	static readonly float[] BoxDiveTravel = new float[] { 0f, 2.8f, 11.4f, 83.6f, 144.1f, 170f, 177.2f };
	static readonly float[] BoxLandTimes = new float[] { 0f, 0.067f, 0.217f, 0.383f, 1.083f };
	static readonly float[] BoxLandTravel = new float[] { 0f, 3.3f, 20.5f, 34.1f, 39.4f };
	static readonly float[] BoxCrouchDiveTimes = new float[] { 0f, 0.05f, 0.083f, 0.25f, 0.467f, 0.733f, 0.917f, 1.283f, 1.917f };
	static readonly float[] BoxCrouchDiveTravel = new float[] { 0f, 1.1f, 8.4f, 78.8f, 145.4f, 187.6f, 201f, 216.7f, 221.8f };
	static readonly float[] BoxProneDiveTimes = new float[] { 0f, 0.133f, 0.383f, 0.933f, 1.333f, 1.567f, 2f };
	static readonly float[] BoxProneDiveTravel = new float[] { 0f, 0.7f, 14.7f, 57.4f, 83.8f, 91.6f, 93.1f };
	const string BoxInAction = "box_in", BoxOutAction = "box_out";
	const float BoxInTime = 0.55f, BoxOutTime = 0.667f;
	// The slide lies between the leap and getting up, for as long as he has speed: from how fast, slowed by how much (in/s a
	// second), pulled down a slope by gravity, no faster than this, over at this, and never longer (by feel: the clip plays
	// in place). He leaps going at least this fast, and stands again this long into getting up
	const float SlideSpeed = 140f, SlideFriction = 110f, SlideGravity = 800f, SlideMost = 320f, SlideLeast = 50f, SlideLongest = 8f;
	const float SlideFrom = 100f, SlideRise = 0.35f;

	// Rolling over while prone, at an even pace: 47 in left and 53 in right per 0.6 s turn
	const float RollLeftSpeed = 47f / 0.6f;
	const float RollRightSpeed = 53f / 0.6f;

	// The over-the-shoulder camera: back, right, up from the eyes
	static readonly Vector3 ShoulderCamera = new Vector3( 110f, 26f, -4f );
	// Sandbox's player prefab's camera and paces, put back when what we found was our own (after a script reload)
	static readonly Vector3 SandboxCamera = new Vector3( 96f, 0f, -4f );
	const float SandboxWalk = 275f;
	const float SandboxRun = 475f;
	const float SandboxDucked = 110f;
	const float SandboxSwimLevel = 0.7f;

	// ---- Who is what (the host decides) ----

	/// <summary>The local player's own character component, or null when they are themselves.</summary>
	public static MgsvCharacter Local()
	{
		var player = Player.FindLocalPlayer();
		return player.IsValid() ? player.GetComponent<MgsvCharacter>() : null;
	}

	/// <summary>Before a body's path: your own Citizen, moving as that (hidden) body does.</summary>
	public const string OwnLookPrefix = "own:";

	/// <summary>A choice of your own look, moving as the body after the prefix.</summary>
	public static bool IsOwnLook( string path )
	{
		return !string.IsNullOrEmpty( path ) && path.StartsWith( OwnLookPrefix, StringComparison.Ordinal );
	}

	/// <summary>Before a body's path: that body, with your own Citizen's head on it in place of its own.</summary>
	public const string HeadPrefix = "head:";

	/// <summary>A choice of a body with your own head on it.</summary>
	public static bool IsOwnHead( string path )
	{
		return !string.IsNullOrEmpty( path ) && path.StartsWith( HeadPrefix, StringComparison.Ordinal );
	}

	/// <summary>The body a choice builds (for your own look, the hidden one it moves as). Only one prefix is taken off.</summary>
	public static string SourceOf( string path )
	{
		if ( IsOwnLook( path ) ) return path.Substring( OwnLookPrefix.Length );
		return IsOwnHead( path ) ? path.Substring( HeadPrefix.Length ) : path;
	}

	/// <summary>
	/// Only the mount's character models, or your own look moving as one, or one with your own head (anything else could
	/// be any resource on the host).
	/// </summary>
	public static bool IsBodyPath( string path )
	{
		path = SourceOf( path );
		if ( string.IsNullOrEmpty( path ) || path.Length >= 260 || path.Contains( ".." ) ) return false;
		if ( !path.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase ) ) return false;
		// No control characters (the keeper keeps its choices as tab-separated lines)
		foreach ( var c in path )
			if ( char.IsControl( c ) ) return false;
		foreach ( var mount in MgsvBodies.Mounts )
			if ( path.StartsWith( "mount://" + mount + "/characters/", StringComparison.OrdinalIgnoreCase ) ) return true;
		return false;
	}

	/// <summary>On the host: makes this player the character (adding the component if need be).</summary>
	public static void Put( Player player, string bodyPath )
	{
		var character = player.GetComponent<MgsvCharacter>();
		bool added = !character.IsValid();
		if ( added ) character = player.AddComponent<MgsvCharacter>();
		character.BodyPath = bodyPath;
		// The other machines (the owner too) learn of a component added after the player spawned only from a refresh.
		// Just this component's: a whole-object refresh would also put the host's copy of the rest of the owner's player
		// (its transform, other components, the Citizen's state) over theirs
		if ( added ) RefreshOne( player, character, "the character" );
		// The NPCs' eyes and ears (the mount's profile, synced from the owner). Only the host can send it to everyone
		// (Sandbox's clients may not refresh); the NPCs that read it run on the host. Without it he is still the
		// character, and the NPCs see him by the controller's duck
		if ( MgsvMountTypes.Reachable( StealthProfile ) )
		{
			try
			{
				AddStealthProfile( player );
			}
			catch ( Exception e )
			{
				MgsvMountTypes.Failed( StealthProfile, e );
			}
		}
		// What he uses the game's items with (in MgsvItems.csx)
		KeepItems( player );
	}

	/// <summary>On the host: the component that uses the game's items, on this player if it has none.</summary>
	static void KeepItems( Player player )
	{
		if ( player.GetComponent<MgsvItems>( true ).IsValid() ) return;
		var items = player.AddComponent<MgsvItems>();
		RefreshOne( player, items, "the items" );
	}

	// The mount's types are named only in the small methods below, each called in a try: Breen refuses a name the
	// mount doesn't give scripts (or a missing mount) when the method or line naming it runs, so it fails just that
	// method, and its caller goes on without it (MgsvMountTypes.Failed turns the part off only for such a name)
	const string StealthProfile = "stealth profile";

	/// <summary>On the host: puts the mount's stealth profile on this player, if it has none, and sends it to everyone.</summary>
	static void AddStealthProfile( Player player )
	{
		var profile = player.GetComponent<FoxEngine.Npc.MgsvStealthProfile>();
		if ( profile.IsValid() ) return;
		profile = player.AddComponent<FoxEngine.Npc.MgsvStealthProfile>();
		RefreshOne( player, profile, "the stealth profile" );
	}

	/// <summary>On the host: takes the mount's stealth profile off this player, and sends its removal to everyone.</summary>
	static void RemoveStealthProfile( Player player )
	{
		var profile = player.GetComponent<FoxEngine.Npc.MgsvStealthProfile>();
		if ( !profile.IsValid() ) return;
		profile.Destroy();
		RefreshOne( player, profile, "the stealth profile's removal" );
	}

	/// <summary>
	/// The owner: his stance on the mount's stealth profile, if the host has put one on him (it is synced from us).
	/// <paramref name="stance"/> is the mount's stance as a number: 0 Auto (the controller's duck), 1 Stand,
	/// 2 Crouch, 3 Prone.
	/// </summary>
	void WriteStance( int stance )
	{
		var profile = GetComponent<FoxEngine.Npc.MgsvStealthProfile>();
		if ( !profile.IsValid() ) return;
		// The stance enum isn't named: before mount e0fe2d4 it was a top-level enum the engine's type library leaves out,
		// which Breen refuses however it is spelt (since then it is MgsvStealthProfile.Stances). The property's own
		// value minus its number is Auto, and counting up from Auto gives the others, in the mount's order, with either
		var wanted = profile.Stance - (int)profile.Stance;
		wanted = wanted + stance;
		if ( profile.Stance != wanted ) profile.Stance = wanted;
	}

	/// <summary>On the host: sends one component (added, or destroyed) to everyone, the whole player if that fails.</summary>
	static void RefreshOne( Player player, Component component, string what )
	{
		try
		{
			player.GameObject.Network.Refresh( component );
		}
		catch ( Exception e )
		{
			Log.Warning( "MGSV Player: couldn't refresh " + what + " alone (" + e.Message + "), refreshing the whole player" );
			player.GameObject.Network.Refresh();
		}
	}

	/// <summary>On the host: makes this player their own Sandbox self again.</summary>
	public static void TakeFrom( Player player )
	{
		if ( MgsvMountTypes.Reachable( StealthProfile ) )
		{
			try
			{
				RemoveStealthProfile( player );
			}
			catch ( Exception e )
			{
				MgsvMountTypes.Failed( StealthProfile, e );
			}
		}
		var character = player.GetComponent<MgsvCharacter>();
		if ( !character.IsValid() ) return;
		character.Destroy();
		// Gone from the scene now, so this sends its removal to everyone (the host may remove it from anyone's player)
		RefreshOne( player, character, "the character's removal" );
		// After it, so the Citizen is back for the box to go back on
		var items = player.GetComponent<MgsvItems>( true );
		if ( !items.IsValid() ) return;
		items.Destroy();
		RefreshOne( player, items, "the items' removal" );
	}

	// ---- The body, on every machine ----

	PlayerController controller;
	SkinnedModelRenderer citizen;
	GameObject citizenObject;
	// Told the host's keeper what this player wears (after a host change the keeper may not know)
	bool reported;
	GameObject body;
	// Seated (every machine reads it: the seat is the player's parent, which is networked): the chair, how he sits in
	// it (player.ag's "seat"), the Walker Gear's or D-Horse's gait under him, whether he is seen in it, may aim from it
	BaseChair seatChair;
	string seatPose;
	string seatGait;
	bool riderHidden;
	bool seatAims;
	// A way of sitting plays (this body's graph has it: Ground Zeroes' has only the mounted gun's)
	bool seatPlays;
	// On a chair that isn't one of the game's vehicles: he sits our way, his origin this far from the seat (in its frame, at
	// its size) so that his hips are on it, and how much of that he has (0 to 1, as the graph sits him down and gets him up)
	bool chairPlays;
	Vector3 seatShift;
	float seatEased;
	// The Sandbox vehicle the chair is part of (looked for once a chair), whether he drives it, and our word after its own
	BaseChair vehicleOf;
	FourWheelVehicle seatVehicle;
	bool seatDrives;
	bool drove;
	IDisposable latePlace;
	// His legs' length against Snake's (0: not measured yet)
	float legSize;
	SkinnedModelRenderer renderer;

	/// <summary>
	/// Whether an MGSV body is built here and moves him (not while it loads, or where it won't): shown, or for your own
	/// look hidden, its moves on the Citizen. Snake's moveset either way, so the MGSV HUD shows for both.
	/// </summary>
	public bool Worn => renderer.IsValid();

	// ---- What the items (MgsvItems) ask of him ----

	MgsvItems items;
	// The owner's body has no player graph and he is in a box: its duck is held down by us meanwhile
	bool boxDuck;

	/// <summary>The owner is seated or noclipping, or was until this frame (his stance after it isn't settled yet).</summary>
	public bool StillCarried => Carrying || wasCarried;
	bool wasCarried;

	/// <summary>The owner is diving.</summary>
	public bool Diving => diving;

	/// <summary>Which way his body faces on this machine (degrees), and how fast he goes over the ground.</summary>
	public float TurnedTo => IsProxy && !renderer.IsValid() ? Facing : facingYaw;
	public float Pace => velocity.WithZ( 0f ).Length;

	/// <summary>
	/// The owner may smoke: standing or crouched, still, on the ground, his keys his own. Moving off ends it; to
	/// <paramref name="start"/> he must have stopped, and not be in a move.
	/// </summary>
	public bool CanSmoke( bool start )
	{
		if ( Carrying || diving || rolling != 0 || ownPosture == 2 || !controller.IsValid() || !controller.IsOnGround ) return false;
		if ( controller.UseInputControls && Input.AnalogMove.Length > 0.1f ) return false;
		return !start || ( Pace < 20f && !skidding );
	}

	// The graph here took the cigar as an item: it has the game's smoking clips (The Phantom Pain's, with a mount new enough)
	bool cigarPlays;

	/// <summary>Whether his body here plays the cigar's clips (asked of the graph as he starts to smoke).</summary>
	public bool PlaysCigar => cigarPlays;

	/// <summary>
	/// The cigar in the Citizen's fingers, in your own look (null: he holds none; on an MGSV body HoldThings does it): it stays
	/// on the hold bone the mount made it on, which the pose turns as Snake's hand with a gun's grip on it.
	/// </summary>
	public void HoldCigar( GameObject cigar )
	{
		if ( cigar != null && cigar.IsValid() && renderer.IsValid() && ownLook ) cigar.LocalTransform = RightGrip.ToLocal( CigarGrip );
	}

	/// <summary>Where the smoke leaves his mouth, and the way it goes: before his eyes on his own machine in first person.</summary>
	public global::Transform Mouth()
	{
		if ( !controller.IsValid() ) return new global::Transform( WorldPosition + Vector3.Up * 60f );
		if ( !IsProxy && FirstPerson )
		{
			var look = controller.EyeAngles.ToRotation();
			return new global::Transform( controller.EyePosition + look * new Vector3( 10f, 0f, -4f ), look );
		}
		global::Transform head;
		// (a little ahead of the lips, from the head's joint)
		if ( renderer.IsValid() && !ownLook && renderer.TryGetBoneTransform( MgsvOwnHead.HeadBone, out head ) )
			return new global::Transform( head.Position + head.Rotation * new Vector3( 7.5f, 0f, -0.5f ), head.Rotation );
		var turn = Rotation.FromYaw( TurnedTo );
		if ( ownLook && citizen.IsValid() && citizen.TryGetBoneTransform( "head", out head ) )
			return new global::Transform( head.Position + turn * new Vector3( 9f, 0f, 1f ), turn );
		return new global::Transform( controller.EyePosition + turn * new Vector3( 7f, 0f, -3f ), turn );
	}

	/// <summary>He is in a cardboard box (every machine knows).</summary>
	bool InBox()
	{
		if ( !items.IsValid() ) items = GetComponent<MgsvItems>();
		return items.IsValid() && items.Boxed;
	}

	/// <summary>In a box on a body whose graph can't fold him into one: not drawn, or his head would stand out of it.</summary>
	bool TooTallForBox()
	{
		return InBox() && !BoxPoses();
	}

	/// <summary>
	/// Whether his body here has the game's moves in a box: The Phantom Pain's player graph, with a mount new enough. All
	/// that is his stance, pace and dive in one goes by it; without it he is crouched in it, and hidden.
	/// </summary>
	bool BoxPoses()
	{
		return playerGraph && GraphTakes( "item", "box" );
	}

	// What this body's graph can be told: its parameters by name, with the values each takes by name (none for numbers and
	// switches). Read from the graph once it is put on (null until then)
	Dictionary<string, List<string>> graphParts;

	/// <summary>
	/// Whether this body's graph has a parameter that takes a value ("seat", "sit_drive"). The mount's graphs differ by game
	/// and by the mount's age, and setting a value one doesn't have needn't be refused, so it is asked of the graph's own
	/// list. (Not Parameters.Contains: that is whether a value has been saved for it, never so here.)
	/// </summary>
	bool GraphTakes( string name, string value )
	{
		if ( !hasGraph || !renderer.IsValid() ) return false;
		if ( graphParts == null ) ReadGraph();
		return Takes( graphParts, name, value );
	}

	static bool Takes( Dictionary<string, List<string>> parts, string name, string value )
	{
		List<string> values;
		return parts != null && parts.TryGetValue( name, out values ) && values.Contains( value );
	}

	/// <summary>What the graph on a body can be told; null while it has none.</summary>
	static Dictionary<string, List<string>> PartsOf( SkinnedModelRenderer on )
	{
		var graph = on.Animation.Graph;
		if ( graph == null || graph.Parameters.Count == 0 ) return null;
		var parts = new Dictionary<string, List<string>>();
		foreach ( var part in graph.Parameters )
		{
			var values = new List<string>();
			if ( part.Options != null )
				foreach ( var value in part.Options ) values.Add( value );
			parts[part.Name] = values;
		}
		return parts;
	}

	void ReadGraph()
	{
		graphParts = PartsOf( renderer );
		if ( graphParts != null && playerGraph )
			Log.Info( "MGSV Player: this body's moves: weapons " + Listed( "weapon" ) + "; seats " + Listed( "seat" ) + "; items " + Listed( "item" ) );
	}

	string Listed( string name )
	{
		List<string> values;
		return graphParts.TryGetValue( name, out values ) && values.Count > 0 ? string.Join( ", ", values ) : "none (an older mount?)";
	}

	// ---- How he holds what he holds (MgsvHold) ----

	// The hold this body's graph plays for the weapon last asked about: decided once for each weapon and graph
	BaseCombatWeapon playedOf;
	Dictionary<string, List<string>> playedIn;
	MgsvHold played;

	/// <summary>
	/// The hold his graph plays for a weapon: its own, or the nearest a graph without that has (the mount's age and game
	/// decide); null on one with no such choice (the soldiers', an older mount's), which has only a rifle's poses.
	/// </summary>
	MgsvHold Played( BaseCombatWeapon weapon )
	{
		// (read first, if it wasn't yet)
		GraphTakes( "weapon", MgsvHold.Rifle.Value );
		if ( weapon == playedOf && graphParts == playedIn ) return played;
		playedOf = weapon;
		playedIn = graphParts;
		played = PlayedIn( graphParts, MgsvHold.Of( weapon ) );
		return played;
	}

	static MgsvHold PlayedIn( Dictionary<string, List<string>> parts, MgsvHold hold )
	{
		for ( var h = hold; h != null; h = h.Nearest )
			if ( Takes( parts, "weapon", h.Value ) ) return h;
		return null;
	}

	/// <summary>
	/// Whether he stands ready with what he holds out (the graph's "armed"): with any gun, and with what isn't one (a
	/// grenade, a shield, the camera) unless all his body has is the rifle's stance.
	/// </summary>
	bool HoldsReady()
	{
		var held = HeldGun();
		return held != null && ( MgsvHold.Of( held ).Gun || Played( held ) != null );
	}

	/// <summary>
	/// The grip a weapon has in the right hand: the soldiers', turned as the hold played has it (none played, swung things and
	/// the game's items: as it is).
	/// </summary>
	static global::Transform GripOf( BaseCombatWeapon weapon, MgsvHold plays )
	{
		if ( plays == null || IsSwung( weapon ) || IsItem( weapon ) ) return RightGrip;
		return new global::Transform( RightGrip.Position, RightGrip.Rotation * plays.Turn );
	}

	// Where the box is on him, on every machine
	readonly MgsvBoxPose boxPose = new MgsvBoxPose();

	/// <summary>
	/// Every frame a box is drawn round him (or coming off him), on every machine: where it goes from his feet, turned with
	/// him; null where his body has no moves for it.
	/// </summary>
	public MgsvBoxPose BoxPlace()
	{
		if ( !BoxPoses() || !body.IsValid() ) return null;
		int posture = Posture;
		if ( posture < 0 ) posture = controller.IsDucking ? 1 : 0;
		// His feet, apart: where in his stride he is
		var apart = Vector3.Zero;
		global::Transform left, right;
		if ( renderer.TryGetBoneTransform( LeftFoot, out left ) && renderer.TryGetBoneTransform( RightFoot, out right ) )
			apart = body.WorldRotation.Inverse * ( left.Position - right.Position );
		boxPose.Move( posture, Pace, actionPlays ? lastAction : "none", sinceAction, apart, ownLook );
		return boxPose;
	}

	/// <summary>His box is coming off: the clip lifts it over his head (it isn't in his hand any more, so a stand-in is drawn).</summary>
	public bool TakingBoxOff => actionPlays && lastAction == BoxOutAction && sinceAction < MgsvBoxPose.OutShown && BoxPoses();
	string applied;
	// The body built here: the path chosen, or for your own look the Snake this machine has (which may not be the one
	// chosen: a machine without it falls back on its own best)
	string source;
	string failedPath;
	RealTimeSince sinceFailed;
	bool hasGraph;
	// The graph is the mount's player graph (player.ag), not the soldiers' (soldier.ag)
	bool playerGraph;
	HashSet<string> sequences;

	// What the owner's controller had, put back when the character is taken off
	bool ownerSaved;
	bool savedThirdPerson;
	bool savedRunByDefault;
	Vector3 savedCameraOffset;
	float savedWalk;
	float savedRun;
	float savedDucked;
	// Walk's stop speed as it was (Sandbox's), while ours is lowered for a slow pace (-1: not known yet)
	float savedStopSpeed = -1f;
	string savedDuckButton;
	float savedJump;

	// The hull, on every machine: its eased height, and the crouched height to put back
	float hull;
	bool hullSaved;
	float savedDuckedHeight;

	// The owner's stance and moves (written to the synced properties every frame, so a refresh can't roll them back)
	MgsvPushMode pushMode;
	int ownPosture = -1;
	string ownAction = "none";
	int ownSerial;
	RealTimeSince sinceDuckPressed;
	bool duckHeld;
	bool duckUsed;
	bool diving;
	bool skidding;
	TimeSince sinceSkid;
	Vector3 skidDirection;
	TimeSince sinceDive;
	Vector3 diveDirection;
	int rolling;
	TimeSince sinceRolled = 10f;
	bool wasTakenOver;
	bool wasOnGround = true;
	TimeSince sinceGrounded;
	TimeSince sinceDashed;
	TimeSince sinceDashStarted;
	bool wasDashing;
	float dashLasted;
	TimeSince sincePushed;
	// Crawling, he turns to where he is pushed (Move reads it; the owner's only)
	bool crawlTurn;
	float crawlYaw;
	// Sandbox's swim mode, whose level of water to swim at the owner scales to his stance, and its own level to put back
	Sandbox.Movement.MoveModeSwim swim;
	bool swimSaved;
	float savedSwimLevel;

	// The graph's action, on every machine: the serial last seen, and whether a one-shot seen on joining is held off
	bool serialKnown;
	int lastSerial;
	string lastAction = "none";
	bool heldOff;
	// Whether the action plays now, and since when
	bool actionPlays;
	TimeSince sinceAction;

	// The owner in a box: putting it on or taking it off (how long that takes, 0 when he isn't), and the slide in it: 0 none,
	// 1 the leap, 2 sliding, 3 getting up
	float boxHands;
	TimeSince sinceBoxHands;
	int sliding;
	TimeSince sinceSlide;
	float slideSpeed;
	// Which dive he is in: his own, or out of a box from a crouch or lying
	int diveKind;

	// Facing and pace, worked out on every machine from how the player moves (relative to what carries them)
	Vector3 lastLocalPosition;
	GameObject lastParent;
	bool hasLastPosition;
	Vector3 velocity;
	float facingYaw;
	float lookWeight;
	float lookYaw;
	float lookPitch;
	float stride;
	int foot;
	bool fired;
	RealTimeSince sinceFired;
	float aimFor;
	float aimWeight;
	float aimYaw;
	float aimPitch;

	/// <summary>Where each held thing's world model sat before we moved it onto our hands.</summary>
	readonly Dictionary<GameObject, MgsvHeldPlace> heldPlaces = new Dictionary<GameObject, MgsvHeldPlace>();

	// Your own look, on every machine: the body is hidden and its pose put on the Citizen, which stays (no retarget
	// until first needed). Posing: the Citizen took this frame's pose (its own graph and the controller's animating off)
	bool ownLook;
	MgsvRetarget retarget;
	bool posing;
	int lookFrame;
	// The body was built this frame and hasn't been animated yet (read now, it would give his bind's T): not posed from
	bool builtNow;
	// What the body's graph was last told: walking (its feet move), for the retarget's watch
	bool graphWalking;
	// Your own look moving as another Snake than the one chosen (that one wouldn't load here): the chosen one tried
	// again now and then (a mount still registering), and the body rebuilt from it once it loads
	RealTimeSince sinceChosenTried;
	int chosenTries;

	/// <summary>Your own look: leave the Citizen's twist and helper bones to its own constraints (a test switch: off poses them here).</summary>
	[Property] public bool OwnLookHelpersByEngine { get; set; }

	/// <summary>Your own look: leave the bones that only ride their parents (eyes, lids, ears, knuckles) unposed, for speed (a test switch).</summary>
	[Property] public bool OwnLookSkipCarried { get; set; }

	/// <summary>Your own look: hide Snake's body from this machine's camera by a tag instead of not drawing it (a test switch, if a body not drawn isn't animated).</summary>
	[Property] public bool OwnLookHideByTag { get; set; }

	/// <summary>Your own look: log what the posing costs, every 10 s.</summary>
	[Property] public bool OwnLookTiming { get; set; } = true;

	// Your own head on the body, on every machine (null while the choice has none), and the copy of it the corpse's spare
	// was last made from
	MgsvOwnHead head;
	int headKept = -1;
	MgsvSpareHead spareHead;
	// The body built here is the one without a head, for yours; and when it was last looked at whether it should be
	bool headless;
	RealTimeSince sinceFitted;

	/// <summary>Whether your own head is on the body here.</summary>
	public bool OwnHeadOn => head != null && head.On;

	// These three are for trying out, on this machine: they aren't synced, but a player who joins later gets the host's
	// (as every property of a component)

	/// <summary>Your own head on a uniform: times the measured size (0.7 for the Citizen's, 1 for the human avatar's, by the body's own size).</summary>
	[Property] public float OwnHeadScale { get; set; } = 1f;

	/// <summary>Your own head on a uniform: moved this far from the measured place (inches: ahead, left, up, turning with the head).</summary>
	[Property] public Vector3 OwnHeadOffset { get; set; }

	/// <summary>Your own head on a uniform: its neck follows the body's neck (a test switch: off holds it stiff under the head).</summary>
	[Property] public bool OwnHeadNeckBends { get; set; } = true;

	/// <summary>Your own look: hand the Citizen world-space bones instead of model space (a debug switch: the engine takes model space).</summary>
	public bool OwnLookWorldSpace;

	protected override void OnStart()
	{
		controller = GetComponent<PlayerController>();
		// Sandbox's death camera can't follow these bodies: ours takes over while we're dead
		if ( !IsProxy ) MgsvDeathCamera.Ensure( Scene );
		if ( !IsProxy ) MgsvPlayerHud.Ensure( Scene );
		// The weapon and item select menu (on every machine: it also puts Sandbox's own weapon bar back on where the
		// local player wears no body, should the host's switched-off one have reached it)
		MgsvEquipMenu.Ensure( Scene );
	}

	protected override void OnUpdate()
	{
		if ( !controller.IsValid() ) controller = GetComponent<PlayerController>();
		if ( !controller.IsValid() ) return;
		// Our body was removed under us (a refresh or a reload took the child): build it again
		if ( !string.IsNullOrEmpty( applied ) && !renderer.IsValid() ) applied = null;
		builtNow = false;
		RetryChosen();
		if ( applied != BodyPath ) Apply( BodyPath );
		// Whether the Citizen takes the hidden body's pose this frame: decided once, before anything animates it
		bool pose = WantPose();
		KeepCitizen( pose );
		KeepHead();
		if ( !reported && Networking.IsHost && IsBodyPath( BodyPath ) )
		{
			reported = true;
			MgsvCharacterKeeper.For( Scene ).Adopt( Network.Owner, BodyPath );
			// One put on by an older copy of these scripts, before the items
			var player = GetComponent<Player>();
			if ( player.IsValid() ) KeepItems( player );
		}
		if ( !renderer.IsValid() )
		{
			// No body here: his hull still follows the owner's stance (others' shots and NPCs don't care, the world does).
			// The owner without one still gives the others his facing, who may have built the body
			if ( IsProxy ) Hull();
			else
			{
				OwnerFlags();
				FaceWithoutBody();
			}
			return;
		}

		if ( !IsProxy ) UpdateOwner();
		Hull();
		ReadSeat();
		Move();
		ShowRider();
		if ( !IsProxy ) Facing = Angles.NormalizeAngle( facingYaw );
		Animate();
		Footsteps();
		if ( ownLook ) PoseCitizen( pose );
	}

	/// <summary>
	/// The owner's facing while his own machine has no body (it won't load here, but may elsewhere): where he looks
	/// in first person, otherwise the way he moves, as stage 1 turned every body.
	/// </summary>
	void FaceWithoutBody()
	{
		// Seated, the others turn him with the seat (Carrying): his facing is the seat's
		var parent = GameObject.Parent;
		if ( Carrying && parent.IsValid() && parent != Scene )
		{
			facingYaw = parent.WorldRotation.Yaw();
			Facing = Angles.NormalizeAngle( facingYaw );
			return;
		}
		var flat = controller.Velocity.WithZ( 0f );
		float target = facingYaw;
		if ( !controller.ThirdPerson ) target = controller.EyeAngles.yaw;
		else if ( flat.Length > 20f ) target = Rotation.LookAt( flat.Normal ).Yaw();
		float turn = 540f * Time.Delta;
		facingYaw += Math.Clamp( Angles.NormalizeAngle( target - facingYaw ), -turn, turn );
		Facing = Angles.NormalizeAngle( facingYaw );
	}

	protected override void OnPreRender()
	{
		// Your own look: what he holds stays on the Citizen's hold bones, which the pose turns as Snake's hands
		if ( renderer.IsValid() && !ownLook ) HoldThings();
		if ( head != null ) head.Follow();
	}

	protected override void OnDestroy()
	{
		TakeOff();
	}

	protected override void OnDisabled()
	{
		TakeOff();
	}

	/// <summary>
	/// Puts the body on: a renderer (and hitboxes) of our own, made the controller's, with the Citizen's hidden. The
	/// model is loaded first: if it won't load, whatever he was stays as it is.
	/// </summary>
	void Apply( string path )
	{
		if ( string.IsNullOrEmpty( path ) )
		{
			TakeOff();
			applied = path;
			return;
		}

		// A body that won't load (the mount still registering, or the game not mounted here) is tried again now and then
		if ( path == failedPath && sinceFailed < 5f ) return;
		bool own = IsOwnLook( path );
		string chosen = SourceOf( path );
		string from = chosen;
		FindCitizen();
		// Your own head on it: the body without its own, where the mount has one and there is a head to put on it
		var bare = TakesHead( path ) ? MgsvHeadSwitch.Load( from ) : null;
		var model = bare != null ? bare : LoadBody( from );
		// Your own look moves as whichever Snake this machine has when the one chosen won't load here (only one of the
		// games, another install): the moves are the same set
		if ( model == null && own )
		{
			foreach ( var other in MgsvBodies.OwnLookSources() )
			{
				if ( string.Equals( other, chosen, StringComparison.OrdinalIgnoreCase ) ) continue;
				model = LoadBody( other );
				if ( model == null ) continue;
				from = other;
				Log.Info( "MGSV Player: your own look moves as " + other + " on this machine (" + chosen + " won't load here)" );
				break;
			}
		}
		if ( model == null )
		{
			if ( path != failedPath ) Log.Warning( "MGSV Player: couldn't load " + chosen + ( own ? " (nor another Snake, for your own look)" : "" )
				+ ". Is the Fox Engine mount installed and the game mounted? Trying again every 5 s" );
			failedPath = path;
			sinceFailed = 0;
			return;
		}
		failedPath = null;
		applied = path;
		source = from;
		headless = bare != null;
		sinceFitted = 0;
		if ( IsOwnHead( path ) && !headless )
			Log.Info( "MGSV Player: " + from + " keeps its own head here: " + ( citizen.IsValid() && !MgsvCitizenCopy.CanGive( citizen )
				? "this avatar's head can't be had without its body" : "the installed mount has no model of it without one" ) );
		builtNow = true;
		graphWalking = false;
		sinceChosenTried = 0;
		chosenTries = 0;

		// A new body: the Citizen animates itself again until it is posed from it (your own look, from the next frame)
		ReleaseLook();
		ownLook = own;
		RemoveBody();
		// Your own look: what he holds goes back on the Citizen's hands, whose hold bones the pose turns as Snake's hands
		if ( ownLook ) PutHeldBack();

		body = new GameObject( GameObject, true, "MGSV body" );
		body.Flags = body.Flags | GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		body.NetworkMode = NetworkMode.Never;
		body.LocalTransform = global::Transform.Zero;
		facingYaw = controller.EyeAngles.yaw;
		body.WorldRotation = Rotation.FromYaw( facingYaw );

		renderer = body.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		// Your own look: hidden from the start, no bone objects (the Citizen's carry what he holds) and no hitboxes (the
		// Citizen's are his)
		renderer.CreateBoneObjects = !ownLook;
		if ( ownLook ) MgsvRetarget.Hide( renderer, OwnLookHideByTag );

		// The mount's models carry the game's hit areas; reported as hits on the player
		if ( !ownLook )
		{
			var hitboxes = body.AddComponent<ModelHitboxes>();
			hitboxes.Renderer = renderer;
			hitboxes.Target = GameObject;
		}

		sequences = null;
		hasGraph = false;
		// A new graph: the action under way is old to it, held off like one seen on joining
		serialKnown = false;
		// The mount serves Snake's moveset (player.ag) below every person in TPP and GZ, and the soldiers' graph
		// (soldier.ag) below every animated character: the first that loads
		var graph = LoadGraph( from + "/player.ag" );
		playerGraph = graph != null;
		if ( graph == null ) graph = LoadGraph( from + "/soldier.ag" );
		if ( graph == null ) Log.Warning( "MGSV Player: no animation graph for " + from + "; playing its clips by name" );
		graphParts = null;
		legSize = 0f;
		if ( graph != null )
		{
			renderer.Animation.Graph = graph;
			renderer.UseAnimGraph = true;
			hasGraph = true;
		}
		else
		{
			renderer.UseAnimGraph = false;
			Play( "idle" );
		}

		// The Citizen goes (its clothes and hitboxes with it) and the controller drives ours, but doesn't animate it.
		// Your own look: the Citizen stays, the controller's, and isn't animated by it while posed
		KeepCitizen( WantPose() );
		hasLastPosition = false;
	}

	/// <summary>
	/// Your own look built from another Snake than the one chosen (it wouldn't load here when the body was built): the
	/// chosen one tried again, every 5 s for the first minute (a mount still registering), then every 30 s, and the
	/// body rebuilt from it once it loads, so this machine moves him with the graph and tables his owner's has.
	/// </summary>
	void RetryChosen()
	{
		if ( !ownLook || !renderer.IsValid() || string.IsNullOrEmpty( source ) || applied != BodyPath ) return;
		string chosen = SourceOf( applied );
		if ( string.IsNullOrEmpty( chosen ) || string.Equals( source, chosen, StringComparison.OrdinalIgnoreCase ) ) return;
		if ( sinceChosenTried < ( chosenTries < 12 ? 5f : 30f ) ) return;
		sinceChosenTried = 0;
		chosenTries++;
		if ( LoadBody( chosen ) == null ) return;
		Log.Info( "MGSV Player: your own look: " + chosen + " loads here now; moving as it instead of " + source );
		// Built again from the chosen Snake below (Apply)
		applied = null;
	}

	/// <summary>A body's model, or null if it won't load here.</summary>
	static Model LoadBody( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return null;
		var model = Model.Load( path );
		return model == null || model.IsError ? null : model;
	}

	static Sandbox.Animation.Graph LoadGraph( string path )
	{
		try
		{
			var graph = Sandbox.Animation.Graph.Load( path );
			if ( graph != null && !graph.IsError ) return graph;
		}
		catch ( Exception e )
		{
			Log.Info( "MGSV Player: " + path + " didn't load (" + e.Message + ")" );
		}
		return null;
	}

	/// <summary>
	/// Every frame, on every machine: the Citizen is hidden, and the controller drives our body, exactly while our body
	/// is built here. The Citizen object's Enabled and the controller's Renderer and UseAnimatorControls aren't synced,
	/// but are in the JSON of snapshots and refreshes, from whoever sent them (a late joiner gets the host's: a hidden
	/// Citizen and a renderer it doesn't have), so each machine puts back its own rather than keeping what arrived.
	/// Your own look keeps the Citizen shown and the controller's renderer; the controller animates it exactly while it
	/// isn't posed (<paramref name="pose"/>, decided before anything animates it this frame, so a seat or noclip
	/// starting or ending has no frame of neither).
	/// </summary>
	void KeepCitizen( bool pose )
	{
		FindCitizen();
		bool ours = renderer.IsValid();
		bool hidden = ours && !ownLook;
		// Your own look in a vehicle that hides its crew: the Citizen (its clothes and hitboxes with it) goes too
		bool gone = hidden || ( ours && ownLook && riderHidden );
		bool ourAnimation = ours && ( !ownLook || pose );
		if ( !pose ) ReleaseLook();
		if ( citizenObject.IsValid() )
		{
			if ( citizenObject.Enabled == gone ) citizenObject.Enabled = !gone;
		}
		else if ( citizen.IsValid() && citizen.Enabled == gone ) citizen.Enabled = !gone;
		SkinnedModelRenderer wanted = hidden ? renderer : citizen;
		if ( wanted.IsValid() && controller.Renderer != wanted ) controller.Renderer = wanted;
		if ( controller.UseAnimatorControls == ourAnimation ) controller.UseAnimatorControls = !ourAnimation;
		// A snapshot or refresh from a machine that posed it can bring the Citizen's own graph switched off (here the body
		// may not even load): back on while it isn't posed here
		// (and the bone overrides it may have left: after a script reload while seated or noclipping, an earlier copy's;
		// overrides are this machine's own, so clearing none costs nothing)
		if ( !pose && !posing && citizen.IsValid() && !citizen.UseAnimGraph && ( ownLook || IsOwnLook( BodyPath ) ) )
		{
			citizen.ClearPhysicsBones();
			citizen.UseAnimGraph = true;
		}
	}

	/// <summary>The Citizen's body: Sandbox's Player.Body and its renderer (the controller's renderer at first).</summary>
	void FindCitizen()
	{
		if ( citizen.IsValid() ) return;
		var player = GetComponent<Player>();
		citizenObject = null;
		if ( player.IsValid() && player.Body.IsValid() && player.Body != GameObject ) citizenObject = player.Body;
		citizen = citizenObject.IsValid() ? citizenObject.GetComponent<SkinnedModelRenderer>( true ) : null;
		if ( !citizen.IsValid() && controller.Renderer.IsValid() && controller.Renderer.GameObject != body )
		{
			citizen = controller.Renderer;
			if ( !citizenObject.IsValid() && citizen.GameObject != GameObject ) citizenObject = citizen.GameObject;
		}
	}

	/// <summary>Takes the body off and puts the Citizen, the camera, the controller and what he holds back.</summary>
	void TakeOff()
	{
		// This machine may never have run OnUpdate for it (made and removed by one snapshot or refresh): find the
		// Citizen now, before our renderer goes, so it is put back whatever a snapshot left it as
		if ( !controller.IsValid() ) controller = GetComponent<PlayerController>();
		if ( controller.IsValid() ) FindCitizen();
		PutHeldBack();
		// Your own look: the Citizen's overrides cleared and its own graph back on (also when an earlier copy of this
		// script posed it: after a reload this one may not have yet)
		bool wasOwn = ownLook || IsOwnLook( applied ) || IsOwnLook( BodyPath );
		ReleaseLook();
		if ( wasOwn && citizen.IsValid() && !citizen.UseAnimGraph )
		{
			citizen.ClearPhysicsBones();
			citizen.UseAnimGraph = true;
		}
		ownLook = false;

		RemoveBody();
		applied = null;
		source = null;
		if ( !controller.IsValid() ) return;
		// The Citizen back, whatever a snapshot or refresh left it as
		if ( citizenObject.IsValid() ) citizenObject.Enabled = true;
		else if ( citizen.IsValid() ) citizen.Enabled = true;
		if ( citizen.IsValid() ) controller.Renderer = citizen;
		controller.UseAnimatorControls = true;
		if ( hullSaved )
		{
			controller.DuckedHeight = savedDuckedHeight;
			hullSaved = false;
		}
		// The push mode stays, inert (it scores below walk once it isn't pushed): destroying it could leave the
		// controller on a dead mode for a step. A new character picks it up again
		if ( pushMode.IsValid() ) pushMode.Stop();
		pushMode = null;
		diving = false;
		sliding = 0;
		boxHands = 0f;
		rolling = 0;
		crawlTurn = false;
		wasTakenOver = false;
		RestoreSwimLevel();
		if ( ownerSaved && !IsProxy )
		{
			controller.ThirdPerson = savedThirdPerson;
			controller.CameraOffset = savedCameraOffset;
			controller.WalkSpeed = savedWalk;
			controller.RunSpeed = savedRun;
			controller.DuckedSpeed = savedDucked;
			controller.RunByDefault = savedRunByDefault;
			KeepStopSpeed( 0f );
			// The controller's own duck back (it stands him up within 0.1 s unless Duck is held)
			controller.DuckButton = savedDuckButton;
			controller.JumpSpeed = savedJump;
			ownerSaved = false;
			// (held down by the box on a body without the player graph: the controller's own duck lets go)
			boxDuck = false;
		}
		// Up from our crouch or prone, where there is room (Sandbox's duck ducks him again if Duck is held)
		if ( !IsProxy && ownPosture > 0 && controller.IsDucking ) controller.UpdateDucking( false );
		ownPosture = -1;
	}

	/// <summary>What he holds goes back where it was made, on the Citizen's hands.</summary>
	void PutHeldBack()
	{
		foreach ( var pair in heldPlaces )
		{
			var model = pair.Key;
			var place = pair.Value;
			if ( !model.IsValid() ) continue;
			GameObject parent = null;
			if ( citizen.IsValid() && !string.IsNullOrEmpty( place.Bone ) ) parent = citizen.GetBoneObject( place.Bone );
			// No such bone on the Citizen: back on the weapon itself, where the weapon makes it when the bone is missing
			if ( !parent.IsValid() && place.Weapon.IsValid() ) parent = place.Weapon.GameObject;
			if ( parent.IsValid() ) model.SetParent( parent, false );
			else if ( body.IsValid() && body.IsDescendant( model ) ) model.SetParent( GameObject, false );
			model.LocalTransform = place.Local;
		}
		heldPlaces.Clear();
	}

	/// <summary>
	/// Whether a choice is built from the body without a head: it is one with your own head on it, the mount has that
	/// model, and this player's avatar has a head that can be shown alone.
	/// </summary>
	bool TakesHead( string path )
	{
		return IsOwnHead( path ) && MgsvCitizenCopy.CanGive( citizen ) && MgsvHeadSwitch.Has( SourceOf( path ) );
	}

	/// <summary>
	/// Every frame, on every machine: your own head on the body when the choice is one (made from the hidden Citizen, and
	/// again when its clothes change), with a spare of it kept for the corpse.
	/// </summary>
	void KeepHead()
	{
		if ( !renderer.IsValid() || !IsOwnHead( applied ) )
		{
			DropHead();
			return;
		}
		// An avatar that has changed for one whose head can't be had alone, or back (it dresses a moment after it spawns):
		// the body is built again, with its own head or without (Apply, next frame)
		if ( sinceFitted > 0.5f )
		{
			sinceFitted = 0;
			if ( citizen.IsValid() && TakesHead( applied ) != headless )
			{
				applied = null;
				return;
			}
		}
		if ( !headless ) return;
		if ( head == null ) head = new MgsvOwnHead();
		head.Scale = OwnHeadScale;
		head.Offset = OwnHeadOffset;
		head.NeckBends = OwnHeadNeckBends;
		if ( !head.Keep( renderer, citizen ) ) return;
		// (the spare may have gone on another's corpse, where whose it was couldn't be told)
		if ( head.Made == headKept && ( spareHead == null || !spareHead.Gone ) ) return;
		headKept = head.Made;
		spareHead = MgsvHeadKeeper.Keep( GameObject, head, renderer );
	}

	/// <summary>Your own head goes (the corpse's spare stays with its keeper, for if this is him dying).</summary>
	void DropHead()
	{
		if ( head != null ) head.Drop();
		head = null;
		headKept = -1;
		spareHead = null;
	}

	void RemoveBody()
	{
		PlaceLate( false );
		DropHead();
		if ( body.IsValid() )
		{
			// A cardboard box the mount has just made on it stays with him (MgsvItems stands it at his feet)
			foreach ( var weapon in GetComponentsInChildren<BaseCombatWeapon>( true ) )
				if ( MgsvItemFacts.Of( weapon ).What == MgsvItemFacts.Box && weapon.WorldModel.IsValid() && body.IsDescendant( weapon.WorldModel ) )
					weapon.WorldModel.SetParent( GameObject, true );
			// What he holds is on our hands: lift it off before the body goes, so it isn't destroyed with it
			foreach ( var model in heldPlaces.Keys )
				if ( model.IsValid() && body.IsDescendant( model ) ) model.SetParent( GameObject, true );
			body.Destroy();
		}
		body = null;
		renderer = null;
		// A body an earlier copy of this script made (a reload forgets which it was) goes too
		foreach ( var child in GameObject.Children )
			if ( child.IsValid() && child.Name == "MGSV body" ) stale.Add( child );
		foreach ( var child in stale )
		{
			// What he holds may be on its hands, and after a reload heldPlaces doesn't know it: noted where it was made
			// (read back from the grip it has there) and lifted off. HoldThings puts it on the new body's hand, and for your
			// own look (or taking the body off) it goes back on the Citizen's
			foreach ( var weapon in GetComponentsInChildren<BaseCombatWeapon>( true ) )
			{
				var model = weapon.WorldModel;
				if ( !model.IsValid() || !child.IsDescendant( model ) ) continue;
				if ( !heldPlaces.ContainsKey( model ) )
				{
					var place = PlaceOnHand( weapon, model );
					if ( place != null ) heldPlaces[model] = place;
				}
				model.SetParent( GameObject, true );
			}
			child.Destroy();
		}
		stale.Clear();
	}

	readonly List<GameObject> stale = new List<GameObject>();

	/// <summary>
	/// Where a held model on one of a body's hand bones was made, read back from the grip we put under it there (as
	/// HoldThings does); null if it isn't on a hand.
	/// </summary>
	MgsvHeldPlace PlaceOnHand( BaseCombatWeapon weapon, GameObject model )
	{
		var hand = model.Parent;
		if ( !hand.IsValid() ) return null;
		bool left = hand.Name == LeftHand;
		if ( !left && hand.Name != RightHand ) return null;
		var place = new MgsvHeldPlace();
		place.Weapon = weapon;
		place.Bone = left ? "hold_l" : weapon.HoldBone;
		// (this script has forgotten his graph, but the old body still has it)
		var on = hand.GetComponentInParent<SkinnedModelRenderer>( true );
		var plays = PlayedIn( on.IsValid() ? PartsOf( on ) : null, MgsvHold.Of( weapon ) );
		place.Local = ( left ? LeftGrip : GripOf( weapon, plays ) ).ToLocal( model.LocalTransform );
		return place;
	}

	// ---- Your own look ----

	/// <summary>
	/// Whether the Citizen takes the hidden body's pose this frame: your own look, the body built, a Citizen of its own
	/// apart from the player's object, not seated or noclipping (Snake's body has no seated moves: the Citizen plays
	/// Sandbox's), and the two skeletons matched with the body animating.
	/// </summary>
	bool WantPose()
	{
		if ( !ownLook || !renderer.IsValid() || Carrying || builtNow ) return false;
		FindCitizen();
		// A Citizen on the player's own object can't be turned apart from it
		if ( !citizen.IsValid() || citizen.GameObject == GameObject || citizen.GameObject == body ) return false;
		if ( retarget == null ) retarget = new MgsvRetarget();
		retarget.HideByTag = OwnLookHideByTag;
		if ( !retarget.CanFollow( renderer, citizen ) ) return false;
		// A body that stopped animating hidden is watched for coming back (and re-tested when the way it is hidden changes)
		if ( retarget.Stalled ) retarget.Recheck( renderer, graphWalking );
		return !retarget.Stalled;
	}

	/// <summary>
	/// Every frame, on every machine, for your own look: the body stays hidden; posed, the Citizen stands at his feet
	/// turned the way the body is, and takes its pose. Others far off or behind this machine's camera are posed every
	/// third frame (their bones keep the last pose meanwhile; they still turn every frame), and every player every
	/// second frame on a dedicated host (where the pose only places the hitboxes).
	/// </summary>
	void PoseCitizen( bool pose )
	{
		MgsvRetarget.Hide( renderer, OwnLookHideByTag );
		if ( !pose ) return;
		var place = citizen.GameObject;
		// Where the controller would put it, which it doesn't while we pose it
		if ( place.LocalPosition != Vector3.Zero ) place.LocalPosition = Vector3.Zero;
		place.WorldRotation = body.WorldRotation;
		lookFrame++;
		if ( posing && SkipPose() ) return;

		retarget.HelpersByEngine = OwnLookHelpersByEngine;
		retarget.SkipCarried = OwnLookSkipCarried;
		retarget.WorldSpace = OwnLookWorldSpace;
		retarget.Timed = OwnLookTiming;
		var gun = HeldGun();
		retarget.RightGrip = gun != null ? GripOf( gun, Played( gun ) ) : RightGrip;
		retarget.LeftGrip = LeftGrip;
		// Using a gun where the aim sheet doesn't point it (lying down): the right hold bone turns to the aim, about
		// itself, as HoldThings turns a gun on an MGSV body's hand
		bool onLeft = gun != null && !string.IsNullOrEmpty( gun.HoldBone ) && gun.HoldBone.Equals( "hold_l", StringComparison.OrdinalIgnoreCase );
		retarget.AimRight = Aiming && gun != null && !onLeft && MgsvHold.Of( gun ).Pointed && aimWeight < 0.5f;
		if ( retarget.AimRight ) retarget.AimRotation = body.WorldRotation.Inverse * Rotation.From( controller.EyeAngles.WithRoll( 0f ) );

		if ( citizen.UseAnimGraph ) citizen.UseAnimGraph = false;
		posing = true;
		// It can't fail here (WantPose checked what it needs), but if it does the Citizen animates itself again
		if ( !retarget.Drive( renderer, citizen, graphWalking ) ) ReleaseLook();
	}

	/// <summary>
	/// Whether to keep last frame's pose this frame (others out of sight or far, or a host nobody plays on). Scripts
	/// can't ask whether this is a dedicated host: one with no camera, or a host with no player of its own, is taken
	/// for one (a listen host while dead too, for those few seconds).
	/// </summary>
	bool SkipPose()
	{
		var camera = Scene.Camera;
		if ( camera == null ) return lookFrame % 2 != 0;
		if ( Networking.IsHost && Networking.IsActive && !Player.FindLocalPlayer().IsValid() ) return lookFrame % 2 != 0;
		if ( !IsProxy ) return false;
		var to = WorldPosition - camera.WorldPosition;
		bool far = to.Length > 1500f;
		bool behind = Vector3.Dot( camera.WorldRotation.Forward, to ) < 0f;
		return ( far || behind ) && lookFrame % 3 != 0;
	}

	/// <summary>The Citizen animates itself again (if we posed it), at his feet, facing as it was: the controller turns it from there.</summary>
	void ReleaseLook()
	{
		if ( posing && retarget != null && citizen.IsValid() )
		{
			retarget.Release( citizen );
			citizen.GameObject.LocalPosition = Vector3.Zero;
		}
		posing = false;
	}

	/// <summary>Your own look: the hidden body's graph plays this much faster moving, so the Citizen's shorter steps keep up with the ground.</summary>
	float OwnPace()
	{
		if ( !ownLook || retarget == null || retarget.LegScale < 0.1f ) return 1f;
		return 1f / retarget.LegScale;
	}

	/// <summary>The owner's controller: MGSV's pace and the camera over the shoulder, saved to put back later.</summary>
	void UpdateOwner()
	{
		if ( !ownerSaved )
		{
			// After a script reload these fields are new and the controller still has our values (our shoulder camera
			// marks them, kept in first person too): put back Sandbox's prefab's then
			var offset = controller.CameraOffset;
			bool ours = offset.x == ShoulderCamera.x && offset.y == ShoulderCamera.y;
			savedThirdPerson = ours ? false : controller.ThirdPerson;
			savedCameraOffset = ours ? SandboxCamera : offset;
			savedWalk = ours ? SandboxWalk : controller.WalkSpeed;
			savedRun = ours ? SandboxRun : controller.RunSpeed;
			savedDucked = ours ? SandboxDucked : controller.DuckedSpeed;
			savedRunByDefault = ours ? false : controller.RunByDefault;
			savedDuckButton = string.IsNullOrWhiteSpace( controller.DuckButton ) ? "duck" : controller.DuckButton;
			savedJump = controller.JumpSpeed > 0f ? controller.JumpSpeed : 300f;
			ownerSaved = true;

			controller.ThirdPerson = true;
			controller.CameraOffset = ShoulderCamera;
			controller.WalkSpeed = RunSpeed;
			controller.RunSpeed = DashSpeed;
			controller.DuckedSpeed = CrouchSpeed;
			controller.RunByDefault = false;
		}
		// The view key still switches first and third person: keep the shoulder camera for third, raised as he lies
		// down (the eye drops with the hull)
		var shoulder = ShoulderCamera + Vector3.Up * MathF.Max( 0f, CrouchHeight - controller.CurrentHeight ) * 1.25f;
		if ( controller.ThirdPerson && controller.CameraOffset != shoulder ) controller.CameraOffset = shoulder;
		OwnerFlags();

		// What he has on is decided before his stance and moves: a box and the move that puts it on him (or takes it off) are
		// then of one frame, and go to the others together. (Without a stance yet it is decided after, by the items' own update)
		if ( !items.IsValid() ) items = GetComponent<MgsvItems>();
		if ( items.IsValid() && items.Enabled && ( !playerGraph || ownPosture >= 0 ) ) items.DecideNow();

		if ( playerGraph && CloseCombat() ) Posture = ownPosture;
		else if ( playerGraph ) Stances();
		else
		{
			if ( ownPosture != -1 ) LeaveStances();
			BoxWithoutStances();
		}
		wasCarried = Carrying;
		Posture = ownPosture;
		Action = ownAction;
		ActionSerial = ownSerial;

		// The NPCs' view of him (the host put the profile on; it is synced from us): Auto, Stand, Crouch or Prone as
		// 0 to 3. Seated or noclipping he is up (a seat holds him), whatever the controller's duck still says
		int stance = 0;
		if ( ownPosture == 0 || Carrying ) stance = 1;
		else if ( ownPosture == 1 ) stance = 2;
		else if ( ownPosture == 2 ) stance = 3;
		if ( MgsvMountTypes.Reachable( StealthProfile ) )
		{
			try
			{
				WriteStance( stance );
			}
			catch ( Exception e )
			{
				MgsvMountTypes.Failed( StealthProfile, e );
			}
		}
	}

	/// <summary>
	/// The owner, with a body here or not: what the others' bodies need of him (whose eyes, using what he holds,
	/// seated or noclipping), which only his machine knows.
	/// </summary>
	void OwnerFlags()
	{
		FirstPerson = !controller.ThirdPerson;

		// Firing turns him to his aim for a moment (there are no aiming clips yet to hold a gun up with)
		var inventory = GetComponent<PlayerInventory>();
		// (one of the game's items isn't aimed: a click uses it)
		bool holding = inventory.IsValid() && inventory.ActiveWeapon.IsValid() && !IsItem( inventory.ActiveWeapon );
		var kind = holding && !IsSwung( inventory.ActiveWeapon ) ? MgsvHold.Of( inventory.ActiveWeapon ) : null;
		bool thrown = kind != null && kind.Thrown;
		// (a throw is over as the button is let go: the arm comes down with it)
		float window = thrown ? 0.4f : 1.5f;
		// (the mount's support weapons throw on the first button; the second sets off what is already out there)
		bool second = !thrown || MgsvWeaponFacts.Of( inventory.ActiveWeapon.GameObject ).Category != MgsvWeaponFacts.Support;
		if ( holding && ( Input.Down( "attack1" ) || ( second && Input.Down( "attack2" ) ) ) )
		{
			fired = true;
			sinceFired = 0;
			aimFor = window;
		}
		// The shorter of what he fired and what he holds now: a gun drawn after a throw doesn't lengthen it, nor does a
		// grenade drawn after a shot stay wound up. Once over it is over, until the next press
		Aiming = holding && fired && sinceFired < MathF.Min( aimFor, window );
		if ( !Aiming ) fired = false;

		var player = GetComponent<Player>();
		Carrying = player.IsValid() && ( player.IsSeated || player.IsNoclipping );
	}

	/// <summary>Seated in something, or noclipping: not walking, whatever the position does.</summary>
	bool Carried()
	{
		return Carrying;
	}

	/// <summary>What he holds out, if it is a gun or a tool rather than something swung (melee, fists) or one of the game's items.</summary>
	BaseCombatWeapon HeldGun()
	{
		var inventory = GetComponent<PlayerInventory>();
		if ( !inventory.IsValid() ) return null;
		var weapon = inventory.ActiveWeapon;
		if ( !weapon.IsValid() || IsSwung( weapon ) || IsItem( weapon ) ) return null;
		return weapon;
	}

	/// <summary>One of the game's items (a box, a drug, the cigar), which are weapons only to Sandbox's inventory.</summary>
	static bool IsItem( BaseCombatWeapon weapon )
	{
		return MgsvItemFacts.Of( weapon ).What != MgsvItemFacts.NoItem;
	}

	static bool IsSwung( BaseCombatWeapon weapon )
	{
		string hold = weapon.HoldType;
		if ( string.IsNullOrEmpty( hold ) ) return false;
		return hold == "melee" || hold == "fists" || hold == "swing" || hold == "spear";
	}

	/// <summary>
	/// Holding a gun in a body that has the soldiers' ready stance and aim sheet (Mother Base's staff): he holds it up
	/// in the ready stance and aims it where the player looks, as the mount's soldiers do. Snake's outfits have no
	/// such clips yet. That stance is a rifle's, so not with a grenade, a shield or the camera.
	/// </summary>
	bool ReadyWithGun()
	{
		return hasGraph && !playerGraph && HasSequence( "aim_idle" ) && HoldsReady();
	}

	/// <summary>How fast he moves (the same on every machine), and which way he faces.</summary>
	void Move()
	{
		// Measured in what carries him (a seat, a lift), so riding along isn't walking
		var parent = GameObject.Parent;
		bool inParent = parent.IsValid() && parent != Scene;
		var local = inParent ? parent.WorldTransform.PointToLocal( WorldPosition ) : WorldPosition;
		float delta = Time.Delta;
		bool carried = Carried();
		if ( carried ) velocity = Vector3.Zero;
		else if ( hasLastPosition && parent == lastParent && delta > 0f )
		{
			var step = ( local - lastLocalPosition ) / delta;
			if ( inParent ) step = parent.WorldRotation * step;
			// A teleport or respawn isn't movement
			if ( step.Length > 2000f ) step = Vector3.Zero;
			velocity = Vector3.Lerp( velocity, step, MathF.Min( 1f, delta * 12f ) );
		}
		lastLocalPosition = local;
		lastParent = parent;
		hasLastPosition = true;

		// Facing: through his own eyes, or using what he holds, where he looks; otherwise the way he moves, as in the game
		var flat = velocity.WithZ( 0f );
		float target = facingYaw;
		bool ready = ReadyWithGun();
		// Aiming lying still he doesn't turn: the prone aim sheet rolls him onto his side or back to point the gun (what
		// isn't pointed has no such sheet: he turns to throw)
		bool proneAim = Aiming && !FirstPerson && Posture == 2 && flat.Length <= 10f && playerGraph && HoldsReady() && MgsvHold.Of( HeldGun() ).Pointed;
		if ( proneAim ) target = facingYaw;
		else if ( FirstPerson || Aiming || ready ) target = controller.EyeAngles.yaw;
		else if ( crawlTurn ) target = crawlYaw;
		// Not just after a roll, while what is left of its sideways slide would turn him (the owner's: others take Facing)
		else if ( flat.Length > 20f && ( IsProxy || sinceRolled > 0.35f ) ) target = Rotation.LookAt( flat.Normal ).Yaw();
		float turnRate = 360f;
		if ( FirstPerson ) turnRate = 2000f;
		else if ( Aiming ) turnRate = 900f;
		else if ( ready ) turnRate = 540f;
		else if ( flat.Length > 150f ) turnRate = 540f;
		// Lying down he turns slowly (crawling, on the spot to where he is pushed); diving or rolling over he keeps his line
		if ( Posture == 2 ) turnRate = MathF.Min( turnRate, 180f );
		if ( crawlTurn ) turnRate = CrawlTurnRate;
		if ( ( diving || sliding != 0 ) && diveDirection.Length > 0.5f )
		{
			target = Rotation.LookAt( diveDirection ).Yaw();
			turnRate = 2000f;
		}
		// The skid to a stop too: it carries him on along his line (in first person too, wherever he looks), and the
		// stop's clip slides ahead (the owner's: others take Facing)
		if ( !IsProxy && skidding && skidDirection.Length > 0.5f )
		{
			target = Rotation.LookAt( skidDirection ).Yaw();
			turnRate = 2000f;
		}
		if ( rolling != 0 ) target = facingYaw;
		// In close combat he faces as the move has him (the mount says)
		if ( !IsProxy && inCombat )
		{
			target = combatYaw;
			turnRate = 1000000f;
		}
		float difference = Angles.NormalizeAngle( target - facingYaw );
		// Others take the owner's facing (a lying body is long: its hitboxes must lie the same way everywhere)
		if ( IsProxy ) facingYaw += Angles.NormalizeAngle( Facing - facingYaw ) * MathF.Min( 1f, delta * 20f );
		else facingYaw += Math.Clamp( difference, -turnRate * delta, turnRate * delta );
		if ( carried && inParent ) facingYaw = parent.WorldRotation.Yaw();
		// Sitting on a chair that isn't the game's his hips come down on it, and up off it, as the graph's fade moves them
		if ( seatPlays && !chairPlays ) seatEased = 0f;
		else if ( builtNow ) seatEased = seatPlays ? 1f : 0f;
		else seatEased = Math.Clamp( seatEased + ( seatPlays ? delta : -delta ) / SitTime, 0f, 1f );
		// The frame after he drove too: the vehicle lets go of him (his body back at his feet) only in its own update,
		// which may come after this one
		bool drives = seatPlays && seatDrives;
		PlaceLate( drives || drove );
		drove = drives;
		PlaceBody();
		if ( seatPlays ) facingYaw = body.WorldRotation.Yaw();
	}

	/// <summary>His body in the seat, or at his feet (still coming off a chair, by what is left of our shift).</summary>
	void PlaceBody()
	{
		if ( seatPlays )
		{
			PlaceInSeat();
			return;
		}
		body.WorldRotation = Rotation.FromYaw( facingYaw );
		body.LocalPosition = Vector3.Zero;
		if ( seatEased > 0f ) body.WorldPosition = WorldPosition + body.WorldRotation * ShiftNow();
	}

	// ---- Seats: the mount's ways of sitting in its vehicles, and in any other chair ----

	const string VehicleSeats = "vehicle seats";
	// How long the graph takes to sit him down or get him up (s)
	const float SitTime = 0.35f;

	/// <summary>
	/// Every frame, on every machine: the chair he sits in, if any, and from the mount how he sits in it (its seat for
	/// the game's vehicles, null on other chairs), the gait of what he rides, and whether he is hidden in it (tanks,
	/// APCs, the Krokodil, the Battle Gear). Any other chair (Sandbox's, another addon's) has a seat of our choosing
	/// (<see cref="SitInChair"/>). The seat plays when this body's graph has it. He aims only from a chair that allows
	/// weapons, and not at the wheel, the controls, a mounted gun or the walker's seat.
	/// </summary>
	void ReadSeat()
	{
		seatChair = null;
		seatPose = null;
		seatGait = null;
		riderHidden = false;
		seatAims = false;
		seatPlays = false;
		chairPlays = false;
		seatDrives = false;
		var parent = GameObject.Parent;
		if ( !parent.IsValid() || parent == Scene ) return;
		var chair = GetComponentInParent<BaseChair>( false );
		if ( !chair.IsValid() ) return;
		seatChair = chair;
		if ( MgsvMountTypes.Reachable( VehicleSeats ) )
		{
			try
			{
				ReadMountSeat( chair );
			}
			catch ( Exception e )
			{
				MgsvMountTypes.Failed( VehicleSeats, e );
			}
		}
		if ( string.IsNullOrEmpty( seatPose ) ) seatPose = null;
		seatPlays = seatPose != null && !riderHidden && playerGraph && GraphTakes( "seat", seatPose );
		seatAims = chair.AllowWeapons && !riderHidden && seatPose != "sit_drive" && seatPose != "sit_heli"
			&& seatPose != "sit_walker" && seatPose != "sit_gun";
		// Your own look's Citizen is seated by Sandbox
		if ( seatPose == null && !riderHidden && playerGraph && !ownLook ) SitInChair( chair );
	}

	/// <summary>
	/// How he sits in a chair that isn't one of the game's vehicles, from the chair itself (the same on every machine): as a
	/// passenger, his hands in his lap and his shins ahead of the seat, or at the wheel of a Sandbox vehicle; as on a mounted
	/// gun, his hands before him, on a graph with nothing nearer (Ground Zeroes'). Each of those loops has his hips somewhere
	/// else from his origin, and higher the longer his legs, so his origin goes where that puts them on the seat. Measured
	/// offline (inches): Sandbox's chairs have their seat 11 to 13.5 above the seat's object once their SitHeight is taken
	/// off, and his underside is 5.2 below his hip joints. On a floor pose, which the game has nothing like, he squats low
	/// with his boots on that floor (the back seat's loop: its shins fold back, which would go through a chair).
	/// </summary>
	void SitInChair( BaseChair chair )
	{
		int pose = (int)chair.SitPose;
		// (0 is standing)
		if ( pose <= 0 ) return;
		if ( chair != vehicleOf )
		{
			vehicleOf = chair;
			seatVehicle = chair.GetComponentInParent<FourWheelVehicle>( true );
		}
		seatDrives = seatVehicle.IsValid() && seatVehicle.Seat == chair;

		// Sitting on the floor (4 and up) Sandbox's human doesn't take the chair's height
		bool floor = pose >= 4;
		float size = LegSize();
		// Where the loop has his hips from his origin, and where on the seat they go: a big body's further ahead, as its
		// back is deeper (not at the wheel, where its boots would go through the front)
		float hipAhead = -0.55f * size, hipUp = 36.8f * size - 26.3f;
		float deeper = MathF.Max( 0f, size - 1f ) * 15f;
		float hipsTo = -1.5f + deeper;
		string sits = "sit_ride";
		if ( floor )
		{
			sits = "sit_rear_l";
			hipAhead = 2.8f * size;
			hipUp = 41.6f * size - 33.8f;
			hipsTo = -5f;
		}
		if ( seatDrives && GraphTakes( "seat", "sit_truck" ) )
		{
			sits = "sit_truck";
			hipAhead = 2.3f * size;
			hipUp = 68.5f * size - 58.8f;
			hipsTo = floor ? -5f : -3.5f;
		}
		else if ( !GraphTakes( "seat", sits ) )
		{
			sits = "sit_gun";
			hipAhead = 3.5f * size;
			hipUp = 17.7f * size - 7.3f;
			hipsTo = floor ? -5f : -3.5f + deeper;
			if ( !GraphTakes( "seat", sits ) )
			{
				seatDrives = false;
				return;
			}
		}
		float hipsAt = floor ? 15.5f * size - 2f : 12.8f + 5.2f * size + chair.SitHeight * 12f;
		seatPose = sits;
		seatShift = new Vector3( hipsTo - hipAhead, 0f, hipsAt - hipUp );
		seatPlays = true;
		chairPlays = true;
		seatAims = chair.AllowWeapons && !seatDrives;
	}

	/// <summary>How long his legs are, hip to ankle, against Snake's (measured once a body; 1 where it can't be).</summary>
	float LegSize()
	{
		if ( legSize > 0f ) return legSize;
		legSize = 1f;
		var model = renderer.Model;
		int hip = MgsvCitizenCopy.BoneOf( model, "SKL_030_LTHIGH" );
		int knee = MgsvCitizenCopy.BoneOf( model, "SKL_031_LLEG" );
		int ankle = MgsvCitizenCopy.BoneOf( model, LeftFoot );
		if ( hip < 0 || knee < 0 || ankle < 0 ) return legSize;
		var at = model.GetBoneTransform( knee ).Position;
		float legs = ( model.GetBoneTransform( hip ).Position - at ).Length + ( model.GetBoneTransform( ankle ).Position - at ).Length;
		if ( legs > 1f ) legSize = Math.Clamp( legs / 34.226f, 0.5f, 2f );
		return legSize;
	}

	/// <summary>How far his origin is from the seat now (none in the game's vehicles), in the seat's frame.</summary>
	Vector3 ShiftNow()
	{
		return seatShift * ( 0.5f - 0.5f * MathF.Cos( seatEased * MathF.PI ) );
	}

	/// <summary>
	/// Sitting, his root is the chair's seat, turned (pitched and rolled too) with it: the mount places its loops so for the
	/// game's vehicles. On any other chair it is moved off it by our shift (with a resized chair's size, which he has too).
	/// </summary>
	void PlaceInSeat()
	{
		var seat = seatChair.SeatPosition.IsValid() ? seatChair.SeatPosition.WorldTransform : seatChair.WorldTransform;
		body.WorldPosition = seatEased > 0f ? seat.PointToWorld( ShiftNow() ) : seat.Position;
		body.WorldRotation = seat.Rotation;
	}

	/// <summary>
	/// A Sandbox vehicle leans its driver's body over the wheel about the pelvis bone, which ours hasn't: it would put him back
	/// on the bare seat, tipped ahead. It does that just before the bones are animated (at -1000), so while he drives one,
	/// and the frame after, he is placed again right after it.
	/// </summary>
	void PlaceLate( bool on )
	{
		if ( on == ( latePlace != null ) ) return;
		if ( on )
		{
			latePlace = Scene.AddHook( GameObjectSystem.Stage.UpdateBones, -999, () => PlaceAgain(), "MgsvCharacter", "Seats an MGSV body at a Sandbox vehicle's wheel" );
			return;
		}
		latePlace.Dispose();
		latePlace = null;
	}

	void PlaceAgain()
	{
		if ( body.IsValid() && ( !seatPlays || seatChair.IsValid() ) ) PlaceBody();
	}

	/// <summary>Where he looks, in the world (in a seat the controller's eye angles are the chair's, from its forward).</summary>
	Rotation LookRotation()
	{
		var look = Rotation.From( controller.EyeAngles.WithRoll( 0f ) );
		return seatChair.IsValid() ? seatChair.WorldRotation * look : look;
	}

	/// <summary>Where he looks from his body: pitch (down positive), and yaw off his facing (left positive), in degrees.</summary>
	Angles LookFromBody()
	{
		var eyes = controller.EyeAngles;
		if ( !seatChair.IsValid() || !body.IsValid() ) return new Angles( eyes.pitch, Angles.NormalizeAngle( eyes.yaw - facingYaw ), 0f );
		var from = ( body.WorldRotation.Inverse * LookRotation() ).Angles();
		return new Angles( from.pitch, Angles.NormalizeAngle( from.yaw ), 0f );
	}

	/// <summary>The mount's way of sitting in this chair, the gait under it, and whether its rider is hidden.</summary>
	void ReadMountSeat( BaseChair chair )
	{
		seatPose = FoxEngine.Npc.MgsvVehicle.PlayerSeat( chair );
		seatGait = FoxEngine.Npc.MgsvVehicle.SeatGait( chair );
		riderHidden = FoxEngine.Npc.MgsvVehicle.RiderHidden( chair );
	}

	/// <summary>
	/// Our body unseen inside a vehicle that hides its crew, and its hitboxes off (nothing to hit through the hull, as
	/// the mount's own crews); seen elsewhere. Your own look's body is always hidden: its Citizen goes instead (KeepCitizen).
	/// </summary>
	void ShowRider()
	{
		if ( ownLook || !renderer.IsValid() ) return;
		var model = renderer.SceneModel;
		bool unseen = riderHidden || TooTallForBox();
		if ( model.IsValid() && model.RenderingEnabled == unseen ) model.RenderingEnabled = !unseen;
		var hitboxes = body.GetComponent<ModelHitboxes>( true );
		if ( hitboxes.IsValid() && hitboxes.Enabled == riderHidden ) hitboxes.Enabled = !riderHidden;
		if ( head != null ) head.Show( !unseen );
	}

	/// <summary>
	/// The NVG's goggles on whatever head he has here (MgsvItems, before each frame is drawn): the body's, the copy of
	/// yours on it, or your avatar's in your own look.
	/// </summary>
	public void WearGoggles( MgsvGoggles goggles, bool on )
	{
		if ( !on || !renderer.IsValid() || riderHidden || ( ownLook && !citizen.IsValid() ) )
		{
			goggles.Off();
			return;
		}
		bool inside = !IsProxy && FirstPerson;
		if ( ownLook ) goggles.OnAvatar( GameObject, citizen, inside );
		else if ( OwnHeadOn ) goggles.OnCopy( GameObject, renderer, head.Human, head.JointOffset, head.Size, inside );
		else goggles.OnBody( GameObject, renderer, inside );
	}

	/// <summary>Drives the graph (or picks the clip) from his pace, stance and where he looks.</summary>
	void Animate()
	{
		var flat = velocity.WithZ( 0f );
		float speed = flat.Length;
		bool moving = speed > 10f;
		bool crouched = controller.IsDucking;
		if ( hasGraph && playerGraph )
		{
			AnimatePlayer( flat, speed, moving );
			return;
		}
		// Without a crouched walk the graph would stand him up to move: he keeps low and glides instead (his feet still)
		if ( crouched && !HasSequence( "crouch_walk" ) ) moving = false;
		graphWalking = moving;
		// Past the run's own pace (the dash), play it faster rather than slide (and your own look's shorter steps faster still)
		renderer.PlaybackRate = ( moving && speed > GraphRunSpeed + 10f ? speed / GraphRunSpeed : 1f ) * ( moving ? OwnPace() : 1f );

		if ( hasGraph )
		{
			var p = renderer.Animation.Parameters;
			var local = body.WorldRotation.Inverse * flat;
			p.Set( "speed", moving ? speed : 0f );
			p.Set( "moving", moving );
			p.Set( "move_x", local.x );
			p.Set( "move_y", local.y );
			bool ready = ReadyWithGun();
			p.Set( "stance", crouched ? "crouch" : ready ? "alert" : "relaxed" );

			// His head follows where the player looks, within what a neck does (as the mount's soldiers: yaw left
			// positive; the graph's look-at takes pitch up positive, the eyes' pitch is down positive)
			var eyes = LookFromBody();
			float yaw = eyes.yaw;

			// Ready with a gun: the aim sheet points it where the player looks, in the soldiers' limits
			float aimTurn = MathF.Min( 1f, Time.Delta * 8f );
			bool aiming = ready && !crouched && MathF.Abs( yaw ) < 100f;
			aimWeight = MathX.Lerp( aimWeight, aiming ? 1f : 0f, aimTurn );
			if ( aiming )
			{
				aimYaw = MathX.Lerp( aimYaw, Math.Clamp( yaw, -60f, 60f ), aimTurn );
				aimPitch = MathX.Lerp( aimPitch, Math.Clamp( -eyes.pitch, -60f, 50f ), aimTurn );
			}
			p.Set( "aim", aimWeight );
			p.Set( "aim_yaw", aimYaw );
			p.Set( "aim_pitch", aimPitch );

			bool lookable = !FirstPerson && MathF.Abs( yaw ) < 110f;
			float turn = MathF.Min( 1f, Time.Delta * 6f );
			lookWeight = MathX.Lerp( lookWeight, lookable ? 1f : 0f, turn );
			if ( lookable )
			{
				lookYaw = MathX.Lerp( lookYaw, Math.Clamp( yaw, -70f, 70f ), turn );
				lookPitch = MathX.Lerp( lookPitch, Math.Clamp( -eyes.pitch, -40f, 35f ), turn );
			}
			p.Set( "look", lookWeight );
			p.Set( "look_yaw", lookYaw );
			p.Set( "look_pitch", lookPitch );
			return;
		}

		if ( crouched && !moving ) Play( "crouch_idle" );
		else if ( !moving ) Play( "idle" );
		else if ( speed < ( GraphWalkSpeed + GraphRunSpeed ) * 0.5f ) Play( "walk" );
		else Play( "run" );
	}

	/// <summary>The player graph, from what every machine knows: his pace, the owner's stance and action, the gun.</summary>
	void AnimatePlayer( Vector3 flat, float speed, bool moving )
	{
		var p = renderer.Animation.Parameters;
		var local = body.WorldRotation.Inverse * flat;
		p.Set( "speed", moving ? speed : 0f );
		p.Set( "moving", moving );
		p.Set( "move_x", local.x );
		p.Set( "move_y", local.y );
		int posture = Posture;
		if ( posture < 0 ) posture = controller.IsDucking ? 1 : 0;
		p.Set( "stance", posture == 2 ? "prone" : posture == 1 ? "crouch" : "stand" );
		// Seated, the seat's loop plays over the stance (a graph from before the mount's seats has no such
		// parameter); a gait its graph doesn't have leaves the seat's rest loop
		bool seated = seatChair.IsValid();
		if ( GraphTakes( "seat", "none" ) ) p.Set( "seat", seatPlays ? seatPose : "none" );
		if ( GraphTakes( "seat_gait", "idle" ) )
			p.Set( "seat_gait", seatPlays && !string.IsNullOrEmpty( seatGait ) && GraphTakes( "seat_gait", seatGait ) ? seatGait : "idle" );
		// In a cardboard box or smoking, the item's set plays over the stance as a seat does (a graph from before the
		// mount's items has no such parameter). Whether it has the box's is asked here first, before what he has is set
		BoxPoses();
		if ( GraphTakes( "item", "none" ) )
		{
			string item = "none";
			if ( InBox() ) item = "box";
			else if ( items.IsValid() && items.Smoking ) item = "cigar";
			bool taken = GraphTakes( "item", item );
			p.Set( "item", taken ? item : "none" );
			if ( item == "cigar" ) cigarPlays = taken;
		}
		else cigarPlays = false;

		string act = string.IsNullOrEmpty( Action ) ? "none" : Action;
		bool dashing = posture == 0 && speed > DashingSpeed;
		var held = HeldGun();
		var hold = held != null ? MgsvHold.Of( held ) : null;
		var plays = held != null ? Played( held ) : null;
		bool armed = HoldsReady() && !dashing && !IsDiveAction( act ) && !IsBoxAction( act ) && !IsCombatAction( act );
		p.Set( "armed", armed );

		// The action. A one-shot bumps the serial: the same one again needs "acting" dropped for a frame. One seen on
		// joining (or on first building the body) is old and held off; a loop (fall, rolling) is a state and plays
		bool acting = act != "none";
		if ( !serialKnown )
		{
			serialKnown = true;
			lastSerial = ActionSerial;
			lastAction = act;
			heldOff = !IsLoop( act );
			sinceAction = 0;
		}
		else if ( ActionSerial != lastSerial )
		{
			lastSerial = ActionSerial;
			heldOff = false;
			if ( act == lastAction ) acting = false;
			sinceAction = 0;
			if ( act == "box_dive" )
			{
				MgsvItemSounds.Play( MgsvItemSounds.BoxDive, WorldPosition + Vector3.Up * 20f );
				MgsvItemEffects.Play( Scene, MgsvItemEffects.BoxSlide, WorldPosition + Vector3.Up * 5f );
			}
		}
		else if ( act != lastAction ) sinceAction = 0;
		if ( heldOff && act != lastAction ) heldOff = false;
		if ( heldOff ) acting = false;
		lastAction = act;
		actionPlays = act != "none" && !heldOff;
		p.Set( "action", act );
		p.Set( "acting", acting );
		// Walking only outside an action (some carry him with his feet planted: the stop from a dash)
		graphWalking = moving && !acting;
		// The graph is told his real pace (so the gait is Snake's); your own look's Citizen has shorter legs, so moving
		// (but not in an action, whose own travel is the addon's) the graph plays faster for its steps to keep up
		float rate = moving && !acting ? OwnPace() : 1f;
		// Smoking while time runs fast, he smokes as slowly as ever
		if ( items.IsValid() ) rate *= items.OwnTime();
		if ( renderer.PlaybackRate != rate ) renderer.PlaybackRate = rate;

		var eyes = LookFromBody();
		float yaw = eyes.yaw;
		// Using a gun aims it where he looks, within the sheet's grid (the mount places each row where the gun points).
		// Standing or crouched: the rifle's or the handgun's sheet from the spine up, 90 each side, pitch 75 up and down.
		// Lying still: the prone sheet, a whole-body pose all the way round (on his side at 90, his back at 180), pitch
		// 75 up to 30 down (The Phantom Pain; Ground Zeroes' stops level); crawling, the graph plays the aimed crawl and
		// the gun is turned to the aim in his hands (aim stays 0 for that)
		float aimTurn = MathF.Min( 1f, Time.Delta * 8f );
		bool prone = posture == 2;
		bool aiming = armed && hold.Pointed && Aiming && ( !seated || seatAims ) && ( prone ? !moving : MathF.Abs( yaw ) < 100f );
		// A thrown thing's own clips draw his arm back by "aim", whichever way he faces (he turns to it)
		bool winding = armed && hold.Thrown && plays == hold && Aiming && ( !seated || seatAims ) && !( prone && moving );
		// The shield on a graph without its guard: the pistol's sheet, level and straight ahead, stands it up before him all
		// the while (its ready pose would lay the shield across his knees)
		bool guarding = armed && hold == MgsvHold.Shield && plays != hold && !prone && !seated;
		aimWeight = MathX.Lerp( aimWeight, aiming || winding || guarding ? 1f : 0f, aimTurn );
		if ( guarding )
		{
			aimYaw = MathX.Lerp( aimYaw, 0f, aimTurn );
			aimPitch = MathX.Lerp( aimPitch, 0f, aimTurn );
		}
		if ( aiming )
		{
			float wantYaw = prone ? yaw : Math.Clamp( yaw, -90f, 90f );
			// The short way round (prone the sheet wraps at 180, where both ends are the same pose)
			aimYaw = Angles.NormalizeAngle( aimYaw + Angles.NormalizeAngle( wantYaw - aimYaw ) * aimTurn );
			if ( !prone ) aimYaw = Math.Clamp( aimYaw, -90f, 90f );
			aimPitch = MathX.Lerp( aimPitch, prone ? Math.Clamp( -eyes.pitch, -30f, 75f ) : Math.Clamp( -eyes.pitch, -75f, 75f ), aimTurn );
		}
		p.Set( "aim", aimWeight );
		p.Set( "aim_yaw", aimYaw );
		p.Set( "aim_pitch", aimPitch );
		// Which weapon's poses and aim sheet. With nothing held it stays as it was: his arms come down from that hold. (Only a
		// graph with the choice has the parameter)
		if ( plays != null ) p.Set( "weapon", plays.Value );

		// (nothing to look at in a box)
		bool lookable = !FirstPerson && MathF.Abs( yaw ) < 110f && !InBox();
		float turn = MathF.Min( 1f, Time.Delta * 6f );
		lookWeight = MathX.Lerp( lookWeight, lookable ? 1f : 0f, turn );
		if ( lookable )
		{
			lookYaw = MathX.Lerp( lookYaw, Math.Clamp( yaw, -70f, 70f ), turn );
			lookPitch = MathX.Lerp( lookPitch, Math.Clamp( -eyes.pitch, -40f, 35f ), turn );
		}
		p.Set( "look", lookWeight );
		p.Set( "look_yaw", lookYaw );
		p.Set( "look_pitch", lookPitch );
	}

	static bool IsLoop( string action )
	{
		return action == "fall" || action == "roll_l" || action == "roll_r" || action == "box_dive_slide" || IsCombatLoop( action );
	}

	/// <summary>A move of close combat (the mount's names for them), and those of them that loop.</summary>
	static bool IsCombatAction( string action )
	{
		return action != null && action.StartsWith( "cqc_" );
	}

	static bool IsCombatLoop( string action )
	{
		return action == "cqc_hold" || action == "cqc_drag" || action == "cqc_choke" || action == "cqc_knife";
	}

	// ---- Close combat: the mount does it (who is held, the keys, moving him), his body plays his half ----

	const string CombatPart = "close combat (MgsvCloseCombat)";

	bool inCombat, combatBusy, combatFromEyes;
	string combatRole;
	int combatSerial, combatPlayed = -1;
	float combatYaw;

	/// <summary>
	/// The owner: while the mount has him at a move of close combat, his body plays it, standing, seen from outside, and
	/// his own stances and moves wait. True meanwhile.
	/// </summary>
	bool CloseCombat()
	{
		combatBusy = false;
		if ( MgsvMountTypes.Reachable( CombatPart ) )
		{
			try
			{
				ReadCombat();
			}
			catch ( Exception e )
			{
				MgsvMountTypes.Failed( CombatPart, e );
			}
		}
		if ( !combatBusy || Carrying || !GraphTakes( "action", combatRole ) )
		{
			if ( !inCombat ) return false;
			inCombat = false;
			if ( IsCombatAction( ownAction ) ) Loop( "none" );
			if ( combatFromEyes ) controller.ThirdPerson = false;
			combatFromEyes = false;
			return false;
		}
		if ( !inCombat )
		{
			inCombat = true;
			combatPlayed = -1;
			diving = false;
			sliding = 0;
			rolling = 0;
			boxHands = 0f;
			crawlTurn = false;
			skidding = false;
			wasDashing = false;
			duckHeld = false;
			if ( InBox() && items.IsValid() ) items.GetOutOfBox();
			if ( pushMode.IsValid() ) pushMode.Stop();
			combatFromEyes = !controller.ThirdPerson;
			if ( combatFromEyes ) controller.ThirdPerson = true;
		}
		if ( ownPosture != 0 ) SetPosture( 0 );
		controller.JumpSpeed = 0f;
		if ( combatPlayed != combatSerial )
		{
			combatPlayed = combatSerial;
			if ( IsCombatLoop( combatRole ) ) Loop( combatRole );
			else Do( combatRole );
		}
		return true;
	}

	// The mount's type is named only here, so that a missing one fails this method alone (see MgsvMountTypes)
	void ReadCombat()
	{
		var combat = GetComponent<FoxEngine.Npc.MgsvCloseCombat>();
		if ( !combat.IsValid() ) return;
		if ( !combat.Busy )
		{
			// (which way his body faces, for who stands before or behind it)
			combat.Faces( facingYaw );
			return;
		}
		combatBusy = true;
		combatRole = combat.Role;
		combatSerial = combat.Serial;
		combatYaw = combat.Yaw;
	}

	static bool IsDiveAction( string action )
	{
		return action == "dive" || action == "dive_fall" || action == "box_crouch_dive" || action == "box_prone_dive";
	}

	/// <summary>One of the moves with a box on him: on, off, and the slide in it (not the dives out of it).</summary>
	static bool IsBoxAction( string action )
	{
		return action == BoxInAction || action == BoxOutAction || action == "box_dive" || action == "box_dive_slide" || action == "box_dive_land";
	}

	// ---- Stance and moves, with the player graph: the owner decides, everyone sizes the hull ----

	/// <summary>
	/// The owner's stance and moves, MGSV's way. Duck is the stance button: a tap toggles crouch (prone: up to crouch),
	/// held lies him down (prone: stands him up), pressed in a dash dives. There is no jump (MGSV has none): Jump held
	/// while prone with a push to his side rolls him over. In a cardboard box it is all the same but for the roll and the
	/// dash (none), and a dive is Duck with Run held: on his feet he slides in the box, lower he is out of it. The
	/// controller's own duck (it would stand him up) and jump are off; prone is the controller's duck with a low hull. The
	/// push mode moves him on the dive, the roll and the crawl; otherwise walk does, at Snake's paces.
	/// </summary>
	void Stances()
	{
		if ( !pushMode.IsValid() ) pushMode = AddPushMode();
		if ( ownPosture < 0 ) ownPosture = controller.IsDucking ? 1 : 0;
		if ( !string.IsNullOrEmpty( controller.DuckButton ) ) controller.DuckButton = "";
		KeepSwimLevel();

		var flat = velocity.WithZ( 0f );
		float speed = flat.Length;
		bool onGround = controller.IsOnGround;
		// Sandbox has his movement off (driving a prop from the Inspector, the spawn menu): his keys aren't his to move
		// with, so no stance changes, crawl or roll. A dive under way still runs out
		bool noInput = !controller.UseInputControls;
		// In a box that his body has the moves for; and his hands full putting it on or taking it off: he stays where he is
		bool boxed = InBox() && BoxPoses();
		bool busy = BoxInHands( onGround );
		if ( busy ) noInput = true;
		// Where the stick pushes him over the ground, as the camera looks
		var wish = noInput ? Vector3.Zero : ( Rotation.FromYaw( controller.EyeAngles.yaw ) * Input.AnalogMove.ClampLength( 1f ) ).WithZ( 0f );
		bool pushed = wish.Length > 0.1f;
		var facing = Rotation.FromYaw( facingYaw );

		// Only while pushed (his smoothed speed lags behind the stick): let go of for DashRelease, the dash is over and
		// the skid to a stop is timed from when he let go. Let go of for less (a key changed for another, a stick through
		// its middle) it goes on
		if ( pushed ) sincePushed = 0;
		bool held = pushed || ( wasDashing && sincePushed < DashRelease );
		bool dashing = ownPosture == 0 && !diving && !boxed && onGround && !noInput && held && Input.Down( "run" ) && speed > DashingSpeed;
		if ( dashing )
		{
			if ( !wasDashing ) sinceDashStarted = 0;
			sinceDashed = 0;
			dashLasted = sinceDashStarted;
		}
		wasDashing = dashing;

		// Seated, noclipping, swimming or on a ladder: those modes move him and read Duck and Jump themselves. He
		// stands, when there is room (our push mode is a walk mode, so it isn't one of them). Seated or noclipping he
		// stands at once: the seat holds him (its body would be in the way of the room's trace), and noclip goes through
		// anything
		bool takenOver = Carrying || ( controller.Mode != null && !( controller.Mode is Sandbox.Movement.MoveModeWalk ) );
		// One just over (out of a seat, out of noclip): standing where he doesn't fit, he gets as low as fits
		if ( !takenOver && wasTakenOver ) FitAfterTakeover();
		wasTakenOver = takenOver;
		if ( takenOver )
		{
			if ( diving || IsLoop( ownAction ) || IsDiveAction( ownAction ) || IsBoxAction( ownAction ) ) Loop( "none" );
			diving = false;
			sliding = 0;
			boxHands = 0f;
			busy = false;
			rolling = 0;
			duckHeld = false;
			if ( Carrying ) ownPosture = 0;
			else if ( ownPosture != 0 ) SetPosture( 0 );
			// Swimming or on a ladder the box comes off (seated or noclipping it only waits)
			if ( !Carrying && InBox() ) items.GetOutOfBox();
		}
		else if ( !boxed && InBox() && !diving ) StanceInBox( wish, pushed, onGround, noInput );
		else if ( noInput ) duckHeld = false;
		else
		{
			if ( Input.Pressed( "duck" ) )
			{
				duckHeld = true;
				duckUsed = false;
				sinceDuckPressed = 0;
				if ( dashing )
				{
					StartDive( flat, 0 );
					duckUsed = true;
				}
				else if ( sliding != 0 ) duckUsed = true;
				else if ( boxed && pushed && onGround && Input.Down( "run" ) )
				{
					if ( ownPosture != 0 )
					{
						// Out of it: it stays where the clip leaves it, a foot ahead of where he was
						items.DiveOutOfBox( WorldPosition, facingYaw, MgsvBoxPose.Ahead );
						boxed = false;
						StartDive( wish, ownPosture == 2 ? BoxProneDive : BoxCrouchDive );
						duckUsed = true;
					}
					else if ( speed > SlideFrom )
					{
						StartSlide( flat );
						duckUsed = true;
					}
				}
			}
			if ( duckHeld && !duckUsed && !diving && sinceDuckPressed > HoldForProne )
			{
				duckUsed = true;
				SetPosture( ownPosture == 2 ? 0 : 2 );
			}
			// Let go (read from Down, so a missed release can't leave it held)
			if ( duckHeld && !Input.Down( "duck" ) )
			{
				if ( !duckUsed && !diving ) SetPosture( ownPosture == 1 ? 0 : 1 );
				duckHeld = false;
			}
			// Running from a crouch stands him up, as in the game (in a box Run is for the dive)
			if ( ownPosture == 1 && !boxed && !duckHeld && Input.Down( "run" ) && Input.AnalogMove.Length > 0.5f ) SetPosture( 0 );
		}

		// Lying in a box where it wouldn't fit over him (under a car): it comes off
		if ( boxed && !takenOver && ownPosture == 2 && sliding == 0 && !Fits( CrouchHeight, 0.7f ) )
		{
			items.GetOutOfBox();
			boxed = false;
		}

		// What the push mode moves him at this frame; nothing pushed, walk moves him
		bool pushing = false;
		var push = Vector3.Zero;
		if ( busy ) pushing = true;

		// The slide in the box; it ends where he lies if the box has gone (broken, or a gun taken out)
		if ( sliding != 0 && !boxed ) EndSlide();
		if ( sliding != 0 )
		{
			push = SlideOn( onGround );
			pushing = sliding != 0;
			skidding = false;
		}
		bool thrown = diving || sliding != 0;

		// The dive: his line at the dash's pace, easing off, then he lies there
		if ( diving )
		{
			if ( sinceDive > DiveTime() )
			{
				// Over: the dive's action goes, so every machine's graph has him armed again (the gun ready)
				diving = false;
				if ( IsDiveAction( ownAction ) ) Loop( "none" );
			}
			else
			{
				pushing = true;
				push = diveDirection * DiveSpeedAt( sinceDive );
				skidding = false;
				if ( !onGround && sinceGrounded > 0.25f && ownAction == "dive" && IsTpp() ) Do( "dive_fall" );
			}
		}

		// Rolling over, prone: Jump held with a push to his left or right (his own, whichever way the camera looks)
		int roll = 0;
		if ( !takenOver && ownPosture == 2 && !thrown && !boxed && onGround && controller.CurrentHeight < CrouchHeight && pushed && Input.Down( "jump" ) )
		{
			float side = Vector3.Dot( wish.Normal, facing.Left );
			if ( side > 0.3f ) roll = 1;
			else if ( side < -0.3f ) roll = -1;
		}
		if ( roll != 0 )
		{
			pushing = true;
			push = facing.Left * ( roll > 0 ? RollLeftSpeed : -RollRightSpeed );
			Loop( roll > 0 ? "roll_l" : "roll_r" );
		}
		else if ( rolling != 0 ) Loop( "none" );
		if ( roll != 0 ) sinceRolled = 0;
		rolling = roll;
		// Let go of a roll, he stops where he lies: its sideways slide left to walk's friction would turn him (Move faces
		// the way he moves). A little while of it, so a physics step sees it
		if ( roll == 0 && sinceRolled < 0.1f && !takenOver && ownPosture == 2 && !thrown )
		{
			pushing = true;
			push = Vector3.Zero;
		}

		// The skid to a stop after a dash carries him on along his line, as the clip's feet do; pushing the stick again,
		// or anything else taking over, ends it
		if ( skidding )
		{
			if ( takenOver || diving || pushed || ownPosture != 0 || !onGround || sinceSkid > SkidTimes[SkidTimes.Length - 1] )
			{
				skidding = false;
				// Cut short, the stop's clip goes with it (run out, it ends by itself). A dive has already put its own on
				if ( ownAction == "dash_stop" && sinceSkid <= SkidTimes[SkidTimes.Length - 1] ) Loop( "none" );
			}
			else if ( roll == 0 )
			{
				pushing = true;
				push = skidDirection * SpeedAlong( SkidTimes, SkidTravel, sinceSkid );
			}
		}

		// The crawl. The prone set only crawls ahead: he turns on the spot to the push and crawls once he faces near
		// enough to it, so he never slides sideways on his belly. Facing where he looks (first person, using what he
		// holds) a gun crawls every way at walk with the ready crawl's paces; without one he still only crawls ahead
		crawlTurn = false;
		bool armed = HoldsReady();
		bool facesEyes = Aiming || FirstPerson;
		if ( !takenOver && ownPosture == 2 && !thrown && roll == 0 && hull <= CrouchHeight && pushed )
		{
			float pace = armed ? ReadyCrawl : PlayerCrawl;
			if ( !facesEyes )
			{
				crawlTurn = true;
				crawlYaw = Rotation.LookAt( wish.Normal ).Yaw();
				float off = MathF.Abs( Angles.NormalizeAngle( crawlYaw - facingYaw ) );
				pushing = true;
				push = off <= CrawlCone ? facing.Forward * ( pace * MathF.Max( wish.Length, 0.6f ) ) : Vector3.Zero;
			}
			else if ( !armed )
			{
				float ahead = Vector3.Dot( wish, facing.Forward );
				pushing = true;
				push = ahead > 0.1f ? facing.Forward * ( pace * MathF.Max( ahead, 0.6f ) ) : Vector3.Zero;
			}
		}

		// Fall and land, from the controller's falling (walking off a ledge). Not lying down or diving, where they
		// would play the standing clips over him, nor in a box, which they don't hold
		if ( !takenOver && !thrown && !boxed && ownPosture != 2 )
		{
			float up = controller.Velocity.z;
			if ( !onGround && sinceGrounded > 0.4f && up < -100f ) Loop( "fall" );
			if ( onGround && !wasOnGround && ( sinceGrounded > 0.3f || ownAction == "fall" ) ) Do( speed > 120f ? "land_run" : "land" );
			// Letting go of a dash (a real one, not a tap of Run): the skid to a stop
			if ( onGround && !dashing && ownPosture == 0 && sinceDashed < StopAfterDash && dashLasted >= DashForStop && !pushed )
			{
				Do( "dash_stop" );
				sinceDashed = 10f;
				skidding = flat.Length > 1f;
				skidDirection = skidding ? flat.Normal : Vector3.Zero;
				// Timed from when he let go: the clip's travel starts there
				sinceSkid = sincePushed;
				if ( skidding )
				{
					pushing = true;
					push = skidDirection * SpeedAlong( SkidTimes, SkidTravel, sinceSkid );
				}
			}
		}
		else if ( ownAction == "fall" ) Loop( "none" );
		wasOnGround = onGround;
		if ( onGround ) sinceGrounded = 0;

		if ( pushing ) pushMode.Push( push );
		else pushMode.Stop();

		Paces( armed, facesEyes, wish, pushed );
		// No jump in any stance
		controller.JumpSpeed = 0f;
	}

	/// <summary>
	/// The owner, from MgsvItems, as a box goes on: down into a crouch, and he pulls it over himself. (Where he can't
	/// crouch, or in the air, it is just on.)
	/// </summary>
	public void BoxOn()
	{
		if ( !controller.IsValid() || ownPosture < 0 || Carrying || diving || !BoxPoses() ) return;
		duckHeld = false;
		rolling = 0;
		skidding = false;
		SetPosture( 1 );
		if ( ownPosture == 1 && controller.IsOnGround ) Handle( BoxInAction, BoxInTime );
		else if ( ownAction != "none" ) Loop( "none" );
	}

	/// <summary>
	/// The owner, from MgsvItems, as something else is taken out: he throws the box off over his head, and is left crouched.
	/// </summary>
	public void BoxOff()
	{
		if ( !controller.IsValid() || ownPosture < 0 || Carrying || diving || !BoxPoses() ) return;
		// (sliding, it only goes: he is left lying, by Stances)
		if ( sliding != 0 || !controller.IsOnGround ) return;
		if ( controller.Mode != null && !( controller.Mode is Sandbox.Movement.MoveModeWalk ) ) return;
		SetPosture( 1 );
		if ( ownPosture == 1 ) Handle( BoxOutAction, BoxOutTime );
	}

	void Handle( string action, float lasts )
	{
		duckHeld = false;
		boxHands = lasts;
		sinceBoxHands = 0;
		Do( action );
	}

	/// <summary>Whether he is still putting a box on or taking it off; over, or off the ground, his body is its stance's again.</summary>
	bool BoxInHands( bool onGround )
	{
		if ( boxHands <= 0f ) return false;
		bool his = ownAction == BoxInAction || ownAction == BoxOutAction;
		if ( his && sinceBoxHands < boxHands && ( onGround || sinceGrounded < 0.25f ) ) return true;
		boxHands = 0f;
		if ( his ) Loop( "none" );
		return false;
	}

	void StartSlide( Vector3 flat )
	{
		diveDirection = flat.Normal;
		sliding = 1;
		sinceSlide = 0;
		slideSpeed = SlideSpeed;
		ownPosture = 2;
		Do( "box_dive" );
	}

	/// <summary>
	/// The slide, box and all: the leap by its clip's travel (no slower at its end than the slide it goes into), then on along
	/// his line until he has no speed left, which a slope down keeps up, then up again. Duck, or something in his way, ends
	/// it. Where there is no room to stand he stays as low as fits. How fast he goes this frame.
	/// </summary>
	Vector3 SlideOn( bool onGround )
	{
		if ( sliding == 1 )
		{
			if ( sinceSlide < BoxDiveTimes[BoxDiveTimes.Length - 1] )
			{
				float speed = SpeedAlong( BoxDiveTimes, BoxDiveTravel, sinceSlide );
				if ( sinceSlide > 0.3f ) speed = MathF.Max( speed, SlideSpeed );
				return diveDirection * speed;
			}
			sliding = 2;
			sinceSlide = 0;
			Loop( "box_dive_slide" );
		}
		if ( sliding == 2 )
		{
			if ( onGround )
			{
				var normal = controller.GroundNormal;
				float down = Vector3.Dot( normal.WithZ( 0f ), diveDirection ) * normal.z * SlideGravity;
				slideSpeed = Math.Clamp( slideSpeed + ( down - SlideFriction ) * Time.Delta, 0f, SlideMost );
			}
			bool stopped = sinceSlide > 0.25f && Pace < slideSpeed * 0.35f;
			bool up = slideSpeed < SlideLeast || stopped || sinceSlide > SlideLongest || ( controller.UseInputControls && Input.Pressed( "duck" ) );
			if ( !up || !onGround ) return diveDirection * slideSpeed;
			sliding = 3;
			sinceSlide = 0;
			Do( "box_dive_land" );
		}
		if ( sinceSlide > SlideRise && ownPosture == 2 )
		{
			SetPosture( 0 );
			if ( ownPosture == 2 ) SetPosture( 1 );
		}
		// Up, or not all the way (the clip would stand him up into what is over him)
		if ( sinceSlide > BoxLandTimes[BoxLandTimes.Length - 1] || ( sinceSlide > SlideRise && ownPosture != 0 ) )
		{
			EndSlide();
			return Vector3.Zero;
		}
		return diveDirection * SpeedAlong( BoxLandTimes, BoxLandTravel, sinceSlide );
	}

	void EndSlide()
	{
		sliding = 0;
		if ( IsBoxAction( ownAction ) ) Loop( "none" );
	}

	/// <summary>
	/// The owner in a cardboard box on a body without the game's moves for it (Ground Zeroes', an older mount's): crouched,
	/// whatever he was (where there is no room for that, or water would cover him, the box comes off). The stance button
	/// takes it off; with Run held and a push it dives him out, and the box stays where it was.
	/// </summary>
	void StanceInBox( Vector3 wish, bool pushed, bool onGround, bool noInput )
	{
		if ( ownPosture != 1 ) SetPosture( 1 );
		if ( ownPosture != 1 )
		{
			items.GetOutOfBox();
			return;
		}
		if ( noInput )
		{
			duckHeld = false;
			return;
		}
		if ( !Input.Pressed( "duck" ) )
		{
			if ( !Input.Down( "duck" ) ) duckHeld = false;
			return;
		}
		// This press is the box's: held on, it doesn't lie him down too
		duckHeld = true;
		duckUsed = true;
		sinceDuckPressed = 0;
		if ( pushed && onGround && Input.Down( "run" ) )
		{
			items.DiveOutOfBox( WorldPosition, facingYaw, 0f );
			StartDive( wish, 0 );
		}
		else items.GetOutOfBox();
	}

	/// <summary>
	/// The owner in a box on a body without the player graph (Sandbox's own duck): the duck held down and slow, no jump,
	/// the duck button taking the box off; all as it was once out of it.
	/// </summary>
	void BoxWithoutStances()
	{
		bool boxed = InBox();
		if ( boxed && !Carrying && controller.Mode != null && !( controller.Mode is Sandbox.Movement.MoveModeWalk ) )
		{
			items.GetOutOfBox();
			boxed = false;
		}
		if ( boxed && boxDuck && controller.UseInputControls && Input.Pressed( "duck" ) )
		{
			items.GetOutOfBox();
			boxed = false;
		}
		if ( !boxed )
		{
			if ( !boxDuck ) return;
			boxDuck = false;
			// (the controller's own duck stands him up, where there is room)
			controller.DuckButton = savedDuckButton;
			controller.JumpSpeed = savedJump;
			controller.DuckedSpeed = CrouchSpeed;
			KeepStopSpeed( 0f );
			return;
		}
		boxDuck = true;
		if ( !string.IsNullOrEmpty( controller.DuckButton ) ) controller.DuckButton = "";
		if ( !controller.IsDucking ) controller.UpdateDucking( true );
		controller.JumpSpeed = 0f;
		controller.DuckedSpeed = BoxPace();
		KeepStopSpeed( controller.WishVelocity.WithZ( 0f ).Length );
	}

	/// <summary>The pace in a box: slow, slower still with Walk held.</summary>
	static float BoxPace()
	{
		return Input.Down( "walk" ) ? PlayerCrouchWalk : MgsvItemNumbers.BoxPace;
	}

	/// <summary>
	/// Walk's paces (Snake's, measured) for his stance and gun; armed and facing where he looks, by the direction he
	/// moves in. Walk (alt) held is the slow walk, except with the physgun or toolgun out, which read it themselves.
	/// </summary>
	void Paces( bool armed, bool facesEyes, Vector3 wish, bool pushed )
	{
		bool boxed = InBox();
		if ( boxed && !diving && !BoxPoses() )
		{
			// No dash in a box
			float pace = BoxPace();
			controller.WalkSpeed = pace;
			controller.RunSpeed = pace;
			controller.DuckedSpeed = pace;
			KeepStopSpeed( pushed ? controller.WishVelocity.WithZ( 0f ).Length : 0f );
			return;
		}
		bool directed = armed && facesEyes && pushed;
		float angle = directed ? MathF.Abs( Angles.NormalizeAngle( Rotation.LookAt( wish.Normal ).Yaw() - facingYaw ) ) : 0f;
		bool slow = Input.Down( "walk" ) && !HoldsTool();

		float stand = PlayerRun;
		if ( slow ) stand = armed ? ReadyWalk : PlayerWalk;
		else if ( directed ) stand = DirectionPace( angle, ReadyRun, ReadyRunDiagonal, ReadyRunSide, ReadyRunBack );
		else if ( armed ) stand = ReadyRun;
		controller.WalkSpeed = stand;
		// Run is the dash, but not while walking slowly, nor facing where he looks (using a gun, first person): the dash
		// is forward only, and MGSV doesn't dash aiming. In first person, not using a gun, he dashes pushed straight
		// ahead (as he faces where he looks, the dash's clip then runs the way he goes). Nor in a box, which has no such clip
		bool ahead = FirstPerson && !Aiming && pushed && Vector3.Dot( wish.Normal, Rotation.FromYaw( controller.EyeAngles.yaw ).Forward ) > 0.9f;
		controller.RunSpeed = slow || boxed || ( facesEyes && !ahead ) ? stand : PlayerDash;

		float ducked = PlayerCrouch;
		float crouchSide = ( ReadyCrouch + ReadyCrouchBack ) * 0.5f;
		if ( ownPosture == 2 )
		{
			ducked = PlayerCrawl;
			if ( directed ) ducked = DirectionPace( angle, ReadyCrawl, ReadyCrawl, ReadyCrawlBack, ReadyCrawlBack );
			else if ( armed ) ducked = ReadyCrawl;
		}
		else if ( ownPosture == 0 )
		{
			// Getting up he is still ducked for a moment: at the standing pace already, so he doesn't hang back
			ducked = Input.Down( "run" ) ? controller.RunSpeed : stand;
		}
		else if ( slow ) ducked = PlayerCrouchWalk;
		else if ( directed ) ducked = DirectionPace( angle, ReadyCrouch, crouchSide, crouchSide, ReadyCrouchBack );
		else if ( armed ) ducked = ReadyCrouch;
		controller.DuckedSpeed = ducked;
		KeepStopSpeed( pushed ? controller.WishVelocity.WithZ( 0f ).Length : 0f );
	}

	/// <summary>
	/// Walk's stop speed for this pace (see LeastStopSpeed's note): under twice a slow pace while he moves at it,
	/// Sandbox's otherwise (<paramref name="pace"/> 0: put back). Every walk mode on the player (our push mode is one).
	/// </summary>
	void KeepStopSpeed( float pace )
	{
		foreach ( var walk in GetComponents<Sandbox.Movement.MoveModeWalk>() )
		{
			if ( savedStopSpeed < 0f ) savedStopSpeed = MathF.Max( walk.StopSpeed, SandboxStopSpeed );
			float wanted = savedStopSpeed;
			if ( pace > 1f ) wanted = Math.Clamp( pace * 1.8f, LeastStopSpeed, savedStopSpeed );
			if ( walk.StopSpeed != wanted ) walk.StopSpeed = wanted;
		}
	}

	/// <summary>A pace for a direction off his facing (degrees, 0 ahead to 180 back), in between linearly.</summary>
	static float DirectionPace( float angle, float ahead, float diagonal, float side, float back )
	{
		if ( angle <= 45f ) return MathX.Lerp( ahead, diagonal, angle / 45f );
		if ( angle <= 90f ) return MathX.Lerp( diagonal, side, ( angle - 45f ) / 45f );
		return MathX.Lerp( side, back, ( angle - 90f ) / 90f );
	}

	/// <summary>A tool out (the physgun, the toolgun), whose modes read Walk as a modifier: Walk isn't the slow walk then.</summary>
	bool HoldsTool()
	{
		var inventory = GetComponent<PlayerInventory>();
		if ( !inventory.IsValid() || !inventory.ActiveWeapon.IsValid() ) return false;
		var held = inventory.ActiveWeapon.GameObject;
		return held.GetComponent<Physgun>().IsValid() || held.GetComponent<Toolgun>().IsValid();
	}

	/// <summary>The owner's body has no player graph (any more): Sandbox's own duck, jump and the old paces.</summary>
	void LeaveStances()
	{
		ownPosture = -1;
		diving = false;
		sliding = 0;
		boxHands = 0f;
		rolling = 0;
		crawlTurn = false;
		wasDashing = false;
		wasTakenOver = false;
		ownAction = "none";
		inCombat = false;
		if ( pushMode.IsValid() ) pushMode.Stop();
		RestoreSwimLevel();
		controller.DuckButton = savedDuckButton;
		controller.JumpSpeed = savedJump;
		controller.WalkSpeed = RunSpeed;
		controller.RunSpeed = DashSpeed;
		controller.DuckedSpeed = CrouchSpeed;
		KeepStopSpeed( 0f );
	}

	/// <summary>
	/// Asks for a stance; one that is taller than he is now needs the room, and one lower than he is not water that
	/// would cover him there (he would only swim, and stand up again).
	/// </summary>
	void SetPosture( int posture )
	{
		if ( posture == ownPosture ) return;
		float height = posture == 2 ? ProneHeight : posture == 1 ? CrouchHeight : controller.BodyHeight;
		if ( height > controller.CurrentHeight + 0.5f && !RoomFor( height ) ) return;
		if ( height < controller.CurrentHeight - 0.5f && WaterDepth() > height - 1f ) return;
		ownPosture = posture;
	}

	/// <summary>How deep the water he stands in is (inches), as far as his hull reaches into it.</summary>
	float WaterDepth()
	{
		if ( !swim.IsValid() ) return 0f;
		return swim.WaterLevel * controller.CurrentHeight;
	}

	/// <summary>
	/// The owner, every frame: Sandbox's swim mode takes over when the water covers 0.7 of his hull, which lying or
	/// crouched is a shallow stream (14 in prone). Its level is scaled to his stance, so he swims at the same depth as
	/// standing. Covered all over, how deep the water is can't be told from his hull: its own level then, so in deep
	/// water he swims (and stands up), and a stance it would cover isn't taken (<see cref="SetPosture"/>).
	/// </summary>
	void KeepSwimLevel()
	{
		if ( !swim.IsValid() ) swim = GetComponent<Sandbox.Movement.MoveModeSwim>();
		if ( !swim.IsValid() ) return;
		float now = controller.CurrentHeight;
		float stand = controller.BodyHeight;
		bool up = now >= stand - 0.5f;
		if ( !swimSaved )
		{
			// Its own level, in any stance: 1 or over is one of ours left scaled by an earlier copy of this script (a
			// reload while he was low), which no water reaches, so Sandbox's then
			float own = swim.SwimLevel;
			savedSwimLevel = own > 0f && own < 1f ? own : SandboxSwimLevel;
			swimSaved = true;
		}
		float level = up || now <= 0f || swim.WaterLevel >= 0.99f ? savedSwimLevel : savedSwimLevel * stand / now;
		if ( swim.SwimLevel != level ) swim.SwimLevel = level;
	}

	void RestoreSwimLevel()
	{
		if ( swimSaved && swim.IsValid() ) swim.SwimLevel = savedSwimLevel;
		swimSaved = false;
	}

	/// <summary>
	/// Out of a seat or noclip (which stand him without asking for the room) where he doesn't fit standing: down to the
	/// stance that fits, at once, rather than standing in what is over him. The box is kept inside his round hull, so a
	/// wall he stands against isn't taken for something over him.
	/// </summary>
	void FitAfterTakeover()
	{
		const float inside = 0.7f;
		if ( ownPosture != 0 || Fits( controller.BodyHeight, inside ) ) return;
		int posture = 0;
		if ( Fits( savedDuckedHeight, inside ) ) posture = 1;
		else if ( Fits( ProneHeight, inside ) ) posture = 2;
		// Nothing fits (his feet in the floor, inside a prop): no low space, he is left standing as Sandbox would
		if ( posture == 0 ) return;
		ownPosture = posture;
		float low = posture == 2 ? ProneHeight : savedDuckedHeight;
		// The controller's duck, in the air (as he is out of noclip), lifts him by what it takes off his height so his
		// head stays put, which would put the low hull where standing didn't fit. Only going into the duck does: ducked
		// at nearly his full height first, his feet stay where the boxes were tried, and the hull goes down from there
		if ( !controller.IsDucking )
		{
			controller.DuckedHeight = MathF.Max( low, controller.BodyHeight - 0.5f );
			controller.UpdateDucking( true );
		}
		hull = MathF.Min( hull, low );
	}

	/// <summary>
	/// Would a hull this tall fit where he is? The box starts a little above his feet, as the controller's own unduck
	/// check does: one flush with the floor he stands on would touch it and never fit.
	/// </summary>
	bool RoomFor( float height )
	{
		if ( height <= controller.CurrentHeight + 0.01f ) return true;
		return Fits( height, 1f );
	}

	/// <summary>Whether a hull this tall (and this much of his width) is clear where he is, taller than he is now or not.</summary>
	bool Fits( float height, float width )
	{
		float now = controller.CurrentHeight;
		if ( now <= 0f ) return true;
		const float lift = 2f;
		var from = WorldPosition + Vector3.Up * lift;
		var tr = controller.TraceBody( from, from, width, ( height - lift ) / now );
		return !tr.StartedSolid && !tr.Hit;
	}

	// The dives: his own, and out of a box
	const int BoxCrouchDive = 1, BoxProneDive = 2;

	/// <summary>
	/// He throws himself down the way of <paramref name="flat"/>: how he moves (inches a second), or how he is pushed (1 at the
	/// most); without either, ahead.
	/// </summary>
	void StartDive( Vector3 flat, int kind )
	{
		diveKind = kind;
		diveDirection = flat.Length > 0.05f ? flat.Normal : Rotation.FromYaw( facingYaw ).Forward;
		diving = true;
		sinceDive = 0;
		// Lying at the end: no room needed, he only goes lower
		ownPosture = 2;
		Do( kind == BoxCrouchDive ? "box_crouch_dive" : kind == BoxProneDive ? "box_prone_dive" : "dive" );
	}

	/// <summary>How long the dive lasts, for this body's game.</summary>
	float DiveTime()
	{
		float[] times = IsTpp() ? TppDiveTimes : GzDiveTimes;
		if ( diveKind == BoxCrouchDive ) times = BoxCrouchDiveTimes;
		else if ( diveKind == BoxProneDive ) times = BoxProneDiveTimes;
		return times[times.Length - 1];
	}

	/// <summary>The dive's speed over the ground at t seconds, from its measured travel.</summary>
	float DiveSpeedAt( float t )
	{
		if ( diveKind == BoxCrouchDive ) return SpeedAlong( BoxCrouchDiveTimes, BoxCrouchDiveTravel, t );
		if ( diveKind == BoxProneDive ) return SpeedAlong( BoxProneDiveTimes, BoxProneDiveTravel, t );
		return IsTpp() ? SpeedAlong( TppDiveTimes, TppDiveTravel, t ) : SpeedAlong( GzDiveTimes, GzDiveTravel, t );
	}

	/// <summary>The speed (in/s) between the two samples around t of a measured travel: its slope there.</summary>
	static float SpeedAlong( float[] times, float[] travel, float t )
	{
		if ( t < 0f ) return 0f;
		for ( int i = 1; i < times.Length; i++ )
			if ( t < times[i] ) return ( travel[i] - travel[i - 1] ) / ( times[i] - times[i - 1] );
		return 0f;
	}

	/// <summary>Whether the body built here is The Phantom Pain's (for your own look, the Snake this machine moves as).</summary>
	bool IsTpp()
	{
		string path = !string.IsNullOrEmpty( source ) ? source : SourceOf( BodyPath );
		return path != null && path.StartsWith( "mount://mgsvtpp/", StringComparison.OrdinalIgnoreCase );
	}

	/// <summary>A one-shot: a new serial, so every machine plays it (again).</summary>
	void Do( string action )
	{
		ownAction = action;
		ownSerial++;
	}

	/// <summary>A loop, or "none": a state, no serial.</summary>
	void Loop( string action )
	{
		ownAction = action;
	}

	/// <summary>The mode that moves him on the dive, the roll and the crawl, added once (on the owner only: it is never
	/// sent) and kept: taken off, it is left inert, and a new character takes it up again.</summary>
	MgsvPushMode AddPushMode()
	{
		var mode = GetComponent<MgsvPushMode>();
		if ( mode.IsValid() ) return mode;
		var walk = GetComponent<Sandbox.Movement.MoveModeWalk>();
		mode = AddComponent<MgsvPushMode>();
		mode.Flags = mode.Flags | ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
		if ( walk.IsValid() )
		{
			mode.GroundAngle = walk.GroundAngle;
			mode.StepUpHeight = walk.StepUpHeight;
			mode.StepDownHeight = walk.StepDownHeight;
		}
		return mode;
	}

	/// <summary>
	/// Every machine: the hull follows the owner's stance, eased so the eye and camera don't snap. Prone and crouched
	/// are the controller's duck at different heights (its DuckedHeight isn't synced, its IsDucking is). The owner ducks
	/// and stands the controller; rising stops where something is in the way.
	/// </summary>
	void Hull()
	{
		if ( !hullSaved )
		{
			// Only a crouch-sized height: one taken from a controller we had at prone (or, before standing kept it at the
			// crouch, at his full height) would be no crouch
			float h = controller.DuckedHeight;
			savedDuckedHeight = h >= 30f && h <= 48f ? h : CrouchHeight;
			hullSaved = true;
			hull = controller.CurrentHeight;
		}
		int posture = IsProxy ? Posture : ownPosture;
		if ( posture < 0 )
		{
			// Sandbox's own duck, at its own height
			if ( controller.DuckedHeight != savedDuckedHeight ) controller.DuckedHeight = savedDuckedHeight;
			hull = controller.CurrentHeight;
			return;
		}
		float stand = controller.BodyHeight;
		float target = posture == 2 ? ProneHeight : posture == 1 ? savedDuckedHeight : stand;
		float step = HullRate * Time.Delta;
		// Not seated or noclipping: the seat holds him, noclip goes through anything (they stand him without the room)
		if ( !IsProxy && !Carrying && target > hull && controller.IsDucking && !RoomFor( MathF.Min( hull + step, target ) ) )
		{
			// Getting up is blocked partway (he moved under something): back to the stance that fits under it, so the
			// synced stance, the graph, the paces and the NPCs' view agree with the hull. Duck or Run stands him up again
			target = hull;
			if ( hull < ( ProneHeight + savedDuckedHeight ) * 0.5f ) ownPosture = 2;
			else if ( ownPosture == 0 ) ownPosture = 1;
		}
		hull += Math.Clamp( target - hull, -step, step );
		// Standing and up, the controller's crouch keeps its own height (it isn't used then): a snapshot of it (a late
		// joiner's, a reload's) then holds a crouch, not his full height
		float ducked = posture == 0 && hull >= stand - 0.5f && !controller.IsDucking ? savedDuckedHeight : hull;
		if ( controller.DuckedHeight != ducked ) controller.DuckedHeight = ducked;
		if ( IsProxy ) return;
		bool duck = posture != 0 || hull < stand - 0.5f;
		if ( duck != controller.IsDucking ) controller.UpdateDucking( duck );
	}

	bool HasSequence( string clip )
	{
		if ( sequences == null )
		{
			sequences = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			var model = renderer.Model;
			if ( model != null )
				for ( int i = 0; i < model.AnimationCount; i++ ) sequences.Add( model.GetAnimationName( i ) );
		}
		return sequences.Contains( clip );
	}

	void Play( string clip )
	{
		if ( !HasSequence( clip ) ) clip = "idle";
		if ( renderer.Sequence.Name == clip ) return;
		renderer.Sequence.Name = clip;
		renderer.Sequence.Looping = true;
	}

	/// <summary>
	/// The controller plays footsteps from the Citizen's animation events, which the mount's clips don't have: one step
	/// per stride of ground covered instead, alternating feet, with the controller's own sounds for the surface.
	/// </summary>
	void Footsteps()
	{
		float speed = velocity.WithZ( 0f ).Length;
		if ( speed < 10f || Carried() || !controller.IsOnGround )
		{
			stride = 0f;
			return;
		}
		// Crawling makes no steps (the mount's NPCs hear the crawl through the stealth profile). Your own look's Citizen
		// moving by itself plays its own
		if ( Posture == 2 || ( ownLook && !posing ) )
		{
			stride = 0f;
			return;
		}
		bool crouched = controller.IsDucking;
		float dash = playerGraph ? ( PlayerRun + PlayerDash ) * 0.5f : GraphRunSpeed + 20f;
		float length = 36f;
		if ( crouched ) length = 30f;
		else if ( speed > dash ) length = 62f;
		else if ( speed > 100f ) length = 52f;
		// Your own look: the Citizen's steps, shorter
		if ( ownLook && retarget != null ) length *= retarget.LegScale;
		stride += speed * Time.Delta;
		if ( stride < length ) return;
		stride -= length;
		foot = 1 - foot;
		float volume = 0.6f;
		if ( crouched ) volume = 0.25f;
		else if ( speed > dash ) volume = 1f;
		if ( InBox() )
		{
			// Under the cardboard, which rubs with every step
			volume = 0.15f;
			MgsvItemSounds.PlayStep( WorldPosition + Vector3.Up * 10f );
		}
		controller.PlayFootstepSound( WorldPosition, volume, foot );
	}

	/// <summary>
	/// What he holds, in his hands. Each held thing makes its world model on the Citizen's hand bone, or on itself when
	/// the body has no such bone: the first time we see one we note where it was made (the bone, and its own offset
	/// there) and from then on keep it on the matching Fox hand, with the soldiers' grip under that offset. Using a gun
	/// turns it to the aim, as the body has no aiming poses yet.
	/// </summary>
	void HoldThings()
	{
		var right = renderer.GetBoneObject( RightHand );
		if ( !right.IsValid() ) return;
		var left = renderer.GetBoneObject( LeftHand );
		foreach ( var weapon in GetComponentsInChildren<BaseCombatWeapon>() )
		{
			var model = weapon.WorldModel;
			// (a cardboard box isn't in his hand: MgsvItems stands it over him)
			if ( !model.IsValid() || MgsvItemFacts.Of( weapon ).What == MgsvItemFacts.Box ) continue;
			var rightGrip = GripOf( weapon, Played( weapon ) );
			MgsvHeldPlace place = null;
			if ( !heldPlaces.TryGetValue( model, out place ) )
			{
				place = new MgsvHeldPlace();
				place.Weapon = weapon;
				// Already on one of our hands (we lost track of it, as after a script reload): what we put under it is
				// the grip, so its own offset is what is left
				if ( model.Parent == right || ( left.IsValid() && model.Parent == left ) )
				{
					place.Bone = model.Parent == left ? "hold_l" : weapon.HoldBone;
					place.Local = ( model.Parent == left ? LeftGrip : rightGrip ).ToLocal( model.LocalTransform );
				}
				else
				{
					place.Bone = model.Parent.IsValid() && model.Parent != weapon.GameObject ? model.Parent.Name : weapon.HoldBone;
					place.Local = model.LocalTransform;
				}
				heldPlaces[model] = place;
			}
			bool onLeft = left.IsValid() && place.Bone != null
				&& ( place.Bone.Equals( "hold_l", StringComparison.OrdinalIgnoreCase ) || place.Bone.Equals( "hand_L", StringComparison.OrdinalIgnoreCase ) );
			var hand = onLeft ? left : right;
			if ( model.Parent != hand ) model.SetParent( hand, false );
			if ( !onLeft && MgsvItemFacts.Of( weapon ).What == MgsvItemFacts.Cigar )
			{
				model.LocalTransform = CigarGrip;
				continue;
			}
			// Holding somebody he has his hands full: what he carries is out of sight (thrown standing, he keeps it in his hand)
			bool away = IsCombatAction( Action ) && !Action.StartsWith( "cqc_throw" );
			if ( away != place.Away )
			{
				place.Away = away;
				model.Enabled = !away;
			}
			model.LocalTransform = ( onLeft ? LeftGrip : rightGrip ).ToWorld( place.Local );
			// What he points (not what he swings or throws, which stays as he grips it) turns to the aim about the grip, which
			// stays in the hand; a body whose aim sheet already points it is left to the sheet
			// (not in a seat he may not aim from)
			if ( Aiming && !onLeft && !IsSwung( weapon ) && MgsvHold.Of( weapon ).Pointed && aimWeight < 0.5f && ( !seatChair.IsValid() || seatAims ) )
			{
				var grip = hand.WorldTransform.PointToWorld( RightGrip.Position );
				var turned = LookRotation() * place.Local.Rotation;
				model.WorldRotation = turned;
				model.WorldPosition = grip + turned * place.Local.Position;
			}
		}
		// Forget world models that are gone (holstered and remade, dropped with their gun)
		var gone = new List<GameObject>();
		foreach ( var model in heldPlaces.Keys )
			if ( !model.IsValid() || !GameObject.IsDescendant( model ) ) gone.Add( model );
		foreach ( var model in gone ) heldPlaces.Remove( model );
	}
}

/// <summary>Where a held thing's world model was made: by which weapon, on which bone, at what offset there.</summary>
public sealed class MgsvHeldPlace
{
	public BaseCombatWeapon Weapon;
	public string Bone;
	public global::Transform Local;
	public bool Away;
}

/// <summary>
/// The dive, the prone roll and the crawl. For as long as <see cref="MgsvCharacter"/> pushes it (every frame) it is the
/// controller's move mode (above walk, below swim, ladders, noclip and seats) and moves him over the ground at exactly
/// the pushed velocity; otherwise it scores below walk, so one left behind (a script reload) does nothing. Otherwise it
/// is walk itself (a subclass: it stands on ground, steps up, collides, and the controller's walk paths take it).
/// </summary>
public sealed class MgsvPushMode : Sandbox.Movement.MoveModeWalk
{
	Vector3 push;
	RealTimeSince sincePush = 10f;

	public void Push( Vector3 velocity )
	{
		push = velocity.WithZ( 0f );
		sincePush = 0;
	}

	public void Stop()
	{
		push = Vector3.Zero;
		sincePush = 10f;
	}

	bool Pushed()
	{
		return sincePush < 0.2f;
	}

	public override int Score( PlayerController controller )
	{
		return Pushed() ? 5 : -1000;
	}

	public override Vector3 UpdateMove( Rotation eyes, Vector3 input )
	{
		if ( Pushed() ) return push;
		return base.UpdateMove( eyes, input );
	}

	public override void AddVelocity()
	{
		var body = Controller.Body;
		if ( Pushed() && Controller.IsOnGround && body.MotionEnabled )
		{
			// Exactly the push over the ground: walk's friction and acceleration would lag behind the dive's curve
			// (walk has already set the vertical part to the ground's: only what is beyond it is kept)
			body.Velocity = push + Vector3.Up * ( body.Velocity.z - Controller.GroundVelocity.z ) + Controller.GroundVelocity;
			return;
		}
		base.AddVelocity();
	}
}
