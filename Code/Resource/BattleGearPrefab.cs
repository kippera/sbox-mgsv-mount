using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;

namespace FoxEngine.Resource;

/// <summary>
/// The Battle Gear (stage 6) on the Entities page with the vehicles: the machine Mother Base's hangar builds, never
/// driven in the game, from its rigged model (btg0_hang0_def) posed by <see cref="MgsvBattleGear"/> in its two postures
/// (<see cref="BattleGearParts"/>) and driven through <see cref="MgsvVehicleDrive"/>.
/// <list type="bullet">
/// <item>Its railgun is the rig's own (its trunnion bone pitches it) and the game's row for it, ATK_BattleGear_RailGun
/// (16000 lethal, 4500 to vehicles), charged in three levels as REX's in MGS4: its own bank's events
/// (se_e_btlg: sfx_e_btlg_rgun_ready as each level charges, sfx_e_btlg_rgun_fire, the hit's sfx_e_btlg_rgun_hit_impact)
/// and the Sahelanthropus's railgun charge and round effects (fx_tpp_wepltbrgn01_m1, fx_tpp_wepbltrgn01_m1).</item>
/// <item>Its upgrades from the mounted weapons: the bases' M276 AA G-GUN's gatling (nad0_main0_def, cut to its barrels,
/// receiver and belt; the barrels spin on SKL_005_GGUN; the D-Walker's gatling rows BL_mgm0_mgun0 and
/// ATK_WalkerGear_MiniGun) on the turret's left as the other main gun, and the Blackfoot's 4-missile pod (uth0_miss0,
/// ATK_WalkerGear_Missile) on its roof on the secondary trigger.</item>
/// <item>Its collision is boxes for its body, turret and legs, a set for each posture; its life, weight and handling
/// are ours (the files give none).</item>
/// </list>
/// </summary>
internal sealed class BattleGearPrefab : ResourceLoader<FoxMount>
{
	public const string Id = "battle_gear";
	const string Title = "BATTLE GEAR";
	/// <summary>
	/// The mounted weapons it carries: id, model (no extension), where it hangs from the turret's ring (inches: ahead,
	/// left, up) by its <c>Pivot</c> bone (the gatling's barrel axis), else by its root.
	/// </summary>
	static readonly (string Id, string Model, Vector3 At, string Pivot)[] Pieces =
	{
		("gatling", "/Assets/tpp/mecha/nad/Scenes/nad0_main0_def", new Vector3( -27f, 52.5f, 30f ), Gatling),
		("missiles", "/Assets/tpp/mecha/uth/Scenes/uth0_miss0_def", new Vector3( -44f, 18f, 67f ), null),
	};

	/// <summary>The M276's gatling bone (its barrel cluster, spun about its axis) and what of its cradle goes with it.</summary>
	const string Gatling = "SKL_005_GGUN";

	/// <summary>The railgun's barrel, from the turret's ring: its axis over the trunnion, and its tip that far ahead.</summary>
	static readonly Vector3 RailAxis = new( -37.8f, -61.5f, 17.6f );
	const float RailReach = 222.9f;

	static readonly VehicleDef Body = new() { Id = Id, Code = "btg", ModelFile = BattleGearParts.Model };

	static string BodyModel => VehicleLoader.ResourcePathOf( Body );
	static string PieceModel( string id ) => VehicleLoader.ResourcePathOf( PieceDef( id ) );
	static VehicleDef PieceDef( string id )
	{
		var (_, model, _, _) = Pieces.First( p => p.Id == id );
		var def = new VehicleDef { Id = $"{Id}_{id}", Code = Body.Code, ModelFile = model + ".fmdl", ConnectFile = model + ".fcnp" };
		if ( id == "gatling" )
		{
			// The M276 without its base, turret, seat and shield: the barrels, the belt, and the receiver ahead of the seat
			def.Bones.AddRange( new[] { "SKL_004_SEAT", Gatling, "SKL_006_GBF", "SKL_007_GBC", "SKL_008_GBR" } );
			foreach ( var bone in new[] { Gatling, "SKL_006_GBF", "SKL_007_GBC", "SKL_008_GBR" } ) def.Keep.Add( new VehicleKeep { Bone = bone } );
			def.Keep.Add( new VehicleKeep { Bone = "SKL_004_SEAT", Min = new System.Numerics.Vector3( -8f, -22f, 46f ), Max = new System.Numerics.Vector3( float.MaxValue, 22f, float.MaxValue ) } );
		}
		return def;
	}

	/// <summary>Registers its models and entity; returns 1, or 0 without its model.</summary>
	internal static int Register( FoxMount mount, MountContext context, HashSet<string> taken )
	{
		if ( !mount.Packages.TryGet( BattleGearParts.Model, out _ ) )
		{
			Log.Info( $"{mount.LogName}: no Battle Gear ({BattleGearParts.Model} isn't in the packages)" );
			return 0;
		}
		string prefab = $"entities/vehicles/{Id}";
		if ( !taken.Add( prefab + ".prefab" ) ) return 0;
		if ( taken.Add( BodyModel + ".vmdl" ) ) context.Add( ResourceType.Model, BodyModel, new VehicleLoader( Body ) { Flags = ResourceFlags.DeveloperOnly } );
		foreach ( var (id, _, _, _) in Pieces )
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
			.WithMetadata( "Group", "Vehicles" ).WithMetadata( "Category", "Vehicles" ).WithMetadata( "PreviewModel", $"mount://{Ident}/{BodyModel}.vmdl" );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, Title ) { NetworkMode = NetworkMode.Object };
			var model = LoadModel( BodyModel );
			if ( model is null ) Log.Warning( $"{Host.LogName}: the Battle Gear's model didn't load; it spawns nothing" );
			else Gear( go, model );
		}
		return builder.Create();
	}

	static Vector3 ToEngine( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );

	void Gear( GameObject go, Model model )
	{
		// The rig, placed so its body bone is where BattleGearParts measures from (the ground under it at the origin)
		var rig = VehicleLoader.RigOf( model );
		var look = new GameObject( go, true, "model" );
		if ( rig is not null && rig.Order.Count > BattleGearParts.Turret ) look.LocalPosition = ToEngine( BattleGearParts.BodyBind ) - rig.Order[BattleGearParts.Body].Bind;
		var renderer = look.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.BodyGroups = model.Parts.DefaultMask;
		renderer.UseAnimGraph = false;
		renderer.CreateBoneObjects = false;
		var pose = look.AddComponent<MgsvVehiclePose>();

		var body = go.AddComponent<Rigidbody>();
		body.MassOverride = BattleGearParts.Mass;
		body.EnhancedCcd = true;
		body.EnableImpactDamage = true;
		body.Locking = new() { Pitch = true, Roll = true };
		body.OverrideMassCenter = true;
		body.MassCenterOverride = new Vector3( 0f, 0f, 0.9f * M );

		var drive = go.AddComponent<MgsvVehicleDrive>();
		drive.CameraDistance = 9f * M;
		drive.CameraHeight = 4f * M;
		var gear = go.AddComponent<MgsvBattleGear>();
		gear.Rig = pose;
		foreach ( var (sets, list) in new[] { (BattleGearParts.RunningBoxes, gear.RunningShape), (BattleGearParts.StandingBoxes, gear.StandingShape) } )
			foreach ( var (centre, extents) in sets )
			{
				var box = go.AddComponent<BoxCollider>();
				box.Center = ToEngine( centre );
				box.Scale = ToEngine( extents ) * 2f;
				box.Enabled = list == gear.RunningShape;
				list.Add( box );
			}

		// What rides the turret (the guns' frame, kept on its bone) and the body (seat, lamps: placed as the bind pose stands)
		var turret = new GameObject( go, true, "turret" );
		var turretPose = turret.AddComponent<MgsvVehiclePose>();
		gear.Turret = turret;
		var hull = new GameObject( go, true, "hull" );
		gear.Hull = hull;
		var barrel = new GameObject( turret, true, "railgun" );

		// The M276's gatling and the helicopter's missile pod, on the turret where they ride. Each hangs by its pivot: the
		// model sits under it so the gun pitches about its barrels' axis, not the emplacement's feet
		var pieces = new Dictionary<string, (GameObject Go, MgsvVehiclePose Pose, Vector3 At)>();
		foreach ( var (id, _, at, pivot) in Pieces )
		{
			var pieceModel = LoadModel( PieceModel( id ) );
			if ( pieceModel is null ) continue;
			var pieceRig = VehicleLoader.RigOf( pieceModel );
			var piece = new GameObject( go, true, id );
			var shape = new GameObject( piece, true, "model" );
			shape.LocalPosition = pivot is not null && pieceRig is not null && pieceRig.Bones.TryGetValue( pivot, out var pivotAt ) ? -pivotAt : -Vector3.Up * ( pieceRig?.GroundOffset ?? 0f );
			var skin = shape.AddComponent<SkinnedModelRenderer>();
			skin.Model = pieceModel;
			skin.BodyGroups = pieceModel.Parts.DefaultMask;
			skin.UseAnimGraph = false;
			skin.CreateBoneObjects = false;
			pieces[id] = (piece, shape.AddComponent<MgsvVehiclePose>(), at);
		}

		Seat( go, drive, hull, turret );
		if ( Tables is not null ) Guns( go, gear, turretPose, barrel, pieces );

		var sounds = go.AddComponent<MgsvVehicleSounds>();
		sounds.EngineEvent = null;
		sounds.HornEvent = null;
		sounds.SkidEvent = null;

		// Lamps on its nose (flashlight)
		var lights = go.AddComponent<MgsvVehicleLights>();
		foreach ( float side in new[] { 1f, -1f } )
		{
			var lamp = new GameObject( hull, true, side > 0f ? "headlight l" : "headlight r" );
			lamp.LocalPosition = new Vector3( 88f, side * 30f, 110f );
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
		life.DamageSmokePoint = new Vector3( 0f, 0f, 110f );
		life.BrokenSmokePoint = new Vector3( 0f, 0f, 110f );
		life.CrewKind = null;
		// Its pilot sits inside the body
		life.HidesCrew = true;
	}

	/// <summary>The pilot's seat, inside the body under the turret; the eye over the turret's back, turning with it.</summary>
	static void Seat( GameObject go, MgsvVehicleDrive drive, GameObject hull, GameObject turret )
	{
		var chair = go.AddComponent<BaseChair>();
		// Hands on the controls: the player's own weapon is put away (the game has no shooting from a seat)
		chair.AllowWeapons = false;
		var sit = new GameObject( hull, true, "pilot sit" );
		sit.LocalPosition = new Vector3( -20f, 0f, 110f );
		var eye = new GameObject( turret, true, "eye" );
		eye.LocalPosition = new Vector3( -50f, 0f, 60f );
		chair.SeatPosition = sit;
		chair.EyePosition = eye;
		chair.SitPose = BaseChair.AnimatorSitPose.Chair;
		chair.TooltipTitle = "Pilot";
		chair.TooltipIcon = "smart_toy";
		chair.YawRange = new Vector2( -180f, 180f );
		var exitLeft = new GameObject( go, true, "exit left" );
		exitLeft.LocalPosition = new Vector3( 0f, 3.5f * M, 8f );
		var exitRight = new GameObject( go, true, "exit right" );
		exitRight.LocalPosition = new Vector3( 0f, -3.5f * M, 8f );
		var exitBack = new GameObject( go, true, "exit back" );
		exitBack.LocalPosition = new Vector3( -5.5f * M, 0f, 8f );
		chair.ExitPoints = new[] { exitLeft, exitRight, exitBack };
		drive.Seat = chair;
		drive.GunnerSeat = chair;
	}

	/// <summary>
	/// The railgun and the gatling, the main guns (primary, switched), and the missiles (secondary); all on the turret,
	/// pitching where they're hung.
	/// </summary>
	void Guns( GameObject go, MgsvBattleGear gear, MgsvVehiclePose turret, GameObject barrel,
		Dictionary<string, (GameObject Go, MgsvVehiclePose Pose, Vector3 At)> pieces )
	{
		if ( Tables.Damage.TryGetValue( "ATK_BattleGear_RailGun", out var railRow ) )
		{
			var gun = go.AddComponent<MgsvVehicleGun>();
			gun.Title = "BTG RAIL-GUN";
			gun.Slot = 0;
			gun.Pose = turret;
			// Its muzzle: along the barrel's axis (the rig's trunnion bone pitches the barrel as the gun elevates)
			gun.Mounted = barrel;
			gun.MountOffset = RailAxis;
			gun.MuzzleLength = RailReach;
			gun.Shell = true;
			gun.RoundSpeed = 700f * M;
			gun.RoundGravity = 0f;
			WalkerPrefab.Attack( gun, railRow );
			gun.BlastRadius = 3f * M;
			gun.MaxRange = 800f * M;
			gun.MinElevation = -10f;
			gun.MaxElevation = 25f;
			gun.TurnSpeed = 40f;
			gun.Interval = 1.5f;
			gun.ChargeLevels = 3;
			gun.ChargeSeconds = 1f;
			gun.ChargeEvent = "sfx_e_btlg_rgun_ready";
			gun.ChargeEffect = "fx_tpp_wepltbrgn01_m1";
			// The charge as Sahelanthropus' railgun sounds it (se_e_mgs): sfx_e_mgs_rgun_rdy's whine, rising; a ping a level
			// (the D-Walker's lock-on ping, se_b_mgm 3776890950); full, the railgun bank's ready tone (3009807724) and its
			// powered-up hum (event 2651428459's). The shot grows with the level: the Battle Gear's own crack, then with
			// Sahelanthropus' tail (rgun_come), then its full shot (rgun_fre) and heavier impact
			gun.ChargeWhineWem = 801164213;
			gun.ChargeHumWem = 4388010;
			gun.ChargeLevelEvent = "3776890950";
			gun.ChargeFullEvent = "3009807724";
			gun.ChargeShotEvents = new List<string> { "sfx_e_btlg_rgun_fire@0.65", "sfx_e_btlg_rgun_fire@0.8 sfx_e_mgs_rgun_come@0.5", "sfx_e_mgs_rgun_fre" };
			gun.ChargeBlastEvents = new List<string> { "sfx_e_btlg_rgun_hit_impact", "sfx_e_btlg_rgun_hit_impact", "sfx_e_mgs_rgun_hit_impact" };
			gun.Recoil = 0.3f;
			gun.RoundScale = 0.05f;
			gun.MuzzleFlash = "fx_tpp_wepltbrgn01_m1";
			gun.TrailEffect = "fx_tpp_wepbltrgn01_m1";
			gun.BlastEffect = Effects.MgsvEffects.RocketBlast;
			gun.Crosshair = "UI_rtcl_gndr";
			gun.ShotEvent = "sfx_e_btlg_rgun_fire";
			gun.BlastEvent = "sfx_e_btlg_rgun_hit_impact";
			gear.Mains.Add( gun );
			gear.Railgun = gun;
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
				// Rolled onto its side, its receiver's flat bottom against the turret and its belt hanging below; its muzzle is
				// the M276's own (CNP_mzf_20mm), its barrels spin
				gun.MountTurn = Rotation.LookAt( Vector3.Forward, Vector3.Left );
				gun.MountedPose = gatling.Pose;
				gun.MuzzlePoint = "CNP_mzf_20mm";
				gun.MuzzleLength = 50f;
				gun.SpinBone = Gatling;
				gun.Shell = false;
				gun.RoundSpeed = WalkerPrefab.Number( bullet, 1 ) * M;
				gun.RoundGravity = WalkerPrefab.Number( bullet, 3 ) * M;
				WalkerPrefab.Attack( gun, attack );
				gun.MaxRange = 300f * M;
				gun.MinElevation = -15f;
				gun.MaxElevation = 40f;
				gun.TurnSpeed = 90f;
				gun.Spread = 1.2f;
				gun.MuzzleFlash = "fx_tpp_mzfgg01_s0FG";
				gun.FireLoopEvent = "sfx_m_heli_minigun_fire";
				gun.FireStopEvent = "stop_sfx_m_heli_minigun_fire";
				gun.Interval = 0.05f;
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
				gun.MuzzleLength = 31f;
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
				// A missile from each of the pod's own tubes (its CNP_MUZZLE_FLASH points), as on the helicopter
				gun.MountedPose = pod.Pose;
				var podRig = pod.Pose.Rig;
				gun.Tubes = podRig?.PointBones.Keys.Where( k => k.StartsWith( "CNP_MUZZLE_FLASH", StringComparison.OrdinalIgnoreCase ) )
					.OrderBy( k => k.Length ).ThenBy( k => k, StringComparer.Ordinal ).ToList() ?? new List<string>();
				if ( gun.Tubes.Count == 0 ) gun.Tubes = new List<string> { "A", "B", "C", "D" };
				gun.MuzzleFlash = "fx_tpp_mzfmsl02_s0MG";
				gun.TrailEffect = Effects.MgsvEffects.RocketTrail;
				gun.BlastEffect = Effects.MgsvEffects.RocketBlast;
				gun.Crosshair = "UI_rtcl_msil";
				gun.RoundScale = 0.1f;
			}
		}
	}
}
