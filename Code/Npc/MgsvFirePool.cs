using FoxEngine.Effects;
using Sandbox.Npcs;

namespace FoxEngine.Npc;

/// <summary>
/// The pool of burning fuel a petrol bomb leaves (host-driven, synced): for its time everyone and everything standing in
/// it burns (the game's ATK_MolotovCocktailFire, its life a second, scaled as the soldiers' damage), and whoever stays in
/// it is set alight (<see cref="MgsvBurning"/>, s&amp;box's own fire on the body); a flammable prop catches (its
/// <see cref="Prop.Ignite"/>). Animals keep off it. Every machine draws the flames: the game's own fire effect
/// (fx_tpp_firmtv01_s2, broadcast where it bursts) and s&amp;box's fire emitter on the pool, so it shows with the game's
/// effects off too.
/// </summary>
[Title( "MGSV Fire Pool" ), Category( "Metal Gear Solid V" ), Icon( "local_fire_department" )]
public sealed class MgsvFirePool : Component
{
	/// <summary>Its radius, engine units.</summary>
	[Sync( SyncFlags.FromHost )] public float Radius { get; set; } = 2.5f * SoldierSettings.Metre;

	/// <summary>Seconds it burns.</summary>
	[Sync( SyncFlags.FromHost )] public float Duration { get; set; } = 20f;

	/// <summary>Sandbox damage a second to whoever is in it (at full strength: it dies down over its last seconds).</summary>
	[Property] public float DamagePerSecond { get; set; } = 33f;

	/// <summary>Who threw it and with what (the kill is theirs).</summary>
	[Property] public GameObject Owner { get; set; }
	[Property] public GameObject Weapon { get; set; }

	/// <summary>Seconds someone it sets alight burns on.</summary>
	[Property] public float BurnTime { get; set; } = 10f;

	/// <summary>s&amp;box's fire emitter (the Sandbox content's flames), drawn on the pool.</summary>
	const string FlamesPrefab = "particles/fire.prefab";

	/// <summary>How often it burns what is in it (seconds), and how long someone must stand in it to catch.</summary>
	const float Tick = 0.5f, CatchAfter = 0.4f;

	/// <summary>Over its last seconds it dies down: smaller and weaker.</summary>
	const float DieDown = 4f;

	static readonly List<MgsvFirePool> live = new();

	TimeSince age;
	TimeUntil nextTick;
	readonly Dictionary<GameObject, float> inside = new();
	readonly List<GameObject> flames = new();

	/// <summary>Its strength now, 1 to 0 as it dies down.</summary>
	public float Strength => Math.Clamp( ( Duration - age ) / DieDown, 0f, 1f );

	/// <summary>Whether a live pool burns at <paramref name="at"/> (within <paramref name="margin"/> engine units of its edge).</summary>
	public static bool BurnsAt( Scene scene, Vector3 at, float margin = 0f )
	{
		lock ( live )
			foreach ( var pool in live )
				if ( pool.IsValid() && pool.Scene == scene && pool.Strength > 0f && pool.WorldPosition.WithZ( 0 ).Distance( at.WithZ( 0 ) ) < pool.Radius + margin
					&& MathF.Abs( pool.WorldPosition.z - at.z ) < pool.Radius )
					return true;
		return false;
	}

	/// <summary>Host: leaves a pool on the ground under <paramref name="at"/>.</summary>
	internal static MgsvFirePool Spawn( Scene scene, Vector3 at, GameObject owner, GameObject weapon, float radius, float seconds, float damagePerSecond )
	{
		// The fuel runs down to the ground under where it burst (off a wall, or through a vehicle: moving bodies are passed)
		var ground = scene.Trace.Ray( at + Vector3.Up * 20f, at - Vector3.Up * 600f ).IgnoreDynamic().WithoutTags( "trigger", "debris", "player", "npc" ).Run();
		var go = new GameObject( true, "mgsv_fire_pool" ) { NetworkMode = NetworkMode.Object };
		go.WorldPosition = ground.Hit ? ground.EndPosition : at;
		var pool = go.AddComponent<MgsvFirePool>();
		pool.Radius = radius;
		pool.Duration = seconds;
		pool.DamagePerSecond = damagePerSecond;
		pool.Owner = owner;
		pool.Weapon = weapon;
		if ( Networking.IsActive ) go.NetworkSpawn();
		return pool;
	}

	protected override void OnStart()
	{
		age = 0;
		lock ( live ) live.Add( this );
		if ( Application.IsDedicatedServer ) return;
		// s&box's flames over the pool: one in the middle, a ring round it
		if ( ResourceLibrary.Get<PrefabFile>( FlamesPrefab ) is not { } prefab ) return;
		int ring = Radius > 60f ? 5 : 3;
		for ( int i = 0; i <= ring; i++ )
		{
			var offset = i == 0 ? Vector3.Zero : Rotation.FromYaw( 360f * i / ring + Game.Random.Float( -15f, 15f ) ).Forward * Radius * 0.6f;
			var flame = GameObject.Clone( prefab, new CloneConfig { Parent = GameObject, Transform = new Transform( offset ), StartEnabled = true } );
			if ( !flame.IsValid() ) continue;
			flame.NetworkMode = NetworkMode.Never;
			flame.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			flame.LocalScale = Math.Clamp( Radius / 100f, 0.5f, 1.5f );
			flames.Add( flame );
		}
	}

	protected override void OnDestroy()
	{
		lock ( live ) live.Remove( this );
	}

	protected override void OnUpdate()
	{
		// Dying down: the flames shrink
		float scale = Math.Clamp( Radius / 100f, 0.5f, 1.5f ) * ( 0.3f + 0.7f * Strength );
		foreach ( var flame in flames )
			if ( flame.IsValid() ) flame.LocalScale = scale;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		if ( age > Duration ) { GameObject.Destroy(); return; }
		if ( nextTick > 0 ) return;
		nextTick = Tick;

		float strength = Strength;
		var centre = WorldPosition;
		seen.Clear();
		foreach ( var victim in Victims( centre ) )
		{
			if ( !seen.Add( victim ) ) continue;
			var prop = victim.GetComponent<Prop>();
			if ( prop is not null && prop.IsFlammable )
			{
				// A flammable prop catches (its own fire, from s&box), once
				if ( !prop.IsOnFire ) prop.Ignite();
				continue;
			}
			var info = new DamageInfo( DamagePerSecond * Tick * strength, Owner, Weapon )
			{
				Position = victim.WorldPosition + Vector3.Up * 8f,
				Origin = centre,
			};
			info.Tags.Add( "fire" );
			info.Tags.Add( "burn" );
			victim.GetComponent<Component.IDamageable>()?.OnDamage( info );
			if ( prop is not null ) continue; // a prop that doesn't burn is only scorched
			// Seen on an earlier tick too: it has stood in the fire a while, and catches
			float time = inside.TryGetValue( victim, out var t ) ? t + Tick : 0f;
			inside[victim] = time;
			if ( time >= CatchAfter ) MgsvBurning.Ignite( victim, BurnTime, Owner, Weapon );
		}
		foreach ( var gone in inside.Keys.Where( k => !seen.Contains( k ) ).ToList() ) inside.Remove( gone );

		// A placed petrol bomb in it goes up too
		MgsvSupportItem.SetOffPlacedFire( Scene, centre, Radius, Owner );

		// Animals near it run from it (not D-Dog or the puppy: they keep with their owner)
		foreach ( var animal in Scene.GetAllComponents<MgsvAnimal>() )
			if ( animal.Health > 0 && animal.Profile?.Kind != FoxEngine.Formats.AnimalKind.Companion && animal.State != AnimalState.Fleeing
				&& animal.WorldPosition.Distance( centre ) < Radius + FleeMargin ) animal.Flee( centre );
	}

	/// <summary>How far past its edge animals keep off it (engine units).</summary>
	internal const float FleeMargin = 4f * SoldierSettings.Metre;

	readonly HashSet<GameObject> seen = new();

	/// <summary>What stands in it: people and NPCs on their feet (not someone seated in a vehicle, on a horse or at a gun), and props.</summary>
	IEnumerable<GameObject> Victims( Vector3 centre )
	{
		float r = Radius * Math.Clamp( 0.4f + 0.6f * Strength, 0.4f, 1f );
		bool In( Vector3 p ) => p.WithZ( 0 ).Distance( centre.WithZ( 0 ) ) < r && p.z > centre.z - 30f && p.z < centre.z + r * 0.6f + 20f;
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
			if ( npc.Health > 0 && ( npc.GameObject.Parent is null || npc.GameObject.Parent is Scene ) && In( npc.WorldPosition ) ) yield return npc.GameObject;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			if ( player.GameObject.Root == player.GameObject && In( player.WorldPosition ) ) yield return player.GameObject;
		foreach ( var hit in Scene.FindInPhysics( new Sphere( centre, r + 20f ) ) )
			if ( hit.GetComponentInParent<Prop>() is { } prop && In( prop.WorldPosition ) ) yield return prop.GameObject;
	}
}
