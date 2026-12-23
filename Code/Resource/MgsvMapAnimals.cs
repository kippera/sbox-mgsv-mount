using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;

namespace FoxEngine;

/// <summary>
/// The animals of an MGSV level, where the game has their herds, packs and flocks. The host has them come and go: in an open
/// world only near a player, on the paths <see cref="MgsvMapGarrison"/> (on Metal Gear Survive's <see cref="MgsvMapCreatures"/>) has made; elsewhere all of them as soon as there are
/// paths. One killed stays away until everyone has left. mgsv_map_animals 0 keeps them away or removes them.
/// </summary>
[Title( "MGSV Map Animals" ), Category( "Metal Gear Solid V" ), Icon( "pets" )]
public sealed class MgsvMapAnimals : Component
{
	[ConVar( "mgsv_map_animals", ConVarFlags.Saved, Help = "Animals on MGSV maps: 1 where the game has them, 0 none (removes them; 1 again brings all of them back)" )]
	public static bool Wanted { get; set; } = true;

	/// <summary>The mount the level is from, whose animals they are.</summary>
	[Property] public string Mount { get; set; }

	/// <summary>Where paths are made; nothing in an open world.</summary>
	[Property] public BBox Paths { get; set; }

	/// <summary>The herds as JSON; null in an open world, which has its own list.</summary>
	[Property, Hide] public string Herds { get; set; }

	sealed class Herd
	{
		public string Model { get; set; }
		public Vector3 Position { get; set; }
		public int Count { get; set; }
		public float Radius { get; set; }
		public float Height { get; set; }
		public bool Flies { get; set; }
		public List<Vector3> Seats { get; set; } = new();
	}

	const float Metre = FmdlCoordinates.Scale;

	/// <summary>Metres: the furthest off they come out in an open world.</summary>
	[Property] public float Furthest { get; set; } = 250;

	/// <summary>Metres: how much further they go again.</summary>
	const float Beyond = 60;

	List<Herd> herds;

	/// <summary>Each animal: its herd and its number in it.</summary>
	List<(Herd Herd, int Number)> all;
	readonly HashSet<int> sent = new(), fallen = new();
	readonly Dictionary<string, PrefabFile> prefabs = new();
	MgsvMapStream stream;
	bool started, building, built;
	TimeUntil next, nextLook, patience;

	internal void Set( string mount, BBox paths, List<MapAnimals> animals )
	{
		Mount = mount;
		Paths = paths;
		Herds = Json.Serialize( animals.Select( Of ).ToList() );
	}

	static Herd Of( MapAnimals a ) => new() { Model = a.Model, Position = At( a.Position ), Count = a.Count, Radius = a.Radius, Height = a.Height, Flies = a.Flies, Seats = a.Seats.Select( At ).ToList() };

	static Vector3 At( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );

	protected override void OnStart()
	{
		started = true;
		patience = 8f;
	}

	protected override void OnDestroy()
	{
		// Not when the scene was only being made
		if ( !started || !Networking.IsHost ) return;
		foreach ( var animal in Out().ToArray() ) animal.GameObject.Destroy();
	}

	IEnumerable<MgsvAnimal> Out() => Scene.GetAllComponents<MgsvAnimal>().Where( a => a.MapPlace >= 0 );

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || !next ) return;
		next = 0.05f;
		if ( all is null && !Begin() ) return;
		var players = Scene.GetAllComponents<PlayerController>().Select( p => p.WorldPosition ).ToList();
		if ( nextLook )
		{
			nextLook = 0.5f;
			PutAway( players );
		}
		if ( !Wanted || players.Count == 0 || !HasPaths() ) return;
		// One at a time, not all in one frame
		for ( int i = 0; i < all.Count; i++ )
		{
			if ( sent.Contains( i ) || Herds is null && MgsvMapGarrison.Away( all[i].Herd.Position, players ) > Reach || Place( all[i].Herd, all[i].Number ) is not { } place ) continue;
			sent.Add( i );
			Send( i, place );
			return;
		}
	}

	float Reach => MathF.Min( MgsvMapStream.Near - 30, Furthest );

	bool Begin()
	{
		if ( Herds is not null ) herds = Json.Deserialize<List<Herd>>( Herds ) ?? new();
		else
		{
			stream ??= MgsvMapStream.Of( Scene );
			if ( stream is not { IsReady: true, World: { } world } ) return false;
			herds = world.Animals.Select( Of ).ToList();
		}
		all = herds.SelectMany( h => Enumerable.Range( 0, h.Count ).Select( n => (h, n) ) ).ToList();
		// What the host before this one had out
		foreach ( var animal in Out() )
		{
			sent.Add( animal.MapPlace );
			if ( animal.MapPlace < all.Count ) Settle( animal, all[animal.MapPlace].Herd );
		}
		return true;
	}

	/// <summary>Whether there are paths; sees to it that there soon are, where nothing else does.</summary>
	bool HasPaths()
	{
		var mesh = Scene.NavMesh;
		if ( building || mesh.IsGenerating ) return false;
		if ( Herds is null ) return mesh.IsEnabled;
		if ( built || mesh.IsEnabled && herds.Count( h => !h.Flies && mesh.GetClosestPoint( h.Position, 200f ) is not null ) * 2 > herds.Count( h => !h.Flies ) ) return true;
		// The scene's own may still be on its way
		if ( mesh.IsEnabled && !patience ) return false;
		_ = Build();
		return false;
	}

	async Task Build()
	{
		building = built = true;
		var mesh = Scene.NavMesh;
		mesh.Bounds = mesh.IsEnabled && mesh.CustomBounds ? mesh.Bounds.AddBBox( Paths ) : Paths;
		mesh.CustomBounds = true;
		mesh.IsEnabled = true;
		await mesh.Generate( Scene.PhysicsWorld );
		building = false;
	}

	void PutAway( List<Vector3> players )
	{
		var there = new HashSet<int>();
		foreach ( var animal in Out().ToArray() )
		{
			if ( animal.Health <= 0 ) fallen.Add( animal.MapPlace );
			if ( Wanted && ( Herds is not null || MgsvMapGarrison.Away( animal.WorldPosition, players ) < Reach + Beyond ) )
			{
				there.Add( animal.MapPlace );
				continue;
			}
			animal.GameObject.Destroy();
			if ( !fallen.Contains( animal.MapPlace ) ) sent.Remove( animal.MapPlace );
		}
		// The dead are replaced once nobody is left to see it, or all of them when they are switched off and on
		foreach ( int one in sent.ToArray() )
			if ( !there.Contains( one ) && ( !Wanted || Herds is null && one < all.Count && MgsvMapGarrison.Away( all[one].Herd.Position, players ) > Reach + Beyond ) )
			{
				sent.Remove( one );
				fallen.Remove( one );
			}
	}

	/// <summary>Where one of a herd stands at first: spread round its middle, always the same way. Null while there is no ground or path.</summary>
	Vector3? Place( Herd herd, int number )
	{
		if ( herd.Flies ) return number < herd.Seats.Count ? herd.Seats[number] : herd.Position;
		// As the seeds of a sunflower lie
		float angle = number * 2.4f + herd.Position.x, out_ = MathF.Min( herd.Radius * 0.5f, 12 ) * MathF.Sqrt( ( number + 0.5f ) / herd.Count ) * Metre;
		var place = herd.Position + new Vector3( MathF.Cos( angle ), MathF.Sin( angle ), 0 ) * out_;
		if ( stream is not null )
		{
			if ( !stream.IsThere( place, 10 ) ) return null;
			// On the ground or on the rocks upon it
			float ground = ( stream.World.Ground.HeightAt( place.y / Metre, place.x / Metre ) ?? herd.Position.z / Metre ) * Metre;
			var hit = Scene.Trace.Ray( place.WithZ( MathF.Max( ground, place.z ) + 8 * Metre ), place.WithZ( ground - Metre ) ).WithTag( "world" ).WithoutTags( "noclip" ).Run();
			place.z = hit.Hit && !hit.StartedSolid ? hit.HitPosition.z : ground;
		}
		return Scene.NavMesh.GetClosestPoint( place, 200f ) ?? Scene.NavMesh.GetClosestPoint( herd.Position, 200f );
	}

	void Send( int index, Vector3 place )
	{
		var herd = all[index].Herd;
		if ( Prefab( herd.Model ) is not { } prefab ) return;
		GameObject go;
		try { go = GameObject.Clone( prefab, new global::Transform( place, Rotation.FromYaw( index * 77 % 360 ) ), null, true, null ); }
		catch ( Exception e )
		{
			Log.Warning( $"MGSV map: {herd.Model} didn't spawn: {e.Message}" );
			return;
		}
		if ( go?.GetComponent<MgsvAnimal>() is not { } animal )
		{
			Log.Warning( $"MGSV map: {herd.Model}'s prefab made no animal" );
			go?.Destroy();
			return;
		}
		go.Flags |= GameObjectFlags.NotSaved;
		animal.MapPlace = index;
		Settle( animal, herd );
		go.NetworkSpawn();
	}

	static void Settle( MgsvAnimal animal, Herd herd )
	{
		if ( herd.Radius > 0 ) animal.RoamRadius = herd.Radius;
		if ( !herd.Flies ) return;
		// Round its seat it would fly through the walls; without a seat it stays up
		(animal.Zone, animal.ZoneHeight, animal.Aloft) = (herd.Position, herd.Height, herd.Seats.Count == 0);
	}

	/// <summary>An animal's prefab, built if it hasn't been yet; null (said once) when the catalogue has none.</summary>
	PrefabFile Prefab( string model )
	{
		if ( prefabs.TryGetValue( model, out var known ) ) return known;
		string path = null;
		// Where The Phantom Pain is installed too, its mount lists the animals Metal Gear Survive shares with it
		foreach ( string ident in new[] { Mount, "mgsvtpp" } )
			if ( path is null && Sandbox.Mounting.Directory.Get( ident ) is FoxMount mount )
				lock ( mount.AnimalPrefabs ) path = mount.AnimalPrefabs.Where( p => p.Id.EndsWith( "/" + model, StringComparison.OrdinalIgnoreCase ) ).Select( p => p.Prefab ).FirstOrDefault();
		var prefab = path is null ? null : PrefabFile.Load( path );
		if ( prefab is null ) Log.Warning( $"MGSV map: no animal {model} in {Mount}" );
		return prefabs[model] = prefab;
	}
}
