using FoxEngine.Effects;
namespace FoxEngine.Npc;

/// <summary>One of a vehicle's wheels as the game's .veh has it (s&amp;box units, model space).</summary>
public sealed class MgsvWheel
{
	/// <summary>The model's bone for the wheel (moved by the suspension and rolled, as the game does it).</summary>
	public string Bone { get; set; }
	/// <summary>Where the wheel's centre sits at rest on flat ground: its bone's bind place.</summary>
	public Vector3 Rest { get; set; }
	public float Radius { get; set; } = 13f;
	/// <summary>Suspension travel (the .veh's suspensionLength).</summary>
	public float Travel { get; set; } = 12f;
	/// <summary>The .veh's maxSuspensionForce: the spring's push at full travel, in the wheel's share of the weight, halved.</summary>
	public float Stiffness { get; set; } = 1.8f;
	/// <summary>Tyre grip (the .veh's friction: the force it holds over the weight on it).</summary>
	public float Grip { get; set; } = 1f;
	/// <summary>Share of the engine's drive (the .veh's torqueDistributions; even when the file has none).</summary>
	public float Drive { get; set; }
	/// <summary>Turns with the steering (wheeled vehicles' front axles).</summary>
	public bool Steers { get; set; }
	/// <summary>Brakes with the handbrake (the rear axles).</summary>
	public bool Handbrake { get; set; }
	/// <summary>Which side it is (+1 left, -1 right): a tracked vehicle drives each side on its own.</summary>
	public float Side { get; set; }
}

/// <summary>
/// Drives a Phantom Pain vehicle (stage 6), as the game's own vehicle physics does and as the Halo mount drives its own
/// (its own component, not the sandbox's buggy): a ray per wheel holds the body up on a spring and damper, and each
/// tyre pushes it along and holds it sideways up to its grip, all from the game's .veh (wheel places, radii, travel,
/// springs, grip per axle, drive split, the engine's torque curve).
/// <list type="bullet">
/// <item>Whoever sits in <see cref="Seat"/> drives: forward/back, steer, Jump the handbrake, Run a boost. Their input
/// goes to the host, which runs the physics; every machine moves the wheels for itself.</item>
/// <item>Tracked vehicles (a tank: one wheel per axle) steer by driving the two sides apart and turn on the spot.</item>
/// <item>The files keep the engine's torque curve but not its gearing (the game's executable has that): the drive
/// follows the curve's shape over the speed range, reaching <see cref="Acceleration"/> at its peak, up to
/// <see cref="TopSpeed"/>.</item>
/// </list>
/// </summary>
public sealed class MgsvVehicleDrive : Component, ICameraModifier
{
	[Property] public BaseChair Seat { get; set; }
	[Property] public List<MgsvWheel> Wheels { get; set; } = new();
	[Property] public bool Tracked { get; set; }

	/// <summary>Top speed forward and back, miles an hour.</summary>
	[Property, Group( "Engine" )] public float TopSpeed { get; set; } = 50f;
	[Property, Group( "Engine" )] public float ReverseSpeed { get; set; } = 15f;
	/// <summary>Push at the torque curve's peak, metres per second squared.</summary>
	[Property, Group( "Engine" )] public float Acceleration { get; set; } = 3f;
	/// <summary>The game's engine torque curve (specPointTorque over specPointAngularVelocity).</summary>
	[Property, Group( "Engine" )] public List<float> CurveRpm { get; set; } = new();
	[Property, Group( "Engine" )] public List<float> CurveTorque { get; set; } = new();
	/// <summary>Brakes, metres per second squared (the tyres' grip limits it).</summary>
	[Property, Group( "Engine" )] public float Braking { get; set; } = 8f;
	/// <summary>Steering lock at a crawl and at top speed, degrees.</summary>
	[Property, Group( "Steering" )] public float SteerLock { get; set; } = 35f;
	[Property, Group( "Steering" )] public float SteerAtSpeed { get; set; } = 12f;

	/// <summary>Chase camera, s&amp;box units.</summary>
	[Property, Group( "Camera" )] public float CameraDistance { get; set; } = 300f;
	[Property, Group( "Camera" )] public float CameraHeight { get; set; } = 120f;

	[Sync( SyncFlags.FromHost )] public float Steer { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Throttle { get; private set; }
	/// <summary>Engine speed over the curve's range, 0-1 (sounds).</summary>
	[Sync( SyncFlags.FromHost )] public float Rev { get; private set; }
	/// <summary>Someone's at the wheel (a player or a soldier) and it isn't wrecked: the engine runs (sounds, exhaust).</summary>
	[Sync( SyncFlags.FromHost )] public bool Running { get; private set; }
	/// <summary>The horn held (reload), the lights on (flashlight), the brakes on (tail lamps).</summary>
	[Sync( SyncFlags.FromHost )] public bool Horn { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool LightsOn { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool BrakeLights { get; private set; }
	/// <summary>How hard the tyres slide sideways (0-1: the skid's loudness).</summary>
	[Sync( SyncFlags.FromHost )] public float Slip { get; private set; }
	/// <summary>The wheels shot flat (a bit each; a tank's whole side when its tread breaks): they sit lower and grip less.</summary>
	[Sync( SyncFlags.FromHost )] public int FlatTyres { get; private set; }

	/// <summary>
	/// Its tyres' (a tank's treads') life and resistance in the game's numbers: hits on a wheel wear it down as hits on the
	/// body do (<see cref="MgsvVehicle.GameHit"/>), and it goes flat at nothing. Zero life: they can't be shot out.
	/// </summary>
	[Property, Group( "Tyres" )] public float TyreLife { get; set; }
	[Property, Group( "Tyres" )] public float TyreResistance { get; set; } = 510f;
	/// <summary>How many flat tyres (broken treads) slow it, and how many stop it, as the game has them.</summary>
	[Property, Group( "Tyres" )] public int SlowAt { get; set; } = 1;
	[Property, Group( "Tyres" )] public int StopAt { get; set; } = 2;
	/// <summary>The sound of a tyre going.</summary>
	[Property, Group( "Tyres" )] public string TyreEvent { get; set; } = "sfx_a_tire_hit";

	/// <summary>How many tyres are flat, or treads broken (a tank's side counts once).</summary>
	public int FlatCount
	{
		get
		{
			if ( !Tracked ) return System.Numerics.BitOperations.PopCount( (uint)FlatTyres );
			int sides = 0;
			foreach ( float side in new[] { 1f, -1f } )
				for ( int i = 0; i < Wheels.Count; i++ )
					if ( Wheels[i].Side == side && ( FlatTyres & ( 1 << i ) ) != 0 ) { sides++; break; }
			return sides;
		}
	}

	/// <summary>What its flat tyres leave it of its pace: all, slowed, or none (stopped).</summary>
	public float Mobility => TyreLife <= 0f ? 1f : FlatCount >= StopAt ? 0f : FlatCount >= SlowAt ? 0.55f : 1f;

	/// <summary>The steering wheel's bone, and the axis it turns on (model space, towards the dashboard).</summary>
	[Property, Group( "Steering" )] public string SteeringWheel { get; set; }
	[Property, Group( "Steering" )] public Vector3 SteeringAxis { get; set; } = new Vector3( 0.8f, 0f, -0.6f );

	/// <summary>A gun that stands where it is (an anti-aircraft gun): it has a seat and a gun, and goes nowhere.</summary>
	[Property] public bool Fixed { get; set; }

	/// <summary>Host: who is on his way to an empty gun, so that nobody else runs to it too, and until when.</summary>
	internal MgsvSoldier Coming { get; set; }
	internal TimeUntil ComingUntil { get; set; }

	/// <summary>A gunner's seat: a soldier sitting in it mans the guns while no player drives.</summary>
	[Property] public BaseChair GunnerSeat { get; set; }
	/// <summary>The sight seen through in first person (a gun's scope layout, UI_wpscope_vehicle_*), on the primary gun.</summary>
	[Property, Group( "Camera" )] public string Sight { get; set; }

	/// <summary>Forward speed, s&amp;box units a second (every machine: from how the vehicle moved).</summary>
	public float Speed { get; private set; }

	const float Metre = SoldierSettings.Metre;
	const float Mph = 17.6f;
	/// <summary>How much of a tyre's slide its grip takes out each physics step.</summary>
	const float TyreHold = 0.3f;

	// Host: the driver's controls
	float inThrottle, inSteer;
	bool inHandbrake, inBoost;
	TimeSince sinceInput;

	// Each wheel: last compression (damping), and its roll on this machine
	float[] compression = Array.Empty<float>(), roll = Array.Empty<float>(), shown = Array.Empty<float>();
	Rigidbody body;
	/// <summary>A helicopter's flight (it has no wheels): the controls fly it instead.</summary>
	MgsvHeliFlight flight;
	/// <summary>A walker's legs (it has no wheels either): the controls walk it.</summary>
	MgsvWalker walker;
	/// <summary>D-Horse's legs: the controls ride it.</summary>
	MgsvHorse horse;
	/// <summary>The Battle Gear's float: the controls drive it.</summary>
	MgsvBattleGear gear;
	Vector3 lastPosition;

	protected override void OnStart()
	{
		body = GetComponent<Rigidbody>();
		flight = GetComponent<MgsvHeliFlight>();
		walker = GetComponent<MgsvWalker>();
		horse = GetComponent<MgsvHorse>();
		gear = GetComponent<MgsvBattleGear>();
		compression = new float[Wheels.Count];
		roll = new float[Wheels.Count];
		shown = new float[Wheels.Count];
		lastPosition = WorldPosition;
		// Even drive when the file splits none
		float total = Wheels.Sum( w => w.Drive );
		if ( total <= 0f ) foreach ( var w in Wheels ) w.Drive = 1f / Math.Max( Wheels.Count, 1 );
	}

	internal PlayerController Driver => Seat.IsValid() ? Seat.GetOccupant() : null;

	public bool Disabled => GetComponent<MgsvVehicle>() is { Wrecked: true };

	/// <summary>Host: where the driver is aiming (the world point under their view), and which guns' triggers are down (bit per slot).</summary>
	public Vector3 AimPoint => crewAiming ? crewPoint : driverPoint;
	Vector3 driverPoint, crewPoint;
	public bool Aiming => ( Driver.IsValid() && sinceInput < 0.5f || crewAiming ) && !Disabled;
	/// <summary>Host: a soldier in the gunner's seat is aiming, not the player at the wheel: guns fire only once they're on target.</summary>
	public bool CrewAiming => crewAiming && !Disabled;
	bool crewAiming;
	public bool TriggerDown( int slot ) => Aiming && ( ( crewAiming ? crewTriggers : triggers ) & ( 1 << slot ) ) != 0;
	int triggers, crewTriggers;
	/// <summary>Host: since the driver last fired: the guns are theirs a while longer.</summary>
	TimeSince sinceDriverFired = 100f;

	/// <summary>Host: who is at the guns now: the soldier aiming them, else the driver, else the vehicle itself.</summary>
	internal GameObject Shooter => crewAiming && GunnerSeat.IsValid() && GunnerSeat.GetOccupant<MgsvSoldier>() is { } gunner ? gunner.GameObject
		: Driver is { } driver && driver.IsValid() ? driver.GameObject
		: GunnerSeat.IsValid() && GunnerSeat.GetOccupant<MgsvSoldier>() is { } idle ? idle.GameObject
		: Seat.IsValid() && Seat.GetOccupant<MgsvSoldier>() is { } pilot ? pilot.GameObject : GameObject.Root;

	/// <summary>A mortar: it reaches over what stands between.</summary>
	internal bool Lobs => Fixed && Primary is { Lobbed: true };

	/// <summary>The vehicle's guns (turrets, cannons, machine guns): the camera aims them freely.</summary>
	public bool Armed => Components.GetAll<MgsvVehicleGun>().Any();

	/// <summary>The driver's seat rides a turning bone (the ZHUK's turret hatch, a tank's cupola): his seated view turns with it.</summary>
	bool SeatRides => Seat.IsValid() && GetComponent<MgsvVehiclePose>() is { } pose && pose.Riders.Contains( Seat.GameObject );

	protected override void OnUpdate()
	{
		// The driver's machine reads the controls and sends them on, with what the view is on
		var driver = Driver;
		if ( driver.IsValid() && !driver.IsProxy )
		{
			var move = Input.AnalogMove;
			// Left positive, as a yaw is (the move's y is left)
			float throttle = Math.Clamp( move.x, -1f, 1f ), steer = Math.Clamp( move.y, -1f, 1f );
			bool handbrake = Input.Down( "jump" ), boost = Input.Down( "run" );
			if ( Input.Pressed( "attack1" ) ) sightSlot = 0;
			else if ( Input.Pressed( "attack2" ) ) sightSlot = 1;
			int fire = ( Input.Down( "attack1" ) ? 1 : 0 ) | ( Input.Down( "attack2" ) ? 2 : 0 ) | ( Input.Down( "reload" ) ? HornBit : 0 )
				| ( Input.Down( "duck" ) ? DescendBit : 0 ) | ( Input.Down( "walk" ) ? DungBit : 0 );
			// D-Horse's rider with a weapon out: the triggers and Reload are the weapon's, not the horse's
			if ( horse.IsValid() && ( driver.GetComponent<BaseInventoryComponent>() ?? driver.GetComponentInParent<BaseInventoryComponent>() ) is { ActiveItem: { } held } && held.IsValid() )
				fire &= ~( 1 | 2 | HornBit );
			if ( Input.Pressed( "flashlight" ) )
			{
				if ( Networking.IsHost ) SwitchLights();
				else AskLights();
			}
			var aim = ViewAim();
			if ( Networking.IsHost ) Controls( throttle, steer, handbrake, boost, aim, fire );
			else SendControls( throttle, steer, handbrake, boost, aim, fire );
		}
		ShowWheels();
	}

	/// <summary>The point the local view looks at (past this vehicle), out to 800 m.</summary>
	Vector3 ViewAim()
	{
		var camera = Scene.Camera;
		if ( !camera.IsValid() ) return WorldPosition + WorldRotation.Forward * 100f * Metre;
		// The view as composed (the chase camera in third person moves it off the camera's own transform)
		var view = camera.View;
		var from = view.Position;
		var ahead = view.Rotation.Forward;
		var to = from + ahead * 800f * Metre;
		// In third person, from beside the vehicle on: what stands between the camera and it (sandbags round a gun) isn't
		// what is aimed at. At a gun that stands still, from past its muzzle.
		if ( Driver is { ThirdPerson: true } )
			from += ahead * MathF.Max( 0f, Vector3.Dot( WorldPosition + Vector3.Up * CameraHeight * 0.6f - from, ahead ) + ( Fixed ? 2.5f * Metre : 0f ) );
		var trace = Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "playerclip", "player" ).Run();
		return trace.Hit ? trace.HitPosition : to;
	}

	const int HornBit = 4, DescendBit = 8, DungBit = 16;

	[Rpc.Host]
	void AskLights()
	{
		var driver = Driver;
		if ( driver.IsValid() && driver.Network.Owner == Rpc.Caller ) SwitchLights();
	}

	void SwitchLights() => LightsOn = !LightsOn;

	[Rpc.Host( NetFlags.Unreliable )]
	void SendControls( float throttle, float steer, bool handbrake, bool boost, Vector3 aim, int fire )
	{
		var driver = Driver;
		if ( !driver.IsValid() || driver.Network.Owner != Rpc.Caller ) return;
		Controls( throttle, steer, handbrake, boost, aim, fire );
	}

	void Controls( float throttle, float steer, bool handbrake, bool boost, Vector3 aim, int fire )
	{
		inThrottle = Math.Clamp( throttle, -1f, 1f );
		inSteer = Math.Clamp( steer, -1f, 1f );
		inHandbrake = handbrake;
		inBoost = boost;
		driverPoint = aim;
		triggers = fire;
		if ( ( fire & 3 ) != 0 ) sinceDriverFired = 0;
		sinceInput = 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( Fixed )
		{
			if ( Networking.IsHost ) CrewAim();
			return;
		}
		if ( !Networking.IsHost || !body.IsValid() || body.PhysicsBody is not { } physics || Wheels.Count == 0 && flight is null && walker is null && horse is null && gear is null ) return;
		float dt = Time.Delta;
		if ( dt <= 0f ) return;
		if ( flight.IsValid() )
		{
			Fly( physics, dt );
			return;
		}
		if ( walker.IsValid() )
		{
			Walk( physics, dt );
			return;
		}
		if ( horse.IsValid() )
		{
			Ride( physics, dt );
			return;
		}
		if ( gear.IsValid() )
		{
			Hover( physics, dt );
			return;
		}

		Running = Seat.IsValid() && Seat.IsOccupied && !Disabled;
		Horn = Driver.IsValid() && sinceInput < 0.5f && ( triggers & HornBit ) != 0 && !Disabled;
		CrewAim();
		bool crewDriving = CrewDrive();

		// Nobody driving (or the input stopped coming): coast to a stop
		bool driven = ( Driver.IsValid() && sinceInput < 0.5f || crewDriving ) && !Disabled;
		float wantThrottle = driven ? inThrottle : 0f, wantSteer = driven ? inSteer : 0f;
		bool handbrake = driven ? inHandbrake : true;

		var rotation = WorldRotation;
		var up = rotation.Up;
		var forward = rotation.Forward;
		var velocity = physics.Velocity;
		float forwardSpeed = velocity.Dot( forward );
		float mobility = Mobility;
		float top = TopSpeed * Mph * ( inBoost ? 1.15f : 1f ) * MathF.Max( mobility, 0.05f ), back = ReverseSpeed * Mph * MathF.Max( mobility, 0.05f );
		float speedShare = Math.Clamp( MathF.Abs( forwardSpeed ) / MathF.Max( top, 1f ), 0f, 1f );

		// Steering eases in, less of it at speed
		float lockDegrees = MathX.Lerp( SteerLock, SteerAtSpeed, speedShare );
		Steer = Steer.Approach( wantSteer, dt * 3f );
		Throttle = wantThrottle;

		// Forward or back: pushing against the way it's rolling brakes first
		bool braking = MathF.Abs( wantThrottle ) > 0.05f && MathF.Sign( wantThrottle ) != MathF.Sign( forwardSpeed ) && MathF.Abs( forwardSpeed ) > 1f * Metre;
		float drive = braking ? 0f : wantThrottle;
		if ( drive > 0f && forwardSpeed > top ) drive = 0f;
		if ( drive < 0f && forwardSpeed < -back ) drive = 0f;
		Rev = MathX.Lerp( Rev, Math.Clamp( speedShare + MathF.Abs( drive ) * 0.15f, 0f, 1f ), dt * 4f );
		// Its tyres shot out (or a tread broken): it goes nowhere under its own power
		if ( mobility <= 0f ) drive = 0f;
		float push = MathF.Abs( drive ) > 0f ? Acceleration * Metre * physics.Mass * Curve( Rev ) * drive : 0f;
		BrakeLights = braking || driven && handbrake;
		float slip = 0f;

		var gravity = Scene.PhysicsWorld.Gravity.Length * MathF.Max( body.GravityScale, 0f );
		float share = physics.Mass / Wheels.Count;
		float weight = share * gravity;
		bool parked = MathF.Abs( wantThrottle ) < 0.05f && velocity.Length < 1.5f * Metre;

		for ( int i = 0; i < Wheels.Count; i++ )
		{
			var wheel = Wheels[i];
			bool flat = ( FlatTyres & ( 1 << i ) ) != 0;
			float radius = flat && !Tracked ? wheel.Radius * FlatRadius : wheel.Radius;
			float travel = MathF.Max( wheel.Travel, 1f );
			float stiffness = MathF.Max( wheel.Stiffness, 0.5f ) * 2f * weight / travel;
			float rest = weight / stiffness;
			var hard = WorldTransform.PointToWorld( wheel.Rest + Vector3.Up * ( travel - rest ) );
			var trace = Scene.Trace.Ray( hard, hard - up * ( travel + radius ) ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "ragdoll", "debris" ).Run();
			if ( !trace.Hit )
			{
				compression[i] = 0f;
				continue;
			}
			float squeeze = Math.Clamp( travel + radius - trace.Distance, 0f, travel * 1.5f );
			// Touching down: no closing speed from nothing (the damper would kick it off the ground)
			float closing = compression[i] > 0f ? ( squeeze - compression[i] ) / dt : 0f;
			compression[i] = squeeze;
			float damping = 2f * 0.35f * MathF.Sqrt( stiffness * share );
			float load = MathF.Max( 0f, stiffness * squeeze + damping * closing );
			if ( squeeze > travel ) load += stiffness * 6f * ( squeeze - travel );
			physics.ApplyImpulseAt( trace.HitPosition, up * load * dt );

			// The tyre: along it the drive or brake, across it all the grip it has, within its grip
			var normal = trace.Normal;
			var heading = wheel.Steers && !Tracked ? Rotation.FromAxis( up, Steer * lockDegrees ) * forward : forward;
			var along = ( heading - normal * heading.Dot( normal ) ).Normal;
			var across = normal.Cross( along ).Normal;
			var contactVelocity = physics.GetVelocityAtPoint( trace.HitPosition );
			if ( trace.Body is { } ground && ground.BodyType == PhysicsBodyType.Dynamic ) contactVelocity -= ground.GetVelocityAtPoint( trace.HitPosition );
			float rolling = contactVelocity.Dot( along ), sliding = contactVelocity.Dot( across );
			float limit = MathF.Max( wheel.Grip, 0.1f ) * ( flat ? 0.55f : 1f ) * MathF.Min( load, weight * 3f );
			if ( !Tracked ) slip = MathF.Max( slip, ( MathF.Abs( sliding ) - 2.5f * Metre ) / ( 8f * Metre ) );

			// Held sideways and stopped a part each step, not all at once: the tyres sit under and off the centre of
			// mass, so every wheel cancelling its own slide in one step overshoots through the body's turn and sets it
			// shaking (a heavy hull's eight wheels badly)
			float side = -sliding * share / dt * TyreHold;
			if ( handbrake && wheel.Handbrake && driven ) side *= 0.35f;
			if ( Tracked && MathF.Abs( Steer ) > 0.05f ) side *= 0.5f;

			float lengthwise = push * wheel.Drive;
			if ( Tracked )
			{
				// Each track drives its own way: turning slows one side and speeds the other
				float turn = Steer * wheel.Side;
				float pivot = mobility > 0f ? Acceleration * Metre * physics.Mass * wheel.Drive * 0.8f : 0f;
				lengthwise = lengthwise * ( 1f - MathF.Abs( turn ) * 0.5f ) - pivot * turn;
			}
			bool stopping = braking || parked || ( handbrake && wheel.Handbrake );
			if ( stopping )
			{
				float stop = -rolling * share / dt * TyreHold;
				float brake = Braking * Metre * share;
				lengthwise += Math.Clamp( stop, -brake, brake );
			}
			else lengthwise -= rolling * share * ( flat ? 0.25f : 0.02f );

			var force = along * lengthwise + across * side;
			if ( force.Length > limit ) force = force.Normal * limit;
			physics.ApplyImpulseAt( trace.HitPosition, force * dt );
			if ( trace.Body is { } other && other.BodyType == PhysicsBodyType.Dynamic ) other.ApplyImpulseAt( trace.HitPosition, -force * dt );
		}
		Slip = MathX.Lerp( Slip, Math.Clamp( slip, 0f, 1f ), dt * 8f );
	}

	/// <summary>
	/// Host: a helicopter's step. The pilot's stick flies it (jump climbs, duck sinks, reload throws flares); a soldier at
	/// the controls flies it himself (<see cref="CrewFly"/>); the guns and the crew as on the ground.
	/// </summary>
	void Fly( PhysicsBody physics, float dt )
	{
		CrewAim();
		bool piloted = Driver.IsValid() && sinceInput < 0.5f && !Disabled;
		bool soldier = !Driver.IsValid() && Seat.IsValid() && Seat.GetOccupant<MgsvSoldier>() is not null && !Disabled;
		float climb = piloted ? ( inHandbrake ? 1f : 0f ) - ( ( triggers & DescendBit ) != 0 ? 1f : 0f ) : 0f;
		if ( soldier ) climb = CrewFly( physics );
		bool flown = piloted || soldier;
		flight.Fly( physics, dt, flown || Driver.IsValid() && !Disabled, Disabled, flown ? inThrottle : 0f, flown ? inSteer : 0f, climb, piloted && inBoost );
		if ( piloted && ( triggers & HornBit ) != 0 ) flight.Flare();
		Running = flight.Spin > 0.05f;
		Rev = flight.Work;
		Throttle = flown ? inThrottle : 0f;
		Steer = flown ? inSteer : 0f;
		Horn = false;
		BrakeLights = false;
		Slip = 0f;
	}

	/// <summary>How high a soldier keeps a helicopter over what's under it, how far off he keeps from whom he's after (units), and his best speed.</summary>
	const float HoverHeight = 20f * Metre, FlyKeep = 35f * Metre, CrewAirspeed = 22f * Metre;

	/// <summary>
	/// Host: a soldier flying a helicopter: up to <see cref="HoverHeight"/> over the ground (and over what's in his way) and
	/// roaming round where he took off (<see cref="Roam"/>); whom he or his gunner has spotted, or where they're hunting them,
	/// he turns to and flies at, stopping <see cref="FlyKeep"/> off with the nose on them. Sets the stick; returns the climb.
	/// </summary>
	float CrewFly( PhysicsBody physics )
	{
		flyHome ??= WorldPosition;
		var facing = Rotation.FromYaw( WorldRotation.Yaw() );
		float ahead = physics.Velocity.Dot( facing.Forward );
		SceneTraceResult Probe( Vector3 from, Vector3 to ) => Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "player", "ragdoll", "debris", "npc" ).Run();

		// Over the higher of what's under it and what it's about to be over
		var here = WorldPosition + Vector3.Up * 2f * Metre;
		float reach = 12f * Metre + MathF.Max( ahead, 0f ) * 2f;
		float floor = float.MinValue;
		foreach ( float off in new[] { 0f, reach * 0.5f, reach } )
			if ( Probe( here + facing.Forward * off, here + facing.Forward * off + Vector3.Down * 300f * Metre ) is { Hit: true, StartedSolid: false } under )
				floor = MathF.Max( floor, under.HitPosition.z );
		// Nothing below for 300 m: it keeps its height
		float climb = floor == float.MinValue ? 0f : Math.Clamp( ( floor + HoverHeight - WorldPosition.z ) / ( 4f * Metre ), -0.6f, 1f );
		bool blocked = Probe( here, here + facing.Forward * reach ).Hit;
		if ( blocked ) climb = 1f;

		float wantSpeed = 0f;
		inSteer = 0f;
		if ( ( Hunted( GunnerSeat ) ?? Hunted( Seat ) ) is { } goal && flight.Airborne )
		{
			var local = facing.Inverse * ( goal - WorldPosition ).WithZ( 0f );
			float bearing = MathF.Atan2( local.y, local.x ).RadianToDegree(), past = local.Length - FlyKeep;
			inSteer = Math.Clamp( bearing / 30f, -1f, 1f );
			if ( MathF.Abs( bearing ) < 40f && MathF.Abs( past ) > 5f * Metre ) wantSpeed = Math.Clamp( past * 0.35f, -6f * Metre, CrewAirspeed );
			roamTo = null;
		}
		else if ( flight.Airborne && climb < 0.5f && Roam() is { } place )
		{
			// Easy: slower than after someone, and slower still through a turn
			var local = facing.Inverse * ( place - WorldPosition ).WithZ( 0f );
			float bearing = MathF.Atan2( local.y, local.x ).RadianToDegree();
			inSteer = Math.Clamp( bearing / 45f, -0.6f, 0.6f );
			wantSpeed = MathF.Abs( bearing ) > 60f ? 0f : Math.Clamp( local.Length * 0.35f, 2f * Metre, RoamAirspeed ) * ( 1f - MathF.Abs( bearing ) / 90f );
		}
		if ( blocked ) wantSpeed = MathF.Min( wantSpeed, 0f );
		// Leaning to reach that speed, and against any drift when hovering
		inThrottle = Math.Clamp( ( wantSpeed - ahead ) / ( 8f * Metre ), -1f, 1f );
		return climb;
	}

	/// <summary>How far from where he took off a soldier roams in a helicopter (units), and how fast.</summary>
	const float RoamRadius = 90f * Metre, RoamAirspeed = 12f * Metre;
	Vector3? flyHome, roamTo;
	TimeUntil roamWait, roamUntil;

	/// <summary>
	/// Host: where a soldier with nobody to hunt flies next: one place after another round where he took off, each with
	/// ground under it and nothing between, hovering a few seconds at each. Null while he hovers.
	/// </summary>
	Vector3? Roam()
	{
		if ( roamTo is { } to )
		{
			if ( ( to - WorldPosition ).WithZ( 0f ).Length > 8f * Metre && roamUntil > 0f ) return to;
			roamTo = null;
			roamWait = Game.Random.Float( 2f, 6f );
		}
		if ( roamWait > 0f || flyHome is not { } home ) return null;
		// None open this time (he's among tall buildings): he looks again in a second
		roamWait = 1f;
		for ( int i = 0; i < 8; i++ )
		{
			var place = home + Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ).Forward * RoamRadius * MathF.Sqrt( Game.Random.Float( 0.05f, 1f ) );
			place = place.WithZ( WorldPosition.z );
			if ( ( place - WorldPosition ).Length < 25f * Metre ) continue;
			SceneTraceResult Probe( Vector3 from, Vector3 end ) => Scene.Trace.Ray( from, end ).IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "trigger", "player", "ragdoll", "debris", "npc" ).Run();
			if ( Probe( WorldPosition + Vector3.Up * 2f * Metre, place + Vector3.Up * 2f * Metre ).Hit || !Probe( place, place + Vector3.Down * 300f * Metre ).Hit ) continue;
			roamTo = place;
			roamUntil = 30f;
			return place;
		}
		return null;
	}

	/// <summary>Host: where the soldier in this seat has someone, or is hunting them; null when he's after nobody.</summary>
	static Vector3? Hunted( BaseChair seat ) => !seat.IsValid() || seat.GetOccupant<MgsvSoldier>() is not { } soldier ? null
		: soldier.Awareness == SoldierAwareness.Spotted && soldier.SpottedTarget.IsValid() ? soldier.TargetPoint
		: soldier.Phase == SoldierPhase.Alert ? soldier.LastKnown : null;

	/// <summary>
	/// Host: a walker's step. The pilot's stick walks it where the view looks (Run rolls, Duck steps slowly); a soldier
	/// at the controls faces whom he's spotted and closes to a fighting distance, the guns as on the other vehicles.
	/// </summary>
	void Walk( PhysicsBody physics, float dt )
	{
		CrewAim();
		bool piloted = Driver.IsValid() && sinceInput < 0.5f && !Disabled;
		var soldier = !Driver.IsValid() && Seat.IsValid() && !Disabled ? Seat.GetOccupant<MgsvSoldier>() : null;
		float forward = 0f, side = 0f;
		Vector3? face = null;
		if ( piloted )
		{
			forward = inThrottle;
			side = inSteer;
			face = AimPoint;
		}
		else if ( soldier is not null )
		{
			Vector3? goal = soldier.Awareness == SoldierAwareness.Spotted && soldier.SpottedTarget.IsValid() ? soldier.TargetPoint
				: soldier.Phase == SoldierPhase.Alert ? soldier.LastKnown : null;
			face = crewAiming ? AimPoint : goal;
			driveHome ??= WorldPosition;
			bool patrolling = goal is null && Patrol() is not null;
			if ( goal is not null ) patrolTo = null;
			if ( ( patrolling ? patrolTo : goal ) is { } point && ( patrolling || ( point - WorldPosition ).WithZ( 0f ).Length > ( soldier.SeesTarget ? 18f : 8f ) * Metre ) )
			{
				// Along the navmesh's path; it faces the way it walks until it's in range
				var next = Waypoint( point );
				if ( !crewAiming ) face = next;
				var local = WorldTransform.PointToLocal( next );
				float bearing = MathF.Atan2( local.y, local.x ).RadianToDegree();
				forward = MathF.Abs( bearing ) > 45f ? 0.2f : patrolling ? 0.5f : 1f;
			}
		}
		bool someone = piloted || soldier is not null || Driver.IsValid() && !Disabled;
		walker.Walk( physics, dt, someone, Disabled, forward, side, face, piloted && inBoost, piloted && ( triggers & DescendBit ) != 0 );
		Running = Seat.IsValid() && Seat.IsOccupied && !Disabled;
		Rev = Math.Clamp( physics.Velocity.WithZ( 0f ).Length / ( walker.RollSpeed * Metre ), 0f, 1f );
		Throttle = forward;
		Steer = side;
		Horn = false;
		BrakeLights = false;
		Slip = 0f;
	}

	/// <summary>Host: D-Horse's step: the rider's stick steers it from the view's heading (Run gallops, Duck walks, Jump jumps, Reload rears, secondary drops dung).</summary>
	void Ride( PhysicsBody physics, float dt )
	{
		bool ridden = Driver.IsValid() && sinceInput < 0.5f && !Disabled;
		horse.Ride( physics, dt, ridden, Disabled, ridden ? inThrottle : 0f, ridden ? inSteer : 0f, ridden ? AimPoint : null,
			ridden && inBoost, ridden && ( triggers & DescendBit ) != 0, ridden && inHandbrake, ridden && ( triggers & HornBit ) != 0, ridden && ( triggers & ( 2 | DungBit ) ) != 0 );
		Running = false;
		Rev = 0f;
		Throttle = inThrottle;
		Steer = inSteer;
		Horn = false;
		BrakeLights = false;
		Slip = 0f;
	}

	/// <summary>Host: the Battle Gear's step: the stick runs it from the view's heading (Run dashes), Duck squats it to fire and back.</summary>
	void Hover( PhysicsBody physics, float dt )
	{
		bool piloted = Driver.IsValid() && sinceInput < 0.5f && !Disabled;
		gear.Drive( physics, dt, piloted, Disabled, piloted ? inThrottle : 0f, piloted ? inSteer : 0f, piloted ? AimPoint : null,
			piloted && inBoost, piloted && ( triggers & DescendBit ) != 0 );
		Running = Seat.IsValid() && Seat.IsOccupied && !Disabled;
		Rev = Math.Clamp( physics.Velocity.WithZ( 0f ).Length / ( gear.DashSpeed * Metre ), 0f, 1f );
		Throttle = piloted ? inThrottle : 0f;
		Steer = piloted ? inSteer : 0f;
		Horn = false;
		BrakeLights = false;
		Slip = 0f;
	}

	/// <summary>A flat tyre's height, of a whole one's.</summary>
	const float FlatRadius = 0.72f;

	/// <summary>
	/// Host: a hit at <paramref name="point"/> in the game's numbers (<paramref name="damage"/> times
	/// <paramref name="impact"/> over the tyres' resistance): the wheel it hit (within its radius of the hub; a blast's
	/// reaches further) wears down, and goes flat when it's spent. A tank's tread takes the hits on its side together and
	/// breaks whole.
	/// </summary>
	public void ShotAt( Vector3 point, float damage, float impact, bool blast = false )
	{
		if ( !Networking.IsHost || TyreLife <= 0f || damage <= 0f ) return;
		tyreDamage = tyreDamage.Length == Wheels.Count ? tyreDamage : new float[Wheels.Count];
		float applied = damage * MathF.Min( impact / MathF.Max( TyreResistance, 1f ), 1f );
		int hit = -1;
		float nearest = float.MaxValue;
		for ( int i = 0; i < Wheels.Count; i++ )
		{
			var hub = WorldTransform.PointToWorld( Wheels[i].Rest );
			float distance = hub.Distance( point );
			if ( distance > Wheels[i].Radius * 1.25f + ( blast ? 1.5f * Metre : 0f ) || distance >= nearest ) continue;
			nearest = distance;
			hit = i;
		}
		if ( hit < 0 || ( FlatTyres & ( 1 << hit ) ) != 0 ) return;
		// A tread: the hits count on the first wheel of its side
		int slot = hit;
		if ( Tracked ) for ( int i = 0; i < Wheels.Count; i++ ) if ( Wheels[i].Side == Wheels[hit].Side ) { slot = i; break; }
		tyreDamage[slot] += applied;
		if ( tyreDamage[slot] < TyreLife ) return;
		if ( Tracked ) { for ( int i = 0; i < Wheels.Count; i++ ) if ( Wheels[i].Side == Wheels[hit].Side ) FlatTyres |= 1 << i; }
		else FlatTyres |= 1 << hit;
		Popped( WorldTransform.PointToWorld( Wheels[hit].Rest ) );
	}

	float[] tyreDamage = Array.Empty<float>();

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void Popped( Vector3 at ) => MgsvVehicleSounds.Play( TyreEvent, at, 1f, 60f );

	// A soldier at the wheel

	[ConVar( "mgsv_vehicle_patrol", Help = "How far (metres) from where it was put a crewed MGSV vehicle drives about while its crew has nobody to fight; 0: it waits there" )]
	public static float PatrolRadius { get; set; } = 70f;

	const float PatrolSpeed = 6f * Metre;

	/// <summary>Host: the soldier at the wheel stops and stands (his men are getting out).</summary>
	internal bool Halts { get; set; }

	TimeUntil backingOff;
	float backSteer;
	/// <summary>Host: since the crew's vehicle last got anywhere while it meant to.</summary>
	TimeSince sinceMoved;
	/// <summary>Host: where the crew's driving started from (they patrol round it), where they're patrolling to, and how long they stop or try.</summary>
	Vector3? driveHome, patrolTo;
	TimeUntil patrolWait, patrolUntil;
	/// <summary>Host: in a fight, the place he moves to next round whom they're fighting, and how long he stands or tries.</summary>
	Vector3? flankTo;
	TimeUntil flankWait, flankUntil;

	/// <summary>Host: somebody of the crew sees whom they're fighting.</summary>
	bool CrewSees => Seat.IsValid() && Seat.GetOccupant<MgsvSoldier>() is { SeesTarget: true } || GunnerSeat.IsValid() && GunnerSeat.GetOccupant<MgsvSoldier>() is { SeesTarget: true };

	/// <summary>
	/// Host: with no player driving, a soldier at the wheel drives. With nobody to fight he patrols (<see cref="Patrol"/>).
	/// Whom he or his gunner has spotted (or where they're hunting them) he drives at along the navmesh's path (round
	/// buildings and walls, a few metres of it ahead at a time; straight at them where there's no navmesh or no path), up to
	/// a fighting distance, nearer while nobody aboard sees them; there he stands a few seconds, then moves to another side
	/// of them. Blocked or stuck, he backs off turning away, then tries again.
	/// </summary>
	bool CrewDrive()
	{
		if ( Driver.IsValid() || Disabled || !Seat.IsValid() || Seat.GetOccupant<MgsvSoldier>() is null ) return false;
		driveHome ??= WorldPosition;
		inBoost = false;
		inHandbrake = Halts;
		if ( Halts )
		{
			inThrottle = inSteer = 0f;
			sinceMoved = 0;
			return true;
		}
		if ( backingOff > 0f )
		{
			inThrottle = -0.6f;
			inSteer = backSteer;
			sinceMoved = 0;
			return true;
		}
		Vector3 to;
		float speed = 0f; // as fast as it likes
		if ( ( Hunted( Seat ) ?? Hunted( GunnerSeat ) ) is { } point )
		{
			patrolTo = null;
			bool sees = CrewSees;
			float keep = ( !sees ? 8f : Armed ? 25f : 12f ) * Metre;
			if ( flankTo is { } side && ( side.WithZ( 0f ).Distance( WorldPosition.WithZ( 0f ) ) < 8f * Metre || flankUntil <= 0f ) )
			{
				flankTo = null;
				flankWait = Game.Random.Float( 3f, 6f );
			}
			if ( flankTo is null && point.WithZ( 0f ).Distance( WorldPosition.WithZ( 0f ) ) < keep )
			{
				if ( flankWait <= 0f && sees ) Flank( point, keep );
				if ( flankTo is null )
				{
					// Standing to shoot: a tank turning to face them
					inThrottle = 0f;
					inSteer = Tracked ? Math.Clamp( Bearing( point ) / 30f, -1f, 1f ) : 0f;
					sinceMoved = 0;
					return true;
				}
			}
			to = flankTo ?? point;
		}
		else
		{
			flankTo = null;
			if ( Patrol() is not { } place )
			{
				inThrottle = 0f;
				inSteer = 0f;
				sinceMoved = 0;
				return true;
			}
			to = place;
			speed = PatrolSpeed;
		}

		// Steer for the path's next point some way ahead
		float bearing = Bearing( Waypoint( to ) );
		if ( MathF.Abs( Speed ) > 0.5f * Metre ) sinceMoved = 0;
		// Something solid just ahead at the bumper (not a slope it can climb), or going nowhere: back off, turning the other way
		var bumper = WorldTransform.PointToWorld( new Vector3( 0f, 0f, 40f ) );
		var ahead = Scene.Trace.Ray( bumper, bumper + WorldRotation.Forward * ( 6f * Metre + MathF.Max( Speed, 0f ) * 0.5f ) )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "ragdoll", "debris", "npc" ).Run();
		bool wall = ahead.Hit && ahead.Normal.z < 0.6f && ahead.Body is { BodyType: not PhysicsBodyType.Dynamic } && MathF.Abs( Speed ) < 2f * Metre && inThrottle > 0.1f;
		if ( wall || sinceMoved > 3f )
		{
			// Stuck on patrol: somewhere else next
			if ( !wall ) patrolTo = flankTo = null;
			backingOff = 2f;
			backSteer = bearing > 0f ? -1f : 1f;
			return true;
		}
		inSteer = Math.Clamp( bearing / 30f, -1f, 1f );
		inThrottle = MathF.Abs( bearing ) > 100f && !Tracked ? -0.5f : MathF.Abs( bearing ) > 60f ? 0.35f : 0.75f;
		if ( inThrottle < 0f ) inSteer = -inSteer;
		else if ( speed > 0f ) inThrottle = Math.Clamp( ( speed - Speed ) / ( 3f * Metre ), -0.4f, inThrottle );
		return true;
	}

	/// <summary>Which way a place lies from its nose (degrees, left positive).</summary>
	float Bearing( Vector3 place )
	{
		var local = WorldTransform.PointToLocal( place );
		return MathF.Atan2( local.y, local.x ).RadianToDegree();
	}

	/// <summary>
	/// Host: where a crew with nobody to fight drives next: one place after another within <see cref="PatrolRadius"/> of where
	/// they started, each with a way there wide enough for it, stopping a few seconds at each. Null while it stands.
	/// </summary>
	Vector3? Patrol()
	{
		if ( PatrolRadius <= 0f || driveHome is not { } home ) return null;
		if ( patrolTo is { } to )
		{
			if ( to.WithZ( 0f ).Distance( WorldPosition.WithZ( 0f ) ) > 8f * Metre && patrolUntil > 0f ) return to;
			patrolTo = null;
			patrolWait = Game.Random.Float( 3f, 8f );
		}
		if ( patrolWait > 0f ) return null;
		// None open this time: he looks again in a second
		patrolWait = 1f;
		var navmesh = Scene.NavMesh is { IsEnabled: true } mesh ? mesh : null;
		for ( int i = 0; i < 4; i++ )
		{
			Vector3? found = navmesh is not null ? navmesh.GetRandomPoint( home, PatrolRadius * Metre )
				: home + Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ).Forward * PatrolRadius * Metre * MathF.Sqrt( Game.Random.Float( 0.05f, 1f ) );
			if ( found is not { } place || place.WithZ( 0f ).Distance( WorldPosition.WithZ( 0f ) ) < 18f * Metre || !WayOpen( place ) ) continue;
			patrolTo = place;
			patrolUntil = 45f;
			return place;
		}
		return null;
	}

	/// <summary>Host: picks the place to fight from next: another side of them, about as far off, with a way there. Tried once a second.</summary>
	void Flank( Vector3 target, float keep )
	{
		flankWait = 1f;
		var off = ( WorldPosition - target ).WithZ( 0f ).Normal;
		for ( int i = 0; i < 4; i++ )
		{
			float turn = Game.Random.Float( 50f, 110f ) * ( Game.Random.Int( 0, 1 ) == 0 ? -1f : 1f );
			var place = target.WithZ( WorldPosition.z ) + Rotation.FromYaw( turn ) * off * keep * Game.Random.Float( 0.8f, 1.2f );
			if ( Scene.NavMesh is { IsEnabled: true } navmesh )
			{
				if ( navmesh.GetClosestPoint( place, 5f * Metre ) is not Vector3 snapped ) continue;
				place = snapped;
			}
			if ( !WayOpen( place ) ) continue;
			flankTo = place;
			flankUntil = 15f;
			return;
		}
	}

	/// <summary>Host: whether the way to a place (the navmesh's path; with none, straight there over ground) has room for it all along.</summary>
	bool WayOpen( Vector3 place )
	{
		float half = MathF.Max( 0.8f * Metre, Wheels.Count > 0 ? Wheels.Max( w => MathF.Abs( w.Rest.y ) ) : 0f ) + 0.2f * Metre;
		var lift = Vector3.Up * ( half + 0.5f * Metre );
		SceneTrace Clear( SceneTrace trace ) => trace.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "ragdoll", "debris", "npc" );
		List<Vector3> way;
		if ( Scene.NavMesh is { IsEnabled: true } navmesh )
		{
			if ( PathTo( navmesh, place ) is not { } path ) return false;
			way = path;
		}
		else
		{
			way = new() { WorldPosition, place };
			for ( float at = 0.25f; at <= 1f; at += 0.25f )
			{
				var over = Vector3.Lerp( WorldPosition, place, at );
				if ( !Clear( Scene.Trace.Ray( over + Vector3.Up * 2f * Metre, over + Vector3.Down * 3f * Metre ) ).Run().Hit ) return false;
			}
		}
		for ( int i = 1; i < way.Count; i++ )
			if ( Clear( Scene.Trace.Sphere( half, way[i - 1] + lift, way[i] + lift ) ).Run() is { Hit: true, StartedSolid: false } ) return false;
		return true;
	}

	/// <summary>The navmesh's path from here to a place, or null when there's none.</summary>
	List<Vector3> PathTo( Sandbox.Navigation.NavMesh navmesh, Vector3 place )
	{
		var path = navmesh.CalculatePath( new Sandbox.Navigation.CalculatePathRequest { Start = WorldPosition, Target = place } );
		return path.IsValid && path.Status != Sandbox.Navigation.NavMeshPathStatus.PathNotFound && path.Points.Count >= 2 ? path.Points.Select( p => p.Position ).ToList() : null;
	}

	/// <summary>The crew driver's path (refreshed every second or when the goal moves), and how far along it he is.</summary>
	List<Vector3> route;
	Vector3 routeGoal;
	TimeSince sinceRoute = 10f;

	/// <summary>How far ahead on the path he steers for: further at speed, so he takes corners wide rather than late.</summary>
	float Lookahead => 7f * Metre + MathF.Abs( Speed ) * 0.6f;

	/// <summary>Host: where to steer to reach <paramref name="goal"/>: the first path point at least <see cref="Lookahead"/> off.</summary>
	Vector3 Waypoint( Vector3 goal )
	{
		var navmesh = Scene.NavMesh;
		if ( navmesh is null || !navmesh.IsEnabled ) return goal;
		if ( sinceRoute > 1f || routeGoal.Distance( goal ) > 4f * Metre )
		{
			sinceRoute = 0;
			routeGoal = goal;
			route = PathTo( navmesh, goal );
		}
		if ( route is null ) return goal;
		// Drop the points behind or under it, then aim at the first one far enough off
		float reach = Lookahead;
		while ( route.Count > 1 && route[0].WithZ( 0f ).Distance( WorldPosition.WithZ( 0f ) ) < reach * 0.5f ) route.RemoveAt( 0 );
		foreach ( var p in route )
			if ( p.WithZ( 0f ).Distance( WorldPosition.WithZ( 0f ) ) >= reach ) return p;
		return route[^1];
	}

	// A soldier manning the guns

	TimeSince sinceBurst;

	/// <summary>
	/// Host: a soldier in the gunner's seat aims at whom he's spotted and fires while he sees them. With a player at the
	/// wheel only a friendly one does, and not while the player uses the guns themself.
	/// </summary>
	void CrewAim()
	{
		crewAiming = false;
		if ( Disabled || !GunnerSeat.IsValid() || GunnerSeat.GetOccupant<MgsvSoldier>() is not { } gunner ) return;
		if ( Driver is { } driver && driver.IsValid() && ( sinceDriverFired < 3f || gunner.GetDisposition( driver.GameObject ) != Sandbox.Npcs.Disposition.Friendly ) ) return;
		if ( Fixed && Primary is { Lobbed: true } mortar )
		{
			CrewLob( gunner, mortar );
			return;
		}
		if ( gunner.Awareness != SoldierAwareness.Spotted || !gunner.SpottedTarget.IsValid() )
		{
			// At a gun of its own he has nothing else to look along: it stays on where he last knew them to be
			if ( !Fixed || gunner.LastKnown is not { } last ) return;
			crewAiming = true;
			crewPoint = last + Vector3.Up * 40f;
			crewTriggers = 0;
			return;
		}
		crewAiming = true;
		crewPoint = gunner.TargetPoint;
		// Bursts: about two seconds on, one off, while he can see them
		if ( sinceBurst > 3f ) sinceBurst = 0;
		crewTriggers = gunner.SeesTarget && !gunner.HoldsFire ? ( sinceBurst < 2f ? 3 : 1 ) : 0;
		// A friendly one minds the players and his own in the way
		if ( crewTriggers != 0 && gunner.Faction == Sandbox.Npcs.Factions.Ally && SquadFire.FriendInLine( gunner, gunner.EyePosition, crewPoint, 1.5f ) ) crewTriggers = 0;
	}

	/// <summary>How far a mortar crew's first round goes astray, and how near they get once they've found the range, metres.</summary>
	const float LobMiss = 13f, LobHit = 4f;

	/// <summary>Rounds it takes them to find it, and how far the target may have moved meanwhile (metres).</summary>
	const int LobRounds = 4;
	const float LobMoved = 15f;

	Vector3 lobAt, lobAstray;
	int lobFrom, lobShot = -1;

	/// <summary>
	/// Host: a soldier at a mortar. He needn't see anyone: he lobs at where his side last knew them to be, each round nearer
	/// the mark until they move on, and none near his own.
	/// </summary>
	void CrewLob( MgsvSoldier gunner, MgsvVehicleGun mortar )
	{
		if ( gunner.LobTarget is not { } target ) return;
		if ( lobShot < 0 || target.Distance( lobAt ) > LobMoved * Metre ) { lobAt = target; lobFrom = mortar.Shots; lobShot = -1; }
		if ( lobShot != mortar.Shots )
		{
			lobShot = mortar.Shots;
			float astray = MathX.Lerp( LobMiss, LobHit, Math.Clamp( ( mortar.Shots - lobFrom ) / (float)LobRounds, 0f, 1f ) ) * Metre;
			lobAstray = Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ).Forward * astray * Game.Random.Float( 0.6f, 1f );
		}
		crewAiming = true;
		crewPoint = target + lobAstray;
		crewTriggers = gunner.MayLob( crewPoint, mortar ) ? 1 : 0;
	}

	/// <summary>The torque curve's height at a share of its range, over its peak (0-1); flat when there's none.</summary>
	float Curve( float at )
	{
		int n = Math.Min( CurveRpm.Count, CurveTorque.Count );
		if ( n < 2 ) return 1f;
		// The range used: from the first point to the last but one (the last is the cut-off)
		int last = Math.Max( 1, n - 2 );
		float rpm = MathX.Lerp( CurveRpm[0], CurveRpm[last], Math.Clamp( at, 0f, 1f ) );
		float peak = CurveTorque.Take( n ).Max();
		if ( peak <= 0f ) return 1f;
		for ( int i = 1; i < n; i++ )
		{
			if ( rpm > CurveRpm[i] ) continue;
			float span = CurveRpm[i] - CurveRpm[i - 1];
			float t = span > 0f ? ( rpm - CurveRpm[i - 1] ) / span : 0f;
			return MathX.Lerp( CurveTorque[i - 1], CurveTorque[i], t ) / peak;
		}
		return CurveTorque[n - 1] / peak;
	}

	/// <summary>Every machine: forward speed from how it moved; the wheels on the ground, rolling and steering (through the pose).</summary>
	void ShowWheels()
	{
		float dt = MathF.Max( Time.Delta, 1e-4f );
		var moved = ( WorldPosition - lastPosition ) / dt;
		lastPosition = WorldPosition;
		Speed = MathX.Lerp( Speed, moved.Dot( WorldRotation.Forward ), MathF.Min( 1f, dt * 10f ) );
		if ( GetComponent<MgsvVehiclePose>() is not { } pose || Application.IsDedicatedServer ) return;
		if ( shown.Length != Wheels.Count ) { shown = new float[Wheels.Count]; roll = new float[Wheels.Count]; }
		var up = WorldRotation.Up;
		float lockDegrees = MathX.Lerp( SteerLock, SteerAtSpeed, Math.Clamp( MathF.Abs( Speed ) / MathF.Max( TopSpeed * Mph, 1f ), 0f, 1f ) );
		for ( int i = 0; i < Wheels.Count; i++ )
		{
			var wheel = Wheels[i];
			float travel = MathF.Max( wheel.Travel, 1f );
			var hard = WorldTransform.PointToWorld( wheel.Rest + Vector3.Up * travel * 0.5f );
			var trace = Scene.Trace.Ray( hard, hard - up * ( travel * 1.5f + wheel.Radius ) ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "ragdoll", "debris" ).Run();
			// How far the wheel hangs below its rest place (negative: pushed up); a flat one sits low on its rim
			float radius = ( FlatTyres & ( 1 << i ) ) != 0 && !Tracked ? wheel.Radius * FlatRadius : wheel.Radius;
			float drop = trace.Hit ? trace.Distance - radius - travel * 0.5f : travel * 0.5f;
			drop = Math.Clamp( drop, -travel * 0.6f, travel * 0.6f );
			shown[i] = MathX.Lerp( shown[i], drop, MathF.Min( 1f, dt * 20f ) );
			float side = Tracked ? Steer * wheel.Side * 2f * Metre : 0f;
			roll[i] = ( roll[i] + ( Speed - side ) * dt / MathF.Max( wheel.Radius, 1f ) * 57.2958f ) % 360f;
			float steer = wheel.Steers && !Tracked ? Steer * lockDegrees : 0f;
			pose.Turn( wheel.Bone, Rotation.FromYaw( steer ) * Rotation.FromPitch( roll[i] ), Vector3.Down * shown[i] );
		}
		// The steering wheel: about a turn and a bit lock to lock (left is anticlockwise to the driver)
		if ( !string.IsNullOrEmpty( SteeringWheel ) && pose.HasBone( SteeringWheel ) && !SteeringAxis.IsNearZeroLength )
			pose.Turn( SteeringWheel, Rotation.FromAxis( SteeringAxis.Normal, -Steer * 220f ) );
	}

	// The chase camera, for the driver in third person

	int ICameraModifier.CameraOrder => 100;
	float camYaw, camPitch;
	Angles look, eyeLook;
	bool camActive, eyeActive;

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( Scene.Camera != camera ) return;
		var driver = Driver;
		if ( !driver.IsValid() || driver.IsProxy || !driver.ThirdPerson )
		{
			camActive = false;
			// A walker or the Battle Gear turns its hull to face the view; seen from a seat that turns with the hull, the view
			// would chase itself round for ever. So first person keeps its own heading, as third person does.
			// ... and so would a driver's seat on a turret that turns to follow the view (the ZHUK's, a tank's cupola)
			if ( driver.IsValid() && !driver.IsProxy && ( walker.IsValid() || gear.IsValid() || SeatRides ) )
			{
				if ( !eyeActive ) { eyeLook = view.Rotation.Angles().WithRoll( 0f ); eyeActive = true; }
				var turn = Input.AnalogLook;
				eyeLook = new Angles( ( eyeLook.pitch + turn.pitch ).Clamp( Fixed ? -85f : -70f, 80f ), MathX.DeltaDegrees( 0f, eyeLook.yaw + turn.yaw ), 0f );
				view.Rotation = eyeLook.ToRotation();
				// The seated facing kept to the view (it's taken from the chair, which turned): where his head looks to others,
				// and the way out he's facing
				if ( Seat.IsValid() ) driver.EyeAngles = ( Seat.WorldRotation.Inverse * view.Rotation ).Angles().WithRoll( 0f );
			}
			else eyeActive = false;
			// In first person, armed: the view is through the primary gun's sight, zoomed, under its reticle
			if ( driver.IsValid() && !driver.IsProxy && Armed && ( flight.IsValid() || walker.IsValid() || gear.IsValid() ) ) DrawGunHud( camera );
			else if ( driver.IsValid() && !driver.IsProxy && Armed && ( Sighted ?? Primary ) is { } gun )
			{
				// (beside a mortar there is nothing to look through)
				if ( gun.Lobbed )
				{
					DrawGunHud( camera );
					return;
				}
				view.Position = gun.SightPosition();
				if ( Fixed )
				{
					// Over its iron sight, not through a scope
					view.FieldOfView *= 0.8f;
					DrawGunHud( camera );
					return;
				}
				view.FieldOfView *= 0.55f;
				using var painter = camera.BeginHud();
				var centre = Screen.Size * 0.5f;
				if ( ( gun.Sight ?? Sight ) is { } sight ) MgsvHud.DrawScope( painter, sight, centre, frame: false );
				MgsvHud.DrawScope( painter, CommonSight, centre, frame: false );
				foreach ( var each in Components.GetAll<MgsvVehicleGun>() ) each.DrawHud( painter, camera );
			}
			return;
		}
		float dt = MathF.Max( Time.Delta, 1e-4f );
		eyeActive = false;
		var angles = WorldRotation.Angles();
		if ( !camActive )
		{
			camYaw = angles.yaw;
			camPitch = 0f;
			look = default;
			camActive = true;
			// A gun that stands still: along its barrels, not the way it was put down
			if ( Fixed && Primary is { } standing ) look = new Angles( -standing.Elevation, standing.Yaw, 0f );
		}
		// Armed, the view is the guns' aim: it keeps its own heading as the hull turns under it
		bool free = Armed || horse.IsValid();
		if ( !free ) camYaw += MathX.DeltaDegrees( camYaw, angles.yaw ) * MathF.Min( 1f, dt * 4f );
		camPitch = free ? 0f : MathX.Lerp( camPitch, angles.pitch.Clamp( -30f, 30f ) * 0.5f, MathF.Min( 1f, dt * 6f ) );
		var input = Input.AnalogLook;
		look.yaw = MathX.DeltaDegrees( 0f, look.yaw + input.yaw );
		look.pitch = ( look.pitch + input.pitch ).Clamp( Fixed ? -80f : free ? -60f : -40f, Fixed ? 30f : 70f );
		var orbit = Rotation.From( camPitch + look.pitch, camYaw + look.yaw, 0f );
		var pivot = WorldPosition + Vector3.Up * CameraHeight * 0.6f;
		// Looking up from a gun that stands still, only the view tips: the camera stays behind it, over its sandbags,
		// instead of swinging down into the ground and being pushed in through the gun
		var behind = Fixed ? Rotation.From( MathF.Max( look.pitch, -10f ), camYaw + look.yaw, 0f ) : orbit;
		var wanted = pivot + behind.Backward * CameraDistance + Vector3.Up * CameraHeight * 0.4f;
		var trace = Scene.Trace.Sphere( 8f, pivot, wanted ).WithTag( "world" ).IgnoreGameObjectHierarchy( GameObject ).Run();
		var at = trace.Hit ? trace.EndPosition : wanted;
		view.Position = at;
		view.Rotation = free ? orbit : Rotation.LookAt( pivot + Rotation.FromYaw( camYaw ) * Vector3.Forward * 60f - at, Vector3.Up );
		if ( free ) DrawGunHud( camera );
	}

	const string CommonSight = "UI_wpscope_vehicle_common";

	MgsvVehicleGun Primary => Components.GetAll<MgsvVehicleGun>().OrderBy( g => g.Stowed ).ThenBy( g => g.Slot ).FirstOrDefault();

	/// <summary>This machine: the trigger last pulled (0 primary, 1 secondary); first person looks through that gun's sight.</summary>
	int sightSlot;
	MgsvVehicleGun Sighted => Components.GetAll<MgsvVehicleGun>().Where( g => g.Slot == sightSlot && !g.Stowed ).FirstOrDefault();

	/// <summary>The driver's crosshairs: each gun's, where its barrel actually points (it swings round to the view's aim at the game's speed).</summary>
	void DrawGunHud( CameraComponent camera )
	{
		using var painter = camera.BeginHud();
		foreach ( var gun in Components.GetAll<MgsvVehicleGun>() ) gun.DrawHud( painter, camera );
	}
}
