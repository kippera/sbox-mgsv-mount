using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Resource;

/// <summary>
/// One of the game's levels as an s&amp;box map: <c>mount://&lt;ident&gt;/maps/&lt;id&gt;.scene</c>, listed on the game's page of
/// the map list. Its ground, everything standing on it, what is solid (<see cref="MapWorld"/>), the sun, the haze and the
/// sea. The sky and the cameras' reach are set when the scene starts (<see cref="MgsvMapEnvironment"/>).
/// <para>
/// The engine builds the scene once, writes it down and loads that: models and collision come back by name, for as long as
/// this loader holds them. Every player builds the level from their own game, so none of it goes over the network.
/// </para>
/// </summary>
internal sealed class MapScene( MapEntry map ) : SceneLoader<FoxMount>
{
	public override string Title => map.Title;

	MapWorld world;

	/// <summary>Registers the levels this game has; returns how many.</summary>
	public static int Register( FoxMount mount, MountContext context, HashSet<string> taken )
	{
		int count = 0;
		foreach ( var map in MapCatalog.Available( MapCatalog.Of( mount.Game ), mount.Packages ) )
		{
			var path = "maps/" + map.Id;
			if ( !taken.Add( path + ".scene" ) ) continue;
			context.Add( ResourceType.Scene, path, new MapScene( map ) );
			count++;
		}
		return count;
	}

	protected override void OnSceneUnloaded() => world = null;

	protected override void BuildScene()
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var root = new GameObject( true, map.Title ) { NetworkMode = NetworkMode.Never };

		if ( map.Open )
		{
			BuildOpen( root );
			Log.Info( $"{Host.LogName}: built {map.Title} in {timer.ElapsedMilliseconds} ms" );
			return;
		}
		world = new MapWorld( Host, map, Path );
		world.Build( root );
		AddLight( root, map.Lighting );
		if ( world.SeaLevel is { } sea ) AddSea( root, sea );

		var environment = AddEnvironment( root );
		if ( world.Lights.Count > 0 )
		{
			environment.Lamps = AddLamps( root, world.Lights, map.Lighting.LampExposure );
			world.LinkLights( environment.Lamps );
		}

		// Paths for all of the land and what stands on it, but not for the sea floor and the sky
		var land = world.Bounds;
		float low = world.SeaLevel is { } shore ? shore * FmdlCoordinates.Scale : land.Mins.z;
		root.Scene.NavMesh.CustomBounds = true;
		root.Scene.NavMesh.Bounds = new BBox( land.Mins.WithZ( low - 40 ), land.Maxs.WithZ( land.Maxs.z + 1200 ) );
		if ( world.Soldiers.Count > 0 ) environment.GameObject.AddComponent<MgsvMapSoldiers>().Set( Host.Ident, root.Scene.NavMesh.Bounds, map.Lighting.Night, map.Rainy, world.Soldiers );
		if ( world.Animals.Count > 0 ) environment.GameObject.AddComponent<MgsvMapAnimals>().Set( Host.Ident, root.Scene.NavMesh.Bounds, world.Animals );

		if ( map.SoundSets.Length > 0 ) environment.GameObject.AddComponent<MgsvMapAmbience>().Rainy = map.Rainy;
		if ( map.EffectSets.Length > 0 || map.Base is not null ) environment.GameObject.AddComponent<MgsvMapEffects>();
		if ( map.Rainy ) environment.GameObject.AddComponent<MgsvMapLightning>();

		if ( world.Vehicles.Count > 0 ) environment.GameObject.AddComponent<MgsvMapVehicles>().Set( world.Vehicles );
		if ( world.Loose.Count > 0 ) environment.GameObject.AddComponent<MgsvMapProps>().Set( Host.Ident, world.Loose );

		AddStart( root, map.Start );

		Log.Info( $"{Host.LogName}: built {map.Title} in {timer.ElapsedMilliseconds} ms: {world}" );
		foreach ( var problem in world.Problems.Distinct().Take( 12 ) ) Log.Warning( $"{Host.LogName}: {map.Title}: {problem}" );
	}

	/// <summary>An open world: its light, its sky and where one starts. The rest is built as it is played.</summary>
	void BuildOpen( GameObject root )
	{
		var (sun, haze) = AddLight( root, map.Lighting );
		var environment = AddEnvironment( root );
		// From one end of the land to the other
		environment.FarClip = 400000;
		var names = new FoxDataNames();
		names.AddKnownPaths( Host.Files, Host.Packages );
		var open = OpenWorld.Read( map, Host.Packages, names );
		foreach ( var problem in open.Problems.Distinct().Take( 12 ) ) Log.Warning( $"{Host.LogName}: {map.Title}: {problem}" );
		var start = map.Start;
		start.Y = open.Ground.HeightAt( start.X, start.Z ) ?? 0;

		var stream = environment.GameObject.AddComponent<MgsvMapStream>();
		stream.Mount = Host.Ident;
		stream.Map = map.Id;
		stream.Start = AddStart( root, start );
		if ( map.Partial )
		{
			var dust = environment.GameObject.AddComponent<MgsvMapDust>();
			(dust.Sun, dust.Haze) = (sun, haze);
			(dust.Clear, dust.Thick) = (map.Lighting.FogDistance, map.Lighting.DustDistance);
			if ( map.Lighting.Painted is { } painted ) dust.Far = ToEngine( painted.Horizon );
		}
		if ( open.Creatures.Count > 0 ) environment.GameObject.AddComponent<MgsvMapCreatures>().Mount = Host.Ident;
		if ( open.Wormholes.Count > 0 ) environment.GameObject.AddComponent<MgsvMapWormholes>().Mount = Host.Ident;
		if ( open.Animals.Count > 0 )
		{
			var animals = environment.GameObject.AddComponent<MgsvMapAnimals>();
			animals.Mount = Host.Ident;
			// No further than the creatures' paths go
			if ( map.Partial ) animals.Furthest = 150;
		}
		// Survive's have no garrison; the creatures see to the paths there
		if ( !map.Partial && open.Soldiers.Count + open.Parked.Count + open.Animals.Count > 0 )
		{
			var garrison = environment.GameObject.AddComponent<MgsvMapGarrison>();
			garrison.Body = map.Location == "afgh" ? "svs0" : "pfs0";
			garrison.Night = map.Lighting.Night;
		}
		environment.GameObject.AddComponent<MgsvMapAmbience>();
		environment.GameObject.AddComponent<MgsvMapEffects>();
	}

	MgsvMapEnvironment AddEnvironment( GameObject root )
	{
		var environment = Child( root, "Environment" ).AddComponent<MgsvMapEnvironment>();
		environment.Mount = Host.Ident;
		environment.Sky = map.Lighting.Sky;
		environment.SkyTint = ToEngine( map.Lighting.SkyTint );
		environment.Map = map.Id;
		return environment;
	}

	/// <summary>Where players start, and where the engine looks from for the map's picture.</summary>
	Vector3 AddStart( GameObject root, System.Numerics.Vector3 at )
	{
		var start = FmdlCoordinates.Position( at );
		var spawn = Child( root, "Start" );
		spawn.WorldPosition = new Vector3( start.X, start.Y, start.Z + 4 );
		// Fox turns from +Z towards +X, which are s&box's +X and +Y
		spawn.WorldRotation = Rotation.FromYaw( map.StartYaw );
		spawn.AddComponent<SpawnPoint>();

		var preview = Child( root, "Preview" );
		preview.Tags.Add( "map_preview" );
		preview.WorldPosition = spawn.WorldPosition + Vector3.Up * 400;
		preview.WorldRotation = Rotation.From( 12, map.StartYaw, 0 );
		return spawn.WorldPosition;
	}

	internal static GameObject Child( GameObject parent, string name ) => Child( parent, true, name );

	/// <summary>
	/// A child in its parent's scene, which needn't be the one being played. An open world is built over many frames and may be
	/// left between any two: with the parent gone this ends the building as cancelled.
	/// </summary>
	internal static GameObject Child( GameObject parent, bool enabled, string name ) =>
		parent.IsValid() ? new( parent, enabled, name ) { NetworkMode = NetworkMode.Never } : throw new TaskCanceledException();

	/// <summary>
	/// A child, still off, with an id of our choosing. The engine gives objects random ones; an id can only be set by reading
	/// the object back from its saved form.
	/// </summary>
	internal static GameObject WithId( GameObject parent, string name, Guid id )
	{
		var go = Child( parent, false, name );
		var saved = go.Serialize();
		saved["__guid"] = id;
		go.Deserialize( saved );
		return go;
	}

	static Color ToEngine( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );

	static (DirectionalLight Sun, Fog Haze) AddLight( GameObject root, MapLighting light )
	{
		var sunObject = Child( root, "Sun" );
		sunObject.WorldRotation = Rotation.From( light.SunPitch, light.SunYaw, 0 );
		var sun = sunObject.AddComponent<DirectionalLight>();
		sun.LightColor = ToEngine( light.Sun );
		sun.Shadows = true;
		sun.ShadowCascadeCount = 4;
		// The haze already stands for light scattered on the way
		sun.FogMode = Light.FogInfluence.Disabled;

		// Alpha 1: this colour from all round, instead of light worked out from the sky picture
		Child( root, "Ambient" ).AddComponent<AmbientLight>().Color = ToEngine( light.Ambient );

		var fog = Child( root, "Haze" ).AddComponent<Fog>();
		fog.Mode = Sandbox.Rendering.FogMode.Exponential;
		fog.AttenuationDistance = light.FogDistance * FmdlCoordinates.Scale;
		fog.ColorSource = FogColorSource.SceneSky;
		fog.SunLightingEnabled = false;
		// The sky picture has its own haze
		fog.SkyAffect = 0;
		return (sun, fog);
	}

	/// <summary>
	/// The level's lamps. Theirs is given in lumens: spread evenly all round, that is so many candela, which s&amp;box's falloff
	/// turns into the same light at every distance past the lamp itself.
	/// </summary>
	static GameObject AddLamps( GameObject root, List<MapLight> lights, float exposure )
	{
		var lamps = Child( root, "Lamps" );
		foreach ( var lamp in lights )
		{
			var go = Child( lamps, lamp.Name ?? "Lamp" );
			var place = FmdlCoordinates.Position( lamp.Position );
			go.WorldPosition = new Vector3( place.X, place.Y, place.Z );

			// The engine's light is full strength within 2.54 m / sqrt(falloff): the lamp's own core, half a metre or more
			float core = 2.54f / MathF.Max( lamp.InnerRange, 0.4f );
			float falloff = lamp.Spot ? 10 : Math.Clamp( core * core, 1, 40 );
			Light light;
			if ( lamp.Spot )
			{
				var way = FmdlCoordinates.Direction( lamp.Direction );
				go.WorldRotation = Rotation.LookAt( new Vector3( way.X, way.Y, way.Z ) );
				var spot = go.AddComponent<SpotLight>();
				spot.Radius = lamp.OuterRange * FmdlCoordinates.Scale;
				spot.Attenuation = falloff;
				// Half angles here; a shadow can't be drawn over a half circle, and past 80 it turns to mush
				spot.ConeOuter = MathF.Min( lamp.OuterAngle / 2, lamp.CastsShadow ? 80 : 90 );
				spot.ConeInner = MathF.Min( lamp.InnerAngle / 2, spot.ConeOuter );
				light = spot;
			}
			else
			{
				var point = go.AddComponent<PointLight>();
				point.Radius = lamp.OuterRange * FmdlCoordinates.Scale;
				point.Attenuation = falloff;
				light = point;
			}
			light.LightColor = ToEngine( lamp.Color );
			light.Temperature = lamp.Temperature;
			light.Intensity = lamp.Lumen / (4 * MathF.PI) / MathF.PI * exposure * falloff / 6.4516f;
			light.Shadows = lamp.CastsShadow;
			light.FogMode = Light.FogInfluence.Disabled;
		}
		return lamps;
	}

	static void AddSea( GameObject root, float height )
	{
		// Built when enabled, so set up first
		var go = new GameObject( false, "Sea" ) { Parent = root, NetworkMode = NetworkMode.Never };
		go.WorldPosition = Vector3.Up * height * FmdlCoordinates.Scale;
		var water = go.AddComponent<WaterBody>();
		water.Ocean = true;
		water.Depth = 2000;
		water.Reflections = WaterBody.ReflectionType.ScreenSpace;
		go.Enabled = true;
	}
}
