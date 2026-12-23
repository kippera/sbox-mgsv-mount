using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;

namespace FoxEngine;

/// <summary>
/// The soldiers of an MGSV level, where the game's mission has them and on the routes it gives them. The host spawns them
/// once there are paths to walk on; mgsv_map_soldiers 0 keeps them away or removes them, 1 brings them all back.
/// </summary>
[Title( "MGSV Map Soldiers" ), Category( "Metal Gear Solid V" ), Icon( "groups" )]
public sealed class MgsvMapSoldiers : Component
{
	[ConVar( "mgsv_map_soldiers", ConVarFlags.Saved, Help = "Soldiers on MGSV maps: 1 at their posts and routes, 0 none (removes them; 1 again brings all of them back)" )]
	public static bool Wanted { get; set; } = true;

	/// <summary>A soldier's place, as written into the scene.</summary>
	sealed class Post
	{
		public Vector3 Position { get; set; }
		public float Yaw { get; set; }

		/// <summary>His gun's equip id in The Phantom Pain.</summary>
		public string Gun { get; set; }

		/// <summary>The point of the route he starts at.</summary>
		public int Start { get; set; }
		public List<SoldierRoutePoint> Route { get; set; } = new();
	}

	/// <summary>The mount the level is from ("mgsvgz"), whose soldiers they are.</summary>
	[Property] public string Mount { get; set; }

	/// <summary>Where paths are made.</summary>
	[Property] public BBox Paths { get; set; }

	/// <summary>Night: soldiers see less.</summary>
	[Property] public bool Night { get; set; }

	/// <summary>Rain: soldiers hear less, unless mgsv_ai_weather already says otherwise.</summary>
	[Property] public bool Rainy { get; set; }

	/// <summary>Who stands where, as JSON.</summary>
	[Property, Hide] public string Posts { get; set; }

	/// <summary>The one of the catalogue's soldiers the camp's are.</summary>
	const string Body = "uss0_main0_def_v00";

	List<Post> posts;
	TimeUntil next, patience = 8f;
	int sent = -1;
	string wasWeather;
	bool started, wasNight, setWeather, building, warned;

	internal void Set( string mount, BBox paths, bool night, bool rainy, List<MapSoldier> soldiers )
	{
		Mount = mount;
		Paths = paths;
		Night = night;
		Rainy = rainy;
		Posts = Json.Serialize( soldiers.Select( s => new Post
		{
			Position = At( s.Position ), Yaw = s.Yaw, Gun = GunOf( s.Weapon ), Start = s.Start, Route = RouteOf( s ),
		} ).ToList() );
	}

	static Vector3 At( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );

	internal static List<SoldierRoutePoint> RouteOf( MapSoldier soldier ) => ( soldier.Route ?? new List<MapRouteNode>() ).Select( n => new SoldierRoutePoint
	{
		Position = At( n.Position ), Run = n.Run,
		Stops = n.Stops.Select( t => new SoldierRouteStop { Seconds = t.Seconds, Forever = t.Forever, Yaw = t.Yaw, Searchlight = t.Searchlight,
			Sweep = t.Sweep?.Select( s => new SoldierSweepPoint { Position = At( s.Position ), Seconds = s.Seconds } ).ToList() } ).ToList(),
	} ).ToList();

	/// <summary>The Phantom Pain's gun of the same family, as Ground Zeroes' soldiers borrow theirs.</summary>
	static string GunOf( string weapon ) => SoldierArms.EquipOf( weapon switch
	{
		{ } w when w.StartsWith( "WP_sg" ) => SoldierGun.S1000,
		{ } w when w.StartsWith( "WP_ms" ) => SoldierGun.FbMrRLauncher,
		_ => SoldierGun.AmMrs4,
	} );

	protected override void OnStart()
	{
		started = true;
		patience = 8f;
		wasNight = SoldierSettings.Night;
		SoldierSettings.Night = Night;
		if ( Rainy && SoldierSettings.HearingWeather == "normal" && SoldierSettings.SightWeather is null )
		{
			wasWeather = SoldierSettings.Weather;
			SoldierSettings.Weather = "rain";
			setWeather = true;
		}
	}

	protected override void OnDestroy()
	{
		// Not when the scene was only being made
		if ( !started ) return;
		SoldierSettings.Night = wasNight;
		if ( setWeather ) SoldierSettings.Weather = wasWeather;
		if ( Networking.IsHost ) Remove();
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || !next || MgsvMapState.Of( Scene ) is not { } state ) return;
		if ( !Wanted )
		{
			next = 0.5f;
			if ( !state.SoldiersOut && sent < 0 ) return;
			Remove();
			state.SoldiersOut = false;
			sent = -1;
			return;
		}
		if ( state.SoldiersOut )
		{
			next = 1f;
			// The host before this one sent them: they need their routes again
			if ( sent < 0 ) TakeOver();
			return;
		}
		posts ??= Json.Deserialize<List<Post>>( Posts ) ?? new();
		if ( sent < 0 )
		{
			next = 0.25f;
			if ( !HasPaths() ) return;
			sent = 0;
			// The host before this one had begun to
			if ( Out().Any() )
			{
				int last = Out().Max( s => s.MapPost );
				TakeOver();
				sent = last + 1;
			}
		}
		// One at a time, not all in one frame
		next = 0.05f;
		if ( sent < posts.Count && !Send( sent ) )
		{
			sent = posts.Count;
			next = 5f;
		}
		if ( ++sent < posts.Count ) return;
		state.SoldiersOut = true;
		Log.Info( $"MGSV map: {Out().Count()} of {posts.Count} soldiers out" );
	}

	/// <summary>Whether there are paths by most of the soldiers; sees to it that there soon are.</summary>
	bool HasPaths()
	{
		var paths = Scene.NavMesh;
		if ( building || paths.IsGenerating ) return false;
		if ( paths.IsEnabled )
		{
			int found = posts.Count( p => paths.GetClosestPoint( p.Position, 100f ) is not null );
			if ( found * 2 > posts.Count ) return true;
			// The scene's own may still be on its way
			if ( !patience ) return false;
		}
		if ( warned ) return true;
		warned = true;
		_ = Build();
		return false;
	}

	async Task Build()
	{
		building = true;
		var timer = System.Diagnostics.Stopwatch.StartNew();
		// A map put into a scene that has paths of its own keeps those too
		Scene.NavMesh.Bounds = Scene.NavMesh.IsEnabled && Scene.NavMesh.CustomBounds ? Scene.NavMesh.Bounds.AddBBox( Paths ) : Paths;
		Scene.NavMesh.CustomBounds = true;
		Scene.NavMesh.IsEnabled = true;
		await Scene.NavMesh.Generate( Scene.PhysicsWorld );
		building = false;
		Log.Info( $"MGSV map: paths made in {timer.ElapsedMilliseconds} ms" );
	}

	bool Send( int index )
	{
		var post = posts[index];
		if ( Prefab() is not { } prefab )
		{
			Log.Warning( $"MGSV map: no soldier {Body} in {Mount}; the map stays without soldiers" );
			return false;
		}
		return Spawn( Scene, prefab, index, post.Position, post.Yaw, post.Gun, post.Start, post.Route );
	}

	/// <summary>A soldier at his post. False when it can't be done, for him or any other.</summary>
	internal static bool Spawn( Scene scene, PrefabFile prefab, int index, Vector3 position, float yaw, string gun, int start, List<SoldierRoutePoint> route )
	{
		var place = Ground( scene, position ) ?? Ground( scene, route.ElementAtOrDefault( start )?.Position ?? position ) ?? position;
		GameObject go;
		try { go = GameObject.Clone( prefab, new global::Transform( place, Rotation.FromYaw( yaw ) ), null, true, null ); }
		catch ( Exception e )
		{
			Log.Warning( $"MGSV map: a soldier didn't spawn: {e.Message}" );
			return false;
		}
		if ( go?.GetComponent<MgsvSoldier>() is not { } soldier )
		{
			Log.Warning( "MGSV map: a soldier's prefab made no soldier; the map stays without them" );
			go?.Destroy();
			return false;
		}
		go.Flags |= GameObjectFlags.NotSaved;
		soldier.Duty = SoldierDuty.Sentry;
		if ( gun is not null && string.Equals( ( SoldierArms.Override ?? "" ).Trim(), "auto", StringComparison.OrdinalIgnoreCase ) ) soldier.Gun = gun;
		soldier.MapPost = index;
		soldier.RouteIndex = start;
		soldier.Route = route;
		go.NetworkSpawn();
		return true;
	}

	/// <summary>The soldier, built if he hasn't been yet: cloning by path only finds one that somebody has spawned before.</summary>
	PrefabFile Prefab()
	{
		if ( Sandbox.Mounting.Directory.Get( Mount ) is not FoxMount mount ) return null;
		string path;
		lock ( mount.SoldierPrefabs ) path = mount.SoldierPrefabs.Where( p => p.Id.EndsWith( Body, StringComparison.OrdinalIgnoreCase ) ).Select( p => p.Prefab ).FirstOrDefault();
		return path is null ? null : PrefabFile.Load( path );
	}

	/// <summary>The floor under a point, which the game has up to a foot or so above it.</summary>
	static Vector3? Ground( Scene scene, Vector3 point )
	{
		var hit = scene.Trace.Ray( point + Vector3.Up * 24f, point + Vector3.Down * 60f ).WithTag( "world" ).WithoutTags( "noclip" ).Run();
		return hit.Hit && !hit.StartedSolid ? hit.HitPosition : null;
	}

	IEnumerable<MgsvSoldier> Out() => Scene.GetAllComponents<MgsvSoldier>().Where( s => s.MapPost >= 0 );

	void TakeOver()
	{
		posts ??= Json.Deserialize<List<Post>>( Posts ) ?? new();
		sent = posts.Count;
		foreach ( var soldier in Out() ) if ( soldier.Route is null && soldier.MapPost < posts.Count ) soldier.Route = posts[soldier.MapPost].Route;
	}

	void Remove()
	{
		foreach ( var soldier in Out().ToArray() ) soldier.GameObject.Destroy();
	}
}
