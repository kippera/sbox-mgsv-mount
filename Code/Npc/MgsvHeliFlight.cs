using FoxEngine.Effects;

namespace FoxEngine.Npc;

/// <summary>
/// Flies a Phantom Pain helicopter (stage 6): the UTH-66 Blackfoot and the HP-48 Krokodil, next to the
/// <see cref="MgsvVehicleDrive"/> that seats the pilot and carries the guns, sounds, lights and crew as for the land
/// vehicles. The game keeps its flight in the executable, so this is ours, after Rust's helicopters (as the Rust Vehicles
/// addon flies them):
/// <list type="bullet">
/// <item>The rotor takes <see cref="SpinUpTime"/> to come up to speed once someone's at the controls and runs down
/// without them; its lift grows with its speed squared.</item>
/// <item>The rotor's thrust is along the body's up: enough to hold the height, more to climb (jump), less to sink (duck),
/// none upside down. Tilted, part of it pushes the helicopter along, so it flies where it leans.</item>
/// <item>Forward/back tilts the nose down and up (as far as <see cref="MaxTilt"/>, further with Run), left/right turns
/// it, and it banks into the turn at speed. Let go and it levels out and hovers.</item>
/// <item>Air drag holds it to <see cref="TopSpeed"/> at full tilt.</item>
/// <item>Shot down, the rotor loses its drive: it spins round and falls.</item>
/// </list>
/// Every machine spins the rotor bones from the synced rotor speed, raises the downwash where the ground is under it and
/// shows the position lights.
/// </summary>
public sealed class MgsvHeliFlight : Component
{
	/// <summary>Top speed at full tilt, miles an hour; climb and sink rates, metres a second; turn rate, degrees a second.</summary>
	[Property, Group( "Flight" )] public float TopSpeed { get; set; } = 110f;
	[Property, Group( "Flight" )] public float ClimbRate { get; set; } = 9f;
	[Property, Group( "Flight" )] public float TurnRate { get; set; } = 60f;
	/// <summary>How far it leans to fly, degrees.</summary>
	[Property, Group( "Flight" )] public float MaxTilt { get; set; } = 22f;
	[Property, Group( "Flight" )] public float SpinUpTime { get; set; } = 5f;

	/// <summary>The rotor bones and the axes they turn on (model space): main, then tail.</summary>
	[Property, Group( "Rotors" )] public string MainRotor { get; set; }
	[Property, Group( "Rotors" )] public Vector3 MainAxis { get; set; } = Vector3.Up;
	/// <summary>The tail rotor's bones (the Krokodil's has two at its hub, SUBROTIN and SUBROTOUT).</summary>
	[Property, Group( "Rotors" )] public List<string> TailRotors { get; set; } = new();
	[Property, Group( "Rotors" )] public Vector3 TailAxis { get; set; } = Vector3.Left;

	/// <summary>The downwash on the ground under it (fx_tpp_mchuthdnwblr04 ...: dust and the wind's sound).</summary>
	[Property, Group( "Effects" )] public string Downwash { get; set; }
	/// <summary>Position lights (the .parts' PositionLight* effects) and where (model space), shown while the rotor turns.</summary>
	[Property, Group( "Effects" )] public List<string> LampEffects { get; set; } = new();
	[Property, Group( "Effects" )] public List<Vector3> LampPoints { get; set; } = new();
	/// <summary>Flares (reload): the game's flare effect and sound, from under the body (model space).</summary>
	[Property, Group( "Effects" )] public string FlareEffect { get; set; }
	[Property, Group( "Effects" )] public string FlareEvent { get; set; }
	[Property, Group( "Effects" )] public Vector3 FlarePoint { get; set; }

	/// <summary>
	/// The cabin doors: bones slid by their shift (model axes) when open, as the Blackfoot's slide aft along its sides.
	/// Open by default; they slide over <see cref="DoorSeconds"/> when <see cref="DoorsOpen"/> changes.
	/// </summary>
	[Property, Group( "Doors" )] public List<string> Doors { get; set; } = new();
	[Property, Group( "Doors" )] public List<Vector3> DoorShifts { get; set; } = new();
	[Property, Group( "Doors" ), Sync( SyncFlags.FromHost )] public bool DoorsOpen { get; set; } = true;
	[Property, Group( "Doors" )] public float DoorSeconds { get; set; } = 1.5f;

	/// <summary>Rotor speed, 0 stopped to 1 flying speed.</summary>
	[Sync( SyncFlags.FromHost )] public float Spin { get; private set; }
	/// <summary>How hard the rotor works, 0-1 (the sound's pitch): its speed, and more climbing and leaning.</summary>
	[Sync( SyncFlags.FromHost )] public float Work { get; private set; }
	/// <summary>Host: nothing under it within reach of the wheels.</summary>
	public bool Airborne { get; private set; }

	const float Metre = SoldierSettings.Metre;
	const float Mph = 17.6f;

	float mainAngle, tailAngle;
	float? doorOpening;
	FoxEffect downwash;
	readonly List<FoxEffect> lampEffects = new();
	TimeSince sinceFlare = 10f;

	protected override void OnStart()
	{
		var effects = new[] { Downwash, FlareEffect }.Concat( LampEffects ).Where( n => !string.IsNullOrEmpty( n ) ).ToList();
		MgsvEffects.Preload( effects );
		MgsvEffects.AllowBroadcast( new[] { FlareEffect }.Where( n => !string.IsNullOrEmpty( n ) ) );
	}

	protected override void OnDestroy()
	{
		if ( downwash.IsValid() ) downwash.GameObject.Destroy();
		foreach ( var lamp in lampEffects ) if ( lamp.IsValid() ) lamp.GameObject.Destroy();
	}

	/// <summary>Host: put into the world already flying.</summary>
	internal void InFlight() => Spin = 1f;

	/// <summary>
	/// Host, each physics step: the forces. <paramref name="powered"/>: someone's at the controls; the stick is
	/// <paramref name="forward"/> (nose down, -1..1) and <paramref name="turn"/> (left positive); <paramref name="climb"/>
	/// up, down or neither (-1..1).
	/// </summary>
	public void Fly( PhysicsBody physics, float dt, bool powered, bool wrecked, float forward, float turn, float climb, bool boost )
	{
		Spin = Spin.Approach( powered && !wrecked ? 1f : 0f, dt / ( powered && !wrecked ? MathF.Max( SpinUpTime, 0.1f ) : 9f ) );
		var rotation = WorldRotation;
		var up = rotation.Up;
		var velocity = physics.Velocity;
		float gravity = Scene.PhysicsWorld.Gravity.Length * MathF.Max( physics.GravityScale, 0f );
		float mass = physics.Mass;

		// On the ground: something just under the body
		var from = WorldPosition + up * 40f;
		var ground = Scene.Trace.Ray( from, from - up * ( 40f + 1f * Metre ) ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "ragdoll", "debris" ).Run();
		Airborne = !ground.Hit;

		// Lift: hold the height, climb or sink at the rate asked; tilted, the same thrust along the body pushes it along
		float lift = Spin * Spin;
		float upright = Math.Clamp( ( up.z - 0.3f ) / 0.7f, 0f, 1f );
		float wantClimb = climb * ClimbRate * Metre * ( boost ? 1.4f : 1f );
		float vertical = gravity + Math.Clamp( ( wantClimb - velocity.z ) * 2.5f, -gravity * 0.8f, gravity * 1.2f );
		if ( !powered || wrecked ) vertical = gravity * ( wrecked ? 0.35f : 0.9f );
		// Settled on the ground with nothing asked: a little short of its weight, so it stays put
		if ( !Airborne && climb <= 0f ) vertical = MathF.Min( vertical, gravity * 0.85f );
		float thrust = mass * vertical / MathF.Max( up.z, 0.6f ) * lift * upright;
		physics.ApplyForce( up * thrust );

		// Drag: holds it to its top speed at full tilt (sideways too), and calms any drift
		float tilt = MaxTilt * ( boost ? 1.35f : 1f );
		float top = TopSpeed * Mph * ( boost ? 1.2f : 1f );
		var flat = velocity.WithZ( 0f );
		float drag = mass * gravity * MathF.Tan( tilt.DegreeToRadian() ) / MathF.Max( top * top, 1f );
		// Side-slip dies away, so it flies the way it faces once it turns
		var side = rotation.Right.WithZ( 0f ).Normal;
		physics.ApplyForce( -flat * flat.Length * drag * lift - flat * mass * 0.08f * lift - side * velocity.Dot( side ) * mass * 0.6f * lift );

		Work = Math.Clamp( Spin * ( 0.82f + 0.12f * MathF.Abs( climb ) + 0.06f * MathF.Abs( forward ) ), 0f, 1f );

		// Attitude: lean to the stick, bank into a turn at speed, level when let go; turn at its rate
		var angles = rotation.Angles();
		float speedAhead = velocity.Dot( rotation.Forward.WithZ( 0f ).Normal );
		float wantPitch = forward * tilt;
		float wantRoll = -turn * Math.Clamp( speedAhead / ( 20f * Metre ), 0f, 1f ) * 25f;
		var spin = physics.AngularVelocity;
		Vector3 want;
		if ( wrecked && Airborne && Spin > 0.05f )
			want = Vector3.Up * 4f * Spin + rotation.Forward * 0.3f;
		else if ( lift < 0.15f || !Airborne && climb <= 0f && MathF.Abs( forward ) < 0.05f && !powered )
		{
			// The rotor too slow to steer by, or parked: left to the physics
			return;
		}
		else
		{
			const float gain = 2.5f;
			float pitchError = ( wantPitch - angles.pitch ).DegreeToRadian();
			float rollError = ( wantRoll - angles.roll ).DegreeToRadian();
			float yawRate = powered ? turn * TurnRate.DegreeToRadian() : 0f;
			want = -rotation.Right * pitchError * gain + rotation.Forward * rollError * gain + Vector3.Up * yawRate;
			want *= MathF.Min( lift * 1.5f, 1f );
			// On the ground it only turns on the spot
			if ( !Airborne ) want = Vector3.Up * yawRate * 0.5f + ( want - Vector3.Up * want.Dot( Vector3.Up ) ) * 0.2f;
		}
		physics.AngularVelocity = Vector3.Lerp( spin, want, 1f - MathF.Exp( -4f * dt ) );
	}

	/// <summary>Host: flares out from under it (reload), the game's effect and sound, every few seconds.</summary>
	public void Flare()
	{
		if ( sinceFlare < 4f || string.IsNullOrEmpty( FlareEffect ) || Spin < 0.5f ) return;
		sinceFlare = 0;
		for ( int i = 0; i < 4; i++ )
		{
			var side = i % 2 == 0 ? 1f : -1f;
			var at = WorldTransform.PointToWorld( FlarePoint + new Vector3( -i * 20f, side * 30f, 0f ) );
			MgsvEffects.Broadcast( FlareEffect, at, Rotation.LookAt( WorldRotation.Left * side + Vector3.Down ) );
		}
		Flared( WorldTransform.PointToWorld( FlarePoint ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void Flared( Vector3 at ) => MgsvVehicleSounds.Play( FlareEvent, at, 1f, 200f );

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer ) return;
		float dt = Time.Delta;
		// The rotors: under four turns a second at full speed for the main (they'd strobe faster), the tail five times that
		if ( GetComponent<MgsvVehiclePose>() is { } pose )
		{
			mainAngle = ( mainAngle + Spin * 3.4f * 360f * dt ) % 360f;
			tailAngle = ( tailAngle + Spin * 17f * 360f * dt ) % 360f;
			if ( !string.IsNullOrEmpty( MainRotor ) ) pose.Turn( MainRotor, Rotation.FromAxis( MainAxis.Normal, mainAngle ) );
			foreach ( var tail in TailRotors ) pose.Turn( tail, Rotation.FromAxis( TailAxis.Normal, tailAngle ) );
			Slide( pose, dt );
		}
		ShowDownwash();
		ShowLamps();
	}

	/// <summary>The doors toward open or shut (as they spawn: where they're asked to be, without sliding there).</summary>
	void Slide( MgsvVehiclePose pose, float dt )
	{
		if ( Doors.Count == 0 ) return;
		float want = DoorsOpen ? 1f : 0f;
		float open = doorOpening is { } now ? now.Approach( want, dt / MathF.Max( DoorSeconds, 0.01f ) ) : want;
		if ( doorOpening == open ) return;
		doorOpening = open;
		// Eased at both ends, as a door on rails starts and stops
		float eased = open * open * ( 3f - 2f * open );
		for ( int i = 0; i < Doors.Count; i++ )
			pose.Turn( Doors[i], Rotation.Identity, ( i < DoorShifts.Count ? DoorShifts[i] : Vector3.Zero ) * eased );
	}

	/// <summary>The downwash where the ground is, within 25 m under it, while the rotor's fast.</summary>
	void ShowDownwash()
	{
		if ( string.IsNullOrEmpty( Downwash ) ) return;
		bool on = Spin > 0.6f;
		SceneTraceResult below = default;
		if ( on )
		{
			below = Scene.Trace.Ray( WorldPosition + Vector3.Up * 40f, WorldPosition + Vector3.Down * 25f * Metre ).IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "trigger", "player", "ragdoll", "debris", "npc" ).Run();
			on = below.Hit;
		}
		if ( !on )
		{
			if ( downwash.IsValid() ) { downwash.GameObject.Destroy(); downwash = null; }
			return;
		}
		if ( !downwash.IsValid() ) downwash = MgsvEffects.Play( Downwash, below.HitPosition, Rotation.Identity, looping: true );
		if ( downwash.IsValid() ) downwash.GameObject.WorldPosition = below.HitPosition;
	}

	/// <summary>The position lights while the rotor turns.</summary>
	void ShowLamps()
	{
		bool on = Spin > 0.1f && GetComponent<MgsvVehicle>() is not { Wrecked: true };
		if ( on && lampEffects.Count == 0 )
		{
			for ( int i = 0; i < LampEffects.Count && i < LampPoints.Count; i++ )
				if ( MgsvEffects.Play( LampEffects[i], WorldTransform.PointToWorld( LampPoints[i] ), WorldRotation, looping: true, parent: GameObject ) is { } effect )
					lampEffects.Add( effect );
		}
		else if ( !on && lampEffects.Count > 0 )
		{
			foreach ( var lamp in lampEffects ) if ( lamp.IsValid() ) lamp.GameObject.Destroy();
			lampEffects.Clear();
		}
	}
}
