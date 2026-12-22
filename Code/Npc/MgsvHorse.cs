using FoxEngine.Formats;
using FoxEngine.Resource;

namespace FoxEngine.Npc;

/// <summary>
/// Rides D-Horse (stage 6), next to the <see cref="MgsvVehicleDrive"/> that seats the rider. The game moves its horse in
/// the executable, so this is ours, paced by the horse's own clips (TppHorse2_layers.mtar, set "tpp_dhorse", baked in
/// place by <see cref="VehicleLoader"/>) and as the game rides it:
/// <list type="bullet">
/// <item>The stick steers where the view looks: the horse turns that way at a rate that falls with its pace (it turns on
/// the spot from a stand) and goes. Its own pace is the canter (6.3 m/s); Duck walks it (1.7 m/s), Run gallops it
/// (14.5 m/s, the clip's own). Let go and it slows to a stand.</item>
/// <item>Jump at a trot or faster clears about a metre (adsn_gllp_jmp1m). Reload rears it up with a whinny (adsn_whiii);
/// secondary fire, standing, and it leaves a dropping (adsn_dung_st). Standing a while it shifts and snorts (idl_2, idl_3).</item>
/// <item>Its legs hold it up as a walker's do (a spring on the ground under it); its body collides as what is above its
/// knees, kept upright.</item>
/// <item>Every machine plays the clip for the synced gait at the rate that keeps its hooves with the ground, and posts
/// what the clip's motion events mark as SoundTppAnimal.lua sets the game's animals up: hooves (sfx_m_Anml_Foot_Grd_* for
/// the hind, sfx_m_Anml_Arm_Grd_* for the fore) through anml_type_switch hrs_sdl and anml_foot_switch, the ground's
/// symbol and the gait (SOILA_Tr, ROCKAW_Gp, ..._jp landing); the saddle's rattle (sfx_m_Anml_Rtl_Suit, anml_suit_switch);
/// and the breaths, snorts and whinnies the clips post outright (se_b_hrs).</item>
/// <item>Killed, it goes down (adsn_dam_ded_st) and stays down.</item>
/// </list>
/// </summary>
public sealed class MgsvHorse : Component
{
	/// <summary>Paces, metres a second: walk, trot, canter (its own), gallop.</summary>
	[Property, Group( "Ride" )] public float WalkSpeed { get; set; } = 1.7f;
	[Property, Group( "Ride" )] public float TrotSpeed { get; set; } = 4f;
	[Property, Group( "Ride" )] public float CanterSpeed { get; set; } = 6.34f;
	[Property, Group( "Ride" )] public float GallopSpeed { get; set; } = 14.48f;
	/// <summary>Turn rate, degrees a second, at a stand and flat out.</summary>
	[Property, Group( "Ride" )] public float TurnRate { get; set; } = 110f;
	[Property, Group( "Ride" )] public float GallopTurnRate { get; set; } = 55f;
	/// <summary>Speeding up and slowing down, metres a second squared.</summary>
	[Property, Group( "Ride" )] public float Acceleration { get; set; } = 4.5f;
	[Property, Group( "Ride" )] public float Braking { get; set; } = 7f;
	/// <summary>The jump's height, metres.</summary>
	[Property, Group( "Ride" )] public float JumpHeight { get; set; } = 1.1f;

	/// <summary>Its hooves' and saddle's sound class (anml_type_switch): hrs_sdl, D-Horse saddled; hrs_vol the other horse.</summary>
	[Property, Group( "Sounds" )] public string HoofClass { get; set; } = "hrs_sdl";

	/// <summary>What rides its bones (the saddle seat): each set at its place from the bone every frame.</summary>
	[Property, Group( "Pieces" )] public List<GameObject> Pieces { get; set; } = new();
	[Property, Group( "Pieces" )] public List<string> PieceBones { get; set; } = new();
	[Property, Group( "Pieces" )] public List<global::Transform> PiecePlaces { get; set; } = new();

	/// <summary>The gait the host picked (a clip name, <see cref="HorseRoles"/>), the rate it plays at, and when it began.</summary>
	[Sync( SyncFlags.FromHost )] public string Gait { get; private set; } = HorseRoles.Idle;
	[Sync( SyncFlags.FromHost )] public float GaitRate { get; private set; } = 1f;
	/// <summary>Counts every one-shot (a rear, a jump) so the same one twice restarts.</summary>
	[Sync( SyncFlags.FromHost )] public int ActNumber { get; private set; }
	public bool Grounded { get; private set; }

	const float Metre = SoldierSettings.Metre;

	SkinnedModelRenderer renderer;
	VehicleLoader.Rig rig;
	float compression, airTime, speedWanted;
	string act;
	float actLeft, standing;
	bool fallen;

	protected override void OnStart()
	{
		renderer = GetComponent<SkinnedModelRenderer>();
		rig = VehicleLoader.RigOf( renderer?.Model );
	}

	const float Reach = 40f;
	const float Sag = 5f;

	float Length( string clip ) => rig is not null && rig.ClipLengths.TryGetValue( clip, out var l ) ? l : 2f;

	void Act( string clip )
	{
		act = clip;
		actLeft = Length( clip );
		ActNumber++;
	}

	/// <summary>
	/// Host, each physics step. <paramref name="ridden"/>: someone's in the saddle; <paramref name="forward"/> and
	/// <paramref name="side"/> (left positive) the stick, <paramref name="view"/> the point the view looks at (the stick
	/// steers from its heading); <paramref name="gallop"/> Run, <paramref name="walk"/> Duck, <paramref name="jump"/>,
	/// <paramref name="rear"/> (Reload), <paramref name="dung"/> (secondary fire).
	/// </summary>
	public void Ride( PhysicsBody physics, float dt, bool ridden, bool dead, float forward, float side, Vector3? view, bool gallop, bool walk, bool jump, bool rear, bool dung )
	{
		var body = GetComponent<Rigidbody>();
		float mass = physics.Mass;
		float gravity = Scene.PhysicsWorld.Gravity.Length * MathF.Max( body?.GravityScale ?? 1f, 0f );

		// Legs: a spring holding its hooves on the ground below
		var from = WorldPosition + Vector3.Up * Reach;
		var trace = Scene.Trace.Ray( from, from - Vector3.Up * ( Reach + Sag + 30f ) ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "ragdoll", "debris", "npc" ).Run();
		bool wasGrounded = Grounded;
		Grounded = trace.Hit;
		if ( trace.Hit )
		{
			float squeeze = Reach + Sag - trace.Distance;
			float closing = ( squeeze - compression ) / dt;
			compression = squeeze;
			float stiffness = mass * gravity / Sag;
			float damping = 2f * 0.9f * MathF.Sqrt( stiffness * mass );
			physics.ApplyForce( Vector3.Up * MathF.Max( 0f, stiffness * squeeze + damping * closing ) );
			if ( !wasGrounded && airTime > 0.3f ) Landed();
			airTime = 0f;
		}
		else
		{
			compression = 0f;
			airTime += dt;
		}

		var level = physics.Velocity.WithZ( 0f );
		var heading = WorldRotation.Forward.WithZ( 0f ).Normal;
		float speed = level.Dot( heading ) / Metre;

		if ( dead )
		{
			// Down: it slides to a stop where it fell
			if ( !fallen ) { fallen = true; Act( HorseRoles.Fall ); }
			physics.AngularVelocity = Vector3.Zero;
			if ( Grounded ) physics.ApplyForce( -level / MathF.Max( dt, 1e-3f ) * mass * 0.1f );
			actLeft -= dt;
			Gait = actLeft > 0f ? HorseRoles.Fall : HorseRoles.Down;
			GaitRate = 1f;
			return;
		}

		// Its acts: a rear, a dropping, a jump; while one plays it doesn't take the reins
		if ( actLeft > 0f ) actLeft -= dt;
		bool busy = actLeft > 0f && act is HorseRoles.Rear or HorseRoles.Dung;
		if ( !busy && ridden )
		{
			if ( rear && MathF.Abs( speed ) < 1.5f ) Act( HorseRoles.Rear );
			else if ( dung && MathF.Abs( speed ) < 0.5f ) Act( HorseRoles.Dung );
			else if ( jump && Grounded && speed > TrotSpeed * 0.8f && ( actLeft <= 0f || act != HorseRoles.Jump ) )
			{
				Act( HorseRoles.Jump );
				physics.Velocity += Vector3.Up * MathF.Sqrt( 2f * gravity * JumpHeight * Metre );
			}
			busy = actLeft > 0f && act is HorseRoles.Rear or HorseRoles.Dung;
		}

		// Where the stick points from the view's heading, and how fast
		var stick = new Vector2( forward, side );
		bool going = ridden && !busy && stick.Length > 0.1f;
		float turnRate = MathX.Lerp( TurnRate, GallopTurnRate, Math.Clamp( speed / GallopSpeed, 0f, 1f ) );
		float yawRate = 0f, offAngle = 0f;
		if ( going && view is { } point )
		{
			var look = ( point - WorldPosition ).WithZ( 0f );
			float viewYaw = look.Length > 1f ? MathF.Atan2( look.y, look.x ).RadianToDegree() : WorldRotation.Yaw();
			float want = viewYaw + MathF.Atan2( stick.y, stick.x ).RadianToDegree();
			offAngle = MathX.DeltaDegrees( WorldRotation.Yaw(), want );
			yawRate = Math.Clamp( offAngle * 3f, -turnRate, turnRate );
		}
		physics.AngularVelocity = new Vector3( 0f, 0f, yawRate.DegreeToRadian() );

		// Pace: faced well round toward where it's asked, it goes; across or away, it turns first
		float pace = gallop ? GallopSpeed : walk ? WalkSpeed : CanterSpeed;
		float facing = MathF.Abs( offAngle );
		speedWanted = going ? pace * Math.Clamp( stick.Length, 0f, 1f ) * ( facing < 60f ? 1f : facing < 110f ? 0.35f : 0f ) : 0f;
		if ( Grounded )
		{
			float change = speedWanted - speed;
			float most = ( change < 0f ? Braking : Acceleration * ( speed > CanterSpeed ? 0.7f : 1f ) ) * dt;
			change = Math.Clamp( change, -most, most );
			// Along its heading only: a horse doesn't slide sideways
			var sideways = level - heading * level.Dot( heading );
			var push = heading * change * Metre / dt - sideways / dt * 0.8f;
			physics.ApplyForce( push * mass );
		}

		// The clip
		standing = MathF.Abs( speed ) < 0.3f && !going ? standing + dt : 0f;
		if ( standing > 9f && actLeft <= 0f && ridden ) { standing = 0f; Act( Game.Random.Int( 0, 1 ) == 0 ? HorseRoles.Idle2 : HorseRoles.Idle3 ); }
		if ( actLeft > 0f && act is not null && ( act != HorseRoles.Idle2 && act != HorseRoles.Idle3 || !going ) )
		{
			Gait = act;
			GaitRate = 1f;
			return;
		}
		PickGait( speed, yawRate );
	}

	void PickGait( float speed, float yawRate )
	{
		string gait;
		float clipSpeed;
		bool left = yawRate > 25f, right = yawRate < -25f;
		if ( speed < -0.2f ) { gait = HorseRoles.WalkBack; clipSpeed = 0.65f; }
		else if ( speed < 0.3f )
		{
			// Turning on the spot steps round; standing still, the idle
			if ( MathF.Abs( yawRate ) > 15f ) { gait = yawRate > 0f ? HorseRoles.TurnLeft : HorseRoles.TurnRight; clipSpeed = 0f; }
			else { gait = HorseRoles.Idle; clipSpeed = 0f; }
		}
		else if ( speed < ( WalkSpeed + TrotSpeed ) * 0.5f ) { gait = HorseRoles.Walk; clipSpeed = WalkSpeed; }
		else if ( speed < ( TrotSpeed + CanterSpeed ) * 0.5f ) { gait = left ? HorseRoles.TrotLeft : right ? HorseRoles.TrotRight : HorseRoles.Trot; clipSpeed = left || right ? 2.73f : TrotSpeed; }
		else if ( speed < ( CanterSpeed + GallopSpeed ) * 0.5f ) { gait = left ? HorseRoles.CanterLeft : right ? HorseRoles.CanterRight : HorseRoles.Canter; clipSpeed = CanterSpeed; }
		else { gait = left ? HorseRoles.GallopLeft : right ? HorseRoles.GallopRight : HorseRoles.Gallop; clipSpeed = GallopSpeed; }
		if ( rig is not null && rig.ClipSpeeds.TryGetValue( gait, out var s ) && s > Metre * 0.5f ) clipSpeed = s / Metre;
		Gait = gait;
		GaitRate = clipSpeed > 0.1f ? Math.Clamp( MathF.Abs( speed ) / clipSpeed, 0.5f, 1.6f ) : 1f;
	}

	/// <summary>Host: down from a jump or a drop: the landing hooves, on every machine.</summary>
	[Rpc.Broadcast( NetFlags.Unreliable )]
	void Landed()
	{
		Hoof( "sfx_m_Anml_Arm_Grd_L", WorldPosition + WorldRotation.Forward * 30f, "jp", 0.9f );
		Hoof( "sfx_m_Anml_Foot_Grd_R", WorldPosition - WorldRotation.Forward * 30f, "jp", 0.9f );
	}

	// Every machine: the clip, its sounds, what rides its bones

	string shownGait;
	int shownAct;
	float lastTime, gaitClock;
	Sandbox.Animation.Graph graph;
	bool graphTried;

	protected override void OnUpdate()
	{
		if ( !renderer.IsValid() ) return;
		bool once = HorseRoles.IsOnce( Gait );
		bool replay = false;
		if ( shownGait != Gait || once && shownAct != ActNumber )
		{
			replay = once && shownGait == Gait;
			shownGait = Gait;
			shownAct = ActNumber;
			gaitClock = 0f;
			lastTime = -1f;
			if ( !VehicleGraph.Use( renderer, ref graph, ref graphTried ) )
			{
				renderer.Sequence.Name = Gait;
				renderer.Sequence.Looping = !once;
				renderer.Sequence.Time = 0f;
			}
		}
		if ( VehicleGraph.Use( renderer, ref graph, ref graphTried ) )
		{
			// Faded from gait to gait; the same once-played role again: acting dropped a frame
			renderer.Animation.Parameters.Set( "gait", Gait );
			renderer.Animation.Parameters.Set( "acting", !replay );
			renderer.PlaybackRate = GaitRate;
		}
		else renderer.Sequence.PlaybackRate = GaitRate;
		gaitClock += Time.Delta * GaitRate;
		Sounds( once );
		for ( int i = 0; i < Pieces.Count && i < PieceBones.Count && i < PiecePlaces.Count; i++ )
		{
			if ( !Pieces[i].IsValid() ) continue;
			var place = renderer.TryGetBoneTransform( PieceBones[i], out var bone ) ? bone.WithScale( 1f ) : WorldTransform.WithScale( 1f );
			Pieces[i].WorldTransform = place.ToWorld( PiecePlaces[i] );
		}
	}

	string groundSymbol;
	TimeSince sinceGround = 10f;

	string Ground()
	{
		if ( groundSymbol is not null && sinceGround < 0.4f ) return groundSymbol;
		sinceGround = 0f;
		var trace = Scene.Trace.Ray( WorldPosition + Vector3.Up * 16f, WorldPosition + Vector3.Down * 40f ).IgnoreGameObjectHierarchy( GameObject ).Run();
		groundSymbol = Hooves( TppSounds.SurfaceFor( trace.Hit ? trace.Surface?.ResourceName : null ) );
		return groundSymbol;
	}

	/// <summary>The animals' grounds (SoundTppAnimal.lua): soil, rock, grass, gravel, wood, iron; the soldiers' others go to the nearest.</summary>
	static string Hooves( string symbol ) => symbol switch
	{
		TppSounds.Tin => TppSounds.Iron,
		TppSounds.Cloth => TppSounds.Soil,
		_ => symbol,
	};

	/// <summary>The gait the hooves and saddle sound for: Tr (walk and trot), Cn, Gp.</summary>
	string Pace() => Gait switch
	{
		HorseRoles.Gallop or HorseRoles.GallopLeft or HorseRoles.GallopRight or HorseRoles.Jump => "Gp",
		HorseRoles.Canter or HorseRoles.CanterLeft or HorseRoles.CanterRight => "Cn",
		_ => "Tr",
	};

	void Hoof( string eventName, Vector3 at, string pace, float volume )
	{
		if ( Application.IsDedicatedServer ) return;
		var switches = new WwiseSwitches();
		switches.Set( "anml_type_switch", HoofClass );
		switches.Set( "anml_foot_switch", Ground() + "_" + pace );
		switches.Set( "anml_suit_switch", pace );
		MgsvVehicleSounds.Play( WwiseBank.Fnv1Lower( eventName ), switches, at, volume, 45f );
	}

	/// <summary>What the playing clip's motion events mark, as its playhead passes them.</summary>
	void Sounds( bool once )
	{
		if ( Application.IsDedicatedServer || rig is null || !rig.ClipSounds.TryGetValue( Gait, out var sounds ) || sounds.Count == 0 ) return;
		if ( !rig.ClipLengths.TryGetValue( Gait, out var length ) || length <= 0f ) return;
		float now = once ? MathF.Min( gaitClock, length ) : gaitClock % length;
		float before = lastTime;
		lastTime = now;
		if ( before < 0f ) before = -0.001f;
		bool wrapped = now < before;
		string pace = Pace();
		foreach ( var (at, animEvent, wwise) in sounds )
		{
			bool passed = wrapped ? at > before || at <= now : at > before && at <= now;
			if ( !passed ) continue;
			switch ( animEvent )
			{
				case "FOOT_GROUND_L": Hoof( "sfx_m_Anml_Foot_Grd_L", Hind( true ), pace, 0.8f ); break;
				case "FOOT_GROUND_R": Hoof( "sfx_m_Anml_Foot_Grd_R", Hind( false ), pace, 0.8f ); break;
				case "ARM_GROUND_L": Hoof( "sfx_m_Anml_Arm_Grd_L", Fore( true ), pace, 0.8f ); break;
				case "ARM_GROUND_R": Hoof( "sfx_m_Anml_Arm_Grd_R", Fore( false ), pace, 0.8f ); break;
				case "RATTLE_SUIT": Hoof( "sfx_m_Anml_Rtl_Suit", WorldPosition + Vector3.Up * 60f, pace, 0.6f ); break;
				case null when wwise != 0: MgsvVehicleSounds.Play( wwise, null, WorldPosition + WorldRotation.Forward * 40f + Vector3.Up * 70f, 1f, 60f ); break;
			}
		}
	}

	Vector3 Fore( bool left ) => WorldPosition + WorldRotation.Forward * 28f + WorldRotation.Left * ( left ? 7f : -7f );
	Vector3 Hind( bool left ) => WorldPosition - WorldRotation.Forward * 28f + WorldRotation.Left * ( left ? 7f : -7f );
}
