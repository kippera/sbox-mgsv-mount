using FoxEngine.Effects;

namespace FoxEngine.Npc;

/// <summary>
/// A Phantom Pain vehicle's life (stage 6), next to the <see cref="MgsvVehicleDrive"/> that drives it:
/// <list type="bullet">
/// <item>Damage as the game takes it: a hit's game damage (sandbox damage times mgsv_ai_damage_taken) times its impact
/// over the vehicle's resistance (at most all of it), bullets on armour once more over its armour factor. Impact: an
/// explosion 5500 (a tank shell's), a bullet 300, a bash 100. Life and resistance are the game's (its executable's, as the
/// Metal Gear Wiki records them; <see cref="Resource.VehiclePrefab"/>).</item>
/// <item>Below half its life its DamageSmoke rises, below a quarter its BrokenSmoke (the .parts' effects, at their points):
/// it's on fire, and blows up <see cref="BurnSeconds"/> later unless something finishes it first, as the game's do.</item>
/// <item>At none it blows up (a ground explosion, the game's ATK_VehicleBlast round it), whoever's in it is thrown out
/// and hurt by the blast, it stops driving and stays a burnt wreck, smoking.</item>
/// <item>Its crew, only the NPCs page's entry's (<see cref="Crewed"/>): a soldier of its army (the east's Soviets, the
/// west's PF) at an armed vehicle's guns, who fights from there (<see cref="MgsvVehicleDrive.GunnerSeat"/>), and one at
/// the wheel, who patrols round where it was put and drives at whom he's spotted. The entities page's comes empty unless mgsv_vehicle_crew says otherwise
/// (1 the gunner, 2 the driver too). Hit, they're alert. A player who takes the wheel throws out any crew hostile to them.</item>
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

	[ConVar( "mgsv_vehicle_burn_seconds", Help = "MGSV vehicles on fire (below a quarter of their life) blow up this many seconds later; 0 never" )]
	public static float BurnSeconds { get; set; } = 6f;

	[ConVar( "mgsv_vehicle_crew", Help = "MGSV vehicles from the entities page come crewed: 0 empty (those on the NPCs page always have their crew), 1 a soldier at an armed vehicle's guns, 2 a driver in every vehicle too" )]
	public static int CrewSetting { get; set; } = 0;

	/// <summary>The soldiers that crew it: their bodies' prefix ("svs0" Soviet, "pfs0" PF).</summary>
	[Property, Group( "MGSV" )] public string CrewKind { get; set; }
	/// <summary>The game's sight set its crew sees by (Soldier2ParameterTables: vehicle, armoredVehicle, walkerGear).</summary>
	[Property, Group( "MGSV" )] public string CrewSight { get; set; }
	/// <summary>How its driver sits (<see cref="Formats.MotionRoles.Seated"/>); the others as a passenger.</summary>
	[Property, Group( "MGSV" )] public string DriverPose { get; set; }
	/// <summary>Its soldiers aren't seen in it: closed in (a tank, an APC), or its body has its crew modelled (the Krokodil).</summary>
	[Property, Group( "MGSV" )] public bool HidesCrew { get; set; }

	/// <summary>Its seats that have a way of sitting of their own (<see cref="SeatPoses"/>, one for one): the 4WD's rear seats, the truck's passenger's, the Blackfoot's cabin.</summary>
	[Property, Group( "MGSV" )] public List<BaseChair> PosedSeats { get; set; } = new();
	/// <summary>How one sits in each of <see cref="PosedSeats"/> (<see cref="Formats.MotionRoles.Seated"/>).</summary>
	[Property, Group( "MGSV" )] public List<string> SeatPoses { get; set; } = new();

	/// <summary>How one sits in this chair (<see cref="Formats.MotionRoles"/>' Sit* names), or null for a passenger's way.</summary>
	public string PoseOf( BaseChair chair )
	{
		if ( !chair.IsValid() ) return null;
		int index = PosedSeats?.IndexOf( chair ) ?? -1;
		if ( index >= 0 && index < ( SeatPoses?.Count ?? 0 ) ) return SeatPoses[index];
		return GetComponent<MgsvVehicleDrive>()?.Seat == chair ? DriverPose : null;
	}

	/// <summary>
	/// For player addons: how the player sits in <paramref name="chair"/>, the player graph's "seat" (player.ag:
	/// sit_drive, sit_ride, sit_rear_l, sit_rear_r, sit_truck, sit_truck_ride, sit_gun, sit_heli, sit_walker,
	/// sit_horse), the 4WD passenger's for a seat with no way of its own; null when it isn't one of the game's vehicles,
	/// or nobody is seen in it (<see cref="RiderHidden"/>).
	/// </summary>
	public static string PlayerSeat( BaseChair chair )
	{
		if ( !chair.IsValid() || chair.GetComponentInParent<MgsvVehicle>() is not { } vehicle || vehicle.HidesCrew ) return null;
		return vehicle.PoseOf( chair ) ?? Formats.MotionRoles.SitRide;
	}

	/// <summary>The gun of what stands still and <paramref name="chair"/> is the seat of (a mounted machine gun, a mortar); null for any other seat.</summary>
	internal static MgsvVehicleGun Manned( BaseChair chair ) => chair.IsValid() && chair.GetComponentInParent<MgsvVehicleDrive>() is { Fixed: true } drive ? drive.GetComponent<MgsvVehicleGun>() : null;

	/// <summary>For player addons: whether whoever sits in <paramref name="chair"/> is out of sight (a tank, an APC, the Krokodil, the Battle Gear): hide the player's body.</summary>
	public static bool RiderHidden( BaseChair chair ) => chair.IsValid() && chair.GetComponentInParent<MgsvVehicle>() is { HidesCrew: true };

	/// <summary>
	/// For player addons: the pace of the machine under <paramref name="chair"/>, the player graph's "seat_gait"
	/// (<see cref="Formats.PlayerRoles.SeatGaits"/>): a Walker Gear's idle, walk, run, roll_idle, roll or roll_fast, D-Horse's
	/// idle, walk, trot, canter or gallop (its turns, jumps and the rest as the nearest), anything else idle.
	/// </summary>
	public static string SeatGait( BaseChair chair )
	{
		if ( !chair.IsValid() ) return "idle";
		if ( chair.GetComponentInParent<MgsvWalker>() is { } walker )
			return walker.Gait switch
			{
				Formats.WalkerRoles.RollIdle => "roll_idle",
				Formats.WalkerRoles.Roll => "roll",
				Formats.WalkerRoles.RollFast => "roll_fast",
				{ } g when g.StartsWith( "run", StringComparison.Ordinal ) => "run",
				{ } g when g.StartsWith( "walk", StringComparison.Ordinal ) => "walk",
				_ => "idle",
			};
		if ( chair.GetComponentInParent<MgsvHorse>() is { } horse )
			return horse.Gait switch
			{
				Formats.HorseRoles.Walk or Formats.HorseRoles.WalkBack or Formats.HorseRoles.TurnLeft or Formats.HorseRoles.TurnRight => "walk",
				Formats.HorseRoles.Trot or Formats.HorseRoles.TrotLeft or Formats.HorseRoles.TrotRight => "trot",
				Formats.HorseRoles.Canter or Formats.HorseRoles.CanterLeft or Formats.HorseRoles.CanterRight => "canter",
				Formats.HorseRoles.Gallop or Formats.HorseRoles.GallopLeft or Formats.HorseRoles.GallopRight or Formats.HorseRoles.Jump => "gallop",
				_ => "idle",
			};
		if ( Manned( chair ) is { Working: true } ) return "fire";
		return "idle";
	}

	/// <summary>
	/// An NPC (the NPCs page's entry): it always comes with its whole crew, whatever <see cref="CrewSetting"/> says, and
	/// taken away whole, those still aboard go with it.
	/// </summary>
	[Property, Group( "MGSV" )] public bool Crewed { get; set; }

	/// <summary>Which of a level's vehicles it is (<see cref="MgsvMapVehicles"/>); -1 for any other. A level's come empty.</summary>
	[Property, Group( "MGSV" )] public int MapPlace { get; set; } = -1;

	/// <summary>The effect it blows up in.</summary>
	[Property, Group( "MGSV Effects" )] public string Explosion { get; set; } = MgsvEffects.UavExplosion;

	/// <summary>Wrecked, it blows up and burns out (a machine); off, it just goes down (D-Horse).</summary>
	[Property, Group( "MGSV" )] public bool Explodes { get; set; } = true;

	/// <summary>The game's ATK_VehicleBlast (16000 lethal) round a wreck, metres.</summary>
	const float BlastGameDamage = 16000f, BlastMetres = 6f;

	FoxEffect damageSmoke, brokenSmoke;
	bool shownWrecked;
	/// <summary>Host: who last hurt it (a burn-out's blast is theirs), and how long it's been on fire.</summary>
	GameObject lastAttacker;
	TimeSince sinceAlight;
	bool alight;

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
		if ( attacker.IsValid() ) lastAttacker = attacker;
		Alarm( attacker );
		if ( Health <= 0f ) Wreck( attacker );
	}

	/// <summary>Host: hit from outside, its crew are alert, and on whoever did it.</summary>
	void Alarm( GameObject attacker )
	{
		if ( !attacker.IsValid() || attacker.Root == GameObject.Root ) return;
		foreach ( var soldier in GetComponentsInChildren<MgsvSoldier>() ) soldier.Attacked( attacker, attacker.WorldPosition );
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || Wrecked || damage.Damage <= 0f || damage.Tags.Has( VehicleRoundTag ) ) return;
		bool explosion = damage.Tags.Has( "explosion" );
		float impact = explosion ? 5500f : damage.Tags.Has( "melee" ) ? 100f : 300f;
		float game = damage.Damage * MathF.Max( SoldierSettings.DamageTaken, 1f );
		if ( !damage.Tags.Has( "melee" ) ) GetComponent<MgsvVehicleDrive>()?.ShotAt( damage.Position, game, impact, blast: explosion );
		float applied = game * MathF.Min( impact / MathF.Max( Resistance, 1f ), 1f );
		if ( !explosion ) applied /= MathF.Max( ArmourFactor, 1f );
		Health = MathF.Max( 0f, Health - applied );
		if ( damage.Attacker.IsValid() ) lastAttacker = damage.Attacker;
		Alarm( damage.Attacker );
		if ( Health <= 0f ) Wreck( damage.Attacker );
	}

	/// <summary>Host: blows it up.</summary>
	public void Wreck( GameObject attacker = null )
	{
		if ( Wrecked ) return;
		Wrecked = true;
		Health = 0f;
		var centre = WorldTransform.PointToWorld( GetComponent<Rigidbody>()?.MassCenter ?? Vector3.Up * 40f );
		if ( Explodes ) MgsvEffects.Broadcast( Explosion, centre, Rotation.Identity );

		// Out with whoever's in it, then the blast
		foreach ( var chair in GetComponentsInChildren<BaseChair>( true ) )
		{
			if ( chair.GetOccupant() is { } player ) chair.AskToLeave( player );
			if ( chair.GetOccupant<Sandbox.Npcs.BaseNpc>() is { } npc ) npc.ExitSeat( null );
		}
		if ( !Explodes ) return;
		var blast = new GameObject( true, "mgsv_vehicle_blast" );
		blast.WorldPosition = centre;
		// Added disabled: enabled, it would blast at once with its defaults (13 m, 100 damage) before these are set
		var radius = blast.AddComponent<RadiusDamage>( false );
		radius.DamageOnEnabled = false;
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

	// The crew: soldiers spawned with it, seated once they're in the world

	bool boarded;
	TimeSince sinceSpawned;
	/// <summary>Host: the soldiers sitting in it that it brought.</summary>
	readonly List<MgsvSoldier> aboard = new();
	readonly List<(MgsvSoldier Soldier, BaseChair Seat)> boarding = new();

	/// <summary>Host, before it is in the world: how many more ride along (<see cref="SoldierReinforcements"/>), and whose side its crew is on (null: their own).</summary>
	internal int Carries { get; set; }
	internal string CrewSide { get; set; }

	void Crew()
	{
		if ( MapPlace >= 0 ) boarded = true;
		if ( !boarded && sinceSpawned > 0.5f )
		{
			boarded = true;
			int crew = Crewed ? 2 : CrewSetting;
			var drive = GetComponent<MgsvVehicleDrive>();
			if ( crew >= 1 && drive?.GunnerSeat is { } gunnerSeat && Components.GetAll<MgsvVehicleGun>().Any() ) Board( gunnerSeat );
			// A walker's pilot is its gunner: one seat, one soldier
			if ( crew >= 2 && drive?.Seat is { } driverSeat && driverSeat != drive.GunnerSeat ) Board( driverSeat );
			foreach ( var seat in GetComponentsInChildren<BaseChair>( true ).Where( c => c != drive?.Seat && ( c != drive?.GunnerSeat || !drive.Armed ) ).Take( Carries ).ToList() ) Board( seat );
		}
		for ( int i = boarding.Count - 1; i >= 0; i-- )
		{
			var (soldier, seat) = boarding[i];
			if ( !soldier.IsValid() || !seat.IsValid() || soldier.IsSeated || Wrecked )
			{
				if ( soldier.IsValid() && soldier.IsSeated ) aboard.Add( soldier );
				boarding.RemoveAt( i );
				continue;
			}
			if ( !seat.IsOccupied ) soldier.EnterSeat( seat );
		}
		aboard.RemoveAll( s => !s.IsValid() || !s.IsSeated );
		// The wheel taken: hostile crew out
		if ( GetComponent<MgsvVehicleDrive>()?.Seat?.GetOccupant() is { } player )
			foreach ( var chair in GetComponentsInChildren<BaseChair>( true ) )
				if ( chair.GetOccupant<Sandbox.Npcs.BaseNpc>() is { } npc && npc.GetDisposition( player.GameObject ) == Sandbox.Npcs.Disposition.Hostile ) npc.ExitSeat( null );
	}

	/// <summary>An NPC taken away (undone, cleaned up): the engine lets its crew out first, so they're removed after it.</summary>
	protected override void OnDestroy()
	{
		if ( !Crewed || Wrecked || !Networking.IsHost ) return;
		foreach ( var soldier in aboard ) if ( soldier.IsValid() ) soldier.GameObject.Destroy();
		foreach ( var (soldier, _) in boarding ) if ( soldier.IsValid() ) soldier.GameObject.Destroy();
	}

	/// <summary>
	/// Which way one of its crew looks: the gunner along his gun while he's on someone; a helicopter's crew level with the
	/// horizon and somewhat down, at the ground they hunt over; otherwise ahead.
	/// </summary>
	internal Rotation Gaze( MgsvSoldier soldier )
	{
		var drive = GetComponent<MgsvVehicleDrive>();
		if ( drive.IsValid() && drive.CrewAiming && drive.GunnerSeat.IsValid() && drive.GunnerSeat.GetOccupant<MgsvSoldier>() == soldier )
			return Rotation.LookAt( drive.AimPoint - soldier.EyePosition );
		return GetComponent<MgsvHeliFlight>().IsValid() ? Rotation.From( 20f, WorldRotation.Yaw(), 0f ) : soldier.WorldRotation;
	}

	/// <summary>Host: a soldier of its army spawned by the seat, to sit in it.</summary>
	void Board( BaseChair seat )
	{
		var at = ( seat.SeatPosition ?? seat.GameObject ).WorldTransform;
		if ( SpawnSoldier( CrewKind, new global::Transform( at.Position, at.Rotation ) ) is not { } soldier ) return;
		if ( CrewSide is not null ) soldier.Faction = CrewSide;
		boarding.Add( (soldier, seat) );
	}

	/// <summary>Host: a soldier whose body is of <paramref name="kind"/> ("svs0", "pfs0"); null, and a word in the log, when there is none.</summary>
	internal static MgsvSoldier SpawnSoldier( string kind, global::Transform at )
	{
		if ( Effects.MgsvEffects.Mount is not { } mount || string.IsNullOrEmpty( kind ) ) return null;
		List<string> choices;
		lock ( mount.SoldierPrefabs )
			choices = mount.SoldierPrefabs.Where( p => System.IO.Path.GetFileName( p.Id ).StartsWith( kind + "_", StringComparison.OrdinalIgnoreCase )
				&& !p.Id.Contains( "_dds", StringComparison.OrdinalIgnoreCase ) && !p.Id.Contains( "_unq", StringComparison.OrdinalIgnoreCase ) ).Select( p => p.Prefab ).ToList();
		if ( choices.Count == 0 ) { Log.Warning( $"MGSV: no soldiers {kind} to crew a vehicle" ); return null; }
		GameObject go;
		// Loaded first: cloning by path only finds a prefab somebody has spawned before, and says nothing
		try { go = PrefabFile.Load( choices[Game.Random.Int( 0, choices.Count - 1 )] ) is { } prefab ? GameObject.Clone( prefab, at, null, true, null ) : null; }
		catch ( Exception e ) { Log.Warning( $"MGSV: a vehicle's crew didn't spawn: {e.Message}" ); return null; }
		if ( go is null ) { Log.Warning( "MGSV: a vehicle's crew's prefab didn't load" ); return null; }
		go.NetworkSpawn();
		if ( go.GetComponent<MgsvSoldier>() is { } soldier ) return soldier;
		go.Destroy();
		return null;
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost )
		{
			Crew();
			Burn();
		}
		// Smoke by life, on every machine (life is synced)
		float share = MaxHealth > 0f ? Health / MaxHealth : 1f;
		Smoke( ref damageSmoke, DamageSmoke, DamageSmokePoint, share < 0.5f );
		Smoke( ref brokenSmoke, BrokenSmoke, BrokenSmokePoint, share < 0.25f );
		if ( Wrecked && !shownWrecked && Explodes )
		{
			shownWrecked = true;
			// Hidden ones too (a walker's stowed weapon), so they're burnt when shown
			foreach ( var renderer in GetComponentsInChildren<ModelRenderer>( true ) ) renderer.Tint = new Color( 0.22f, 0.2f, 0.19f );
		}
	}

	/// <summary>Host: on fire (below a quarter), it blows up after <see cref="BurnSeconds"/>.</summary>
	void Burn()
	{
		bool burning = Explodes && !Wrecked && MaxHealth > 0f && Health < MaxHealth * 0.25f && BurnSeconds > 0f;
		if ( burning && !alight ) sinceAlight = 0;
		alight = burning;
		if ( burning && sinceAlight > BurnSeconds ) Wreck( lastAttacker );
	}

	void Smoke( ref FoxEffect effect, string name, Vector3 point, bool on )
	{
		if ( name is null ) return;
		if ( on && !effect.IsValid() ) effect = MgsvEffects.Play( name, WorldTransform.PointToWorld( point ), WorldRotation, looping: true, parent: GameObject );
		else if ( !on && effect.IsValid() ) { effect.GameObject.Destroy(); effect = null; }
	}
}
