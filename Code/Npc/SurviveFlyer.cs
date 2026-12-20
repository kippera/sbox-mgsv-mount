using FoxEngine.Formats;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// Flies one of Survive's flying creatures (stage 3c) by its <see cref="FlyerProfile"/>: the Siren camera (a
/// <see cref="SurviveWanderer"/>) and Aerial (a statue with a <see cref="SurviveBoss"/>). Their clips are baked as stored,
/// the body about the model's origin, so the flyer holds the origin a hover height above whatever is under it (a ray
/// down), and below any ceiling over it (a ray up) by the body's own reach. It flies straight, never on the navigation
/// mesh, sweeping a box as big as the body ahead of it for walls and other NPCs and trying headings to either side
/// when one is in its way; it speeds up, slows down and turns smoothly, and bobs gently.
/// <list type="bullet">
/// <item>A watcher (the Siren camera) patrols points about where it was put, a new height for each leg. Curious, it
/// drifts over to what it noticed; watching someone (the wanderer's <see cref="SurviveWanderer.Watching"/>), it keeps
/// facing them and follows them at a distance, while the wanderer sounds its alarm and fires. It turns to whatever the
/// wanderer turns to (<see cref="Face"/>).</item>
/// <item>A circler (Aerial) circles where it was put, high. Seeing someone, it circles them facing them (its frost
/// breath and icicles reach from up there), and every few seconds swoops down and in to pierce them with a tentacle,
/// pitching its body down to aim it, then climbs again. Its attacks are the boss's: the flyer only takes it where they
/// reach, and faces their target.</item>
/// </list>
/// With no room to fly about where it is put (a ceiling too low for its body, or walls all round), it hovers where it
/// is, turning only, still kept off the floor and under the ceiling. Host only; <see cref="Busy"/> is synced for the
/// busier hover loop.
/// </summary>
[Title( "Survive Flyer" ), Category( "Metal Gear Survive" ), Icon( "flight" )]
public sealed class SurviveFlyer : Component
{
	/// <summary>The motion set whose <see cref="FlyerProfiles"/> entry it flies by ("ssd_sirencamera", "ssd_aerial").</summary>
	[Property] public string ProfileSet { get; set; }

	/// <summary>Its model (its size gives the box it traces with).</summary>
	[Property] public SkinnedModelRenderer Renderer { get; set; }

	/// <summary>True while it is after someone or flying fast: the busier hover loop plays. Synced.</summary>
	[Sync( SyncFlags.FromHost )] public bool Busy { get; set; }

	/// <summary>True when there is no room to fly about here: it hovers in place. Synced.</summary>
	[Sync( SyncFlags.FromHost )] public bool Cramped { get; set; }

	/// <summary>Whether it flies and turns the body now (the boss leaves the turning to it).</summary>
	public bool Steers => Enabled && profile is not null;

	/// <summary>Its profile (null when its set doesn't fly).</summary>
	public FlyerProfile Profile => profile;

	const float Metre = SoldierSettings.Metre;

	FlyerProfile profile;
	SurviveWanderer wanderer;
	SurviveBoss boss;
	Vector3 home, velocity;
	float yaw, pitch, baseZ, hover, bobPhase;
	bool started;
	TimeSince sinceStart;
	string state = "";

	// Where to look (from the wanderer's turns), for a moment
	Vector3? lookPoint;
	TimeSince sinceLook;

	// Patrol
	Vector3? leg;
	TimeUntil pause;
	float? detour;
	TimeUntil detourUntil;
	float stuck;

	// A circler's target, its swoops and the circle's way round
	readonly List<GameObject> targets = new();
	GameObject target;
	TimeSince sinceSeen;
	TimeUntil nextLook, nextSwoop;
	bool swooping;
	TimeSince sinceSwoop;
	int pierceSerial = -1;
	float circleSide = 1f;

	/// <summary>Turns it toward <paramref name="point"/> for the next moment (the wanderer's turns); true once it faces it within <paramref name="within"/> degrees.</summary>
	public bool Face( Vector3 point, float within )
	{
		lookPoint = point;
		sinceLook = 0;
		var flat = ( point - WorldPosition ).WithZ( 0 );
		if ( flat.LengthSquared < 1f ) return true;
		return MathF.Abs( Angle( Heading( point ) - yaw ) ) <= within;
	}

	protected override void OnStart()
	{
		profile = FlyerProfiles.Find( ProfileSet );
		wanderer = GetComponent<SurviveWanderer>();
		boss = GetComponent<SurviveBoss>();
		Renderer ??= GetComponent<SkinnedModelRenderer>();
		var forward = WorldRotation.Forward;
		yaw = MathF.Atan2( forward.y, forward.x ) * 180f / MathF.PI;
		home = WorldPosition;
		baseZ = WorldPosition.z;
		bobPhase = Game.Random.Float( 0f, MathF.PI * 2f );
		circleSide = Game.Random.Float( 0f, 1f ) < 0.5f ? -1f : 1f;
		sinceStart = 0;
		if ( profile is not null ) hover = Game.Random.Float( profile.HoverLow, profile.HoverHigh );
		// A circler looks someone over a moment before its first swoop
		nextSwoop = 3f;
	}

	protected override void OnUpdate()
	{
		if ( !IsProxy && SoldierSettings.Debug && profile is not null ) DrawDebug();
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || profile is null ) return;
		float dt = Time.Delta;
		if ( dt <= 0 ) return;
		if ( !started )
		{
			// Once it has settled where it was put: is there room to fly about here?
			if ( sinceStart < 0.2f ) return;
			started = true;
			home = WorldPosition;
			baseZ = WorldPosition.z;
			Cramped = !Roomy();
			if ( Cramped ) Log.Info( $"{GameObject.Name}: no room to fly about here; it hovers in place" );
		}

		Vector3? goal = null;
		Vector3? facing = null;
		float want = 0f, stopAt = Metre;
		float height = hover;
		float aimPitch = 0f;

		if ( wanderer.IsValid() ) Watch( ref goal, ref facing, ref want, ref stopAt );
		else Circle( ref goal, ref facing, ref want, ref stopAt, ref height, ref aimPitch );
		if ( lookPoint is { } look && sinceLook < 0.4f ) facing = look;
		if ( Cramped ) { goal = null; want = 0f; }

		Fly( goal, facing, want, stopAt, height, aimPitch, dt );
	}

	/// <summary>A watcher: follows whoever it watches at a distance, drifts to what it noticed, else patrols.</summary>
	void Watch( ref Vector3? goal, ref Vector3? facing, ref float want, ref float stopAt )
	{
		var quarry = wanderer.Watching ? wanderer.Quarry : null;
		if ( quarry.IsValid() )
		{
			// A point FollowDistance off them on its own side; it holds within the slack
			var from = ( WorldPosition - quarry.WorldPosition ).WithZ( 0 );
			if ( from.LengthSquared < 1f ) from = -WorldRotation.Forward.WithZ( 0 );
			float distance = from.Length;
			float follow = profile.FollowDistance * Metre;
			facing = quarry.WorldPosition;
			Busy = true;
			if ( MathF.Abs( distance - follow ) <= profile.FollowSlack * Metre ) { state = "watching"; return; }
			state = distance > follow ? "following" : "backing off";
			goal = quarry.WorldPosition + from.Normal * follow;
			want = profile.Fast * Metre;
			stopAt = 0.5f * Metre;
			leg = null;
			return;
		}
		Busy = false;
		if ( wanderer.InterestPoint is { } point )
		{
			state = "drifting over";
			goal = point;
			want = ( profile.Cruise + profile.Fast ) * 0.5f * Metre;
			stopAt = 4f * Metre;
			leg = null;
			return;
		}
		Patrol( ref goal, ref want, ref stopAt, profile.Cruise );
	}

	/// <summary>Patrol legs about home: fly to a point, pause, pick another (and a new height).</summary>
	void Patrol( ref Vector3? goal, ref float want, ref float stopAt, float pace )
	{
		if ( leg is { } at && Flat( at ) < 1.5f * Metre ) { leg = null; pause = profile.PatrolPause * Game.Random.Float( 0.6f, 1.5f ); }
		if ( pause > 0 ) { state = "pausing"; return; }
		if ( leg is null )
		{
			float radius = profile.PatrolRadius * Metre;
			float angle = Game.Random.Float( 0f, MathF.PI * 2f );
			float r = radius * MathF.Sqrt( Game.Random.Float( 0.15f, 1f ) );
			leg = home + new Vector3( MathF.Cos( angle ) * r, MathF.Sin( angle ) * r, 0f );
			hover = Game.Random.Float( profile.HoverLow, profile.HoverHigh );
		}
		state = "patrolling";
		goal = leg;
		want = pace * Metre;
		stopAt = Metre;
	}

	/// <summary>A circler: circles home high; seeing someone, circles them facing them and swoops in now and then.</summary>
	void Circle( ref Vector3? goal, ref Vector3? facing, ref float want, ref float stopAt, ref float height, ref float aimPitch )
	{
		Look();
		var attack = boss.IsValid() ? boss.Current : null;
		var victim = attack is not null && boss.CurrentTarget.IsValid() ? boss.CurrentTarget : target;
		if ( attack is { Kind: AttackKind.Line } ) pierceSerial = boss.AttackSerial;

		if ( !victim.IsValid() )
		{
			swooping = false;
			Busy = false;
			state = "circling";
			goal = OnCircle( home );
			want = profile.Cruise * Metre;
			stopAt = 0.5f * Metre;
			return;
		}

		Busy = true;
		facing = victim.WorldPosition;
		// The tentacle shoots out about 2 m below the body: pitched down, it points at their middle
		if ( attack is { Kind: AttackKind.Line } )
		{
			var aim = SurviveDamage.Middle( victim );
			float drop = WorldPosition.z - 2f * Metre - aim.z;
			aimPitch = Math.Clamp( MathF.Atan2( drop, MathF.Max( Flat( aim ), Metre ) ) * 180f / MathF.PI, 0f, 40f );
		}
		if ( attack is not null && attack.Kind != AttackKind.Line && !swooping )
		{
			// A breath or icicles: it hangs where it is and faces them
			state = "attacking";
			return;
		}

		if ( !swooping && nextSwoop <= 0 && !Cramped )
		{
			swooping = true;
			sinceSwoop = 0;
			pierceSerial = -1;
		}
		if ( swooping )
		{
			// Down and in to where the tentacle reaches; over once the pierce it swooped for is done, or it takes too long
			bool pierced = pierceSerial >= 0 && attack is null;
			if ( pierced || sinceSwoop > profile.SwoopTime )
			{
				swooping = false;
				nextSwoop = profile.SwoopEvery * Game.Random.Float( 0.8f, 1.3f );
			}
			else
			{
				state = attack is not null ? "piercing" : "swooping";
				height = profile.SwoopHeight;
				var from = ( WorldPosition - victim.WorldPosition ).WithZ( 0 );
				if ( from.LengthSquared < 1f ) from = -WorldRotation.Forward.WithZ( 0 );
				goal = victim.WorldPosition + from.Normal * profile.SwoopDistance * Metre;
				want = attack is not null ? profile.Cruise * 0.5f * Metre : profile.Fast * Metre;
				stopAt = Metre;
				return;
			}
		}
		state = "circling them";
		goal = OnCircle( victim.WorldPosition );
		want = profile.Cruise * Metre;
		stopAt = 0.5f * Metre;
	}

	/// <summary>A point a little further round the circle about <paramref name="centre"/> than it is now (its way round).</summary>
	Vector3 OnCircle( Vector3 centre )
	{
		var from = ( WorldPosition - centre ).WithZ( 0 );
		float angle = from.LengthSquared > 1f ? MathF.Atan2( from.y, from.x ) : yaw * MathF.PI / 180f;
		angle += circleSide * 0.45f;
		float radius = profile.CircleRadius * Metre;
		return centre.WithZ( WorldPosition.z ) + new Vector3( MathF.Cos( angle ) * radius, MathF.Sin( angle ) * radius, 0f );
	}

	/// <summary>A circler picks whom to go for: the nearest one of the player's side it sees within its sight range.</summary>
	void Look()
	{
		if ( nextLook > 0 ) return;
		nextLook = 0.5f;
		SurviveDamage.Targets( Scene, null, targets );
		GameObject best = null;
		float nearest = profile.SightRange * Metre;
		foreach ( var candidate in targets )
		{
			float distance = WorldPosition.Distance( candidate.WorldPosition );
			if ( distance > nearest ) continue;
			if ( !SurviveDamage.Clear( Scene, WorldPosition, SurviveDamage.Middle( candidate ), GameObject, candidate ) ) continue;
			nearest = distance;
			best = candidate;
		}
		if ( best.IsValid() ) { target = best; sinceSeen = 0; }
		else if ( target.IsValid() && sinceSeen > 4f ) target = null;
		if ( target.IsValid() && !BaseNpc.IsLiveTarget( target ) ) target = null;
	}

	/// <summary>
	/// One step: toward <paramref name="goal"/> at up to <paramref name="want"/> inches a second (round what is in the
	/// way), turning to <paramref name="facing"/> (else the way it flies), at its hover <paramref name="height"/> above
	/// the ground and under any ceiling, bobbing, pitched by <paramref name="aimPitch"/> (or leaning into its speed).
	/// </summary>
	void Fly( Vector3? goal, Vector3? facing, float want, float stopAt, float height, float aimPitch, float dt )
	{
		var position = WorldPosition.WithZ( baseZ );
		var desired = Vector3.Zero;
		if ( goal is { } point )
		{
			var flat = ( point - position ).WithZ( 0 );
			float distance = flat.Length;
			if ( distance > stopAt )
			{
				// Slowing as it comes in, so it doesn't overshoot
				float pace = MathF.Min( want, MathF.Sqrt( 2f * profile.Acceleration * Metre * ( distance - stopAt ) ) );
				float heading = MathF.Atan2( flat.y, flat.x ) * 180f / MathF.PI;
				float look = MathF.Max( velocity.Length * 1.2f, 1.5f * Metre ) + Half;
				bool detouring = detour.HasValue && detourUntil > 0;
				if ( Blocked( heading, look ) )
				{
					float? way = detouring && !Blocked( detour.Value, look ) ? detour : FindWay( heading, look );
					if ( way is { } side )
					{
						if ( way != detour || !detouring ) detourUntil = 2f;
						detour = side;
						heading = side;
						pace = MathF.Min( pace, want * 0.6f );
					}
					else pace = 0f;
				}
				else if ( detouring && !Blocked( detour.Value, look ) ) heading = detour.Value;
				desired = Rotation.FromYaw( heading ).Forward * pace;
			}
		}

		// Speeding up and slowing down smoothly (a change of way becomes a curve)
		var change = desired - velocity;
		float most = profile.Acceleration * Metre * dt;
		velocity += change.Length > most ? change.Normal * most : change;
		// Never into a wall: what the step would meet stops it
		if ( velocity.Length > 1f && Blocked( MathF.Atan2( velocity.y, velocity.x ) * 180f / MathF.PI, velocity.Length * dt + Half ) ) velocity = Vector3.Zero;
		var next = position + velocity * dt;

		// Height: the hover above the ground under the next spot, under any ceiling by the body's reach above
		float target = HoverZ( next, height );
		float climb = MathF.Max( profile.Fast, 2f ) * 0.6f * Metre * dt;
		baseZ = target > baseZ ? MathF.Min( target, baseZ + climb ) : MathF.Max( target, baseZ - climb );
		next = next.WithZ( baseZ );

		// Stuck with somewhere to go: it gives the leg up (a patrol picks another)
		bool moving = velocity.Length > 0.3f * Metre;
		stuck = goal is not null && want > 0 && !moving ? stuck + dt : 0f;
		if ( stuck > 3f ) { leg = null; detour = null; stuck = 0f; }

		// Turning: to what it faces, else the way it flies
		float wantYaw = yaw;
		if ( facing is { } face && ( face - next ).WithZ( 0 ).LengthSquared > 1f ) wantYaw = Heading( face );
		else if ( moving ) wantYaw = MathF.Atan2( velocity.y, velocity.x ) * 180f / MathF.PI;
		float delta = Angle( wantYaw - yaw );
		float turn = profile.TurnRate * dt * Math.Clamp( MathF.Abs( delta ) / 20f, 0.25f, 1f );
		yaw = Angle( yaw + Math.Clamp( delta, -turn, turn ) );

		// Leaning into its speed along its front, or aimed down for a pierce
		float forwardSpeed = Vector3.Dot( velocity, Rotation.FromYaw( yaw ).Forward );
		float wantPitch = aimPitch > 0 ? aimPitch : Math.Clamp( forwardSpeed / ( MathF.Max( profile.Fast, 1f ) * Metre ), -1f, 1f ) * 8f;
		pitch = pitch.LerpTo( wantPitch, MathF.Min( 1f, dt * 3f ) );

		float bob = profile.Bob * Metre * MathF.Sin( bobPhase + Time.Now * MathF.PI * 2f / MathF.Max( profile.BobPeriod, 0.1f ) );
		WorldPosition = next + Vector3.Up * bob;
		WorldRotation = Rotation.From( pitch, yaw, 0f );
	}

	/// <summary>Where its origin should be over <paramref name="point"/>: <paramref name="height"/> above the ground, kept under the ceiling.</summary>
	float HoverZ( Vector3 point, float height )
	{
		float below = profile.Below * Metre, above = profile.Above * Metre;
		var start = point.WithZ( baseZ + 0.5f * Metre );
		float ground = Ray( start, start + Vector3.Down * ( height * Metre + below + 60f * Metre ) ) is { } floor ? floor.z : baseZ - height * Metre;
		float z = ground + height * Metre;
		// Under a ceiling: the head (or the wings) stays below it, even if that brings the body down to the floor
		var up = point.WithZ( MathF.Max( ground + 0.3f * Metre, MathF.Min( baseZ, z ) ) );
		if ( Ray( up, point.WithZ( z + above + Metre ) ) is { } ceiling )
			z = MathF.Max( MathF.Min( z, ceiling.z - above - 0.2f * Metre ), ground + MathF.Min( below, 0.3f * Metre ) );
		return z;
	}

	/// <summary>Where a ray from <paramref name="from"/> to <paramref name="to"/> meets the world (people, NPCs and debris don't count).</summary>
	Vector3? Ray( Vector3 from, Vector3 to )
	{
		var trace = Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "player", "playercontroller", "npc", "ragdoll", "trigger", "debris" ).Run();
		return trace.Hit && !trace.StartedSolid ? trace.HitPosition : null;
	}

	/// <summary>The clearest heading near <paramref name="desired"/> whose way is open for <paramref name="look"/> inches, or null.</summary>
	float? FindWay( float desired, float look )
	{
		foreach ( float offset in new[] { 30f, -30f, 60f, -60f, 90f, -90f, 135f, -135f } )
		{
			float heading = Angle( desired + offset );
			if ( !Blocked( heading, look ) ) return heading;
		}
		return null;
	}

	/// <summary>Half the body's width (the box it flies with), inches.</summary>
	float Half => Math.Clamp( ( ( Renderer?.Model is { } m ? FoxEngine.Resource.CharacterStances.Of( m ).Size.y : 40f ) ) * 0.25f, 0.4f * Metre, 3f * Metre );

	/// <summary>
	/// Whether a box as wide as the body and as tall as its middle (from part way down its reach below to most of its reach
	/// above) meets anything solid along <paramref name="heading"/> for <paramref name="length"/> inches (people don't count).
	/// </summary>
	bool Blocked( float heading, float length )
	{
		float half = Half;
		var box = new BBox( new Vector3( -half * 0.5f, -half, -profile.Below * 0.5f * Metre ), new Vector3( half * 0.5f, half, profile.Above * 0.8f * Metre ) );
		var way = Rotation.FromYaw( heading );
		var from = WorldPosition.WithZ( baseZ );
		var result = Scene.Trace.Box( box, from, from + way.Forward * length ).Rotated( way ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "player", "playercontroller", "ragdoll", "trigger", "debris" ).Run();
		return result.Hit || result.StartedSolid;
	}

	/// <summary>Room to fly about: floor to ceiling for its body, and in some direction a clear way half its patrol (or circle) out.</summary>
	bool Roomy()
	{
		var start = WorldPosition + Vector3.Up * 0.5f * Metre;
		float ground = Ray( start, start + Vector3.Down * 80f * Metre ) is { } floor ? floor.z : WorldPosition.z;
		var from = WorldPosition.WithZ( MathF.Max( WorldPosition.z, ground + 0.5f * Metre ) );
		if ( Ray( from, from.WithZ( ground + profile.OpenRoom * Metre ) ) is not null ) return false;
		float reach = MathF.Max( profile.PatrolRadius, profile.CircleRadius ) * 0.5f * Metre;
		for ( int i = 0; i < 8; i++ )
			if ( !Blocked( yaw + i * 45f, reach ) ) return true;
		return false;
	}

	void DrawDebug()
	{
		var text = $"{state}{( Cramped ? " (in place)" : "" )} {velocity.Length / Metre:0.0} m/s, hover {hover:0.0} m";
		DebugOverlay.Text( WorldPosition + Vector3.Up * ( profile.Above + 0.5f ) * Metre, text, 14f, TextFlag.Center, Color.White, 0f, false );
		if ( leg is { } at ) DebugOverlay.Line( WorldPosition, at.WithZ( WorldPosition.z ), new Color( 0.4f, 0.8f, 1f, 0.5f ), 0f, default, false );
	}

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
