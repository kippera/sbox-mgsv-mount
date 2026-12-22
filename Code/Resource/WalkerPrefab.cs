using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;

namespace FoxEngine.Resource;

/// <summary>
/// The Phantom Pain's walkers (stage 6) on the Entities page with the vehicles: the Walker Gear (the enemy's) and the
/// D-Walker (Snake's buddy), the same body (mgm1_main0_def) on its own rig, walked by <see cref="MgsvWalker"/> through
/// <see cref="MgsvVehicleDrive"/> (seat, guns, sounds, crew as for the other vehicles).
/// <list type="bullet">
/// <item>Put together from the pieces their level files list (walkergear_main_enemy.fox2, buddy_wg2_00.fox2): the
/// Walker Gear with its front and side shields (mgm1_shed0, mgm0_sids0/1), the D-Walker with its head (mgm1_head0) and
/// its third arm (mgm1_rarm0). Each carries one weapon, as the game's walker code hangs it: on a weapon post
/// (mgm0_attc0) on its left hip (CNP_HP_L_A), the gatling (mgm0_mgun0) or the missile pod (mgm0_towm0) at the post's
/// CNP_WP, picked at random or as <see cref="MgsvWalker.Loadout"/> says. Every piece rides its bone as the clips move
/// it.</item>
/// <item>The guns are the game's rows: the gatling BL_mgm0_mgun0 with ATK_mgm0_mgun0 (the enemy's) or
/// ATK_WalkerGear_MiniGun (the D-Walker's), and the missiles BL_mgm0_ammo0 with ATK_mgm0_ammo0 or
/// ATK_WalkerGear_Missile and their 7.5 m blast. Their sounds are the walker bank's (se_b_mgm): sfx_w_wkrg_mg_lp and its
/// stop.</item>
/// <item>Life 6000, as the game's missions set it (s10070's WALKERGEAR_LIFE); the resistance is ours.</item>
/// </list>
/// </summary>
internal sealed class WalkerPrefab( VehicleDef def, string modelPath ) : ResourceLoader<FoxMount>
{
	static readonly Dictionary<string, string> Titles = new( StringComparer.OrdinalIgnoreCase )
	{
		["walker_gear"] = "WALKER GEAR",
		["d_walker"] = "D-WALKER",
	};

	const string Scenes = "/Assets/tpp/mecha/mgm/Scenes/";

	/// <summary>Each walker's pieces: id, model, whether it has a connection point file, the body's point it hangs at.</summary>
	static readonly Dictionary<string, (string Id, string Model, bool Points, string At)[]> Pieces = new( StringComparer.OrdinalIgnoreCase )
	{
		["walker_gear"] = new[]
		{
			("shield", "mgm1_shed0_def", false, "CNP_SHLD_F"),
			("side_l", "mgm0_sids0_def", false, "CNP_SHLD_L"),
			("side_r", "mgm0_sids1_def", false, "CNP_SHLD_R"),
			// One weapon on a post on its left hip, as the game's walker code hangs it (walkergear_main_enemy.fox2 lists the
			// post, mgm0_attc0): the gatling or the missile pod, on the post's CNP_WP (MgsvWalker.Loadout picks)
			("post", "mgm0_attc0_def", true, "CNP_HP_L_A"),
			("gatling", "mgm0_mgun0_def", true, "post:CNP_WP"),
			("missiles", "mgm0_towm0_def", true, "post:CNP_WP"),
		},
		["d_walker"] = new[]
		{
			("head", "mgm1_head0_def", false, "CNP_HEAD"),
			("arm", "mgm1_rarm0_def", false, "CNP_HP_R_A"),
			// As the game's TppWalkerGear2 hangs it: a weapon post (mgm0_attc0) on its left hip, the gatling or the missile
			// pod on the post's CNP_WP (MgsvWalker.Loadout picks; the front hands, CNP_awp_r / _l, put it across its middle)
			("post", "mgm0_attc0_def", true, "CNP_HP_L_A"),
			("gatling", "mgm0_mgun0_def", true, "post:CNP_WP"),
			("missiles", "mgm0_towm0_def", true, "post:CNP_WP"),
		},
	};

	internal static VehicleDef PieceDef( VehicleDef body, string id, string model, bool points ) =>
		new() { Id = $"{body.Id}_{id}", Code = body.Code, ModelFile = Scenes + model + ".fmdl", ConnectFile = points ? Scenes + model + ".fcnp" : null };

	public static string ResourcePathOf( VehicleDef def ) => $"entities/vehicles/{def.Id}";

	/// <summary>Registers the walkers' models and entities; returns how many.</summary>
	internal static int Register( FoxMount mount, MountContext context, HashSet<string> taken )
	{
		List<VehicleDef> walkers;
		try
		{
			walkers = VehicleCatalog.Walkers( path =>
			{
				if ( mount.Packages.TryGet( path, out var packaged ) ) return mount.Packages.Read( packaged );
				return mount.Files.TryGet( path, out var location ) ? location.Read() : null;
			} );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"{mount.LogName}: couldn't read the walkers; none this time" );
			return 0;
		}
		int count = 0;
		foreach ( var def in walkers )
		{
			foreach ( var problem in def.Problems.Take( 4 ) ) Log.Info( $"{mount.LogName}: walker {def.Id}: {problem}" );
			def.Mass = Mass;
			string model = VehicleLoader.ResourcePathOf( def ), prefab = ResourcePathOf( def );
			if ( !taken.Add( model + ".vmdl" ) || !taken.Add( prefab + ".prefab" ) ) continue;
			context.Add( ResourceType.Model, model, new VehicleLoader( def ) { Flags = ResourceFlags.DeveloperOnly } );
			foreach ( var (id, file, points, _) in Pieces[def.Id] )
			{
				var piece = PieceDef( def, id, file, points );
				string path = VehicleLoader.ResourcePathOf( piece );
				if ( taken.Add( path + ".vmdl" ) ) context.Add( ResourceType.Model, path, new VehicleLoader( piece ) { Flags = ResourceFlags.DeveloperOnly } );
			}
			WeaponTables tables;
			lock ( WeaponModels.TablesByMount ) WeaponModels.TablesByMount.TryGetValue( mount.Ident, out tables );
			var loader = new WalkerPrefab( def, $"mount://{mount.Ident}/{model}.vmdl" ) { Tables = tables };
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, prefab, loader );
			if ( def.Id == "walker_gear" )
				VehiclePrefab.RegisterCrewed( mount, context, taken, def, new WalkerPrefab( def, $"mount://{mount.Ident}/{model}.vmdl" ) { Tables = tables, Crewed = true } );
			count++;
		}
		return count;
	}

	internal WeaponTables Tables { get; init; }

	/// <summary>The NPCs page's entry: it spawns with its pilot.</summary>
	internal bool Crewed { get; init; }

	/// <summary>Its weight, kg (the files have none): about a small car's.</summary>
	const float Mass = 1600f;

	string Title => Titles.TryGetValue( def.Id, out var t ) ? t : def.Id;
	bool Buddy => def.Id == "d_walker";

	const float M = SoldierSettings.Metre;

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", Crewed ? $"{Title} (crewed)" : Title )
			.WithMetadata( "Group", "Vehicles" ).WithMetadata( "Category", "Vehicles" ).WithMetadata( "PreviewModel", modelPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, Title ) { NetworkMode = NetworkMode.Object };
			var model = Model.Load( modelPath );
			if ( model is null || model.IsError ) Log.Warning( $"{Host.LogName}: walker {def.Id}: the model didn't load; it spawns nothing" );
			else Walker( go, model );
		}
		return builder.Create();
	}

	(Model Model, VehicleLoader.Rig Rig) Piece( string id )
	{
		var (_, file, points, _) = Pieces[def.Id].First( p => p.Id == id );
		var m = Model.Load( $"mount://{Host.Ident}/{VehicleLoader.ResourcePathOf( PieceDef( def, id, file, points ) )}.vmdl" );
		return m is null || m.IsError ? (null, null) : (m, VehicleLoader.RigOf( m ));
	}

	void Walker( GameObject go, Model model )
	{
		var rig = VehicleLoader.RigOf( model );
		float lift = rig?.GroundOffset ?? 0f;

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.BodyGroups = model.Parts.DefaultMask;
		renderer.CreateBoneObjects = false;
		renderer.UseAnimGraph = false;
		go.AddComponent<MgsvVehiclePose>();
		VehiclePrefab.Colliders( go, VehicleLoader.RigOf( model ), model );
		var body = go.AddComponent<Rigidbody>();
		body.MassOverride = Mass;
		body.EnhancedCcd = true;
		body.EnableImpactDamage = true;
		body.Locking = new() { Pitch = true, Roll = true };
		body.OverrideMassCenter = true;
		body.MassCenterOverride = new Vector3( 0f, 0f, lift + 0.2f * M );

		var drive = go.AddComponent<MgsvVehicleDrive>();
		drive.CameraDistance = 6.5f * M;
		drive.CameraHeight = 3.2f * M;
		var walker = go.AddComponent<MgsvWalker>();

		// The pieces, riding their bones
		var mounts = new Dictionary<string, (GameObject Go, VehicleLoader.Rig Rig, Model Model)>();
		var placed = new Dictionary<string, (string Bone, Vector3 Offset)>();
		foreach ( var (id, _, _, at) in Pieces[def.Id] )
		{
			var (pieceModel, pieceRig) = Piece( id );
			if ( pieceModel is null || rig is null ) continue;
			(string Bone, Vector3 Offset) on;
			int split = at.IndexOf( ':' );
			if ( split > 0 )
			{
				// "piece:POINT": a point of a piece hung before it, which rides its body bone unmoved: so this one rides the
				// same bone, further on (the piece's points stand where its build lifted it: back down by that)
				string hostId = at.Substring( 0, split ), point = at.Substring( split + 1 );
				if ( !placed.TryGetValue( hostId, out var host ) || !mounts.TryGetValue( hostId, out var hosted )
					|| hosted.Rig is null || !hosted.Rig.Points.TryGetValue( point, out var sub ) ) continue;
				on = (host.Bone, host.Offset + sub.Position - Vector3.Up * hosted.Rig.GroundOffset);
			}
			else if ( rig.PointBones.TryGetValue( at, out var bodyPoint ) ) on = bodyPoint;
			else continue;
			placed[id] = on;
			var holder = new GameObject( go, true, id );
			walker.Pieces.Add( holder );
			walker.PieceBones.Add( on.Bone );
			walker.PiecePlaces.Add( new global::Transform( on.Offset ) );
			var look = new GameObject( id is "gatling" or "missiles" ? go : holder, true, id + " model" );
			// Lifted as its build stood it on the ground: back down onto its point
			look.LocalPosition = -Vector3.Up * ( pieceRig?.GroundOffset ?? 0f );
			var piece = look.AddComponent<SkinnedModelRenderer>();
			piece.Model = pieceModel;
			piece.BodyGroups = pieceModel.Parts.DefaultMask;
			piece.UseAnimGraph = false;
			piece.CreateBoneObjects = false;
			mounts[id] = (holder, pieceRig, pieceModel);
			if ( id is "gatling" or "missiles" ) mounts[id + " model"] = (look, pieceRig, pieceModel);
		}

		Seat( go, rig, drive, walker, lift );
		if ( Tables is not null ) Guns( go, mounts );

		var sounds = go.AddComponent<MgsvVehicleSounds>();
		sounds.EngineEvent = null;
		sounds.HornEvent = null;
		sounds.SkidEvent = null;

		// Its headlights (flashlight), the .parts' glow at CNP_light_l0 / r0
		var lights = go.AddComponent<MgsvVehicleLights>();
		var glow = def.Effects.FirstOrDefault( e => e.Part == "HeadLight" );
		lights.HeadEffect = glow?.Effect;
		foreach ( var point in new[] { "CNP_light_l0", "CNP_light_r0" } )
		{
			if ( rig is null || !rig.PointBones.TryGetValue( point, out var on ) ) continue;
			var lamp = new GameObject( go, true, "headlight " + point.Substring( 10 ) );
			walker.Pieces.Add( lamp );
			walker.PieceBones.Add( on.Bone );
			walker.PiecePlaces.Add( new global::Transform( on.Offset, Rotation.FromPitch( 8f ) ) );
			var spot = lamp.AddComponent<SpotLight>();
			spot.Radius = 30f * M;
			spot.ConeOuter = 40f;
			spot.ConeInner = 20f;
			spot.LightColor = new Color( 1f, 0.95f, 0.85f ) * 1.6f;
			spot.Shadows = true;
			spot.Enabled = false;
			lights.Heads.Add( lamp );
		}

		var life = go.AddComponent<MgsvVehicle>();
		life.DisplayName = Title;
		life.MaxHealth = life.Health = 6000f;
		life.Resistance = 2500f;
		life.ArmourFactor = 1.5f;
		life.DamageSmoke = def.Effects.FirstOrDefault( e => e.Part == "DamageSmoke" )?.Effect ?? "fx_tpp_smkmchbrk06_m1";
		life.BrokenSmoke = def.Effects.FirstOrDefault( e => e.Part == "BrokenSmoke" )?.Effect ?? "fx_tpp_smkmchbrk05_m2";
		var engineAt = rig is not null && rig.Points.TryGetValue( "CNP_CARA", out var cara ) ? cara.Position : new Vector3( 0f, 0f, lift + 0.4f * M );
		life.DamageSmokePoint = engineAt;
		life.BrokenSmokePoint = engineAt;
		// The enemy's comes with a Soviet pilot (mgsv_vehicle_crew); the D-Walker is the Diamond Dogs', crewed by nobody here
		life.CrewKind = Buddy ? null : "svs0";
		life.CrewSight = "walkerGear";
		life.DriverPose = MotionRoles.SitWalker;
		life.Crewed = Crewed;
	}

	/// <summary>The pilot's seat: CNP_ppos_a on the body, riding it as it moves. The pilot aims and fires too.</summary>
	void Seat( GameObject go, VehicleLoader.Rig rig, MgsvVehicleDrive drive, MgsvWalker walker, float lift )
	{
		var chair = go.AddComponent<BaseChair>();
		// Hands on the controls: the player's own weapon is put away (the game has no shooting from a seat)
		chair.AllowWeapons = false;
		var sit = new GameObject( go, true, "pilot sit" );
		if ( rig is not null && rig.PointBones.TryGetValue( "CNP_ppos_a", out var on ) )
		{
			walker.Pieces.Add( sit );
			walker.PieceBones.Add( on.Bone );
			walker.PiecePlaces.Add( new global::Transform( on.Offset - Vector3.Up * 4f ) );
		}
		else sit.LocalPosition = new Vector3( -0.35f * M, 0f, lift + 0.3f * M );
		var eye = new GameObject( sit, true, "eye" );
		eye.LocalPosition = new Vector3( 0f, 0f, 30f );
		chair.SeatPosition = sit;
		chair.EyePosition = eye;
		chair.SitPose = BaseChair.AnimatorSitPose.Chair;
		chair.TooltipTitle = "Pilot";
		chair.TooltipIcon = "smart_toy";
		chair.YawRange = new Vector2( -180f, 180f );
		var exitLeft = new GameObject( go, true, "exit left" );
		exitLeft.LocalPosition = new Vector3( 0f, 1.6f * M, 8f );
		var exitRight = new GameObject( go, true, "exit right" );
		exitRight.LocalPosition = new Vector3( 0f, -1.6f * M, 8f );
		var exitBack = new GameObject( go, true, "exit back" );
		exitBack.LocalPosition = new Vector3( -1.8f * M, 0f, 8f );
		chair.ExitPoints = new[] { exitLeft, exitRight, exitBack };
		drive.Seat = chair;
		drive.GunnerSeat = chair;
	}

	/// <summary>The gatling and the missile pod, both on the hip post, both on the primary trigger: the walker carries one (<see cref="MgsvWalker.Loadout"/>).</summary>
	void Guns( GameObject go, Dictionary<string, (GameObject Go, VehicleLoader.Rig Rig, Model Model)> mounts )
	{
		if ( mounts.TryGetValue( "gatling", out var gatling ) && mounts.TryGetValue( "gatling model", out var gatlingLook ) )
		{
			var bullet = Tables.Row( "bullet", "BL_mgm0_mgun0" );
			if ( bullet is not null && Tables.Damage.TryGetValue( Buddy ? "ATK_WalkerGear_MiniGun" : "ATK_mgm0_mgun0", out var attack ) )
			{
				var gun = go.AddComponent<MgsvVehicleGun>();
				gun.Title = Buddy ? "ATK_WalkerGear_MiniGun" : "ATK_mgm0_mgun0";
				gun.Slot = 0;
				go.GetComponent<MgsvWalker>( true ).Gatling = gun;
				gun.Pose = gatling.Go.AddComponent<MgsvVehiclePose>();
				gun.Mounted = gatlingLook.Go;
				gun.MountOffset = -Vector3.Up * ( gatling.Rig?.GroundOffset ?? 0f );
				gun.MuzzleLength = gatling.Rig is not null && gatling.Rig.Points.TryGetValue( "CNP_mzf", out var mzf ) ? mzf.Position.x : 28f;
				gun.Shell = false;
				gun.RoundSpeed = Number( bullet, 1 ) * M;
				gun.RoundGravity = Number( bullet, 3 ) * M;
				Attack( gun, attack );
				gun.MaxRange = 300f * M;
				gun.MinElevation = -35f;
				gun.MaxElevation = 45f;
				gun.TurnSpeed = 120f;
				gun.Interval = 0.07f;
				gun.Spread = 1.2f;
				gun.MuzzleFlash = "fx_tpp_mzfgg01_s0FG";
				gun.FireLoopEvent = "sfx_w_wkrg_mg_lp";
				gun.FireStopEvent = "stop_sfx_w_wkrg_mg_lp";
				gun.Crosshair = "UI_rtcl_mcn";
			}
		}
		if ( mounts.TryGetValue( "missiles", out var pod ) && mounts.TryGetValue( "missiles model", out var podLook ) )
		{
			var bullet = Tables.Row( "bullet", "BL_mgm0_ammo0" );
			if ( bullet is not null && Tables.Damage.TryGetValue( Buddy ? "ATK_WalkerGear_Missile" : "ATK_mgm0_ammo0", out var attack ) )
			{
				var gun = go.AddComponent<MgsvVehicleGun>();
				gun.Title = Buddy ? "ATK_WalkerGear_Missile" : "ATK_mgm0_ammo0";
				// On the same post as the gatling, carried instead of it: the primary trigger too
				gun.Slot = 0;
				go.GetComponent<MgsvWalker>( true ).Missiles = gun;
				gun.Pose = pod.Go.AddComponent<MgsvVehiclePose>();
				gun.Mounted = podLook.Go;
				gun.MountOffset = -Vector3.Up * ( pod.Rig?.GroundOffset ?? 0f );
				gun.MuzzleLength = pod.Rig is not null && pod.Rig.Points.TryGetValue( "CNP_MUZZLE_FLASH_A", out var tube ) ? tube.Position.x : 16f;
				gun.Shell = true;
				// The missile leaves slow and speeds up (12 to 50 m/s): it flies at its top speed here
				gun.RoundSpeed = MathF.Max( Number( bullet, 1 ), Number( bullet, 2 ) ) * M;
				gun.RoundGravity = Number( bullet, 3 ) * M;
				gun.BlastRadius = Text( bullet, 10 ) is { } blastId && Tables.Blasts.TryGetValue( blastId, out var blast ) ? Number( blast, 2 ) * M : 7.5f * M;
				Attack( gun, attack );
				gun.MaxRange = 300f * M;
				gun.MinElevation = -25f;
				gun.MaxElevation = 40f;
				gun.TurnSpeed = 90f;
				gun.Interval = 5f;
				gun.SalvoGap = 0.25f;
				// Four tubes: a salvo of four from its muzzle
				gun.Tubes = new List<string> { "A", "B", "C", "D" };
				gun.MuzzleFlash = "fx_tpp_mzfmsl02_s0MG";
				gun.TrailEffect = Effects.MgsvEffects.RocketTrail;
				gun.BlastEffect = Effects.MgsvEffects.RocketBlast;
				gun.Crosshair = "UI_rtcl_msil";
				gun.RoundScale = 0.1f;
			}
		}
	}

	internal static void Attack( MgsvVehicleGun gun, object[] attack )
	{
		gun.Lethal = Number( attack, 1 );
		int source = Array.FindIndex( attack, v => v is string text && text.StartsWith( "DAM_SOURCE_", StringComparison.Ordinal ) );
		gun.VehicleDamage = source >= 0 ? Number( attack, source + 1 ) : gun.Lethal * 0.2f;
		gun.VehicleImpact = source >= 0 ? Number( attack, source + 3 ) : Number( attack, 3 );
	}

	internal static float Number( object[] row, int i ) => row is not null && i < row.Length && row[i] is double d ? (float)d : 0f;
	internal static string Text( object[] row, int i ) => row is not null && i < row.Length && row[i] is string t && t.Length > 0 ? t : null;
}
