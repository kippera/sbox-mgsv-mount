using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;

namespace FoxEngine.Resource;

/// <summary>
/// The Phantom Pain's helicopters (stage 6) on the Entities page with the vehicles: the UTH-66 Blackfoot (the Pequod)
/// and the HP-48 Krokodil (<see cref="VehicleCatalog.Helicopters"/>), flown by <see cref="MgsvHeliFlight"/> through
/// <see cref="MgsvVehicleDrive"/> (seats, guns, sounds, lights, crew as on the ground).
/// <list type="bullet">
/// <item>The Blackfoot is put together as its TppHeli2Parameter has it: the body, the door guns' arms (uth0_arms0/1) with
/// a minigun (uth0_mgun0) at each, and the stub wings (uth0_wepn0) with a rocket pod (uth0_rckt0) at each of their four
/// stations; its searchlight is the wings'. The pilot flies from the right-hand seat; eight more ride.</item>
/// <item>The Krokodil's chain gun turns under its nose (SKL_001_GUNBASE, SKL_002_GUN, CNP_mzf); its rocket pods are part of
/// its body (CNP_MUZZLE_FLASH_LL ...). The game seats its pilot and gunner by animation, so their seats here are placed
/// by hand in the canopies; five ride in the cabin. A soldier crews its gun (mgsv_vehicle_crew).</item>
/// <item>Their guns are the game's rows: BL_HeliChainGun with ATK_HeliMiniGun (the Blackfoot's) or ATK_HeliChainGun
/// (the Krokodil's), and the H-rockets BL/ATK_uth0_ammo1 with their 7.5 m blast.</item>
/// <item>Life and resistance as the game's executable has them (the Metal Gear Wiki's figures): 5600 and 9000 for the
/// Blackfoot, 2800 and 6000 for the Krokodil.</item>
/// <item>Sounds: the rotor (sfx_m_heli_rotate_int), the minigun's loop and its run-down, the flares; the downwash's
/// effect brings the wind. No outside engine event could be found by name in the banks.</item>
/// </list>
/// </summary>
internal sealed class HeliPrefab( VehicleDef def, string modelPath ) : ResourceLoader<FoxMount>
{
	/// <summary>The game's name, life, resistance, mass (kg, the files have none) and top speed (mph), by body.</summary>
	static readonly Dictionary<string, (string Title, float Life, float Resistance, float Mass, float TopMph)> Stats = new( StringComparer.OrdinalIgnoreCase )
	{
		["support_heli"] = ("UTH-66 BLACKFOOT", 5600f, 9000f, 7000f, 120f),
		["enemy_heli"] = ("HP-48 KROKODIL", 2800f, 6000f, 8500f, 135f),
	};

	/// <summary>The Blackfoot's pieces: id, model, connection points.</summary>
	static readonly (string Id, string Model)[] Pieces =
	{
		("arml", "/Assets/tpp/mecha/uth/Scenes/uth0_arms0_def"),
		("armr", "/Assets/tpp/mecha/uth/Scenes/uth0_arms1_def"),
		("mgun", "/Assets/tpp/mecha/uth/Scenes/uth0_mgun0_def"),
		("wing", "/Assets/tpp/mecha/uth/Scenes/uth0_wepn0_def"),
		("rockets", "/Assets/tpp/mecha/uth/Scenes/uth0_rckt0_def"),
	};

	/// <summary>
	/// The Blackfoot's cabin and cockpit as the game draws them from inside (uth0_intr0: seats, consoles, the cockpit's
	/// instruments), modelled in place on the body, less the meshes the body already draws (<see cref="MeshOverlap"/>).
	/// </summary>
	const string Interior = "/Assets/tpp/mecha/uth/Scenes/uth0_intr0_def.fmdl";

	static string InteriorPathOf( VehicleDef body ) => $"entities/vehicles/{body.Id}_interior";

	/// <summary>
	/// The Blackfoot's cabin doors (SKL_014_LDOORL/R, shut in the model): open, slid aft by their length along the
	/// fuselage and out past its skin (72 in back, 3.5 in out clears it everywhere).
	/// </summary>
	static readonly (string Bone, Vector3 Open)[] CabinDoors =
	{
		("SKL_014_LDOORL", new Vector3( -72f, 3.5f, 0f )),
		("SKL_015_LDOORR", new Vector3( -72f, -3.5f, 0f )),
	};

	static VehicleDef PieceDef( VehicleDef body, string id, string model ) =>
		new() { Id = $"{body.Id}_{id}", Code = body.Code, ModelFile = model + ".fmdl", ConnectFile = model + ".fcnp" };

	public static string ResourcePathOf( VehicleDef def ) => $"entities/vehicles/{def.Id}";

	/// <summary>Registers the helicopters' models and entities; returns how many.</summary>
	internal static int Register( FoxMount mount, MountContext context, HashSet<string> taken )
	{
		List<VehicleDef> helis;
		try
		{
			helis = VehicleCatalog.Helicopters( path =>
			{
				if ( mount.Packages.TryGet( path, out var packaged ) ) return mount.Packages.Read( packaged );
				return mount.Files.TryGet( path, out var location ) ? location.Read() : null;
			} );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"{mount.LogName}: couldn't read the helicopters; none this time" );
			return 0;
		}
		int count = 0;
		foreach ( var def in helis )
		{
			foreach ( var problem in def.Problems.Take( 4 ) ) Log.Info( $"{mount.LogName}: helicopter {def.Id}: {problem}" );
			def.Mass = Stats.TryGetValue( def.Id, out var stats ) ? stats.Mass : 7000f;
			string model = VehicleLoader.ResourcePathOf( def ), prefab = ResourcePathOf( def );
			if ( !taken.Add( model + ".vmdl" ) || !taken.Add( prefab + ".prefab" ) ) continue;
			context.Add( ResourceType.Model, model, new VehicleLoader( def ) { Flags = ResourceFlags.DeveloperOnly } );
			VehicleCollisionLoader.Register( mount, context, taken, model );
			if ( def.Code == "uth" )
				foreach ( var (id, file) in Pieces )
				{
					var piece = PieceDef( def, id, file );
					string path = VehicleLoader.ResourcePathOf( piece );
					if ( taken.Add( path + ".vmdl" ) ) context.Add( ResourceType.Model, path, new VehicleLoader( piece ) { Flags = ResourceFlags.DeveloperOnly } );
				}
			if ( def.Code == "uth" && mount.Packages.TryGet( Interior, out var inside ) && mount.Packages.TryGet( def.ModelFile, out var bodyFile )
				&& taken.Add( InteriorPathOf( def ) + ".vmdl" ) )
				context.Add( ResourceType.Model, InteriorPathOf( def ), new PropLoader( inside )
				{
					Flags = ResourceFlags.DeveloperOnly,
					LeaveOut = _ => MeshOverlap.DrawnBy( FmdlFile.Read( mount.Packages.ReadMemory( bodyFile ).Span, FoxMount.ModelNames ) ),
				} );
			WeaponTables tables;
			lock ( WeaponModels.TablesByMount ) WeaponModels.TablesByMount.TryGetValue( mount.Ident, out tables );
			var loader = new HeliPrefab( def, $"mount://{mount.Ident}/{model}.vmdl" ) { Tables = tables };
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, prefab, loader );
			if ( def.Code != "uth" )
				VehiclePrefab.RegisterCrewed( mount, context, taken, def, new HeliPrefab( def, $"mount://{mount.Ident}/{model}.vmdl" ) { Tables = tables, Crewed = true } );
			count++;
		}
		return count;
	}

	internal WeaponTables Tables { get; init; }

	/// <summary>The NPCs page's entry: it spawns with its whole crew.</summary>
	internal bool Crewed { get; init; }

	string Title => Stats.TryGetValue( def.Id, out var s ) ? s.Title : def.Id;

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
			if ( model is null || model.IsError ) Log.Warning( $"{Host.LogName}: helicopter {def.Id}: the model didn't load; it spawns nothing" );
			else Helicopter( go, model );
		}
		return builder.Create();
	}

	/// <summary>A piece's model, rig and the lift its build stood it on (0 when it didn't load).</summary>
	(Model Model, VehicleLoader.Rig Rig) Piece( string id )
	{
		var file = Pieces.First( p => p.Id == id ).Model;
		var m = Model.Load( $"mount://{Host.Ident}/{VehicleLoader.ResourcePathOf( PieceDef( def, id, file ) )}.vmdl" );
		return m is null || m.IsError ? (null, null) : (m, VehicleLoader.RigOf( m ));
	}

	/// <summary>A piece modelled where it sits on the body (the arms, the wings): a rigged child, lifted as the body was.</summary>
	(GameObject Go, MgsvVehiclePose Pose) Fit( GameObject parent, string name, Model model, VehicleLoader.Rig rig, global::Transform place )
	{
		var fitted = new GameObject( parent, true, name );
		fitted.LocalTransform = place.WithPosition( place.Position - Vector3.Up * ( rig?.GroundOffset ?? 0f ) );
		var look = fitted.AddComponent<SkinnedModelRenderer>();
		look.Model = model;
		look.BodyGroups = model.Parts.DefaultMask;
		look.UseAnimGraph = false;
		look.CreateBoneObjects = false;
		return (fitted, fitted.AddComponent<MgsvVehiclePose>());
	}

	void Helicopter( GameObject go, Model model )
	{
		var rig = VehicleLoader.RigOf( model );
		var stats = Stats.TryGetValue( def.Id, out var known ) ? known : (def.Id, 2800f, 6000f, 7000f, 120f);
		float lift = rig?.GroundOffset ?? 0f;
		bool uth = def.Code == "uth";

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.BodyGroups = model.Parts.DefaultMask;
		renderer.CreateBoneObjects = false;
		renderer.UseAnimGraph = false;
		var pose = go.AddComponent<MgsvVehiclePose>();
		VehiclePrefab.Colliders( go, VehicleLoader.RigOf( model ), model, bodyPath: modelPath );
		var body = go.AddComponent<Rigidbody>();
		body.MassOverride = stats.Item4;
		body.EnhancedCcd = true;
		body.EnableImpactDamage = true;
		// Under the rotor hub, low: it hangs from the rotor
		var hub = rig is not null && rig.Points.TryGetValue( "CNP_roter_f", out var hubPlace ) ? hubPlace.Position : new Vector3( 0f, 0f, lift );
		body.OverrideMassCenter = true;
		body.MassCenterOverride = new Vector3( hub.x, 0f, 1.3f * M );

		var drive = go.AddComponent<MgsvVehicleDrive>();
		var flight = go.AddComponent<MgsvHeliFlight>();
		flight.TopSpeed = stats.Item5;
		flight.ClimbRate = uth ? 10f : 9f;
		flight.TurnRate = uth ? 55f : 50f;
		flight.MaxTilt = uth ? 22f : 24f;
		flight.MainRotor = def.Rotors.ElementAtOrDefault( 0 );
		flight.TailRotors = def.Rotors.Skip( 1 ).ToList();
		// Each rotor turns about its blur effect's point's forward (CNP_roter_f / CNP_roter_b)
		if ( rig is not null && rig.Points.TryGetValue( "CNP_roter_f", out var mainPoint ) ) flight.MainAxis = mainPoint.Rotation.Forward;
		if ( rig is not null && rig.Points.TryGetValue( "CNP_roter_b", out var tailPoint ) ) flight.TailAxis = tailPoint.Rotation.Forward;
		flight.Downwash = "fx_tpp_mchuthdnwblr04_s5MG";
		if ( uth )
		{
			flight.FlareEffect = "fx_tpp_smkflr01_m1";
			flight.FlareEvent = "sfx_m_heli_flare";
		}
		flight.FlarePoint = new Vector3( 0f, 0f, 0.6f * M );
		Lamps( go, rig, flight );

		var bounds = model.Bounds;
		drive.CameraDistance = 15f * M;
		drive.CameraHeight = 4.5f * M;

		// The Blackfoot's pieces: door gun arms, their miniguns, the wings and their rocket pods
		var guns = new List<(GameObject Go, MgsvVehiclePose Pose, string Arm)>();
		var pods = new List<MgsvVehiclePose>();
		GameObject wing = null;
		VehicleLoader.Rig wingRig = null;
		if ( uth )
		{
			var bodyPlace = new global::Transform( Vector3.Up * lift );
			foreach ( var arm in new[] { "arml", "armr" } )
			{
				var (armModel, armRig) = Piece( arm );
				if ( armModel is null ) continue;
				var fitted = Fit( go, arm == "arml" ? "door gun arm left" : "door gun arm right", armModel, armRig, bodyPlace );
				guns.Add( (fitted.Go, fitted.Pose, arm) );
			}
			var (wingModel, wr) = Piece( "wing" );
			if ( wingModel is not null )
			{
				wing = Fit( go, "stub wings", wingModel, wr, bodyPlace ).Go;
				wingRig = wr;
				var (podModel, podRig) = Piece( "rockets" );
				if ( podModel is not null && wingRig is not null )
					foreach ( var station in new[] { "CNP_WEAPON_L_A", "CNP_WEAPON_L_B", "CNP_WEAPON_R_C", "CNP_WEAPON_R_D" } )
						if ( wingRig.Points.TryGetValue( station, out var at ) )
							pods.Add( Fit( go, "rocket pod " + station.Substring( 11 ), podModel, podRig, wing.LocalTransform.ToWorld( at ) ).Pose );
			}
		}

		if ( uth )
		{
			// The cabin and cockpit inside, where the body was lifted to
			var inside = Model.Load( $"mount://{Host.Ident}/{InteriorPathOf( def )}.vmdl" );
			if ( inside is { IsError: false } )
			{
				var cabin = new GameObject( go, true, "interior" );
				cabin.LocalPosition = Vector3.Up * lift;
				cabin.AddComponent<ModelRenderer>().Model = inside;
			}
			foreach ( var (bone, open) in CabinDoors )
				if ( rig is not null && rig.Bones.ContainsKey( bone ) )
				{
					flight.Doors.Add( bone );
					flight.DoorShifts.Add( open );
				}
		}

		Seats( go, rig, drive, lift );
		if ( Tables is not null )
		{
			if ( uth ) BlackfootGuns( go, guns, pods );
			else KrokodilGuns( go, pose );
		}
		// (inactive ones too: the prefab is built in a disabled scene)
		var primary = go.Components.GetAll<MgsvVehicleGun>( FindMode.EverythingInSelf ).OrderBy( g => g.Slot ).FirstOrDefault();
		if ( primary is not null && drive.Seat is { } pilot ) pilot.YawRange = new Vector2( -180f, 180f );

		var sounds = go.AddComponent<MgsvVehicleSounds>();
		sounds.EngineEvent = "sfx_m_heli_rotate_int";
		sounds.Rotor = true;
		sounds.EngineDistance = 300f;

		// The searchlight: under the Blackfoot's nose on its wings, the Krokodil's at its chin (flashlight)
		var lights = go.AddComponent<MgsvVehicleLights>();
		Vector3? spotAt = null;
		if ( wing is not null && wingRig is not null && wingRig.Points.TryGetValue( "CNP_FRONTLIGHT", out var front ) ) spotAt = wing.LocalTransform.PointToWorld( front.Position );
		else if ( rig is not null && rig.Points.TryGetValue( "CNP_hlight", out var chin ) ) spotAt = chin.Position;
		if ( spotAt is { } spotPlace )
		{
			var lamp = new GameObject( go, true, "searchlight" );
			lamp.LocalTransform = new global::Transform( spotPlace, Rotation.FromPitch( 25f ) );
			var spot = lamp.AddComponent<SpotLight>();
			spot.Radius = 150f * M;
			spot.ConeOuter = 16f;
			spot.ConeInner = 8f;
			spot.LightColor = new Color( 1f, 0.97f, 0.9f ) * 3f;
			spot.Shadows = true;
			spot.Enabled = false;
			lights.Heads.Add( lamp );
			lights.HeadEffect = "fx_tpp_flrmchsrclgt01_m5MG";
		}
		var exhaust = def.Effects.FirstOrDefault( e => e.Part == "ExhaustSmoke" );
		lights.ExhaustEffect = exhaust?.Effect;
		if ( exhaust is not null && rig is not null && exhaust.Points.Count > 0 && rig.Points.TryGetValue( exhaust.Points[0].Point, out var pipe ) ) lights.ExhaustPoint = pipe.Position;

		var life = go.AddComponent<MgsvVehicle>();
		life.DisplayName = Title;
		life.MaxHealth = life.Health = stats.Item2;
		life.Resistance = stats.Item3;
		life.ArmourFactor = 1f;
		life.DamageSmoke = "fx_tpp_smkmchbrk06_m1";
		life.BrokenSmoke = "fx_tpp_smkmchbrk05_m2";
		var engineAt = rig is not null && ( rig.Points.TryGetValue( "CNP_smo_lf", out var smoke ) || rig.Points.TryGetValue( "CNP_smo_l", out smoke ) ) ? smoke.Position : hub - Vector3.Up * 1f * M;
		life.DamageSmokePoint = engineAt;
		life.BrokenSmokePoint = engineAt;
		// The Krokodil comes with a Soviet gunner; the Pequod is the Diamond Dogs', crewed by nobody here
		life.CrewKind = uth ? null : "svs0";
		life.CrewSight = "armoredVehicle";
		// The Krokodil's body has its two pilots modelled in the cockpit
		life.HidesCrew = !uth;
		// The Blackfoot's open cabin: everyone, the pilot too (the game has no pilot's loop), sits as Snake does in it
		if ( uth ) life.DriverPose = MotionRoles.SitHeli;
		if ( uth && go.GetComponent<MgsvVehicleSeats>() is { } seated )
		{
			life.PosedSeats = seated.Seats.Where( c => c.IsValid() ).ToList();
			life.SeatPoses = life.PosedSeats.Select( _ => MotionRoles.SitHeli ).ToList();
		}
		life.Crewed = Crewed;
	}

	/// <summary>The position lights: the .parts' PositionLight effects at their points (each brings its own light and blink).</summary>
	void Lamps( GameObject go, VehicleLoader.Rig rig, MgsvHeliFlight flight )
	{
		if ( rig is null ) return;
		foreach ( var effect in def.Effects.Where( e => e.Part.StartsWith( "PositionLight", StringComparison.Ordinal ) ) )
			foreach ( var (point, offset) in effect.Points )
				if ( rig.Points.TryGetValue( point, out var place ) )
				{
					flight.LampEffects.Add( effect.Effect );
					flight.LampPoints.Add( place.Position + new Vector3( offset.Z, offset.X, offset.Y ) * M );
				}
	}

	/// <summary>
	/// Seats: the Blackfoot's CNP_pos_* (the pilot on the right, CNP_pos_psr), the Krokodil's pilot and gunner in its two
	/// canopies (placed by hand) and its cabin's CNP_pos_r*. The gunner's seat crews the guns.
	/// </summary>
	void Seats( GameObject go, VehicleLoader.Rig rig, MgsvVehicleDrive drive, float lift )
	{
		var seats = new List<(string Name, global::Transform Place)>();
		string pilotSeat, gunnerSeat;
		if ( def.Code == "uth" )
		{
			foreach ( var name in new[] { "CNP_pos_psr", "CNP_pos_psl", "CNP_pos_mfl", "CNP_pos_mfr", "CNP_pos_mrl", "CNP_pos_mrr", "CNP_pos_rsl", "CNP_pos_rsm", "CNP_pos_rsr" } )
				if ( rig is not null && rig.Points.TryGetValue( name, out var place ) ) seats.Add( (name, place) );
			pilotSeat = "CNP_pos_psr";
			gunnerSeat = "CNP_pos_mfl";
		}
		else
		{
			// Fox places (metres: X left, Y up, Z ahead), the canopies' floors judged from the model
			seats.Add( ("pilot", new global::Transform( Fox( 0f, -2.25f, 3.5f, lift ) )) );
			seats.Add( ("gunner", new global::Transform( Fox( 0f, -2.6f, 4.8f, lift ) )) );
			foreach ( var name in new[] { "CNP_pos_rfl", "CNP_pos_rfr", "CNP_pos_rbl", "CNP_pos_rbr", "CNP_pos_rsm" } )
				if ( rig is not null && rig.Points.TryGetValue( name, out var place ) ) seats.Add( (name, place) );
			pilotSeat = "pilot";
			gunnerSeat = "gunner";
		}
		var allSeats = new List<BaseChair>();
		foreach ( var (key, place) in seats )
		{
			bool pilot = key == pilotSeat;
			string label = key.StartsWith( "CNP_pos_", StringComparison.Ordinal ) ? key.Substring( 8 ) : key;
			// The chair sits on its own seat; looking at the body picks the seat nearest the look (MgsvVehicleSeats)
			var sit = new GameObject( go, true, label + " sit" );
			sit.LocalTransform = new global::Transform( place.Position - Vector3.Up * 4f, Rotation.FromYaw( place.Rotation.Yaw() ) );
			var chair = sit.AddComponent<BaseChair>();
			// The pilot's hands are on the controls (his weapon is put away); passengers keep theirs out in the Blackfoot's
			// open cabin, not the Krokodil's closed one
			chair.AllowWeapons = !pilot && def.Code == "uth";
			allSeats.Add( chair );
			var eye = new GameObject( sit, true, "eye" );
			eye.LocalPosition = new Vector3( 0f, 0f, 30f );
			chair.SeatPosition = sit;
			chair.EyePosition = eye;
			chair.SitPose = BaseChair.AnimatorSitPose.Chair;
			chair.TooltipTitle = pilot ? "Fly" : "Ride";
			chair.TooltipIcon = pilot ? "flight" : "airline_seat_recline_normal";
			// Out the door on the seat's side, on the ground; or out the back
			float side = place.Position.y >= 0f ? 1f : -1f;
			var exit = new GameObject( go, true, label + " exit" );
			exit.LocalPosition = new Vector3( place.Position.x, side * 2.2f * M, 8f );
			var back = new GameObject( go, true, label + " exit other side" );
			back.LocalPosition = new Vector3( place.Position.x, -side * 2.2f * M, 8f );
			chair.ExitPoints = new[] { exit, back };
			if ( pilot ) drive.Seat = chair;
			else if ( key == gunnerSeat ) drive.GunnerSeat = chair;
		}
		go.AddComponent<MgsvVehicleSeats>().Seats = allSeats;
	}

	static Vector3 Fox( float x, float y, float z, float lift ) => new Vector3( z, x, y ) * M + Vector3.Up * lift;

	/// <summary>The Blackfoot: a minigun at each door, firing on its side of the cabin (primary); a rocket pod at each wing station (secondary).</summary>
	void BlackfootGuns( GameObject go, List<(GameObject Go, MgsvVehiclePose Pose, string Arm)> arms, List<MgsvVehiclePose> pods )
	{
		var (mgunModel, mgunRig) = Piece( "mgun" );
		foreach ( var (armGo, armPose, arm) in arms )
		{
			if ( armPose.Rig is not { } armRig || !armRig.Bones.ContainsKey( "SKL_005_ARM_E" ) ) continue;
			var gun = Bullets( go, "ATK_HeliMiniGun", 0 );
			if ( gun is null ) return;
			gun.Pose = armPose;
			gun.TurretBone = "SKL_005_ARM_E";
			bool left = arm == "arml";
			gun.YawRange = left ? new Vector2( -15f, 170f ) : new Vector2( -170f, 15f );
			gun.MinElevation = -60f;
			gun.MaxElevation = 25f;
			gun.TurnSpeed = 140f;
			gun.Interval = 0.06f;
			gun.Spread = 0.9f;
			gun.MuzzleFlash = "fx_tpp_mzfgg01_s0FG";
			gun.FireLoopEvent = "sfx_m_heli_minigun_fire";
			gun.FireStopEvent = "stop_sfx_m_heli_minigun_fire";
			if ( mgunModel is not null )
			{
				var mounted = new GameObject( go, true, left ? "minigun left" : "minigun right" );
				var look = mounted.AddComponent<SkinnedModelRenderer>();
				look.Model = mgunModel;
				look.BodyGroups = mgunModel.Parts.DefaultMask;
				look.UseAnimGraph = false;
				gun.Mounted = mounted;
				// It hangs from the arm's end by its own root, lifted as it was built; its muzzle is CNP_MUZZLE_FLASH's reach
				gun.MountOffset = -Vector3.Up * ( mgunRig?.GroundOffset ?? 0f );
				gun.MuzzleLength = mgunRig is not null && mgunRig.Points.TryGetValue( "CNP_MUZZLE_FLASH", out var muzzle ) ? muzzle.Position.x : 30f;
			}
		}
		foreach ( var pod in pods )
		{
			if ( pod.Rig is not { } podRig ) continue;
			var gun = Rockets( go, 1 );
			if ( gun is null ) return;
			gun.Pose = pod;
			gun.Tubes = podRig.PointBones.Keys.Where( k => k.StartsWith( "CNP_MUZZLE_FLASH", StringComparison.OrdinalIgnoreCase ) ).OrderBy( k => k.Length ).ThenBy( k => k, StringComparer.Ordinal ).ToList();
			gun.MuzzlePoint = gun.Tubes.FirstOrDefault();
		}
	}

	/// <summary>The Krokodil: its chin chain gun (primary), its rocket pods (secondary).</summary>
	void KrokodilGuns( GameObject go, MgsvVehiclePose pose )
	{
		var gun = Bullets( go, "ATK_HeliChainGun", 0 );
		if ( gun is null ) return;
		gun.Pose = pose;
		gun.TurretBone = "SKL_001_GUNBASE";
		gun.BarrelBone = "SKL_002_GUN";
		gun.MuzzlePoint = "CNP_mzf";
		gun.MinElevation = -60f;
		gun.MaxElevation = 15f;
		gun.TurnSpeed = 90f;
		gun.Interval = 0.1f;
		gun.Spread = 0.5f;
		gun.MuzzleFlash = def.Effects.FirstOrDefault( e => e.Part == "MuzzleFlash" )?.Effect ?? "fx_tpp_mzfM2_s0FG";
		gun.ShotSound = "mg03";
		var rockets = Rockets( go, 1 );
		if ( rockets is null ) return;
		rockets.Pose = pose;
		rockets.Tubes = new List<string> { "CNP_MUZZLE_FLASH_LL", "CNP_MUZZLE_FLASH_RR", "CNP_MUZZLE_FLASH_LR", "CNP_MUZZLE_FLASH_RL" };
		rockets.MuzzlePoint = rockets.Tubes[0];
	}

	/// <summary>A gun of the helicopters' chain gun bullet (BL_HeliChainGun) with an attack row.</summary>
	MgsvVehicleGun Bullets( GameObject go, string attackId, int slot )
	{
		var bullet = Tables.Row( "bullet", "BL_HeliChainGun" );
		if ( bullet is null || !Tables.Damage.TryGetValue( attackId, out var attack ) ) return null;
		var gun = go.AddComponent<MgsvVehicleGun>();
		gun.Title = attackId;
		gun.Slot = slot;
		gun.Shell = false;
		gun.RoundSpeed = Number( bullet, 1 ) * M;
		gun.RoundGravity = Number( bullet, 3 ) * M;
		Attack( gun, attack );
		gun.MaxRange = 400f * M;
		gun.Crosshair = "UI_rtcl_mcn";
		return gun;
	}

	/// <summary>A rocket pod: the H-rocket (BL/ATK_uth0_ammo1), its blast, a salvo a pull.</summary>
	MgsvVehicleGun Rockets( GameObject go, int slot )
	{
		var bullet = Tables.Row( "bullet", "BL_uth0_ammo1" );
		if ( bullet is null || !Tables.Damage.TryGetValue( "ATK_uth0_ammo1", out var attack ) ) return null;
		var gun = go.AddComponent<MgsvVehicleGun>();
		gun.Title = "ATK_uth0_ammo1";
		gun.Slot = slot;
		gun.Shell = true;
		gun.RoundSpeed = Number( bullet, 1 ) * M;
		gun.RoundGravity = Number( bullet, 3 ) * M;
		gun.BlastRadius = Text( bullet, 10 ) is { } blastId && Tables.Blasts.TryGetValue( blastId, out var blast ) ? Number( blast, 2 ) * M : 7.5f * M;
		Attack( gun, attack );
		gun.MaxRange = 600f * M;
		gun.Interval = 6f;
		gun.SalvoGap = 0.15f;
		gun.MuzzleFlash = "fx_tpp_mzfrpg01_s0MG";
		gun.TrailEffect = Effects.MgsvEffects.RocketTrail;
		gun.BlastEffect = Effects.MgsvEffects.RocketBlast;
		gun.Crosshair = "UI_rtcl_msil";
		gun.RoundScale = 0.1f;
		gun.MinElevation = 0f;
		gun.MaxElevation = 0f;
		return gun;
	}

	/// <summary>The attack row's lethal damage to people and its vehicle damage and impact (the columns after DAM_SOURCE_*).</summary>
	static void Attack( MgsvVehicleGun gun, object[] attack )
	{
		gun.Lethal = Number( attack, 1 );
		int source = Array.FindIndex( attack, v => v is string text && text.StartsWith( "DAM_SOURCE_", StringComparison.Ordinal ) );
		gun.VehicleDamage = source >= 0 ? Number( attack, source + 1 ) : gun.Lethal * 0.2f;
		gun.VehicleImpact = source >= 0 ? Number( attack, source + 3 ) : Number( attack, 3 );
	}

	static float Number( object[] row, int i ) => row is not null && i < row.Length && row[i] is double d ? (float)d : 0f;
	static string Text( object[] row, int i ) => row is not null && i < row.Length && row[i] is string t && t.Length > 0 ? t : null;
}
