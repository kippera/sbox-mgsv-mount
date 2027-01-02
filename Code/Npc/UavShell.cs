namespace FoxEngine.Npc;

/// <summary>
/// A smoke or sleep-gas shell from an <see cref="MgsvUav"/>'s grenade launcher (stage 3e): a small round that flies a
/// ballistic arc (moved on the host, traced each step) and bursts into a <see cref="UavCloud"/> where it lands.
/// </summary>
[Title( "MGSV UAV Shell" ), Category( "Metal Gear Solid V" ), Icon( "scatter_plot" )]
public sealed class UavShell : Component
{
	[Property] public GameObject Shooter { get; set; }
	[Property] public UavCloudKind Kind { get; set; }
	[Property] public Vector3 Velocity { get; set; }

	TimeSince flying;
	Vector3 last;

	/// <summary>
	/// The launch velocity that lands a shell of <paramref name="speed"/> on <paramref name="target"/> from
	/// <paramref name="origin"/> on the flatter arc, or null when it can't reach.
	/// </summary>
	internal static Vector3? Aim( Vector3 origin, Vector3 target, float speed, float gravity )
	{
		var flat = ( target - origin ).WithZ( 0 );
		float d = flat.Length, h = target.z - origin.z;
		if ( d < 1f ) return Vector3.Down * speed;
		float v2 = speed * speed;
		float root = v2 * v2 - gravity * ( gravity * d * d + 2f * h * v2 );
		if ( root < 0 ) return null;
		float theta = MathF.Atan( ( v2 - MathF.Sqrt( root ) ) / ( gravity * d ) );
		return flat.Normal * speed * MathF.Cos( theta ) + Vector3.Up * speed * MathF.Sin( theta );
	}

	/// <summary>Fires one (host).</summary>
	internal static void Fire( GameObject shooter, Vector3 origin, Vector3 velocity, UavCloudKind kind )
	{
		var go = new GameObject( true, "mgsv_uav_shell" ) { NetworkMode = NetworkMode.Object };
		go.WorldPosition = origin;
		go.WorldRotation = Rotation.LookAt( velocity );
		go.Tags.Add( "debris" );
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = Model.Sphere;
		renderer.Tint = kind == UavCloudKind.Smoke ? new Color( 0.55f, 0.55f, 0.5f ) : new Color( 0.55f, 0.65f, 0.25f );
		go.WorldScale = new Vector3( 0.07f, 0.045f, 0.045f );
		var shell = go.AddComponent<UavShell>();
		shell.Shooter = shooter;
		shell.Kind = kind;
		shell.Velocity = velocity;
		if ( Networking.IsActive ) go.NetworkSpawn();
	}

	protected override void OnStart()
	{
		flying = 0;
		last = WorldPosition;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		float dt = Time.Delta;
		float gravity = MathF.Abs( Scene.PhysicsWorld.Gravity.z );
		if ( gravity < 1f ) gravity = 800f;
		Velocity += Vector3.Down * gravity * dt;
		var next = WorldPosition + Velocity * dt;
		var trace = Scene.Trace.Ray( WorldPosition, next ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "debris", "playerclip" ).Run();
		bool fromShooter = trace.Hit && Shooter.IsValid() && trace.GameObject.IsValid() && trace.GameObject.Root == Shooter.Root;
		if ( SoldierSettings.Debug ) DebugOverlay.Line( WorldPosition, trace.Hit ? trace.HitPosition : next, Color.Orange, 1.5f, default, false );
		if ( trace.Hit && !fromShooter )
		{
			Burst( trace.HitPosition + trace.Normal * 8f );
			return;
		}
		WorldPosition = next;
		if ( Velocity.LengthSquared > 1f ) WorldRotation = Rotation.LookAt( Velocity );
		if ( flying > 12f ) Burst( WorldPosition );
	}

	void Burst( Vector3 at )
	{
		UavCloud.Spawn( at, Kind, Shooter );
		// The game's smoke-grenade pop as the smoke starts (sleep gas has no effect of its own in the game's .parts)
		if ( Kind == UavCloudKind.Smoke ) Effects.MgsvEffects.Broadcast( Effects.MgsvEffects.SmokePop, at, Rotation.Identity );
		// A pop the soldiers hear, like anything landing near them
		foreach ( var soldier in Scene.GetAllComponents<MgsvSoldier>() )
			if ( soldier.Health > 0 && soldier.Phase < SoldierPhase.Evasion && soldier.WorldPosition.Distance( at ) < 25f * SoldierSettings.Metre )
				soldier.Suspect( at, urgent: false, startle: soldier.Awareness == SoldierAwareness.Relaxed, FoxEngine.Formats.RadioLines.Heard );
		GameObject.Destroy();
	}
}
