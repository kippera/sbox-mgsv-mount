namespace FoxEngine.Npc;

/// <summary>
/// Someone set alight (by a <see cref="MgsvFirePool"/>), host-driven: s&amp;box's own fire on the body
/// (/prefabs/engine/ignite.prefab: its flames, embers and sound, so the Sandbox's extinguish finds and puts it out), with
/// its own damage off and the game's in its place: ATK_FireBurn's life every tick, credited to whoever threw the bomb,
/// for its time. Players aren't set alight (s&amp;box's own rule): the pool still burns them while they stand in it.
/// </summary>
[Title( "MGSV Burning" ), Category( "Metal Gear Solid V" ), Icon( "whatshot" )]
public sealed class MgsvBurning : Component
{
	/// <summary>Game life it takes each 0.2 s (ATK_FireBurn).</summary>
	const float BurnLife = 10f;

	/// <summary>Seconds between its hurts. The game doesn't say; a second, so a soldier's hit reaction doesn't run every frame.</summary>
	const float Tick = 1f;

	/// <summary>The game's rate (FireBurn's life each 0.2 s), over our tick.</summary>
	const float TicksPerGameTick = Tick / 0.2f;

	const string IgnitePrefab = "/prefabs/engine/ignite.prefab";

	[Property] public GameObject Owner { get; set; }
	[Property] public GameObject Weapon { get; set; }

	TimeUntil ends;
	TimeUntil nextTick;

	/// <summary>Host: sets <paramref name="root"/> alight for <paramref name="seconds"/> (longer, if it already burns).</summary>
	internal static void Ignite( GameObject root, float seconds, GameObject owner, GameObject weapon )
	{
		if ( !root.IsValid() || root.Tags.Has( "player" ) || root.GetComponentInChildren<PlayerController>( true ) is not null ) return;
		if ( root.GetComponentInChildren<MgsvBurning>( true ) is { } burning )
		{
			if ( burning.ends < seconds ) burning.ends = seconds;
			return;
		}
		// Already alight by s&box's own fire (the Sandbox's ignite): leave it be
		if ( root.GetComponentInChildren<FireDamage>( true ).IsValid() ) return;
		if ( ResourceLibrary.Get<PrefabFile>( IgnitePrefab ) is not { } prefab ) return;
		var fire = GameObject.Clone( prefab, new CloneConfig { Parent = root, Transform = global::Transform.Zero, StartEnabled = true } );
		if ( !fire.IsValid() ) return;
		// s&box's own burn hurts nobody in particular: the game's, below, is credited to the thrower
		foreach ( var own in fire.GetComponentsInChildren<FireDamage>( true ) ) own.Enabled = false;
		// Its flames over the body, not the first model the root holds (a gun, a helmet)
		var body = root.GetComponent<SkinnedModelRenderer>()?.GameObject ?? root.GetComponentInChildren<SkinnedModelRenderer>()?.GameObject ?? root;
		fire.RunEvent<ParticleModelEmitter>( x => x.Target = body );
		var burn = fire.AddComponent<MgsvBurning>();
		burn.Owner = owner;
		burn.Weapon = weapon;
		burn.ends = seconds;
		if ( root.Network.Active ) root.Network.Refresh( fire );
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		var root = GameObject.Parent;
		if ( !root.IsValid() || ends <= 0 || root.GetComponent<Sandbox.Npcs.BaseNpc>() is { Health: <= 0 } )
		{
			var parent = GameObject.Parent;
			GameObject.Destroy();
			if ( parent.IsValid() && parent.Network.Active ) parent.Network.Refresh( GameObject );
			return;
		}
		if ( nextTick > 0 ) return;
		nextTick = Tick;
		var info = new DamageInfo( GameDamage.Sandbox( BurnLife * TicksPerGameTick, GameDamageScale.Soldier ), Owner, Weapon )
		{
			Position = root.WorldPosition + Vector3.Up * 30f,
			Origin = root.WorldPosition,
		};
		info.Tags.Add( "fire" );
		info.Tags.Add( "burn" );
		root.GetComponent<Component.IDamageable>()?.OnDamage( info );
	}
}
