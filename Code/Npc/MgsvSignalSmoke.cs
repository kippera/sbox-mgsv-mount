namespace FoxEngine.Npc;

/// <summary>
/// A column of coloured smoke rising from a spot for a while (host-driven, synced; every machine draws its own
/// particles): a flare grenade's yellow-green signal (the game's burst colour, 0.98 1 0.1, for its 30 s), or the ochre
/// puff of a bait bottle breaking. The game's own smoke effects can't be tinted from the mount, so this draws it with
/// s&amp;box's smoke sprites, as the UAV's clouds do. A signal is seen: every 2 s soldiers who can see it go to Caution
/// (the game: soldiers who see a flare's smoke grow cautious). When it ends it takes <see cref="Source"/> (the spent
/// can) with it.
/// </summary>
[Title( "MGSV Signal Smoke" ), Category( "Metal Gear Solid V" ), Icon( "cloud" )]
public sealed class MgsvSignalSmoke : Component
{
	[Sync( SyncFlags.FromHost )] public Color Tint { get; set; } = new( 0.85f, 0.9f, 0.2f );

	/// <summary>Seconds it pours out (then it thins over <see cref="FadeTime"/>).</summary>
	[Sync( SyncFlags.FromHost )] public float Duration { get; set; } = 30f;

	/// <summary>How wide the column is at its foot (engine units).</summary>
	[Sync( SyncFlags.FromHost )] public float Radius { get; set; } = 3f * SoldierSettings.Metre;

	/// <summary>Soldiers who see it grow cautious (a flare's signal).</summary>
	[Property] public bool Alarms { get; set; }

	/// <summary>What gave it off: destroyed with it (a flare's spent can).</summary>
	[Property] public GameObject Source { get; set; }

	const float FadeTime = 4f, SightReach = 70f * SoldierSettings.Metre;

	TimeSince age;
	TimeUntil nextLook;
	ParticleSphereEmitter emitter;

	/// <summary>Host: smoke at <paramref name="at"/> for <paramref name="seconds"/>.</summary>
	internal static MgsvSignalSmoke Spawn( Vector3 at, Color tint, float seconds, float radius, bool alarms, GameObject source )
	{
		var go = new GameObject( true, "mgsv_signal_smoke" ) { NetworkMode = NetworkMode.Object };
		go.WorldPosition = at;
		var smoke = go.AddComponent<MgsvSignalSmoke>();
		smoke.Tint = tint;
		smoke.Duration = seconds;
		smoke.Radius = radius;
		smoke.Alarms = alarms;
		smoke.Source = source;
		if ( Networking.IsActive ) go.NetworkSpawn();
		return smoke;
	}

	protected override void OnStart()
	{
		age = 0;
		if ( Application.IsDedicatedServer ) return;
		var go = new GameObject( GameObject, true, "particles" ) { NetworkMode = NetworkMode.Never };
		go.LocalPosition = Vector3.Up * 10f;
		var effect = go.AddComponent<ParticleEffect>();
		effect.MaxParticles = 300;
		effect.Lifetime = Duration > 8f ? 9f : 4f;
		effect.Damping = 1f;
		effect.Scale = new ParticleFloat
		{
			Type = ParticleFloat.ValueType.Range,
			Evaluation = ParticleFloat.EvaluationType.Life,
			ConstantA = Radius * 0.5f,
			ConstantB = Radius * 2.2f,
		};
		effect.Alpha = 0.75f;
		effect.ApplyColor = true;
		effect.ApplyAlpha = true;
		effect.ApplyShape = true;
		effect.Tint = Tint;
		effect.StartVelocity = 30f;
		effect.Force = true;
		// It rises as a column, leaning a little as smoke does
		effect.ForceDirection = Vector3.Up * 40f + Vector3.Forward * 4f;

		emitter = go.AddComponent<ParticleSphereEmitter>();
		emitter.Loop = true;
		emitter.Duration = 5f;
		emitter.Burst = Duration > 8f ? 6f : 14f;
		emitter.Rate = Duration > 8f ? 9f : 6f;
		emitter.Radius = MathF.Max( 4f, Radius * 0.3f );

		var sprites = go.AddComponent<ParticleSpriteRenderer>();
		var texture = Texture.Load( "textures/particles/smoke/smoke_loop_a.vtex" );
		if ( texture is not null && !texture.IsError ) sprites.Sprite = Sprite.FromTexture( texture );
		sprites.Scale = 1f;
		sprites.Lighting = true;
		sprites.Shadows = false;
		sprites.DepthFeather = 30f;
	}

	protected override void OnUpdate()
	{
		// It stops pouring at its time, and what is out drifts off
		if ( emitter.IsValid() )
		{
			emitter.Rate = age < Duration ? ( Duration > 8f ? 9f : 6f ) : 0f;
			// One burst at the start: a looping emitter bursts again every loop otherwise
			if ( age > 0.5f ) emitter.Burst = 0f;
		}
		if ( IsProxy ) return;
		if ( age > Duration + FadeTime + 5f )
		{
			if ( Source.IsValid() ) Source.Destroy();
			GameObject.Destroy();
			return;
		}
		if ( Alarms && age < Duration && nextLook <= 0 ) Seen();
	}

	/// <summary>Soldiers who can see the smoke grow cautious, looking to where it rises.</summary>
	void Seen()
	{
		nextLook = 2f;
		var top = WorldPosition + Vector3.Up * MathF.Max( Radius, 60f );
		foreach ( var soldier in Scene.GetAllComponents<MgsvSoldier>() )
		{
			if ( soldier.Health <= 0 || soldier.KnockedOut || soldier.Phase >= SoldierPhase.Caution ) continue;
			var eye = soldier.WorldPosition + Vector3.Up * soldier.EyeHeight;
			if ( eye.Distance( top ) > SightReach ) continue;
			var sight = Scene.Trace.Ray( eye, top ).IgnoreGameObjectHierarchy( soldier.GameObject ).WithoutTags( "trigger", "debris", "player", "npc" ).Run();
			if ( sight.Hit ) continue;
			soldier.RaisePhase( SoldierPhase.Caution, WorldPosition, radio: false );
		}
	}
}
