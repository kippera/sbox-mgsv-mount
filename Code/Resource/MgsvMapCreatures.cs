using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Npc;

namespace FoxEngine;

/// <summary>
/// The wanderers and creatures of a land of Metal Gear Survive's (<see cref="OpenWorld.Creatures"/>), out only near a player. The
/// host has them come and go, a few at a time, and has paths made round the players for them to come along. One killed stays
/// away until everyone has left. mgsv_map_creatures 0 keeps them away or removes them.
/// </summary>
[Title( "MGSV Map Creatures" ), Category( "Metal Gear Survive" ), Icon( "pest_control" )]
public sealed class MgsvMapCreatures : Component
{
	[ConVar( "mgsv_map_creatures", ConVarFlags.Saved, Help = "Creatures on Metal Gear Survive's maps: 1 the wanderers and creatures where the game has them, 2 its bosses too, with the Lord of Dust in Afghanistan, 0 none (removes them; 1 again brings all of them back)" )]
	public static int Wanted { get; set; } = 1;

	[ConVar( "mgsv_map_creatures_most", ConVarFlags.Saved, Help = "How many creatures are out at once on Metal Gear Survive's maps, the nearest first (default 30; the game's own limit is 48)" )]
	public static int Most { get; set; } = 30;

	/// <summary>The mount the level is from, whose creatures they are.</summary>
	[Property] public string Mount { get; set; }

	const float Metre = FmdlCoordinates.Scale;

	/// <summary>Metres: the furthest off they come out, and how much further they go again.</summary>
	const float Furthest = 150, Beyond = 50;

	/// <summary>The same for the Lord of Dust, which towers over everything.</summary>
	const float LordFurthest = 300;

	/// <summary>Metres: the side of the squares paths are made in, and how far round a player.</summary>
	const float Square = 64, Around = 130;

	MgsvMapStream stream;
	List<MapCreature> all;
	readonly Dictionary<int, GameObject> about = new();
	readonly HashSet<int> fallen = new();
	readonly Dictionary<(int X, int Y), BBox> paths = new();
	readonly Dictionary<string, List<PrefabFile>> bodies = new();
	bool started, preparing;
	TimeUntil next, nextLook;

	protected override void OnStart() => started = true;

	protected override void OnDestroy()
	{
		// Not when the scene was only being made
		if ( !started || !Networking.IsHost ) return;
		foreach ( var one in about.Values ) if ( one.IsValid() ) one.Destroy();
	}

	static Vector3 At( MapCreature creature ) => new( creature.Position.X, creature.Position.Y, creature.Position.Z );

	static float Reach( MapCreature creature ) => MathF.Min( MgsvMapStream.Near - 30, creature.IsLord ? LordFurthest : Furthest );

	static bool Allowed( MapCreature creature ) => Wanted >= ( creature.IsBoss ? 2 : 1 );

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || !next ) return;
		next = 0.1f;
		stream ??= MgsvMapStream.Of( Scene );
		if ( stream is not { IsReady: true, World: { } world } ) return;
		if ( all is null ) Begin( world );
		var players = Scene.GetAllComponents<PlayerController>().Select( p => p.WorldPosition ).ToList();
		if ( players.Count == 0 ) return;
		if ( nextLook )
		{
			nextLook = 0.5f;
			PutAway( players );
			// Also with none about: one spawned by hand would otherwise ask for paths over all 8 km
			SeeToPaths( players );
		}
		if ( Wanted > 0 && about.Count < Most ) SendNearest( players );
	}

	void Begin( OpenWorld world )
	{
		all = world.Creatures;
		// What the host before this one had out
		foreach ( var one in Scene.GetAllComponents<SurviveWanderer>() ) if ( one.MapPlace >= 0 ) about[one.MapPlace] = one.GameObject;
		foreach ( var one in Scene.GetAllComponents<SurviveBoss>() ) if ( one.MapPlace >= 0 ) about[one.MapPlace] = one.GameObject;
	}

	void PutAway( List<Vector3> players )
	{
		foreach ( var (index, one) in about.ToArray() )
		{
			if ( !one.IsValid() )
			{
				// Dead, its body left in its place
				fallen.Add( index );
				about.Remove( index );
			}
			else if ( index >= all.Count || !Allowed( all[index] ) || MgsvMapGarrison.Away( one.WorldPosition, players ) > Reach( all[index] ) + Beyond )
			{
				one.Destroy();
				about.Remove( index );
			}
		}
		// The dead are replaced once nobody is left to see it, or all of them when they are switched off and on
		fallen.RemoveWhere( i => !Allowed( all[i] ) || MgsvMapGarrison.Away( At( all[i] ), players ) > Reach( all[i] ) + Beyond );
	}

	void SendNearest( List<Vector3> players )
	{
		if ( Scene.NavMesh is not { IsEnabled: true, IsGenerating: false } ) return;
		int best = -1;
		float nearest = float.MaxValue;
		bool lord = about.Keys.Any( i => all[i].IsLord );
		Vector3 place = default;
		for ( int i = 0; i < all.Count; i++ )
		{
			if ( about.ContainsKey( i ) || fallen.Contains( i ) || !Allowed( all[i] ) ) continue;
			float away = MgsvMapGarrison.Away( At( all[i] ), players );
			// One Lord of Dust at a time, whichever of its places one comes near first
			if ( away >= nearest || away > Reach( all[i] ) || all[i].IsLord && lord || Place( all[i] ) is not { } found ) continue;
			(best, nearest, place) = (i, away, found);
		}
		if ( best >= 0 ) Send( best, place );
	}

	/// <summary>Where one can be put: on what is under its feet, where there are paths. Null while there is neither.</summary>
	Vector3? Place( MapCreature creature )
	{
		var at = At( creature );
		if ( !stream.IsThere( at, creature.IsLord ? 40 : 10 ) ) return null;
		// A Siren camera hangs in the air, and a boss is no walker on paths
		if ( creature.Body == "isc3" ) return at;
		float up = creature.IsLord ? 20 : 1, down = creature.IsLord ? 40 : 3;
		var hit = Scene.Trace.Ray( at + Vector3.Up * up * Metre, at - Vector3.Up * down * Metre ).WithTag( "world" ).WithoutTags( "noclip" ).Run();
		if ( !hit.Hit || hit.StartedSolid ) return null;
		return creature.IsBoss ? hit.HitPosition : Scene.NavMesh.GetClosestPoint( hit.HitPosition, 100f );
	}

	void Send( int index, Vector3 place )
	{
		var creature = all[index];
		if ( Body( creature ) is not { } prefab )
		{
			fallen.Add( index );
			return;
		}
		GameObject go = null;
		try { go = GameObject.Clone( prefab, new global::Transform( place, Rotation.FromYaw( creature.Yaw ) ), null, true, null ); }
		catch ( Exception e ) { Log.Warning( $"MGSV map: {creature.Name} didn't spawn: {e.Message}" ); }
		if ( go is null )
		{
			fallen.Add( index );
			return;
		}
		go.Flags |= GameObjectFlags.NotSaved;
		if ( go.GetComponent<SurviveWanderer>() is { } wanderer ) wanderer.MapPlace = index;
		if ( go.GetComponent<SurviveBoss>() is { } boss ) boss.MapPlace = index;
		about[index] = go;
		go.NetworkSpawn();
	}

	/// <summary>Its prefab: of a wanderer's many outfits always the same one in the same place, which the game leaves to chance.</summary>
	PrefabFile Body( MapCreature creature )
	{
		if ( !bodies.TryGetValue( creature.Body, out var choices ) )
		{
			choices = new();
			if ( Sandbox.Mounting.Directory.Get( Mount ) is FoxMount mount )
				lock ( mount.CreaturePrefabs )
					foreach ( var (id, path) in mount.CreaturePrefabs.OrderBy( p => p.Id, StringComparer.Ordinal ) )
						if ( MapCreatures.Wears( System.IO.Path.GetFileName( id ), creature.Body ) && PrefabFile.Load( path ) is { } prefab ) choices.Add( prefab );
			if ( choices.Count == 0 ) Log.Warning( $"MGSV map: no creature {creature.Body} in {Mount}" );
			bodies[creature.Body] = choices;
		}
		if ( choices.Count == 0 ) return null;
		uint chance = 17;
		foreach ( char c in creature.Name ?? "" ) chance = unchecked( chance * 31 + c );
		return choices[(int)( chance % (uint)choices.Count )];
	}

	/// <summary>Has paths made round the players as they go, and forgets those behind them.</summary>
	void SeeToPaths( List<Vector3> players )
	{
		var mesh = Scene.NavMesh;
		if ( preparing || mesh.IsGenerating ) return;
		if ( !mesh.IsEnabled )
		{
			_ = Prepare();
			return;
		}
		const float side = Square * Metre;
		foreach ( var (key, box) in paths.ToArray() )
			if ( MgsvMapGarrison.Away( box.Center, players ) > Around + 1.5f * Square || !stream.IsThere( box.Center, Square * 0.75f ) )
			{
				mesh.UnloadTiles( box );
				paths.Remove( key );
				// Those that shared some of it are made again
				foreach ( var other in paths.Where( p => p.Value.Overlaps( box ) ).Select( p => p.Key ).ToArray() ) paths.Remove( other );
			}
		// One square at a time, the nearest first
		(int X, int Y)? best = null;
		float nearest = Around;
		int reach = (int)MathF.Ceiling( Around / Square );
		foreach ( var player in players )
			for ( int x = -reach; x <= reach; x++ )
				for ( int y = -reach; y <= reach; y++ )
				{
					var key = ((int)MathF.Floor( player.x / side ) + x, (int)MathF.Floor( player.y / side ) + y);
					if ( paths.ContainsKey( key ) ) continue;
					var middle = new Vector3( ( key.Item1 + 0.5f ) * side, ( key.Item2 + 0.5f ) * side, 0 );
					float away = MgsvMapGarrison.Away( middle, players );
					if ( away < nearest && stream.IsThere( middle, Square * 0.75f ) ) (best, nearest) = (key, away);
				}
		if ( best is not { } square ) return;
		float low = float.MaxValue, high = float.MinValue;
		for ( int x = 0; x <= 4; x++ )
			for ( int y = 0; y <= 4; y++ )
				if ( stream.World.Ground.HeightAt( ( square.Y + y / 4f ) * Square, ( square.X + x / 4f ) * Square ) is { } height ) (low, high) = (MathF.Min( low, height ), MathF.Max( high, height ));
		if ( low > high ) (low, high) = (0, 0);
		// Down into caves, up onto roofs
		var ground = new BBox( new Vector3( square.X * side, square.Y * side, ( low - 25 ) * Metre ), new Vector3( ( square.X + 1 ) * side, ( square.Y + 1 ) * side, ( high + 25 ) * Metre ) );
		paths[square] = ground;
		mesh.RequestTilesGeneration( ground );
	}

	/// <summary>A scene without paths of its own: begins with one tile, as making them for all the bounds would never end.</summary>
	async Task Prepare()
	{
		preparing = true;
		var mesh = Scene.NavMesh;
		var bounds = mesh.Bounds;
		mesh.CustomBounds = true;
		mesh.Bounds = BBox.FromPositionAndSize( stream.Start, 10 );
		await mesh.Generate( Scene.PhysicsWorld );
		mesh.Bounds = bounds;
		preparing = false;
	}
}
