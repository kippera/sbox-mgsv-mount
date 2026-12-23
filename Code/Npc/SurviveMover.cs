using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// Moves one of Survive's huge characters that is far too big for the navigation mesh (the mesh is baked for a 1 m agent)
/// in straight lines over open ground (stage 3c), by its <see cref="MachineProfile"/>: the Shagohod (22 m long, 8 m wide)
/// drives, Gluttony and the Lord of Dust (<see cref="MachineProfile.Walks"/>) walk, the Lord of Dust's other segments
/// following its head's trail (<see cref="SurviveChain"/>). It sweeps a box as wide as its hull ahead of it for walls,
/// buildings, other NPCs and drops, turns by itself (slowly while it moves, more slowly still on the spot), follows the
/// ground's height and stays level. It goes for the nearest one of the player's side it can see (a walker runs at one
/// far off), stops <see cref="MachineProfile.StopRange"/> short and faces them; with no one in sight it goes legs about
/// where it was put, pausing between them. When the way ahead is shut it tries headings to either side, then pivots;
/// stuck for long, it stops for good. Its loop (<see cref="Gait"/>: drive, walk or run) plays at the speed over the
/// loop's own root travel, so feet keep pace with the ground.
/// Its attacks are the <see cref="SurviveBoss"/> beside it (<see cref="BossProfiles"/>): it keeps driving at its target
/// through a machine-gun burst, stops for a taunt, and runs a ram itself (<see cref="AttackKind.Ram"/>: the jets light,
/// it lines up, then charges straight at where the target stood, hurting each one of the player's side its front meets
/// once, never another monster). A walker stands for each attack, turning to face its target through the windup, and
/// one with root travel in its clip (Gluttony's lunging bite) is carried along by it. Where it is put with no ground
/// under it or no open ground around it (<see cref="MachineProfile.OpenGround"/> in some direction) it is
/// <see cref="Parked"/>: the boss then turns and attacks as a statue, without the ram. Host only; <see cref="Driving"/>,
/// <see cref="Gait"/>, <see cref="DriveRate"/> and <see cref="Boosting"/> are synced for the animation and the jets.
/// </summary>
[Title( "Survive Mover" ), Category( "Metal Gear Survive" ), Icon( "local_shipping" )]
public sealed class SurviveMover : Component
{
	/// <summary>The motion set whose <see cref="MachineProfiles"/> entry it moves by ("ssd_shagohod", "ssd_gluttony", "ssd_kaiju").</summary>
	[Property] public string ProfileSet { get; set; }

	/// <summary>Its model (its size gives the hull it traces with); a chain's head segment.</summary>
	[Property] public SkinnedModelRenderer Renderer { get; set; }

	/// <summary>True while it plays its moving loop (moving, or pivoting on the spot). Synced.</summary>
	[Sync( SyncFlags.FromHost )] public bool Driving { get; set; }

	/// <summary>Which moving loop it plays (<see cref="MachineProfile.Gaits"/>: the Shagohod's drive, a walker's walk or run). Synced.</summary>
	[Sync( SyncFlags.FromHost )] public string Gait { get; set; } = MotionRoles.Run;

	/// <summary>How fast the moving loop plays (<see cref="MachineProfile.Playback"/>). Synced.</summary>
	[Sync( SyncFlags.FromHost )] public float DriveRate { get; set; } = 1f;

	/// <summary>True while its jets burn (a ram). Synced.</summary>
	[Sync( SyncFlags.FromHost )] public bool Boosting { get; set; }

	/// <summary>True when it can't drive here: it stands as a statue (the boss turns it and leaves out the ram). Synced.</summary>
	[Sync( SyncFlags.FromHost )] public bool Parked { get; set; }

	/// <summary>
	/// On a level with rails (<see cref="OpenWorld.Rails"/>): which it walks, -1 for none, and how far along it is, inches. It keeps to it
	/// whatever is in the way, stands for its attacks, and at the end goes on along one that begins there. Synced, as every
	/// machine lays the body along it.
	/// </summary>
	[Sync( SyncFlags.FromHost )] public int RailNumber { get; set; } = -1;
	[Sync( SyncFlags.FromHost )] public float RailAlong { get; set; }

	List<MapRail> rails;

	/// <summary>The rail it walks, or null.</summary>
	public MapRail Rail
	{
		get
		{
			if ( RailNumber < 0 ) return null;
			rails ??= MgsvMapStream.Of( Scene )?.World?.Rails;
			return rails is not null && RailNumber < rails.Count ? rails[RailNumber] : null;
		}
	}

	/// <summary>Whether it moves and turns the machine now (else the boss turns it as a statue).</summary>
	public bool Steers => Enabled && !Parked && profile is not null;

	/// <summary>The ram the boss started last (by its attack serial) is over: the boss ends the attack.</summary>
	public bool RamFinished( int serial ) => ramSerial == serial && ramOver;

	const float Metre = SoldierSettings.Metre;

	/// <summary>How many times harder than its usual braking it stops for something in its way.</summary>
	const float EmergencyBraking = 4f;

	MachineProfile profile;
	SurviveBoss boss;
	float yaw, speed;
	int gait;
	Vector3 home;
	bool checkedGround;
	TimeSince sinceStart;

	// Whom it goes for
	readonly List<GameObject> targets = new();
	GameObject target;
	Vector3? lastSeen;
	TimeSince sinceSeen;
	TimeUntil nextLook;

	// Wandering, and getting round what is in its way
	Vector3? leg;
	TimeUntil pause;
	float? detour;
	TimeUntil detourUntil, nextSearch;
	float stuck;
	string state = "";

	// The ram under way
	int ramSerial = -1;
	bool ramOver, charging;
	Vector3 ramAim;
	TimeSince sinceCharge;
	readonly HashSet<GameObject> rammed = new();

	protected override void OnStart()
	{
		profile = MachineProfiles.Find( ProfileSet );
		boss = GetComponent<SurviveBoss>();
		Renderer ??= GetComponent<SkinnedModelRenderer>();
		var forward = WorldRotation.Forward;
		yaw = MathF.Atan2( forward.y, forward.x ) * 180f / MathF.PI;
		home = WorldPosition;
		sinceStart = 0;
		if ( !IsProxy && profile is { Gaits.Length: > 0 } ) Gait = profile.Gaits[0].Role;
	}

	protected override void OnUpdate()
	{
		// Every client: the jets while it boosts (debug lines, as the other effects)
		if ( Boosting ) DrawJets();
		if ( !IsProxy && SoldierSettings.Debug ) DrawDebug();
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || profile is null ) return;
		// Its model (a chain's head) is gone: it stops where it is
		if ( !Renderer.IsValid() ) { Driving = false; Boosting = false; return; }
		if ( Rail is { } rail ) { FollowRail( rail, Time.Delta ); return; }
		if ( !checkedGround )
		{
			// Once it has settled where it was put: no ground under it, or no open ground round it, and it stays a statue
			if ( sinceStart < 0.5f ) return;
			checkedGround = true;
			home = WorldPosition;
			Parked = !CanDrive();
			if ( Parked ) Log.Info( $"{GameObject.Name}: no open ground to move on here; it stands as a statue" );
		}
		if ( Parked ) { Driving = false; Boosting = false; return; }

		float dt = Time.Delta;
		var attack = boss.IsValid() ? boss.Current : null;
		if ( attack is { Kind: AttackKind.Ram } && boss.CurrentTarget.IsValid() ) { Ram( attack, dt ); return; }
		if ( ramSerial >= 0 && !ramOver ) EndRam();
		Boosting = false;
		Look();

		float cruise = profile.DriveSpeed * Metre;
		if ( attack is { Kind: AttackKind.Taunt } )
		{
			// A show of force: it stands and plays it
			state = "taunting";
			Move( 0f, null, dt );
			return;
		}
		if ( profile.Walks && attack is not null ) { Attack( attack, dt ); return; }
		var aimAt = attack is not null && boss.CurrentTarget.IsValid() ? boss.CurrentTarget : target;
		if ( aimAt.IsValid() )
		{
			// Up to its stopping distance, then it faces them; it keeps going (slower) through a burst
			var at = aimAt.WorldPosition;
			float distance = Flat( at );
			bool close = distance <= profile.StopRange * Metre;
			// A walker runs at one far off
			bool run = profile.RunSpeed > 0 && distance > profile.RunBeyond * Metre;
			state = attack is not null ? "firing" : close ? "facing" : run ? "running at" : profile.Walks ? "walking at" : "driving at";
			Move( close ? 0f : attack is not null ? cruise * 0.6f : run ? profile.RunSpeed * Metre : cruise, at, dt );
			return;
		}
		if ( lastSeen is { } seen )
		{
			state = "searching";
			if ( Flat( seen ) < profile.StopRange * 0.5f * Metre || sinceSeen > 20f ) lastSeen = null;
			Move( cruise, seen, dt );
			return;
		}
		Wander( profile.Cruise * Metre, dt );
	}

	/// <summary>One step along its rail, whose height is the ground's.</summary>
	void FollowRail( MapRail rail, float dt )
	{
		Boosting = false;
		bool attacking = boss.IsValid() && boss.Current is not null;
		state = attacking ? "attacking on its rail" : "on its rail";
		float want = attacking ? 0 : RailPace, accel = ( want > speed ? profile.Acceleration : profile.Braking ) * Metre;
		speed = speed < want ? MathF.Min( want, speed + accel * dt ) : MathF.Max( want, speed - accel * dt );
		(RailNumber, RailAlong) = OnRails( rails, RailNumber, RailAlong + speed * dt );
		var (at, way) = Rail.At( RailAlong );
		WorldPosition = new Vector3( at.X, at.Y, at.Z );
		yaw = MathF.Atan2( way.Y, way.X ) * 180f / MathF.PI;
		WorldRotation = Rotation.FromYaw( yaw );
		Driving = speed > 0.1f * Metre;
		gait = profile.GaitFor( speed / Metre, gait );
		if ( gait < profile.Gaits.Length && Gait != profile.Gaits[gait].Role ) Gait = profile.Gaits[gait].Role;
		DriveRate = profile.Playback( speed / Metre, gait );
	}

	/// <summary>Inches a second on a rail: the pace of its own walk.</summary>
	float RailPace => PaceOf( profile );
	internal static float PaceOf( MachineProfile profile ) => profile is { Gaits.Length: > 0 } ? profile.Gaits[0].ClipSpeed * Metre : 0;

	/// <summary>Where one is that far along a rail: past its end on one that begins there, any of them when several do.</summary>
	internal static (int Rail, float Along) OnRails( List<MapRail> rails, int number, float along )
	{
		var rail = rails[number];
		if ( along < rail.Length ) return (number, along);
		var end = rail.At( rail.Length ).Place;
		var next = Enumerable.Range( 0, rails.Count ).Where( i => System.Numerics.Vector3.Distance( rails[i].At( 0 ).Place, end ) < 10 * Metre ).ToList();
		return next.Count == 0 ? (number, 0) : (next[Game.Random.Int( 0, next.Count - 1 )], along - rail.Length);
	}

	/// <summary>
	/// A walker's attack: it stands, turning to face its target through the windup (not for a stamp, felt all round, nor
	/// one that only turns as it walks);
	/// over an attack's root travel (<see cref="SurviveAttack.Travel"/>, baked in place) it goes straight ahead at the
	/// clip's own pace, steering a little at the target until the blow, stopped only by what is in its way.
	/// </summary>
	void Attack( SurviveAttack attack, float dt )
	{
		float t = boss.AttackTime;
		var victim = boss.CurrentTarget;
		bool aim = victim.IsValid() && t < attack.FirstHit - 0.3f && attack.Kind != AttackKind.Shockwave;
		if ( attack.Travel > 0 && t >= attack.TravelFrom / 60f && t < attack.TravelTo / 60f )
		{
			state = "lunging";
			float travel = attack.TravelSpeed * Metre;
			speed = travel;
			Move( travel, aim ? victim.WorldPosition : null, dt, true, victim );
			return;
		}
		state = "attacking";
		// The lunge is over: it stands where it took it (no sliding on)
		if ( attack.Travel > 0 ) speed = 0;
		// One that can't turn on the spot doesn't turn to face for it
		Move( 0f, aim && profile.TurnRadius <= 0 ? victim.WorldPosition : null, dt );
	}

	/// <summary>
	/// How near a point it must come to have reached it: 5 m, or for a walker a little more than its turning circle's
	/// radius at <paramref name="cruise"/> (inches a second) or its <see cref="MachineProfile.TurnRadius"/>, so it never circles a point it can't turn onto (wander legs only).
	/// </summary>
	float Arrival( float cruise ) => profile.Walks ? MathF.Max( 5f * Metre, 1.2f * MathF.Max( cruise / ( profile.TurnRate * MathF.PI / 180f ), profile.TurnRadius * Metre ) ) : 5f * Metre;

	/// <summary>Legs about where it was put: go to a point, pause, pick another.</summary>
	void Wander( float cruise, float dt )
	{
		if ( leg is { } goal && Flat( goal ) < Arrival( cruise ) ) { leg = null; pause = profile.WanderPause * Game.Random.Float( 0.75f, 1.5f ); }
		if ( pause > 0 ) { state = "pausing"; Move( 0f, null, dt ); return; }
		if ( leg is null )
		{
			// Ahead-ish of where it faces, pulled back toward home when it has strayed
			float heading = yaw + Game.Random.Float( -profile.WanderArc, profile.WanderArc );
			var point = WorldPosition + Rotation.FromYaw( heading ).Forward * profile.WanderLeg * Metre;
			float radius = profile.WanderRadius * Metre;
			if ( point.WithZ( 0 ).Distance( home.WithZ( 0 ) ) > radius ) point = home + ( point - home ).WithZ( 0 ).Normal * radius * 0.5f;
			leg = point;
		}
		state = "wandering";
		Move( cruise, leg, dt );
	}

	/// <summary>
	/// One step: turns toward <paramref name="toward"/> (or round what blocks the way), speeds up or slows down to
	/// <paramref name="want"/> inches a second, moves along its heading and onto the ground there. Returns false when
	/// the way ahead was shut. A charge (<paramref name="ram"/>) speeds up harder, turns less and takes no detours;
	/// <paramref name="ignore"/> (the one it rams) doesn't block it.
	/// </summary>
	bool Move( float want, Vector3? toward, float dt, bool ram = false, GameObject ignore = null )
	{
		float desired = toward is { } point && Flat( point ) > 1f ? Heading( point ) : yaw;
		float goal = desired;
		bool open = true;
		if ( want > 0 || speed > 1f )
		{
			// What is in its way: the heading it drives, then (out of a ram) headings to either side. It looks at least
			// as far ahead as it needs to stop in (a charge at 30 m/s needs about 14 m even braking hard)
			float stopping = speed * speed / ( 2f * profile.Braking * EmergencyBraking * Metre );
			float look = Front + MathF.Max( MathF.Max( speed, want * 0.5f ) * 1.2f, stopping ) + 3f * Metre;
			bool detouring = detour.HasValue && detourUntil > 0;
			if ( detouring ) desired = detour.Value;
			if ( Blocked( yaw, look, ignore ) )
			{
				open = false;
				// Round it: a heading to one side, slowly, as long as the hull's own length ahead is still clear. A detour
				// already found is kept while it stays open; a fresh search (up to 11 headings) waits a moment after one failed
				float? way = null;
				if ( !ram )
				{
					if ( detouring && !Blocked( detour.Value, look, null ) ) way = detour;
					else if ( nextSearch <= 0 && ( way = FindWay( goal, look ) ) is null ) nextSearch = 0.5f;
				}
				if ( way is { } heading )
				{
					if ( heading != detour || !detouring ) detourUntil = 2.5f;
					detour = heading;
					desired = heading;
					open = !Blocked( yaw, Front + 2f * Metre, ignore );
					want = MathF.Min( want, profile.DriveSpeed * 0.4f * Metre );
				}
			}
		}
		if ( !open ) want = 0;

		// Turning: on the move at its turn rate, standing (or nearly) at its pivot rate
		float rate = speed > 0.3f * profile.DriveSpeed * Metre ? profile.TurnRate : profile.PivotRate;
		if ( ram ) rate *= 0.4f;
		float delta = Angle( desired - yaw );
		bool circles = profile.TurnRadius > 0;
		// One that can't turn on the spot (a chain's head: its segments would fold into it) turns only as it walks, on
		// a circle no tighter than its turning radius
		if ( circles ) rate = MathF.Min( rate, speed / ( profile.TurnRadius * Metre ) * 180f / MathF.PI );
		float turn = Math.Clamp( delta, -rate * dt, rate * dt );
		yaw = Angle( yaw + turn );
		// It doesn't set off along a heading far from where it wants to go: it pivots first; one that can't creeps round
		if ( MathF.Abs( delta ) > 60f && !ram && !circles ) want = MathF.Min( want, profile.DriveSpeed * 0.25f * Metre );
		if ( circles && toward is not null && open && MathF.Abs( delta ) > 20f ) want = MathF.Max( want, profile.Cruise * 0.5f * Metre );

		// Slowing for something in its way, it brakes hard (out of a charge it would otherwise run on for 50 m)
		float accel = ( want > speed ? ( ram ? profile.Acceleration * 4f : profile.Acceleration ) : open ? profile.Braking : profile.Braking * EmergencyBraking ) * Metre;
		speed = speed < want ? MathF.Min( want, speed + accel * dt ) : MathF.Max( want, speed - accel * dt );

		var rotation = Rotation.FromYaw( yaw );
		// Never into what is in its way: with the way shut, a step that would bring its front up against it is not taken
		if ( !open && speed > 0.01f && Blocked( yaw, Front + speed * dt + 0.5f * Metre, ignore ) ) speed = 0;
		var next = WorldPosition + rotation.Forward * speed * dt;
		if ( speed > 0.01f )
		{
			if ( Ground( next ) is { } ground ) next = next.WithZ( ground );
			else { next = WorldPosition; speed = 0; open = false; }
		}
		WorldPosition = next;
		WorldRotation = rotation;

		// Progress: stuck long with somewhere to go, and it gives up driving
		bool moving = speed > 0.5f * Metre;
		stuck = !open && !moving && want == 0 && toward is not null ? stuck + dt : MathF.Max( 0f, stuck - dt );
		if ( stuck > 20f )
		{
			Parked = true;
			Log.Info( $"{GameObject.Name}: stuck for 20 s; it stands as a statue" );
		}

		Driving = moving || MathF.Abs( turn ) > 0.5f * dt;
		gait = profile.GaitFor( speed / Metre, gait );
		if ( gait < profile.Gaits.Length && Gait != profile.Gaits[gait].Role ) Gait = profile.Gaits[gait].Role;
		DriveRate = profile.Playback( speed / Metre, gait );
		return open;
	}

	/// <summary>The clearest heading near <paramref name="desired"/> whose way is open for <paramref name="look"/> inches, or null.</summary>
	float? FindWay( float desired, float look )
	{
		foreach ( float offset in new[] { 25f, -25f, 50f, -50f, 75f, -75f, 100f, -100f, 135f, -135f, 180f } )
		{
			float heading = Angle( desired + offset );
			if ( !Blocked( heading, look, null ) ) return heading;
		}
		return null;
	}

	/// <summary>
	/// Whether a box as wide as the hull, from its middle along <paramref name="heading"/> for <paramref name="length"/>
	/// inches, from a step's height up, meets anything solid (people don't count; NPCs do), or the ground at its end is
	/// gone or far below.
	/// </summary>
	bool Blocked( float heading, float length, GameObject ignore )
	{
		var bounds = Stance;
		float half = MathF.Max( bounds.Size.y * 0.45f, 2f * Metre );
		float top = Math.Clamp( bounds.Maxs.z * 0.7f, profile.Step * Metre + 2f * Metre, 6f * Metre );
		var box = new BBox( new Vector3( -Metre, -half, profile.Step * Metre + 0.3f * Metre ), new Vector3( Metre, half, top ) );
		var way = Rotation.FromYaw( heading );
		var from = WorldPosition;
		var to = from + way.Forward * length;
		var trace = Scene.Trace.Box( box, from, to ).Rotated( way ).IgnoreGameObjectHierarchy( GameObject );
		if ( ignore.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( ignore.Root );
		var result = trace.WithoutTags( "player", "playercontroller", "ragdoll", "trigger", "debris" ).Run();
		if ( result.Hit || result.StartedSolid ) return true;
		// The ground at the front's end of the way: gone, or a drop too deep
		return Ground( from + way.Forward * MathF.Max( length - Front * 0.5f, Metre ) ) is null;
	}

	/// <summary>The ground's height under <paramref name="point"/> within a step up and a drop down of where it stands; null when there is none.</summary>
	float? Ground( Vector3 point )
	{
		float z = WorldPosition.z;
		var from = point.WithZ( z + ( profile.Step + 1f ) * Metre );
		var to = point.WithZ( z - ( profile.Drop + 0.5f ) * Metre );
		var trace = Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "player", "playercontroller", "npc", "ragdoll", "trigger", "debris" ).Run();
		return trace.Hit && !trace.StartedSolid ? trace.HitPosition.z : null;
	}

	/// <summary>Ground under it, and in some direction open ground as far as its profile asks.</summary>
	bool CanDrive()
	{
		if ( Ground( WorldPosition ) is null ) return false;
		for ( int i = 0; i < 8; i++ )
			if ( !Blocked( yaw + i * 45f, Front + profile.OpenGround * Metre, null ) ) return true;
		return false;
	}

	/// <summary>Picks whom to go for: the nearest one of the player's side it sees within its sight range.</summary>
	void Look()
	{
		if ( nextLook > 0 ) return;
		nextLook = 0.5f;
		SurviveDamage.Targets( Scene, null, targets );
		GameObject best = null;
		float nearest = profile.SightRange * Metre;
		var eye = Eye;
		foreach ( var candidate in targets )
		{
			float distance = Flat( candidate.WorldPosition );
			if ( distance > nearest ) continue;
			if ( !SurviveDamage.Clear( Scene, eye, SurviveDamage.Middle( candidate ), GameObject, candidate ) ) continue;
			nearest = distance;
			best = candidate;
		}
		if ( best.IsValid() )
		{
			target = best;
			lastSeen = best.WorldPosition;
			sinceSeen = 0;
			leg = null;
		}
		else if ( target.IsValid() && sinceSeen > 3f ) target = null;
		if ( target.IsValid() && !BaseNpc.IsLiveTarget( target ) ) { target = null; lastSeen = null; }
	}

	/// <summary>
	/// The ram (<see cref="AttackKind.Ram"/>), as the boss started it: through its windup the jets light and it slows and
	/// lines up on the target; then it charges at where they stood at the attack's speed, turning only a little, until
	/// it has run past that spot, its time is up or something blocks it, hurting each one of the player's side its front
	/// meets once (never another monster) and throwing them aside.
	/// </summary>
	void Ram( SurviveAttack attack, float dt )
	{
		if ( boss.AttackSerial != ramSerial )
		{
			ramSerial = boss.AttackSerial;
			ramOver = false;
			charging = false;
			rammed.Clear();
		}
		if ( ramOver ) { Boosting = false; Move( 0f, null, dt ); return; }
		Boosting = true;
		var victim = boss.CurrentTarget;
		if ( !charging )
		{
			state = "ram: lining up";
			Move( profile.DriveSpeed * 0.3f * Metre, victim.WorldPosition, dt, false, victim );
			if ( boss.AttackTime < attack.Windup ) return;
			charging = true;
			sinceCharge = 0;
			ramAim = victim.WorldPosition;
		}

		state = "ram: charging";
		bool open = Move( attack.Speed * Metre, ramAim, dt, true, victim );
		HitAhead( attack );
		// Past the spot it aimed at (its front well beyond it), out of time, or stopped by a wall
		float along = Vector3.Dot( ( ramAim - WorldPosition ).WithZ( 0 ), WorldRotation.Forward );
		if ( along < -Front || sinceCharge > attack.Duration || !open ) EndRam();
	}

	void EndRam()
	{
		ramOver = true;
		charging = false;
		Boosting = false;
	}

	/// <summary>Everyone of the player's side in front of the hull (its width, the attack's reach ahead) is hurt once and thrown aside.</summary>
	void HitAhead( SurviveAttack attack )
	{
		var bounds = Stance;
		float half = bounds.Size.y * 0.5f + 0.5f * Metre;
		float reach = Front + attack.Reach * Metre;
		SurviveDamage.Targets( Scene, null, targets );
		foreach ( var victim in targets )
		{
			if ( rammed.Contains( victim ) ) continue;
			var local = WorldTransform.PointToLocal( victim.WorldPosition );
			if ( local.x < bounds.Mins.x || local.x > reach || MathF.Abs( local.y ) > half || local.z < -2f * Metre || local.z > bounds.Maxs.z ) continue;
			rammed.Add( victim );
			// Thrown to the side it was on and forward, from the hull's front
			var origin = WorldTransform.PointToWorld( new Vector3( MathF.Min( local.x - Metre, Front ), local.y * 0.5f, local.z ) );
			SurviveDamage.Deal( GameObject, victim, attack.Damage, origin, SurviveDamage.Middle( victim ), attack.Knockback );
		}
	}

	/// <summary>Jets as debug lines: a flickering flame back from each jet point, its length with the speed.</summary>
	void DrawJets()
	{
		if ( !Renderer.IsValid() || BossProfiles.Find( ProfileSet ) is not { } attacks ) return;
		foreach ( var attack in attacks )
		{
			if ( attack.Kind != AttackKind.Ram ) continue;
			for ( int i = 0; i < attack.Muzzles.Length; i++ )
			{
				if ( !SurviveGuns.Muzzle( Renderer, attack.Muzzles[i], out var at, out var way ) ) continue;
				float length = ( 3f + Game.Random.Float( 0f, 1.5f ) ) * Metre;
				DebugOverlay.Line( at, at + way * length, new Color( 1f, 0.55f, 0.15f, 0.9f ), 0f, default, false );
				DebugOverlay.Line( at, at + way * length * 0.5f, new Color( 1f, 0.95f, 0.7f, 0.95f ), 0f, default, false );
				DebugOverlay.Sphere( new Sphere( at, 0.5f * Metre ), new Color( 1f, 0.7f, 0.3f, 0.5f ), 0f, default, false );
			}
		}
	}

	void DrawDebug()
	{
		var text = $"{state}{( Parked ? " (statue)" : "" )} {speed / Metre:0.0} m/s";
		DebugOverlay.Text( WorldPosition + Vector3.Up * ( ( Renderer.IsValid() && Renderer.Model is not null ? Stance.Maxs.z : 200f ) + 20f ), text, 14f, TextFlag.Center, Color.White, 0f, false );
		if ( leg is { } goal ) DebugOverlay.Line( WorldPosition, goal, new Color( 0.4f, 0.8f, 1f, 0.5f ), 0f, default, false );
		if ( charging ) DebugOverlay.Sphere( new Sphere( ramAim, Metre ), Color.Red, 0f, default, false );
	}

	/// <summary>Its hull as it stands (its idle's box, <see cref="Resource.CharacterStances"/>), inches, its own space.</summary>
	BBox Stance => Resource.CharacterStances.Of( Renderer.IsValid() ? Renderer.Model : null );

	/// <summary>Inches from its origin to the front of its hull.</summary>
	float Front => MathF.Max( Stance.Maxs.x, Metre );

	/// <summary>Where it looks from: the front of its hull, two thirds of its height up.</summary>
	Vector3 Eye => WorldTransform.PointToWorld( new Vector3( Front * 0.8f, 0f, MathF.Max( ( Renderer.IsValid() && Renderer.Model is not null ? Stance.Maxs.z : 120f ) * 0.66f, 40f ) ) );

	float Flat( Vector3 point ) => WorldPosition.WithZ( 0 ).Distance( point.WithZ( 0 ) );

	float Heading( Vector3 point )
	{
		var flat = ( point - WorldPosition ).WithZ( 0 );
		return MathF.Atan2( flat.y, flat.x ) * 180f / MathF.PI;
	}

	/// <summary>An angle wrapped to -180..180 degrees.</summary>
	static float Angle( float degrees )
	{
		degrees %= 360f;
		if ( degrees > 180f ) degrees -= 360f;
		if ( degrees < -180f ) degrees += 360f;
		return degrees;
	}
}
