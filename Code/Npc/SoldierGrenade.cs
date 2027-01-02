using FoxEngine.Formats;

namespace FoxEngine.Npc;

/// <summary>A worked-out grenade throw: from his hand, which clip, how fast, and the arc it flies.</summary>
internal sealed class GrenadePlan
{
	public Vector3 Origin, Target, Velocity;
	public string Clip;
	public readonly List<Vector3> Arc = new();

	/// <summary>Where in the clip the grenade leaves his hand (a fraction of its length; from the pose renders, roughly).</summary>
	public float ReleaseFraction => Clip == MotionRoles.GrenadeLow ? 0.5f : 0.45f;

	const float MaxSpeed = 900f;

	/// <summary>A throw from <paramref name="soldier"/> to <paramref name="target"/>: a low arc, else a high one; null if neither clears.</summary>
	public static GrenadePlan Solve( MgsvSoldier soldier, Vector3 target )
	{
		var flat = ( target - soldier.WorldPosition ).WithZ( 0 );
		if ( flat.Length < 1f ) return null;
		var forward = flat.Normal;
		var origin = soldier.WorldPosition + Vector3.Up * ( soldier.EyeHeight - 4f ) + forward * 12f;
		float gravity = MathF.Abs( soldier.Scene.PhysicsWorld.Gravity.z );
		if ( gravity < 1f ) gravity = 800f;

		foreach ( var (angle, clip) in new[] { (35f, MotionRoles.GrenadeLow), (60f, MotionRoles.GrenadeHigh) } )
		{
			float d = ( target - origin ).WithZ( 0 ).Length;
			float h = target.z - origin.z;
			float theta = angle.DegreeToRadian();
			float cos = MathF.Cos( theta );
			float denominator = 2f * cos * cos * ( d * MathF.Tan( theta ) - h );
			if ( denominator <= 0 ) continue;
			float speed = MathF.Sqrt( gravity * d * d / denominator );
			if ( speed > MaxSpeed || float.IsNaN( speed ) ) continue;
			var velocity = forward * speed * cos + Vector3.Up * speed * MathF.Sin( theta );
			var plan = new GrenadePlan { Origin = origin, Target = target, Velocity = velocity, Clip = clip };
			if ( plan.Clear( soldier.Scene, gravity, d / ( speed * cos ) ) ) return plan;
		}
		return null;
	}

	/// <summary>Traces the arc in ten pieces: clear unless it hits something well short of the target.</summary>
	bool Clear( Scene scene, float gravity, float flightTime )
	{
		Arc.Clear();
		var last = Origin;
		Arc.Add( last );
		for ( int i = 1; i <= 10; i++ )
		{
			float t = flightTime * i / 10f;
			var point = Origin + Velocity * t + Vector3.Down * 0.5f * gravity * t * t;
			var hit = scene.Trace.Ray( last, point ).WithoutTags( "npc", "player", "playercontroller", "ragdoll", "trigger", "debris" ).Run();
			Arc.Add( point );
			if ( hit.Hit ) return hit.HitPosition.Distance( Target ) < 2f * SoldierSettings.Metre;
			last = point;
		}
		return true;
	}

	public void Draw( DebugOverlaySystem overlay )
	{
		for ( int i = 1; i < Arc.Count; i++ ) overlay.Line( Arc[i - 1], Arc[i], Color.Orange, 0f, default, false );
		overlay.Sphere( new Sphere( Target, 10f ), Color.Orange, 0f, default, false );
	}
}

/// <summary>
/// A thrown grenade: the game's hand grenade (EQP_SWP_Grenade, tr01, from the weapon models; a small ball when TPP isn't
/// mounted) that bounces, and after its fuse a blast that hurts everyone around it not shielded (the engine's
/// <see cref="RadiusDamage"/>), heard by the soldiers.
/// </summary>
[Title( "MGSV Grenade" ), Category( "Metal Gear Solid V" ), Icon( "brightness_high" )]
public sealed class SoldierGrenade : Component
{
	[Property] public GameObject Thrower { get; set; }
	[Property] public float Fuse { get; set; } = 3.5f;

	TimeSince spawned;

	/// <summary>Throws one from <paramref name="plan"/> (host).</summary>
	internal static void Throw( MgsvSoldier thrower, GrenadePlan plan )
	{
		var go = new GameObject( true, "mgsv_grenade" );
		go.WorldPosition = plan.Origin;
		go.Tags.Add( "debris" );
		var renderer = go.AddComponent<ModelRenderer>();
		if ( GameModel() is { } model )
		{
			renderer.Model = model;
			go.WorldRotation = Rotation.Random;
			go.AddComponent<ModelCollider>().Model = model;
		}
		else
		{
			renderer.Model = Model.Sphere;
			renderer.Tint = new Color( 0.2f, 0.25f, 0.15f );
			go.WorldScale = 0.08f;
			go.AddComponent<SphereCollider>().Radius = 3f / 0.08f;
		}
		var body = go.AddComponent<Rigidbody>();
		body.EnhancedCcd = true;
		var grenade = go.AddComponent<SoldierGrenade>();
		grenade.Thrower = thrower.GameObject;
		go.NetworkSpawn();
		body.Velocity = plan.Velocity;
		body.AngularVelocity = Vector3.Random * 8f;
	}

	/// <summary>The game's hand grenade model, or null (TPP not mounted, or it didn't build with a collision hull).</summary>
	static Model GameModel()
	{
		if ( SoldierArms.Weapon( "EQP_SWP_Grenade" ) is not { } weapon ) return null;
		var model = Model.Load( weapon.Model );
		return model is { IsError: false } && model.Physics?.Parts?.Count > 0 ? model : null;
	}

	protected override void OnStart() => spawned = 0;

	protected override void OnUpdate()
	{
		if ( IsProxy || spawned < Fuse ) return;
		Explode();
	}

	void Explode()
	{
		float radius = SoldierSettings.GrenadeRadius * SoldierSettings.Metre;
		var blast = new GameObject( true, "mgsv_grenade_blast" );
		blast.WorldPosition = WorldPosition + Vector3.Up * 4f;
		// Added disabled: an enabled RadiusDamage fires at once with its defaults (512 in, 100 damage) before ours are set
		var damage = blast.AddComponent<RadiusDamage>( false );
		damage.DamageOnEnabled = false;
		damage.Radius = radius;
		damage.DamageAmount = SoldierSettings.GrenadeDamage;
		damage.Occlusion = true;
		damage.DamageTags?.Add( "explosion" ); // knocks MGSV soldiers about (MgsvSoldier.Damage)
		damage.Attacker = Thrower;
		damage.Ignore = GameObject;
		damage.Apply();
		blast.Destroy();

		// The game's hand grenade blast (tr01's "Active" effect); the sphere stays for the debug overlay
		Effects.MgsvEffects.Broadcast( Effects.MgsvEffects.GrenadeBlast, WorldPosition, Rotation.FromYaw( Game.Random.Float( 0f, 360f ) ) );
		if ( SoldierSettings.Debug ) DebugOverlay.Sphere( new Sphere( WorldPosition, radius ), new Color( 1f, 0.5f, 0.1f, 0.6f ), 0.6f, default, false );
		// Heard like a gunshot by every NPC around (MGSV soldiers come running)
		foreach ( var npc in Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>() )
		{
			if ( npc is MgsvSoldier soldier && soldier.Health > 0 && soldier.Phase < SoldierPhase.Evasion && soldier.WorldPosition.Distance( WorldPosition ) < 60f * SoldierSettings.Metre )
				soldier.Suspect( WorldPosition, urgent: true, startle: soldier.Awareness == SoldierAwareness.Relaxed, FoxEngine.Formats.RadioLines.Explosion );
		}
		GameObject.Destroy();
	}
}
