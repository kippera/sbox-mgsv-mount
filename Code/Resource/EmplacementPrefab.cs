using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;

namespace FoxEngine.Resource;

/// <summary>
/// The M276 AA G-GUN, the anti-aircraft gun that stands at the bases and in Camp Omega, on the Entities page: sat at and
/// fired like a vehicle's gun (<see cref="MgsvVehicleDrive.Fixed"/>). Its seat, sight, muzzle and barrels are its model's
/// own points and bones, its bullet and attack rows (BL_Nad0, ATK_Nad0), its life and how far it tilts the game's
/// (TppAttackEmplacementLocatorParameter); how fast it turns and fires isn't in the files. What is solid of it turns with
/// it: its foot, its turret and its cradle collide each as a part of their own.
/// </summary>
internal sealed class EmplacementPrefab( string ident, WeaponTables tables ) : ResourceLoader<FoxMount>
{
	const string Title = "M276 AA G-GUN";
	const float M = SoldierSettings.Metre;

	public static string PathOf( string id ) => $"entities/emplacements/{id}";

	static readonly (string Part, string Bone)[] Parts = { ("base", null), ("turret", VehicleCatalog.GunTurret), ("cradle", VehicleCatalog.GunCradle) };

	/// <summary>Registers its models and entity; returns 1, or 0 without its model.</summary>
	internal static int Register( FoxMount mount, MountContext context, HashSet<string> taken )
	{
		var def = VehicleCatalog.AntiAirGun();
		string prefab = PathOf( def.Id );
		if ( !mount.Packages.TryGet( def.ModelFile, out _ ) || !taken.Add( prefab + ".prefab" ) ) return 0;
		string model = VehicleLoader.ResourcePathOf( def );
		if ( taken.Add( model + ".vmdl" ) ) context.Add( ResourceType.Model, model, new VehicleLoader( def ) { Flags = ResourceFlags.DeveloperOnly } );
		foreach ( var (part, _) in Parts )
		{
			var piece = VehicleCatalog.AntiAirGun( part );
			string path = VehicleLoader.ResourcePathOf( piece );
			if ( taken.Add( path + ".vmdl" ) ) context.Add( ResourceType.Model, path, new VehicleLoader( piece ) { Flags = ResourceFlags.DeveloperOnly } );
			VehicleCollisionLoader.Register( mount, context, taken, path );
		}
		WeaponTables tables;
		lock ( WeaponModels.TablesByMount ) WeaponModels.TablesByMount.TryGetValue( mount.Ident, out tables );
		var loader = new EmplacementPrefab( mount.Ident, tables );
		loader.Tags.Add( "item" );
		context.Add( ResourceType.PrefabFile, prefab, loader );
		mount.prefabIcons.Add( ($"mount://{mount.Ident}/{prefab}.prefab", $"mount://{mount.Ident}/{model}.vmdl") );
		return 1;
	}

	string ModelPath( string part = null ) => $"mount://{ident}/{VehicleLoader.ResourcePathOf( VehicleCatalog.AntiAirGun( part ) )}.vmdl";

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
			else Gun( go, model, rig );
		}
		return builder.Create();
	}

	void Gun( GameObject go, Model model, VehicleLoader.Rig rig )
	{
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.BodyGroups = model.Parts.DefaultMask;
		renderer.CreateBoneObjects = false;
		renderer.UseAnimGraph = false;
		var pose = go.AddComponent<MgsvVehiclePose>();
		var body = go.AddComponent<Rigidbody>();
		body.MassOverride = 1500f;
		body.OverrideMassCenter = true;
		body.MassCenterOverride = Vector3.Up * 16f;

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
		GameObject Exit( string name, Vector3 at )
		{
			var exit = new GameObject( go, true, name );
			exit.LocalPosition = at;
			return exit;
		}
		// Behind it first; its three feet reach out to 65 in
		chair.ExitPoints = new[] { Exit( "exit back", new Vector3( -1.7f * M, 0f, 8f ) ), Exit( "exit left", new Vector3( 0f, 1.9f * M, 8f ) ), Exit( "exit right", new Vector3( 0f, -1.9f * M, 8f ) ) };

		// What is solid, each part turning with its bone; looking at any of them finds the seat
		foreach ( var (part, bone) in Parts )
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
