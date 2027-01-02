using FoxEngine.Formats;
using FoxEngine.Effects;

namespace FoxEngine.Npc;

/// <summary>
/// A launcher's round in flight (host-driven, its place synced): the game's own round model (a rocket's magazine part,
/// a 40 mm or 20 mm grenade), flying at its bullet row's speed and falling at its gravity, bursting where it hits with
/// the round's own blast (its "Active" effect) and its trail (its "TailSmoke") behind it. Rockets and missiles also
/// burst at the launcher's longest range. A guided missile (CGM 25, the Honey Bee) leaves the tube slowly, then its motor
/// takes it to <see cref="CruiseSpeed"/> and it steers for <see cref="Target"/>.
/// </summary>
[Title( "MGSV Launcher Round" ), Category( "Metal Gear Solid V" ), Icon( "rocket_launch" )]
public sealed class MgsvProjectile : Component
{
	/// <summary>Velocity (engine units a second); set by the launcher before it's spawned.</summary>
	[Property] public Vector3 Velocity { get; set; }

	/// <summary>Fall (engine units a second squared); a guided missile falls only until its motor lights.</summary>
	[Property] public float Gravity { get; set; }

	/// <summary>Where it bursts on its own (engine units flown); 0 never (grenades fly until they land).</summary>
	[Property] public float MaxDistance { get; set; }

	/// <summary>A guided missile: its motor lights after <see cref="BoostDelay"/> and takes it to this speed.</summary>
	[Property] public bool Guided { get; set; }
	[Property] public float CruiseSpeed { get; set; }
	[Property] public float BoostDelay { get; set; } = 0.25f;

	/// <summary>What a guided missile steers for (locked on before the shot); none: straight on.</summary>
	[Property] public GameObject Target { get; set; }

	[Property] public float BlastRadius { get; set; }
	[Property] public float BlastDamage { get; set; }
	[Property] public bool NonLethal { get; set; }

	/// <summary>A smoke or sleep-gas round: where it lands it leaves the cloud (<see cref="UavCloud"/>: smoke hides, gas knocks out).</summary>
	[Property] public bool Cloud { get; set; }
	[Property] public UavCloudKind CloudKind { get; set; }

	/// <summary>The round's effects (.vfx names): its blast, and its trail while it flies.</summary>
	[Property, Sync] public string BlastEffect { get; set; }
	[Property, Sync] public string TrailEffect { get; set; }
	/// <summary>A Wwise event its blast posts where it lands (the Battle Gear's railgun hit), with the effect.</summary>
	[Property] public string BlastEvent { get; set; }

	/// <summary>A lobbed round: the Wwise event it makes as it comes down, and when (seconds from the shot).</summary>
	[Property, Sync] public string FallEvent { get; set; }
	[Property, Sync] public float FallAfter { get; set; }

	/// <summary>How long before it lands that is heard, seconds.</summary>
	const float FallLead = 1.4f;

	/// <summary>
	/// A vehicle gun's round: what it does to vehicles in its blast, by the game's own vehicle columns of its attack row
	/// (damage and impact; <see cref="MgsvVehicle.GameHit"/>). Zero: vehicles take the blast as anyone does.
	/// </summary>
	[Property] public float VehicleDamage { get; set; }
	[Property] public float VehicleImpact { get; set; }

	/// <summary>Who fired it: never hit by it in its first instant, and the blast's attacker.</summary>
	[Property] public GameObject Attacker { get; set; }

	/// <summary>The weapon that fired it (the kill feed shows its icon), or null.</summary>
	[Property] public GameObject Weapon { get; set; }

	/// <summary>Turn rate of a guided missile once its motor is lit, degrees a second.</summary>
	const float TurnRate = 140f;

	/// <summary>Longest it flies, seconds (a grenade lobbed into the sky comes down well before).</summary>
	const float Lifetime = 20f;

	TimeSince launched;
	float flown;
	bool burst;

	protected override void OnStart()
	{
		launched = 0;
		if ( !Velocity.IsNearZeroLength ) WorldRotation = Rotation.LookAt( Velocity );
		// Its trail on every machine, riding with it
		if ( !Application.IsDedicatedServer && !string.IsNullOrEmpty( TrailEffect ) )
			MgsvEffects.Play( TrailEffect, WorldPosition, WorldRotation, looping: true, parent: GameObject );
	}

	bool fell;

	protected override void OnUpdate()
	{
		if ( fell || string.IsNullOrEmpty( FallEvent ) || launched < FallAfter || Application.IsDedicatedServer ) return;
		fell = true;
		MgsvVehicleSounds.Play( FallEvent, WorldPosition, 1f, 150f );
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || burst ) return;
		float dt = Time.Delta;
		var velocity = Velocity;
		bool motor = Guided && launched > BoostDelay;
		if ( motor )
		{
			// The motor: up to cruise, and round toward the target
			float speed = MathF.Min( velocity.Length + CruiseSpeed * 2f * dt, CruiseSpeed );
			var heading = velocity.IsNearZeroLength ? WorldRotation.Forward : velocity.Normal;
			if ( Target.IsValid() )
			{
				var aim = ( TargetPoint( Target ) - WorldPosition ).Normal;
				float angle = MathF.Acos( Math.Clamp( Vector3.Dot( heading, aim ), -1f, 1f ) ) * 180f / MathF.PI;
				float step = angle > 0.01f ? MathF.Min( TurnRate * dt / angle, 1f ) : 1f;
				heading = Vector3.Lerp( heading, aim, step ).Normal;
			}
			velocity = heading * speed;
		}
		else velocity += Vector3.Down * Gravity * dt;
		Velocity = velocity;

		var from = WorldPosition;
		var to = from + velocity * dt;
		var trace = Scene.Trace.Ray( from, to )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "playerclip", "debris" );
		// Not its own launcher's holder as it leaves the tube
		if ( Attacker.IsValid() && launched < 0.5f ) trace = trace.IgnoreGameObjectHierarchy( Attacker.Root );
		var hit = trace.Run();
		if ( hit.Hit )
		{
			Burst( hit.EndPosition - velocity.Normal * 4f );
			return;
		}
		WorldPosition = to;
		if ( !velocity.IsNearZeroLength ) WorldRotation = Rotation.LookAt( velocity );
		flown += ( to - from ).Length;
		if ( MaxDistance > 0f && flown >= MaxDistance || launched > Lifetime ) Burst( to );
	}

	/// <summary>Where to steer for on a target: the middle of what it draws, else a metre over its feet.</summary>
	static Vector3 TargetPoint( GameObject target )
	{
		var bounds = target.GetBounds();
		return bounds.Size.Length > 1f ? bounds.Center : target.WorldPosition + Vector3.Up * SoldierSettings.Metre;
	}

	/// <summary>Host: the blast, hurting everyone around not shielded, and the round's own explosion everywhere.</summary>
	void Burst( Vector3 at )
	{
		if ( burst ) return;
		burst = true;
		bool vehicleRound = VehicleDamage > 0f && BlastRadius > 0f;
		if ( vehicleRound )
			foreach ( var vehicle in Scene.GetAllComponents<MgsvVehicle>() )
			{
				var bounds = vehicle.GameObject.GetBounds();
				float distance = bounds.ClosestPoint( at ).Distance( at );
				if ( distance > BlastRadius ) continue;
				// Full in the middle, half at the edge; its tyres or treads too, near enough
				vehicle.GameHit( VehicleDamage * ( 1f - 0.5f * distance / BlastRadius ), VehicleImpact, bullet: false, Attacker );
				vehicle.GetComponent<MgsvVehicleDrive>()?.ShotAt( at, VehicleDamage * ( 1f - 0.5f * distance / BlastRadius ), VehicleImpact, blast: true );
			}
		if ( BlastDamage > 0f && BlastRadius > 0f )
		{
			var blast = new GameObject( true, "mgsv_round_blast" );
			blast.WorldPosition = at;
			// Added disabled: enabled, it would blast at once with its defaults (13 m, 100 damage) before these are set
			var damage = blast.AddComponent<RadiusDamage>( false );
			damage.DamageOnEnabled = false;
			damage.Radius = BlastRadius;
			damage.DamageAmount = BlastDamage;
			damage.Occlusion = true;
			damage.DamageTags?.Add( NonLethal ? "melee" : "explosion" );
			// Vehicles took theirs above
			if ( vehicleRound ) damage.DamageTags?.Add( MgsvVehicle.VehicleRoundTag );
			damage.Attacker = Attacker;
			if ( Weapon.IsValid() ) damage.Weapon = Weapon;
			damage.Ignore = GameObject;
			damage.Apply();
			blast.Destroy();
		}
		if ( Cloud ) UavCloud.Spawn( at, CloudKind, Attacker );
		MgsvEffects.Broadcast( string.IsNullOrEmpty( BlastEffect ) ? MgsvEffects.GrenadeBlast : BlastEffect, at, Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ) );
		if ( !string.IsNullOrEmpty( BlastEvent ) ) MgsvVehicleSounds.PlayEverywhere( BlastEvent, at, 1f, 300f );
		// Heard like a gunshot by the soldiers around
		foreach ( var soldier in Scene.GetAllComponents<MgsvSoldier>() )
			if ( soldier.Health > 0 && soldier.Phase < SoldierPhase.Evasion && soldier.WorldPosition.Distance( at ) < 60f * SoldierSettings.Metre )
				soldier.Suspect( at, urgent: true, startle: soldier.Awareness == SoldierAwareness.Relaxed, FoxEngine.Formats.RadioLines.Explosion );
		GameObject.Destroy();
	}

	/// <summary>Host: launches a vehicle gun's round (a tank shell, an autocannon's, a rocket) from <paramref name="origin"/> along <paramref name="direction"/>.</summary>
	/// <remarks><paramref name="speed"/>: how fast, when not the gun's own (a mortar's); <paramref name="seconds"/>: how long till it comes down, for the sound of it.</remarks>
	internal static MgsvProjectile Launch( MgsvVehicleGun gun, Vector3 origin, Vector3 direction, GameObject attacker, float speed = 0f, float seconds = 0f )
	{
		var go = new GameObject( true, "mgsv_vehicle_round" );
		go.WorldPosition = origin;
		go.WorldRotation = Rotation.LookAt( direction );
		go.Tags.Add( "projectile" );
		var renderer = go.AddComponent<ModelRenderer>();
		if ( !string.IsNullOrEmpty( gun.RoundModel ) && Model.Load( gun.RoundModel ) is { IsError: false } own ) renderer.Model = own;
		else
		{
			renderer.Model = Model.Sphere;
			renderer.Tint = new Color( 0.3f, 0.28f, 0.22f );
			go.WorldScale = gun.RoundScale;
		}
		var round = go.AddComponent<MgsvProjectile>();
		round.Velocity = direction.Normal * ( speed > 0f ? speed : gun.RoundSpeed );
		if ( seconds > 0f && !string.IsNullOrEmpty( gun.FallEvent ) )
		{
			round.FallEvent = gun.FallEvent;
			round.FallAfter = MathF.Max( seconds - FallLead, 0.1f );
		}
		round.Gravity = gun.RoundGravity;
		round.MaxDistance = gun.MaxRange;
		round.BlastRadius = gun.BlastRadius;
		round.BlastDamage = GameDamage.Sandbox( gun.Lethal, GameDamageScale.Soldier );
		round.VehicleDamage = gun.VehicleDamage;
		round.VehicleImpact = gun.VehicleImpact;
		round.BlastEffect = gun.BlastEffect;
		round.BlastEvent = gun.BlastEvent;
		round.TrailEffect = gun.TrailEffect;
		round.Attacker = attacker;
		go.NetworkSpawn();
		return round;
	}

	/// <summary>
	/// Host: launches a round of <paramref name="gun"/> from <paramref name="origin"/> along <paramref name="direction"/>,
	/// at <paramref name="target"/> when it's guided and locked. <paramref name="attacker"/>: a soldier who fires one like it
	/// (<paramref name="gun"/> is then only its numbers).
	/// </summary>
	internal static MgsvProjectile Launch( MgsvGun gun, Vector3 origin, Vector3 direction, GameObject target, GameObject attacker = null )
	{
		var go = new GameObject( true, "mgsv_launcher_round" );
		go.WorldPosition = origin;
		go.WorldRotation = Rotation.LookAt( direction );
		go.Tags.Add( "projectile" );
		var renderer = go.AddComponent<ModelRenderer>();
		if ( !string.IsNullOrEmpty( gun.RoundModel ) && Model.Load( gun.RoundModel ) is { IsError: false } model ) renderer.Model = model;
		else
		{
			renderer.Model = Model.Sphere;
			renderer.Tint = new Color( 0.25f, 0.25f, 0.2f );
			go.WorldScale = 0.05f;
		}
		var round = go.AddComponent<MgsvProjectile>();
		round.Guided = gun.Guided;
		round.Velocity = direction.Normal * gun.RoundSpeed;
		round.CruiseSpeed = MathF.Max( gun.RoundCruiseSpeed, gun.RoundSpeed );
		round.Gravity = gun.RoundGravity;
		round.MaxDistance = gun.RoundMaxDistance;
		round.Target = target;
		round.BlastRadius = gun.BlastRadius;
		round.BlastDamage = gun.BlastDamage;
		round.NonLethal = gun.NonLethal;
		round.Cloud = gun.RoundKind is RoundKind.Smoke or RoundKind.Sleep;
		round.CloudKind = gun.RoundKind == RoundKind.Sleep ? UavCloudKind.Sleep : UavCloudKind.Smoke;
		round.BlastEffect = gun.RoundBlast;
		round.TrailEffect = gun.RoundTrail;
		round.Attacker = attacker ?? gun.Shooter;
		if ( attacker is null ) round.Weapon = gun.GameObject;
		go.NetworkSpawn();
		return round;
	}
}
