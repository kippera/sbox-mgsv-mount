using FoxEngine.Effects;

namespace FoxEngine.Npc;

/// <summary>
/// A Phantom Pain vehicle's life (stage 6), next to the <see cref="MgsvVehicleDrive"/> that drives it:
/// <list type="bullet">
/// <item>Damage as the game takes it: a hit's game damage (sandbox damage times mgsv_ai_damage_taken) times its impact
/// over the vehicle's resistance (at most all of it), bullets on armour once more over its armour factor. Impact: an
/// explosion 5500 (a tank shell's), a bullet 300, a bash 100. Life and resistance are the game's (its executable's, as the
/// Metal Gear Wiki records them; <see cref="Resource.VehiclePrefab"/>).</item>
/// <item>Below half its life its DamageSmoke rises, below a quarter its BrokenSmoke (the .parts' effects, at their points).</item>
/// <item>At none it blows up (a ground explosion, the game's ATK_VehicleBlast round it), whoever's in it is thrown out
/// and hurt by the blast, it stops driving and stays a burnt wreck, smoking.</item>
/// </list>
/// </summary>
public sealed class MgsvVehicle : Component, Component.IDamageable
{
	[Property, Group( "MGSV" )] public string DisplayName { get; set; }
	[Property, Group( "MGSV" ), Sync( SyncFlags.FromHost )] public float Health { get; set; } = 2300f;
	[Property, Group( "MGSV" )] public float MaxHealth { get; set; } = 2300f;
	/// <summary>Impact a hit needs to deal all of its damage.</summary>
	[Property, Group( "MGSV" )] public float Resistance { get; set; } = 510f;
	/// <summary>Bullets on armour deal this much less again (1: no armour; 1.75 the AFVs' and tanks' moderate armour).</summary>
	[Property, Group( "MGSV" )] public float ArmourFactor { get; set; } = 1f;

	/// <summary>The smoke below half life and below a quarter, and where (model space).</summary>
	[Property, Group( "MGSV Effects" )] public string DamageSmoke { get; set; }
	[Property, Group( "MGSV Effects" )] public Vector3 DamageSmokePoint { get; set; }
	[Property, Group( "MGSV Effects" )] public string BrokenSmoke { get; set; }
	[Property, Group( "MGSV Effects" )] public Vector3 BrokenSmokePoint { get; set; }

	[Sync( SyncFlags.FromHost )] public bool Wrecked { get; private set; }

	public const string Explosion = MgsvEffects.UavExplosion;

	/// <summary>The game's ATK_VehicleBlast (16000 lethal) round a wreck, metres.</summary>
	const float BlastGameDamage = 16000f, BlastMetres = 6f;

	FoxEffect damageSmoke, brokenSmoke;
	bool shownWrecked;

	protected override void OnStart()
	{
		MgsvEffects.Preload( new[] { DamageSmoke, BrokenSmoke, Explosion }.Where( n => n is not null ) );
		MgsvEffects.AllowBroadcast( new[] { Explosion } );
	}

	/// <summary>Blast damage a vehicle gun's round also dealt; the vehicles in it took <see cref="GameHit"/> instead.</summary>
	public const string VehicleRoundTag = "mgsv_vehicle_round";

	/// <summary>
	/// Host: a hit in the game's own numbers: its damage times its impact over the resistance (at most all of it),
	/// a bullet's again over the armour. Vehicle guns hit vehicles with their attack row's vehicle columns.
	/// </summary>
	public void GameHit( float damage, float impact, bool bullet, GameObject attacker )
	{
		if ( !Networking.IsHost || Wrecked || damage <= 0f ) return;
		float applied = damage * MathF.Min( impact / MathF.Max( Resistance, 1f ), 1f );
		if ( bullet ) applied /= MathF.Max( ArmourFactor, 1f );
		Health = MathF.Max( 0f, Health - applied );
		if ( Health <= 0f ) Wreck( attacker );
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || Wrecked || damage.Damage <= 0f || damage.Tags.Has( VehicleRoundTag ) ) return;
		bool explosion = damage.Tags.Has( "explosion" );
		float impact = explosion ? 5500f : damage.Tags.Has( "melee" ) ? 100f : 300f;
		float game = damage.Damage * MathF.Max( SoldierSettings.DamageTaken, 1f );
		float applied = game * MathF.Min( impact / MathF.Max( Resistance, 1f ), 1f );
		if ( !explosion ) applied /= MathF.Max( ArmourFactor, 1f );
		Health = MathF.Max( 0f, Health - applied );
		if ( Health <= 0f ) Wreck( damage.Attacker );
	}

	/// <summary>Host: blows it up.</summary>
	public void Wreck( GameObject attacker = null )
	{
		if ( Wrecked ) return;
		Wrecked = true;
		Health = 0f;
		var centre = WorldTransform.PointToWorld( GetComponent<Rigidbody>()?.MassCenter ?? Vector3.Up * 40f );
		MgsvEffects.Broadcast( Explosion, centre, Rotation.Identity );

		// Out with whoever's in it, then the blast
		foreach ( var chair in GetComponentsInChildren<BaseChair>( true ) )
		{
			if ( chair.GetOccupant() is { } player ) chair.AskToLeave( player );
			if ( chair.GetOccupant<Sandbox.Npcs.BaseNpc>() is { } npc ) npc.ExitSeat( null );
		}
		var blast = new GameObject( true, "mgsv_vehicle_blast" );
		blast.WorldPosition = centre;
		var radius = blast.AddComponent<RadiusDamage>();
		radius.Radius = BlastMetres * SoldierSettings.Metre;
		radius.DamageAmount = GameDamage.Sandbox( BlastGameDamage, GameDamageScale.Soldier );
		radius.Occlusion = false;
		radius.DamageTags?.Add( "explosion" );
		radius.Attacker = attacker;
		radius.Ignore = GameObject;
		radius.Apply();
		blast.Destroy();
		if ( GetComponent<Rigidbody>() is { } body ) body.ApplyImpulse( Vector3.Up * body.Mass * 150f );
	}

	protected override void OnUpdate()
	{
		// Smoke by life, on every machine (life is synced)
		float share = MaxHealth > 0f ? Health / MaxHealth : 1f;
		Smoke( ref damageSmoke, DamageSmoke, DamageSmokePoint, share < 0.5f );
		Smoke( ref brokenSmoke, BrokenSmoke, BrokenSmokePoint, share < 0.25f );
		if ( Wrecked && !shownWrecked )
		{
			shownWrecked = true;
			foreach ( var renderer in GetComponentsInChildren<ModelRenderer>() ) renderer.Tint = new Color( 0.22f, 0.2f, 0.19f );
		}
	}

	void Smoke( ref FoxEffect effect, string name, Vector3 point, bool on )
	{
		if ( name is null ) return;
		if ( on && !effect.IsValid() ) effect = MgsvEffects.Play( name, WorldTransform.PointToWorld( point ), WorldRotation, looping: true, parent: GameObject );
		else if ( !on && effect.IsValid() ) { effect.GameObject.Destroy(); effect = null; }
	}
}
