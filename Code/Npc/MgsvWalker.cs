using FoxEngine.Formats;
using FoxEngine.Resource;

namespace FoxEngine.Npc;

/// <summary>
/// Walks a Phantom Pain walker (stage 6): the Walker Gear and the D-Walker, next to the <see cref="MgsvVehicleDrive"/>
/// that seats the pilot and carries the guns, sounds and crew as for the other vehicles. The game moves its walkers in
/// the executable, so this is ours, paced by the game's own clips (walkergear2_layers.mtar, baked in place by
/// <see cref="VehicleLoader"/>):
/// <list type="bullet">
/// <item>Its legs hold it up: a spring and damper keep its feet on the ground under it (so it steps up kerbs and climbs
/// slopes); its body collides as what is above its knees, kept upright.</item>
/// <item>It faces where the pilot looks (the guns are on its arms), turning at <see cref="TurnRate"/>, and moves on
/// the stick from there: forward, back and sideways. It jogs (rdyrun_*, 5.7 m/s), steps at a walk with Duck (rdywlk_*,
/// 1.8 m/s), and with Run it drops onto its feet's wheels and rolls ahead (rol_mov_*, up to 16.8 m/s, the sprint's own
/// pace), turning less sharply.</item>
/// <item>Every machine plays the clip for the synced gait, at the speed that keeps its feet with the ground, and posts
/// the footfalls and rattle its clips' motion events mark: the soldiers' events, which the bank plays as the walker's own
/// (soldier_type_switch mgm) on the ground under it.</item>
/// <item>Wrecked, its legs give: it falls over.</item>
/// </list>
/// </summary>
public sealed class MgsvWalker : Component
{
	/// <summary>Speeds, metres a second: stepping, jogging, rolling flat out.</summary>
	[Property, Group( "Walk" )] public float WalkSpeed { get; set; } = 1.83f;
	[Property, Group( "Walk" )] public float RunSpeed { get; set; } = 5.69f;
	[Property, Group( "Walk" )] public float RollSpeed { get; set; } = 16.8f;
	/// <summary>How fast it turns to face the view on foot and rolling, degrees a second.</summary>
	[Property, Group( "Walk" )] public float TurnRate { get; set; } = 150f;
	[Property, Group( "Walk" )] public float RollTurnRate { get; set; } = 70f;
	/// <summary>
	/// A heavy machine's pace changes, metres a second squared: speeding up, coasting down with the stick let go (a roll
	/// runs on longer), and pushing against the way it's going. How fast its turning picks up and dies, degrees a second
	/// squared.
	/// </summary>
	[Property, Group( "Walk" )] public float Acceleration { get; set; } = 3.5f;
	[Property, Group( "Walk" )] public float Coasting { get; set; } = 3f;
	[Property, Group( "Walk" )] public float Reversing { get; set; } = 4.5f;
	[Property, Group( "Walk" )] public float TurnAcceleration { get; set; } = 300f;

	/// <summary>The pieces riding its bones (guns, head, shields, the arm): each set at its place from the bone every frame.</summary>
	[Property, Group( "Pieces" )] public List<GameObject> Pieces { get; set; } = new();
	[Property, Group( "Pieces" )] public List<string> PieceBones { get; set; } = new();
	[Property, Group( "Pieces" )] public List<global::Transform> PiecePlaces { get; set; } = new();

	/// <summary>
	/// Its footfalls and rattle: the soldiers' footstep and rattle events (each FOOT_GROUND_* and RATTLE_SUIT its clips
	/// mark), which play the walker's own steps as soldier_type_switch "mgm"; and the thump of landing from a drop.
	/// </summary>
	[Property, Group( "Sounds" )] public string SoundType { get; set; } = "mgm";
	[Property, Group( "Sounds" )] public string LandEvent { get; set; } = "sfx_e_wkrg_landing";

	/// <summary>Which weapon a walker carries on its hip post: the game gives each one gun or the missile pod.</summary>
	public enum WalkerLoadout { Random, Gatling, Missiles }

	/// <summary>The weapon on its post: picked at random when it's spawned, or the one chosen here (changeable while it plays).</summary>
	[Property, Group( "Weapons" )] public WalkerLoadout Loadout { get; set; } = WalkerLoadout.Random;
	[Property, Group( "Weapons" )] public MgsvVehicleGun Gatling { get; set; }
	[Property, Group( "Weapons" )] public MgsvVehicleGun Missiles { get; set; }

	/// <summary>The weapon it carries (Gatling or Missiles; Random until the host has picked).</summary>
	[Sync( SyncFlags.FromHost )] public WalkerLoadout Carried { get; private set; } = WalkerLoadout.Random;

	/// <summary>The gait the host picked (a clip name, <see cref="WalkerRoles"/>), and the rate it plays at.</summary>
	[Sync( SyncFlags.FromHost )] public string Gait { get; private set; } = WalkerRoles.Idle;
	[Sync( SyncFlags.FromHost )] public float GaitRate { get; private set; } = 1f;
	/// <summary>Host: its feet are on the ground.</summary>
	public bool Grounded { get; private set; }

	const float Metre = SoldierSettings.Metre;

	SkinnedModelRenderer renderer;
	VehicleLoader.Rig rig;
	float compression, airTime, rollHold, yawSpeed;
	bool fallen;
	string shownGait;
	float lastTime, gaitClock;
	Sandbox.Animation.Graph graph;
	bool graphTried;

	protected override void OnStart()
	{
		renderer = GetComponent<SkinnedModelRenderer>();
		rig = VehicleLoader.RigOf( renderer?.Model );
		MgsvVehicleSounds.Prepare( new[] { LandEvent } );
		Arm();
	}

	/// <summary>
	/// The weapon on its post out, the other stowed and hidden (the host picks; every machine shows its pick). A walker built
	/// with only one of them carries that one.
	/// </summary>
	void Arm()
	{
		if ( Networking.IsHost )
		{
			var wanted = Loadout != WalkerLoadout.Random ? Loadout : Carried != WalkerLoadout.Random ? Carried
				: Game.Random.Int( 0, 1 ) == 0 ? WalkerLoadout.Gatling : WalkerLoadout.Missiles;
			if ( wanted == WalkerLoadout.Gatling && !Gatling.IsValid() ) wanted = WalkerLoadout.Missiles;
			if ( wanted == WalkerLoadout.Missiles && !Missiles.IsValid() ) wanted = WalkerLoadout.Gatling;
			if ( Carried != wanted ) Carried = wanted;
			if ( Gatling.IsValid() && Gatling.Stowed != ( wanted != WalkerLoadout.Gatling ) ) Gatling.Stowed = wanted != WalkerLoadout.Gatling;
			if ( Missiles.IsValid() && Missiles.Stowed != ( wanted != WalkerLoadout.Missiles ) ) Missiles.Stowed = wanted != WalkerLoadout.Missiles;
		}
		if ( Carried == WalkerLoadout.Random ) return;
		Show( Gatling, Carried == WalkerLoadout.Gatling );
		Show( Missiles, Carried == WalkerLoadout.Missiles );
	}

	static void Show( MgsvVehicleGun gun, bool shown )
	{
		if ( gun.IsValid() && gun.Mounted.IsValid() && gun.Mounted.Enabled != shown ) gun.Mounted.Enabled = shown;
	}

	/// <summary>The rest height of the body's collision above its feet's ground: its origin stands on it.</summary>
	const float Reach = 40f;

	/// <summary>How far its weight presses the legs' spring (s&amp;box units): stiff, so it hardly bobs.</summary>
	const float Sag = 6f;

	/// <summary>
	/// Host, each physics step. <paramref name="powered"/>: someone's at the controls; <paramref name="forward"/> and
	/// <paramref name="side"/> (left positive) the stick, <paramref name="face"/> the world point to face (the view's aim),
	/// <paramref name="roll"/> Run, <paramref name="slow"/> Duck.
	/// </summary>
	public void Walk( PhysicsBody physics, float dt, bool powered, bool wrecked, float forward, float side, Vector3? face, bool roll, bool slow )
	{
		var body = GetComponent<Rigidbody>();
		if ( wrecked )
		{
			// Its legs give: let it topple
			if ( !fallen && body.IsValid() )
			{
				fallen = true;
				body.Locking = default;
				physics.ApplyImpulseAt( physics.MassCenter + WorldRotation.Up * 60f, WorldRotation.Right * physics.Mass * 60f );
			}
			Gait = WalkerRoles.Idle;
			GaitRate = 0f;
			return;
		}

		// Legs: a spring holding its origin (its feet) on the ground below
		float mass = physics.Mass;
		float gravity = Scene.PhysicsWorld.Gravity.Length * MathF.Max( body?.GravityScale ?? 1f, 0f );
		var from = WorldPosition + Vector3.Up * Reach;
		var trace = Scene.Trace.Ray( from, from - Vector3.Up * ( Reach + Sag + 30f ) ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "ragdoll", "debris", "npc" ).Run();
		var velocity = physics.Velocity;
		bool wasGrounded = Grounded;
		Grounded = trace.Hit;
		if ( trace.Hit )
		{
			// At rest the spring is pressed by Sag under its weight, with its feet on the ground
			float squeeze = Reach + Sag - trace.Distance;
			float closing = ( squeeze - compression ) / dt;
			compression = squeeze;
			float stiffness = mass * gravity / Sag;
			float damping = 2f * 0.9f * MathF.Sqrt( stiffness * mass );
			float push = MathF.Max( 0f, stiffness * squeeze + damping * closing );
			physics.ApplyForce( Vector3.Up * push );
			if ( !wasGrounded && airTime > 0.35f ) Landed( LandEvent, 1f );
			airTime = 0f;
		}
		else
		{
			compression = 0f;
			airTime += dt;
		}

		// Facing: toward the view's aim, on the level
		float turnRate = roll ? RollTurnRate : TurnRate;
		float yawRate = 0f;
		if ( powered && face is { } point )
		{
			var flat = ( point - WorldPosition ).WithZ( 0f );
			if ( flat.Length > 10f )
			{
				float want = MathF.Atan2( flat.y, flat.x ).RadianToDegree();
				float delta = MathX.DeltaDegrees( WorldRotation.Yaw(), want );
				yawRate = Math.Clamp( delta * 4f, -turnRate, turnRate );
			}
		}
		// Its turn builds and dies away rather than snapping
		yawSpeed = yawSpeed.Approach( yawRate, TurnAcceleration * dt );
		physics.AngularVelocity = new Vector3( 0f, 0f, yawSpeed.DegreeToRadian() );

		// The stick, in its own frame: forward, back, sideways; rolling only goes ahead
		var heading = WorldRotation.Forward.WithZ( 0f ).Normal;
		var left = Vector3.Up.Cross( heading ).Normal;
		float top = roll ? RollSpeed : slow ? WalkSpeed : RunSpeed;
		var stick = new Vector2( forward, roll ? side * 0.25f : side );
		if ( stick.Length > 1f ) stick = stick.Normal;
		if ( roll ) stick = new Vector2( MathF.Max( stick.x, 0.35f ), stick.y );
		var want3 = powered ? ( heading * stick.x + left * stick.y ) * top * Metre : Vector3.Zero;
		var level = velocity.WithZ( 0f );
		if ( Grounded )
		{
			var change = want3 - level;
			// Heavy: it gathers pace slowly and runs on when let go, a roll longest; driven against its way it digs in harder
			bool slowing = change.Dot( level ) < 0f;
			bool pushing = want3.Length > 1f;
			float rate = !slowing ? Acceleration * ( roll ? 0.6f : 1f )
				: pushing ? Reversing
				: Coasting * ( level.Length > ( RunSpeed + 0.5f ) * Metre ? 0.8f : 1f );
			float most = rate * Metre * dt;
			if ( change.Length > most ) change = change.Normal * most;
			physics.ApplyForce( change / dt * mass );
		}

		// The gait for every machine
		var local = new Vector2( level.Dot( heading ), level.Dot( left ) ) / Metre;
		float speed = local.Length;
		rollHold = roll && powered ? 0.6f : MathF.Max( 0f, rollHold - dt );
		PickGait( local, speed, rollHold > 0f );
	}

	[Rpc.Broadcast( NetFlags.Unreliable )]
	void Landed( string eventName, float volume ) => MgsvVehicleSounds.Play( eventName, WorldPosition, volume, 60f );

	/// <summary>The walk and run clips by way, counterclockwise from ahead in eighths: ahead, ahead-left, left, back-left, back ...</summary>
	static readonly string[] WalkWays = { WalkerRoles.Walk, WalkerRoles.WalkFL, WalkerRoles.WalkLeft, WalkerRoles.WalkBL, WalkerRoles.WalkBack, WalkerRoles.WalkBR, WalkerRoles.WalkRight, WalkerRoles.WalkFR };
	static readonly string[] RunWays = { WalkerRoles.Run, WalkerRoles.RunFL, WalkerRoles.RunLeft, WalkerRoles.RunBL, WalkerRoles.RunBack, WalkerRoles.RunBR, WalkerRoles.RunRight, WalkerRoles.RunFR };
	int direction = -1;

	void PickGait( Vector2 local, float speed, bool rolling )
	{
		string gait;
		float rate = 1f;
		if ( rolling )
		{
			gait = speed < 0.6f ? WalkerRoles.RollIdle : speed > RollSpeed * 0.5f ? WalkerRoles.RollFast : WalkerRoles.Roll;
		}
		else if ( speed < 0.35f ) gait = WalkerRoles.Idle;
		else
		{
			bool running = speed > ( WalkSpeed + RunSpeed ) * 0.5f;
			// Eight ways, as the game's clips go (f000, l045, l090, l135, b180 and the right's): the nearest to the way it's
			// going, kept until the way is well into another's eighth, so it doesn't flicker between two on their edge
			float angle = MathF.Atan2( local.y, local.x ).RadianToDegree();
			int nearest = ( (int)MathF.Round( angle / 45f ) + 8 ) % 8;
			if ( direction < 0 || MathF.Abs( MathX.DeltaDegrees( direction * 45f, angle ) ) > 22.5f + 10f ) direction = nearest;
			gait = ( running ? RunWays : WalkWays )[direction];
			if ( rig is not null && !rig.ClipLengths.ContainsKey( gait ) )
				// A rig without the diagonals: the nearest of the four
				gait = ( running ? RunWays : WalkWays )[( ( (int)MathF.Round( angle / 90f ) + 4 ) % 4 ) * 2];
			// Its feet keep pace with the ground
			float clipSpeed = rig is not null && rig.ClipSpeeds.TryGetValue( gait, out var s ) && s > 1f ? s / Metre : running ? RunSpeed : WalkSpeed;
			rate = Math.Clamp( speed / MathF.Max( clipSpeed, 0.1f ), 0.45f, 1.5f );
		}
		Gait = gait;
		GaitRate = rate;
	}

	protected override void OnUpdate()
	{
		Arm();
		if ( !renderer.IsValid() ) return;
		// The clip for the gait, at its rate
		if ( shownGait != Gait )
		{
			shownGait = Gait;
			gaitClock = 0f;
			lastTime = 0f;
			if ( !VehicleGraph.Use( renderer, ref graph, ref graphTried ) )
			{
				renderer.Sequence.Name = Gait;
				renderer.Sequence.Looping = true;
			}
		}
		// Faded from gait to gait by its graph (else cut from clip to clip)
		if ( VehicleGraph.Use( renderer, ref graph, ref graphTried ) )
		{
			renderer.Animation.Parameters.Set( "gait", Gait );
			renderer.Animation.Parameters.Set( "acting", true );
			renderer.PlaybackRate = GaitRate;
		}
		else renderer.Sequence.PlaybackRate = GaitRate;
		gaitClock += Time.Delta * GaitRate;
		Footfalls();
		// The pieces ride their bones as the clip moves them
		for ( int i = 0; i < Pieces.Count && i < PieceBones.Count && i < PiecePlaces.Count; i++ )
		{
			if ( !Pieces[i].IsValid() ) continue;
			var place = renderer.TryGetBoneTransform( PieceBones[i], out var bone ) ? bone.WithScale( 1f ) : WorldTransform.WithScale( 1f );
			Pieces[i].WorldTransform = place.ToWorld( PiecePlaces[i] );
		}
	}

	/// <summary>The footfalls the playing clip's motion events mark, as its playhead passes them (this machine only).</summary>
	void Footfalls()
	{
		if ( Application.IsDedicatedServer || rig is null || !rig.ClipSounds.TryGetValue( Gait, out var sounds ) || sounds.Count == 0 ) return;
		if ( !rig.ClipLengths.TryGetValue( Gait, out var length ) || length <= 0f ) return;
		float now = gaitClock % length;
		float before = lastTime;
		lastTime = now;
		bool wrapped = now < before;
		string step = Gait.StartsWith( "roll", StringComparison.Ordinal ) ? "Dh" : Gait.StartsWith( "run", StringComparison.Ordinal ) ? "Rn" : "Wk";
		foreach ( var (at, animEvent, _) in sounds )
		{
			bool passed = wrapped ? at > before || at <= now : at > before && at <= now;
			if ( !passed || animEvent is null ) continue;
			string eventName = animEvent switch { "FOOT_GROUND_L" => "sfx_E_Fs_Grd_L", "FOOT_GROUND_R" => "sfx_E_Fs_Grd_R", "RATTLE_SUIT" => "sfx_E_Rtl_Suit", _ => null };
			if ( eventName is null ) continue;
			var switches = TppSounds.SoldierSwitches( Ground(), step ).Set( "soldier_type_switch", SoundType );
			var foot = WorldPosition + WorldRotation.Left * ( animEvent.EndsWith( "_L", StringComparison.Ordinal ) ? 14f : animEvent.EndsWith( "_R", StringComparison.Ordinal ) ? -14f : 0f );
			MgsvVehicleSounds.Play( WwiseBank.Fnv1Lower( eventName ), switches, foot, step == "Rn" ? 1f : 0.8f, 50f );
		}
	}

	string groundSymbol;
	TimeSince sinceGround = 10f;

	string Ground()
	{
		if ( groundSymbol is not null && sinceGround < 0.5f ) return groundSymbol;
		sinceGround = 0f;
		var trace = Scene.Trace.Ray( WorldPosition + Vector3.Up * 16f, WorldPosition + Vector3.Down * 40f ).IgnoreGameObjectHierarchy( GameObject ).Run();
		groundSymbol = TppSounds.SurfaceFor( trace.Hit ? trace.Surface?.ResourceName : null );
		return groundSymbol;
	}
}
