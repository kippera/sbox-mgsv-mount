using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;

namespace FoxEngine;

/// <summary>
/// The soldiers, parked vehicles and guns of an open world (<see cref="OpenWorld"/>), out only where a player is near and the
/// land is there (<see cref="MgsvMapStream"/>). The host has them come and go, and makes the paths they walk on, block by
/// block. A soldier killed stays away until everyone has left; a vehicle is found where it was left. The same switches as on
/// the other levels: mgsv_map_soldiers, mgsv_map_vehicles.
/// </summary>
[Title( "MGSV Map Garrison" ), Category( "Metal Gear Solid V" ), Icon( "groups" )]
public sealed class MgsvMapGarrison : Component
{
	/// <summary>Whose soldiers they are, as their models begin ("svs0").</summary>
	[Property] public string Body { get; set; }

	/// <summary>Night: soldiers see less.</summary>
	[Property] public bool Night { get; set; }

	const float Metre = FmdlCoordinates.Scale;

	/// <summary>Metres: how much nearer than the land's edge a soldier or vehicle comes, and how much further off it goes.</summary>
	const float Within = 30, Beyond = 40;

	/// <summary>Metres round a place its soldiers may walk.</summary>
	const float Room = 25;

	/// <summary>Where a vehicle is or was when it was put away.</summary>
	sealed class Parked
	{
		public string Prefab;
		public Vector3 Position;
		public Rotation Rotation;
		public MgsvVehicle Out;
		public bool Gone;
	}

	MgsvMapStream stream;
	OpenWorld world;
	List<(string Name, PrefabFile Prefab)> bodies;
	Dictionary<int, WorldCamp> campOf;
	List<Parked> parked;

	/// <summary>Blocks with paths to be, and those that have them.</summary>
	List<(Vector3 Middle, BBox Box)> grounds;
	readonly HashSet<int> paths = new();
	readonly HashSet<int> sent = new(), fallen = new();
	readonly Dictionary<int, MgsvVehicle> guns = new();
	readonly HashSet<int> wrecked = new();
	bool started, wasNight, cannot, preparing;
	TimeUntil next, nextLook;

	protected override void OnStart()
	{
		started = true;
		wasNight = SoldierSettings.Night;
		SoldierSettings.Night = Night;
	}

	protected override void OnDestroy()
	{
		// Not when the scene was only being made
		if ( !started ) return;
		SoldierSettings.Night = wasNight;
		if ( !Networking.IsHost ) return;
		foreach ( var soldier in Out().ToArray() ) soldier.GameObject.Destroy();
		foreach ( var vehicle in Scene.GetAllComponents<MgsvVehicle>().Where( v => v.MapPlace >= 0 ).ToArray() ) vehicle.GameObject.Destroy();
	}

	IEnumerable<MgsvSoldier> Out() => Scene.GetAllComponents<MgsvSoldier>().Where( s => s.MapPost >= 0 );

	static Vector3 At( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );

	/// <summary>Metres from a place to the nearest player.</summary>
	internal static float Away( Vector3 place, List<Vector3> players )
	{
		float best = float.MaxValue;
		foreach ( var player in players ) best = MathF.Min( best, ( player - place ).WithZ( 0 ).LengthSquared );
		return MathF.Sqrt( best ) / Metre;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || !next ) return;
		next = 0.05f;
		stream ??= MgsvMapStream.Of( Scene );
		if ( stream is not { IsReady: true, World: { } land } || MgsvMapState.Of( Scene ) is not { } state ) return;
		if ( world is null ) Begin( land );
		var players = Scene.GetAllComponents<PlayerController>().Select( p => p.WorldPosition ).ToList();
		if ( players.Count == 0 ) return;
		if ( nextLook )
		{
			nextLook = 0.5f;
			SeeToPaths();
			PutAway( players, state );
		}
		// One at a time, not all in one frame
		if ( SendSoldier( players ) ) return;
		SendVehicle( players, state );
	}

	void Begin( OpenWorld land )
	{
		world = land;
		campOf = new();
		foreach ( var camp in world.Camps ) foreach ( int soldier in camp.Soldiers ) campOf[soldier] = camp;
		parked = world.Parked.Select( v => new Parked { Prefab = MgsvMapVehicles.PrefabOf( v, -1 ), Position = At( v.Position ), Rotation = new Rotation( v.Rotation.X, v.Rotation.Y, v.Rotation.Z, v.Rotation.W ) } ).ToList();
		// What the host before this one had out
		foreach ( var vehicle in Scene.GetAllComponents<MgsvVehicle>() )
		{
			if ( vehicle.MapPlace < 0 ) continue;
			if ( vehicle.MapPlace < parked.Count ) parked[vehicle.MapPlace].Out = vehicle;
			// The guns are numbered after them
			else guns[vehicle.MapPlace - parked.Count] = vehicle;
		}
		foreach ( var soldier in Out() )
		{
			sent.Add( soldier.MapPost );
			if ( soldier.Route is null && soldier.MapPost < world.Soldiers.Count ) soldier.Route = MgsvMapSoldiers.RouteOf( world.Soldiers[soldier.MapPost] );
		}

		grounds = new();
		const float side = OpenWorld.Unit * OpenWorld.Cell * Metre;
		var rooms = world.Camps.Select( c => (Min: At( c.Min ) - Room * Metre, Max: At( c.Max ) + Room * Metre) ).ToList();
		// Animals run off further than they roam, up and down the hills
		foreach ( var herd in world.Animals.Where( a => !a.Flies ) )
		{
			var room = new Vector3( herd.Radius + Room, herd.Radius + Room, 30 ) * Metre;
			rooms.Add( (At( herd.Position ) - room, At( herd.Position ) + room) );
		}
		foreach ( var (min, max) in rooms )
		{
			for ( int x = (int)MathF.Floor( min.x / side ); x <= (int)MathF.Floor( max.x / side ); x++ )
				for ( int y = (int)MathF.Floor( min.y / side ); y <= (int)MathF.Floor( max.y / side ); y++ )
				{
					var box = new BBox( new Vector3( MathF.Max( min.x, x * side ), MathF.Max( min.y, y * side ), min.z - 400 ), new Vector3( MathF.Min( max.x, ( x + 1 ) * side ), MathF.Min( max.y, ( y + 1 ) * side ), max.z + 400 ) );
					grounds.Add( (box.Center, box) );
				}
		}

		lock ( stream.SoldierPrefabs ) bodies = Choices( stream.SoldierPrefabs ).Select( p => (Name: System.IO.Path.GetFileName( p.Id ).ToLowerInvariant(), Prefab: PrefabFile.Load( p.Prefab )) ).Where( p => p.Prefab is not null ).ToList();
		if ( bodies.Count > 0 ) return;
		cannot = true;
		if ( world.Soldiers.Count > 0 ) Log.Warning( $"MGSV map: no soldiers {Body}; the land stays without them" );
	}

	/// <summary>The ordinary riflemen and the few with other guns, as the catalogue has them.</summary>
	List<(string Id, string Prefab)> Choices( List<(string Id, string Prefab)> all ) => all.Where( p => System.IO.Path.GetFileName( p.Id ).StartsWith( Body + "_", StringComparison.OrdinalIgnoreCase )
		&& !p.Id.Contains( "_dds", StringComparison.OrdinalIgnoreCase ) && !p.Id.Contains( "_unq", StringComparison.OrdinalIgnoreCase ) && !p.Id.Contains( "_def_", StringComparison.OrdinalIgnoreCase ) )
		.OrderBy( p => p.Id, StringComparer.Ordinal ).ToList();

	/// <summary>Has paths made where people walk as soon as the land is there, and forgets them with it.</summary>
	void SeeToPaths()
	{
		var mesh = Scene.NavMesh;
		if ( preparing || mesh.IsGenerating ) return;
		if ( !mesh.IsEnabled )
		{
			_ = Prepare();
			return;
		}
		for ( int i = 0; i < grounds.Count; i++ )
		{
			var (middle, box) = grounds[i];
			bool there = stream.IsThere( middle, box.Size.WithZ( 0 ).Length / 2 / Metre );
			if ( there && paths.Add( i ) ) mesh.RequestTilesGeneration( box );
			else if ( !there && paths.Remove( i ) )
			{
				mesh.UnloadTiles( box );
				// Those that shared some of it are made again
				paths.RemoveWhere( other => grounds[other].Box.Overlaps( box ) );
			}
		}
	}

	/// <summary>A scene without paths of its own: begins with one tile, as making them for all the bounds would never end.</summary>
	async Task Prepare()
	{
		preparing = true;
		var mesh = Scene.NavMesh;
		var all = mesh.Bounds;
		mesh.CustomBounds = true;
		mesh.Bounds = BBox.FromPositionAndSize( stream.Start, 10 );
		await mesh.Generate( Scene.PhysicsWorld );
		mesh.Bounds = all;
		preparing = false;
	}

	void PutAway( List<Vector3> players, MgsvMapState state )
	{
		float far = MgsvMapStream.Near + Beyond;
		foreach ( var soldier in Out().ToArray() )
		{
			if ( soldier.Health <= 0 ) fallen.Add( soldier.MapPost );
			if ( MgsvMapSoldiers.Wanted && Away( soldier.WorldPosition, players ) < far ) continue;
			soldier.GameObject.Destroy();
			if ( !fallen.Contains( soldier.MapPost ) ) sent.Remove( soldier.MapPost );
		}
		// The dead are replaced once nobody is left to see it, or all of them when they are switched off and on
		foreach ( int post in sent.ToArray() )
			if ( !MgsvMapSoldiers.Wanted || post < world.Soldiers.Count && Away( At( world.Soldiers[post].Position ), players ) > far )
				if ( !Out().Any( s => s.MapPost == post ) )
				{
					sent.Remove( post );
					fallen.Remove( post );
				}

		foreach ( var place in parked )
		{
			if ( place.Out is null ) continue;
			if ( !place.Out.IsValid() )
			{
				// Blown up and cleared away
				place.Out = null;
				place.Gone = true;
				continue;
			}
			if ( MgsvMapVehicles.Wanted && Away( place.Out.WorldPosition, players ) < far ) continue;
			(place.Position, place.Rotation) = (place.Out.WorldPosition, place.Out.WorldRotation);
			place.Out.GameObject.Destroy();
			place.Out = null;
		}
		if ( !MgsvMapVehicles.Wanted )
		{
			foreach ( var place in parked ) place.Gone = false;
			wrecked.Clear();
		}

		foreach ( var (fixture, gun) in guns.ToArray() )
		{
			if ( !gun.IsValid() ) wrecked.Add( fixture );
			else if ( MgsvMapVehicles.Wanted && Away( gun.WorldPosition, players ) < far ) continue;
			else
			{
				gun.GameObject.Destroy();
				state.Replaced.Remove( fixture );
			}
			guns.Remove( fixture );
		}
	}

	bool SendSoldier( List<Vector3> players )
	{
		if ( cannot || !MgsvMapSoldiers.Wanted || paths.Count == 0 || Scene.NavMesh.IsGenerating ) return false;
		float near = MgsvMapStream.Near - Within;
		for ( int i = 0; i < world.Soldiers.Count; i++ )
		{
			if ( sent.Contains( i ) ) continue;
			var soldier = world.Soldiers[i];
			var place = At( soldier.Position );
			if ( Away( place, players ) > near || !stream.IsThere( place, 10 ) || Scene.NavMesh.GetClosestPoint( place, 100f ) is null ) continue;
			sent.Add( i );
			if ( !MgsvMapSoldiers.Spawn( Scene, BodyOf( soldier.Name, campOf[i].Outfit ), i, place, soldier.Yaw, null, soldier.Start, MgsvMapSoldiers.RouteOf( soldier ) ) ) cannot = true;
			return true;
		}
		return false;
	}

	/// <summary>The same man at the same post every time: riflemen mostly, one in ten a machine gunner, a sniper or a radio operator (which is a guess).</summary>
	PrefabFile BodyOf( string name, string outfit )
	{
		uint chance = (uint)HashCode( name );
		string role = ( chance % 10 ) switch { 0 => "_mcg", 1 => "_snp", 2 => "_rdo", _ => "_rfl" };
		var own = bodies.Where( b => outfit is null || b.Name.EndsWith( "_" + outfit ) ).ToList();
		if ( own.Count == 0 ) own = bodies;
		var fitting = own.Where( b => b.Name.Contains( role ) ).ToList();
		if ( fitting.Count == 0 ) fitting = own;
		return fitting[(int)( chance / 10 % (uint)fitting.Count )].Prefab;
	}

	static int HashCode( string text )
	{
		int hash = 17;
		foreach ( char c in text ) hash = unchecked( hash * 31 + c );
		return hash;
	}

	void SendVehicle( List<Vector3> players, MgsvMapState state )
	{
		if ( !MgsvMapVehicles.Wanted || Effects.MgsvEffects.Mount is not { IsMounted: true } ) return;
		float near = MgsvMapStream.Near - Within;
		for ( int i = 0; i < parked.Count; i++ )
		{
			var place = parked[i];
			if ( place.Out is not null || place.Gone || Away( place.Position, players ) > near || !stream.IsThere( place.Position, 10 ) ) continue;
			place.Out = MgsvMapVehicles.Spawn( Scene, state, i, place.Prefab, place.Position, place.Rotation, -1 );
			place.Gone = place.Out is null;
			return;
		}
		foreach ( var (gun, fixture) in stream.Guns )
		{
			var at = At( gun.Position );
			if ( guns.ContainsKey( fixture ) || wrecked.Contains( fixture ) || Away( at, players ) > near ) continue;
			// Numbered after the vehicles, so that no new host takes one for another
			if ( MgsvMapVehicles.Spawn( Scene, state, parked.Count + fixture, MgsvMapVehicles.PrefabOf( gun, fixture ), at, new Rotation( gun.Rotation.X, gun.Rotation.Y, gun.Rotation.Z, gun.Rotation.W ), fixture ) is { } made ) guns[fixture] = made;
			else wrecked.Add( fixture );
			return;
		}
	}
}
