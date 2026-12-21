using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;

namespace FoxEngine.Resource;

/// <summary>
/// The Battle Gear (stage 6) on the Entities page with the vehicles: the machine Mother Base's hangar builds in five
/// stages, never driven in the game, put together here from the finished stage's model (btg0_main4_obj, cut into hull,
/// turret and railgun by <see cref="BattleGearLoader"/>) and driven by <see cref="MgsvBattleGear"/> through
/// <see cref="MgsvVehicleDrive"/>.
/// <list type="bullet">
/// <item>Its railgun is the game's row for it, ATK_BattleGear_RailGun (16000 lethal, 4500 to vehicles), fired with its
/// own bank's events (se_e_btlg: sfx_e_btlg_rgun_fire, the hit's sfx_e_btlg_rgun_hit_impact, sfx_e_btlg_rgun_ready as
/// it recharges); the Sahelanthropus's railgun charge and round effects (fx_tpp_wepltbrgn01_m1, fx_tpp_wepbltrgn01_m1).</item>
/// <item>Its upgrades from the D-Walker's own parts: the gatling (mgm0_mgun0, BL_mgm0_mgun0 with ATK_WalkerGear_MiniGun)
/// on the turret's left as the other main gun, and the missile pod (mgm0_towm0, ATK_WalkerGear_Missile) on its top on
/// the secondary trigger.</item>
/// <item>Its life, weight and handling are ours (the files give none).</item>
/// </list>
/// </summary>
internal sealed class BattleGearPrefab : ResourceLoader<FoxMount>
{
	public const string Id = "battle_gear";
	const string Title = "BATTLE GEAR";
	const string WalkerScenes = "/Assets/tpp/mecha/mgm/Scenes/";

	/// <summary>The D-Walker parts it carries: id, model, the place on the turret (metres from its pivot: ahead, left, up).</summary>
	static readonly (string Id, string Model, Vector3 At)[] Pieces =
	{
		("gatling", "mgm0_mgun0_def", new Vector3( 0.6f, 1.12f, 0.5f )),
		("missiles", "mgm0_towm0_def", new Vector3( -1.0f, 0.45f, 1.0f )),
	};

	static readonly VehicleDef Body = new() { Id = Id, Code = "btg" };

	static string PartModel( int part ) => BattleGearLoader.ResourcePathOf( part );
	static string PieceModel( string id ) => VehicleLoader.ResourcePathOf( PieceDef( id ) );
	static VehicleDef PieceDef( string id )
	{
		var (_, model, _) = Pieces.First( p => p.Id == id );
		return new VehicleDef { Id = $"{Id}_{id}", Code = Body.Code, ModelFile = WalkerScenes + model + ".fmdl", ConnectFile = WalkerScenes + model + ".fcnp" };
	}

	/// <summary>Registers its models and entity; returns 1, or 0 without the hangar's model.</summary>
	internal static int Register( FoxMount mount, MountContext context, HashSet<string> taken )
	{
		if ( !mount.Packages.TryGet( BattleGearParts.Model, out var file ) )
		{
			Log.Info( $"{mount.LogName}: no Battle Gear ({BattleGearParts.Model} isn't in the packages)" );
			return 0;
		}
		string prefab = $"entities/vehicles/{Id}";
		if ( !taken.Add( prefab + ".prefab" ) ) return 0;
		for ( int part = 0; part < BattleGearParts.Count; part++ )
			if ( taken.Add( PartModel( part ) + ".vmdl" ) ) context.Add( ResourceType.Model, PartModel( part ), new BattleGearLoader( file, part ) { Flags = ResourceFlags.DeveloperOnly } );
		foreach ( var (id, _, _) in Pieces )
			if ( taken.Add( PieceModel( id ) + ".vmdl" ) ) context.Add( ResourceType.Model, PieceModel( id ), new VehicleLoader( PieceDef( id ) ) { Flags = ResourceFlags.DeveloperOnly } );
		WeaponTables tables;
		lock ( WeaponModels.TablesByMount ) WeaponModels.TablesByMount.TryGetValue( mount.Ident, out tables );
		var loader = new BattleGearPrefab { Tables = tables, Ident = mount.Ident };
		loader.Tags.Add( "item" );
		context.Add( ResourceType.PrefabFile, prefab, loader );
		return 1;
	}

	internal WeaponTables Tables { get; init; }
	string Ident { get; init; }

	const float M = SoldierSettings.Metre;

	Model LoadModel( string path ) => Model.Load( $"mount://{Ident}/{path}.vmdl" ) is { IsError: false } m ? m : null;

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", Title )
			.WithMetadata( "Group", "Vehicles" ).WithMetadata( "Category", "Vehicles" ).WithMetadata( "PreviewModel", $"mount://{Ident}/{PartModel( BattleGearParts.Hull )}.vmdl" );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, Title ) { NetworkMode = NetworkMode.Object };
			var hull = LoadModel( PartModel( BattleGearParts.Hull ) );
			if ( hull is null ) Log.Warning( $"{Host.LogName}: the Battle Gear's hull didn't load; it spawns nothing" );
			else Gear( go, hull );
		}
		return builder.Create();
	}

	static Vector3 ToEngine( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );

	void Gear( GameObject go, Model hull )
	{
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = hull;
		go.AddComponent<ModelCollider>().Model = hull;
		var body = go.AddComponent<Rigidbody>();
		body.MassOverride = BattleGearLoader.Mass;
		body.EnhancedCcd = true;
		body.EnableImpactDamage = true;
		body.Locking = new() { Pitch = true, Roll = true };
		body.OverrideMassCenter = true;
		body.MassCenterOverride = new Vector3( 0f, 0f, 0.9f * M );

		var drive = go.AddComponent<MgsvVehicleDrive>();
		drive.CameraDistance = 9f * M;
		drive.CameraHeight = 4f * M;
		var gear = go.AddComponent<MgsvBattleGear>();

		// The turret on its ring, and the railgun on its trunnion (which the gun pitches)
		var turretPivot = ToEngine( BattleGearParts.TurretPivot );
		var turret = new GameObject( go, true, "turret" );
		turret.LocalPosition = turretPivot;
		if ( LoadModel( PartModel( BattleGearParts.Turret ) ) is { } turretModel ) turret.AddComponent<ModelRenderer>().Model = turretModel;
		var pose = turret.AddComponent<MgsvVehiclePose>();
		gear.Turret = turret;
		gear.TurretPivot = turretPivot;
		var barrel = new GameObject( go, true, "railgun" );
		barrel.LocalPosition = ToEngine( BattleGearParts.BarrelPivot );
		if ( LoadModel( PartModel( BattleGearParts.Barrel ) ) is { } barrelModel ) barrel.AddComponent<ModelRenderer>().Model = barrelModel;

		// The D-Walker's gatling and missile pod, standing on the turret where they ride
		var pieces = new Dictionary<string, (GameObject Go, VehicleLoader.Rig Rig, Vector3 At)>();
		foreach ( var (id, _, at) in Pieces )
		{
			var model = LoadModel( PieceModel( id ) );
			if ( model is null ) continue;
			var rig = VehicleLoader.RigOf( model );
			var look = new GameObject( go, true, id );
			var piece = look.AddComponent<SkinnedModelRenderer>();
			piece.Model = model;
			piece.BodyGroups = model.Parts.DefaultMask;
			piece.UseAnimGraph = false;
			piece.CreateBoneObjects = false;
			pieces[id] = (look, rig, at * M - Vector3.Up * ( rig?.GroundOffset ?? 0f ));
		}

		Seat( go, drive, turretPivot );
		if ( Tables is not null ) Guns( go, gear, pose, barrel, turretPivot, pieces );

		var sounds = go.AddComponent<MgsvVehicleSounds>();
		sounds.EngineEvent = null;
		sounds.HornEvent = null;
		sounds.SkidEvent = null;

		// Lamps on its nose (flashlight)
		var lights = go.AddComponent<MgsvVehicleLights>();
		foreach ( float side in new[] { 1f, -1f } )
		{
			var lamp = new GameObject( go, true, side > 0f ? "headlight l" : "headlight r" );
			lamp.LocalPosition = new Vector3( 2.6f * M, side * 0.6f * M, 1.2f * M );
			lamp.LocalRotation = Rotation.FromPitch( 8f );
			var spot = lamp.AddComponent<SpotLight>();
			spot.Radius = 35f * M;
			spot.ConeOuter = 40f;
			spot.ConeInner = 20f;
			spot.LightColor = new Color( 0.85f, 0.95f, 1f ) * 1.6f;
			spot.Shadows = true;
			spot.Enabled = false;
			lights.Heads.Add( lamp );
		}

		var life = go.AddComponent<MgsvVehicle>();
		life.DisplayName = Title;
		life.MaxHealth = life.Health = 12000f;
		life.Resistance = 4000f;
		life.ArmourFactor = 2f;
		life.DamageSmoke = "fx_tpp_smkmchbrk06_m1";
		life.BrokenSmoke = "fx_tpp_smkmchbrk05_m2";
		life.DamageSmokePoint = turretPivot;
		life.BrokenSmokePoint = turretPivot;
		life.CrewKind = null;
	}

	/// <summary>The pilot's seat, inside the hull under the turret; the eye over the turret's back.</summary>
	static void Seat( GameObject go, MgsvVehicleDrive drive, Vector3 turretPivot )
	{
		var chair = go.AddComponent<BaseChair>();
		// Hands on the controls: the player's own weapon is put away (the game has no shooting from a seat)
		chair.AllowWeapons = false;
		var sit = new GameObject( go, true, "pilot sit" );
		sit.LocalPosition = new Vector3( -1.0f * M, 0f, 0.6f * M );
		var eye = new GameObject( sit, true, "eye" );
		eye.LocalPosition = turretPivot - sit.LocalPosition + new Vector3( -1.2f * M, 0f, 1.6f * M );
		chair.SeatPosition = sit;
		chair.EyePosition = eye;
		chair.SitPose = BaseChair.AnimatorSitPose.Chair;
		chair.TooltipTitle = "Pilot";
		chair.TooltipIcon = "smart_toy";
		chair.YawRange = new Vector2( -180f, 180f );
		var exitLeft = new GameObject( go, true, "exit left" );
		exitLeft.LocalPosition = new Vector3( 0f, 3f * M, 8f );
		var exitRight = new GameObject( go, true, "exit right" );
		exitRight.LocalPosition = new Vector3( 0f, -3f * M, 8f );
		var exitBack = new GameObject( go, true, "exit back" );
		exitBack.LocalPosition = new Vector3( -5.2f * M, 0f, 8f );
		chair.ExitPoints = new[] { exitLeft, exitRight, exitBack };
		drive.Seat = chair;
		drive.GunnerSeat = chair;
	}

	/// <summary>
	/// The railgun and the gatling, the main guns (primary, switched), and the missiles (secondary); all on the turret,
	/// pitching where they're hung.
	/// </summary>
	void Guns( GameObject go, MgsvBattleGear gear, MgsvVehiclePose turret, GameObject barrel, Vector3 turretPivot,
		Dictionary<string, (GameObject Go, VehicleLoader.Rig Rig, Vector3 At)> pieces )
	{
		if ( Tables.Damage.TryGetValue( "ATK_BattleGear_RailGun", out var railRow ) )
		{
			var gun = go.AddComponent<MgsvVehicleGun>();
			gun.Title = "BTG RAIL-GUN";
			gun.Slot = 0;
			gun.Pose = turret;
			gun.Mounted = barrel;
			gun.MountOffset = ToEngine( BattleGearParts.BarrelPivot ) - turretPivot;
			// Its muzzle: the barrel's tip, 4.56 m ahead of the model's middle
			gun.MuzzleLength = 4.56f * M - ToEngine( BattleGearParts.BarrelPivot ).x;
			gun.Shell = true;
			gun.RoundSpeed = 700f * M;
			gun.RoundGravity = 0f;
			WalkerPrefab.Attack( gun, railRow );
			gun.BlastRadius = 3f * M;
			gun.MaxRange = 800f * M;
			gun.MinElevation = -10f;
			gun.MaxElevation = 25f;
			gun.TurnSpeed = 40f;
			gun.Interval = 4f;
			gun.Recoil = 0.3f;
			gun.RoundScale = 0.05f;
			gun.MuzzleFlash = "fx_tpp_wepltbrgn01_m1";
			gun.TrailEffect = "fx_tpp_wepbltrgn01_m1";
			gun.BlastEffect = Effects.MgsvEffects.RocketBlast;
			gun.Crosshair = "UI_rtcl_gndr";
			gun.ShotEvent = "sfx_e_btlg_rgun_fire";
			gun.ReloadEvent = "sfx_e_btlg_rgun_ready";
			gun.ReloadDelay = 3f;
			gun.BlastEvent = "sfx_e_btlg_rgun_hit_impact";
			gear.Mains.Add( gun );
		}
		if ( pieces.TryGetValue( "gatling", out var gatling ) )
		{
			var bullet = Tables.Row( "bullet", "BL_mgm0_mgun0" );
			if ( bullet is not null && Tables.Damage.TryGetValue( "ATK_WalkerGear_MiniGun", out var attack ) )
			{
				var gun = go.AddComponent<MgsvVehicleGun>();
				gun.Title = "BTG GATLING-30mm";
				gun.Slot = 0;
				gun.Pose = turret;
				gun.Mounted = gatling.Go;
				gun.MountOffset = gatling.At;
				gun.MuzzleLength = gatling.Rig is not null && gatling.Rig.Points.TryGetValue( "CNP_mzf", out var mzf ) ? mzf.Position.x : 28f;
				gun.Shell = false;
				gun.RoundSpeed = WalkerPrefab.Number( bullet, 1 ) * M;
				gun.RoundGravity = WalkerPrefab.Number( bullet, 3 ) * M;
				WalkerPrefab.Attack( gun, attack );
				gun.MaxRange = 300f * M;
				gun.MinElevation = -15f;
				gun.MaxElevation = 40f;
				gun.TurnSpeed = 90f;
				gun.Interval = 0.07f;
				gun.Spread = 1.2f;
				gun.MuzzleFlash = "fx_tpp_mzfgg01_s0FG";
				gun.FireLoopEvent = "sfx_w_wkrg_mg_lp";
				gun.FireStopEvent = "stop_sfx_w_wkrg_mg_lp";
				gun.Crosshair = "UI_rtcl_mcn";
				gear.Mains.Add( gun );
			}
		}
		if ( pieces.TryGetValue( "missiles", out var pod ) )
		{
			var bullet = Tables.Row( "bullet", "BL_mgm0_ammo0" );
			if ( bullet is not null && Tables.Damage.TryGetValue( "ATK_WalkerGear_Missile", out var attack ) )
			{
				var gun = go.AddComponent<MgsvVehicleGun>();
				gun.Title = "BTG H-MISSILE";
				gun.Slot = 1;
				gun.Pose = turret;
				gun.Mounted = pod.Go;
				gun.MountOffset = pod.At;
				gun.MuzzleLength = pod.Rig is not null && pod.Rig.Points.TryGetValue( "CNP_MUZZLE_FLASH_A", out var tube ) ? tube.Position.x : 16f;
				gun.Shell = true;
				gun.RoundSpeed = MathF.Max( WalkerPrefab.Number( bullet, 1 ), WalkerPrefab.Number( bullet, 2 ) ) * M;
				gun.RoundGravity = WalkerPrefab.Number( bullet, 3 ) * M;
				gun.BlastRadius = WalkerPrefab.Text( bullet, 10 ) is { } blastId && Tables.Blasts.TryGetValue( blastId, out var blast ) ? WalkerPrefab.Number( blast, 2 ) * M : 7.5f * M;
				WalkerPrefab.Attack( gun, attack );
				gun.MaxRange = 300f * M;
				gun.MinElevation = -15f;
				gun.MaxElevation = 40f;
				gun.TurnSpeed = 90f;
				gun.Interval = 5f;
				gun.SalvoGap = 0.25f;
				gun.Tubes = new List<string> { "A", "B", "C", "D" };
				gun.MuzzleFlash = "fx_tpp_mzfmsl02_s0MG";
				gun.TrailEffect = Effects.MgsvEffects.RocketTrail;
				gun.BlastEffect = Effects.MgsvEffects.RocketBlast;
				gun.Crosshair = "UI_rtcl_msil";
				gun.RoundScale = 0.1f;
			}
		}
	}
}
