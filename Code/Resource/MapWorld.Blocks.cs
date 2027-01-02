using FoxEngine.Formats;
using FoxEngine.Mounts;
using PackageInfo = FoxEngine.Formats.PackageInfo;

namespace FoxEngine.Resource;

/// <summary>
/// Spreads work over frames: what only the main thread may do goes on while there is time left in the frame, then waits
/// for the next one. All that is being built shares it.
/// </summary>
internal sealed class MapPace( MgsvMapStream owner )
{
	/// <summary>Milliseconds a frame while playing, and before the next look at the loading screen.</summary>
	const double Playing = 3, Loading = 40;

	readonly System.Diagnostics.Stopwatch spent = System.Diagnostics.Stopwatch.StartNew();
	int frame = -1;

	/// <summary>The level isn't on screen yet: time doesn't matter.</summary>
	public bool IsLoading { get; set; } = true;

	/// <summary>Stops whatever is being built once the level is gone.</summary>
	public void Go()
	{
		if ( !owner.IsValid() ) throw new TaskCanceledException();
	}

	/// <summary>Returns at once while there is time left.</summary>
	public async Task Rest()
	{
		Go();
		while ( spent.Elapsed.TotalMilliseconds > ( IsLoading ? Loading : Playing ) )
		{
			if ( IsLoading )
			{
				await GameTask.Yield();
				Go();
				spent.Restart();
				return;
			}
			await owner.NextFrame();
			Go();
			// The first to go on in a frame starts its clock
			if ( frame == owner.Frame ) continue;
			frame = owner.Frame;
			spent.Restart();
		}
	}
}

/// <summary>What every piece of an open world shares.</summary>
internal sealed class WorldLooks
{
	public readonly MaterialScope Materials = new();

	/// <summary>The ground's materials by what is on it, and the pictures of the land from above by path.</summary>
	public readonly Dictionary<string, Material> Ground = new();
	public readonly Dictionary<string, Texture> Squares = new();
}

/// <summary>Building a level piece by piece, a little every frame, for an open world (<see cref="MgsvMapStream"/>).</summary>
internal sealed partial class MapWorld
{
	/// <summary>Materials whose textures are read together on a worker before they are made.</summary>
	const int AtOnce = 8;

	MapPace pace;
	MaterialScope scope;
	WorldLooks shared;

	/// <summary>What fixtures' ids are made from: the same on every machine, whatever order pieces come in.</summary>
	string ids;

	/// <summary>Fixtures count from here (<see cref="MgsvMapFixture.Index"/>), as each piece has its own.</summary>
	public int FirstFixture { get; private set; }

	public List<MgsvMapDoor> Doors { get; } = new();
	public IEnumerable<MgsvMapFixture> Fixtures => fixtures.Select( f => f.Component );

	public MapWorld( FoxMount host, MapEntry map, string path, MapPace pace, WorldLooks shared, int firstFixture = 0 ) : this( host, map, path )
	{
		this.pace = pace;
		this.shared = shared;
		scope = shared.Materials;
		squares = shared.Squares;
		FirstFixture = firstFixture;
		ids = $"maps/{map.Id}";
		// The engine makes one ready in one go, so they are small here
		solid.Square = fences.Square = shotsOnly.Square = 64 * FmdlCoordinates.Scale;
		SurfaceIndex( "default" );
	}

	Task Rest() => pace is null ? Task.CompletedTask : pace.Rest();

	/// <summary>On a worker, or here and now for a level built at once.</summary>
	async Task<T> Aside<T>( Func<T> work )
	{
		if ( pace is null ) return work();
		var result = await GameTask.RunInThreadAsync( work );
		pace.Go();
		return result;
	}

	/// <summary>For a level built at once: nothing in it waits, so it is over already.</summary>
	static void Done( Task task )
	{
		if ( task.Exception is { } e ) throw e.InnerException ?? e;
	}

	Task ReadAhead( List<(PropSurface Surface, PackageInfo Package, Vector4 Sway)> surfaces ) => pace is null ? Task.CompletedTask
		: ReadAhead( () => surfaces.SelectMany( s => host.TexturesOf( s.Surface, s.Package, s.Sway, scope ) ) );

	Task ReadAhead( FtexSource[] sources ) => pace is null ? Task.CompletedTask : ReadAhead( () => sources.Where( s => s is not null ) );

	readonly List<string> ahead = new();

	async Task ReadAhead( Func<IEnumerable<FtexSource>> sources )
	{
		// Whatever the last ones left: the engine had it already
		if ( ahead.Count > 0 ) host.ForgetAhead( ahead );
		ahead.Clear();
		ahead.AddRange( await GameTask.RunInThreadAsync( () => sources().GroupBy( s => s.Key ).Where( s => host.ReadAhead( s.First() ) ).Select( s => s.Key ).ToList() ) );
	}

	GameObject Begin( GameObject parent, string name )
	{
		var root = MapScene.Child( parent, name );
		root.IsStatic = true;
		root.Flags |= GameObjectFlags.NotSaved;
		root.Tags.Add( "world" );
		return root;
	}

	/// <summary>One square at a time, as the engine makes each ready for collision in one go.</summary>
	async Task AddColliders( GameObject parent, string name, Collision collision, params string[] tags )
	{
		int number = 0;
		foreach ( var square in collision.Apart() )
		{
			await Rest();
			AddCollider( parent, $"{name}{number++}", square, tags );
		}
	}

	/// <summary>The fine ground of a block and the roads over it.</summary>
	public async Task BuildGround( GameObject root, OpenWorld world, WorldBlock block )
	{
		var cells = block.Cells;
		var patches = await Aside( () => cells.SelectMany( c => world.Ground.Patches( c.X, c.Z ).Select( p => (Patch: p, Vertices: GroundVertices( p ), Fine: world.HasFine( c.X, c.Z )) ) ).ToList() );
		var parent = Begin( root, $"Ground {block.Name}" );
		Root = parent;
		var picture = PictureOf( world, cells[0].X, cells[0].Z );
		int across = world.PictureCells;
		var common = world.Common;
		foreach ( var (patch, vertices, fine) in patches )
		{
			await Rest();
			var key = $"{cells[0].X / across} {cells[0].Z / across} {( fine || picture is null ? string.Join( ",", patch.Materials ) : "far" )}";
			if ( !shared.Ground.TryGetValue( key, out var look ) ) shared.Ground[key] = look = GroundLook( ( fine || picture is null ? patch.Materials : patch.Materials.Take( 1 ) ).Select( id => GroundTextures( common, id ) ).ToList(), null, fine || picture is null ? picture : picture with { Everywhere = true } );
			AddPatch( parent, patch, vertices, look, "Ground" );
		}
		await Aside( () =>
		{
			foreach ( var (patch, _, _) in patches )
			{
				var kinds = patch.Materials.Select( id => GroundSurface( common, id ) ).ToArray();
				var (points, indices, surfaces) = solid.At( ToEngine( patch.Positions[patch.Positions.Length / 2] ) );
				uint first = (uint)points.Count;
				// Without what hangs down at the edges
				const int Corners = (TerrainGrid.Cluster + 1) * (TerrainGrid.Cluster + 1);
				for ( int i = 0; i < Corners; i++ ) points.Add( ToEngine( patch.Positions[i] ) );
				for ( int i = 0; i < patch.GroundIndices; i++ ) indices.Add( first + (uint)patch.Indices[i] );
				for ( int i = 0; i < patch.GroundIndices / 3; i++ ) surfaces.Add( kinds[patch.TriangleMaterials[i]] );
			}
			return true;
		} );
		await AddColliders( parent, "Solid", solid );
		IsSolid = true;
		var roads = await Aside( () => world.ReadRoads( block ) );
		await AddDecals( parent, () => LandUnder( world, roads ), roads );
		End();
	}

	/// <summary>Everything standing on a block but grass and bushes.</summary>
	public async Task BuildThings( GameObject root, OpenWorld world, WorldBlock block )
	{
		var placements = await Aside( () => world.ReadBlock( block ) );
		var parent = Begin( root, block.Name );
		Root = parent;
		Lights = placements.Lights;
		await AddModels( MapScene.Child( parent, "Models" ), placements );
		await AddColliders( parent, "Solid", solid );
		await AddColliders( parent, "Fences", fences, "playerclip" );
		await AddColliders( parent, "Signs", shotsOnly, "noclip", "nonav" );
		var walls = new Collision();
		await Aside( () =>
		{
			foreach ( var shape in MapCatalog.ReadWalls( placements, host.Packages ) ) AddSolid( walls, shape, shape.Points.Select( ToEngine ) );
			return true;
		} );
		if ( AddCollider( parent, "Walls", walls, "playerclip", "nonav" ) is { } barrier ) barrier.GameObject.AddComponent<MgsvMapWalls>().Solid = barrier;
		await AddDecals( MapScene.Child( parent, "Decals" ), () => LandUnder( world, placements ), placements );
		await AddFixtures( MapScene.Child( parent, "Fixtures" ), placements );
		Vehicles = placements.Vehicles.Select( v => (v, v.Fixture is null ? -1 : FirstFixture + placements.Fixtures.IndexOf( v.Fixture )) ).ToList();
		Problems.AddRange( placements.Problems );
		End();
	}

	/// <summary>The grass and bushes of one square.</summary>
	public async Task BuildPlants( GameObject root, OpenWorld world, int column, int row )
	{
		var placements = await Aside( () => world.ReadPlants( column, row ) );
		Root = Begin( root, $"Plants {column + OpenWorld.First}_{row + OpenWorld.First}" );
		await AddModels( Root, placements );
		End();
	}

	/// <summary>What belongs to no block and is always there (<see cref="OpenWorld.Always"/>). The game has nothing solid for its mountains.</summary>
	public async Task BuildAlways( GameObject root, OpenWorld world )
	{
		var placements = new MapPlacements( _ => null, _ => null, false );
		placements.Models.AddRange( world.Always );
		Root = Begin( root, "Always" );
		await AddModels( Root, placements );
		await AddColliders( Root, "Solid", solid );
		await AddColliders( Root, "Fences", fences, "playerclip" );
		await AddColliders( Root, "Signs", shotsOnly, "noclip", "nonav" );
		End();
	}

	/// <summary>A model that stands for a block from afar, or something always seen.</summary>
	public async Task BuildFar( GameObject root, WorldFar far )
	{
		var model = far.Model;
		var source = await Aside( () => MapModel.Read( model, null, MapLook.Off, host.Packages, FoxMount.ModelNames ) );
		if ( await LookModel( source.Parts.Select( p => (p.Batch, source.Package) ) ) is not { } look ) return;
		Root = MapScene.Child( root, false, System.IO.Path.GetFileNameWithoutExtension( model ) );
		Root.Flags |= GameObjectFlags.NotSaved;
		if ( far.Place is { } place )
		{
			Root.LocalPosition = ToEngine( place.Position );
			Root.LocalRotation = ToEngine( place.Rotation );
			Root.LocalScale = ToEngine( place.Scale );
		}
		var renderer = Root.AddComponent<ModelRenderer>();
		renderer.Model = look;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		End();
	}

	public async Task<MapDust> ReadDust() => await Aside( () =>
	{
		var names = new FoxDataNames();
		names.AddKnownPaths( host.Files, host.Packages );
		return MapDust.Read( map, host.Packages, names );
	} );

	/// <summary>The sheets of drifting mist at the edge of the Dust.</summary>
	public async Task BuildMist( GameObject root, MapDust dust )
	{
		var all = MapScene.Child( root, false, "Mist" );
		all.Flags |= GameObjectFlags.NotSaved;
		Root = all;
		var clouds = host.Files.TryGet( MapDust.Picture, out var file ) ? Load( TextureLibrary.FromArchive( file ) ) : null;
		if ( clouds is null ) return;
		var models = new Dictionary<string, Model>();
		int number = 0;
		foreach ( var wall in dust.Walls )
		{
			var material = Material.Create( $"foxengine/{host.Ident}/mist/{map.Id}{number++}", "shaders/fox_mist.shader" );
			material.SetFeature( "F_TRANSLUCENT", 1 );
			material.SetFeature( "F_RENDER_BACKFACES", 1 );
			material.Set( "g_tClouds", clouds );
			for ( int i = 0; i < 3; i++ ) material.Set( $"g_vDrift{i}", new Vector4( wall.Layers[i].X, wall.Layers[i].Y, wall.Layers[i].Z, wall.Layers[i].W ) );
			material.Set( "g_vEdges", new Vector4( wall.Edges.X, wall.Edges.Y, wall.Edges.Z, wall.Edges.W ) );
			material.Set( "g_vRange", new Vector4( wall.Near.X, wall.Near.Y, wall.Far.X, wall.Far.Y ) * FmdlCoordinates.Scale );
			material.Set( "g_flSoft", wall.Soft * FmdlCoordinates.Scale );
			foreach ( var sheet in wall.Sheets )
			{
				await Rest();
				if ( !models.TryGetValue( sheet.Model, out var look ) )
				{
					var source = await Aside( () => MapModel.Read( sheet.Model, null, MapLook.Off, host.Packages, FoxMount.ModelNames ) );
					models[sheet.Model] = look = await LookModel( source.Parts.Select( p => (p.Batch, source.Package) ) );
				}
				if ( look is null ) continue;
				var go = MapScene.Child( all, "Mist" );
				go.LocalPosition = ToEngine( sheet.Position );
				go.LocalRotation = ToEngine( sheet.Rotation );
				go.LocalScale = ToEngine( sheet.Scale );
				var renderer = go.AddComponent<ModelRenderer>();
				renderer.Model = look;
				renderer.MaterialOverride = material;
				renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			}
		}
	}

	/// <summary>A block's ground from afar: the picture of the land on every eighth metre of it.</summary>
	public async Task<GameObject> BuildFarGround( GameObject root, OpenWorld world, WorldBlock block )
	{
		var (patch, vertices) = await Aside( () =>
		{
			var far = world.FarGround( block );
			return (far, GroundVertices( far ));
		} );
		await Rest();
		var cell = block.Cells[0];
		var key = $"far {cell.X / world.PictureCells} {cell.Z / world.PictureCells}";
		if ( !shared.Ground.TryGetValue( key, out var look ) ) shared.Ground[key] = look = GroundLook( new List<FtexSource[]> { new[] { PictureSource( world, cell.X, cell.Z ), null, null } } );
		var renderer = AddPatch( root, patch, vertices, look, $"Far {block.Name}" );
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.GameObject.Flags |= GameObjectFlags.NotSaved;
		return renderer.GameObject;
	}

	/// <summary>What was built, once it is begun.</summary>
	public GameObject Root { get; private set; }

	/// <summary>The ground can be stood on.</summary>
	public bool IsSolid { get; private set; }

	void End()
	{
		if ( ahead.Count > 0 ) host.ForgetAhead( ahead );
		ahead.Clear();
	}

	/// <summary>Takes away what was built, however far it got.</summary>
	public void Remove()
	{
		End();
		if ( Root.IsValid() ) Root.Destroy();
	}

	FtexSource PictureSource( OpenWorld world, int column, int row ) =>
		world.PictureAt( column, row ) is { } picture && host.Files.TryGet( picture.Path, out var location ) ? TextureLibrary.FromArchive( location ) : null;

	FarPicture PictureOf( OpenWorld world, int column, int row )
	{
		if ( Load( PictureSource( world, column, row ) ) is not { } texture || world.PictureAt( column, row ) is not { } picture ) return null;
		float side = world.PictureCells * OpenWorld.Cell;
		// The engine's X is the game's Z
		var corner = FmdlCoordinates.Position( new System.Numerics.Vector3( OpenWorld.Edge + picture.Column * side, 0, OpenWorld.Edge + picture.Row * side ) );
		float per = 1 / (side * FmdlCoordinates.Scale);
		return new FarPicture( texture, new Vector4( corner.X, corner.Y, per, per ) );
	}

	/// <summary>The ground's triangles where decals and roads lie.</summary>
	static GroundTriangles LandUnder( OpenWorld world, MapPlacements placements )
	{
		var cells = new HashSet<(int, int)>();
		void Take( System.Numerics.Vector3 at, float reach )
		{
			int Of( float v ) => Math.Clamp( (int)MathF.Floor( (v - OpenWorld.Edge) / OpenWorld.Cell ), 0, OpenWorld.Side - 1 );
			for ( int z = Of( at.Z - reach ); z <= Of( at.Z + reach ); z++ )
				for ( int x = Of( at.X - reach ); x <= Of( at.X + reach ); x++ ) cells.Add( (x, z) );
		}
		foreach ( var decal in placements.Decals ) if ( decal.OnGround ) Take( decal.Position, decal.Size.Length() );
		foreach ( var road in placements.Roads ) foreach ( var point in road.Points ) Take( point, 1 );
		var land = new GroundTriangles();
		foreach ( var (x, z) in cells ) foreach ( var patch in world.Ground.Patches( x, z ) ) land.Add( patch );
		return land;
	}
}
