using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;

namespace FoxEngine.Resource;

/// <summary>
/// D-Horse (stage 6) on the Entities page with the vehicles, in the coats its buddy files dress it in
/// (buddy_horse2_00 ... _05: hrs0 plain, hrs2 military, hrs4 western, hrs5 parade, and hrs3), ridden by
/// <see cref="MgsvHorse"/> through <see cref="MgsvVehicleDrive"/>: one saddle, the rider on it riding the horse's back as
/// its clips move it. Its life is ours (the files give none); killed, it goes down without a blast.
/// </summary>
internal sealed class HorsePrefab( VehicleDef def, string modelPath ) : ResourceLoader<FoxMount>
{
	static readonly Dictionary<string, string> Titles = new( StringComparer.OrdinalIgnoreCase )
	{
		["d_horse"] = "D-HORSE",
		["d_horse_2"] = "D-HORSE (MILITARY)",
		["d_horse_3"] = "D-HORSE (hrs3)",
		["d_horse_4"] = "D-HORSE (WESTERN)",
		["d_horse_5"] = "D-HORSE (PARADE)",
	};

	public static string ResourcePathOf( VehicleDef def ) => $"entities/vehicles/{def.Id}";

	/// <summary>Registers the horses' models and entities; returns how many.</summary>
	internal static int Register( FoxMount mount, MountContext context, HashSet<string> taken )
	{
		List<VehicleDef> horses;
		try
		{
			horses = VehicleCatalog.Horses( path =>
			{
				if ( mount.Packages.TryGet( path, out var packaged ) ) return mount.Packages.Read( packaged );
				return mount.Files.TryGet( path, out var location ) ? location.Read() : null;
			} );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"{mount.LogName}: couldn't read the horses; none this time" );
			return 0;
		}
		int count = 0;
		foreach ( var def in horses )
		{
			foreach ( var problem in def.Problems.Take( 4 ) ) Log.Info( $"{mount.LogName}: horse {def.Id}: {problem}" );
			def.Mass = Mass;
			string model = VehicleLoader.ResourcePathOf( def ), prefab = ResourcePathOf( def );
			if ( !taken.Add( model + ".vmdl" ) || !taken.Add( prefab + ".prefab" ) ) continue;
			context.Add( ResourceType.Model, model, new VehicleLoader( def ) { Flags = ResourceFlags.DeveloperOnly } );
			var loader = new HorsePrefab( def, $"mount://{mount.Ident}/{model}.vmdl" );
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, prefab, loader );
			count++;
		}
		return count;
	}

	/// <summary>Its weight, kg: a horse's.</summary>
	const float Mass = 500f;

	const float M = SoldierSettings.Metre;

	string Title => Titles.TryGetValue( def.Id, out var t ) ? t : def.Id;

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", Title )
			.WithMetadata( "Group", "Vehicles" ).WithMetadata( "Category", "Vehicles" ).WithMetadata( "PreviewModel", modelPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, Title ) { NetworkMode = NetworkMode.Object };
			var model = Model.Load( modelPath );
			if ( model is null || model.IsError ) Log.Warning( $"{Host.LogName}: horse {def.Id}: the model didn't load; it spawns nothing" );
			else Horse( go, model );
		}
		return builder.Create();
	}

	void Horse( GameObject go, Model model )
	{
		var rig = VehicleLoader.RigOf( model );
		float lift = rig?.GroundOffset ?? 0f;

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.BodyGroups = model.Parts.DefaultMask;
		renderer.CreateBoneObjects = false;
		renderer.UseAnimGraph = false;
		VehiclePrefab.Colliders( go, rig, model, "flesh" );
		var body = go.AddComponent<Rigidbody>();
		body.MassOverride = Mass;
		body.EnhancedCcd = true;
		body.Locking = new() { Pitch = true, Roll = true };
		body.OverrideMassCenter = true;
		body.MassCenterOverride = new Vector3( 0f, 0f, lift );

		var drive = go.AddComponent<MgsvVehicleDrive>();
		drive.CameraDistance = 4.5f * M;
		drive.CameraHeight = 2.4f * M;
		var horse = go.AddComponent<MgsvHorse>();
		// hrs3 sounds as the game's other horse class (hrs_vol); the rest as D-Horse saddled (hrs_sdl)
		horse.HoofClass = def.Id == "d_horse_3" ? "hrs_vol" : "hrs_sdl";

		// The saddle: on the back above the waist, riding it as the clips move it
		var chair = go.AddComponent<BaseChair>();
		// The rider keeps their weapon out and shoots from the saddle, as in the game
		chair.AllowWeapons = true;
		var sit = new GameObject( go, true, "saddle" );
		const string Waist = "SKL_000_WAIST";
		var seat = new Vector3( 3f, 0f, 9f );
		if ( rig is not null && rig.Bones.ContainsKey( Waist ) )
		{
			horse.Pieces.Add( sit );
			horse.PieceBones.Add( Waist );
			horse.PiecePlaces.Add( new global::Transform( seat ) );
		}
		else sit.LocalPosition = new Vector3( 0f, 0f, lift ) + seat;
		var eye = new GameObject( sit, true, "eye" );
		eye.LocalPosition = new Vector3( 4f, 0f, 28f );
		chair.SeatPosition = sit;
		chair.EyePosition = eye;
		chair.SitPose = BaseChair.AnimatorSitPose.Chair;
		chair.TooltipTitle = "Ride";
		chair.TooltipIcon = "pets";
		chair.YawRange = new Vector2( -180f, 180f );
		var exitLeft = new GameObject( go, true, "exit left" );
		exitLeft.LocalPosition = new Vector3( 0f, 1.1f * M, 8f );
		var exitRight = new GameObject( go, true, "exit right" );
		exitRight.LocalPosition = new Vector3( 0f, -1.1f * M, 8f );
		chair.ExitPoints = new[] { exitLeft, exitRight };
		drive.Seat = chair;

		var life = go.AddComponent<MgsvVehicle>();
		life.DisplayName = Title;
		life.MaxHealth = life.Health = 3000f;
		life.Resistance = 300f;
		life.ArmourFactor = 1f;
		life.Explodes = false;
		life.DriverPose = MotionRoles.SitHorse;
	}
}
