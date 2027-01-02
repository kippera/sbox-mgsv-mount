using FoxEngine.Formats;
using FoxEngine.Mounts;
using FoxEngine.Resource;

namespace FoxEngine;

/// <summary>
/// An open world of The Phantom Pain's (<see cref="OpenWorld"/>), 8 km across: all of its land and what stands on it as seen
/// from afar, and round every player the real thing, block by block, a little every frame. Each machine builds what is
/// round its own camera from its own game; the host also what is round the others, for soldiers and vehicles to stand on.
/// Nothing of it is saved or goes over the network.
/// </summary>
[Title( "MGSV Map Stream" ), Category( "Metal Gear Solid V" ), Icon( "grid_on" )]
public sealed class MgsvMapStream : Component
{
	[ConVar( "mgsv_map_distance", ConVarFlags.Saved, Help = "Metres round you in which the open worlds of MGSV maps are built in full (150 to 1000); beyond that is what the game shows from afar" )]
	public static float Sight { get; set; } = 350;

	/// <summary>The mount the level is from.</summary>
	[Property] public string Mount { get; set; }

	/// <summary>The level's id ("afghanistan").</summary>
	[Property] public string Map { get; set; }

	/// <summary>Where players start: built before anyone does.</summary>
	[Property] public Vector3 Start { get; set; }

	enum Part { Ground, Things, Plants }

	/// <summary>One part of one block, being built or there.</summary>
	sealed class Piece
	{
		public Part Part;
		public int Number;
		public MapWorld World;
		public bool Ready, Gone;
	}

	/// <summary>Metres the ground reaches beyond the things on it, and what is there must be out of the way by to go.</summary>
	const float MoreGround = 120, Slack = 70;

	/// <summary>How many are built at once: while playing, and before. A host has one more for each player far from it, up to <see cref="MoreHands"/>.</summary>
	const int Hands = 2, LoadingHands = 6, MoreHands = 2;

	/// <summary>Metres round the start that stay, wherever everyone is: a host finds the floor there for whoever joins or comes back.</summary>
	const float StartSight = 60;

	/// <summary>What marks a thing held still over missing land. It goes wherever the thing does: to who joins, and to a new host.</summary>
	const string HeldTag = "mgsv_held";

	/// <summary>A place round which the world must be real, as far as Sight metres; Eye: with its grass, Mine: this machine's own player.</summary>
	readonly record struct View( Vector3 At, bool Eye, bool Mine, float Sight );

	/// <summary>Numbers of fixtures a block can have.</summary>
	const int FixturesPerBlock = 4096;

	FoxMount mount;
	MapEntry map;
	OpenWorld world;
	WorldLooks looks;
	MapPace pace;
	GameObject root;
	readonly Dictionary<(Part, int), Piece> pieces = new();
	readonly List<GameObject> farGround = new(), farModels = new();
	readonly List<MapWorld> kept = new();
	readonly HashSet<string> told = new();
	int building, made;
	bool failed;
	RealTimeUntil nextLook, nextSweep;

	/// <summary>Whose turn it is to have a piece built: this machine's own player's, or another's.</summary>
	bool othersTurn;
	bool wasHost;

	/// <summary>Counts frames, for the pace.</summary>
	internal int Frame { get; private set; }

	/// <summary>Goes up whenever a block's things come or go.</summary>
	internal int Version { get; private set; }

	/// <summary>Everything asked for at the start is there.</summary>
	public bool IsReady { get; private set; }

	internal Task NextFrame() => Task.Frame();

	/// <summary>The fixtures and doors of all blocks that are there.</summary>
	internal IEnumerable<MgsvMapFixture> Fixtures => pieces.Values.Where( p => p.Ready && p.Part == Part.Things ).SelectMany( p => p.World.Fixtures );
	internal IEnumerable<MgsvMapDoor> Doors => pieces.Values.Where( p => p.Ready && p.Part == Part.Things ).SelectMany( p => p.World.Doors );

	/// <summary>The guns of the blocks that are there, each with its fixture's number.</summary>
	internal IEnumerable<(MapVehicle Gun, int Fixture)> Guns => pieces.Values.Where( p => p.Ready && p.Part == Part.Things ).SelectMany( p => p.World.Vehicles ).Where( v => v.Fixture >= 0 );

	/// <summary>The world's lists; null until they are read.</summary>
	internal OpenWorld World => world;

	/// <summary>The soldiers the level's game has, by id.</summary>
	internal List<(string Id, string Prefab)> SoldierPrefabs => mount.SoldierPrefabs;

	/// <summary>How near a player must be for what is there to be made, metres.</summary>
	internal static float Near => Math.Clamp( Sight, 150, 1000 );

	internal static MgsvMapStream Of( Scene scene ) => scene.GetAllComponents<MgsvMapStream>().FirstOrDefault();

	/// <summary>The ground and all things round a point are there, as far as <paramref name="metres"/>.</summary>
	internal bool IsThere( Vector3 point, float metres )
	{
		if ( world is null ) return false;
		var (x, z) = Fox( point );
		foreach ( var block in world.Blocks )
		{
			if ( block.Cells.Count == 0 || block.DistanceTo( x, z ) > metres ) continue;
			if ( block.Packages.Count > 0 && !Has( Part.Things, block.Number ) || block.Number < OpenWorld.FirstBase && !Has( Part.Ground, block.Number ) ) return false;
		}
		return true;
	}

	bool Has( Part part, int number ) => pieces.TryGetValue( (part, number), out var piece ) && piece.Ready;

	/// <summary>Fox X and Z of a point.</summary>
	static (float X, float Z) Fox( Vector3 point ) => (point.y / FmdlCoordinates.Scale, point.x / FmdlCoordinates.Scale);

	protected override async Task OnLoad()
	{
		// The scene is only being made: it is gone by the next step
		await GameTask.Yield();
		if ( !this.IsValid() || !Active || Mount is null ) return;
		mount = Sandbox.Mounting.Directory.Get( Mount ) as FoxMount;
		map = MapCatalog.Find( Map );
		if ( mount is not { IsMounted: true, Files: not null } || map is null )
		{
			failed = true;
			Log.Warning( $"MGSV map: {Map} needs {Mount}, which isn't mounted" );
			return;
		}
		// Paths over all 8 km would never be done: they are made where soldiers are
		var paths = Scene.NavMesh;
		paths.DeferGeneration = true;
		paths.CustomBounds = true;
		float edge = -OpenWorld.Edge * FmdlCoordinates.Scale;
		paths.Bounds = new BBox( new Vector3( -edge, -edge, -20000 ), new Vector3( edge, edge, 60000 ) );
		var timer = System.Diagnostics.Stopwatch.StartNew();
		try
		{
			world = await GameTask.RunInThreadAsync( () =>
			{
				var names = new FoxDataNames();
				names.AddKnownPaths( mount.Files, mount.Packages );
				return OpenWorld.Read( map, mount.Packages, names, mount.Files );
			} );
			if ( !this.IsValid() ) return;
			looks = new();
			pace = new( this );
			root = new GameObject( GameObject, true, "Land" ) { NetworkMode = NetworkMode.Never };
			root.Flags |= GameObjectFlags.NotSaved;
			root.WorldTransform = global::Transform.Zero;
			await FarAway();
			// What is round the start, nearest first
			var views = new List<View> { new( Start, true, true, Near ) };
			while ( Next( views ) is { } || building > 0 )
			{
				while ( building < LoadingHands && Next( views ) is { } next ) _ = Build( next );
				await GameTask.Yield();
				if ( !this.IsValid() || !root.IsValid() ) return;
			}
		}
		catch ( Exception e ) when ( e is TaskCanceledException || !this.IsValid() ) { return; }
		catch ( Exception e ) when ( e is InvalidDataException or IOException or ArgumentException )
		{
			failed = true;
			Log.Warning( e, $"MGSV map: couldn't read {Map}" );
			return;
		}
		pace.IsLoading = false;
		IsReady = true;
		Log.Info( $"{mount.LogName}: {map.Title}: {pieces.Count} pieces round the start in {timer.ElapsedMilliseconds} ms" );
	}

	/// <summary>All the land from afar.</summary>
	async Task FarAway()
	{
		var from = Fox( Start );
		var order = world.Blocks.Take( OpenWorld.FirstBase ).ToList();
		farGround.AddRange( order.Select( _ => (GameObject)null ) );
		farModels.AddRange( world.Far.Select( _ => (GameObject)null ) );
		var ground = new MapWorld( mount, map, $"maps/{Map}/far", pace, looks );
		kept.Add( ground );
		// A few at a time: each waits for its own worker
		int next = 0;
		await GameTask.WhenAll( Enumerable.Range( 0, 8 ).Select( async _ =>
		{
			while ( next < order.Count )
			{
				var block = order[next++];
				farGround[block.Number] = await ground.BuildFarGround( root, world, block );
			}
		} ).ToArray() );
		int model = 0;
		await GameTask.WhenAll( Enumerable.Range( 0, 6 ).Select( async _ =>
		{
			while ( model < world.Far.Count )
			{
				int number = model++;
				var one = new MapWorld( mount, map, $"maps/{Map}/far{number}", pace, looks );
				kept.Add( one );
				try { await one.BuildFar( root, world.Far[number] ); }
				catch ( Exception e ) when ( e is InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException ) { Tell( $"{world.Far[number].Model}: {e.Message}" ); }
				farModels[number] = one.Root;
			}
		} ).ToArray() );
		foreach ( var far in farModels ) if ( far.IsValid() ) far.Enabled = true;
		if ( world.Always.Count > 0 )
		{
			var always = new MapWorld( mount, map, $"maps/{Map}/always", pace, looks );
			kept.Add( always );
			try { await always.BuildAlways( root, world ); }
			catch ( Exception e ) when ( e is InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException ) { Tell( $"what is always there: {e.Message}" ); }
			foreach ( var problem in always.Problems.Distinct() ) Tell( problem );
		}
		if ( GetComponent<MgsvMapDust>() is { } edge ) await Mist( edge );
	}

	/// <summary>Where the Dust of Metal Gear Survive lies, and the mist at its edge.</summary>
	async Task Mist( MgsvMapDust edge )
	{
		var one = new MapWorld( mount, map, $"maps/{Map}/dust", pace, looks );
		kept.Add( one );
		try
		{
			if ( await one.ReadDust() is not { } dust ) return;
			foreach ( var problem in dust.Problems ) Tell( problem );
			await one.BuildMist( root, dust );
			edge.Set( dust, one.Root );
		}
		catch ( Exception e ) when ( e is InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException ) { Tell( $"the Dust: {e.Message}" ); }
	}

	void Tell( string problem )
	{
		if ( told.Count < 40 && told.Add( problem ) ) Log.Warning( $"{mount.LogName}: {map.Title}: {problem}" );
	}

	/// <summary>Where the world must be real: this machine's eye, the start, and for the host every player.</summary>
	List<View> Views()
	{
		var views = new List<View> { new( Start, false, false, StartSight ) };
		if ( !Application.IsDedicatedServer && Scene.Camera is { } camera ) views.Add( new( camera.WorldPosition, true, true, Near ) );
		foreach ( var player in Scene.GetAllComponents<PlayerController>() ) if ( Networking.IsHost || !player.IsProxy ) views.Add( new( player.WorldPosition, false, !player.IsProxy, Near ) );
		return views;
	}

	/// <summary>The next to build. Players far apart take turns with this machine's own, so that none waits for all the land round another.</summary>
	(Part Part, int Number)? NextInTurn( List<View> mine, List<View> others )
	{
		othersTurn = !othersTurn;
		return othersTurn ? Next( others ) ?? Next( mine ) : Next( mine ) ?? Next( others );
	}

	/// <summary>Metres a part of a block is from the nearest who needs it, less how far that may be: below zero it is wanted.</summary>
	float Need( Part part, int number, List<View> views )
	{
		float best = float.MaxValue;
		foreach ( var (at, eye, _, sight) in views )
		{
			var (x, z) = Fox( at );
			float need = part switch
			{
				Part.Ground => world.Blocks[number].DistanceTo( x, z ) - sight - MoreGround,
				Part.Things => world.Blocks[number].DistanceTo( x, z ) - sight,
				// Grass hinders nobody
				_ => eye ? OpenWorld.Distance( number % OpenWorld.Side, number / OpenWorld.Side, 1, x, z ) - OpenWorld.PlantReach : float.MaxValue,
			};
			best = MathF.Min( best, need );
		}
		return best;
	}

	/// <summary>The part most needed of those that aren't there or on their way.</summary>
	(Part Part, int Number)? Next( List<View> views )
	{
		(Part, int)? best = null;
		float most = 0;
		void Look( Part part, int number, float first )
		{
			if ( pieces.ContainsKey( (part, number) ) ) return;
			float need = Need( part, number, views );
			if ( need >= 0 || need - first >= most ) return;
			most = need - first;
			best = (part, number);
		}
		foreach ( var (at, eye, _, sight) in views )
		{
			// Only squares that can be near enough are looked at: there are thousands
			int cells = (int)MathF.Ceiling( ( sight + MoreGround ) / OpenWorld.Cell ) + 1;
			var (x, z) = Fox( at );
			int column = (int)MathF.Floor( ( x - OpenWorld.Edge ) / OpenWorld.Cell ), row = (int)MathF.Floor( ( z - OpenWorld.Edge ) / OpenWorld.Cell );
			for ( int r = Math.Max( row - cells, 0 ); r <= Math.Min( row + cells, OpenWorld.Side - 1 ); r++ )
				for ( int c = Math.Max( column - cells, 0 ); c <= Math.Min( column + cells, OpenWorld.Side - 1 ); c++ )
				{
					if ( eye ) Look( Part.Plants, r * OpenWorld.Side + c, 0 );
					if ( r % OpenWorld.Unit != 0 || c % OpenWorld.Unit != 0 ) continue;
					int number = r / OpenWorld.Unit * OpenWorld.Units + c / OpenWorld.Unit;
					Look( Part.Ground, number, 200 );
					if ( world.Blocks[number].Packages.Count > 0 ) Look( Part.Things, number, 0 );
				}
		}
		for ( int number = OpenWorld.FirstBase; number < world.Blocks.Count; number++ ) Look( Part.Things, number, 0 );
		return best;
	}

	async Task Build( (Part Part, int Number) what )
	{
		var piece = pieces[what] = new Piece { Part = what.Part, Number = what.Number };
		building++;
		try
		{
			piece.World = new MapWorld( mount, map, $"maps/{Map}/{made++}", pace, looks, what.Number * FixturesPerBlock );
			switch ( what.Part )
			{
				case Part.Ground: await piece.World.BuildGround( root, world, world.Blocks[what.Number] ); break;
				case Part.Things: await piece.World.BuildThings( root, world, world.Blocks[what.Number] ); break;
				default: await piece.World.BuildPlants( root, world, what.Number % OpenWorld.Side, what.Number / OpenWorld.Side ); break;
			}
		}
		catch ( Exception e ) when ( e is TaskCanceledException || !root.IsValid() )
		{
			// The level was left meanwhile
			piece.World?.Remove();
			return;
		}
		catch ( Exception e ) when ( e is InvalidDataException or IOException or ArgumentException or IndexOutOfRangeException or InvalidOperationException )
		{
			// What there is of it stays
			Tell( $"{what.Part} {what.Number}: {e.Message}" );
		}
		finally { building--; }
		foreach ( var problem in piece.World?.Problems.Distinct() ?? Array.Empty<string>() ) Tell( problem );
		if ( !this.IsValid() || piece.Gone )
		{
			piece.World?.Remove();
			return;
		}
		piece.Ready = true;
		if ( what.Part == Part.Plants ) return;
		if ( what.Part == Part.Things ) Version++;
		ShowFar( what.Part, what.Number );
	}

	/// <summary>What is seen from afar stands wherever the real thing isn't.</summary>
	void ShowFar( Part part, int number )
	{
		if ( part == Part.Ground )
		{
			if ( farGround[number].IsValid() ) farGround[number].Enabled = !Has( part, number );
			return;
		}
		for ( int i = 0; i < world.Far.Count; i++ )
			if ( world.Far[i].Blocks.Contains( number ) && farModels[i].IsValid() ) farModels[i].Enabled = !world.Far[i].Blocks.TrueForAll( b => world.Blocks[b].Packages.Count == 0 || Has( Part.Things, b ) );
	}

	protected override void OnUpdate()
	{
		Frame++;
		if ( failed || !IsReady || !nextLook ) return;
		nextLook = 0.1f;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() ) if ( NeedsCatching( player ) ) Catch( player.WorldPosition );
		var views = Views();
		var (mine, others) = (views.Where( v => v.Mine ).ToList(), views.Where( v => !v.Mine ).ToList());
		int apart = others.Count( o => o.Sight > StartSight && !mine.Any( m => m.At.WithZ( 0 ).Distance( o.At.WithZ( 0 ) ) < o.Sight / 2 * FmdlCoordinates.Scale ) );
		int hands = Hands + Math.Min( apart, MoreHands );
		while ( building < hands && NextInTurn( mine, others ) is { } next ) _ = Build( next );
		// A new host has everything of nobody's to hold from now on
		if ( wasHost != Networking.IsHost )
		{
			wasHost = Networking.IsHost;
			nextSweep = 0;
		}
		if ( !nextSweep ) return;
		nextSweep = 1;
		Hold();
		foreach ( var (key, piece) in pieces.ToArray() )
		{
			// One still being built is let finish first
			if ( !piece.Ready || Need( piece.Part, piece.Number, views ) < Slack ) continue;
			pieces.Remove( key );
			piece.Gone = true;
			ShowFar( piece.Part, piece.Number );
			piece.World.Remove();
			if ( piece.Part == Part.Things ) Version++;
		}
		world.Ground.Forget( ( column, row ) => views.Any( v => { var (x, z) = Fox( v.At ); return OpenWorld.Distance( column, row, 1, x, z ) < v.Sight + 600; } ) );
	}

	/// <summary>What was left where the land has gone stays put until it is back, instead of falling out of the world.</summary>
	void Hold()
	{
		foreach ( var body in Scene.GetAllComponents<Rigidbody>().ToArray() )
		{
			if ( body.IsProxy ) continue;
			bool held = body.GameObject.Tags.Has( HeldTag, false );
			if ( !body.MotionEnabled && !held || body.GameObject.Root.GetComponent<PlayerController>().IsValid() ) continue;
			var (x, z) = Fox( body.WorldPosition );
			int column = (int)MathF.Floor( ( x - OpenWorld.Edge ) / OpenWorld.Cell ) / OpenWorld.Unit, row = (int)MathF.Floor( ( z - OpenWorld.Edge ) / OpenWorld.Cell ) / OpenWorld.Unit;
			if ( x < OpenWorld.Edge || z < OpenWorld.Edge || column >= OpenWorld.Units || row >= OpenWorld.Units ) continue;
			bool there = Has( Part.Ground, row * OpenWorld.Units + column );
			if ( there != body.MotionEnabled ) body.MotionEnabled = there;
			if ( there == held ) body.GameObject.Tags.Set( HeldTag, !there );
		}
	}

	/// <summary>
	/// Whether land must be under a player at once. Others on foot are moved by their own machines, which see to it there;
	/// but what they ride is moved by the host.
	/// </summary>
	static bool NeedsCatching( PlayerController player ) => !player.IsProxy || Networking.IsHost && player.GameObject.Root != player.GameObject;

	/// <summary>Nobody falls through land that isn't there yet, however they came: the ground under them is made at once.</summary>
	void Catch( Vector3 at )
	{
		var (x, z) = Fox( at );
		int column = (int)MathF.Floor( ( x - OpenWorld.Edge ) / OpenWorld.Cell ) / OpenWorld.Unit, row = (int)MathF.Floor( ( z - OpenWorld.Edge ) / OpenWorld.Cell ) / OpenWorld.Unit;
		if ( x < OpenWorld.Edge || z < OpenWorld.Edge || column >= OpenWorld.Units || row >= OpenWorld.Units ) return;
		int number = row * OpenWorld.Units + column;
		// High up there is time
		if ( Has( Part.Ground, number ) || world.Ground.HeightAt( x, z ) is { } land && at.z > ( land + 40 ) * FmdlCoordinates.Scale ) return;
		if ( pieces.TryGetValue( (Part.Ground, number), out var piece ) )
		{
			if ( piece.Ready || piece.World is null || piece.World.IsSolid ) return;
			// On its way, but not yet to be stood on: started anew
			piece.Gone = true;
			pieces.Remove( (Part.Ground, number) );
		}
		// Without a pace it is all done here and now
		piece = pieces[(Part.Ground, number)] = new Piece { Part = Part.Ground, Number = number, World = new MapWorld( mount, map, $"maps/{Map}/{made++}", null, looks ) };
		var task = piece.World.BuildGround( root, world, world.Blocks[number] );
		if ( task.Exception is { } e ) Tell( e.InnerException?.Message ?? e.Message );
		piece.Ready = true;
		ShowFar( Part.Ground, number );
	}

	protected override void OnDestroy()
	{
		foreach ( var piece in pieces.Values ) piece.Gone = true;
		pieces.Clear();
		if ( root.IsValid() ) root.Destroy();
	}
}
