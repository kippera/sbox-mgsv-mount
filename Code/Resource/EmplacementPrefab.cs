using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;

namespace FoxEngine.Resource;

/// <summary>
/// What stands about a base and is manned, on the Entities page, used like a vehicle's gun
/// (<see cref="MgsvVehicleDrive.Fixed"/>):
/// <list type="bullet">
/// <item>The M276 AA G-GUN of the bases and Camp Omega, sat at. Its seat, sight, muzzle and barrels are its model's own
/// points and bones, its bullet and attack rows (BL_Nad0, ATK_Nad0), its life and how far it tilts the game's
/// (TppAttackEmplacementLocatorParameter); how fast it turns and fires isn't in the files.</item>
/// <item>The machine guns on tripods, the Soviets' and the West's, stood at: the gun hangs on its tripod's own point, tilts
/// as far as the game lets it (TppPermanentGimmickMachineGunParameter: 45 up, 25 down, all the way round) and hits as the
/// same gun on a tank's cupola does.</item>
/// <item>The mortar, loaded from beside it: it lobs the game's round (BL_Mortar, ATK_Mortar, BLA_Mortar) onto the point
/// aimed at (<see cref="MgsvVehicleGun.Lobbed"/>).</item>
/// </list>
/// What is solid of each turns with it, every part that turns as one a collider of its own.
/// </summary>
internal sealed class EmplacementPrefab( string ident, string id, WeaponTables tables ) : ResourceLoader<FoxMount>
{
	const float M = SoldierSettings.Metre;

	static readonly string[] Kinds = { MapPlacements.AntiAirGun, MapPlacements.Mortar, MapPlacements.GunEast, MapPlacements.GunWest };

	string Title => id switch
	{
		MapPlacements.AntiAirGun => "M276 AA G-GUN",
		MapPlacements.Mortar => "Mortar",
		MapPlacements.GunEast => "Mounted Machine Gun (Soviet)",
		_ => "Mounted Machine Gun (Western)",
	};

	public static string PathOf( string id ) => $"entities/emplacements/{id}";

	/// <summary>Registers their models and entities; returns how many there are (those whose model this game has).</summary>
	internal static int Register( FoxMount mount, MountContext context, HashSet<string> taken )
	{
		int made = 0;
		foreach ( var id in Kinds ) if ( Register( mount, context, taken, id ) ) made++;
		return made;
	}

	static void AddModel( MountContext context, HashSet<string> taken, VehicleDef def )
	{
		string path = VehicleLoader.ResourcePathOf( def );
		if ( taken.Add( path + ".vmdl" ) ) context.Add( ResourceType.Model, path, new VehicleLoader( def ) { Flags = ResourceFlags.DeveloperOnly } );
	}

	static bool Register( FoxMount mount, MountContext context, HashSet<string> taken, string id )
	{
		var def = VehicleCatalog.Emplacement( id );
		string prefab = PathOf( def.Id );
		if ( !mount.Packages.TryGet( def.ModelFile, out _ ) || !taken.Add( prefab + ".prefab" ) ) return false;
		AddModel( context, taken, def );
		if ( VehicleCatalog.EmplacementGun( id ) is { } gun ) AddModel( context, taken, gun );
		foreach ( var (part, _) in VehicleCatalog.EmplacementParts( id ) )
		{
			var piece = VehicleCatalog.Emplacement( id, part );
			AddModel( context, taken, piece );
			VehicleCollisionLoader.Register( mount, context, taken, VehicleLoader.ResourcePathOf( piece ) );
		}
		WeaponTables tables;
		lock ( WeaponModels.TablesByMount ) WeaponModels.TablesByMount.TryGetValue( mount.Ident, out tables );
		var loader = new EmplacementPrefab( mount.Ident, id, tables );
		loader.Tags.Add( "item" );
		context.Add( ResourceType.PrefabFile, prefab, loader );
		mount.prefabIcons.Add( ($"mount://{mount.Ident}/{prefab}.prefab", $"mount://{mount.Ident}/{VehicleLoader.ResourcePathOf( def )}.vmdl") );
		return true;
	}

	string ModelPath( string part = null ) => PathOf( VehicleCatalog.Emplacement( id, part ) );
	string PathOf( VehicleDef def ) => $"mount://{ident}/{VehicleLoader.ResourcePathOf( def )}.vmdl";

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", Title )
			.WithMetadata( "Group", "Vehicles" ).WithMetadata( "Category", "Vehicles" ).WithMetadata( "PreviewModel", ModelPath() );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, Title ) { NetworkMode = NetworkMode.Object };
			var model = Model.Load( ModelPath() );
			if ( model is null || model.IsError || VehicleLoader.RigOf( model ) is not { } rig ) Log.Warning( $"{Host.LogName}: the {Title}'s model didn't load; it spawns nothing" );
			else if ( id == MapPlacements.AntiAirGun ) Gun( go, model, rig );
			else Stood( go, model, rig );
		}
		return builder.Create();
	}

	/// <summary>Its model and the pose that turns its bones, on a body of this mass.</summary>
	static MgsvVehiclePose Body( GameObject go, Model model, float mass )
	{
		var pose = Shown( go, model );
		var body = go.AddComponent<Rigidbody>();
		body.MassOverride = mass;
		body.OverrideMassCenter = true;
		body.MassCenterOverride = Vector3.Up * 16f;
		return pose;
	}

	static MgsvVehiclePose Shown( GameObject go, Model model )
	{
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.BodyGroups = model.Parts.DefaultMask;
		renderer.CreateBoneObjects = false;
		renderer.UseAnimGraph = false;
		return go.AddComponent<MgsvVehiclePose>();
	}

	static GameObject Exit( GameObject on, string name, Vector3 at )
	{
		var exit = new GameObject( on, true, name );
		exit.LocalPosition = at;
		return exit;
	}

	/// <summary>What is solid, each part turning with its bone; looking at any of them finds the seat.</summary>
	void Solid( GameObject go, MgsvVehiclePose pose, VehicleLoader.Rig rig, BaseChair chair )
	{
		foreach ( var (part, bone) in VehicleCatalog.EmplacementParts( id ) )
		{
			var shape = Model.Load( VehicleCollisionLoader.ResourcePathOf( ModelPath( part )[..^5] ) + ".vmdl" );
			if ( shape is null || shape.IsError || !( shape.Physics?.Parts?.Count > 0 ) ) continue;
			var holder = bone is null ? go : new GameObject( go, true, part );
			holder.AddComponent<ModelCollider>().Model = shape;
			holder.AddComponent<MgsvVehicleSeats>().Seats = new List<BaseChair> { chair };
			if ( bone is null || !rig.Bones.TryGetValue( bone, out var at ) ) continue;
			pose.Riders.Add( holder );
			pose.RiderBones.Add( bone );
			pose.RiderPlaces.Add( new global::Transform( -at ) );
		}
	}

	// Where a soldier stands at each, measured from his clips against the models (inches): his hands on the machine gun's
	// grips, 12.6 behind the tripod's middle; at the mortar on its left, over the muzzle as he lets the round go
	const float BehindGun = -41.5f;
	static readonly Vector3 BesideMortar = new( -2.5f, 13.5f, 0f );

	/// <summary>A machine gun on its tripod, or a mortar: whoever mans it stands, and is carried round with it as it turns.</summary>
	void Stood( GameObject go, Model model, VehicleLoader.Rig rig )
	{
		bool mortar = id == MapPlacements.Mortar;
		// As heavy as keeps it where it's put
		var pose = Body( go, model, 800f );
		string turns = mortar ? "SKL_000_ROOT" : VehicleCatalog.MountTurret;
		if ( !rig.Bones.TryGetValue( turns, out var axis ) )
		{
			Log.Warning( $"{Host.LogName}: the {Title}'s model has no {turns}" );
			return;
		}

		var stand = new GameObject( go, true, "gunner stand" );
		var chair = stand.AddComponent<BaseChair>();
		chair.AllowWeapons = false;
		var place = mortar ? BesideMortar : new Vector3( BehindGun, 0f, 0f );
		pose.Riders.Add( stand );
		pose.RiderBones.Add( turns );
		pose.RiderPlaces.Add( new global::Transform( place - axis ) );
		stand.LocalPosition = place;
		var eye = new GameObject( stand, true, "eye" );
		eye.LocalPosition = Vector3.Up * ( mortar ? 52f : 62f );
		chair.SeatPosition = stand;
		chair.EyePosition = eye;
		chair.SitPose = BaseChair.AnimatorSitPose.Standing;
		chair.TooltipTitle = mortar ? "Use the mortar" : "Man the gun";
		chair.TooltipIcon = "my_location";
		chair.YawRange = new Vector2( -180f, 180f );
		// Where he stands, first; else beside it
		chair.ExitPoints = new[] { Exit( stand, "exit here", new Vector3( -6f, mortar ? 6f : 0f, 6f ) ), Exit( go, "exit left", new Vector3( -0.5f * M, 1.3f * M, 8f ) ), Exit( go, "exit right", new Vector3( -0.5f * M, -1.3f * M, 8f ) ) };
		Solid( go, pose, rig, chair );

		var drive = go.AddComponent<MgsvVehicleDrive>();
		drive.Fixed = true;
		drive.Seat = drive.GunnerSeat = chair;
		drive.CameraDistance = ( mortar ? 4f : 3.2f ) * M;
		drive.CameraHeight = 2.2f * M;

		if ( mortar ) Mortar( go, pose, rig );
		else MachineGun( go, pose, rig, axis );

		var life = go.AddComponent<MgsvVehicle>();
		life.DisplayName = Title;
		life.MaxHealth = life.Health = 900f;
		life.Resistance = 1f;
		life.DriverPose = mortar ? MotionRoles.ManMortar : MotionRoles.ManGun;
		life.Explosion = "fx_tpp_expmchnad01_m1";
		life.DamageSmoke = "fx_tpp_smkmchbrk01_m1LG";
		life.BrokenSmoke = "fx_tpp_smkmchbrk03_s5";
		life.DamageSmokePoint = life.BrokenSmokePoint = Vector3.Up * 0.6f * M;
	}

	void MachineGun( GameObject go, MgsvVehiclePose pose, VehicleLoader.Rig rig, Vector3 axis )
	{
		string attackId = id == MapPlacements.GunEast ? "ATK_Tankgun_12_7mmHeavyMachineGun_East" : "ATK_Tankgun_12_7mmHeavyMachineGun_West";
		var model = Model.Load( PathOf( VehicleCatalog.EmplacementGun( id ) ) );
		if ( model is null || model.IsError || VehicleLoader.RigOf( model ) is not { } its || !rig.Points.TryGetValue( "CNP_awp_a", out var hangs )
			|| tables?.Row( "bullet", "BL_Turret" ) is not { } bullet || !tables.Damage.TryGetValue( attackId, out var attack ) )
		{
			Log.Warning( $"{Host.LogName}: the {Title}'s gun or its numbers are missing; it doesn't fire" );
			return;
		}
		var hung = new GameObject( go, true, "gun" );
		// (its model stands on its lowest point: back to where it was made)
		var hang = hangs.Position - Vector3.Up * its.GroundOffset;
		hung.LocalPosition = hang;
		var gun = go.AddComponent<MgsvVehicleGun>();
		gun.Title = Title;
		gun.Slot = 0;
		gun.Pose = pose;
		gun.TurretBone = VehicleCatalog.MountTurret;
		gun.Mounted = hung;
		gun.MountedPose = Shown( hung, model );
		gun.MountOffset = hang - axis;
		if ( its.Bones.TryGetValue( VehicleCatalog.MountGun, out var pin ) ) gun.MountPivot = pin;
		gun.MuzzlePoint = "CNP_MUZZLE_FLASH";
		gun.SightPoint = "CNP_REAR_SIGHT";
		gun.MuzzleLength = 50f;
		gun.Shell = false;
		gun.RoundSpeed = WalkerPrefab.Number( bullet, 1 ) * M;
		gun.RoundGravity = WalkerPrefab.Number( bullet, 3 ) * M;
		WalkerPrefab.Attack( gun, attack );
		gun.MaxRange = 400f * M;
		gun.MinElevation = -25f;
		gun.MaxElevation = 45f;
		gun.TurnSpeed = 220f;
		gun.Interval = 0.125f;
		gun.Spread = 0.6f;
		gun.MuzzleFlash = "fx_tpp_mzfM2_s0FG";
		gun.ShotSound = "ar00";
		gun.Crosshair = "UI_rtcl_mcn";
	}

	void Mortar( GameObject go, MgsvVehiclePose pose, VehicleLoader.Rig rig )
	{
		if ( tables?.Row( "bullet", "BL_Mortar" ) is not { } bullet || !tables.Damage.TryGetValue( "ATK_Mortar", out var attack ) )
		{
			Log.Warning( $"{Host.LogName}: the {Title} has no numbers in the game's tables; it doesn't fire" );
			return;
		}
		var gun = go.AddComponent<MgsvVehicleGun>();
		gun.Title = Title;
		gun.Slot = 0;
		gun.Pose = pose;
		gun.TurretBone = "SKL_000_ROOT";
		gun.BarrelBone = VehicleCatalog.MortarTube;
		gun.RestElevation = 90f;
		gun.LegBone = VehicleCatalog.MortarLegs;
		// From the legs' hinge to the points of their feet, 4.3 in up as the model is made
		if ( rig.Bones.TryGetValue( VehicleCatalog.MortarLegs, out var hinge ) ) gun.LegLength = hinge.z - 4.3f;
		gun.MuzzlePoint = "CNP_MUZZLE_FLASH";
		gun.MuzzleLength = 45f;
		gun.Lobbed = true;
		gun.Shell = true;
		gun.RoundSpeed = WalkerPrefab.Number( bullet, 1 ) * M;
		gun.RoundGravity = WalkerPrefab.Number( bullet, 3 ) * M;
		WalkerPrefab.Attack( gun, attack );
		gun.BlastRadius = WalkerPrefab.Text( bullet, 10 ) is { } blastId && tables.Blasts.TryGetValue( blastId, out var blast ) ? WalkerPrefab.Number( blast, 2 ) * M : 10f * M;
		gun.MinRange = 20f * M;
		gun.MaxRange = 400f * M;
		// The steepnesses at which the clips' hands are at the muzzle (Snake's at 52, a soldier's at 60) and its feet reach the ground
		gun.MinElevation = 50f;
		gun.MaxElevation = 62f;
		gun.TurnSpeed = 60f;
		// Till the round's at the muzzle in the clip, and the rest of it
		gun.LoadSeconds = PlayerRoles.MortarDrop / 60f;
		gun.Interval = ( PlayerRoles.MortarFrames - PlayerRoles.MortarDrop ) / 60f;
		gun.CrewLoadSeconds = MotionRoles.MortarDrop / 60f;
		gun.CrewInterval = ( MotionRoles.MortarFrames - MotionRoles.MortarDrop ) / 60f;
		gun.RoundModel = $"mount://{ident}/{PropCatalog.ResourcePath( "/Assets/tpp/weapon/hew/Scenes/hw00_ammo0_def.fmdl" )}.vmdl";
		gun.Spread = 0.5f;
		gun.MuzzleFlash = "fx_tpp_mzfmot00_s1MG";
		gun.TrailEffect = null;
		gun.BlastEffect = Effects.MgsvEffects.RocketBlast;
		gun.FallEvent = "sfx_c_shell_passing_01";
		gun.ShotSound = "gl00";
		gun.Crosshair = "UI_rtcl_gndr";
	}

	void Gun( GameObject go, Model model, VehicleLoader.Rig rig )
	{
		var pose = Body( go, model, 1500f );

		// Its seat rides the cradle, tilting with the gun
		var sit = new GameObject( go, true, "gunner sit" );
		var chair = sit.AddComponent<BaseChair>();
		chair.AllowWeapons = false;
		if ( rig.PointBones.TryGetValue( "CNP_ppos_a", out var on ) )
		{
			pose.Riders.Add( sit );
			pose.RiderBones.Add( on.Bone );
			pose.RiderPlaces.Add( new global::Transform( on.Offset - Vector3.Up * 4f ) );
			sit.LocalPosition = rig.Bones[on.Bone] + on.Offset - Vector3.Up * 4f;
		}
		var eye = new GameObject( sit, true, "eye" );
		eye.LocalPosition = Vector3.Up * 30f;
		chair.SeatPosition = sit;
		chair.EyePosition = eye;
		chair.SitPose = BaseChair.AnimatorSitPose.Chair;
		chair.TooltipTitle = "Man the gun";
		chair.TooltipIcon = "my_location";
		chair.YawRange = new Vector2( -180f, 180f );
		// Behind it first; its three feet reach out to 65 in
		chair.ExitPoints = new[] { Exit( go, "exit back", new Vector3( -1.7f * M, 0f, 8f ) ), Exit( go, "exit left", new Vector3( 0f, 1.9f * M, 8f ) ), Exit( go, "exit right", new Vector3( 0f, -1.9f * M, 8f ) ) };

		Solid( go, pose, rig, chair );

		var drive = go.AddComponent<MgsvVehicleDrive>();
		drive.Fixed = true;
		drive.Seat = drive.GunnerSeat = chair;
		drive.CameraDistance = 4.5f * M;
		drive.CameraHeight = 2.6f * M;

		if ( tables?.Row( "bullet", "BL_Nad0" ) is { } bullet && tables.Damage.TryGetValue( "ATK_Nad0", out var attack ) )
		{
			var gun = go.AddComponent<MgsvVehicleGun>();
			gun.Title = Title;
			gun.Slot = 0;
			gun.Pose = pose;
			gun.TurretBone = VehicleCatalog.GunTurret;
			gun.BarrelBone = VehicleCatalog.GunCradle;
			gun.SpinBone = VehicleCatalog.GunBarrels;
			gun.MuzzlePoint = "CNP_mzf_20mm";
			gun.SightPoint = "CNP_REAR_SIGHT";
			gun.MuzzleLength = 75f;
			gun.Shell = false;
			gun.RoundSpeed = WalkerPrefab.Number( bullet, 1 ) * M;
			gun.RoundGravity = WalkerPrefab.Number( bullet, 3 ) * M;
			WalkerPrefab.Attack( gun, attack );
			gun.MaxRange = 500f * M;
			gun.MinElevation = -25f;
			gun.MaxElevation = 80f;
			// As fast as its gunner looks: slower, it trailed behind the view
			gun.TurnSpeed = 270f;
			gun.Interval = 0.06f;
			gun.Spread = 0.6f;
			gun.MuzzleFlash = "fx_tpp_mzfgg01_s0FG";
			gun.FireLoopEvent = "sfx_m_heli_minigun_fire";
			gun.FireStopEvent = "stop_sfx_m_heli_minigun_fire";
			gun.Crosshair = "UI_rtcl_mcn";
		}
		else Log.Warning( $"{Host.LogName}: the {Title} has no numbers in the game's tables; it doesn't fire" );

		var life = go.AddComponent<MgsvVehicle>();
		life.DisplayName = Title;
		life.MaxHealth = life.Health = 2400f;
		// Whatever hits it counts in full, as on a level's other things
		life.Resistance = 1f;
		life.DriverPose = MotionRoles.SitGun;
		life.Explosion = "fx_tpp_expmchnad01_m1";
		life.DamageSmoke = "fx_tpp_smkmchbrk01_m1LG";
		life.BrokenSmoke = "fx_tpp_smkmchbrk03_s5";
		life.DamageSmokePoint = life.BrokenSmokePoint = rig.Points.TryGetValue( "CNP_dmg_large0", out var hurt ) ? hurt.Position : Vector3.Up * 14f;
	}
}
