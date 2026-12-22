using FoxEngine.Effects;

namespace FoxEngine.Npc;

/// <summary>
/// A Survive player round in flight (stage S5), host-driven with its place synced: an arrow loosed from a bow, a
/// grenade-launcher or missile shell, a slingshot's stone. It flies at its speed and falls at its gravity (both from the
/// game's shell row), hits what it meets through hitboxes (an arrow in a creature's head is a weak-point hit), deals its
/// damage to it and, for a shell or a blast arrow, bursts with its blast. An arrow that lands in the world stays there
/// a while. Its landing plays the game's hit or miss sound and the burst its effect on every machine.
/// </summary>
[Title( "Survive Round" ), Category( "Metal Gear Survive" ), Icon( "arrow_forward" )]
public sealed class SurviveProjectile : Component
{
	/// <summary>Velocity (engine units a second) and fall (engine units a second squared).</summary>
	[Property] public Vector3 Velocity { get; set; }
	[Property] public float Gravity { get; set; }

	/// <summary>The direct hit: damage (the sandbox's), push, and its damage tags (space-separated).</summary>
	[Property] public float Damage { get; set; }
	[Property] public float Force { get; set; }
	[Property] public string DamageTags { get; set; }

	/// <summary>A burst where it lands: radius (engine units) and damage; its effect (a Survive .vfx name).</summary>
	[Property] public float BlastRadius { get; set; }
	[Property] public float BlastDamage { get; set; }
	[Property] public string BlastEffect { get; set; }

	/// <summary>Its trail while it flies (a Survive .vfx name), on every machine.</summary>
	[Property, Sync] public string TrailEffect { get; set; }

	/// <summary>The sounds of its landing: on something that can be hurt, and on anything else (Wwise event ids).</summary>
	[Property] public uint HitSound { get; set; }
	[Property] public uint MissSound { get; set; }

	/// <summary>Where it bursts on its own (engine units flown; 0 never).</summary>
	[Property] public float MaxDistance { get; set; }

	/// <summary>It stays where it lands in the world (an arrow), this many seconds.</summary>
	[Property] public float StickSeconds { get; set; }

	/// <summary>Who loosed it (never hit by it as it leaves, credited with its damage) and with what.</summary>
	[Property] public GameObject Attacker { get; set; }
	[Property] public GameObject Weapon { get; set; }

	/// <summary>Longest it flies, seconds.</summary>
	const float Lifetime = 15f;

	TimeSince launched;
	float flown;
	bool done;
	TimeSince stuck;

	protected override void OnStart()
	{
		launched = 0;
		if ( !Velocity.IsNearZeroLength ) WorldRotation = Rotation.LookAt( Velocity );
		if ( !Application.IsDedicatedServer && !string.IsNullOrEmpty( TrailEffect ) )
			SurviveEffects.Play( TrailEffect, WorldPosition, WorldRotation, looping: true, parent: GameObject );
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		if ( done )
		{
			if ( stuck > StickSeconds ) GameObject.Destroy();
			return;
		}
		float dt = Time.Delta;
		var velocity = Velocity + Vector3.Down * Gravity * dt;
		Velocity = velocity;
		var from = WorldPosition;
		var to = from + velocity * dt;
		var trace = Scene.Trace.Ray( from, to )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "playerclip", "debris", "projectile" )
			.UseHitboxes();
		if ( Attacker.IsValid() && launched < 0.5f ) trace = trace.IgnoreGameObjectHierarchy( Attacker.Root );
		var hit = trace.Run();
		if ( hit.Hit )
		{
			Land( hit );
			return;
		}
		WorldPosition = to;
		if ( !velocity.IsNearZeroLength ) WorldRotation = Rotation.LookAt( velocity );
		flown += ( to - from ).Length;
		if ( MaxDistance > 0f && flown >= MaxDistance || launched > Lifetime ) Burst( to, null );
	}

	/// <summary>Host: it hits something: the direct hit, then its burst, or it stays (an arrow in the world) or goes.</summary>
	void Land( SceneTraceResult hit )
	{
		bool body = hit.GameObject.IsValid() && hit.GameObject.GetComponentInParent<IDamageable>() is not null;
		if ( Damage > 0f || Force > 0f )
		{
			var tags = new TagSet();
			foreach ( var tag in ( DamageTags ?? "" ).Split( ' ', StringSplitOptions.RemoveEmptyEntries ) ) tags.Add( tag );
			BaseCombatWeapon.ShootBullet( hit, MathF.Max( Damage, 0f ), Force, Attacker, Weapon, tags, hitboxTags: true );
		}
		if ( BlastRadius > 0f )
		{
			Burst( hit.HitPosition - Velocity.Normal * 4f, hit.GameObject );
			return;
		}
		SurviveWeaponSounds.Broadcast( body ? HitSound : MissSound, hit.HitPosition );
		done = true;
		if ( !body && StickSeconds > 0f )
		{
			// Stuck where it struck, a little way in
			WorldPosition = hit.HitPosition - Velocity.Normal * 2f;
			stuck = 0;
			return;
		}
		GameObject.Destroy();
	}

	/// <summary>Host: the burst, hurting everyone in reach not shielded (the target hit directly too), and its effect everywhere.</summary>
	void Burst( Vector3 at, GameObject struck )
	{
		if ( done ) return;
		done = true;
		if ( BlastRadius > 0f && BlastDamage > 0f )
		{
			var blast = new GameObject( true, "survive_round_blast" );
			blast.WorldPosition = at;
			// Added disabled: enabled, RadiusDamage blasts at once with its defaults (512 units, 100 damage) before these are set
			var damage = blast.AddComponent<RadiusDamage>( false );
			damage.DamageOnEnabled = false;
			damage.Radius = BlastRadius;
			damage.DamageAmount = BlastDamage;
			damage.Occlusion = true;
			damage.DamageTags?.Add( "explosion" );
			damage.Attacker = Attacker;
			damage.Ignore = GameObject;
			damage.Apply();
			blast.Destroy();
		}
		if ( BlastRadius > 0f ) SurviveEffects.Broadcast( BlastEffect, at, Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ) );
		SurviveWeaponSounds.Broadcast( MissSound, at );
		GameObject.Destroy();
	}

	/// <summary>Host: sends one off from <paramref name="origin"/> along <paramref name="velocity"/>, drawn with <paramref name="model"/> (null: a small ball).</summary>
	internal static SurviveProjectile Launch( string model, Vector3 origin, Vector3 velocity, Action<SurviveProjectile> setup )
	{
		var go = new GameObject( true, "survive_round" );
		go.WorldPosition = origin;
		go.WorldRotation = Rotation.LookAt( velocity );
		go.Tags.Add( "projectile" );
		var renderer = go.AddComponent<ModelRenderer>();
		if ( !string.IsNullOrEmpty( model ) && Model.Load( model ) is { IsError: false } loaded ) renderer.Model = loaded;
		else
		{
			renderer.Model = Model.Sphere;
			renderer.Tint = new Color( 0.35f, 0.32f, 0.28f );
			go.WorldScale = 0.03f;
		}
		var round = go.AddComponent<SurviveProjectile>();
		round.Velocity = velocity;
		setup?.Invoke( round );
		go.NetworkSpawn();
		return round;
	}
}
