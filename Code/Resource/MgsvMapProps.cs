using FoxEngine.Formats;

namespace FoxEngine;

/// <summary>
/// The light things of an MGSV level that lie about to be knocked over: road cones and signs, spawned by the host as
/// ordinary props of the mount. mgsv_map_props 0 keeps them away or removes them, 1 puts them all back.
/// </summary>
[Title( "MGSV Map Props" ), Category( "Metal Gear Solid V" ), Icon( "traffic" )]
public sealed class MgsvMapProps : Component
{
	[ConVar( "mgsv_map_props", ConVarFlags.Saved, Help = "Road cones and signs to knock over on MGSV maps: 1 where the game has them, 0 none (removes them; 1 again puts all of them back)" )]
	public static bool Wanted { get; set; } = true;

	/// <summary>What marks one of the level's.</summary>
	const string Mark = "mgsv_map_prop";

	sealed class Place
	{
		public string Model { get; set; }
		public Vector3 Position { get; set; }
		public Rotation Rotation { get; set; }
	}

	/// <summary>What stands where, as JSON.</summary>
	[Property, Hide] public string Places { get; set; }

	List<Place> places;
	TimeUntil next = 1f;
	int sent = -1;
	bool started;

	internal void Set( string mount, List<MapLoose> things )
	{
		Places = Json.Serialize( things.Select( t => new Place
		{
			Model = $"mount://{mount}/{PropCatalog.ResourcePath( t.Model )}.vmdl",
			Position = new Vector3( t.Position.X, t.Position.Y, t.Position.Z ),
			Rotation = new Rotation( t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W ),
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
		next = 0.5f;
		if ( !Wanted )
		{
			if ( !state.PropsOut && sent < 0 ) return;
			Remove();
			state.PropsOut = false;
			sent = -1;
			return;
		}
		if ( state.PropsOut ) return;
		places ??= Json.Deserialize<List<Place>>( Places ) ?? new();
		// A host before this one may have left it half done
		if ( sent < 0 )
		{
			Remove();
			sent = 0;
		}
		// A few at a time
		next = 0.05f;
		for ( int i = 0; i < 3 && sent < places.Count; i++ ) Send( places[sent++] );
		if ( sent >= places.Count ) state.PropsOut = true;
	}

	static void Send( Place place )
	{
		if ( Model.Load( place.Model ) is not { IsValid: true, IsError: false } model )
		{
			Log.Warning( $"MGSV map: {place.Model} didn't load" );
			return;
		}
		var go = new GameObject( false, System.IO.Path.GetFileNameWithoutExtension( place.Model ) );
		go.Flags |= GameObjectFlags.NotSaved;
		go.Tags.Add( Mark );
		go.WorldTransform = new global::Transform( place.Position + Vector3.Up, place.Rotation );
		go.AddComponent<Prop>().Model = model;
		go.Enabled = true;
		// Nobody's own: it stays when the host leaves
		go.Network.SetOrphanedMode( NetworkOrphaned.ClearOwner );
		go.NetworkSpawn( null );
	}

	void Remove()
	{
		foreach ( var prop in Scene.GetAllComponents<Prop>().Where( p => p.Tags.Has( Mark ) ).ToArray() ) prop.GameObject.Destroy();
	}
}
