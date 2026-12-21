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
			var loader = new VehiclePrefab( def, $"mount://{mount.Ident}/{model}.vmdl" );
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, prefab, loader );
			count++;
		}
		return count;
	}

	string Title => Stats.TryGetValue( def.Id, out var s ) ? s.Title : def.Id;

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", Title )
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
		renderer.CreateBoneObjects = true;
		renderer.UseAnimGraph = false;
		var collider = go.AddComponent<ModelCollider>();
		collider.Model = model;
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

		// Seats: each CNP_ppos_*; the driver's is nearest the steering wheel
		var seats = rig?.Points.Where( p => p.Key.StartsWith( "CNP_ppos_", StringComparison.OrdinalIgnoreCase ) ).OrderBy( p => p.Key ).ToList() ?? new();
		var wheelAt = rig is not null && rig.Bones.TryGetValue( "SKL_001_HANDLE", out var h ) ? h : new Vector3( 30f, 15f, 40f );
		if ( seats.Count == 0 ) seats.Add( new( "CNP_ppos_driver", new global::Transform( wheelAt + new Vector3( -20f, 0f, -12f ), Rotation.Identity ) ) );
		var driverKey = seats.MinBy( s => s.Value.Position.Distance( wheelAt ) ).Key;
		var bounds = model.Bounds;
		foreach ( var (key, place) in seats )
		{
			bool driver = key == driverKey;
			var seatObject = driver ? go : new GameObject( go, true, "seat " + key.Substring( 9 ) );
			if ( !driver )
			{
				seatObject.LocalPosition = place.Position;
				var hit = seatObject.AddComponent<BoxCollider>();
				hit.Scale = new Vector3( 16f, 16f, 16f );
				hit.Center = Vector3.Up * 12f;
			}
			var chair = seatObject.AddComponent<BaseChair>();
			var sit = new GameObject( go, true, ( driver ? "driver" : key ) + " sit" );
			sit.LocalTransform = new global::Transform( place.Position - Vector3.Up * 4f, Rotation.FromYaw( place.Rotation.Yaw() ) );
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
		}

		drive.CameraDistance = MathF.Max( 260f, bounds.Size.x * 1.5f );
		drive.CameraHeight = MathF.Max( 100f, bounds.Size.z * 1.4f );

		// Turrets and launchers that the game fits on (the APCs'): their own models at the body's point, fixed for now
		foreach ( var part in def.Attachments )
		{
			if ( part.ModelFile is null ) continue;
			var place = rig is not null && part.BodyPoint is not null && rig.Points.TryGetValue( part.BodyPoint, out var p ) ? p : new global::Transform( Vector3.Up * bounds.Maxs.z );
			var fitted = new GameObject( go, true, part.Name ?? "attachment" );
			fitted.LocalTransform = place;
			var partModel = Model.Load( $"mount://{Host.Ident}/{PropCatalog.ResourcePath( part.ModelFile )}.vmdl" );
			if ( partModel is null || partModel.IsError ) continue;
			var look = fitted.AddComponent<ModelRenderer>();
			look.Model = partModel;
			look.BodyGroups = partModel.Parts.DefaultMask;
			fitted.AddComponent<ModelCollider>().Model = partModel;
		}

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
	}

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
