using FoxEngine.Effects;
using FoxEngine.Formats;
using FoxEngine.Npc;
using FoxEngine.Resource;

namespace FoxEngine;

/// <summary>
/// The vehicles and anti-aircraft guns of an MGSV level, where the game's mission has them: The Phantom Pain's own of the
/// same models, empty, to be driven and manned by whoever gets in. The host spawns them; mgsv_map_vehicles 0 keeps them away
/// or removes them, 1 brings them all back. Without The Phantom Pain there are none, and the guns only stand there.
/// </summary>
[Title( "MGSV Map Vehicles" ), Category( "Metal Gear Solid V" ), Icon( "directions_car" )]
public sealed class MgsvMapVehicles : Component
{
	[ConVar( "mgsv_map_vehicles", ConVarFlags.Saved, Help = "Vehicles and anti-aircraft guns on MGSV maps: 1 where the game has them, 0 none (removes them; 1 again brings all of them back)" )]
	public static bool Wanted { get; set; } = true;

	/// <summary>A vehicle's place, as written into the scene.</summary>
	sealed class Place
	{
		public string Prefab { get; set; }
		public Vector3 Position { get; set; }
		public Rotation Rotation { get; set; }

		/// <summary>For a gun, the fixture it stands in for (<see cref="MgsvMapFixture.Index"/>); else -1.</summary>
		public int Fixture { get; set; } = -1;
	}

	/// <summary>What stands where, as JSON.</summary>
	[Property, Hide] public string Places { get; set; }

	List<Place> places;
	TimeUntil next = 1f;
	int sent = -1;
	bool started;

	internal void Set( List<(MapVehicle Vehicle, int Fixture)> vehicles )
	{
		Places = Json.Serialize( vehicles.Select( v => new Place
		{
			Prefab = PrefabOf( v.Vehicle, v.Fixture ),
			Position = new Vector3( v.Vehicle.Position.X, v.Vehicle.Position.Y, v.Vehicle.Position.Z ),
			Rotation = new Rotation( v.Vehicle.Rotation.X, v.Vehicle.Rotation.Y, v.Vehicle.Rotation.Z, v.Vehicle.Rotation.W ),
			Fixture = v.Fixture,
		} ).ToList() );
	}

	protected override void OnStart()
	{
		started = true;
		next = 1f;
	}

	protected override void OnDestroy()
	{
		// Not when the scene was only being made
		if ( started && Networking.IsHost ) Remove();
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || !next || MgsvMapState.Of( Scene ) is not { } state ) return;
		if ( !Wanted )
		{
			next = 0.5f;
			if ( !state.VehiclesOut && sent < 0 ) return;
			Remove();
			state.Replaced.Clear();
			state.VehiclesOut = false;
			sent = -1;
			return;
		}
		if ( state.VehiclesOut )
		{
			next = 1f;
			return;
		}
		places ??= Json.Deserialize<List<Place>>( Places ) ?? new();
		// The host before this one may have begun to
		if ( sent < 0 ) sent = Out().Select( v => v.MapPlace + 1 ).DefaultIfEmpty( 0 ).Max();
		if ( sent < places.Count && MgsvEffects.Mount is not { IsMounted: true } )
		{
			Log.Info( "MGSV map: The Phantom Pain isn't mounted; its vehicles and guns stay away" );
			sent = places.Count;
		}
		// One at a time, not all in one frame
		next = 0.05f;
		if ( sent < places.Count ) Send( state, sent++ );
		if ( sent < places.Count ) return;
		state.VehiclesOut = true;
		Log.Info( $"MGSV map: {Out().Count()} of {places.Count} vehicles and guns out" );
	}

	void Send( MgsvMapState state, int index ) => Spawn( Scene, state, index, places[index].Prefab, places[index].Position, places[index].Rotation, places[index].Fixture );

	/// <summary>The prefab of a vehicle or gun of a level's.</summary>
	internal static string PrefabOf( MapVehicle vehicle, int fixture ) => fixture >= 0 ? EmplacementPrefab.PathOf( vehicle.Id ) : $"entities/vehicles/{vehicle.Id}";

	/// <summary>A vehicle on the ground, or a gun where its fixture stands (not below 0); null when it can't be made.</summary>
	internal static MgsvVehicle Spawn( Scene scene, MgsvMapState state, int index, string prefabPath, Vector3 position, Rotation rotation, int fixture )
	{
		GameObject go;
		// Loaded first: cloning by path only finds a prefab somebody has spawned before
		try { go = PrefabFile.Load( $"mount://{MgsvEffects.Mount.Ident}/{prefabPath}.prefab" ) is { } prefab ? GameObject.Clone( prefab, fixture >= 0 ? new global::Transform( position, rotation ) : Ground( scene, position, rotation ), null, true, null ) : null; }
		catch ( Exception e )
		{
			Log.Warning( $"MGSV map: {prefabPath} didn't spawn: {e.Message}" );
			return null;
		}
		if ( go?.GetComponent<MgsvVehicle>() is not { } vehicle )
		{
			Log.Warning( $"MGSV map: {prefabPath} made no vehicle" );
			go?.Destroy();
			return null;
		}
		go.Flags |= GameObjectFlags.NotSaved;
		vehicle.MapPlace = index;
		if ( fixture >= 0 )
		{
			// Bolted down
			if ( go.GetComponent<Rigidbody>() is { } body ) body.MotionEnabled = false;
			if ( !state.Replaced.Contains( fixture ) ) state.Replaced.Add( fixture );
		}
		// Nobody's own: it stays when the host leaves
		go.Network.SetOrphanedMode( NetworkOrphaned.ClearOwner );
		go.NetworkSpawn( null );
		return vehicle;
	}

	/// <summary>On the ground, leaning as it does, a little above so that it settles on its wheels.</summary>
	static global::Transform Ground( Scene scene, Vector3 position, Rotation rotation )
	{
		var hit = scene.Trace.Ray( position + Vector3.Up * 40f, position + Vector3.Down * 100f ).WithTag( "world" ).WithoutTags( "noclip" ).Run();
		if ( !hit.Hit || hit.StartedSolid ) return new( position + Vector3.Up * 8f, rotation );
		var up = hit.Normal.z > 0.85f ? hit.Normal : Vector3.Up;
		var ahead = rotation.Forward;
		return new( hit.HitPosition + up * 4f, Rotation.LookAt( ( ahead - up * ahead.Dot( up ) ).Normal, up ) );
	}

	IEnumerable<MgsvVehicle> Out() => Scene.GetAllComponents<MgsvVehicle>().Where( v => v.MapPlace >= 0 );

	void Remove()
	{
		foreach ( var vehicle in Out().ToArray() ) vehicle.GameObject.Destroy();
	}
}
