using FoxEngine.Formats;
using FoxEngine.Resource;

namespace FoxEngine.Npc;

/// <summary>
/// Drives the Battle Gear (stage 6), next to the <see cref="MgsvVehicleDrive"/> that seats its pilot and carries its
/// guns. The game built it but never let anyone drive it, so how it moves is ours, after what the game says of it: a
/// maglev machine that runs on its four leg pods, nimble at speed and turning tighter than a tank, with two postures.
/// <list type="bullet">
/// <item>It floats: a stiff spring holds it <see cref="RideHeight"/> over the ground under it (on its feet when it
/// stands to fire), and it slides a little sideways rather than gripping like tyres.</item>
/// <item>Running (the default): low on its four pods (BattleGearParts' running pose), the stick steers it from the
/// view's heading as a horse is ridden, fast (<see cref="RunSpeed"/>, <see cref="DashSpeed"/> with Run); the turret
/// keeps to the view on its own.</item>
/// <item>Firing (Duck switches): it stands up tall on its four legs over <see cref="StanceSeconds"/>, its turret raised
/// on its neck, faces where the view looks and moves on the stick in its own frame, slower, forward, back and sideways,
/// the turret quicker. Its collision is the posture it's nearer.</item>
/// <item>Its turret turns to the view's aim (<see cref="TurretYaw"/>, every machine shows it); the guns on it pitch.
/// The main gun is the railgun or the gatling, switched with the weapon keys (next / previous, 1 / 2); the missiles
/// are on the secondary trigger.</item>
/// <item>Wrecked, it drops onto its pods.</item>
/// </list>
/// </summary>
public sealed class MgsvBattleGear : Component
{
	/// <summary>Speeds, metres a second: firing posture, running, dashing (Run).</summary>
	[Property, Group( "Drive" )] public float FireSpeed { get; set; } = 6f;
	[Property, Group( "Drive" )] public float RunSpeed { get; set; } = 16f;
	[Property, Group( "Drive" )] public float DashSpeed { get; set; } = 24f;
	/// <summary>Turning, degrees a second: running (slower when dashing), and squatting to face the view.</summary>
	[Property, Group( "Drive" )] public float TurnRate { get; set; } = 120f;
	[Property, Group( "Drive" )] public float FireTurnRate { get; set; } = 70f;
	/// <summary>Speeding up, metres a second squared, and how hard it holds its line sideways (1 = like tyres).</summary>
	[Property, Group( "Drive" )] public float Acceleration { get; set; } = 9f;
	[Property, Group( "Drive" )] public float Grip { get; set; } = 0.55f;
	/// <summary>How high it floats over the ground (s&amp;box units), running and squatting.</summary>
	[Property, Group( "Drive" )] public float RideHeight { get; set; } = 10f;
	[Property, Group( "Drive" )] public float SquatHeight { get; set; } = 3f;

	/// <summary>Seconds to stand up or settle back down.</summary>
	[Property, Group( "Drive" )] public float StanceSeconds { get; set; } = 1.4f;

	/// <summary>
	/// Its rig, posed here; what rides its turret (the guns' frame, which this keeps on the turret bone) and its body (the
	/// seat and lamps, kept at the body's height); the railgun, whose elevation pitches its trunnion bone; its collision
	/// in each posture.
	/// </summary>
	[Property, Group( "Rig" )] public MgsvVehiclePose Rig { get; set; }
	[Property, Group( "Rig" )] public GameObject Turret { get; set; }
	[Property, Group( "Rig" )] public GameObject Hull { get; set; }
	[Property, Group( "Rig" )] public MgsvVehicleGun Railgun { get; set; }
	[Property, Group( "Rig" )] public List<Collider> RunningShape { get; set; } = new();
	[Property, Group( "Rig" )] public List<Collider> StandingShape { get; set; } = new();

	/// <summary>How fast the turret turns, degrees a second, running and firing.</summary>
	[Property, Group( "Turret" )] public float TurretRate { get; set; } = 60f;
	[Property, Group( "Turret" )] public float FireTurretRate { get; set; } = 110f;

	/// <summary>The main guns the weapon keys switch between (the railgun, the gatling); the rest always ready.</summary>
	[Property, Group( "Weapons" )] public List<MgsvVehicleGun> Mains { get; set; } = new();

	/// <summary>Its sounds: switching posture (the railgun's charge as it readies), and the railgun's ready.</summary>
	[Property, Group( "Sounds" )] public string StanceEvent { get; set; } = "sfx_e_btlg_rgun_ready";

	/// <summary>
	/// Its hover engine, from its own bank (se_e_btlg): the idle hum while someone's at the controls, the spin-up as it
	/// sets off and the spin-down as it stops. The bank's moving loop is the idle hum some 9 dB louder and a fifth higher,
	/// so the hum rises to that with its speed (each event's sounds are whole files here: the spin-up's loop would
	/// replay its rise).
	/// </summary>
	[Property, Group( "Sounds" )] public string HoverEvent { get; set; } = "sfx_e_btlg_hov_idle_lp";
	[Property, Group( "Sounds" )] public string HoverStartEvent { get; set; } = "sfx_e_btlg_hov_move_be_lp";
	[Property, Group( "Sounds" )] public string HoverStopEvent { get; set; } = "sfx_e_btlg_hov_move_ed_lp";

	/// <summary>Host: firing posture (else running), the turret's turn from the hull, the main gun in hand.</summary>
	[Sync( SyncFlags.FromHost )] public bool Firing { get; private set; }
	[Sync( SyncFlags.FromHost )] public float TurretYaw { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Main { get; private set; }
	public bool Grounded { get; private set; }

	const float Metre = SoldierSettings.Metre;

	float compression;
	bool wasDuck;
	WwiseLoop hover;
	bool hoverPrepared, moving;
	float pace;
	Vector3 lastAt;
	/// <summary>Every machine: how far it's stood up (0 running, 1 standing), following <see cref="Firing"/>.</summary>
	float stance;
	string[] bones;

	protected override void OnDestroy() => hover?.Stop();

	/// <summary>Every machine: the hover engine's hum while it's crewed and whole, rising with its speed; its spin-up and down.</summary>
	void Hum()
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( HoverEvent ) ) return;
		if ( !hoverPrepared ) hoverPrepared = MgsvVehicleSounds.Prepare( new[] { HoverEvent, HoverStartEvent, HoverStopEvent } );
		hover ??= new WwiseLoop( HoverEvent ) { Distance = 120f * Metre, MinDistance = 6f * Metre };
		var at = WorldPosition + Vector3.Up * 1.5f * Metre;
		float speed = Time.Delta > 0f ? ( WorldPosition - lastAt ).WithZ( 0f ).Length / Time.Delta / Metre : 0f;
		lastAt = WorldPosition;
		bool powered = GetComponent<MgsvVehicleDrive>() is { Seat: { } seat } && seat.IsValid() && seat.GetOccupant() is not null
			&& GetComponent<MgsvVehicle>() is not { Wrecked: true };
		if ( !powered )
		{
			if ( hover.Playing ) hover.Stop();
			moving = false;
			pace = 0f;
			return;
		}
		// Setting off and stopping, with a margin so it doesn't chatter at a crawl
		if ( !moving && speed > 1.5f ) { moving = true; MgsvVehicleSounds.Play( HoverStartEvent, at, 0.8f, 120f ); }
		else if ( moving && speed < 0.75f ) { moving = false; MgsvVehicleSounds.Play( HoverStopEvent, at, 0.8f, 120f ); }
		pace = MathX.Approach( pace, Math.Clamp( speed / RunSpeed, 0f, 1f ), Time.Delta * 1.2f );
		if ( hover.Start( at, oneShots: false ) ) hover.Set( at, 0.35f + 0.65f * pace, 1f + 0.2f * pace );
	}

	protected override void OnStart()
	{
		MgsvVehicleSounds.Prepare( new[] { StanceEvent }.Concat( Mains.Select( g => g?.ShotEvent ) ).Concat( Mains.Select( g => g?.BlastEvent ) ) );
		if ( Networking.IsHost ) Arm( 0 );
	}

	/// <summary>The rest height of its pods' spring over the ground, from its origin (the pods' bottoms) up.</summary>
	const float Reach = 50f;

	/// <summary>How far its weight presses the spring: stiff, so it floats steady.</summary>
	const float Sag = 5f;

	/// <summary>
	/// Host, each physics step. <paramref name="powered"/>: someone's at the controls; <paramref name="forward"/> and
	/// <paramref name="side"/> (left positive) the stick, <paramref name="aim"/> the view's aim; <paramref name="dash"/>
	/// Run; <paramref name="duck"/> Duck (switches posture as it goes down).
	/// </summary>
	public void Drive( PhysicsBody physics, float dt, bool powered, bool wrecked, float forward, float side, Vector3? aim, bool dash, bool duck )
	{
		var body = GetComponent<Rigidbody>();
		if ( wrecked )
		{
			// Its lift dies: it drops onto its pods and slides to a stop
			Firing = false;
			return;
		}
		if ( duck && !wasDuck && powered ) Posture( !Firing );
		wasDuck = duck;

		// The float: a spring holding its pods' bottoms the ride height over the ground below
		float mass = physics.Mass;
		float gravity = Scene.PhysicsWorld.Gravity.Length * MathF.Max( body?.GravityScale ?? 1f, 0f );
		float height = Firing ? SquatHeight : RideHeight;
		var from = WorldPosition + Vector3.Up * Reach;
		var trace = Scene.Trace.Ray( from, from - Vector3.Up * ( Reach + height + Sag + 40f ) ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "ragdoll", "debris", "npc" ).Run();
		var velocity = physics.Velocity;
		Grounded = trace.Hit;
		if ( trace.Hit )
		{
			float squeeze = Reach + height + Sag - trace.Distance;
			float closing = ( squeeze - compression ) / dt;
			compression = squeeze;
			float stiffness = mass * gravity / Sag;
			float damping = 2f * 0.9f * MathF.Sqrt( stiffness * mass );
			physics.ApplyForce( Vector3.Up * MathF.Max( 0f, stiffness * squeeze + damping * closing ) );
		}
		else compression = 0f;

		var heading = WorldRotation.Forward.WithZ( 0f ).Normal;
		var left = Vector3.Up.Cross( heading ).Normal;
		float yaw = WorldRotation.Yaw();
		float viewYaw = aim is { } point && ( point - WorldPosition ).WithZ( 0f ).Length > 10f
			? MathF.Atan2( point.y - WorldPosition.y, point.x - WorldPosition.x ).RadianToDegree() : yaw;
		var stick = new Vector2( forward, side );
		if ( stick.Length > 1f ) stick = stick.Normal;
		float yawRate = 0f;
		Vector3 want = Vector3.Zero;
		if ( powered && Firing )
		{
			// Squatting: face the view, move in its own frame
			yawRate = Math.Clamp( MathX.DeltaDegrees( yaw, viewYaw ) * 4f, -FireTurnRate, FireTurnRate );
			want = ( heading * stick.x + left * stick.y ) * FireSpeed * Metre;
		}
		else if ( powered && stick.Length > 0.1f )
		{
			// Running: steer for where the stick points from the view's heading, going once it's roughly that way
			float goal = viewYaw + MathF.Atan2( stick.y, stick.x ).RadianToDegree();
			float delta = MathX.DeltaDegrees( yaw, goal );
			float rate = dash ? TurnRate * 0.6f : TurnRate;
			yawRate = Math.Clamp( delta * 4f, -rate, rate );
			float along = MathF.Abs( delta ) < 70f ? 1f : MathF.Abs( delta ) < 120f ? 0.3f : 0f;
			want = heading * stick.Length * along * ( dash ? DashSpeed : RunSpeed ) * Metre;
		}
		physics.AngularVelocity = new Vector3( 0f, 0f, yawRate.DegreeToRadian() );

		if ( Grounded )
		{
			var level = velocity.WithZ( 0f );
			// Along its heading it speeds up and slows to the stick; sideways it slides, held only by its grip
			float ahead = level.Dot( heading ), aside = level.Dot( left );
			float wantAhead = want.Dot( heading ), wantAside = want.Dot( left );
			float accel = Acceleration * Metre * dt;
			float braking = MathF.Sign( wantAhead - ahead ) != MathF.Sign( ahead ) ? 1.5f : 1f;
			float newAhead = MathX.Approach( ahead, wantAhead, accel * braking );
			float newAside = MathX.Approach( aside, wantAside, accel * ( Firing ? 1f : Grip ) );
			var change = heading * ( newAhead - ahead ) + left * ( newAside - aside );
			physics.ApplyForce( change / dt * mass );
		}

		// The turret: round to the view's aim, its turn from the hull
		if ( powered && aim is not null )
		{
			float wantTurret = MathX.DeltaDegrees( 0f, viewYaw - yaw );
			float rate = ( Firing ? FireTurretRate : TurretRate ) * dt;
			TurretYaw = MathX.DeltaDegrees( 0f, TurretYaw + Math.Clamp( MathX.DeltaDegrees( TurretYaw, wantTurret ), -rate, rate ) - yawRate * dt );
		}
	}

	void Posture( bool firing )
	{
		Firing = firing;
		Stance( firing );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void Stance( bool firing ) => MgsvVehicleSounds.Play( StanceEvent, WorldPosition + Vector3.Up * 2.5f * Metre, firing ? 0.9f : 0.6f, 60f );

	/// <summary>Host: the main gun in hand; the others stowed.</summary>
	void Arm( int main )
	{
		if ( Mains.Count == 0 ) return;
		Main = ( main % Mains.Count + Mains.Count ) % Mains.Count;
		for ( int i = 0; i < Mains.Count; i++ ) if ( Mains[i].IsValid() ) Mains[i].Stowed = i != Main;
	}

	[Rpc.Host]
	void AskArm( int main )
	{
		if ( GetComponent<MgsvVehicleDrive>() is not { Seat: { } seat } || !seat.IsValid() || seat.GetOccupant() is not { } driver || driver.Network.Owner != Rpc.Caller ) return;
		Arm( main );
	}

	protected override void OnUpdate()
	{
		// The pilot's machine switches the main gun
		if ( GetComponent<MgsvVehicleDrive>() is { Seat: { } seat } && seat.IsValid() && seat.GetOccupant() is { } driver && !driver.IsProxy && Mains.Count > 1 )
		{
			int pick = Input.Pressed( "SlotNext" ) ? Main + 1 : Input.Pressed( "SlotPrev" ) ? Main - 1 : Input.Pressed( "Slot1" ) ? 0 : Input.Pressed( "Slot2" ) ? 1 : -1;
			if ( pick != -1 && pick != Main )
			{
				if ( Networking.IsHost ) Arm( pick );
				else AskArm( pick );
			}
		}

		Pose();
		Hum();
	}

	/// <summary>Every machine: the rig in its posture (or on its way between them), the turret and railgun turned on it, what rides it.</summary>
	void Pose()
	{
		if ( !Rig.IsValid() || Rig.Rig is not { } rig ) return;
		bones ??= rig.Order.Select( b => b.Name ).ToArray();
		if ( bones.Length <= BattleGearParts.Turret ) return;
		stance = MathX.Approach( stance, Firing ? 1f : 0f, Time.Delta / MathF.Max( StanceSeconds, 0.01f ) );
		float t = stance * stance * ( 3f - 2f * stance );
		foreach ( var bone in BattleGearParts.Stances )
		{
			var (turn, shift) = bone.At( t );
			Rig.Turn( bones[bone.Bone], new Rotation( turn.X, turn.Y, turn.Z, turn.W ), new Vector3( shift.X, shift.Y, shift.Z ) );
		}
		Rig.Turn( bones[BattleGearParts.Turret], Rotation.FromYaw( TurretYaw ) );
		if ( Railgun.IsValid() ) Rig.Turn( bones[BattleGearParts.Railgun], Rotation.FromPitch( -Railgun.Elevation ) );
		if ( Turret.IsValid() ) Turret.WorldTransform = Rig.World( bones[BattleGearParts.Turret] );
		if ( Hull.IsValid() ) Hull.LocalPosition = Rig.ModelSpace( bones[BattleGearParts.Body] ).Position - rig.Bones[bones[BattleGearParts.Body]];
		bool standing = t > 0.5f;
		foreach ( var box in RunningShape ) if ( box.IsValid() ) box.Enabled = !standing;
		foreach ( var box in StandingShape ) if ( box.IsValid() ) box.Enabled = standing;
	}
}
