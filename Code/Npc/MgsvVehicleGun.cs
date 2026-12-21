using FoxEngine.Effects;

namespace FoxEngine.Npc;

/// <summary>
/// One of a Phantom Pain vehicle's guns (stage 6): a tank's main gun or its cupola's 12.7 mm, an APC's autocannon or
/// 105 mm, the ZHUK RS-ZO's rocket pod. Its numbers are the game's:
/// <list type="bullet">
/// <item>The vehicle's TppVehicle2WeaponParameter gives its bones (the turret turns, the barrel elevates), its
/// elevation limits, how fast it turns, and its interval between shots.</item>
/// <item>The bullet row gives its round's speed, fall and kind: a shell flies as a <see cref="MgsvProjectile"/>, a
/// bullet is a trace. The blast row gives the radius.</item>
/// <item>The attack row (DamageParameterTables) gives the damage to people and the damage and impact to vehicles.</item>
/// </list>
/// The driver aims with the view and fires with primary (<see cref="Slot"/> 0) or secondary (slot 1). The gun swings
/// round to where the view looks at its own speed and fires where its barrel points; its crosshair shows where that is.
/// The host aims and fires; every machine turns the bones from the synced angles.
/// </summary>
public sealed class MgsvVehicleGun : Component
{
	[Property] public string Title { get; set; }
	/// <summary>Which trigger fires it: 0 primary, 1 secondary.</summary>
	[Property] public int Slot { get; set; }

	/// <summary>The model whose bones it turns (the body, or a turret fitted on it).</summary>
	[Property] public MgsvVehiclePose Pose { get; set; }
	[Property] public string TurretBone { get; set; }
	[Property] public string BarrelBone { get; set; }
	/// <summary>The gun's own model, when it's a separate one hung on the turret bone (a cupola's machine gun).</summary>
	[Property] public GameObject Mounted { get; set; }
	/// <summary>Where <see cref="Mounted"/> hangs, from the turret bone (model axes).</summary>
	[Property] public Vector3 MountOffset { get; set; }
	/// <summary>The muzzle: a connection point of <see cref="Pose"/>'s model (CNP_mzf_cann), else this far along the barrel.</summary>
	[Property] public string MuzzlePoint { get; set; }
	[Property] public float MuzzleLength { get; set; } = 40f;
	/// <summary>A rocket pod's tubes (connection points): each shot is a salvo, one round from each, <see cref="SalvoGap"/> apart.</summary>
	[Property] public List<string> Tubes { get; set; } = new();
	[Property] public float SalvoGap { get; set; } = 0.12f;

	/// <summary>Elevation limits (degrees, up positive) and turning speed (degrees a second).</summary>
	[Property, Group( "Aim" )] public float MinElevation { get; set; } = -5f;
	[Property, Group( "Aim" )] public float MaxElevation { get; set; } = 45f;
	[Property, Group( "Aim" )] public float TurnSpeed { get; set; } = 22f;

	/// <summary>Seconds between shots.</summary>
	[Property, Group( "Round" )] public float Interval { get; set; } = 5f;
	/// <summary>A round that flies (a shell, a rocket, an autocannon's bursting round); else a bullet.</summary>
	[Property, Group( "Round" )] public bool Shell { get; set; } = true;
	/// <summary>Speed and fall (s&amp;box units a second, and squared), the farthest it flies, its blast's radius (units).</summary>
	[Property, Group( "Round" )] public float RoundSpeed { get; set; }
	[Property, Group( "Round" )] public float RoundGravity { get; set; }
	[Property, Group( "Round" )] public float MaxRange { get; set; }
	[Property, Group( "Round" )] public float BlastRadius { get; set; }
	[Property, Group( "Round" )] public float RoundScale { get; set; } = 0.08f;
	/// <summary>A bullet's spread, degrees.</summary>
	[Property, Group( "Round" )] public float Spread { get; set; }
	/// <summary>The attack row: life taken from people (game units), and damage and impact to vehicles.</summary>
	[Property, Group( "Round" )] public float Lethal { get; set; }
	[Property, Group( "Round" )] public float VehicleDamage { get; set; }
	[Property, Group( "Round" )] public float VehicleImpact { get; set; }
	/// <summary>Kick back on the vehicle per shot (metres a second its mass is pushed).</summary>
	[Property, Group( "Round" )] public float Recoil { get; set; }

	[Property, Group( "Effects" )] public string MuzzleFlash { get; set; }
	[Property, Group( "Effects" )] public string TrailEffect { get; set; }
	[Property, Group( "Effects" )] public string BlastEffect { get; set; }
	/// <summary>Its crosshair (a .uif of hud_reticle: UI_rtcl_gndr ...).</summary>
	[Property, Group( "Effects" )] public string Crosshair { get; set; }
	/// <summary>The root of its gunshot sound (sfx_w_e_&lt;root&gt;_m_active), for a bullet gun.</summary>
	[Property, Group( "Effects" )] public string ShotSound { get; set; }

	/// <summary>Where it's turned (degrees from straight ahead, left positive) and elevated (up positive).</summary>
	[Sync( SyncFlags.FromHost )] public float Yaw { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Elevation { get; private set; }

	const float Metre = SoldierSettings.Metre;
	TimeSince sinceShot, sinceTube;
	int salvoLeft;

	MgsvVehicleDrive Drive => GetComponent<MgsvVehicleDrive>();

	protected override void OnStart()
	{
		sinceShot = Interval;
		var effects = new[] { MuzzleFlash, TrailEffect, BlastEffect }.Where( n => !string.IsNullOrEmpty( n ) ).ToList();
		MgsvEffects.AllowBroadcast( effects );
		MgsvEffects.Preload( effects );
	}

	protected override void OnUpdate()
	{
		// Every machine: the bones (and the hung gun) where the angles say
		if ( !Pose.IsValid() ) return;
		if ( !string.IsNullOrEmpty( TurretBone ) ) Pose.Turn( TurretBone, Rotation.FromYaw( Yaw ) );
		if ( !string.IsNullOrEmpty( BarrelBone ) && Pose.HasBone( BarrelBone ) ) Pose.Turn( BarrelBone, Rotation.FromPitch( -Elevation ) );
		if ( Mounted.IsValid() )
		{
			var on = Pose.World( TurretBone );
			Mounted.WorldPosition = on.PointToWorld( MountOffset );
			Mounted.WorldRotation = on.Rotation * Rotation.FromPitch( -Elevation );
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Pose.IsValid() || Drive is not { } drive || !drive.Aiming ) return;
		float dt = Time.Delta;
		var aim = drive.AimPoint;

		// Turn: in the frame the turret turns in (its parent's)
		if ( !string.IsNullOrEmpty( TurretBone ) )
		{
			var frame = Pose.World( Pose.ParentOf( TurretBone ) );
			var pivot = Pose.World( TurretBone ).Position;
			var local = frame.Rotation.Inverse * ( aim - pivot );
			float want = MathF.Atan2( local.y, local.x ).RadianToDegree();
			Yaw = Approach( Yaw, want, TurnSpeed * dt );
		}

		// Elevate: in the turned turret's frame, lobbed for the round's fall
		var muzzle = Muzzle( out _ );
		var turret = string.IsNullOrEmpty( TurretBone ) ? Pose.World( Pose.ParentOf( BarrelBone ) ) : Pose.World( TurretBone );
		var toAim = turret.Rotation.Inverse * ( aim - muzzle );
		float flat = MathF.Max( new Vector2( toAim.x, toAim.y ).Length, 1f );
		float elevation = MathF.Atan2( toAim.z, flat ).RadianToDegree();
		if ( Shell && RoundGravity > 0f && RoundSpeed > 0f )
		{
			float lob = RoundGravity * flat / ( RoundSpeed * RoundSpeed );
			if ( lob < 1f ) elevation += 0.5f * MathF.Asin( lob ).RadianToDegree();
		}
		Elevation = MathX.Approach( Elevation, Math.Clamp( elevation, MinElevation, MaxElevation ), TurnSpeed * 1.5f * dt );

		if ( salvoLeft > 0 && sinceTube >= SalvoGap ) Tube( drive );
		else if ( salvoLeft == 0 && drive.TriggerDown( Slot ) && sinceShot >= Interval )
		{
			if ( Tubes.Count > 0 ) { salvoLeft = Tubes.Count; sinceShot = 0; Tube( drive ); }
			else Fire( drive );
		}
	}

	/// <summary>Host: the salvo's next rocket, from its own tube.</summary>
	void Tube( MgsvVehicleDrive drive )
	{
		sinceTube = 0;
		string tube = Tubes[Tubes.Count - salvoLeft];
		salvoLeft--;
		Muzzle( out var direction );
		var at = Pose.Point( tube ) ?? Muzzle( out _ );
		// A little scatter, as a salvo has
		direction = ( Rotation.LookAt( direction ) * Rotation.From( Game.Random.Float( -1f, 1f ), Game.Random.Float( -1f, 1f ), 0f ) ).Forward;
		if ( !string.IsNullOrEmpty( MuzzleFlash ) ) MgsvEffects.Broadcast( MuzzleFlash, at, Rotation.LookAt( direction ) );
		MgsvProjectile.Launch( this, at + direction * 20f, direction, GameObject.Root );
	}

	/// <summary>The muzzle's place and the barrel's way, as the bones are now.</summary>
	public Vector3 Muzzle( out Vector3 direction )
	{
		if ( Mounted.IsValid() )
		{
			direction = Mounted.WorldRotation.Forward;
			return Mounted.WorldPosition + direction * MuzzleLength;
		}
		var barrel = Pose.World( !string.IsNullOrEmpty( BarrelBone ) && Pose.HasBone( BarrelBone ) ? BarrelBone : TurretBone );
		direction = barrel.Rotation.Forward;
		return Pose.Point( MuzzlePoint ) ?? barrel.Position + direction * MuzzleLength;
	}

	/// <summary>Host: one shot where the barrel points.</summary>
	void Fire( MgsvVehicleDrive drive )
	{
		sinceShot = 0;
		var muzzle = Muzzle( out var direction );
		if ( Spread > 0f ) direction = ( Rotation.LookAt( direction ) * Rotation.From( Game.Random.Float( -Spread, Spread ), Game.Random.Float( -Spread, Spread ), 0f ) ).Forward;
		if ( !string.IsNullOrEmpty( MuzzleFlash ) ) MgsvEffects.Broadcast( MuzzleFlash, muzzle, Rotation.LookAt( direction ) );
		if ( !string.IsNullOrEmpty( ShotSound ) ) Shot( muzzle );
		if ( Recoil > 0f && GetComponent<Rigidbody>() is { PhysicsBody: { } body } ) body.ApplyImpulseAt( muzzle, -direction * body.Mass * Recoil * Metre );
		if ( Shell ) MgsvProjectile.Launch( this, muzzle, direction, GameObject.Root );
		else Bullet( muzzle, direction, drive );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void Shot( Vector3 muzzle ) => SoldierArms.PlayShot( ShotSound, muzzle );

	/// <summary>Host: a bullet: people take its lethal damage (as the soldiers' guns turn it), vehicles its vehicle columns.</summary>
	void Bullet( Vector3 muzzle, Vector3 direction, MgsvVehicleDrive drive )
	{
		var end = muzzle + direction * MathF.Max( MaxRange, 100f * Metre );
		var trace = Scene.Trace.Ray( muzzle, end ).IgnoreGameObjectHierarchy( GameObject.Root ).WithoutTags( "trigger", "playerclip" ).UseHitboxes().Run();
		if ( trace.Hit ) end = trace.HitPosition;
		DebugOverlay.Line( muzzle, end, new Color( 1f, 0.85f, 0.4f, 0.9f ), 0.05f, default, false );
		MgsvEffects.RicochetIfMetal( trace );
		if ( !trace.Hit || !trace.GameObject.IsValid() ) return;
		var shooter = drive.Seat?.GetOccupant()?.GameObject ?? GameObject.Root;
		if ( trace.GameObject.GetComponentInParent<MgsvVehicle>() is { } vehicle )
		{
			vehicle.GameHit( VehicleDamage, VehicleImpact, bullet: true, shooter );
			return;
		}
		if ( trace.GameObject.GetComponentInParent<Component.IDamageable>() is not { } damageable ) return;
		var tags = new TagSet();
		tags.Add( "bullet" );
		if ( trace.Hitbox?.Tags is { } hitboxTags ) tags.Add( hitboxTags );
		var hit = new DamageInfo( GameDamage.Sandbox( Lethal, GameDamageScale.Soldier ), shooter, null )
		{
			Origin = muzzle,
			Position = trace.HitPosition,
			Normal = trace.Normal,
			Shape = trace.Shape,
			Hitbox = trace.Hitbox,
			Tags = tags,
			Impulse = direction * 4000f,
		};
		if ( !damageable.OnTraceAttack( hit ) ) damageable.OnDamage( hit );
	}

	/// <summary>The driver's crosshair for this gun: where its barrel points, dimmed while it reloads.</summary>
	public void DrawHud( Painter painter, CameraComponent camera )
	{
		if ( !Pose.IsValid() ) return;
		var muzzle = Muzzle( out var direction );
		var trace = Scene.Trace.Ray( muzzle, muzzle + direction * 800f * Metre ).IgnoreGameObjectHierarchy( GameObject.Root ).WithoutTags( "trigger", "playerclip" ).Run();
		var point = trace.Hit ? trace.HitPosition : trace.EndPosition;
		if ( Vector3.Dot( point - camera.WorldPosition, camera.WorldRotation.Forward ) <= 0f ) return;
		var size = Screen.Size;
		var normal = camera.PointToScreenNormal( point );
		var at = new Vector2( normal.x * size.x, normal.y * size.y );
		float ready = Math.Clamp( sinceShot / MathF.Max( Interval, 0.01f ), 0f, 1f );
		float opacity = ready >= 1f ? 1f : 0.35f;
		if ( Crosshair is null || !MgsvHud.DrawCrosshair( painter, Crosshair, at, size.y * 0.01f, opacity ) )
		{
			painter.Fill = Color.White.WithAlpha( opacity );
			painter.Circle( at, Slot == 0 ? 6f : 3f );
		}
	}

	static float Approach( float from, float to, float step )
	{
		float delta = Angles.NormalizeAngle( to - from );
		return Angles.NormalizeAngle( from + Math.Clamp( delta, -step, step ) );
	}
}
