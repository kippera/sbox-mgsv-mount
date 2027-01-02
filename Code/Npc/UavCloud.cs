namespace FoxEngine.Npc;

/// <summary>What an <see cref="MgsvUav"/>'s shell leaves.</summary>
public enum UavCloudKind { Smoke, Sleep }

/// <summary>
/// A smoke or sleep-gas cloud from an <see cref="MgsvUav"/>'s shell (stage 3e): it billows up to its radius in a couple
/// of seconds, lasts its time, and thins away.
/// <list type="bullet">
/// <item>Smoke blocks sight: no Fox Engine NPC (soldiers, the UAV itself, Survive's wanderers) sees through it
/// (<see cref="Blocks"/>, asked by <see cref="FoxPerception.CanSee"/>).</item>
/// <item>Sleep gas drains the stamina of MGSV soldiers inside it until they drop (<see cref="MgsvSoldier.InhaleGas"/>).
/// On a player it is only something to see: s&amp;box players have no stamina to drain.</item>
/// </list>
/// Synced from the host; every machine draws its own particles.
/// </summary>
[Title( "MGSV UAV Cloud" ), Category( "Metal Gear Solid V" ), Icon( "cloud" )]
public sealed class UavCloud : Component
{
	[Sync( SyncFlags.FromHost )] public UavCloudKind Kind { get; set; }

	/// <summary>Full radius, engine units.</summary>
	[Sync( SyncFlags.FromHost )] public float Radius { get; set; } = 240f;

	/// <summary>Seconds it lasts.</summary>
	[Sync( SyncFlags.FromHost )] public float Duration { get; set; } = 20f;

	/// <summary>Who fired it.</summary>
	[Property] public GameObject Source { get; set; }

	const float GrowTime = 2f, FadeTime = 4f;

	static readonly List<UavCloud> active = new();

	TimeSince age;
	TimeUntil nextBreath;
	ParticleEffect effect;
	ParticleSphereEmitter emitter;

	/// <summary>Its radius now: growing, full, then thinning (engine units).</summary>
	public float CurrentRadius
	{
		get
		{
			float grow = Math.Clamp( age / GrowTime, 0f, 1f );
			float fade = Math.Clamp( ( Duration - age ) / FadeTime, 0f, 1f );
			return Radius * MathF.Sqrt( grow ) * ( 0.6f + 0.4f * fade ) * ( fade > 0 ? 1f : 0f );
		}
	}

	/// <summary>Whether smoke lies across the sight line from <paramref name="from"/> to <paramref name="to"/>.</summary>
	public static bool Blocks( Scene scene, Vector3 from, Vector3 to )
	{
		lock ( active )
		{
			if ( active.Count == 0 ) return false;
			foreach ( var cloud in active )
			{
				if ( !cloud.IsValid() || cloud.Scene != scene || cloud.Kind != UavCloudKind.Smoke ) continue;
				// Thinning, it stops hiding before it is gone
				float radius = cloud.CurrentRadius * ( cloud.age > cloud.Duration - FadeTime * 0.5f ? 0.3f : 0.85f );
				if ( radius <= 1f ) continue;
				if ( DistanceToSegment( cloud.WorldPosition, from, to ) < radius ) return true;
			}
		}
		return false;
	}

	/// <summary>Leaves a cloud at <paramref name="at"/> (host).</summary>
	internal static UavCloud Spawn( Vector3 at, UavCloudKind kind, GameObject source ) => Spawn( at, kind, source, 0f, 0f );

	/// <summary>A cloud of <paramref name="radius"/> (engine units) lasting <paramref name="seconds"/>; 0 for the UAV shell's own.</summary>
	internal static UavCloud Spawn( Vector3 at, UavCloudKind kind, GameObject source, float radius, float seconds )
	{
		var go = new GameObject( true, kind == UavCloudKind.Smoke ? "mgsv_uav_smoke" : "mgsv_uav_gas" ) { NetworkMode = NetworkMode.Object };
		go.WorldPosition = at;
		var cloud = go.AddComponent<UavCloud>();
		cloud.Kind = kind;
		cloud.Source = source;
		cloud.Radius = radius > 0f ? radius : UavSettings.CloudRadius * SoldierSettings.Metre;
		cloud.Duration = MathF.Max( 3f, seconds > 0f ? seconds : kind == UavCloudKind.Smoke ? UavSettings.SmokeTime : UavSettings.GasTime );
		if ( Networking.IsActive ) go.NetworkSpawn();
		// A player's, near soldiers: they take masks along from then on
		if ( source.IsValid() && source.GetComponentInParent<PlayerController>().IsValid() && source.Scene.GetAllComponents<MgsvSoldier>()
			.Any( s => s.Health > 0 && s.Faction != Sandbox.Npcs.Factions.Ally && s.WorldPosition.Distance( at ) < cloud.Radius + 15f * SoldierSettings.Metre ) ) SoldierRevenge.Smoked();
		return cloud;
	}

	protected override void OnEnabled()
	{
		lock ( active ) active.Add( this );
	}

	protected override void OnDisabled()
	{
		lock ( active ) active.Remove( this );
	}

	protected override void OnStart()
	{
		age = 0;
		MakeParticles();
	}

	protected override void OnUpdate()
	{
		float radius = CurrentRadius;
		if ( emitter.IsValid() )
		{
			emitter.Radius = MathF.Max( 8f, radius * 0.75f );
			// Stop making more as it thins, so the last of it drifts off
			emitter.Rate = age < Duration - FadeTime ? ( Kind == UavCloudKind.Smoke ? 26f : 18f ) : 0f;
		}
		if ( SoldierSettings.Debug )
			DebugOverlay.Sphere( new Sphere( WorldPosition, radius ), Kind == UavCloudKind.Smoke ? new Color( 0.8f, 0.8f, 0.8f, 0.4f ) : new Color( 0.6f, 0.9f, 0.5f, 0.4f ), 0f, default, false );

		if ( IsProxy ) return;
		if ( age > Duration + 3f )
		{
			GameObject.Destroy();
			return;
		}
		if ( Kind == UavCloudKind.Sleep && nextBreath <= 0 ) Breathe( radius );
	}

	/// <summary>Every soldier inside breathes some in.</summary>
	void Breathe( float radius )
	{
		const float Every = 0.25f;
		nextBreath = Every;
		if ( radius <= 1f || age > Duration ) return;
		foreach ( var soldier in Scene.GetAllComponents<MgsvSoldier>() )
		{
			if ( !soldier.IsValid() || soldier.Health <= 0 ) continue;
			var head = soldier.WorldPosition + Vector3.Up * soldier.EyeHeight;
			// Down low it is thickest: standing in it, or lying in it
			if ( DistanceToSegment( WorldPosition, soldier.WorldPosition, head ) > radius ) continue;
			soldier.InhaleGas( UavSettings.GasDrain * Every, WorldPosition );
		}
	}

	/// <summary>Billowing sprites, grey smoke or a yellow-green gas, made on every machine.</summary>
	void MakeParticles()
	{
		var go = new GameObject( GameObject, true, "particles" ) { NetworkMode = NetworkMode.Never };
		go.LocalPosition = Vector3.Up * 20f;
		effect = go.AddComponent<ParticleEffect>();
		effect.MaxParticles = 500;
		effect.Lifetime = 7f;
		effect.Damping = 2f;
		// Puffs as wide as the cloud, swelling as they age, so it reads as one thick bank rather than separate wisps
		effect.Scale = new ParticleFloat
		{
			Type = ParticleFloat.ValueType.Range,
			Evaluation = ParticleFloat.EvaluationType.Life,
			ConstantA = Radius * 0.6f,
			ConstantB = Radius * 1.3f,
		};
		effect.Alpha = Kind == UavCloudKind.Smoke ? 0.8f : 0.5f;
		effect.ApplyColor = true;
		effect.ApplyAlpha = true;
		// Without it Scale is never applied, and the puffs stayed tiny specks scattered through the cloud
		effect.ApplyShape = true;
		effect.Tint = Kind == UavCloudKind.Smoke ? new Color( 0.82f, 0.82f, 0.8f ) : new Color( 0.75f, 0.85f, 0.45f );
		effect.StartVelocity = 40f;
		effect.Force = true;
		effect.ForceDirection = Vector3.Up * 8f;

		emitter = go.AddComponent<ParticleSphereEmitter>();
		emitter.Loop = true;
		emitter.Duration = 5f;
		emitter.Burst = 40f;
		emitter.Rate = 26f;
		emitter.Radius = 30f;

		var sprites = go.AddComponent<ParticleSpriteRenderer>();
		var texture = Texture.Load( "textures/particles/smoke/smoke_loop_a.vtex" );
		if ( texture is not null && !texture.IsError ) sprites.Sprite = Sprite.FromTexture( texture );
		sprites.Scale = 1f;
		sprites.Lighting = true;
		sprites.Shadows = false;
		sprites.DepthFeather = 30f;
	}

	static float DistanceToSegment( Vector3 point, Vector3 a, Vector3 b )
	{
		var ab = b - a;
		float length = ab.LengthSquared;
		float t = length < 1e-4f ? 0f : Math.Clamp( Vector3.Dot( point - a, ab ) / length, 0f, 1f );
		return point.Distance( a + ab * t );
	}
}
