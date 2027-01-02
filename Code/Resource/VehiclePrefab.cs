using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;

namespace FoxEngine.Resource;

/// <summary>
/// The Phantom Pain's drivable vehicles (stage 6) on the spawn menu's Entities page, under the game: one per body the
/// game has (<see cref="VehicleCatalog"/>), named as the game names it, each driven by <see cref="MgsvVehicleDrive"/> (our
/// own, as the Halo mount has its own) on the vehicle's model (<see cref="VehicleLoader"/>), tuned from the game's numbers:
/// <list type="bullet">
/// <item>mass and centre of mass (.ph); each wheel's place, radius, suspension travel, spring and grip, the drive split
/// and the engine's torque curve (.veh); the top speeds and the gearing aren't in the files, so they're set by kind;</item>
/// <item>a seat at every CNP_ppos_* the model has: the one nearest the steering wheel drives, the rest ride;</item>
/// <item>its life (<see cref="MgsvVehicle"/>): body life and resistance as the game's executable has them (recorded by
/// the Metal Gear Wiki), damage smoke at its .parts' points, a wreck at the end.</item>
/// </list>
/// </summary>
internal sealed class VehiclePrefab( VehicleDef def, string modelPath ) : ResourceLoader<FoxMount>
{
	/// <summary>Life, resistance, armour factor, top speed (mph) and the game's name, by body.</summary>
	internal static readonly Dictionary<string, (string Title, float Life, float Resistance, float Armour, float TopMph)> Stats = new( StringComparer.OrdinalIgnoreCase )
	{
		["east_lv"] = ("ZaAZ-S84/4W", 2300f, 510f, 1f, 50f),
		["west_lv"] = ("APE T-41LV", 2300f, 510f, 1f, 55f),
		["east_trc"] = ("Zi-GRA 6T", 2300f, 2500f, 1f, 42f),
		["west_trc"] = ("BOAR-53CT", 2300f, 2500f, 1f, 42f),
		["east_wav"] = ("ZHUK BR-3", 2800f, 15300f, 1.75f, 45f),
		["east_wav_rocket"] = ("ZHUK RS-ZO", 2800f, 15300f, 1.75f, 45f),
		["west_wav_machinegun"] = ("STOUT IFV-SC", 2800f, 15300f, 1.75f, 45f),
		["west_wav_cannon"] = ("STOUT IFV-FS", 2800f, 15300f, 1.75f, 45f),
		["east_tnk"] = ("TT77 NOSOROG", 4500f, 20400f, 1.75f, 30f),
		["west_tnk"] = ("M84A MAGLOADER", 4500f, 20400f, 1.75f, 32f),
	};

	public static string ResourcePathOf( VehicleDef def ) => $"entities/vehicles/{def.Id}";

	/// <summary>Whether its riders sit in the open: the 4WDs and the trucks, not the APCs or tanks.</summary>
	internal static bool Open( VehicleDef def ) => def.Id.EndsWith( "_lv", StringComparison.OrdinalIgnoreCase ) || def.Id.EndsWith( "_trc", StringComparison.OrdinalIgnoreCase );

	/// <summary>Registers every vehicle's model and entity (The Phantom Pain); returns how many.</summary>
	internal static int Register( FoxMount mount, MountContext context, HashSet<string> taken )
	{
		List<VehicleDef> vehicles;
		try
		{
			vehicles = VehicleCatalog.Build( mount.Packages, path =>
			{
				if ( mount.Packages.TryGet( path, out var packaged ) ) return mount.Packages.Read( packaged );
				return mount.Files.TryGet( path, out var location ) ? location.Read() : null;
			} );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"{mount.LogName}: couldn't read the vehicles; none this time" );
			return 0;
		}
		int count = 0;
		foreach ( var def in vehicles )
		{
			foreach ( var problem in def.Problems.Take( 4 ) ) Log.Info( $"{mount.LogName}: vehicle {def.Id}: {problem}" );
			if ( def.ModelFile is null || def.Wheels.Count < 4 ) continue;
			string model = VehicleLoader.ResourcePathOf( def ), prefab = ResourcePathOf( def );
			if ( !taken.Add( model + ".vmdl" ) || !taken.Add( prefab + ".prefab" ) ) continue;
			context.Add( ResourceType.Model, model, new VehicleLoader( def ) { Flags = ResourceFlags.DeveloperOnly } );
			VehicleCollisionLoader.Register( mount, context, taken, model );
			// Turrets and launchers fitted on it: rigged models of their own, so their guns turn
			for ( int i = 0; i < def.Attachments.Count; i++ )
			{
				var part = def.Attachments[i];
				if ( part.ModelFile is null ) continue;
				var fitted = new VehicleDef { Id = $"{def.Id}_fit{i}", Code = def.Code, ModelFile = part.ModelFile, ConnectFile = part.ConnectFile };
				fitted.Weapons.AddRange( part.Weapons );
				string fittedPath = VehicleLoader.ResourcePathOf( fitted );
				if ( taken.Add( fittedPath + ".vmdl" ) ) context.Add( ResourceType.Model, fittedPath, new VehicleLoader( fitted ) { Flags = ResourceFlags.DeveloperOnly } );
				VehicleCollisionLoader.Register( mount, context, taken, fittedPath );
			}
			WeaponTables tables;
			lock ( WeaponModels.TablesByMount ) WeaponModels.TablesByMount.TryGetValue( mount.Ident, out tables );
			var loader = new VehiclePrefab( def, $"mount://{mount.Ident}/{model}.vmdl" ) { Tables = tables };
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, prefab, loader );
			RegisterCrewed( mount, context, taken, def, new VehiclePrefab( def, $"mount://{mount.Ident}/{model}.vmdl" ) { Tables = tables, Crewed = true } );
			count++;
		}
		return count + HeliPrefab.Register( mount, context, taken ) + WalkerPrefab.Register( mount, context, taken ) + HorsePrefab.Register( mount, context, taken )
			+ BattleGearPrefab.Register( mount, context, taken ) + EmplacementPrefab.Register( mount, context, taken );
	}

	/// <summary>
	/// The same vehicle again on the NPCs page, with a full crew of its army whatever mgsv_vehicle_crew says
	/// (<see cref="MgsvVehicle.Crewed"/>). <paramref name="loader"/> builds it.
	/// </summary>
	internal static void RegisterCrewed( FoxMount mount, MountContext context, HashSet<string> taken, VehicleDef def, ResourceLoader<FoxMount> loader )
	{
		string prefab = $"npcs/vehicles/{def.Id}";
		if ( !taken.Add( prefab + ".prefab" ) ) return;
		loader.Tags.Add( "npc" );
		context.Add( ResourceType.PrefabFile, prefab, loader );
		lock ( mount.CrewedVehicles ) mount.CrewedVehicles.Add( (def.Id, $"mount://{mount.Ident}/{prefab}.prefab") );
		mount.prefabIcons.Add( ($"mount://{mount.Ident}/{prefab}.prefab", $"mount://{mount.Ident}/{VehicleLoader.ResourcePathOf( def )}.vmdl") );
	}

	/// <summary>The NPCs page's entry: it spawns with its whole crew.</summary>
	internal bool Crewed { get; init; }

	/// <summary>The game's weapon tables (bullet, blast and attack rows for the guns); null: guns without numbers aren't fitted.</summary>
	internal WeaponTables Tables { get; init; }

	string Title => Stats.TryGetValue( def.Id, out var s ) ? s.Title : def.Id;

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", Crewed ? $"{Title} (crewed)" : Title )
			.WithMetadata( "Group", "Vehicles" ).WithMetadata( "Category", "Vehicles" ).WithMetadata( "PreviewModel", modelPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, Title ) { NetworkMode = NetworkMode.Object };
			var model = Model.Load( modelPath );
			if ( model is null || model.IsError ) Log.Warning( $"{Host.LogName}: vehicle {def.Id}: the model didn't load; it spawns nothing" );
			else Vehicle( go, model );
		}
		return builder.Create();
	}

	void Vehicle( GameObject go, Model model )
	{
		var rig = VehicleLoader.RigOf( model );
		const float m = SoldierSettings.Metre;
		var stats = Stats.TryGetValue( def.Id, out var known ) ? known : (def.Id, 2300f, 1000f, 1f, 40f);

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.BodyGroups = model.Parts.DefaultMask;
		renderer.CreateBoneObjects = false;
		renderer.UseAnimGraph = false;
		var pose = go.AddComponent<MgsvVehiclePose>();
		Colliders( go, rig, model, bodyPath: modelPath );
		var body = go.AddComponent<Rigidbody>();
		body.MassOverride = def.Mass > 0 ? def.Mass : 1000f;
		body.EnhancedCcd = true;
		body.EnableImpactDamage = true;

		// The game's centre of mass sits off its body box's centre
		var lift = new Vector3( 0, 0, rig?.GroundOffset ?? 0f );
		var centre = def.Boxes.Count > 0 ? Engine( FmdlCoordinates.Position( def.Boxes[0].Centre + def.CentreOfMass ) ) + lift : Vector3.Up * 30f;
		body.OverrideMassCenter = true;
		body.MassCenterOverride = centre;

		// The game's wheels on our own drive (as the Halo mount drives its own; the sandbox's buggy is a car only)
		var drive = go.AddComponent<MgsvVehicleDrive>();
		drive.Tracked = def.Tracked;
		float frontZ = def.Wheels.Max( w => w.Position.Z ), rearZ = def.Wheels.Min( w => w.Position.Z );
		float shares = def.Wheels.Sum( w => w.TorqueShare );
		foreach ( var wheel in def.Wheels )
		{
			var rest = rig is not null && rig.Bones.TryGetValue( wheel.Bone, out var at ) ? at : Engine( FmdlCoordinates.Position( wheel.Position ) ) + lift;
			float along = frontZ > rearZ ? ( wheel.Position.Z - rearZ ) / ( frontZ - rearZ ) : 0.5f;
			drive.Wheels.Add( new MgsvWheel
			{
				Bone = wheel.Bone,
				Rest = rest,
				Radius = wheel.Radius * m,
				Travel = wheel.SuspensionLength * m,
				Stiffness = wheel.MaxSuspensionForce,
				Grip = wheel.Friction,
				Drive = shares > 0f ? wheel.TorqueShare / shares : 0f,
				// The front third steers (the APCs' two front axles), the back half takes the handbrake
				Steers = along > 0.66f,
				Handbrake = along < 0.5f,
				Side = wheel.Position.X >= 0f ? 1f : -1f,
			} );
		}
		drive.CurveRpm = def.EngineRpm.ToList();
		drive.CurveTorque = def.EngineTorque.ToList();
		drive.TopSpeed = stats.Item5;
		drive.ReverseSpeed = MathF.Min( 15f, stats.Item5 * 0.4f );
		drive.Acceleration = Acceleration( def );
		drive.SteerLock = def.Tracked ? 0f : 35f;
		// Tyres and treads as the game has them: life, resistance, and how many flats slow it and stop it
		(drive.TyreLife, drive.TyreResistance, drive.SlowAt, drive.StopAt) = def.Id switch
		{
			_ when def.Tracked => (4500f, 20400f, 1, 1),
			_ when def.Id.EndsWith( "_lv", StringComparison.Ordinal ) => (1600f, 510f, 1, 2),
			_ when def.Id.EndsWith( "_trc", StringComparison.Ordinal ) => (2000f, 1020f, 1, 2),
			_ when def.Id.Contains( "_wav", StringComparison.Ordinal ) => (2800f, 7650f, 2, 4),
			_ => (0f, 510f, 1, 2),
		};
		// The steering wheel turns on the axis its rim's top hand (CNP_CHAND) leans away from
		if ( rig is not null && rig.Bones.ContainsKey( VehicleLoader.HandleBone ) )
		{
			drive.SteeringWheel = VehicleLoader.HandleBone;
			if ( rig.PointBones.TryGetValue( "CNP_CHAND", out var hand ) && hand.Offset.WithY( 0f ).Length > 0.5f )
				drive.SteeringAxis = new Vector3( hand.Offset.z, 0f, -hand.Offset.x ).Normal;
		}
		// The gunner's sight seen through in first person (hud_bino's vehicle layouts)
		drive.Sight = def.Code switch
		{
			"mbt" => "UI_wpscope_vehicle_mbt0_a",
			"nbt" => "UI_wpscope_vehicle_nbt0_a",
			"sav" => "UI_wpscope_vehicle_sav0_b",
			"wav" => "UI_wpscope_vehicle_wav0_b",
			_ => null,
		};

		// Seats: each CNP_ppos_*; the driver's is nearest the steering wheel
		var seats = rig?.Points.Where( p => p.Key.StartsWith( "CNP_ppos_", StringComparison.OrdinalIgnoreCase ) ).OrderBy( p => p.Key ).ToList() ?? new();
		var wheelAt = rig is not null && rig.Bones.TryGetValue( "SKL_001_HANDLE", out var h ) ? h : new Vector3( 30f, 15f, 40f );
		if ( seats.Count == 0 ) seats.Add( new( "CNP_ppos_driver", new global::Transform( wheelAt + new Vector3( -20f, 0f, -12f ), Rotation.Identity ) ) );
		var driverKey = seats.MinBy( s => s.Value.Position.Distance( wheelAt ) ).Key;
		var bounds = model.Bounds;
		var chairs = new List<BaseChair>();
		bool truck = def.Id.EndsWith( "_trc", StringComparison.OrdinalIgnoreCase );
		var posed = new List<(BaseChair Chair, string Pose)>();
		foreach ( var (key, place) in seats )
		{
			bool driver = key == driverKey;
			// The chair sits on its own seat (it counts whoever is below it as sitting in it): looking at the body picks
			// the seat nearest the look (MgsvVehicleSeats)
			var sit = new GameObject( go, true, ( driver ? "driver" : key ) + " sit" );
			sit.LocalTransform = new global::Transform( place.Position - Vector3.Up * 4f, Rotation.FromYaw( place.Rotation.Yaw() ) );
			var chair = sit.AddComponent<BaseChair>();
			// The driver's hands are on the controls (his weapon is put away). Passengers keep theirs out only where they
			// sit in the open (a jeep, a truck's bed), with nothing to shoot through inside an APC or tank (and a weapon in
			// hand there got in the way of getting out)
			chair.AllowWeapons = !driver && Open( def );
			// A seat on a turret's hatch turns with it
			if ( rig is not null && rig.PointBones.TryGetValue( key, out var seatOn ) && rig.Order.Count > 0 && !string.Equals( seatOn.Bone, rig.Order[0].Name, StringComparison.OrdinalIgnoreCase ) )
			{
				pose.Riders.Add( sit );
				pose.RiderBones.Add( seatOn.Bone );
				pose.RiderPlaces.Add( new global::Transform( sit.LocalPosition - rig.Bones[seatOn.Bone], sit.LocalRotation ) );
			}
			var eye = new GameObject( sit, true, "eye" );
			eye.LocalPosition = new Vector3( 0f, 0f, 30f );
			chair.SeatPosition = sit;
			chair.EyePosition = eye;
			chair.SitPose = BaseChair.AnimatorSitPose.Chair;
			chair.TooltipTitle = driver ? "Drive" : "Ride";
			chair.TooltipIcon = driver ? "directions_car" : "airline_seat_recline_normal";
			// Out on the seat's side, at the ground
			float side = place.Position.y >= bounds.Center.y ? 1f : -1f;
			var exit = new GameObject( go, true, ( driver ? "driver" : key ) + " exit" );
			exit.LocalPosition = new Vector3( place.Position.x, side * ( bounds.Extents.y + 30f ) + bounds.Center.y, 8f );
			var back = new GameObject( go, true, ( driver ? "driver" : key ) + " exit back" );
			back.LocalPosition = new Vector3( bounds.Mins.x - 40f, place.Position.y, 8f );
			chair.ExitPoints = new[] { exit, back };
			if ( driver ) drive.Seat = chair;
			else chairs.Add( chair );
			// How one sits there: beside the driver (a truck's cab has its own), or on a 4WD's sideways rear seats, the
			// left's and the right's
			if ( !driver )
				posed.Add( (chair, truck ? MotionRoles.SitTruckRide
					: MathF.Abs( place.Rotation.Yaw() ) > 45f ? ( place.Position.y >= 0f ? MotionRoles.SitRearLeft : MotionRoles.SitRearRight )
					: MotionRoles.SitRide) );
		}
		go.AddComponent<MgsvVehicleSeats>().Seats = chairs.Prepend( drive.Seat ).ToList();

		drive.CameraDistance = MathF.Max( 260f, bounds.Size.x * 1.5f );
		drive.CameraHeight = MathF.Max( 100f, bounds.Size.z * 1.4f );

		// Turrets and launchers that the game fits on (the APCs'), rigged, at the body's point (the ZHUK RS-ZO's rocket
		// pod has no turret: it only elevates)
		var poses = new List<MgsvVehiclePose> { pose };
		for ( int i = 0; i < def.Attachments.Count; i++ )
		{
			var part = def.Attachments[i];
			if ( part.ModelFile is null ) continue;
			var fittedDef = new VehicleDef { Id = $"{def.Id}_fit{i}", Code = def.Code };
			string partPath = $"mount://{Host.Ident}/{VehicleLoader.ResourcePathOf( fittedDef )}.vmdl";
			var partModel = Model.Load( partPath );
			if ( partModel is null || partModel.IsError ) continue;
			var place = rig is not null && part.BodyPoint is not null && rig.Points.TryGetValue( part.BodyPoint, out var p ) ? p : new global::Transform( Vector3.Up * ( rig?.GroundOffset ?? 0f ) );
			// Both models were raised to stand on their lowest point: the fitted one's own lift comes off again
			place = place.WithPosition( place.Position - Vector3.Up * ( VehicleLoader.RigOf( partModel )?.GroundOffset ?? 0f ) );
			var fitted = new GameObject( go, true, part.Name?.Split( '|' )[0] ?? "attachment" );
			fitted.LocalTransform = place;
			var look = fitted.AddComponent<SkinnedModelRenderer>();
			look.Model = partModel;
			look.BodyGroups = partModel.Parts.DefaultMask;
			look.UseAnimGraph = false;
			var fittedPose = fitted.AddComponent<MgsvVehiclePose>();
			Colliders( fitted, VehicleLoader.RigOf( partModel ), partModel, bodyPath: partPath );
			poses.Add( fittedPose );
		}
		Guns( go, poses );
		// The gunner sits nearest the primary gun's turret
		// (inactive ones too: the prefab is built in a disabled scene, where the default lookup finds nothing)
		var guns = go.Components.GetAll<MgsvVehicleGun>( FindMode.EverythingInSelf ).ToList();
		Log.Info( $"{Host.LogName}: {def.Id}: {guns.Count} guns ({string.Join( ", ", guns.Select( g => g.Title ) )})" );
		if ( guns.OrderBy( g => g.Slot ).FirstOrDefault() is { } primary && chairs.Count > 0 )
		{
			var pivot = primary.Pose.Rig is { } gunRig && ( primary.TurretBone ?? primary.BarrelBone ) is { } pivotBone && gunRig.Bones.TryGetValue( pivotBone, out var pv )
				? primary.Pose.GameObject.LocalTransform.PointToWorld( pv ) : bounds.Center;
			drive.GunnerSeat = chairs.MinBy( c => ( c.SeatPosition ?? c.GameObject ).LocalPosition.Distance( pivot ) );
		}
		// Armed, the driver looks all round through the gun's sight
		if ( guns.Count > 0 && drive.Seat is { } driverChair ) driverChair.YawRange = new Vector2( -180f, 180f );
		Sounds( go, model );
		Lights( go, rig, bounds );

		var life = go.AddComponent<MgsvVehicle>();
		life.DisplayName = Title;
		life.MaxHealth = life.Health = stats.Item2;
		life.Resistance = stats.Item3;
		life.ArmourFactor = stats.Item4;
		var smoke = def.Effects.FirstOrDefault( e => e.Part == "DamageSmoke" );
		var broken = def.Effects.FirstOrDefault( e => e.Part == "BrokenSmoke" );
		life.DamageSmoke = smoke?.Effect;
		life.DamageSmokePoint = Point( rig, smoke, bounds );
		life.BrokenSmoke = broken?.Effect;
		life.BrokenSmokePoint = Point( rig, broken, bounds );
		life.CrewKind = def.Id.StartsWith( "east", StringComparison.OrdinalIgnoreCase ) ? "svs0" : "pfs0";
		life.CrewSight = Open( def ) ? "vehicle" : "armoredVehicle";
		life.DriverPose = truck ? MotionRoles.SitTruck : MotionRoles.SitDrive;
		life.PosedSeats = posed.Select( p => p.Chair ).ToList();
		life.SeatPoses = posed.Select( p => p.Pose ).ToList();
		life.HidesCrew = !Open( def );
		life.Crewed = Crewed;
	}

	/// <summary>The body's sounds in the vehicle bank (Play_sfx_c_&lt;body&gt;_engine ...): its engine, its class's horn, the skid.</summary>
	void Sounds( GameObject go, Model model )
	{
		var sounds = go.AddComponent<MgsvVehicleSounds>();
		sounds.EngineEvent = $"Play_sfx_c_{def.Code}_engine";
		sounds.EngineStopEvent = $"Play_sfx_c_{def.Code}_engine_kill";
		sounds.HornEvent = def.Code switch { "plv" or "slv" => "Play_sfx_c_horn_lv", "nmt" or "smt" => "Play_sfx_c_horn_mt", _ => "Play_sfx_c_horn_av" };
		sounds.SkidEvent = def.Tracked ? null : "Play_sfx_c_lv_skid_l";
	}

	/// <summary>Headlights and tail lamps at the body's light points, its exhaust, with the .parts' effects.</summary>
	void Lights( GameObject go, VehicleLoader.Rig rig, BBox bounds )
	{
		var lights = go.AddComponent<MgsvVehicleLights>();
		const float m = SoldierSettings.Metre;
		foreach ( var (name, head) in new[] { ("CNP_light_l0", true), ("CNP_light_r0", true), ("CNP_light_l1", false), ("CNP_light_r1", false) } )
		{
			if ( rig is null || !rig.Points.TryGetValue( name, out var place ) ) continue;
			var lamp = new GameObject( go, true, name.Substring( 4 ) );
			lamp.LocalTransform = new global::Transform( place.Position, head ? Rotation.FromPitch( 4f ) : Rotation.FromYaw( 180f ) );
			if ( head )
			{
				var spot = lamp.AddComponent<SpotLight>();
				spot.Radius = 40f * m;
				spot.ConeOuter = 38f;
				spot.ConeInner = 22f;
				spot.LightColor = new Color( 1f, 0.93f, 0.78f ) * 1.6f;
				spot.Shadows = true;
				spot.Enabled = false;
				lights.Heads.Add( lamp );
			}
			else
			{
				var glow = lamp.AddComponent<PointLight>();
				glow.Radius = 2.5f * m;
				glow.LightColor = new Color( 1f, 0.05f, 0.02f );
				glow.Shadows = false;
				glow.Enabled = false;
				lights.Tails.Add( lamp );
			}
		}
		lights.HeadEffect = def.Effects.FirstOrDefault( e => e.Part == "HeadLightL" )?.Effect;
		lights.TailEffect = def.Effects.FirstOrDefault( e => e.Part == "TailLamp" )?.Effect;
		lights.BreakEffect = def.Effects.FirstOrDefault( e => e.Part == "BreakHeadLightL" )?.Effect;
		var exhaust = def.Effects.FirstOrDefault( e => e.Part == "ExhaustSmoke" );
		lights.ExhaustEffect = exhaust?.Effect;
		if ( exhaust is not null ) lights.ExhaustPoint = Point( rig, exhaust, bounds );
	}

	/// <summary>
	/// A gun per weapon the game fits (the body's and its attachments' lists name the same ones once), on whichever
	/// model has its bones, with its bullet, blast and attack rows. Primary fires the first, secondary the second.
	/// </summary>
	void Guns( GameObject go, List<MgsvVehiclePose> poses )
	{
		if ( Tables is null ) return;
		const float m = SoldierSettings.Metre;
		var weapons = def.Weapons.Concat( def.Attachments.SelectMany( a => a.Weapons ) )
			.GroupBy( w => (w.AttackId, w.OwnerPoint, w.TurretBone, w.BarrelBone) ).Select( g => g.First() ).ToList();
		int slot = 0;
		foreach ( var weapon in weapons )
		{
			if ( slot > 1 ) break;
			var bullet = Tables.Row( "bullet", weapon.BulletId );
			Tables.Damage.TryGetValue( weapon.AttackId ?? "", out var attack );
			if ( bullet is null || attack is null ) continue;
			// The model that turns it: the one with its turret bone, else its barrel bone
			var on = poses.FirstOrDefault( p => !string.IsNullOrEmpty( weapon.TurretBone ) && p.Rig is { } r && r.Bones.ContainsKey( weapon.TurretBone ) )
				?? poses.FirstOrDefault( p => !string.IsNullOrEmpty( weapon.BarrelBone ) && p.Rig is { } r && r.Bones.ContainsKey( weapon.BarrelBone ) );
			if ( on is null ) continue;
			var gun = go.AddComponent<MgsvVehicleGun>();
			gun.Title = weapon.AttackId;
			gun.Slot = slot++;
			gun.Pose = on;
			gun.TurretBone = on.Rig.Bones.ContainsKey( weapon.TurretBone ?? "" ) ? weapon.TurretBone : null;
			gun.BarrelBone = weapon.BarrelBone;
			gun.MinElevation = weapon.MinPitch.RadianToDegree();
			gun.MaxElevation = weapon.MaxPitch.RadianToDegree();
			gun.TurnSpeed = MathF.Max( weapon.TurnSpeed.RadianToDegree(), 5f );
			gun.Interval = MathF.Max( weapon.FireInterval, 0.05f );

			string type = Text( bullet, 9 );
			gun.Shell = type is "BULLET_TYPE_SHELL" or "BULLET_TYPE_BLAST";
			gun.RoundSpeed = Number( bullet, 1 ) * m;
			gun.RoundGravity = Number( bullet, 3 ) * m;
			gun.BlastRadius = Text( bullet, 10 ) is { } blastId && Tables.Blasts.TryGetValue( blastId, out var blast ) ? Number( blast, 2 ) * m : 0f;
			gun.Lethal = Number( attack, 1 );
			int source = Array.FindIndex( attack, v => v is string text && text.StartsWith( "DAM_SOURCE_", StringComparison.Ordinal ) );
			gun.VehicleDamage = source >= 0 ? Number( attack, source + 1 ) : gun.Lethal * 0.2f;
			gun.VehicleImpact = source >= 0 ? Number( attack, source + 3 ) : Number( attack, 3 );
			bool rocket = weapon.AttackId?.Contains( "Rocket", StringComparison.OrdinalIgnoreCase ) ?? false;
			bool cannon = gun.Shell && !rocket && type == "BULLET_TYPE_SHELL";
			gun.MaxRange = ( gun.Shell ? 600f : 400f ) * m;

			// The muzzle: a mounted gun's end, else the model's cannon point
			if ( !string.IsNullOrEmpty( weapon.ModelFile ) )
			{
				var mountedModel = Model.Load( $"mount://{Host.Ident}/{PropCatalog.ResourcePath( weapon.ModelFile )}.vmdl" );
				if ( mountedModel is { IsError: false } )
				{
					var mounted = new GameObject( go, true, "gun " + System.IO.Path.GetFileNameWithoutExtension( weapon.ModelFile ) );
					var look = mounted.AddComponent<ModelRenderer>();
					look.Model = mountedModel;
					look.BodyGroups = mountedModel.Parts.DefaultMask;
					gun.Mounted = mounted;
					gun.MuzzleLength = MathF.Max( mountedModel.Bounds.Maxs.x, 20f );
					if ( weapon.OwnerPoint is not null && on.Rig.Points.TryGetValue( weapon.OwnerPoint, out var owner ) && gun.TurretBone is not null )
						gun.MountOffset = owner.Position - on.Rig.Bones[gun.TurretBone];
				}
			}
			else
			{
				var points = on.Rig.PointBones.Keys.Where( k => k.StartsWith( "CNP_mzf", StringComparison.OrdinalIgnoreCase ) ).ToList();
				gun.MuzzlePoint = points.FirstOrDefault( k => k.Equals( "CNP_mzf_cann", StringComparison.OrdinalIgnoreCase ) )
					?? points.FirstOrDefault( k => !k.Contains( "coaxial", StringComparison.OrdinalIgnoreCase ) );
				gun.MuzzleLength = 60f;
				// A pod's tubes (CNP_AMMO_A ...): a salvo, one rocket a tube
				gun.Tubes = on.Rig.PointBones.Keys.Where( k => k.StartsWith( "CNP_AMMO_", StringComparison.OrdinalIgnoreCase ) ).OrderBy( k => k, StringComparer.Ordinal ).ToList();
			}

			// What the game's executable picks for these (the files name none): its nearest effects
			if ( rocket )
			{
				gun.MuzzleFlash = "fx_tpp_mzfrpg01_s0MG";
				gun.TrailEffect = Effects.MgsvEffects.RocketTrail;
				gun.BlastEffect = Effects.MgsvEffects.RocketBlast;
				gun.Crosshair = "UI_rtcl_msil";
				gun.RoundScale = 0.1f;
				// The ZHUK RS-ZO's pod has its own sight in hud_bino
				if ( def.Code == "sav" ) gun.Sight = "UI_wpscope_vehicle_sav0_wepn0";
			}
			else if ( cannon )
			{
				gun.MuzzleFlash = "fx_tpp_mzfmot00_s1MG";
				gun.BlastEffect = Effects.MgsvEffects.RocketBlast;
				gun.Crosshair = "UI_rtcl_gndr";
				gun.Recoil = 0.15f;
				gun.ShotEvent = "Play_sfx_c_cannon_fire";
				gun.ReloadEvent = "Play_sfx_c_cannon_reload";
			}
			else if ( gun.Shell )
			{
				gun.MuzzleFlash = Effects.MgsvEffects.UavLauncherFlash;
				gun.BlastEffect = Effects.MgsvEffects.UavExplosionSmall;
				gun.Crosshair = "UI_rtcl_mcn";
				gun.RoundScale = 0.04f;
				gun.ShotEvent = "Play_sfx_c_30mm_mg_fire";
			}
			else
			{
				gun.MuzzleFlash = "fx_tpp_mzfM2_s0FG";
				gun.Crosshair = "UI_rtcl_mcn";
				gun.ShotSound = "ar00";
				gun.Spread = 0.6f;
			}
			// The main turret whines as it turns (the cupola's makes no sound in the bank)
			if ( gun.Slot == 0 && gun.TurretBone is not null )
			{
				gun.TurnEvent = "Play_sfx_c_turret_rot_start_lp";
				gun.TurnStopEvent = "Play_sfx_c_turret_rot_stop";
			}
		}
	}

	/// <summary>
	/// What a vehicle's body collides as: its pieces' hulls and exact surface, from its bone-less collision model
	/// (<see cref="VehicleCollisionLoader"/>), when it has one; else its rig's boxes (<see cref="VehicleLoader.Rig.Boxes"/>:
	/// a walker's or the horse's body above the knees) as BoxColliders, the level ones on the object itself (so looking at
	/// it finds its seats), turned ones on children. A skinned model's own collision doesn't hold on a rigid body: the
	/// player walked through all but the seats' boxes.
	/// </summary>
	internal static void Colliders( GameObject go, VehicleLoader.Rig rig, Model model, string surface = "metal", string bodyPath = null )
	{
		if ( rig is { Hulls.Count: > 0 } && bodyPath is not null && bodyPath.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase ) )
		{
			var shape = Model.Load( VehicleCollisionLoader.ResourcePathOf( bodyPath[..^5] ) + ".vmdl" );
			if ( shape is { IsError: false } && shape.Physics?.Parts?.Count > 0 )
			{
				go.AddComponent<ModelCollider>().Model = shape;
				return;
			}
		}
		var boxes = rig?.Boxes is { Count: > 0 } known ? known : new List<(Vector3 Centre, Vector3 Extents, Rotation Turn)> { (model.Bounds.Center, model.Bounds.Extents, Rotation.Identity) };
		var material = Surface.FindByName( surface );
		int n = 0;
		foreach ( var (centre, extents, turn) in boxes )
		{
			bool level = turn.Angle() < 0.5f;
			var holder = level ? go : new GameObject( go, true, $"collision {n}" );
			if ( !level ) holder.LocalTransform = new global::Transform( centre, turn );
			var box = holder.AddComponent<BoxCollider>();
			box.Center = level ? centre : Vector3.Zero;
			box.Scale = extents * 2f;
			box.Surface = material;
			n++;
		}
	}

	static float Number( object[] row, int i ) => row is not null && i < row.Length && row[i] is double d ? (float)d : 0f;
	static string Text( object[] row, int i ) => row is not null && i < row.Length && row[i] is string t && t.Length > 0 ? t : null;

	/// <summary>
	/// Push at the engine's peak, m/s² (the gearing that turns the game's torque curve into it is in the executable, not
	/// the files): a light vehicle's brisk, a truck's and an APC's slower, a tank's slow.
	/// </summary>
	static float Acceleration( VehicleDef def ) => def.Tracked ? 2.2f : def.Mass <= 2000f ? 4f : def.Mass <= 10000f ? 2.4f : 2.6f;

	/// <summary>Where an effect's first point is (model space); the top of the body when unknown.</summary>
	static Vector3 Point( VehicleLoader.Rig rig, VehicleEffect effect, BBox bounds )
	{
		if ( effect is not null && rig is not null )
			foreach ( var (name, offset) in effect.Points )
				if ( rig.Points.TryGetValue( name, out var place ) ) return place.Position + Engine( FmdlCoordinates.Position( offset ) );
		return bounds.Center + Vector3.Up * bounds.Extents.z * 0.6f;
	}

	static Vector3 Engine( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );
}
